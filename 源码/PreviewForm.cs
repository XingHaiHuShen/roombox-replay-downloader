using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace RoomboxDownloader
{
    internal sealed class MpvSession : IDisposable
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryExW(string file, IntPtr reserved, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr Create();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Initialize(IntPtr context);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetString(IntPtr context, byte[] name, byte[] value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Command(IntPtr context, IntPtr argv);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GetProperty(IntPtr context, byte[] name, int format, out double value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Destroy(IntPtr context);
        private static IntPtr library;
        private IntPtr context;
        private readonly Command command;
        private readonly GetProperty getProperty;
        private readonly Destroy destroy;
        private static byte[] Utf8(string value) => Encoding.UTF8.GetBytes(value + "\0");
        private static T Function<T>(string name) where T : Delegate
        {
            IntPtr pointer = GetProcAddress(library, name);
            if (pointer == IntPtr.Zero) throw new InvalidOperationException("本地预览组件缺少接口：" + name);
            return Marshal.GetDelegateForFunctionPointer<T>(pointer);
        }

        public MpvSession(IntPtr parent, string source, double from, bool silent = false)
        {
            if (library == IntPtr.Zero)
            {
                string file = Path.Combine(Path.GetDirectoryName(SubtitlePipeline.SubtitleEditExe), "libmpv-2.dll");
                library = LoadLibraryExW(file, IntPtr.Zero, 0x100 | 0x1000);
                if (library == IntPtr.Zero) throw new InvalidOperationException("无法加载 Subtitle Edit 的本地预览组件。");
            }
            context = Function<Create>("mpv_create")();
            command = Function<Command>("mpv_command"); getProperty = Function<GetProperty>("mpv_get_property"); destroy = Function<Destroy>("mpv_terminate_destroy");
            try
            {
                var set = Function<SetString>("mpv_set_option_string");
                void Option(string name, string value) { if (set(context, Utf8(name), Utf8(value)) < 0) throw new InvalidOperationException("预览组件设置失败：" + name); }
                Option("config", "no"); Option("terminal", "no"); Option("input-terminal", "no"); Option("osc", "no");
                Option("wid", parent.ToInt64().ToString(CultureInfo.InvariantCulture)); Option("vo", "gpu"); Option("keep-open", "yes");
                Option("demuxer-max-bytes", "8388608"); Option("demuxer-readahead-secs", "2"); Option("network-timeout", "15");
                Option("start", from.ToString(CultureInfo.InvariantCulture)); Option("length", "10"); Option("volume", silent ? "0" : "75");
                if (Function<Initialize>("mpv_initialize")(context) < 0) throw new InvalidOperationException("无法初始化视频预览。");
                Send("loadfile", source);
            }
            catch { Dispose(); throw; }
        }

        public double? Position
        {
            get { if (context == IntPtr.Zero) return null; return getProperty(context, Utf8("time-pos"), 5, out double value) >= 0 ? value : null; }
        }
        public void Send(params string[] arguments)
        {
            if (context == IntPtr.Zero) return;
            IntPtr[] strings = new IntPtr[arguments.Length]; IntPtr array = Marshal.AllocHGlobal((arguments.Length + 1) * IntPtr.Size);
            try
            {
                for (int i = 0; i < arguments.Length; i++) { byte[] bytes = Utf8(arguments[i]); strings[i] = Marshal.AllocHGlobal(bytes.Length); Marshal.Copy(bytes, 0, strings[i], bytes.Length); Marshal.WriteIntPtr(array, i * IntPtr.Size, strings[i]); }
                Marshal.WriteIntPtr(array, arguments.Length * IntPtr.Size, IntPtr.Zero);
                if (command(context, array) < 0) throw new InvalidOperationException("视频预览未能开始，请重新播放课程后识别。");
            }
            finally { foreach (IntPtr pointer in strings) if (pointer != IntPtr.Zero) Marshal.FreeHGlobal(pointer); Marshal.FreeHGlobal(array); }
        }
        public void Dispose() { if (context != IntPtr.Zero) { IntPtr current = context; context = IntPtr.Zero; destroy(current); } }
    }

    internal sealed class PreviewForm : Form
    {
        private readonly Panel canvas = new() { Dock = DockStyle.Fill, BackColor = Color.Black };
        private readonly Label status = new() { Dock = DockStyle.Fill, AutoEllipsis = true, Text = "正在加载预览……", TextAlign = ContentAlignment.MiddleLeft, ForeColor = StudioTheme.Muted, Margin = Padding.Empty };
        private readonly NumericUpDown offset = new() { Minimum = 0, Maximum = 86400, Width = 96, MinimumSize = new Size(96, 0), BorderStyle = BorderStyle.FixedSingle };
        private readonly System.Windows.Forms.Timer timer = new() { Interval = 200 };
        private readonly string source;
        private readonly bool silent;
        private MpvSession player;
        private double begin;
        public PreviewForm(string source, string title, bool autoPlay = true, bool silent = false)
        {
            this.source = source; this.silent = silent;
            SuspendLayout(); AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            Text = "10 秒预览 · " + title; Font = new Font("Microsoft YaHei UI", 9.5F); ClientSize = new Size(800, 520); MinimumSize = new Size(680, 440);
            StartPosition = FormStartPosition.CenterParent; BackColor = StudioTheme.Canvas; ForeColor = StudioTheme.Ink; Icon = IconArtwork.CreateIcon();
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(16, 12, 16, 12) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            canvas.Margin = Padding.Empty; layout.Controls.Add(canvas, 0, 0); layout.Controls.Add(status, 0, 1);
            var controls = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
            controls.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            controls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82)); controls.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            controls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 144)); controls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
            controls.Controls.Add(new Label { Text = "起始秒数", Dock = DockStyle.Fill, Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft, ForeColor = StudioTheme.Muted }, 0, 0);
            offset.Margin = new Padding(0, 6, 12, 0); controls.Controls.Add(offset, 1, 0);
            var play = new StudioButton { Text = "播放 10 秒", Glyph = "play", Width = 136, Height = 36, Primary = true, Cursor = Cursors.Hand, FlatStyle = FlatStyle.Flat, Margin = Padding.Empty };
            var close = new StudioButton { Text = "关闭并命名", Glyph = "edit", Width = 140, Height = 36, Cursor = Cursors.Hand, FlatStyle = FlatStyle.Flat, Margin = Padding.Empty };
            controls.Controls.Add(play, 2, 0); controls.Controls.Add(close, 3, 0); layout.Controls.Add(controls, 0, 2); Controls.Add(layout);
            play.Click += (s, e) => Play(); close.Click += (s, e) => Close();
            timer.Tick += (s, e) => { double? position = player?.Position; if (position.HasValue) { double elapsed = Math.Clamp(position.Value - begin, 0, 10); status.Text = "预览 " + elapsed.ToString("0.0") + " / 10 秒 · 关闭后可命名"; if (elapsed >= 9.9) { player.Send("set", "pause", "yes"); timer.Stop(); status.Text = "10 秒预览结束，关闭窗口后为课程命名。"; } } };
            FormClosed += (s, e) => { timer.Stop(); timer.Dispose(); player?.Dispose(); };
            if (autoPlay) Shown += (s, e) => Play();
            ResumeLayout(false); PerformLayout();
        }
        private void Play()
        {
            try { timer.Stop(); player?.Dispose(); player = null; begin = (double)offset.Value; player = new MpvSession(canvas.Handle, source, begin, silent); status.Text = "正在加载预览……"; timer.Start(); }
            catch (Exception e) { status.Text = ReplayDownload.UserMessage(e); }
        }
    }
}
