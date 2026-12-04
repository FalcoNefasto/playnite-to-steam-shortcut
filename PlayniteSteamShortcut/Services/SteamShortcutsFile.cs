using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PlayniteSteamShortcut.Services
{
    /// <summary>A single non-Steam shortcut stored inside shortcuts.vdf.</summary>
    public sealed class SteamShortcut
    {
        internal SteamShortcut(VdfDictionary data)
        {
            Data = data;
        }

        public VdfDictionary Data { get; }

        public string AppName => Data.GetString("AppName");

        /// <summary>Raw Exe value (a quoted path or a launcher URI).</summary>
        public string Target => SteamShortcutsFile.Unquote(Data.GetString("Exe"));

        public string ExePath => Target;

        public bool IsUrlTarget => SteamShortcutsFile.IsUrlTarget(Target);

        public uint AppId => unchecked((uint)Data.GetInt("appid"));

        /// <summary>The 64 bit id used by steam://rungameid/ URLs on Windows.</summary>
        public ulong LaunchId => ((ulong)AppId << 32) | 0x02000000UL;

        public string LaunchUrl => "steam://rungameid/" + LaunchId.ToString(CultureInfo.InvariantCulture);

        public bool MatchesTarget(string target)
        {
            return SteamShortcutsFile.TargetsEqual(Target, target);
        }

        public bool MatchesExe(string exePath)
        {
            return MatchesTarget(exePath);
        }
    }

    /// <summary>Reads, edits and rewrites Steam's userdata/&lt;id&gt;/config/shortcuts.vdf.</summary>
    public sealed class SteamShortcutsFile
    {
        private const uint NonSteamAppIdBit = 0x80000000u;

        private readonly VdfDocument document;

        private SteamShortcutsFile(VdfDocument document)
        {
            this.document = document;
        }

        public static SteamShortcutsFile Load(string path)
        {
            if (!File.Exists(path))
            {
                return new SteamShortcutsFile(new VdfDocument("shortcuts", new VdfDictionary()));
            }

            return new SteamShortcutsFile(VdfDocument.Load(path));
        }

        public IReadOnlyList<SteamShortcut> Shortcuts
        {
            get
            {
                var result = new List<SteamShortcut>();
                foreach (var item in document.Root.Items)
                {
                    if (item.Value is VdfDictionary data)
                    {
                        result.Add(new SteamShortcut(data));
                    }
                }

                return result;
            }
        }

        public SteamShortcut FindByTarget(string target)
        {
            foreach (var shortcut in Shortcuts)
            {
                if (shortcut.MatchesTarget(target))
                {
                    return shortcut;
                }
            }

            return null;
        }

        public SteamShortcut FindByExe(string exePath)
        {
            return FindByTarget(exePath);
        }

        public SteamShortcut FindByAppId(uint appId)
        {
            foreach (var shortcut in Shortcuts)
            {
                if (shortcut.AppId == appId)
                {
                    return shortcut;
                }
            }

            return null;
        }

        /// <summary>
        /// Adds the shortcut or updates the existing one that points at the same executable.
        /// The app id is deterministic (CRC32 of quoted path + name) and never changes for
        /// an existing shortcut.
        /// </summary>
        public SteamShortcut AddOrUpdate(
            string name,
            string exePath,
            string startDir,
            string launchOptions,
            string iconPath)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("The game name cannot be empty.", nameof(name));
            }

            if (string.IsNullOrWhiteSpace(exePath))
            {
                throw new ArgumentException("The executable path cannot be empty.", nameof(exePath));
            }

            var isUrl = IsUrlTarget(exePath);
            var normalizedTarget = NormalizeTarget(exePath);
            var existing = FindByTarget(normalizedTarget);
            if (existing != null)
            {
                existing.Data.Set("AppName", name);
                existing.Data.Set("Exe", isUrl ? normalizedTarget : Quote(normalizedTarget));
                existing.Data.Set("StartDir", NormalizeStartDir(startDir));
                existing.Data.Set("LaunchOptions", launchOptions ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(iconPath))
                {
                    existing.Data.Set("icon", iconPath);
                }

                return existing;
            }

            var appId = ComputeAppId(normalizedTarget, name);
            while (FindByAppId(appId) != null)
            {
                appId = unchecked(appId + 1);
                if ((appId & NonSteamAppIdBit) == 0)
                {
                    appId = NonSteamAppIdBit;
                }
            }

            var data = new VdfDictionary();
            data.Add("appid", unchecked((int)appId));
            data.Add("AppName", name);
            data.Add("Exe", isUrl ? normalizedTarget : Quote(normalizedTarget));
            data.Add("StartDir", NormalizeStartDir(startDir));
            data.Add("icon", iconPath ?? string.Empty);
            data.Add("ShortcutPath", string.Empty);
            data.Add("LaunchOptions", launchOptions ?? string.Empty);
            data.Add("IsHidden", 0);
            data.Add("AllowDesktopConfig", 1);
            data.Add("AllowOverlay", 1);
            data.Add("OpenVR", 0);
            data.Add("Devkit", 0);
            data.Add("DevkitGameID", string.Empty);
            data.Add("DevkitOverrideAppID", 0);
            data.Add("LastPlayTime", 0);
            data.Add("FlatpakAppID", string.Empty);
            data.Add("sortas", string.Empty);
            data.Add("tags", new VdfDictionary());

            document.Root.Add(NextEntryKey(), data);
            return new SteamShortcut(data);
        }

        public bool RemoveByExe(string exePath)
        {
            var shortcut = FindByExe(exePath);
            if (shortcut == null)
            {
                return false;
            }

            string entryKey = null;
            foreach (var item in document.Root.Items)
            {
                if (ReferenceEquals(item.Value, shortcut.Data))
                {
                    entryKey = item.Key;
                    break;
                }
            }

            return entryKey != null && document.Root.Remove(entryKey);
        }

        public byte[] ToArray()
        {
            return document.ToArray();
        }

        /// <summary>Writes the file, keeping shortcuts.vdf.steamplink.bak as a safety copy.</summary>
        public void Save(string path)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            if (File.Exists(path))
            {
                File.Copy(path, path + ".steamplink.bak", true);
            }

            var temp = path + ".steamplink.tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                document.Write(stream);
                stream.Flush(true);
            }

            if (!File.Exists(path))
            {
                File.Move(temp, path);
                return;
            }

            // Steam may still hold the file for a moment after exiting.
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    File.Replace(temp, path, null);
                    return;
                }
                catch (IOException) when (attempt < 4)
                {
                    System.Threading.Thread.Sleep(250);
                }
                catch (IOException)
                {
                    File.Copy(temp, path, true);
                    File.Delete(temp);
                    return;
                }
            }
        }

        public static uint ComputeAppId(string target, string name)
        {
            var normalized = NormalizeTarget(target);
            var input = (IsUrlTarget(normalized) ? normalized : Quote(normalized)) + name;
            return Crc32.Compute(Encoding.UTF8.GetBytes(input)) | NonSteamAppIdBit;
        }

        /// <summary>True for launcher URIs such as com.epicgames.launcher://...</summary>
        public static bool IsUrlTarget(string target)
        {
            var value = Unquote(target);
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var index = value.IndexOf("://", StringComparison.Ordinal);
            return index > 0;
        }

        /// <summary>
        /// Normalizes a shortcut target: launcher URIs are kept as-is, file
        /// paths are expanded to their full form.
        /// </summary>
        public static string NormalizeTarget(string target)
        {
            var value = Unquote(target);
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            value = value.Trim();
            return IsUrlTarget(value) ? value : NormalizePath(value);
        }

        public static bool TargetsEqual(string first, string second)
        {
            return string.Equals(
                NormalizeTarget(first),
                NormalizeTarget(second),
                StringComparison.OrdinalIgnoreCase);
        }

        public static string Quote(string path)
        {
            return "\"" + path + "\"";
        }

        public static string Unquote(string path)
        {
            var value = (path ?? string.Empty).Trim();
            if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
            {
                return value.Substring(1, value.Length - 2);
            }

            return value;
        }

        public static string NormalizePath(string path)
        {
            var value = Unquote(path);
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            try
            {
                return Path.GetFullPath(value);
            }
            catch (Exception)
            {
                return value;
            }
        }

        private static string NormalizeStartDir(string startDir)
        {
            if (string.IsNullOrWhiteSpace(startDir))
            {
                return string.Empty;
            }

            var value = NormalizePath(startDir);
            if (!value.EndsWith("\\", StringComparison.Ordinal) &&
                !value.EndsWith("/", StringComparison.Ordinal))
            {
                value += "\\";
            }

            return value;
        }

        private string NextEntryKey()
        {
            var max = -1;
            foreach (var item in document.Root.Items)
            {
                if (int.TryParse(item.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) &&
                    value > max)
                {
                    max = value;
                }
            }

            var next = max + 1;
            while (document.Root.ContainsKey(next.ToString(CultureInfo.InvariantCulture)))
            {
                next++;
            }

            return next.ToString(CultureInfo.InvariantCulture);
        }
    }
}
