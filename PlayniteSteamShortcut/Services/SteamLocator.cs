using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using Microsoft.Win32;

namespace PlayniteSteamShortcut.Services
{
    public sealed class SteamInstallation
    {
        public SteamInstallation(string steamExePath, string steamRoot, string userDataPath)
        {
            SteamExePath = steamExePath;
            SteamRoot = steamRoot;
            UserDataPath = userDataPath;
        }

        public string SteamExePath { get; }
        public string SteamRoot { get; }
        public string UserDataPath { get; }

        public bool HasUserData => !string.IsNullOrEmpty(UserDataPath);

        public string ShortcutsPath => HasUserData
            ? Path.Combine(UserDataPath, "config", "shortcuts.vdf")
            : null;
    }

    public static class SteamLocator
    {
        /// <summary>
        /// Finds Steam from the registry (or an explicit path) and the active user's
        /// userdata folder. Returns null when Steam is not installed.
        /// </summary>
        public static SteamInstallation Detect(string configuredPath)
        {
            var steamExe = ResolveConfiguredPath(configuredPath) ?? FindSteamExe();
            if (steamExe == null)
            {
                return null;
            }

            var root = Path.GetDirectoryName(steamExe);
            return new SteamInstallation(steamExe, root, FindUserData(root));
        }

        public static string FindSteamExe()
        {
            var fromUser = ReadRegistryValue(Registry.CurrentUser, @"Software\Valve\Steam", "SteamExe");
            var resolved = ResolveConfiguredPath(fromUser);
            if (resolved != null)
            {
                return resolved;
            }

            var userPath = ReadRegistryValue(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath");
            resolved = ResolveConfiguredPath(userPath);
            if (resolved != null)
            {
                return resolved;
            }

            var machinePath = ReadRegistryValue(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath")
                              ?? ReadRegistryValue(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath");
            resolved = ResolveConfiguredPath(machinePath);
            if (resolved != null)
            {
                return resolved;
            }

            var fallback = @"C:\Program Files (x86)\Steam\steam.exe";
            return File.Exists(fallback) ? fallback : null;
        }

        /// <summary>Accepts a folder, a steam.exe path or a registry style path with forward slashes.</summary>
        public static string ResolveConfiguredPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            var value = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
            if (value.EndsWith("steam.exe", StringComparison.OrdinalIgnoreCase) && File.Exists(value))
            {
                return Path.GetFullPath(value);
            }

            if (Directory.Exists(value))
            {
                var exe = Path.Combine(value, "steam.exe");
                if (File.Exists(exe))
                {
                    return Path.GetFullPath(exe);
                }
            }

            if (File.Exists(value) && value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                return Path.GetFullPath(value);
            }

            return null;
        }

        public static string FindUserData(string steamRoot)
        {
            var userdata = Path.Combine(steamRoot, "userdata");
            if (!Directory.Exists(userdata))
            {
                return null;
            }

            var active = ReadActiveUser();
            if (active > 0)
            {
                var activeDir = Path.Combine(userdata, active.ToString(CultureInfo.InvariantCulture));
                if (Directory.Exists(activeDir))
                {
                    return activeDir;
                }
            }

            var directories = Directory.GetDirectories(userdata);
            var withShortcuts = new List<string>();
            foreach (var directory in directories)
            {
                if (File.Exists(Path.Combine(directory, "config", "shortcuts.vdf")))
                {
                    withShortcuts.Add(directory);
                }
            }

            if (withShortcuts.Count == 1)
            {
                return withShortcuts[0];
            }

            if (withShortcuts.Count > 1)
            {
                var newest = withShortcuts[0];
                var newestTime = File.GetLastWriteTimeUtc(Path.Combine(newest, "config", "shortcuts.vdf"));
                for (var i = 1; i < withShortcuts.Count; i++)
                {
                    var time = File.GetLastWriteTimeUtc(Path.Combine(withShortcuts[i], "config", "shortcuts.vdf"));
                    if (time > newestTime)
                    {
                        newest = withShortcuts[i];
                        newestTime = time;
                    }
                }

                return newest;
            }

            return directories.Length == 1 ? directories[0] : null;
        }

        private static int ReadActiveUser()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess"))
                {
                    var value = key?.GetValue("ActiveUser");
                    if (value != null)
                    {
                        return Convert.ToInt32(value, CultureInfo.InvariantCulture);
                    }
                }
            }
            catch (Exception)
            {
                // Registry access is best effort; the folder scan below is the fallback.
            }

            return 0;
        }

        private static string ReadRegistryValue(RegistryKey root, string keyPath, string valueName)
        {
            try
            {
                using (var key = root.OpenSubKey(keyPath))
                {
                    return key?.GetValue(valueName) as string;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    public static class SteamProcess
    {
        public static bool IsRunning()
        {
            try
            {
                return Process.GetProcessesByName("steam").Length > 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Asks Steam to close and waits for it. Never kills the process.</summary>
        public static bool Shutdown(string steamExePath, TimeSpan timeout)
        {
            if (!IsRunning())
            {
                return true;
            }

            try
            {
                Process.Start(new ProcessStartInfo(steamExePath, "-shutdown")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
            }
            catch (Exception)
            {
                return false;
            }

            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < timeout)
            {
                if (!IsRunning())
                {
                    return true;
                }

                Thread.Sleep(250);
            }

            return !IsRunning();
        }

        public static bool Start(string steamExePath)
        {
            try
            {
                Process.Start(new ProcessStartInfo(steamExePath, "-silent")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
