using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace RoomboxDownloader
{
    internal sealed class MediaProgress
    {
        public string Stage;
        public string Message;
        public double? Fraction;
    }

    internal static class HiddenProcess
    {
        public static async Task Run(string executable, IEnumerable<string> arguments, string workingDirectory,
            Action<string> output, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardError = true, RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = workingDirectory };
            start.Environment["PYTHONIOENCODING"] = "utf-8";
            start.Environment["PYTHONUTF8"] = "1";
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            using var process = new Process { StartInfo = start };
            if (!process.Start()) throw new IOException("无法启动后台处理程序。");
            using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch { } });
            var errors = new Queue<string>();
            async Task Drain(StreamReader reader)
            {
                char[] chars = new char[2048]; var line = new StringBuilder();
                while (true)
                {
                    int count = await reader.ReadAsync(chars.AsMemory(), token).ConfigureAwait(false);
                    if (count == 0) break;
                    for (int i = 0; i < count; i++)
                    {
                        if (chars[i] is '\r' or '\n')
                        {
                            if (line.Length == 0) continue;
                            string text = line.ToString(); line.Clear();
                            lock (errors) { errors.Enqueue(text); while (errors.Count > 8) errors.Dequeue(); }
                            output?.Invoke(text);
                        }
                        else if (line.Length < 8192) line.Append(chars[i]);
                    }
                }
                if (line.Length > 0) output?.Invoke(line.ToString());
            }
            try
            {
                await Task.WhenAll(Drain(process.StandardOutput), Drain(process.StandardError), process.WaitForExitAsync(token)).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (process.ExitCode != 0)
                {
                    string detail; lock (errors) detail = String.Join("\n", errors);
                    throw new IOException(Path.GetFileName(executable) + " 后台处理失败：" + detail);
                }
            }
            catch
            {
                try { if (!process.HasExited) process.Kill(true); } catch { }
                try { await process.WaitForExitAsync().ConfigureAwait(false); } catch { }
                token.ThrowIfCancellationRequested();
                throw;
            }
        }

        [DllImport("shell32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr handle);
        public static string[] SplitArguments(string arguments)
        {
            IntPtr array = CommandLineToArgvW("engine " + (arguments ?? ""), out int count);
            if (array == IntPtr.Zero) throw new InvalidOperationException("无法解析字幕引擎高级参数。");
            try { return Enumerable.Range(1, count - 1).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(array, i * IntPtr.Size))).ToArray(); }
            finally { LocalFree(array); }
        }
    }

    internal static class Mp4Info
    {
        private static uint Big32(byte[] b, int i) => ((uint)b[i] << 24) | ((uint)b[i + 1] << 16) | ((uint)b[i + 2] << 8) | b[i + 3];
        private static ulong Big64(byte[] b, int i) => ((ulong)Big32(b, i) << 32) | Big32(b, i + 4);
        public static double Duration(string path)
        {
            using var file = File.OpenRead(path);
            byte[] header = new byte[16]; bool ftyp = false;
            while (file.Position + 8 <= file.Length)
            {
                long start = file.Position; file.ReadExactly(header, 0, 8);
                long size = Big32(header, 0); int headerSize = 8;
                if (size == 1) { file.ReadExactly(header, 8, 8); size = checked((long)Big64(header, 8)); headerSize = 16; }
                if (size == 0) size = file.Length - start;
                if (size < headerSize || size > file.Length - start) throw new InvalidDataException("MP4 文件结构不完整。");
                string type = Encoding.ASCII.GetString(header, 4, 4);
                if (type == "ftyp") ftyp = true;
                if (type == "moov")
                {
                    if (size > 128 * 1024 * 1024) throw new InvalidDataException("视频索引过大。");
                    byte[] data = new byte[size - headerSize]; file.ReadExactly(data);
                    for (int i = 0; i + 8 <= data.Length;)
                    {
                        int child = checked((int)Big32(data, i));
                        if (child < 8 || i + child > data.Length) throw new InvalidDataException("视频索引不完整。");
                        if (Encoding.ASCII.GetString(data, i + 4, 4) == "mvhd")
                        {
                            int version = data[i + 8];
                            double scale = Big32(data, i + (version == 0 ? 20 : 28));
                            double ticks = version == 0 ? Big32(data, i + 24) : Big64(data, i + 32);
                            if (!ftyp || scale <= 0 || ticks <= 0) throw new InvalidDataException("无法读取视频时长。");
                            return ticks / scale;
                        }
                        i += child;
                    }
                }
                file.Position = start + size;
            }
            throw new InvalidDataException("未找到 MP4 视频索引。");
        }
    }

    internal static class SubtitleFiles
    {
        internal static string TargetPath(string video, string directory)
            => Path.Combine(Path.GetFullPath(directory), Path.GetFileNameWithoutExtension(video) + ".srt");

        internal static string FindExisting(string video, string knownPath = null)
        {
            if (!string.IsNullOrEmpty(knownPath) && File.Exists(knownPath)) return knownPath;
            string adjacent = Path.ChangeExtension(video, ".srt");
            return File.Exists(adjacent) ? adjacent : null;
        }

        // Keep old subtitles in place; copy valid text into the requested output
        // folder without carrying temp-file EFS attributes or overwriting files.
        internal static string Prepare(string video, string directory, string knownPath = null)
        {
            string target = TargetPath(video, directory);
            string source = FindExisting(video, knownPath);
            if (File.Exists(target))
            {
                if (!SubtitlePipeline.HasSubtitles(target)) throw new IOException("字幕目录中已有同名文件，但内容无效；请另存或重命名后再试。");
                if (source != null && !string.Equals(Path.GetFullPath(source), target, StringComparison.OrdinalIgnoreCase)
                    && File.ReadAllText(source) != File.ReadAllText(target))
                    throw new IOException("字幕目录中已有不同内容的同名字幕，请更换字幕目录或视频名称。");
            }
            else if (source != null)
            {
                if (!SubtitlePipeline.HasSubtitles(source)) throw new IOException("已有课程字幕内容无效，请检查后再试。");
                Publish(File.ReadAllText(source), target);
            }
            return target;
        }

        internal static void Publish(string text, string target)
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(target)); Directory.CreateDirectory(directory);
            string publishing = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".srt.work");
            try
            {
                using (var stream = new FileStream(publishing, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(true))) writer.Write(text);
                File.Move(publishing, target);
            }
            finally { if (File.Exists(publishing)) File.Delete(publishing); }
        }
    }

    internal static class SubtitlePipeline
    {
        internal const string SubtitleEditExe = @"D:\Subtitle Edit\SubtitleEdit.exe";
        private static string WorkRoot => Path.Combine(QueueStore.DataDirectory, "work");
        private static void CleanupWork(string directory)
        {
            string full = Path.GetFullPath(directory), root = Path.GetFullPath(WorkRoot) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !Guid.TryParseExact(Path.GetFileName(full), "N", out _))
                throw new InvalidOperationException("临时目录校验失败，未执行清理。");
            if (Directory.Exists(full)) Directory.Delete(full, true);
        }

        internal static bool HasSubtitles(string path)
        {
            return File.Exists(path) && new FileInfo(path).Length > 10 && File.ReadAllText(path).Contains(" --> ");
        }

        internal static string ResolveFfmpeg()
        {
            const string executable = "ffmpeg.exe";
            string bundled = Path.Combine(Path.GetDirectoryName(SubtitleEditExe), "ffmpeg", executable);
            if (File.Exists(bundled)) return bundled;

            string searchPath = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string entry in searchPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string directory = entry.Trim().Trim('"');
                if (!Path.IsPathFullyQualified(directory)) continue;
                string candidate = Path.Combine(directory, executable);
                if (File.Exists(candidate)) return candidate;
            }

            throw new FileNotFoundException("未找到 FFmpeg。请将 ffmpeg.exe 放入 " + Path.GetDirectoryName(bundled) + "，或将 FFmpeg 所在目录加入 PATH。", executable);
        }

        public static async Task Run(string video, IProgress<MediaProgress> progress, CancellationToken token,
            string subtitleDirectory = null, string existingSubtitlePath = null)
        {
            token.ThrowIfCancellationRequested();
            string seDirectory = Path.GetDirectoryName(SubtitleEditExe);
            string ffmpeg = ResolveFfmpeg();
            string engineDirectory = Path.Combine(seDirectory, "SpeechToText", "Purfview-Faster-Whisper-XXL");
            string engine = Path.Combine(engineDirectory, "faster-whisper-xxl.exe");
            foreach (string required in new[] { SubtitleEditExe, engine })
                if (!File.Exists(required)) throw new FileNotFoundException("未找到所需的本地字幕组件：" + required);
            using JsonDocument settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(seDirectory, "Settings.json")));
            JsonElement stt = settings.RootElement.GetProperty("Tools").GetProperty("AudioToText");
            if (!(stt.GetProperty("WhisperChoice").GetString() ?? "").Contains("Faster-Whisper-XXL", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("当前仅支持已经安装的 Purfview Faster Whisper XXL，请在 Subtitle Edit 中选择该引擎。");
            string model = stt.GetProperty("WhisperModel").GetString(), language = stt.GetProperty("WhisperLanguageCode").GetString();
            string modelDirectory = Path.Combine(engineDirectory, "_models");
            if (!File.Exists(Path.Combine(modelDirectory, "faster-whisper-" + model, "model.bin")))
                throw new FileNotFoundException("未找到当前配置的本地模型：" + model + "。请先在 Subtitle Edit 中下载模型。");
            double duration = Mp4Info.Duration(video);
            string srt = SubtitleFiles.Prepare(video, subtitleDirectory ?? Path.GetDirectoryName(video), existingSubtitlePath);
            string work = Path.Combine(WorkRoot, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(work);
            string burned = Path.Combine(Path.GetDirectoryName(video), "." + Guid.NewGuid().ToString("N") + ".subtitle-work.mp4");
            void Report(string stage, string message, double? fraction = null) => progress?.Report(new MediaProgress { Stage = stage, Message = message, Fraction = fraction });
            Action<string> FfmpegProgress(string stage) => line => {
                if (line.StartsWith("out_time_us=") && Double.TryParse(line.Substring(12), CultureInfo.InvariantCulture, out double micros))
                    Report(stage, stage + "……", Math.Clamp(micros / 1000000 / duration, 0, 1));
            };
            try
            {
                if (!HasSubtitles(srt))
                {
                    if (File.Exists(srt)) throw new IOException("已有同名字幕但内容无效，请先另存该文件后重试。");
                    string wave = Path.Combine(work, "audio.wav");
                    Report("提取音频", "正在后台提取音频……", 0);
                    await HiddenProcess.Run(ffmpeg, new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-i", video, "-vn", "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", "-progress", "pipe:1", "-y", wave }, work, FfmpegProgress("提取音频"), token);
                    Report("转录中", "Faster Whisper XXL · " + model + " · " + language + "，正在加载模型……");
                    var args = new List<string> { wave };
                    args.AddRange(HiddenProcess.SplitArguments(stt.GetProperty("CommandLineParameterPurfviewFasterWhisperXxl").GetString()));
                    args.AddRange(new[] { "--model", model, "--model_dir", modelDirectory, "--language", language, "--output_dir", work,
                        "--output_format", "srt", "--beep_off", "--print_progress" });
                    await HiddenProcess.Run(engine, args, engineDirectory, line => {
                        Match percent = Regex.Match(line, @"(?:^|\s)(\d{1,3})%\s*\|");
                        if (percent.Success) Report("转录中", "正在后台转录中文语音……", Math.Clamp(Int32.Parse(percent.Groups[1].Value) / 100.0, 0, 1));
                    }, token);
                    string raw = Path.Combine(work, "audio.srt");
                    if (!HasSubtitles(raw)) throw new InvalidDataException("字幕引擎没有生成有效字幕。请检查模型或音频后重试。");
                    token.ThrowIfCancellationRequested();
                    Report("后处理中", "正在应用 Subtitle Edit 的现有后处理与波形时间修正……");
                    string processed = await Task.Run(() => SubtitleEditLibraries.Open(SubtitleEditExe).PostProcess(raw, wave, seDirectory, settings.RootElement), token);
                    token.ThrowIfCancellationRequested();
                    string captions = Path.Combine(work, "processed.srt");
                    File.WriteAllText(captions, processed, new UTF8Encoding(true));
                    if (!HasSubtitles(captions)) throw new InvalidDataException("后处理后的字幕为空，未替换原视频。");
                    SubtitleFiles.Publish(processed, srt);
                }
                File.Copy(srt, Path.Combine(work, "captions.srt"));
                string filter = "subtitles=filename=captions.srt:force_style='Fontname=Microsoft YaHei,Fontsize=20,Outline=1.5,Shadow=0,MarginV=18'";
                async Task Encode(bool hardware)
                {
                    var args = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin", "-i", video, "-map", "0:v:0", "-map", "0:a?", "-vf", filter };
                    args.AddRange(hardware ? new[] { "-c:v", "h264_nvenc", "-preset", "p4", "-cq", "23", "-b:v", "0" } : new[] { "-c:v", "libx264", "-preset", "veryfast", "-crf", "20" });
                    args.AddRange(new[] { "-pix_fmt", "yuv420p", "-c:a", "copy", "-movflags", "+faststart", "-progress", "pipe:1", "-y", burned });
                    await HiddenProcess.Run(ffmpeg, args, work, FfmpegProgress("烧录中"), token);
                }
                Report("烧录中", "正在后台烧录字幕……", 0);
                try { await Encode(true); }
                catch (IOException) when (!token.IsCancellationRequested)
                { Report("烧录中", "硬件编码不可用，已切换 CPU 烧录……", 0); await Encode(false); }
                token.ThrowIfCancellationRequested();
                double outputDuration = Mp4Info.Duration(burned);
                if (Math.Abs(outputDuration - duration) > Math.Max(2, duration * 0.001)) throw new InvalidDataException("字幕版视频时长校验失败，原视频已保留。");
                // Successful, verified replacement is the only point at which the
                // original is removed. An interrupted encode can never replace it.
                File.Replace(burned, video, null, true);
                Report("已完成", "字幕已烧录，已保留同名 MP4 和 SRT。", 1);
            }
            finally
            {
                if (File.Exists(burned)) File.Delete(burned);
                CleanupWork(work);
            }
        }
    }
}
