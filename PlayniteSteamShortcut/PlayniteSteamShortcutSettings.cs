using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Playnite.SDK;
using PlayniteSteamShortcut.Services;

namespace PlayniteSteamShortcut
{
    /// <summary>
    /// Plugin options. Playnite serializes the public properties to JSON; the
    /// plugin reference and the edit snapshot stay private and are not saved.
    /// </summary>
    public sealed class PlayniteSteamShortcutSettings : INotifyPropertyChanged, ISettings
    {
        private readonly PlayniteSteamShortcutPlugin plugin;
        private PlayniteSteamShortcutSettings editingClone;
        private string steamPathOverride = string.Empty;
        private bool autoRestartSteam;
        private bool usePlayniteArtwork = true;
        private bool overwriteExistingArtwork;

        public PlayniteSteamShortcutSettings()
        {
        }

        public PlayniteSteamShortcutSettings(PlayniteSteamShortcutPlugin plugin)
        {
            this.plugin = plugin;

            var saved = plugin?.LoadPluginSettings<PlayniteSteamShortcutSettings>();
            if (saved != null)
            {
                steamPathOverride = saved.SteamPathOverride ?? string.Empty;
                autoRestartSteam = saved.AutoRestartSteam;
                usePlayniteArtwork = saved.UsePlayniteArtwork;
                overwriteExistingArtwork = saved.OverwriteExistingArtwork;
            }
        }

        /// <summary>Optional: full path of steam.exe or of the Steam folder. Empty = auto detect.</summary>
        public string SteamPathOverride
        {
            get => steamPathOverride;
            set
            {
                if (steamPathOverride == value)
                {
                    return;
                }

                steamPathOverride = value ?? string.Empty;
                OnPropertyChanged();
            }
        }

        /// <summary>When true Steam is restarted without asking; when false a confirmation is shown.</summary>
        public bool AutoRestartSteam
        {
            get => autoRestartSteam;
            set
            {
                if (autoRestartSteam == value)
                {
                    return;
                }

                autoRestartSteam = value;
                OnPropertyChanged();
            }
        }

        /// <summary>Copies Playnite cover, background and icon into Steam's local artwork.</summary>
        public bool UsePlayniteArtwork
        {
            get => usePlayniteArtwork;
            set
            {
                if (usePlayniteArtwork == value)
                {
                    return;
                }

                usePlayniteArtwork = value;
                OnPropertyChanged();
            }
        }

        /// <summary>When false, artwork already present in Steam is left untouched.</summary>
        public bool OverwriteExistingArtwork
        {
            get => overwriteExistingArtwork;
            set
            {
                if (overwriteExistingArtwork == value)
                {
                    return;
                }

                overwriteExistingArtwork = value;
                OnPropertyChanged();
            }
        }

        public void BeginEdit()
        {
            editingClone = new PlayniteSteamShortcutSettings
            {
                SteamPathOverride = SteamPathOverride,
                AutoRestartSteam = AutoRestartSteam,
                UsePlayniteArtwork = UsePlayniteArtwork,
                OverwriteExistingArtwork = OverwriteExistingArtwork
            };
        }

        public void CancelEdit()
        {
            if (editingClone == null)
            {
                return;
            }

            SteamPathOverride = editingClone.SteamPathOverride;
            AutoRestartSteam = editingClone.AutoRestartSteam;
            UsePlayniteArtwork = editingClone.UsePlayniteArtwork;
            OverwriteExistingArtwork = editingClone.OverwriteExistingArtwork;
        }

        public void EndEdit()
        {
            plugin?.SavePluginSettings(this);
        }

        public bool VerifySettings(out List<string> errors)
        {
            errors = new List<string>();

            if (!string.IsNullOrWhiteSpace(SteamPathOverride))
            {
                var resolved = SteamLocator.ResolveConfiguredPath(SteamPathOverride);
                if (resolved == null)
                {
                    errors.Add("The Steam path is not valid: point to steam.exe or to the Steam folder.");
                    return false;
                }
            }

            // Persist here as well: VerifySettings is always part of the ISettings contract.
            plugin?.SavePluginSettings(this);
            return true;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}


