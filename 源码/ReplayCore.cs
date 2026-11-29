using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace RoomboxDownloader
{
    public sealed class Replay
    {
        public string FileName;
        internal string Url;
        internal long SignatureStamp;
        public DateTime LastUsedUtc;
        public DateTime CreatedUtc;
        public override string ToString() { return FileName; }
    }

    public static class ReplayDiscovery
    {
        private static readonly Regex Address = new Regex(
            @"https://monitor-[a-z0-9-]+\.roombox\.xdf\.cn/[^\x00-\x20""<>?]+\.mp4\?auth_key=[0-9]+-[a-fA-F0-9]+-[0-9]+-[a-fA-F0-9]{32}",
            RegexOptions.Compiled);

        public static List<Replay> Find()
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RoomboxData");
            string config = Path.Combine(root, "main_config.ini");
            if (!File.Exists(config)) throw new InvalidOperationException("未找到云教室记录，请先登录并播放目标回放。");
            Match uid = Regex.Match(Encoding.UTF8.GetString(ReadShared(config)), @"(?m)^LastUid=(\d+)");
            if (!uid.Success) throw new InvalidOperationException("请先登录云教室并播放目标回放。");
            string cache = Path.Combine(root, "Cache", uid.Groups[1].Value, "Cache", "Cache_Data");
            if (!Directory.Exists(cache)) throw new InvalidOperationException("尚未找到回放缓存，请播放约 10～30 秒后重新识别。");
            var snapshots = new Dictionary<string, byte[]>();
            foreach (string path in Directory.GetFiles(cache, "data_*"))
                snapshots[Path.GetFileName(path)] = ReadShared(path);
            return Parse(snapshots, DateTime.UtcNow);
        }

        private static byte[] ReadShared(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var buffer = new MemoryStream()) { stream.CopyTo(buffer); return buffer.ToArray(); }
        }

        private static DateTime CacheTime(byte[] data, int offset, DateTime now)
        {
            try
            {
                DateTime value = DateTime.FromFileTimeUtc(checked(BitConverter.ToInt64(data, offset) * 10));
                if (value.Year >= 2000 && value <= now.AddMinutes(1)) return value;
            }
            catch (ArgumentException) { }
            catch (OverflowException) { }
            return DateTime.MinValue;
        }

        // Parse only live EntryStore keys, then verify each ranking node's
        // back-reference. Old, deleted cache entries must not become a target.
        internal static List<Replay> Parse(IDictionary<string, byte[]> snapshots, DateTime now)
        {
            var entries = new Dictionary<string, Replay>();
            foreach (var file in snapshots)
            {
                byte[] data = file.Value;
                int fileNumber;
                if (data.Length < 8192 || BitConverter.ToInt32(data, 12) != 256 ||
                    !file.Key.StartsWith("data_") || !Int32.TryParse(file.Key.Substring(5), out fileNumber)) continue;
                string text = Encoding.GetEncoding(28591).GetString(data);
                foreach (Match match in Address.Matches(text))
                {
                    if (match.Index < 8192) continue;
                    int start = 8192 + ((match.Index - 8192) / 256) * 256;
                    if (start + 96 > data.Length || BitConverter.ToInt32(data, start + 20) != 0) continue;
                    int keyLength = BitConverter.ToInt32(data, start + 32);
                    if (keyLength <= 0 || keyLength > 928 || match.Index < start + 96 ||
                        match.Index + match.Length > start + 96 + keyLength || start + 96 + keyLength > data.Length) continue;
                    DateTime created = CacheTime(data, start + 24, now);
                    DateTime seen = DateTime.MinValue;
                    uint ranking = BitConverter.ToUInt32(data, start + 8);
                    string rankFile = "data_" + ((ranking >> 16) & 255);
                    int rankOffset = 8192 + (int)(ranking & 65535) * 36;
                    byte[] ranks;
                    if ((ranking & 0x80000000) != 0 && ((ranking >> 28) & 7) == 1 && snapshots.TryGetValue(rankFile, out ranks) &&
                        rankOffset + 36 <= ranks.Length && BitConverter.ToInt32(ranks, 12) == 36)
                    {
                        uint contents = BitConverter.ToUInt32(ranks, rankOffset + 24);
                        if ((contents & 0x80000000) != 0 && ((contents >> 28) & 7) == 2 &&
                            ((contents >> 16) & 255) == fileNumber && (contents & 65535) == (start - 8192) / 256)
                            seen = CacheTime(ranks, rankOffset, now);
                    }
                    var uri = new Uri(match.Value);
                    long stamp = Int64.Parse(Regex.Match(match.Value, @"auth_key=(\d+)").Groups[1].Value);
                    Replay item;
                    if (!entries.TryGetValue(uri.AbsolutePath, out item))
                    {
                        item = new Replay { FileName = Path.GetFileName(uri.AbsolutePath), Url = match.Value,
                            SignatureStamp = stamp, CreatedUtc = created, LastUsedUtc = seen };
                        entries[uri.AbsolutePath] = item;
                    }
                    else
                    {
                        if (stamp > item.SignatureStamp) { item.SignatureStamp = stamp; item.Url = match.Value; }
                        if (seen > item.LastUsedUtc) item.LastUsedUtc = seen;
                        if (created > item.CreatedUtc) item.CreatedUtc = created;
                    }
                }
            }
            return entries.Values.OrderByDescending(x => x.LastUsedUtc).ThenByDescending(x => x.CreatedUtc).ToList();
        }

        public static Replay SelectRecent(IList<Replay> videos, DateTime now)
        {
            var ordered = videos.OrderByDescending(x => x.LastUsedUtc).ToList();
            if (ordered.Count == 0) throw new InvalidOperationException("未识别到回放，请先在云教室播放目标课程约 10～30 秒，再点“重新识别”。");
            Replay video = ordered[0];
            if (video.LastUsedUtc == DateTime.MinValue || (now - video.LastUsedUtc).TotalMinutes > 15 || video.LastUsedUtc > now.AddMinutes(1))
                throw new InvalidOperationException("最近 15 分钟内没有可靠的播放记录。请播放目标回放一小段，再点“重新识别”。");
            if (ordered.Count > 1 && Math.Abs((video.LastUsedUtc - ordered[1].LastUsedUtc).TotalSeconds) < 2)
                throw new InvalidOperationException("两段回放的播放时间过于接近。请只播放目标回放一小段，再重新识别。");
            return video;
        }
    }

    public sealed class DownloadProgress
    {
        public long Received;
        public long Total;
        public double Speed;
        public string Message;
    }

    public sealed class DownloadResult
    {
        public string FilePath;
        public long Bytes;
        public bool AlreadyExists;
    }

    internal sealed class VideoRange
    {
        public byte[] Data;
        public long Total;
    }

    public static class VideoFileNames
    {
        public static string Normalize(string input)
        {
            string name = (input ?? "").Trim();
            if (name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            if (String.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("请填写视频名称。");
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidOperationException("视频名称不能包含这些字符：\\ / : * ? \" < > |。");
            if (name.EndsWith(".") || name.EndsWith(" "))
                throw new InvalidOperationException("视频名称不能以句点或空格结尾。");
            if (Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", RegexOptions.IgnoreCase))
                throw new InvalidOperationException("这个名称是 Windows 保留名称，请换一个视频名称。");
            if (name.Length > 180) throw new InvalidOperationException("视频名称过长，请控制在 180 个字符以内。");
            return name + ".mp4";
        }

        public static string Rename(string existingPath, string input, string subtitlePath = null)
        {
            if (String.IsNullOrEmpty(existingPath) || !File.Exists(existingPath))
                throw new FileNotFoundException("未找到刚下载的视频，可能已被移动。请打开保存目录查看。");
            string target = Path.Combine(Path.GetDirectoryName(existingPath), Normalize(input));
            if (String.Equals(existingPath, target, StringComparison.OrdinalIgnoreCase)) return existingPath;
            if (File.Exists(target)) throw new IOException("保存目录里已有这个名称的文件，请换一个名称。");
            string oldSubtitle = subtitlePath ?? Path.ChangeExtension(existingPath, ".srt");
            string newSubtitle = Path.Combine(Path.GetDirectoryName(oldSubtitle), Path.GetFileNameWithoutExtension(target) + ".srt");
            bool hasSubtitle = File.Exists(oldSubtitle);
            if (hasSubtitle && File.Exists(newSubtitle)) throw new IOException("保存目录里已有这个名称的字幕，请换一个名称。");
            File.Move(existingPath, target);
            try { if (hasSubtitle) File.Move(oldSubtitle, newSubtitle); }
            catch { File.Move(target, existingPath); throw; }
            return target;
        }
    }

    public static class ReplayDownload
    {
        private const int ChunkSize = 8 * 1024 * 1024;

        public static bool DiscardPartial(Replay video, string directory)
        {
            if (video == null || String.IsNullOrWhiteSpace(video.FileName) || Path.GetFileName(video.FileName) != video.FileName)
                throw new InvalidOperationException("无法确定当前课程的下载片段。");
            string partial = Path.Combine(Path.GetFullPath(directory), video.FileName + ".part");
            if (!File.Exists(partial)) return false;
            File.Delete(partial);
            return true;
        }

        private static HttpClient CreateClient()
        {
            return new HttpClient { Timeout = TimeSpan.FromSeconds(90), MaxResponseContentBufferSize = ChunkSize };
        }

        private static async Task<VideoRange> ReadRange(HttpClient client, string url, long start, long end,
            long expectedTotal, IProgress<DownloadProgress> progress, CancellationToken cancel)
        {
            for (int attempt = 1; ; attempt++)
            {
                cancel.ThrowIfCancellationRequested();
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Get, url))
                    {
                        request.Headers.Range = new RangeHeaderValue(start, end);
                        // Bounded buffering covers body timeout and cancellation;
                        // it also rejects a server that ignores Range with a huge body.
                        using (HttpResponseMessage response = await client.SendAsync(request, cancel).ConfigureAwait(false))
                        {
                            int status = (int)response.StatusCode;
                            if (status == 401 || status == 403)
                                throw new InvalidOperationException("播放地址已失效或不可用，请重新进入该节回放，再重新识别。");
                            if (status == 429 || status >= 500) throw new HttpRequestException("服务器暂时不可用（HTTP " + status + "）。");
                            if (status != 206) throw new InvalidOperationException("服务器未返回视频分段（HTTP " + status + "）。");
                            var range = response.Content.Headers.ContentRange;
                            if (range == null || range.From != start || range.To != end || !range.Length.HasValue ||
                                (expectedTotal > 0 && range.Length.Value != expectedTotal))
                                throw new InvalidDataException("视频分段范围不一致，已停止下载。");
                            byte[] data = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                            if (data.LongLength != end - start + 1) throw new IOException("视频分段接收不完整。");
                            return new VideoRange { Data = data, Total = range.Length.Value };
                        }
                    }
                }
                catch (Exception error)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (attempt >= 3 || !(error is HttpRequestException || error is TaskCanceledException || error is IOException)) throw;
                    if (progress != null) progress.Report(new DownloadProgress { Message = "连接中断，正在重试（" + attempt + "/3）……" });
                }
                await Task.Delay(1000, cancel).ConfigureAwait(false);
            }
        }

        private static void CheckHeader(byte[] sample)
        {
            if (sample.Length < 12 || Encoding.ASCII.GetString(sample, 4, 4) != "ftyp")
                throw new InvalidDataException("收到的内容不是标准 MP4 视频。");
        }

        private static void CheckPrefix(Stream stream, byte[] sample)
        {
            stream.Position = 0;
            int count = (int)Math.Min(stream.Length, sample.Length);
            byte[] prefix = new byte[count];
            int received = 0;
            while (received < count)
            {
                int read = stream.Read(prefix, received, count - received);
                if (read == 0) throw new IOException("读取已有文件失败。");
                received += read;
            }
            for (int i = 0; i < count; i++)
                if (prefix[i] != sample[i]) throw new InvalidDataException("同名文件与当前视频不匹配，请更换保存目录或先将该文件另存。");
        }

        public static async Task<long> Probe(Replay video, CancellationToken cancel)
        {
            using (var client = CreateClient())
            {
                VideoRange range = await ReadRange(client, video.Url, 0, 4095, 0, null, cancel).ConfigureAwait(false);
                CheckHeader(range.Data);
                return range.Total;
            }
        }

        public static async Task<DownloadResult> Save(Replay video, string directory, IProgress<DownloadProgress> progress, CancellationToken cancel, string outputName = null)
        {
            string fileName = VideoFileNames.Normalize(outputName ?? video.FileName);
            if (Path.GetFileName(video.FileName) != video.FileName) throw new InvalidOperationException("视频文件名无效。");
            using (var client = CreateClient())
            {
                VideoRange probe = await ReadRange(client, video.Url, 0, 4095, 0, progress, cancel).ConfigureAwait(false);
                CheckHeader(probe.Data);
                cancel.ThrowIfCancellationRequested();
                string targetDirectory = Path.GetFullPath(directory);
                Directory.CreateDirectory(targetDirectory);
                string target = Path.Combine(targetDirectory, fileName);
                long expected = probe.Total;
                if (File.Exists(target))
                {
                    using (var existing = File.OpenRead(target))
                    {
                        if (existing.Length != expected) throw new IOException("已有同名文件但大小不同，请更换目录或先将该文件另存。");
                        CheckPrefix(existing, probe.Data);
                    }
                    return new DownloadResult { FilePath = target, Bytes = expected, AlreadyExists = true };
                }
                // Keep partials keyed by recording ID, so editing the desired
                // name between pauses does not discard the existing download.
                string partial = Path.Combine(targetDirectory, video.FileName + ".part");
                using (var destination = new FileStream(partial, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read))
                {
                    if (destination.Length > expected) throw new IOException("已有的下载片段大小不正确，请更换保存目录或先将 .part 文件另存。");
                    CheckPrefix(destination, probe.Data);
                    long position = destination.Length;
                    destination.Position = position;
                    long initial = position;
                    var timer = Stopwatch.StartNew();
                    if (progress != null) progress.Report(new DownloadProgress { Received = position, Total = expected,
                        Message = position > 0 ? "继续上次未完成的下载……" : "正在下载……" });
                    while (position < expected)
                    {
                        long end = Math.Min(position + ChunkSize - 1, expected - 1);
                        VideoRange chunk = await ReadRange(client, video.Url, position, end, expected, progress, cancel).ConfigureAwait(false);
                        cancel.ThrowIfCancellationRequested();
                        // Finish writing each verified chunk before observing pause.
                        destination.Write(chunk.Data, 0, chunk.Data.Length);
                        destination.Flush();
                        position += chunk.Data.Length;
                        if (progress != null) progress.Report(new DownloadProgress { Received = position, Total = expected,
                            Speed = (position - initial) / Math.Max(0.1, timer.Elapsed.TotalSeconds), Message = "正在下载……" });
                    }
                    if (destination.Length != expected) throw new IOException("文件大小校验未通过，已保留片段供继续下载。");
                }
                cancel.ThrowIfCancellationRequested();
                File.Move(partial, target);
                return new DownloadResult { FilePath = target, Bytes = expected };
            }
        }

        public static string UserMessage(Exception error)
        {
            while (error is System.Reflection.TargetInvocationException && error.InnerException != null) error = error.InnerException;
            string text;
            if (error is HttpRequestException) text = "网络连接失败，请检查网络后再试。";
            else if (error is TaskCanceledException) text = "网络请求超时，请稍后重试。";
            else if (error is UnauthorizedAccessException) text = "无法写入此目录，请选择有写入权限的保存目录。";
            else text = error.Message;
            return Regex.Replace(text, @"https?://\S+", "[地址已隐藏]");
        }
    }
}
