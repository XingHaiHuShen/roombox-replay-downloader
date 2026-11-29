using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;

namespace RoomboxDownloader
{
    // Read installed Subtitle Edit's managed libraries from its .NET single-file
    // bundle. Nothing is patched, launched, redistributed, or written to its folder.
    internal sealed class SubtitleEditLibraries
    {
        private readonly Dictionary<string, byte[]> assemblies = new(StringComparer.OrdinalIgnoreCase);
        private static SubtitleEditLibraries instance;
        public Assembly Ui { get; private set; }
        public Assembly Core { get; private set; }

        public static SubtitleEditLibraries Open(string executable)
        {
            return instance ??= new SubtitleEditLibraries(executable);
        }

        private SubtitleEditLibraries(string executable)
        {
            byte[] bytes = File.ReadAllBytes(executable);
            byte[] signature = Convert.FromHexString("8B1202B96A612038727B930214D7A03213F5B9E6EFAE3318EE3B2DCE24B36AAE");
            long header = -1;
            for (int i = 8; i < Math.Min(bytes.Length - signature.Length, 1024 * 1024); i++)
            {
                if (bytes[i] == signature[0] && bytes.AsSpan(i, signature.Length).SequenceEqual(signature))
                { header = BitConverter.ToInt64(bytes, i - 8); break; }
            }
            if (header < 0 || header >= bytes.Length) throw new InvalidOperationException("无法读取此版本 Subtitle Edit 的内置后处理库。");
            using var reader = new BinaryReader(new MemoryStream(bytes));
            reader.BaseStream.Position = header;
            uint major = reader.ReadUInt32(); reader.ReadUInt32();
            int count = reader.ReadInt32(); reader.ReadString();
            if (major >= 2) reader.ReadBytes(40);
            if (major < 6 || count < 1 || count > 5000) throw new InvalidOperationException("Subtitle Edit 的库封装版本不受支持。");
            for (int i = 0; i < count; i++)
            {
                long offset = reader.ReadInt64(), size = reader.ReadInt64(), compressed = reader.ReadInt64();
                byte type = reader.ReadByte(); string path = reader.ReadString();
                if (type != 1) continue;
                if (offset < 0 || size < 0 || size > int.MaxValue || offset + (compressed > 0 ? compressed : size) > bytes.LongLength)
                    throw new InvalidDataException("Subtitle Edit 库目录不完整。");
                byte[] data;
                if (compressed > 0)
                {
                    using var packed = new MemoryStream(bytes, (int)offset, (int)compressed);
                    using var deflate = new DeflateStream(packed, CompressionMode.Decompress);
                    using var buffer = new MemoryStream(); deflate.CopyTo(buffer); data = buffer.ToArray();
                }
                else data = bytes.AsSpan((int)offset, (int)size).ToArray();
                assemblies[Path.GetFileNameWithoutExtension(path)] = data;
            }
            AssemblyLoadContext.Default.Resolving += Resolve;
            Core = Load("libse");
            Ui = Load("SubtitleEdit");
        }

        private Assembly Resolve(AssemblyLoadContext context, AssemblyName name)
        {
            return assemblies.ContainsKey(name.Name) ? Load(name.Name) : null;
        }

