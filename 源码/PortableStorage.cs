using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RoomboxDownloader
{
    internal static class PortableStorage
    {
        internal static string Root => AppContext.BaseDirectory;
        internal static string DataDirectory => Path.Combine(Root, "data");
        internal static string DefaultOutputDirectory => Path.Combine(Root, "课程视频");

        internal static string ResolvePath(string value, string root)
            => string.IsNullOrWhiteSpace(value) ? null : Path.GetFullPath(value, Path.GetFullPath(root));

        internal static string StorePath(string value, string root)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string full = ResolvePath(value, root);
            string relative = Path.GetRelativePath(root, full);
            return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !Path.IsPathRooted(relative) ? relative : full;
        }

        internal static string LoadOutputDirectory(string root = null) => LoadDirectory("OutputDirectory", "课程视频", root);
        internal static string LoadSubtitleDirectory(string root = null) => LoadDirectory("SubtitleDirectory", "课程字幕", root);
        private static string LoadDirectory(string key, string fallback, string root)
        {
            root ??= Root;
            try
            {
                string file = Path.Combine(root, "data", "settings.json");
                if (File.Exists(file))
                {
                    using var settings = JsonDocument.Parse(File.ReadAllText(file));
                    if (settings.RootElement.TryGetProperty(key, out var property))
                    {
                        string path = ResolvePath(property.GetString(), root);
                        if (path != null) return path;
                    }
                }
            }
            catch { }
            return Path.Combine(root, fallback);
        }

        internal static void SaveOutputDirectory(string directory, string root = null) => SaveDirectory("OutputDirectory", directory, root);
        internal static void SaveSubtitleDirectory(string directory, string root = null) => SaveDirectory("SubtitleDirectory", directory, root);
        private static void SaveDirectory(string key, string directory, string root)
        {
            root ??= Root;
            string file = Path.Combine(root, "data", "settings.json");
            var settings = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)).AsObject() : new JsonObject();
            settings[key] = StorePath(directory, root);
            WriteJson(file, settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }

        internal static void WriteJson(string file, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temporary = file + ".new";
            File.WriteAllText(temporary, content);
            File.Move(temporary, file, true);
        }
    }
}
