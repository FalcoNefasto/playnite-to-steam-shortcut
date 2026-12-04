using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace PlayniteSteamShortcut.Services
{
    /// <summary>
    /// Reads and writes the per-app playtime in Steam's text VDF (config/localconfig.vdf).
    /// Steam stores it in whole minutes under a signed 32 bit app id.
    /// </summary>
    public static class SteamLocalPlaytime
    {
        private static readonly Regex PlaytimePattern = new Regex(
            "^\"Playtime\"\\s+\"(\\d+)\"$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static string GetLocalConfigPath(SteamInstallation steam)
        {
            return steam != null && steam.HasUserData
                ? Path.Combine(steam.UserDataPath, "config", "localconfig.vdf")
                : null;
        }

        public static bool TryGetMinutes(string localConfigPath, uint appId, out long minutes)
        {
            minutes = 0;

            if (string.IsNullOrWhiteSpace(localConfigPath) || !File.Exists(localConfigPath))
            {
                return false;
            }

            var lines = File.ReadAllLines(localConfigPath);
            var key = SignedKey(appId);

            for (var i = 0; i < lines.Length; i++)
            {
                if (!IsKeyLine(lines[i], key))
                {
                    continue;
                }

                var braceLine = NextNonEmpty(lines, i + 1);
                if (braceLine < 0 || lines[braceLine].Trim() != "{")
                {
                    continue;
                }

                var close = FindMatchingBrace(lines, braceLine);
                if (close < 0)
                {
                    continue;
                }

                var depth = 0;
                for (var j = braceLine + 1; j < close; j++)
                {
                    var text = lines[j].Trim();

                    if (text == "{")
                    {
                        depth++;
                        continue;
                    }

                    if (text == "}")
                    {
                        depth--;
                        continue;
                    }

                    if (depth != 0)
                    {
                        continue;
                    }

                    var match = PlaytimePattern.Match(text);
                    if (match.Success &&
                        long.TryParse(
                            match.Groups[1].Value,
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out var value))
                    {
                        minutes = value;
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Writes the playtime (whole minutes) for the given app id, adding the
        /// entry when it does not exist yet. Returns false when the file could
        /// not be updated (the original is restored in that case).
        /// </summary>
        public static bool TrySetMinutes(string localConfigPath, uint appId, long minutes)
        {
            if (minutes < 0 || string.IsNullOrWhiteSpace(localConfigPath) || !File.Exists(localConfigPath))
            {
                return false;
            }

            try
            {
                var lines = new List<string>(File.ReadAllLines(localConfigPath));
                var apps = FindAppsBlock(lines);
                if (apps == null)
                {
                    return false;
                }

                var key = SignedKey(appId);
                var value = minutes.ToString(CultureInfo.InvariantCulture);
                var block = FindDirectChildBlock(lines, apps.Value.Open, apps.Value.Close, key);

                if (block != null)
                {
                    SetPlaytimeInBlock(lines, block.Value.Open, block.Value.Close, value);
                }
                else
                {
                    InsertAppBlock(lines, apps.Value.Open, apps.Value.Close, key, value);
                }

                var backup = localConfigPath + ".steamplink.bak";
                File.Copy(localConfigPath, backup, true);

                var temp = localConfigPath + ".steamplink.tmp";
                File.WriteAllLines(temp, lines, new UTF8Encoding(false));
                ReplaceFile(temp, localConfigPath);

                if (TryGetMinutes(localConfigPath, appId, out var written) && written == minutes)
                {
                    return true;
                }

                File.Copy(backup, localConfigPath, true);
                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void SetPlaytimeInBlock(List<string> lines, int open, int close, string value)
        {
            var depth = 0;
            for (var i = open + 1; i < close; i++)
            {
                var text = lines[i].Trim();

                if (text == "{")
                {
                    depth++;
                    continue;
                }

                if (text == "}")
                {
                    depth--;
                    continue;
                }

                if (depth != 0)
                {
                    continue;
                }

                if (PlaytimePattern.IsMatch(text))
                {
                    lines[i] = IndentOf(lines[i]) + "\"Playtime\"\t\t\"" + value + "\"";
                    return;
                }
            }

            lines.Insert(close, ChildIndent(lines, open, close) + "\"Playtime\"\t\t\"" + value + "\"");
        }

        private static void InsertAppBlock(List<string> lines, int appsOpen, int appsClose, string key, string value)
        {
            var indent = ChildIndent(lines, appsOpen, appsClose);

            lines.Insert(appsClose, indent + "\"" + key + "\"");
            lines.Insert(appsClose + 1, indent + "{");
            lines.Insert(appsClose + 2, indent + "\t\"Playtime\"\t\t\"" + value + "\"");
            lines.Insert(appsClose + 3, indent + "}");
        }

        private static BlockRange? FindAppsBlock(List<string> lines)
        {
            BlockRange? best = null;
            var bestCount = -1;

            for (var i = 0; i < lines.Count; i++)
            {
                if (!IsKeyLine(lines[i], "apps"))
                {
                    continue;
                }

                var open = NextNonEmpty(lines, i + 1);
                if (open < 0 || lines[open].Trim() != "{")
                {
                    continue;
                }

                var close = FindMatchingBrace(lines, open);
                if (close < 0)
                {
                    continue;
                }

                var count = CountDirectNumericChildren(lines, open, close);
                if (count > bestCount)
                {
                    best = new BlockRange(open, close);
                    bestCount = count;
                }
            }

            return best;
        }

        private static BlockRange? FindDirectChildBlock(List<string> lines, int open, int close, string key)
        {
            var depth = 0;

            for (var i = open + 1; i < close; i++)
            {
                var text = lines[i].Trim();

                if (text == "{")
                {
                    depth++;
                    continue;
                }

                if (text == "}")
                {
                    depth--;
                    continue;
                }

                if (depth != 0 || !IsKeyLine(lines[i], key))
                {
                    continue;
                }

                var blockOpen = NextNonEmpty(lines, i + 1);
                if (blockOpen < 0 || blockOpen >= close || lines[blockOpen].Trim() != "{")
                {
                    continue;
                }

                var blockClose = FindMatchingBrace(lines, blockOpen);
                if (blockClose > 0)
                {
                    return new BlockRange(blockOpen, blockClose);
                }
            }

            return null;
        }

        private static int CountDirectNumericChildren(List<string> lines, int open, int close)
        {
            var count = 0;
            var depth = 0;

            for (var i = open + 1; i < close; i++)
            {
                var text = lines[i].Trim();

                if (text == "{")
                {
                    depth++;
                    continue;
                }

                if (text == "}")
                {
                    depth--;
                    continue;
                }

                if (depth != 0 || text.Length < 3 || text[0] != '"' || text[text.Length - 1] != '"')
                {
                    continue;
                }

                var key = text.Substring(1, text.Length - 2);
                if (long.TryParse(key, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
                {
                    count++;
                }
            }

            return count;
        }

        private static int FindMatchingBrace(string[] lines, int open)
        {
            var depth = 0;
            for (var i = open; i < lines.Length; i++)
            {
                var text = lines[i].Trim();
                if (text == "{")
                {
                    depth++;
                }
                else if (text == "}")
                {
                    depth--;
                    if (depth == 0)
                    {
                        return i;
                    }
                }
            }

            return -1;
        }

        private static int FindMatchingBrace(List<string> lines, int open)
        {
            var depth = 0;
            for (var i = open; i < lines.Count; i++)
            {
                var text = lines[i].Trim();
                if (text == "{")
                {
                    depth++;
                }
                else if (text == "}")
                {
                    depth--;
                    if (depth == 0)
                    {
                        return i;
                    }
                }
            }

            return -1;
        }

        private static string ChildIndent(List<string> lines, int open, int close)
        {
            for (var i = open + 1; i < close; i++)
            {
                var text = lines[i].Trim();
                if (text.Length == 0 || text == "{" || text == "}")
                {
                    continue;
                }

                return IndentOf(lines[i]);
            }

            return IndentOf(lines[open]) + "\t";
        }

        private static string IndentOf(string line)
        {
            var length = 0;
            while (length < line.Length && (line[length] == '\t' || line[length] == ' '))
            {
                length++;
            }

            return line.Substring(0, length);
        }

        private static bool IsKeyLine(string line, string key)
        {
            return string.Equals(line.Trim(), "\"" + key + "\"", StringComparison.Ordinal);
        }

        private static int NextNonEmpty(string[] lines, int start)
        {
            for (var i = start; i < lines.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(lines[i]))
                {
                    return i;
                }
            }

            return -1;
        }

        private static int NextNonEmpty(List<string> lines, int start)
        {
            for (var i = start; i < lines.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(lines[i]))
                {
                    return i;
                }
            }

            return -1;
        }

        private static string SignedKey(uint appId)
        {
            return unchecked((int)appId).ToString(CultureInfo.InvariantCulture);
        }

        private static void ReplaceFile(string source, string destination)
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    File.Replace(source, destination, null);
                    return;
                }
                catch (IOException) when (attempt < 4)
                {
                    System.Threading.Thread.Sleep(200);
                }
                catch (IOException)
                {
                    File.Copy(source, destination, true);
                    File.Delete(source);
                    return;
                }
            }
        }

        private readonly struct BlockRange
        {
            public BlockRange(int open, int close)
            {
                Open = open;
                Close = close;
            }

            public int Open { get; }
            public int Close { get; }
        }
    }
}