        private Assembly Load(string name)
        {
            var existing = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == name);
            if (existing != null) return existing;
            if (!assemblies.TryGetValue(name, out byte[] data)) throw new FileNotFoundException("Subtitle Edit 缺少库：" + name);
            return AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(data, false));
        }

        internal static object Get(object target, string name)
        {
            return target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance).GetValue(target);
        }

        internal static void Set(object target, string name, object value)
        {
            PropertyInfo property = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property != null && property.CanWrite)
            {
                if (value != null && !property.PropertyType.IsInstanceOfType(value)) value = Convert.ChangeType(value, property.PropertyType, CultureInfo.InvariantCulture);
                property.SetValue(target, value);
            }
        }

        private void ApplyCoreSettings(JsonElement settings, string directory)
        {
            Type config = Core.GetType("Nikse.SubtitleEdit.Core.Common.Configuration", true);
            void SetStatic(string name, object value)
            {
                PropertyInfo property = config.GetProperty(name, BindingFlags.Public | BindingFlags.Static);
                if (property != null) property.SetValue(null, value);
                else config.GetField(name, BindingFlags.Public | BindingFlags.Static).SetValue(null, value);
            }
            SetStatic("DataDirectory", directory);
            SetStatic("BaseDirectory", directory);
            object coreSettings = config.GetProperty("Settings").GetValue(null);
            object general = Get(coreSettings, "General");
            JsonElement input = settings.GetProperty("General");
            foreach (JsonProperty entry in input.EnumerateObject())
            {
                PropertyInfo property = general.GetType().GetProperty(entry.Name);
                if (property == null || !property.CanWrite || entry.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array) continue;
                try { property.SetValue(general, JsonSerializer.Deserialize(entry.Value.GetRawText(), property.PropertyType)); }
                catch (JsonException) { }
            }
            if (input.TryGetProperty("MinimumBetweenLines", out JsonElement gap))
                Set(general, "MinimumMillisecondsBetweenLines", gap.GetProperty("Milliseconds").GetDouble());
            if (input.TryGetProperty("UnbreakLinesShorterThan", out JsonElement merge)) Set(general, "MergeLinesShorterThan", merge.GetInt32());
        }

        public string PostProcess(string rawSrt, string waveFile, string subtitleEditDirectory, JsonElement settings)
        {
            ApplyCoreSettings(settings, subtitleEditDirectory);
            JsonElement stt = settings.GetProperty("Tools").GetProperty("AudioToText");
            bool Flag(string name) => stt.TryGetProperty(name, out JsonElement x) && x.GetBoolean();
            string language = stt.GetProperty("WhisperLanguageCode").GetString();
            Type subtitleType = Core.GetType("Nikse.SubtitleEdit.Core.Common.Subtitle", true);
            Type srtType = Core.GetType("Nikse.SubtitleEdit.Core.SubtitleFormats.SubRip", true);
            object subtitle = Activator.CreateInstance(subtitleType), format = Activator.CreateInstance(srtType);
            var loader = srtType.GetMethods().First(x => x.Name == "LoadSubtitle" && x.GetParameters().Length == 3);
            loader.Invoke(format, new object[] { subtitle, File.ReadAllLines(rawSrt).ToList(), rawSrt });
            Set(subtitle, "OriginalFormat", format);
            object peaks = null;
            if (Flag("WhisperAutoAdjustTimings") && File.Exists(waveFile))
            {
                Type generatorType = Load("libuilogic").GetType("Nikse.SubtitleEdit.UiLogic.Media.WavePeakGenerator2") ??
                    Ui.GetType("Nikse.SubtitleEdit.Logic.Media.WavePeakGenerator2");
                if (generatorType == null) throw new InvalidOperationException("Subtitle Edit 缺少波形时间修正模块。");
                using var generator = (IDisposable)Activator.CreateInstance(generatorType, waveFile);
                var generate = generatorType.GetMethods().First(x => x.Name == "GeneratePeaks" && x.GetParameters().Length == 2);
                peaks = generate.Invoke(generator, new object[] { 0, Path.Combine(Path.GetDirectoryName(waveFile), "timing.peaks") });
                Type fixer = Ui.GetType("Nikse.SubtitleEdit.Features.Video.SpeechToText.SpeechToTextTimingFixer", true);
                subtitle = fixer.GetMethod("ShortenLongDuration").Invoke(null, new[] { subtitle });
                subtitle = fixer.GetMethod("ShortenViaWavePeaks").Invoke(null, new[] { subtitle, peaks });
            }
            Type processorType = Ui.GetType("Nikse.SubtitleEdit.Features.Video.SpeechToText.SpeechToTextPostProcessor", true);
            object processor = Activator.CreateInstance(processorType, language);
            Set(processor, "ParagraphMaxChars", processorType.GetMethod("GetParagraphMaxChars").Invoke(null, null));
            Set(processor, "RemoveNonSpeechLines", Flag("WhisperPostProcessingRemoveNonSpeechLines"));
            Set(processor, "RemoveRepeatedLines", Flag("WhisperPostProcessingRemoveRepeatedLines"));
            Set(processor, "EngineCommandLineArguments", stt.GetProperty("CommandLineParameterPurfviewFasterWhisperXxl").GetString());
            MethodInfo fix = processorType.GetMethods().First(x => x.Name == "Fix" && x.GetParameters().Length == 10 && x.GetParameters()[1].ParameterType == subtitleType);
            var parameters = fix.GetParameters();
            object engine = Enum.Parse(parameters[0].ParameterType, "Whisper");
            string colorText = stt.GetProperty("WhisperPostProcessingChangeUnderlineToColorColor").GetString();
            object color = parameters[9].ParameterType.GetMethod("Parse", new[] { typeof(string) }).Invoke(null, new object[] { colorText });
            subtitle = fix.Invoke(processor, new[] { engine, subtitle, Flag("PostProcessing"), Flag("WhisperPostProcessingAddPeriods"),
                Flag("WhisperPostProcessingMergeLines"), Flag("WhisperPostProcessingFixCasing"), Flag("WhisperPostProcessingFixShortDuration"),
                Flag("WhisperPostProcessingSplitLines"), Flag("WhisperPostProcessingChangeUnderlineToColor"), color });
            return (string)srtType.GetMethod("ToText", new[] { subtitleType, typeof(string) }).Invoke(format, new[] { subtitle, "" });
        }
    }
}
