using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RoomboxDownloader
{
    internal static class Tests
    {
        private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
        private static void Put(byte[] data, int offset, byte[] value) { Buffer.BlockCopy(value, 0, data, offset, value.Length); }
        private static void AddEntry(byte[] entries, byte[] ranks, int block, int rank, int id, DateTime created, DateTime used, bool deleted)
        {
            int start = 8192 + block * 256;
            string url = "https://monitor-bj.roombox.xdf.cn/roombox/record/2026/10/23/_" + id + "_sample.mp4?auth_key=1793341005-0123456789abcdef0123456789abcdef-0-0123456789abcdef0123456789abcdef";
            byte[] key = Encoding.ASCII.GetBytes("_dk_" + url + ":sparse:0");
            Put(entries, start + 8, BitConverter.GetBytes(0x90000000u | (uint)rank));
            Put(entries, start + 20, BitConverter.GetBytes(deleted ? 1 : 0));
            Put(entries, start + 24, BitConverter.GetBytes(created.ToFileTimeUtc() / 10));
            Put(entries, start + 32, BitConverter.GetBytes(key.Length));
            Put(entries, start + 96, key);
            int rankStart = 8192 + rank * 36;
            Put(ranks, rankStart, BitConverter.GetBytes(used.ToFileTimeUtc() / 10));
            Put(ranks, rankStart + 24, BitConverter.GetBytes(0xa0010000u | (uint)block));
        }

        private static void DiscoveryTests()
        {
            DateTime now = DateTime.UtcNow;
            byte[] entries = new byte[8192 + 8 * 256];
            byte[] ranks = new byte[8192 + 4 * 36];
            Put(entries, 12, BitConverter.GetBytes(256)); Put(ranks, 12, BitConverter.GetBytes(36));
            AddEntry(entries, ranks, 0, 0, 111, now.AddDays(-10), now.AddSeconds(-3), false);
            AddEntry(entries, ranks, 2, 1, 222, now.AddMinutes(-1), now.AddMinutes(-2), false);
            AddEntry(entries, ranks, 4, 2, 333, now, now, true);
            var videos = ReplayDiscovery.Parse(new Dictionary<string, byte[]> { { "data_1", entries }, { "data_0", ranks } }, now);
            Assert(videos.Count == 2, "deleted cache entries should be ignored");
            Replay selected = ReplayDiscovery.SelectRecent(videos, now);
            Assert(selected.FileName == "_111_sample.mp4", "replayed old course must beat newer-created cache");
            Assert(!selected.Url.Contains(":sparse:"), "cache sparse suffix leaked into address");
            Put(ranks, 8192 + 24, BitConverter.GetBytes(0xa0010007u));
            videos = ReplayDiscovery.Parse(new Dictionary<string, byte[]> { { "data_1", entries }, { "data_0", ranks } }, now);
            Assert(ReplayDiscovery.SelectRecent(videos, now).FileName == "_222_sample.mp4", "stale ranking back-reference should be ignored");
            try { ReplayDiscovery.SelectRecent(videos, now.AddHours(1)); throw new Exception("stale guard missing"); }
            catch (InvalidOperationException) { }
            videos[0].LastUsedUtc = now; videos[1].LastUsedUtc = now;
            try { ReplayDiscovery.SelectRecent(videos, now); throw new Exception("ambiguity guard missing"); }
            catch (InvalidOperationException) { }
            Console.WriteLine("PASS cache selection: replayed old course, deleted entries, sparse suffix, ranking reuse, stale/ambiguous records");
        }

        private sealed class CallbackProgress : IProgress<DownloadProgress>
        {
            private readonly Action<DownloadProgress> callback;
            public CallbackProgress(Action<DownloadProgress> action) { callback = action; }
            public void Report(DownloadProgress value) { callback(value); }
        }

        private sealed class RangeServer : IDisposable
        {
            private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly Task worker;
            private volatile bool stopped;
            public byte[] Data = new byte[8 * 1024 * 1024 + 54321];
            public bool FailFirst = true;
            public bool BadRange;
            public readonly List<long> Requests = new List<long>();
            public string Url;
            public RangeServer()
            {
                for (int i = 0; i < Data.Length; i++) Data[i] = (byte)((i * 31 + 17) % 256);
                Put(Data, 0, new byte[] { 0, 0, 0, 32 }); Put(Data, 4, Encoding.ASCII.GetBytes("ftypisom"));
                listener.Start();
                Url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/video.mp4";
                worker = Task.Run((Action)Serve);
            }
            private void Serve()
            {
                while (!stopped)
                {
                    try
                    {
                        using (TcpClient connection = listener.AcceptTcpClient())
                        using (NetworkStream stream = connection.GetStream())
                        using (var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true))
                        {
                            string line = reader.ReadLine();
                            long first = 0, last = 4095;
                            while (!String.IsNullOrEmpty(line = reader.ReadLine()))
                            {
                                if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                                {
                                    string[] parts = line.Substring(line.IndexOf('=') + 1).Split('-');
                                    first = Int64.Parse(parts[0]); last = Int64.Parse(parts[1]);
                                }
                            }
                            lock (Requests) Requests.Add(first);
                            if (FailFirst)
                            {
                                FailFirst = false;
                                byte[] fail = Encoding.ASCII.GetBytes("HTTP/1.1 503 Unavailable\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                                stream.Write(fail, 0, fail.Length); continue;
                            }
                            string header = "HTTP/1.1 206 Partial Content\r\nContent-Type: video/mp4\r\nContent-Length: " + (last - first + 1) +
                                "\r\nContent-Range: bytes " + (BadRange ? first + 1 : first) + "-" + last + "/" + Data.Length + "\r\nConnection: close\r\n\r\n";
                            byte[] bytes = Encoding.ASCII.GetBytes(header);
                            stream.Write(bytes, 0, bytes.Length); stream.Write(Data, (int)first, (int)(last - first + 1));
                        }
                    }
                    catch (SocketException) { if (!stopped) throw; }
                    catch (IOException) { }
                }
            }
            public void Dispose()
            {
                stopped = true; listener.Stop(); worker.Wait(3000);
            }
        }

        private static string Hash(byte[] data) { using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(data)); }
        private static async Task TransferTests(string directory)
        {
            using (var server = new RangeServer())
            {
                Replay video = new Replay { FileName = "_123_fixture.mp4", Url = server.Url };
                using (var cancel = new CancellationTokenSource())
                {
                    var progress = new CallbackProgress(p => { if (p.Received > 0) cancel.Cancel(); });
                    try { await ReplayDownload.Save(video, directory, progress, cancel.Token, "数学 第一讲"); throw new Exception("pause did not cancel"); }
                    catch (OperationCanceledException) { }
                }
                string target = Path.Combine(directory, video.FileName);
                Assert(!File.Exists(target) && new FileInfo(target + ".part").Length == 8 * 1024 * 1024, "pause must keep only a complete verified chunk");
                DownloadResult result = await ReplayDownload.Save(video, directory, null, CancellationToken.None, "数学 第二讲");
                target = result.FilePath;
                Assert(Path.GetFileName(target) == "数学 第二讲.mp4", "custom filename was not applied");
                Assert(Hash(File.ReadAllBytes(result.FilePath)) == Hash(server.Data), "resumed bytes differ from source");
                Assert(!File.Exists(Path.Combine(directory, video.FileName + ".part")), "completed partial was not renamed");
                lock (server.Requests) Assert(server.Requests.Contains(8 * 1024 * 1024), "resume did not request remaining tail");
                result = await ReplayDownload.Save(video, directory, null, CancellationToken.None, "数学 第二讲");
                Assert(result.AlreadyExists, "complete file should be skipped");
                string beforeRename = target;
                target = VideoFileNames.Rename(target, "线性代数 第01讲.mp4");
                Assert(!File.Exists(beforeRename) && File.Exists(target), "downloaded file was not renamed");
                Assert(Hash(File.ReadAllBytes(target)) == Hash(server.Data), "renaming changed downloaded bytes");
                File.WriteAllText(beforeRename, "keep existing file");
                try { VideoFileNames.Rename(target, "数学 第二讲"); throw new Exception("rename collision overwrote existing file"); }
                catch (IOException) { }
                Assert(File.ReadAllText(beforeRename) == "keep existing file" && File.Exists(target), "rename collision damaged files");
                File.Delete(beforeRename);
                using (var file = File.OpenWrite(target)) { file.WriteByte(255); }
                try { await ReplayDownload.Save(video, directory, null, CancellationToken.None, "线性代数 第01讲"); throw new Exception("wrong existing file accepted"); }
                catch (InvalidDataException) { }
                File.Delete(target);
                server.BadRange = true;
                try { await ReplayDownload.Probe(video, CancellationToken.None); throw new Exception("wrong range accepted"); }
                catch (InvalidDataException) { }
            }
            Assert(VideoFileNames.Normalize("课程 第一讲.MP4") == "课程 第一讲.mp4", "extension normalization failed");
            foreach (string invalid in new[] { "", "..", "CON", "AUX.mp4", "LPT1", "第一/讲", "a:b", "test." })
            {
                try { VideoFileNames.Normalize(invalid); throw new Exception("invalid filename accepted: " + invalid); }
                catch (InvalidOperationException) { }
            }
            Console.WriteLine("PASS transfer/rename: retry, pause, changed-name resume, SHA256, duplicate skip, rename collision, filename rules, wrong file/range rejection");
        }

        private static async Task CancellationAndQueueTests(string directory)
        {
            using (var server = new RangeServer { FailFirst = false })
            using (var cancel = new CancellationTokenSource())
            {
                string unrelated = Path.Combine(directory, "other.part"); File.WriteAllText(unrelated, "keep");
                var video = new Replay { FileName = "_901_cancel.mp4", Url = server.Url };
                try { await ReplayDownload.Save(video, directory, new CallbackProgress(p => { if (p.Received > 0) cancel.Cancel(); }), cancel.Token); throw new Exception("cancel did not stop download"); }
                catch (OperationCanceledException) { }
                Assert(ReplayDownload.DiscardPartial(video, directory), "cancel did not find partial");
                Assert(!File.Exists(Path.Combine(directory, video.FileName + ".part")) && File.ReadAllText(unrelated) == "keep", "cancel deleted wrong files");
                File.Delete(unrelated);
            }
            string original = Path.Combine(directory, "原视频.mp4"); File.WriteAllText(original, "video");
            File.WriteAllText(Path.ChangeExtension(original, ".srt"), "subtitle");
            string renamed = VideoFileNames.Rename(original, "改名后");
            Assert(File.Exists(renamed) && File.ReadAllText(Path.ChangeExtension(renamed, ".srt")) == "subtitle", "paired subtitle rename failed");
            File.Delete(renamed); File.Delete(Path.ChangeExtension(renamed, ".srt"));
            DateTime now = DateTime.UtcNow;
            var jobs = new List<CourseJob>();
            var a = new Replay { FileName = "_1_a.mp4", LastUsedUtc = now.AddMinutes(-2), Url = "https://example.invalid/?auth_key=private" };
            var b = new Replay { FileName = "_2_b.mp4", LastUsedUtc = now.AddMinutes(-1) };
            Assert(CourseQueue.Merge(jobs, new[] { b, a }, now.AddMinutes(-30)) == 2 && jobs[0].RecordingFile == a.FileName, "batch playback order lost");
            a.LastUsedUtc = now; Assert(CourseQueue.Merge(jobs, new[] { a }, now.AddMinutes(-30)) == 0 && jobs[0].Number == 1, "refresh duplicated or reordered course");
            Assert(!JsonSerializer.Serialize(jobs).Contains("auth_key"), "signed address leaked to persistent queue");
            using (var cancel = new CancellationTokenSource(300))
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    await HiddenProcess.Run(SubtitlePipeline.ResolveFfmpeg(), new[] { "-hide_banner", "-loglevel", "error", "-re", "-f", "lavfi", "-i", "color=size=32x32:rate=2", "-t", "20", "-f", "null", "-" }, directory, null, cancel.Token);
                    throw new Exception("background process ignored cancellation");
                }
                catch (OperationCanceledException) { }
                Assert(timer.Elapsed.TotalSeconds < 5, "canceled background process did not stop promptly");
            }
            Console.WriteLine("PASS cancel/queue: delete only current partial, paired MP4/SRT rename, playback order, deduplication, no saved tokens");
        }

        private static IEnumerable<Control> Descendants(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                yield return child;
                foreach (Control grandchild in Descendants(child)) yield return grandchild;
            }
        }

        private static void ValidateLayout(Form form)
        {
            using (Graphics graphics = form.CreateGraphics())
            foreach (Control control in Descendants(form))
            {
                if (!control.Visible) continue;
                for (Control parent = control.Parent; parent != null; parent = parent.Parent)
                    if (parent is DataGridView) goto NextControl;
                var label = control as Label;
                var button = control as Button;
                Assert(control.Left >= 0 && control.Top >= 0 && control.Right <= control.Parent.ClientSize.Width + 1 && control.Bottom <= control.Parent.ClientSize.Height + 1,
                    "control outside parent: " + control.GetType().Name + " " + control.Text + " bounds=" + control.Bounds + " parent=" + control.Parent.ClientSize);
                if (control is DataGridView table)
                {
                    foreach (DataGridViewColumn column in table.Columns)
                    {
                        Size header = TextRenderer.MeasureText(graphics, column.HeaderText, table.ColumnHeadersDefaultCellStyle.Font ?? table.Font);
                        Assert(column.Width >= header.Width + 4, "clipped table header: " + column.HeaderText);
                    }
                }
                if (label != null && !String.IsNullOrEmpty(label.Text))
                {
                    Size needed = TextRenderer.MeasureText(graphics, label.Text, label.Font,
                        new Size(Math.Max(1, label.ClientSize.Width), Int32.MaxValue),
                        (label.AutoEllipsis ? TextFormatFlags.SingleLine : TextFormatFlags.WordBreak) | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                    Assert(label.ClientSize.Height >= needed.Height,
                        "clipped label: " + label.Text + " actual=" + label.ClientSize.Height + " required=" + needed.Height);
                }
                if (button != null)
                {
                    Size needed = TextRenderer.MeasureText(graphics, button.Text, button.Font, Size.Empty,
                        TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                    Assert(button.ClientSize.Width >= needed.Width + 4 && button.ClientSize.Height >= needed.Height + 4,
                        "clipped button: " + button.Text);
                    if (button is StudioButton styled && !string.IsNullOrEmpty(styled.Glyph))
                        Assert(button.ClientSize.Width >= needed.Width + button.Height * .62 + 4, "clipped button icon: " + button.Text);
                }
                foreach (Control other in control.Parent.Controls)
                {
                    if (other == control || !other.Visible || other.Width == 0 || other.Height == 0) continue;
                    Assert(!control.Bounds.IntersectsWith(other.Bounds), "overlapping controls: " + control.GetType().Name + "/" + other.GetType().Name);
                }
                NextControl: ;
            }
        }

        private static void Render(string path, int effectiveDpi, bool processing = false)
        {
            using (var form = new MainForm(false))
            {
                var list = (System.ComponentModel.BindingList<CourseJob>)typeof(MainForm).GetField("jobs", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                list.Add(new CourseJob { Number = 1, Name = "线代冲刺 第01讲 · 行列式", RecordingFile = "sample-01.mp4", LastPlayedUtc = DateTime.UtcNow, State = "已完成", Progress = "100%" });
                list.Add(new CourseJob { Number = 2, Name = "线代冲刺 第02讲 · 矩阵", RecordingFile = "sample-02.mp4", Selected = true, LastPlayedUtc = DateTime.UtcNow, State = processing ? "转录中" : "待下载", Progress = processing ? "转录 45%" : "" });
                list.Add(new CourseJob { Number = 3, Name = "线代冲刺 第03讲 · 向量组", RecordingFile = "sample-03.mp4", Selected = true, State = "已暂停", Progress = "进度已保留" });
                list.Add(new CourseJob { Number = 4, Name = "线代冲刺 第04讲 · 线性方程组", RecordingFile = "sample-04.mp4", Selected = true, State = "待下载" });
                form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-3000, -3000); form.ShowInTaskbar = false;
                var course = (Label)typeof(MainForm).GetField("replayName", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                var time = (Label)typeof(MainForm).GetField("replayTime", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                var status = (Label)typeof(MainForm).GetField("status", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                course.Text = "sample-01.mp4";
                time.Text = "最近播放：2026-10-23 15:25:03";
                status.Text = "已识别，可选择保存目录后开始下载。";
                var start = (Button)typeof(MainForm).GetField("start", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                var name = (TextBox)typeof(MainForm).GetField("videoName", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                name.Text = "数学强化 第01讲"; name.Enabled = true;
                start.Enabled = true;
                form.Show(); Application.DoEvents();
                var videoDirectory = (TextBox)typeof(MainForm).GetField("destination", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                var subtitleDirectory = (TextBox)typeof(MainForm).GetField("subtitleDestination", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                videoDirectory.Text = @"C:\Roombox\课程视频";
                subtitleDirectory.Text = @"C:\Roombox\课程字幕";
                using var previewCancellation = new CancellationTokenSource();
                if (processing)
                {
                    typeof(MainForm).GetField("stage", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, "字幕中");
                    typeof(MainForm).GetField("cancel", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, previewCancellation);
                    typeof(MainForm).GetMethod("SetBusy", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, new object[] { true });
                    status.Text = "第 2 项 · 正在转录：线代冲刺 第02讲";
                    ((StudioProgress)typeof(MainForm).GetField("bar", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form)).Value = 450;
                    ((Label)typeof(MainForm).GetField("transfer", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form)).Text = "已完成 1/4 项 · 后台处理，可收起到托盘";
                }
                float nativeDpi;
                using (var graphics = form.CreateGraphics())
                    nativeDpi = graphics.DpiX;
                if (effectiveDpi > 0 && effectiveDpi != nativeDpi)
                {
                    // Emulate a different scale without changing Windows settings.
                    // Native DPI is still tested using the production manifest.
                    float factor = effectiveDpi / nativeDpi;
                    var fonts = Descendants(form).Concat(new Control[] { form }).Select(c => new { Control = c, Font = c.Font }).ToList();
                    form.AutoScaleMode = AutoScaleMode.None; form.MinimumSize = Size.Empty;
                    form.Scale(new SizeF(factor, factor));
                    foreach (var entry in fonts) entry.Control.Font = new Font(entry.Font.FontFamily, entry.Font.Size * factor, entry.Font.Style);
                    form.ClientSize = new Size(MainForm.DesignSize.Width * effectiveDpi / 96, MainForm.DesignSize.Height * effectiveDpi / 96);
                    form.ScaleGridColumns(effectiveDpi / 96F);
                    form.PerformLayout(); Application.DoEvents();
                }
                Console.WriteLine("UI native DPI=" + nativeDpi + ", effective DPI=" + (effectiveDpi > 0 ? effectiveDpi : nativeDpi) + ", client=" + form.ClientSize);
                using (var bitmap = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size)); bitmap.Save(path); }
                ValidateLayout(form);
                var designedSize = form.ClientSize;
                form.MinimumSize = Size.Empty; form.ClientSize = new Size(designedSize.Width * 1040 / 1120, designedSize.Height * 712 / 782);
                Application.DoEvents(); ValidateLayout(form); form.ClientSize = designedSize;
                form.Hide(); form.RestoreWindow(); Application.DoEvents();
                Assert(form.Visible && form.WindowState == FormWindowState.Normal, "tray restore did not show window");
                form.Close();
            }
            Console.WriteLine("PASS UI form creation and rendering");
        }

        private static void PortableStorageTests(string directory)
        {
            string first = Path.Combine(directory, "portable-first"), second = Path.Combine(directory, "portable-moved");
            Directory.CreateDirectory(Path.Combine(first, "课程视频"));
            string video = Path.Combine(first, "课程视频", "测试.mp4"); File.WriteAllText(video, "fixture");
            var job = new CourseJob { Id = "portable", Name = "测试", LocalPath = video, OutputDirectory = Path.GetDirectoryName(video),
                State = "转录中", Selected = true, Replay = new Replay { Url = "https://example.invalid/?auth_key=private" } };
            Assert(PortableStorage.LoadSubtitleDirectory(first) == Path.Combine(first, "课程字幕"), "old settings must get an independent subtitle default");
            Directory.CreateDirectory(Path.Combine(first, "课程字幕"));
            job.SubtitlePath = Path.Combine(first, "课程字幕", "测试.srt"); File.WriteAllText(job.SubtitlePath, "subtitle fixture");
            PortableStorage.SaveSubtitleDirectory(Path.Combine(first, "课程字幕"), first);
            PortableStorage.SaveOutputDirectory(Path.GetDirectoryName(video), first); QueueStore.SaveTo(first, new[] { job });
            Assert(PortableStorage.LoadSubtitleDirectory(first) == Path.Combine(first, "课程字幕"), "saving video settings erased subtitle settings");
            PortableStorage.SaveSubtitleDirectory(Path.Combine(first, "课程字幕"), first);
            Assert(PortableStorage.LoadOutputDirectory(first) == Path.GetDirectoryName(video), "saving subtitle settings erased video settings");
            string json = File.ReadAllText(Path.Combine(first, "data", "queue.json"));
            Assert(!json.Contains("auth_key") && !json.Contains(first.Replace("\\", "\\\\")), "portable queue retained private address or install path");
            Assert(job.LocalPath == video && job.Selected, "saving portable paths mutated active job");
            Directory.Move(first, second);
            var loaded = QueueStore.LoadFrom(second).Single();
            Assert(File.Exists(loaded.LocalPath) && loaded.State == "已暂停" && !loaded.Selected, "moved portable queue did not restore paths/state");
            Assert(File.Exists(loaded.SubtitlePath) && PortableStorage.LoadSubtitleDirectory(second) == Path.Combine(second, "课程字幕"), "independent subtitle path did not follow the portable folder");
            Assert(PortableStorage.LoadOutputDirectory(second) == Path.Combine(second, "课程视频"), "moved output preference did not follow portable folder");
            string external = Path.Combine(directory, "external-video.mp4");
            Assert(PortableStorage.StorePath(external, second) == external, "external course path should stay absolute");
            Assert(PortableStorage.StorePath(second + "-other\\test.mp4", second) == second + "-other\\test.mp4", "sibling directory treated as portable child");
            Assert(PortableStorage.LoadOutputDirectory(Path.Combine(directory, "new-install")) == Path.Combine(directory, "new-install", "课程视频"), "new install should default to bundled courses folder");
            File.Delete(Path.Combine(second, "课程视频", "测试.mp4")); Directory.Delete(Path.Combine(second, "课程视频"));
            File.Delete(Path.Combine(second, "课程字幕", "测试.srt")); Directory.Delete(Path.Combine(second, "课程字幕"));
            File.Delete(Path.Combine(second, "data", "queue.json")); File.Delete(Path.Combine(second, "data", "settings.json"));
            Directory.Delete(Path.Combine(second, "data")); Directory.Delete(second);
            Console.WriteLine("PASS portable storage: moved paths/preferences, preserved external paths, resumed state, no private URL, no live-job mutation");
        }

        private static async Task IndependentSubtitleTests(string directory)
        {
            string sandbox = Path.Combine(directory, "independent-subtitles");
            string videos = Path.Combine(sandbox, "视频 中文"), subtitles = Path.Combine(sandbox, "字幕 单独"), sourceFolder = Path.Combine(sandbox, "原字幕");
            Directory.CreateDirectory(videos); Directory.CreateDirectory(subtitles); Directory.CreateDirectory(sourceFolder);
            const string captions = "1\r\n00:00:00,100 --> 00:00:02,500\r\n独立目录的中文字幕测试。\r\n";
            try
            {
                string video = Path.Combine(videos, "第一课.mp4"); File.WriteAllText(video, "test video");
                string adjacent = Path.ChangeExtension(video, ".srt"); File.WriteAllText(adjacent, captions);
                string separate = SubtitleFiles.Prepare(video, subtitles);
                Assert(Path.GetDirectoryName(separate) == subtitles && File.ReadAllText(separate) == captions && File.Exists(adjacent), "legacy subtitles were not safely reused into independent folder");
                string renamed = VideoFileNames.Rename(video, "第一课 改名", separate);
                string renamedSubtitle = SubtitleFiles.TargetPath(renamed, subtitles);
                Assert(File.Exists(renamed) && File.Exists(renamedSubtitle) && !File.Exists(separate), "rename did not pair video with separate SRT");
                string collision = Path.Combine(subtitles, "已存在.srt"); File.WriteAllText(collision, captions);
                try { VideoFileNames.Rename(renamed, "已存在", renamedSubtitle); throw new Exception("separate subtitle collision was overwritten"); } catch (IOException) { }
                Assert(File.Exists(renamed) && File.Exists(renamedSubtitle) && File.ReadAllText(collision) == captions, "rename collision damaged files");
                string other = Path.Combine(sourceFolder, "different.srt"); File.WriteAllText(other, captions + "different");
                try { SubtitleFiles.Prepare(renamed, subtitles, other); throw new Exception("different existing subtitle accepted"); } catch (IOException) { }
                Assert(File.ReadAllText(renamedSubtitle) == captions, "subtitle conflict changed target");
                string invalid = Path.Combine(videos, "invalid.mp4"); File.WriteAllText(invalid, "test video");
                File.WriteAllText(SubtitleFiles.TargetPath(invalid, subtitles), "bad");
                try { SubtitleFiles.Prepare(invalid, subtitles); throw new Exception("invalid existing subtitle accepted"); } catch (IOException) { }

                // Exercise the real burn pipeline with an existing SRT so no
                // speech model needs to load and no user video is touched.
                string burnVideo = Path.Combine(videos, "烧录验证.mp4");
                string ffmpeg = SubtitlePipeline.ResolveFfmpeg();
                await HiddenProcess.Run(ffmpeg, new[] { "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "color=size=640x360:rate=10:color=0x204450", "-t", "3", "-c:v", "libx264", "-pix_fmt", "yuv420p", burnVideo }, sandbox, null, CancellationToken.None);
                string source = Path.Combine(sourceFolder, "烧录验证.srt"); File.WriteAllText(source, captions);
                string before = Hash(File.ReadAllBytes(burnVideo));
                await SubtitlePipeline.Run(burnVideo, null, CancellationToken.None, subtitles, source);
                string burnedSrt = SubtitleFiles.TargetPath(burnVideo, subtitles);
                Assert(File.Exists(burnedSrt) && File.ReadAllText(burnedSrt) == captions && !File.Exists(Path.ChangeExtension(burnVideo, ".srt")), "burn pipeline did not keep SRT exclusively in selected folder");
                Assert(Hash(File.ReadAllBytes(burnVideo)) != before && Math.Abs(Mp4Info.Duration(burnVideo) - 3) < .2, "burned video was not safely replaced with matching duration");
                Assert(!Directory.GetFiles(videos, "*.subtitle-work.mp4").Any() && !Directory.GetFiles(subtitles, "*.srt.work").Any(), "unfinished media outputs remain");
                Assert((File.GetAttributes(burnedSrt) & FileAttributes.Encrypted) == 0, "published subtitle retained temp EFS encryption");
                Console.WriteLine("PASS independent SRT: legacy reuse, different-folder rename/collision, invalid/conflicting captions, real background burn, UTF-8 publication");
            }
            finally
            {
                if (Path.GetDirectoryName(Path.GetFullPath(sandbox)) != Path.GetFullPath(directory)) throw new Exception("test cleanup path escaped sandbox");
                Directory.Delete(sandbox, true);
            }
        }

        private static void PreviewSmoke(bool live, string directory)
        {
            string source = live ? ReplayDiscovery.Find().First().Url : Path.Combine(directory, "preview-fixture.mp4");
            if (!live) HiddenProcess.Run(SubtitlePipeline.ResolveFfmpeg(),
                new[] { "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "color=size=128x72:rate=10", "-t", "12", "-c:v", "libx264", "-pix_fmt", "yuv420p", source },
                directory, null, CancellationToken.None).GetAwaiter().GetResult();
            using var window = new Form { ClientSize = new Size(640, 360), ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000) };
            var panel = new Panel { Dock = DockStyle.Fill }; window.Controls.Add(panel); window.Show(); Application.DoEvents();
            using (var player = new MpvSession(panel.Handle, source, 0, true))
            {
                var timer = System.Diagnostics.Stopwatch.StartNew(); double last = 0;
                while (timer.Elapsed.TotalSeconds < 25)
                {
                    Application.DoEvents(); Thread.Sleep(100); double? position = player.Position;
                    if (position.HasValue) last = position.Value;
                    if (last >= 9.5) break;
                }
                Assert(last >= 9.5 && last <= 10.5, "10-second preview did not play or stop correctly: " + last);
            }
            window.Close(); Console.WriteLine("PASS native 10-second " + (live ? "online" : "local") + " preview, silent/offscreen QA");
        }

        [STAThread]
        private static int Main(string[] args)
        {
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            int assetIndex = Array.IndexOf(args, "--export-assets");
            if (assetIndex >= 0)
            {
                if (assetIndex + 1 >= args.Length) throw new ArgumentException("--export-assets requires an output directory");
                IconArtwork.Export(args[assetIndex + 1]); return 0;
            }
            string root = AppDomain.CurrentDomain.BaseDirectory;
            string directory = Path.Combine(root, "验证 空格-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(directory);
                if (!args.Contains("--ui-only"))
                {
                    DiscoveryTests();
                    TransferTests(directory).GetAwaiter().GetResult();
                    CancellationAndQueueTests(directory).GetAwaiter().GetResult();
                    PortableStorageTests(directory);
                    IndependentSubtitleTests(directory).GetAwaiter().GetResult();
                }
                Render(Path.Combine(root, "ui-preview.png"), 0);
                if (!args.Contains("--native-only"))
                {
                    Render(Path.Combine(root, "ui-preview-150.png"), 144);
                    Render(Path.Combine(root, "ui-preview-100.png"), 96);
                }
                Render(Path.Combine(root, "ui-transcribing.png"), 0, true);
                using (var preview = new PreviewForm("unused-for-render", "线代冲刺 第02讲", autoPlay: false))
                {
                    preview.StartPosition = FormStartPosition.Manual; preview.Location = new Point(-4000, -4000); preview.ShowInTaskbar = false;
                    preview.Show(); Application.DoEvents();
                    using var bitmap = new Bitmap(preview.Width, preview.Height); preview.DrawToBitmap(bitmap, new Rectangle(Point.Empty, preview.Size));
                    bitmap.Save(Path.Combine(root, "ui-video-preview.png"));
                    ValidateLayout(preview); preview.Close();
                }
                if (args.Contains("--preview-smoke")) PreviewSmoke(false, directory);
                if (args.Contains("--live-preview")) PreviewSmoke(true, directory);
                if (args.Contains("--live"))
                {
                    Replay live = ReplayDiscovery.Find().First();
                    long size = ReplayDownload.Probe(live, CancellationToken.None).GetAwaiter().GetResult();
                    Console.WriteLine("PASS live cache and HTTP 206 MP4 probe: " + live.FileName + " (" + size + " bytes)");
                }
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(ReplayDownload.UserMessage(error)); return 1; }
            finally
            {
                // Remove only this test's own known files; never recurse.
                foreach (string path in Directory.GetFiles(directory)) File.Delete(path);
                Directory.Delete(directory);
            }
        }
    }
}
