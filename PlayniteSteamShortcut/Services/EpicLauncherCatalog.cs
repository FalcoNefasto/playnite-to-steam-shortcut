using System;
using System.IO;
using System.Web.Script.Serialization;
using Playnite.SDK.Models;

namespace PlayniteSteamShortcut.Services
{
    public sealed class EpicManifest
    {
        public string AppName { get; set; }
        public string DisplayName { get; set; }
        public string InstallLocation { get; set; }
        public string CatalogItemId { get; set; }
        public bool bIsIncompleteInstall { get; set; }

        public bool IsIncompleteInstall => bIsIncompleteInstall;
    }

    /// <summary>
    /// Reads Epic Games Store manifests so Epic games can be launched through the
    /// launcher URI (entitlement/online checks) instead of the raw executable.
    /// </summary>
    public static class EpicLauncherCatalog
    {
        public static string DefaultManifestsPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic",
            "EpicGamesLauncher",
            "Data",
            "Manifests");

        /// <summary>
        /// Finds the Epic install that matches the Playnite game. Returns null when
        /// the game is not an installed Epic game.
        /// </summary>
        public static EpicManifest FindForGame(Game game, string manifestsPath = null)
        {
            if (game == null)
            {
                return null;
            }

            var path = string.IsNullOrWhiteSpace(manifestsPath) ? DefaultManifestsPath : manifestsPath;
            if (!Directory.Exists(path))
            {
                return null;
            }

            var installDirectory = NormalizeDirectory(game.InstallDirectory);

            foreach (var file in Directory.GetFiles(path, "*.item"))
            {
                EpicManifest manifest;
                try
                {
                    manifest = new JavaScriptSerializer().Deserialize<EpicManifest>(File.ReadAllText(file));
                }
                catch (Exception)
                {
                    continue;
                }

                if (manifest == null ||
                    manifest.IsIncompleteInstall ||
                    string.IsNullOrWhiteSpace(manifest.AppName))
                {
                    continue;
                }

                var manifestDirectory = NormalizeDirectory(manifest.InstallLocation);

                if (!string.IsNullOrEmpty(installDirectory) && !string.IsNullOrEmpty(manifestDirectory))
                {
                    if (string.Equals(installDirectory, manifestDirectory, StringComparison.OrdinalIgnoreCase))
                    {
                        return manifest;
                    }

                    continue;
                }

                if (string.IsNullOrEmpty(installDirectory) &&
                    string.Equals(game.GameId, manifest.AppName, StringComparison.OrdinalIgnoreCase))
                {
                    return manifest;
                }
            }

            return null;
        }

        public static string BuildLaunchUri(string appName)
        {
            if (string.IsNullOrWhiteSpace(appName))
            {
                return null;
            }

            return "com.epicgames.launcher://apps/" +
                   Uri.EscapeDataString(appName) +
                   "?action=launch&silent=true";
        }

        private static string NormalizeDirectory(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            try
            {
                return Path.GetFullPath(path.Trim().Trim('"'))
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch (Exception)
            {
                return path.Trim().Trim('"');
            }
        }
    }
}
