using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace RoomboxDownloader
{
    public sealed class CourseJob : INotifyPropertyChanged
    {
        private bool selected;
        private string name = "";
        private string state = "待下载";
        private string progress = "";
        private DateTime lastPlayed;
        public string Id { get; set; }
        public string RecordingFile { get; set; }
        public int Number { get; set; }
        public DateTime LastPlayedUtc { get => lastPlayed; set { lastPlayed = value; Changed(nameof(LastPlayedUtc)); Changed(nameof(Played)); } }
        public string LocalPath { get; set; }
        public string SubtitlePath { get; set; }
        public string OutputDirectory { get; set; }
        public bool IsLocal { get; set; }
        public bool Burned { get; set; }
        public string LastError { get; set; }
        public bool Selected { get => selected; set { selected = value; Changed(nameof(Selected)); } }
        public string Name { get => name; set { name = value; Changed(nameof(Name)); } }
        public string State { get => state; set { state = value; Changed(nameof(State)); } }
        public string Progress { get => progress; set { progress = value; Changed(nameof(Progress)); } }
        [JsonIgnore] public Replay Replay { get; set; }
        [JsonIgnore] public string Played => LastPlayedUtc == DateTime.MinValue ? (IsLocal ? "本地视频" : "时间未知") : LastPlayedUtc.ToLocalTime().ToString("MM-dd HH:mm:ss");
        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed(string key) { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(key)); }
    }

    internal static class QueueStore
    {
        internal static string DataDirectory => PortableStorage.DataDirectory;
        public static List<CourseJob> Load() => LoadFrom(PortableStorage.Root);
        internal static List<CourseJob> LoadFrom(string root)
        {
            try
            {
                string file = Path.Combine(root, "data", "queue.json");
                if (!File.Exists(file)) return new();
                var jobs = JsonSerializer.Deserialize<List<CourseJob>>(File.ReadAllText(file)) ?? new();
                foreach (var item in jobs)
                {
                    item.LocalPath = PortableStorage.ResolvePath(item.LocalPath, root);
                    item.SubtitlePath = PortableStorage.ResolvePath(item.SubtitlePath, root);
                    item.OutputDirectory = PortableStorage.ResolvePath(item.OutputDirectory, root);
                    if (item.State is "下载中" or "转录中" or "后处理中" or "烧录中") item.State = "已暂停";
                    item.Selected = false;
                }
                return jobs;
            }
            catch { return new(); }
        }
        public static void Save(IEnumerable<CourseJob> jobs) => SaveTo(PortableStorage.Root, jobs);
        internal static void SaveTo(string root, IEnumerable<CourseJob> jobs)
        {
            var records = new JsonArray();
            foreach (var job in jobs)
            {
                var record = JsonSerializer.SerializeToNode(job);
                record["LocalPath"] = PortableStorage.StorePath(job.LocalPath, root);
                record["SubtitlePath"] = PortableStorage.StorePath(job.SubtitlePath, root);
                record["OutputDirectory"] = PortableStorage.StorePath(job.OutputDirectory, root);
                records.Add(record);
            }
            PortableStorage.WriteJson(Path.Combine(root, "data", "queue.json"), records.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    internal static class CourseQueue
    {
        public static int Merge(IList<CourseJob> jobs, IEnumerable<Replay> videos, DateTime cutoff)
        {
            int count = 0;
            foreach (var video in videos.Where(x => x.LastUsedUtc >= cutoff).OrderBy(x => x.LastUsedUtc))
            {
                CourseJob existing = jobs.FirstOrDefault(x => !x.IsLocal && x.RecordingFile == video.FileName);
                if (existing != null) { existing.Replay = video; existing.LastPlayedUtc = video.LastUsedUtc; continue; }
                jobs.Add(new CourseJob { Id = Guid.NewGuid().ToString("N"), Number = jobs.Count == 0 ? 1 : jobs.Max(x => x.Number) + 1,
                    RecordingFile = video.FileName, Name = Path.GetFileNameWithoutExtension(video.FileName), LastPlayedUtc = video.LastUsedUtc, Replay = video });
                count++;
            }
            return count;
        }
    }
}
