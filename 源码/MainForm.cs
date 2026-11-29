using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RoomboxDownloader
{
    public sealed partial class MainForm : Form
    {
        private readonly TextBox destination = new(), subtitleDestination = new(), videoName = new();
        private readonly Button browseSubtitles = new StudioButton(), openSubtitles = new StudioButton();
        private readonly Label replayName = new(), replayTime = new(), status = new(), transfer = new();
        private readonly StudioProgress bar = new();
        private readonly Button scan = new StudioButton(), browse = new StudioButton(), start = new StudioButton(), pause = new StudioButton(), folder = new StudioButton(), rename = new StudioButton(), cancelButton = new StudioButton(), preview = new StudioButton(), subtitleButton = new StudioButton();
        private readonly Button import = new StudioButton(), all = new StudioButton(), none = new StudioButton(), remove = new StudioButton(), minimize = new StudioButton();
        private readonly ToolTip tips = new();
        private readonly Label queueCount = new(), selectedCount = new();
        private readonly DataGridView grid = new StudioGrid();
        private readonly BindingList<CourseJob> jobs = new();
        private readonly List<Button> idleButtons = new();
        private readonly CheckBox autoSubtitles = new StudioCheckBox();
        private readonly ComboBox history = new();
        private readonly NotifyIcon tray = new();
        private readonly ToolStripMenuItem trayPause = new("暂停队列"), trayCancel = new("取消当前项"), trayShow = new("显示窗口"), trayExit = new("退出");
        private readonly System.Windows.Forms.Timer watcher = new() { Interval = 5000 };
        private readonly bool persistent;
        private CancellationTokenSource cancel;
        private CourseJob active;
        private bool busy, scanning, bindingName, discardCurrent, stopQueue, exitRequested;
        private string stage = "";
        private readonly Color ink = StudioTheme.Ink, muted = StudioTheme.Muted;

        public MainForm() : this(true) { }
        internal MainForm(bool startWatcher)
        {
            persistent = startWatcher;
            SuspendLayout(); AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            BuildInterface();

            var menu = new ContextMenuStrip(); menu.Items.AddRange(new ToolStripItem[] { trayShow, trayPause, trayCancel, new ToolStripSeparator(), trayExit });
            tray.Icon = Icon; tray.Text = "云教室回放下载器"; tray.ContextMenuStrip = menu; tray.Visible = persistent;
            tray.DoubleClick += (s, e) => ShowWindow(); trayShow.Click += (s, e) => ShowWindow();
            trayPause.Click += (s, e) => Pause(); trayCancel.Click += (s, e) => CancelCurrent(); trayExit.Click += (s, e) => Exit();
            scan.Click += async (s, e) => await Scan(false); history.SelectedIndexChanged += async (s, e) => await Scan(false);
            import.Click += (s, e) => ImportVideos(); all.Click += (s, e) => { if (!busy) foreach (var job in jobs) job.Selected = true; };
            none.Click += (s, e) => { if (!busy) foreach (var job in jobs) job.Selected = false; };
            remove.Click += (s, e) => { if (!busy) { foreach (var item in jobs.Where(x => x.Selected).ToList()) jobs.Remove(item); SaveState(); UpdateSelection(); } };
            browse.Click += (s, e) => ChooseDirectory(); folder.Click += (s, e) => OpenDirectory();
            browseSubtitles.Click += (s, e) => ChooseSubtitleDirectory(); openSubtitles.Click += (s, e) => OpenSubtitleDirectory();
            start.Click += async (s, e) => await RunQueue(false); subtitleButton.Click += async (s, e) => await RunQueue(true);
            pause.Click += (s, e) => Pause(); cancelButton.Click += (s, e) => CancelCurrent(); minimize.Click += (s, e) => HideToTray();
            preview.Click += async (s, e) => await Preview(); rename.Click += (s, e) => RenameSelected();
            grid.SelectionChanged += (s, e) => UpdateSelection(); grid.CurrentCellDirtyStateChanged += (s, e) => { if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            grid.DataError += (s, e) => { e.ThrowException = false; }; grid.CellEndEdit += (s, e) => { UpdateSelection(); SaveState(); };
            videoName.TextChanged += (s, e) => { if (!bindingName && !busy && Selected != null) Selected.Name = videoName.Text; };
            Resize += (s, e) => { if (WindowState == FormWindowState.Minimized) HideToTray(); };
            FormClosing += (s, e) => { if (!persistent) return; if (!exitRequested) { e.Cancel = true; HideToTray(); } else if (busy) { e.Cancel = true; stopQueue = true; cancel?.Cancel(); } else SaveState(); };
            FormClosed += (s, e) => { watcher.Stop(); watcher.Dispose(); tray.Visible = false; tray.Dispose(); tips.Dispose(); };
            watcher.Tick += async (s, e) => await Scan(true);
            if (persistent) Shown += async (s, e) => { foreach (var job in QueueStore.Load()) jobs.Add(job); await Scan(false); watcher.Start(); };
            SetBusy(false); ResumeLayout(false); PerformLayout();
        }

        private CourseJob Selected => grid.CurrentRow?.DataBoundItem as CourseJob;
        internal void ScaleGridColumns(float scale)
        {
            int[] widths = { 54, 48, 0, 140, 88, 108 };
            for (int i = 0; i < widths.Length; i++) if (widths[i] > 0) grid.Columns[i].Width = (int)Math.Ceiling(widths[i] * scale);
            grid.Columns[2].MinimumWidth = (int)Math.Ceiling(160 * scale);
            grid.RowTemplate.Height = (int)Math.Ceiling(52 * scale);
            foreach (DataGridViewRow row in grid.Rows) row.Height = grid.RowTemplate.Height;
            grid.ColumnHeadersHeight = (int)Math.Ceiling(38 * scale);
            grid.ColumnHeadersDefaultCellStyle.Font = new Font(Font.FontFamily, Font.Size * 9 / 9.5f);
            grid.Columns[2].DefaultCellStyle.Font = new Font(Font.FontFamily, Font.Size, FontStyle.Bold);
        }
        private void StyleButton(Button button, string text, bool primary, int width)
        {
            button.Text = text; button.Size = new Size(width, 36); button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = primary ? StudioTheme.Accent : Color.White; button.ForeColor = primary ? Color.White : ink;
            button.Cursor = Cursors.Hand; button.Margin = new Padding(0, 0, 8, 0);
            if (button is StudioButton styled) styled.Primary = primary;
        }
        private static string LoadDirectory() => PortableStorage.LoadOutputDirectory();
        private void SaveState() { if (!persistent) return; try { QueueStore.Save(jobs); } catch (Exception e) { status.Text = "任务记录保存失败：" + e.Message; } }
        private void ChooseDirectory()
        {
            if (busy) return;
            using var dialog = new FolderBrowserDialog { Description = "选择课程视频保存目录", SelectedPath = destination.Text, UseDescriptionForTitle = true };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            destination.Text = dialog.SelectedPath;
            try { PortableStorage.SaveOutputDirectory(dialog.SelectedPath); } catch (Exception e) { SetError(e); }
        }
        private void OpenDirectory()
        {
            try { string directory = Selected?.LocalPath != null ? Path.GetDirectoryName(Selected.LocalPath) : destination.Text; Directory.CreateDirectory(directory); Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true }); }
            catch (Exception e) { SetError(e); }
        }
        private void ChooseSubtitleDirectory()
        {
            if (busy) return;
            using var dialog = new FolderBrowserDialog { Description = "选择独立的 SRT 字幕保存目录", SelectedPath = subtitleDestination.Text, UseDescriptionForTitle = true };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try { PortableStorage.SaveSubtitleDirectory(dialog.SelectedPath); subtitleDestination.Text = dialog.SelectedPath; }
            catch (Exception e) { SetError(e); }
        }
        private void OpenSubtitleDirectory()
        {
            try { Directory.CreateDirectory(subtitleDestination.Text); Process.Start(new ProcessStartInfo(subtitleDestination.Text) { UseShellExecute = true }); }
            catch (Exception e) { SetError(e); }
        }
        private void UpdateSelection()
        {
            if (IsDisposed) return;
            queueCount.Text = jobs.Count + " 节课程";
            selectedCount.Text = "已勾选 " + jobs.Count(x => x.Selected) + " 节";
            bindingName = true; videoName.Text = Selected?.Name ?? ""; bindingName = false;
            replayName.Text = Selected == null ? "选择课程，先预览，再命名。" : "来源：" + Selected.RecordingFile;
            replayTime.Text = Selected == null ? "" : "最近播放  " + Selected.Played;
            videoName.Enabled = !busy && Selected != null; rename.Enabled = !busy && Selected?.LocalPath != null && File.Exists(Selected.LocalPath);
            preview.Enabled = !busy && Selected != null;
        }
        private void SetBusy(bool value)
        {
            busy = value; grid.ReadOnly = value; browse.Enabled = !value; browseSubtitles.Enabled = !value; history.Enabled = !value;
            foreach (var button in idleButtons) button.Enabled = !value;
            start.Enabled = !value; subtitleButton.Enabled = !value; autoSubtitles.Enabled = !value;
            pause.Enabled = value && stage == "下载中"; cancelButton.Enabled = value && cancel != null;
            trayPause.Enabled = pause.Enabled; trayCancel.Enabled = cancelButton.Enabled;
            UpdateSelection();
        }
        private void SetError(Exception error) { status.Text = ReplayDownload.UserMessage(error); status.ForeColor = Color.FromArgb(173, 57, 54); }
        private async Task Scan(bool quiet)
        {
            if (scanning || IsDisposed) return;
            scanning = true;
            try
            {
                int scope = history.SelectedIndex;
                DateTime cutoff = scope == 0 ? DateTime.UtcNow.AddMinutes(-30) : scope == 1 ? DateTime.Now.Date.ToUniversalTime() : DateTime.MinValue;
                var videos = await Task.Run(() => ReplayDiscovery.Find());
                int added = CourseQueue.Merge(jobs, videos, cutoff);
                if (!quiet && !busy) { status.Text = "识别到 " + videos.Count(x => x.LastUsedUtc >= cutoff) + " 节回放，新增 " + added + " 项。请勾选要处理的课程。"; status.ForeColor = ink; }
                if (added > 0) SaveState(); UpdateSelection();
            }
            catch (Exception e) { if (!quiet && !busy) SetError(e); }
            finally { scanning = false; }
        }
        private void ImportVideos()
        {
            if (busy) return;
            using var dialog = new OpenFileDialog { Filter = "MP4 视频|*.mp4", Multiselect = true, Title = "选择已下载的视频" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            foreach (string file in dialog.FileNames)
            {
                if (jobs.Any(x => string.Equals(x.LocalPath, file, StringComparison.OrdinalIgnoreCase))) continue;
                jobs.Add(new CourseJob { Id = Guid.NewGuid().ToString("N"), Number = jobs.Count == 0 ? 1 : jobs.Max(x => x.Number) + 1,
                    Name = Path.GetFileNameWithoutExtension(file), RecordingFile = Path.GetFileName(file), LocalPath = file,
                    SubtitlePath = SubtitleFiles.FindExisting(file, SubtitleFiles.TargetPath(file, subtitleDestination.Text)),
                    OutputDirectory = Path.GetDirectoryName(file), IsLocal = true, Selected = true, State = "已下载" });
            }
            SaveState(); UpdateSelection();
        }
        private async Task Preview()
        {
            CourseJob job = Selected; if (job == null || busy) return;
            try
            {
                if (job.LocalPath == null)
                {
                    var found = await Task.Run(() => ReplayDiscovery.Find()); job.Replay = found.FirstOrDefault(x => x.FileName == job.RecordingFile);
                    if (job.Replay == null) throw new InvalidOperationException("请先在云教室播放这节回放，再重新识别。");
                }
                using var previewForm = new PreviewForm(job.LocalPath ?? job.Replay.Url, job.Name); previewForm.ShowDialog(this);
            }
            catch (Exception e) { SetError(e); }
        }
        private void RenameSelected()
        {
            CourseJob job = Selected; if (busy || job?.LocalPath == null) return;
            try { RenameJob(job, videoName.Text); job.Name = Path.GetFileNameWithoutExtension(job.LocalPath); status.Text = "视频与同名 SRT 已重命名。"; status.ForeColor = ink; SaveState(); UpdateSelection(); }
            catch (Exception e) { SetError(e); }
        }
        private void RenameJob(CourseJob job, string name)
        {
            string subtitle = SubtitleFiles.FindExisting(job.LocalPath, job.SubtitlePath);
            if (subtitle == null)
            {
                string candidate = SubtitleFiles.TargetPath(job.LocalPath, subtitleDestination.Text);
                if (File.Exists(candidate)) subtitle = candidate;
            }
            job.LocalPath = VideoFileNames.Rename(job.LocalPath, name, subtitle);
            if (subtitle != null) job.SubtitlePath = SubtitleFiles.TargetPath(job.LocalPath, Path.GetDirectoryName(subtitle));
        }
        private void Pause() { if (!busy || stage != "下载中") return; stopQueue = true; discardCurrent = false; status.Text = "正在暂停并保留下载进度……"; cancel?.Cancel(); }
        private void CancelCurrent() { if (!busy || cancel == null) return; discardCurrent = true; status.Text = "正在取消当前项……"; cancel.Cancel(); }

        private async Task RunQueue(bool subtitlesOnly)
        {
            if (busy) return;
            grid.EndEdit(); ((CurrencyManager)BindingContext[jobs]).EndCurrentEdit();
            List<CourseJob> selected = jobs.Where(x => x.Selected).ToList();
            if (selected.Count == 0) { status.Text = "请先勾选要处理的课程。"; return; }
            bool makeSubtitles = subtitlesOnly || autoSubtitles.Checked;
            try
            {
                foreach (var job in selected) VideoFileNames.Normalize(job.Name);
                var duplicates = selected.GroupBy(x => Path.Combine(x.LocalPath != null ? Path.GetDirectoryName(x.LocalPath) : destination.Text, VideoFileNames.Normalize(x.Name)), StringComparer.OrdinalIgnoreCase).FirstOrDefault(x => x.Count() > 1);
                if (duplicates != null) throw new InvalidOperationException("勾选的课程存在同名输出，请先为每节课填写不同的视频名称。");
                if (makeSubtitles && selected.GroupBy(x => VideoFileNames.Normalize(x.Name), StringComparer.OrdinalIgnoreCase).Any(x => x.Count() > 1))
                    throw new InvalidOperationException("勾选的课程在字幕目录中会产生同名 SRT，请先为每节课设置不同的名称。");
                if (subtitlesOnly && selected.Any(x => x.LocalPath == null || !File.Exists(x.LocalPath))) throw new InvalidOperationException("仅处理字幕时，请勾选已下载或导入的本地视频。");
            }
            catch (Exception e) { SetError(e); return; }
            int completed = 0, failed = 0, canceled = 0;
            stopQueue = false; SetBusy(true);
            try
            {
                foreach (CourseJob job in selected)
                {
                    if (stopQueue || exitRequested) break;
                    active = job; discardCurrent = false; cancel = new CancellationTokenSource(); stage = "下载中"; job.LastError = null;
                    string outputDirectory = job.OutputDirectory ?? destination.Text;
                    bar.Style = ProgressBarStyle.Continuous; bar.Value = 0; status.ForeColor = ink; SetBusy(true);
                    try
                    {
                        if (job.LocalPath == null || !File.Exists(job.LocalPath))
                        {
                            var videos = await Task.Run(() => ReplayDiscovery.Find()); job.Replay = videos.FirstOrDefault(x => x.FileName == job.RecordingFile);
                            if (job.Replay == null) throw new InvalidOperationException("未找到这节回放的地址，请在云教室重新播放后识别。");
                            job.OutputDirectory = outputDirectory; job.State = "下载中";
                            var progress = new Progress<DownloadProgress>(p => {
                                if (IsDisposed) return; status.Text = "第 " + job.Number + " 项 · " + p.Message;
                                if (p.Total > 0) { double fraction = (double)p.Received / p.Total; bar.Value = (int)Math.Clamp(fraction * 1000, 0, 1000); job.Progress = "下载 " + fraction.ToString("P0");
                                    transfer.Text = string.Format("{0}/{1} 项 · {2:N1}/{3:N1} MiB · {4:N1} MiB/s", completed, selected.Count, p.Received / 1048576.0, p.Total / 1048576.0, p.Speed / 1048576.0); }
                            });
                            var result = await ReplayDownload.Save(job.Replay, outputDirectory, progress, cancel.Token, job.Name);
                            job.LocalPath = result.FilePath; job.State = "已下载"; SaveState();
                        }
                        else if (!string.Equals(Path.GetFileName(job.LocalPath), VideoFileNames.Normalize(job.Name), StringComparison.OrdinalIgnoreCase))
                            RenameJob(job, job.Name);
                        cancel.Token.ThrowIfCancellationRequested();
                        string existingSubtitle = job.SubtitlePath;
                        if (makeSubtitles)
                        {
                            job.SubtitlePath = SubtitleFiles.Prepare(job.LocalPath, subtitleDestination.Text, existingSubtitle);
                            if (job.Burned && !SubtitlePipeline.HasSubtitles(job.SubtitlePath))
                                throw new FileNotFoundException("未找到已烧录视频的独立字幕，请找回原 SRT 后再处理。", job.SubtitlePath);
                            SaveState();
                        }
                        if (makeSubtitles && !job.Burned)
                        {
                            stage = "字幕中"; SetBusy(true);
                            var progress = new Progress<MediaProgress>(p => {
                                if (IsDisposed) return; job.State = p.Stage; status.Text = "第 " + job.Number + " 项 · " + p.Message;
                                bar.Style = p.Fraction.HasValue ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee;
                                if (p.Fraction.HasValue) { bar.Value = (int)Math.Clamp(p.Fraction.Value * 1000, 0, 1000); job.Progress = p.Stage + " " + p.Fraction.Value.ToString("P0"); }
                                else job.Progress = p.Stage;
                                transfer.Text = "已完成 " + completed + "/" + selected.Count + " 项 · 后台处理，可收起到托盘";
                                tray.Text = ("课程下载器 · " + p.Stage).Substring(0, Math.Min(63, ("课程下载器 · " + p.Stage).Length));
                            });
                            await SubtitlePipeline.Run(job.LocalPath, progress, cancel.Token, subtitleDestination.Text, existingSubtitle); job.Burned = true;
                        }
                        job.State = job.Burned ? "已完成" : "已下载"; job.Progress = "100%"; job.Selected = false; completed++; SaveState();
                    }
                    catch (OperationCanceledException)
                    {
                        if (discardCurrent)
                        {
                            try
                            {
                                if ((job.LocalPath == null || !File.Exists(job.LocalPath)) && job.Replay != null) ReplayDownload.DiscardPartial(job.Replay, outputDirectory);
                                job.State = "已取消"; job.Progress = job.LocalPath == null ? "片段已删除" : "完整视频保留"; job.Selected = false;
                                canceled++;
                            }
                            catch (Exception e) { job.State = "取消失败"; job.Progress = "片段保留"; job.LastError = ReplayDownload.UserMessage(e); failed++; SetError(e); }
                        }
                        else { job.State = "已暂停"; job.Progress = "进度已保留"; stopQueue = true; }
                        SaveState();
                    }
                    catch (Exception e) { job.State = "失败"; job.Progress = "可重试"; job.LastError = ReplayDownload.UserMessage(e); failed++; SetError(e); SaveState(); }
                    finally { cancel.Dispose(); cancel = null; active = null; }
                }
            }
            finally
            {
                stage = ""; bar.Style = ProgressBarStyle.Continuous; SetBusy(false); tray.Text = "云教室回放下载器";
                if (!stopQueue) { status.Text = "队列处理结束：完成 " + completed + " 项，取消 " + canceled + " 项，失败 " + failed + " 项。"; status.ForeColor = failed == 0 ? Color.FromArgb(31, 120, 78) : Color.FromArgb(173, 57, 54); }
                else { status.Text = "队列已暂停，已下载进度保留。"; status.ForeColor = ink; }
                if (!Visible && !exitRequested) tray.ShowBalloonTip(5000, "课程任务", status.Text, failed > 0 ? ToolTipIcon.Warning : ToolTipIcon.Info);
                SaveState(); if (exitRequested) Close();
            }
        }
        private void HideToTray() { if (!persistent) return; tray.Visible = true; Hide(); }
        private void ShowWindow() { Show(); WindowState = FormWindowState.Normal; Activate(); }
        internal void RestoreWindow() { if (!IsDisposed) ShowWindow(); }
        private void Exit() { exitRequested = true; stopQueue = true; if (busy) cancel?.Cancel(); else Close(); }
    }
    internal static class Program
    {
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr handle, int command);
        [STAThread] private static void Main(string[] arguments)
        {
            if (arguments.Contains("--smoke-test"))
            {
                Application.SetHighDpiMode(HighDpiMode.SystemAware); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                using var smoke = new MainForm(false) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false };
                smoke.Shown += async (s, e) => {
                    smoke.Hide(); await Task.Delay(100); smoke.RestoreWindow();
                    if (!smoke.Visible || smoke.WindowState != FormWindowState.Normal) Environment.ExitCode = 1;
                    await Task.Delay(100); smoke.Close();
                };
                Application.Run(smoke);
                return;
            }
            bool first; using var instance = new Mutex(true, @"Local\RoomboxReplayDownloader", out first);
            using var restore = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\RoomboxReplayDownloader.Restore");
            if (!first)
            {
                restore.Set();
                Process current = Process.GetCurrentProcess(); foreach (Process p in Process.GetProcessesByName(current.ProcessName))
                    if (p.Id != current.Id && p.MainWindowHandle != IntPtr.Zero) { ShowWindow(p.MainWindowHandle, 9); SetForegroundWindow(p.MainWindowHandle); break; }
                return;
            }
            try
            {
                Application.SetHighDpiMode(HighDpiMode.SystemAware); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                using var form = new MainForm();
                var registration = ThreadPool.RegisterWaitForSingleObject(restore, (s, expired) => { if (form.IsHandleCreated && !form.IsDisposed) form.BeginInvoke((Action)form.RestoreWindow); }, null, Timeout.Infinite, false);
                try { Application.Run(form); } finally { registration.Unregister(null); }
            }
            finally { instance.ReleaseMutex(); }
        }
    }
}
