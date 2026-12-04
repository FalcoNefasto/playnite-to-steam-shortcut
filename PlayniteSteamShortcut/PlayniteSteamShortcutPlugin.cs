using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using PlayniteSteamShortcut.Services;

namespace PlayniteSteamShortcut
{
    public class PlayniteSteamShortcutPlugin : GenericPlugin
    {
        public const string PluginName = "Playnite to Steam Shortcut";

        public static readonly Guid PluginGuid = Guid.Parse("9C4E7A31-6B2D-4C8F-9A1B-2D5E8F0C3A71");

        private static readonly ILogger Logger = LogManager.GetLogger();
        private readonly SteamLinkService service;

        public PlayniteSteamShortcutSettings Settings { get; }

        public override Guid Id => PluginGuid;

        public PlayniteSteamShortcutPlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties
            {
                HasSettings = true
            };

            Settings = new PlayniteSteamShortcutSettings(this);

            var store = LinkRecordStore.Load(GetPluginUserDataPath());
            service = new SteamLinkService(api, Settings, store, Logger);

            Logger.Info("Steam Play Link loaded.");
        }

        public override ISettings GetSettings(bool firstRunSettings)
        {
            return Settings;
        }

        public override UserControl GetSettingsView(bool firstRunSettings)
        {
            return new PlayniteSteamShortcutSettingsView();
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            // Steam can rewrite app ids in shortcuts.vdf on its own. Re-align the
            // Playnite URLs at startup so old links keep working.
            try
            {
                var updated = service.Sync();
                if (updated > 0)
                {
                    Logger.Info("Steam URLs re-aligned at startup: " + updated + ".");
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Startup URL re-alignment failed.");
            }
        }

        private static string MainSection(string section) => "@" + PluginName + "|" + section;

        private static string GameSection(string section) => PluginName + "|" + section;

        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            return new List<MainMenuItem>
            {
                new MainMenuItem
                {
                    MenuSection = MainSection("Shortcut"),
                    Description = "Create shortcuts for all installed games...",
                    Action = item => ApplyGames(PlayniteApi.Database.Games.GetClone(), "all installed games")
                },
                new MainMenuItem
                {
                    MenuSection = MainSection("Shortcut"),
                    Description = "Sync URLs with Steam",
                    Action = item => SyncNow()
                },
                new MainMenuItem
                {
                    MenuSection = MainSection("Playtime"),
                    Description = "Import playtime from Steam...",
                    Action = item => ImportPlaytime(null)
                },
                new MainMenuItem
                {
                    MenuSection = MainSection("Playtime"),
                    Description = "Push playtime to Steam...",
                    Action = item => PushPlaytime(null)
                },
                new MainMenuItem
                {
                    MenuSection = MainSection("Playtime"),
                    Description = "Mix Steam + Playnite playtime...",
                    Action = item => MixPlaytime(null)
                },
                new MainMenuItem
                {
                    MenuSection = MainSection("Playtime"),
                    Description = "Manual Steam shortcuts: mix / import...",
                    Action = item => ManualShortcutPicker()
                },
                new MainMenuItem
                {
                    MenuSection = "@" + PluginName,
                    Description = "Settings...",
                    Action = item => OpenSettingsView()
                }
            };
        }

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            return new List<GameMenuItem>
            {
                new GameMenuItem
                {
                    MenuSection = GameSection("Shortcut"),
                    Description = "Create Steam shortcut",
                    Action = item => ApplyGames(args.Games, "selected games")
                },
                new GameMenuItem
                {
                    MenuSection = GameSection("Shortcut"),
                    Description = "Remove from Steam...",
                    Action = item => RemoveFromSteam(args.Games)
                },
                new GameMenuItem
                {
                    MenuSection = GameSection("Shortcut"),
                    Description = "Restore original action",
                    Action = item => RestoreGames(args.Games)
                },
                new GameMenuItem
                {
                    MenuSection = GameSection("Playtime"),
                    Description = "Import playtime from Steam",
                    Action = item => ImportPlaytime(args.Games)
                },
                new GameMenuItem
                {
                    MenuSection = GameSection("Playtime"),
                    Description = "Push playtime to Steam",
                    Action = item => PushPlaytime(args.Games)
                },
                new GameMenuItem
                {
                    MenuSection = GameSection("Playtime"),
                    Description = "Mix Steam + Playnite playtime",
                    Action = item => MixPlaytime(args.Games)
                }
            };
        }

        private void ApplyGames(IEnumerable<Game> games, string label)
        {
            try
            {
                var restartSteam = Settings.AutoRestartSteam;

                if (!restartSteam && SteamProcess.IsRunning())
                {
                    var answer = PlayniteApi.Dialogs.ShowMessage(
                        "Steam is running. Adding shortcuts requires Steam to be closed and reopened." +
                        Environment.NewLine + Environment.NewLine +
                        "Restart Steam now?",
                        PluginName,
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);

                    if (answer != MessageBoxResult.Yes)
                    {
                        return;
                    }

                    restartSteam = true;
                }

                SteamApplyResult result = null;
                Exception failure = null;

                PlayniteApi.Dialogs.ActivateGlobalProgress(progress =>
                {
                    progress.IsIndeterminate = true;
                    progress.Text = "Creating Steam shortcuts...";

                    try
                    {
                        result = service.Apply(games, restartSteam);
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                    }
                }, new GlobalProgressOptions("Steam Play Link...")
                {
                    IsIndeterminate = true,
                    Cancelable = false
                });

                if (failure != null)
                {
                    throw failure;
                }

                ShowApplyResult(result, label);
            }
            catch (SteamLinkException ex)
            {
                PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, PluginName);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error while creating Steam shortcuts.");
                PlayniteApi.Dialogs.ShowErrorMessage(
                    "Error while creating Steam shortcuts:" +
                    Environment.NewLine + Environment.NewLine + ex.Message,
                    PluginName);
            }
        }

        private void ShowApplyResult(SteamApplyResult result, string label)
        {
            if (result == null)
            {
                return;
            }

            if (result.Linked.Count == 0 && result.Skipped.Count == 0)
            {
                PlayniteApi.Dialogs.ShowMessage(
                    "No games to process in " + label + ".",
                    PluginName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var message = new StringBuilder();
            message.AppendLine("Steam shortcuts created or updated: " + result.Linked.Count);

            if (result.SteamWasRestarted)
            {
                message.AppendLine("Steam was restarted to apply the changes.");
            }

            if (result.ArtworkFiles > 0)
            {
                message.AppendLine("Playnite artwork files copied to Steam: " + result.ArtworkFiles);
            }

            if (result.SeededPlaytime > 0)
            {
                message.AppendLine("Playtime from Playnite written to Steam: " + result.SeededPlaytime + " game(s).");
            }

            if (result.Skipped.Count > 0)
            {
                message.AppendLine();
                message.AppendLine("Skipped: " + result.Skipped.Count);

                foreach (var skipped in result.Skipped.Take(12))
                {
                    message.AppendLine("- " + skipped.GameName + ": " + skipped.Reason);
                }

                if (result.Skipped.Count > 12)
                {
                    message.AppendLine("- ... and " + (result.Skipped.Count - 12) + " more.");
                }
            }

            PlayniteApi.Dialogs.ShowMessage(
                message.ToString(),
                PluginName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            if (result.Linked.Count > 0)
            {
                PlayniteApi.Notifications.Add(
                    "PlayniteSteamShortcut",
                    "Steam Play Link: " + result.Linked.Count + " game(s) linked to Steam.",
                    NotificationType.Info);
            }
        }

        private void ImportPlaytime(IEnumerable<Game> games)
        {
            try
            {
                var answer = PlayniteApi.Dialogs.ShowMessage(
                    "Playnite playtime will be set to the total recorded by Steam (minutes x 60)." +
                    Environment.NewLine +
                    "Current Playnite values will be replaced." +
                    Environment.NewLine + Environment.NewLine +
                    "Continue?",
                    PluginName,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (answer != MessageBoxResult.Yes)
                {
                    return;
                }

                PlaytimeImportResult result = null;
                Exception failure = null;

                PlayniteApi.Dialogs.ActivateGlobalProgress(progress =>
                {
                    progress.IsIndeterminate = true;
                    progress.Text = "Reading playtime from Steam...";

                    try
                    {
                        result = games == null
                            ? service.ImportPlaytimeForAllLinked()
                            : service.ImportPlaytime(games);
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                    }
                }, new GlobalProgressOptions("Steam Play Link...")
                {
                    IsIndeterminate = true,
                    Cancelable = false
                });

                if (failure != null)
                {
                    throw failure;
                }

                ShowImportResult(result);
            }
            catch (SteamLinkException ex)
            {
                PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, PluginName);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error while importing playtime from Steam.");
                PlayniteApi.Dialogs.ShowErrorMessage(
                    "Error while importing playtime from Steam:" +
                    Environment.NewLine + Environment.NewLine + ex.Message,
                    PluginName);
            }
        }

        private void ShowImportResult(PlaytimeImportResult result)
        {
            if (result == null)
            {
                return;
            }

            if (result.Imported.Count == 0 && result.Skipped.Count == 0)
            {
                PlayniteApi.Dialogs.ShowMessage(
                    "No games linked to Steam by this plugin.",
                    PluginName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var message = new StringBuilder();
            message.AppendLine("Playtime imported from Steam: " + result.Imported.Count);

            foreach (var entry in result.Imported.Take(20))
            {
                message.AppendLine(
                    "- " + entry.GameName + ": " + entry.Minutes + " min = " +
                    entry.Seconds.ToString("N0") + " s (was: " +
                    entry.PreviousSeconds.ToString("N0") + " s)");
            }

            if (result.Imported.Count > 20)
            {
                message.AppendLine("- ... and " + (result.Imported.Count - 20) + " more.");
            }

            if (result.Skipped.Count > 0)
            {
                message.AppendLine();
                message.AppendLine("Skipped: " + result.Skipped.Count);

                foreach (var skipped in result.Skipped.Take(10))
                {
                    message.AppendLine("- " + skipped.GameName + ": " + skipped.Reason);
                }

                if (result.Skipped.Count > 10)
                {
                    message.AppendLine("- ... and " + (result.Skipped.Count - 10) + " more.");
                }
            }

            PlayniteApi.Dialogs.ShowMessage(
                message.ToString(),
                PluginName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            if (result.Imported.Count > 0)
            {
                PlayniteApi.Notifications.Add(
                    "PlayniteSteamShortcutPlaytime",
                    "Playtime synced from Steam for " + result.Imported.Count + " game(s).",
                    NotificationType.Info);
            }
        }

        private void PushPlaytime(IEnumerable<Game> games)
        {
            try
            {
                var preview = games == null
                    ? service.PreviewPushForAllLinked()
                    : service.PreviewPush(games);

                var lowering = preview.Where(p => p.WouldLower).ToList();

                var text = new StringBuilder();
                text.AppendLine("Playnite playtime will be written to Steam, rounded to whole minutes.");

                if (lowering.Count > 0)
                {
                    text.AppendLine();
                    text.AppendLine("Warning: for " + lowering.Count +
                                    " game(s) Steam already has the same or more time:");
                    foreach (var item in lowering.Take(5))
                    {
                        text.AppendLine("- " + item.GameName + ": Steam " +
                                        FormatPlaytime(item.SteamSeconds) + ", Playnite " +
                                        FormatPlaytime(item.PlayniteSeconds));
                    }

                    if (lowering.Count > 5)
                    {
                        text.AppendLine("- ... and " + (lowering.Count - 5) + " more.");
                    }

                    text.AppendLine();
                    text.AppendLine("If you continue, Steam's value will be overwritten with Playnite's time.");
                }

                text.AppendLine();
                text.AppendLine("Steam will be closed and reopened if it is running.");
                text.AppendLine();
                text.Append("Continue?");

                var answer = PlayniteApi.Dialogs.ShowMessage(
                    text.ToString(),
                    PluginName,
                    MessageBoxButton.YesNo,
                    lowering.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question);

                if (answer != MessageBoxResult.Yes)
                {
                    return;
                }

                PlaytimePushResult result = null;
                Exception failure = null;

                PlayniteApi.Dialogs.ActivateGlobalProgress(progress =>
                {
                    progress.IsIndeterminate = true;
                    progress.Text = "Writing playtime to Steam...";

                    try
                    {
                        result = games == null
                            ? service.PushPlaytimeForAllLinked(true, true)
                            : service.PushPlaytime(games, true, true);
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                    }
                }, new GlobalProgressOptions("Steam Play Link...")
                {
                    IsIndeterminate = true,
                    Cancelable = false
                });

                if (failure != null)
                {
                    throw failure;
                }

                ShowPushResult(result);
            }
            catch (SteamLinkException ex)
            {
                PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, PluginName);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error while writing playtime to Steam.");
                PlayniteApi.Dialogs.ShowErrorMessage(
                    "Error while writing playtime to Steam:" +
                    Environment.NewLine + Environment.NewLine + ex.Message,
                    PluginName);
            }
        }

        private void ShowPushResult(PlaytimePushResult result)
        {
            if (result == null)
            {
                return;
            }

            if (result.Pushed.Count == 0 && result.Skipped.Count == 0)
            {
                PlayniteApi.Dialogs.ShowMessage(
                    "No games linked to Steam by this plugin.",
                    PluginName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var message = new StringBuilder();
            message.AppendLine("Playtime written to Steam: " + result.Pushed.Count);

            foreach (var entry in result.Pushed.Take(20))
            {
                message.AppendLine(
                    "- " + entry.GameName + ": " + entry.Seconds.ToString("N0") +
                    " s = " + entry.Minutes + " min (Steam had: " +
                    entry.PreviousSteamSeconds.ToString("N0") + " s)");
            }

            if (result.Pushed.Count > 20)
            {
                message.AppendLine("- ... and " + (result.Pushed.Count - 20) + " more.");
            }

            if (result.Skipped.Count > 0)
            {
                message.AppendLine();
                message.AppendLine("Skipped: " + result.Skipped.Count);

                foreach (var skipped in result.Skipped.Take(10))
                {
                    message.AppendLine("- " + skipped.GameName + ": " + skipped.Reason);
                }

                if (result.Skipped.Count > 10)
                {
                    message.AppendLine("- ... and " + (result.Skipped.Count - 10) + " more.");
                }
            }

            PlayniteApi.Dialogs.ShowMessage(
                message.ToString(),
                PluginName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            if (result.Pushed.Count > 0)
            {
                PlayniteApi.Notifications.Add(
                    "PlayniteSteamShortcutPush",
                    "Playtime written to Steam for " + result.Pushed.Count + " game(s).",
                    NotificationType.Info);
            }
        }

        private void MixPlaytime(IEnumerable<Game> games)
        {
            try
            {
                var answer = PlayniteApi.Dialogs.ShowMessage(
                    "Add Steam and Playnite playtime together?" +
                    Environment.NewLine + Environment.NewLine +
                    "For each game: total = Playnite seconds + Steam seconds (minutes x 60). " +
                    "Both counters are then set to the same total." +
                    Environment.NewLine +
                    "Note: sessions counted by both Steam and Playnite may be summed twice." +
                    Environment.NewLine + Environment.NewLine +
                    "Warning: run this only once per game. Running it again would add the total to itself." +
                    Environment.NewLine +
                    "Steam will be closed and reopened if it is running." +
                    Environment.NewLine + Environment.NewLine +
                    "Continue?",
                    PluginName,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (answer != MessageBoxResult.Yes)
                {
                    return;
                }

                const bool restartSteam = true;
                PlaytimeMixResult result = null;
                Exception failure = null;

                PlayniteApi.Dialogs.ActivateGlobalProgress(progress =>
                {
                    progress.IsIndeterminate = true;
                    progress.Text = "Mixing Steam and Playnite playtime...";

                    try
                    {
                        result = games == null
                            ? service.MixPlaytimeForAllLinked(restartSteam)
                            : service.MixPlaytime(games, restartSteam);
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                    }
                }, new GlobalProgressOptions("Steam Play Link...")
                {
                    IsIndeterminate = true,
                    Cancelable = false
                });

                if (failure != null)
                {
                    throw failure;
                }

                ShowMixResult(result);
            }
            catch (SteamLinkException ex)
            {
                PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, PluginName);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error while mixing Steam and Playnite playtime.");
                PlayniteApi.Dialogs.ShowErrorMessage(
                    "Error while mixing playtime:" +
                    Environment.NewLine + Environment.NewLine + ex.Message,
                    PluginName);
            }
        }

        private void ShowMixResult(PlaytimeMixResult result)
        {
            if (result == null)
            {
                return;
            }

            if (result.Mixed.Count == 0 && result.Skipped.Count == 0)
            {
                PlayniteApi.Dialogs.ShowMessage(
                    "No games linked to Steam by this plugin.",
                    PluginName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var message = new StringBuilder();
            message.AppendLine("Playtime mixed: " + result.Mixed.Count);

            foreach (var entry in result.Mixed.Take(20))
            {
                message.AppendLine(
                    "- " + entry.GameName + ": Playnite " + entry.PlayniteSeconds.ToString("N0") +
                    " s + Steam " + entry.SteamSeconds.ToString("N0") +
                    " s = " + entry.TotalSeconds.ToString("N0") + " s");
            }

            if (result.Mixed.Count > 20)
            {
                message.AppendLine("- ... and " + (result.Mixed.Count - 20) + " more.");
            }

            if (result.Skipped.Count > 0)
            {
                message.AppendLine();
                message.AppendLine("Skipped: " + result.Skipped.Count);

                foreach (var skipped in result.Skipped.Take(10))
                {
                    message.AppendLine("- " + skipped.GameName + ": " + skipped.Reason);
                }

                if (result.Skipped.Count > 10)
                {
                    message.AppendLine("- ... and " + (result.Skipped.Count - 10) + " more.");
                }
            }

            PlayniteApi.Dialogs.ShowMessage(
                message.ToString(),
                PluginName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            if (result.Mixed.Count > 0)
            {
                PlayniteApi.Notifications.Add(
                    "PlayniteSteamShortcutMix",
                    "Playtime mixed and written to both Playnite and Steam for " +
                    result.Mixed.Count + " game(s).",
                    NotificationType.Info);
            }
        }

        private void ManualShortcutPicker()
        {
            try
            {
                var shortcuts = service.GetManualShortcuts();
                if (shortcuts.Count == 0)
                {
                    PlayniteApi.Dialogs.ShowMessage(
                        "No manually added Steam shortcuts were matched to Playnite games.",
                        PluginName,
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                var options = shortcuts
                    .Select(s => new GenericItemOption(
                        s.Name,
                        "Steam: " + FormatPlaytime(s.SteamSeconds) +
                        "   |   Playnite: " + FormatPlaytime(s.PlayniteSeconds)))
                    .ToList();

                var picked = PlayniteApi.Dialogs.ChooseItemWithSearch(
                    options,
                    search => string.IsNullOrWhiteSpace(search)
                        ? options
                        : options.Where(o => o.Name != null &&
                                             o.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0).ToList(),
                    string.Empty,
                    "Manual Steam shortcuts");

                if (picked == null)
                {
                    return;
                }

                var index = options.IndexOf(picked);
                if (index < 0)
                {
                    return;
                }

                var selected = shortcuts[index];

                var choice = PlayniteApi.Dialogs.ShowMessage(
                    selected.Name + Environment.NewLine +
                    "Steam: " + FormatPlaytime(selected.SteamSeconds) +
                    " (" + (selected.SteamSeconds / 60UL) + " min)" + Environment.NewLine +
                    "Playnite: " + FormatPlaytime(selected.PlayniteSeconds) +
                    Environment.NewLine + Environment.NewLine +
                    "What do you want to do?",
                    PluginName,
                    MessageBoxImage.Question,
                    new List<MessageBoxOption>
                    {
                        new MessageBoxOption("Mix totals", true, false),
                        new MessageBoxOption("Import from Steam", false, false),
                        new MessageBoxOption("Cancel", false, true)
                    });

                if (choice == null || choice.IsCancel ||
                    string.Equals(choice.Title, "Cancel", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                if (choice.Title.StartsWith("Mix", StringComparison.OrdinalIgnoreCase))
                {
                    MixManual(selected);
                }
                else
                {
                    ImportManual(selected);
                }
            }
            catch (SteamLinkException ex)
            {
                PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, PluginName);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error while listing manual Steam shortcuts.");
                PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, PluginName);
            }
        }

        private void MixManual(ManualSteamShortcut shortcut)
        {
            try
            {
                var answer = PlayniteApi.Dialogs.ShowMessage(
                    "Mix Steam and Playnite playtime for \"" + shortcut.Name + "\"?" +
                    Environment.NewLine + Environment.NewLine +
                    "Both counters will be set to Playnite + Steam (rounded to whole minutes)." +
                    Environment.NewLine +
                    "Note: sessions counted by both Steam and Playnite may be summed twice." +
                    Environment.NewLine +
                    "Steam will be closed and reopened if it is running." +
                    Environment.NewLine + Environment.NewLine +
                    "Continue?",
                    PluginName,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (answer != MessageBoxResult.Yes)
                {
                    return;
                }

                PlaytimeMixResult result = null;
                Exception failure = null;

                PlayniteApi.Dialogs.ActivateGlobalProgress(progress =>
                {
                    progress.IsIndeterminate = true;
                    progress.Text = "Mixing Steam and Playnite playtime...";

                    try
                    {
                        result = service.MixManual(shortcut, true);
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                    }
                }, new GlobalProgressOptions("Steam Play Link...")
                {
                    IsIndeterminate = true,
                    Cancelable = false
                });

                if (failure != null)
                {
                    throw failure;
                }

                ShowMixResult(result);
            }
            catch (SteamLinkException ex)
            {
                PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, PluginName);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error while mixing the manual Steam shortcut playtime.");
                PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, PluginName);
            }
        }

        private void ImportManual(ManualSteamShortcut shortcut)
        {
            try
            {
                PlaytimeImportResult result = null;
                Exception failure = null;

                PlayniteApi.Dialogs.ActivateGlobalProgress(progress =>
                {
                    progress.IsIndeterminate = true;
                    progress.Text = "Reading playtime from Steam...";

                    try
                    {
                        result = service.ImportManual(shortcut);
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                    }
                }, new GlobalProgressOptions("Steam Play Link...")
                {
                    IsIndeterminate = true,
                    Cancelable = false
                });

                if (failure != null)
                {
                    throw failure;
                }

                ShowImportResult(result);
            }
            catch (SteamLinkException ex)
            {
                PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, PluginName);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error while importing the manual Steam shortcut playtime.");
                PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, PluginName);
            }
        }

        private void RemoveFromSteam(IEnumerable<Game> games)
        {
            try
            {
                var confirm = PlayniteApi.Dialogs.ShowMessage(
                    "Remove the Steam shortcut(s) and the artwork created by this plugin?" +
                    Environment.NewLine + Environment.NewLine +
                    "The original Playnite action will be restored when possible.",
                    PluginName,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (confirm != MessageBoxResult.Yes)
                {
                    return;
                }

                var restartSteam = Settings.AutoRestartSteam;
                if (!restartSteam && SteamProcess.IsRunning())
                {
                    var answer = PlayniteApi.Dialogs.ShowMessage(
                        "Steam is running. Removing shortcuts requires Steam to be closed and reopened." +
                        Environment.NewLine + Environment.NewLine +
                        "Restart Steam now?",
                        PluginName,
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);

                    if (answer != MessageBoxResult.Yes)
                    {
                        return;
                    }

                    restartSteam = true;
                }

                RemoveShortcutResult result = null;
                Exception failure = null;

                PlayniteApi.Dialogs.ActivateGlobalProgress(progress =>
                {
                    progress.IsIndeterminate = true;
                    progress.Text = "Removing Steam shortcuts...";

                    try
                    {
                        result = service.RemoveFromSteam(games, restartSteam);
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                    }
                }, new GlobalProgressOptions("Steam Play Link...")
                {
                    IsIndeterminate = true,
                    Cancelable = false
                });

                if (failure != null)
                {
                    throw failure;
                }

                ShowRemoveResult(result);
            }
            catch (SteamLinkException ex)
            {
                PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, PluginName);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error while removing Steam shortcuts.");
                PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, PluginName);
            }
        }

        private void ShowRemoveResult(RemoveShortcutResult result)
        {
            if (result == null)
            {
                return;
            }

            if (result.Removed.Count == 0 && result.Skipped.Count == 0)
            {
                PlayniteApi.Dialogs.ShowMessage(
                    "Nothing to remove.",
                    PluginName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var message = new StringBuilder();
            message.AppendLine("Steam shortcuts removed: " + result.Removed.Count);

            if (result.SteamWasRestarted)
            {
                message.AppendLine("Steam was restarted to apply the changes.");
            }

            foreach (var removed in result.Removed.Take(20))
            {
                message.AppendLine("- " + removed.GameName);
            }

            if (result.Skipped.Count > 0)
            {
                message.AppendLine();
                message.AppendLine("Skipped: " + result.Skipped.Count);

                foreach (var skipped in result.Skipped.Take(10))
                {
                    message.AppendLine("- " + skipped.GameName + ": " + skipped.Reason);
                }
            }

            PlayniteApi.Dialogs.ShowMessage(
                message.ToString(),
                PluginName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        private static string FormatPlaytime(ulong seconds)
        {
            var span = TimeSpan.FromSeconds((double)seconds);
            return string.Format("{0}h {1:00}m", (long)span.TotalHours, span.Minutes);
        }

        private void RestoreGames(IEnumerable<Game> games)
        {
            var count = 0;
            var names = new List<string>();

            try
            {
                using (PlayniteApi.Database.Games.BufferedUpdate())
                {
                    foreach (var game in games)
                    {
                        if (service.RestoreOriginal(game))
                        {
                            count++;
                            names.Add(game.Name);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error while restoring the original actions.");
                PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, PluginName);
                return;
            }

            if (count == 0)
            {
                PlayniteApi.Dialogs.ShowMessage(
                    "Nothing to restore: the selected games have no Steam link managed by this plugin.",
                    PluginName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            PlayniteApi.Dialogs.ShowMessage(
                "Original action restored for " + count + " game(s):" +
                Environment.NewLine + string.Join(Environment.NewLine, names.Take(20)) +
                (names.Count > 20 ? Environment.NewLine + "..." : string.Empty),
                PluginName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        private void SyncNow()
        {
            try
            {
                var updated = service.Sync();
                PlayniteApi.Dialogs.ShowMessage(
                    updated > 0
                        ? "Steam URLs re-aligned: " + updated + "."
                        : "No changes: the URLs already match Steam.",
                    PluginName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error while syncing with Steam.");
                PlayniteApi.Dialogs.ShowErrorMessage(
                    "Error while syncing with Steam:" +
                    Environment.NewLine + Environment.NewLine + ex.Message,
                    PluginName);
            }
        }
    }
}
