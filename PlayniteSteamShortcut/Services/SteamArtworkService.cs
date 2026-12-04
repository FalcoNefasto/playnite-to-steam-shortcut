using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteSteamShortcut.Services
{
    /// <summary>
    /// Copies Playnite's cover, background and icon into Steam's local artwork
    /// folder (userdata/&lt;id&gt;/config/grid) using the shortcut app id.
    /// </summary>
    public sealed class SteamArtworkService
    {
        private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg" };
        private static readonly string[] IconExtensions = { ".png", ".jpg", ".jpeg", ".ico" };

        private readonly Func<string, string> resolvePath;
        private readonly bool overwrite;
        private readonly ILogger logger;

        public SteamArtworkService(Func<string, string> resolvePath, bool overwrite, ILogger logger)
        {
            this.resolvePath = resolvePath;
            this.overwrite = overwrite;
            this.logger = logger;
        }

        /// <summary>
        /// Copies the Playnite icon next to the grid art and returns the path to store
        /// in shortcuts.vdf, or null when the existing icon must be kept.
        /// </summary>
        public string PrepareIcon(Game game, SteamShortcut shortcut, string gridDirectory)
        {
            var existing = SteamShortcutsFile.Unquote(shortcut.Data.GetString("icon"));
            if (!string.IsNullOrWhiteSpace(existing) && File.Exists(existing) && !overwrite)
            {
                return null;
            }

            var source = ResolveSource(game?.Icon);
            if (source == null)
            {
                return null;
            }

            var result = EnsureArtwork(
                source,
                Path.Combine(gridDirectory, shortcut.AppId.ToString() + "_icon"),
                allowIcon: true);

            return result.Path;
        }

        /// <summary>Writes the portrait cover and the hero background. Returns how many files were written.</summary>
        public int Apply(Game game, SteamShortcut shortcut, string gridDirectory)
        {
            var written = 0;

            var cover = ResolveSource(game?.CoverImage);
            if (cover != null &&
                EnsureArtwork(cover, Path.Combine(gridDirectory, shortcut.AppId.ToString() + "p"), false).Written)
            {
                written++;
            }

            var background = ResolveSource(game?.BackgroundImage);
            if (background != null &&
                EnsureArtwork(background, Path.Combine(gridDirectory, shortcut.AppId.ToString() + "_hero"), false).Written)
            {
                written++;
            }

            return written;
        }

        /// <summary>Removes the artwork this plugin created for a shortcut.</summary>
        public void DeleteArtwork(string gridDirectory, uint appId)
        {
            if (!Directory.Exists(gridDirectory))
            {
                return;
            }

            foreach (var suffix in new[] { "p", "_hero", "_icon" })
            {
                foreach (var file in Directory.GetFiles(gridDirectory, appId + suffix + ".*"))
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch (Exception ex)
                    {
                        logger?.Warn(ex, "Could not delete Steam artwork " + file + ".");
                    }
                }
            }
        }

        /// <summary>Steam can regenerate the app id: move the artwork to the new name.</summary>
        public void SyncAppId(string gridDirectory, uint oldAppId, uint newAppId)
        {
            if (oldAppId == newAppId || !Directory.Exists(gridDirectory))
            {
                return;
            }

            foreach (var suffix in new[] { "p", "_hero", "_icon" })
            {
                var pattern = oldAppId + suffix + ".*";
                foreach (var file in Directory.GetFiles(gridDirectory, pattern))
                {
                    var destination = Path.Combine(
                        gridDirectory,
                        newAppId + suffix + Path.GetExtension(file));

                    try
                    {
                        if (File.Exists(destination))
                        {
                            File.Delete(destination);
                        }

                        File.Move(file, destination);
                    }
                    catch (Exception ex)
                    {
                        logger?.Warn(ex, "Could not rename Steam artwork " + file + ".");
                    }
                }
            }
        }

        private ArtworkResult EnsureArtwork(string source, string basePath, bool allowIcon)
        {
            var directory = Path.GetDirectoryName(basePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var existing = FindExisting(basePath, allowIcon);
            if (existing != null && !overwrite)
            {
                return new ArtworkResult(existing, false);
            }

            var extension = GetTargetExtension(source);
            var target = basePath + extension;

            try
            {
                WriteArtwork(source, target, extension);
                DeleteOtherVariants(basePath, target, allowIcon);
                return new ArtworkResult(target, true);
            }
            catch (Exception ex)
            {
                logger?.Warn(ex, "Could not copy Playnite image " + source + ".");
                return new ArtworkResult(existing, false);
            }
        }

        private static void WriteArtwork(string source, string target, string extension)
        {
            var sourceExtension = Path.GetExtension(source).ToLowerInvariant();
            var copy = (extension == ".png" && sourceExtension == ".png")
                       || (extension == ".jpg" && (sourceExtension == ".jpg" || sourceExtension == ".jpeg"));

            if (copy)
            {
                File.Copy(source, target, true);
                return;
            }

            using (var image = Image.FromFile(source))
            {
                image.Save(target, extension == ".jpg" ? ImageFormat.Jpeg : ImageFormat.Png);
            }
        }

        private static string GetTargetExtension(string source)
        {
            var extension = Path.GetExtension(source).ToLowerInvariant();
            if (extension == ".png")
            {
                return ".png";
            }

            if (extension == ".jpg" || extension == ".jpeg")
            {
                return ".jpg";
            }

            // .ico and unknown formats (webp, avif...) are decoded and stored as PNG.
            return ".png";
        }

        private static string FindExisting(string basePath, bool allowIcon)
        {
            var directory = Path.GetDirectoryName(basePath);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return null;
            }

            var allowed = allowIcon ? IconExtensions : ImageExtensions;
            foreach (var file in Directory.GetFiles(directory, Path.GetFileName(basePath) + ".*"))
            {
                if (Array.IndexOf(allowed, Path.GetExtension(file).ToLowerInvariant()) >= 0)
                {
                    return file;
                }
            }

            return null;
        }

        private static void DeleteOtherVariants(string basePath, string keep, bool allowIcon)
        {
            var directory = Path.GetDirectoryName(basePath);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return;
            }

            var allowed = allowIcon ? IconExtensions : ImageExtensions;
            foreach (var file in Directory.GetFiles(directory, Path.GetFileName(basePath) + ".*"))
            {
                if (string.Equals(file, keep, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (Array.IndexOf(allowed, Path.GetExtension(file).ToLowerInvariant()) < 0)
                {
                    continue;
                }

                try
                {
                    File.Delete(file);
                }
                catch (Exception)
                {
                    // Best effort: an extra format is harmless.
                }
            }
        }

        private string ResolveSource(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var path = value.Trim().Trim('"');

            if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return Download(path);
            }

            if (File.Exists(path))
            {
                return path;
            }

            try
            {
                var full = resolvePath?.Invoke(path);
                if (!string.IsNullOrWhiteSpace(full) && File.Exists(full))
                {
                    return full;
                }
            }
            catch (Exception)
            {
                // The raw value was already checked above.
            }

            return null;
        }

        private string Download(string url)
        {
            try
            {
                var cache = Path.Combine(Path.GetTempPath(), "PlayniteSteamShortcut", "art");
                Directory.CreateDirectory(cache);

                var extension = Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant();
                if (extension != ".png" && extension != ".jpg" && extension != ".jpeg")
                {
                    extension = ".img";
                }

                var target = Path.Combine(cache, Hash(url) + extension);
                if (File.Exists(target))
                {
                    return target;
                }

                using (var client = new WebClient())
                {
                    client.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0 PlayniteSteamShortcut";
                    client.DownloadFile(url, target);
                }

                return target;
            }
            catch (Exception ex)
            {
                logger?.Warn(ex, "Could not download image " + url + ".");
                return null;
            }
        }

        private static string Hash(string value)
        {
            using (var sha = SHA1.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(value));
                var builder = new StringBuilder(bytes.Length * 2);
                foreach (var b in bytes)
                {
                    builder.Append(b.ToString("x2"));
                }

                return builder.ToString();
            }
        }

        private readonly struct ArtworkResult
        {
            public ArtworkResult(string path, bool written)
            {
                Path = path;
                Written = written;
            }

            public string Path { get; }
            public bool Written { get; }
        }
    }
}
