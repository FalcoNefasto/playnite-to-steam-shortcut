using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteSteamShortcut.Services
{
    public sealed class LinkRecord
    {
        public Guid GameId { get; set; }
        public string GameName { get; set; }

        /// <summary>Executable path or launcher URI used as the Steam shortcut target.</summary>
        public string ExePath { get; set; }

        public bool IsUrlTarget { get; set; }
        public uint AppId { get; set; }
        public string Url { get; set; }
        public DateTime LinkedAtUtc { get; set; }

        /// <summary>True when the plugin had to create the play action (library integration).</summary>
        public bool AddedPlayAction { get; set; }

        /// <summary>Previous value of Game.IncludeLibraryPluginAction, used to restore it.</summary>
        public bool IncludeLibraryAction { get; set; }
    }

    public sealed class LinkRecordStore
    {
        private readonly string filePath;
        private readonly List<LinkRecord> records;

        private LinkRecordStore(string filePath, List<LinkRecord> records)
        {
            this.filePath = filePath;
            this.records = records ?? new List<LinkRecord>();
        }

        public IReadOnlyList<LinkRecord> Records => records;

        public static LinkRecordStore Load(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                directory = Path.Combine(Path.GetTempPath(), "PlayniteSteamShortcut");
            }

            var path = Path.Combine(directory, "links.json");
            List<LinkRecord> loaded = null;
            try
            {
                if (File.Exists(path))
                {
                    loaded = new JavaScriptSerializer().Deserialize<List<LinkRecord>>(File.ReadAllText(path));
                }
            }
            catch (Exception)
            {
                loaded = null;
            }

            return new LinkRecordStore(path, loaded);
        }

        public LinkRecord Get(Guid gameId)
        {
            return records.FirstOrDefault(r => r.GameId == gameId);
        }

        public void Upsert(LinkRecord record)
        {
            var existing = Get(record.GameId);
            if (existing == null)
            {
                records.Add(record);
                return;
            }

            existing.GameName = record.GameName;
            existing.ExePath = record.ExePath;
            existing.IsUrlTarget = record.IsUrlTarget;
            existing.AppId = record.AppId;
            existing.Url = record.Url;
            existing.LinkedAtUtc = record.LinkedAtUtc;
            existing.AddedPlayAction = record.AddedPlayAction;
            existing.IncludeLibraryAction = record.IncludeLibraryAction;
        }

        public void Remove(Guid gameId)
        {
            records.RemoveAll(r => r.GameId == gameId);
        }

        public void Save()
        {
            var directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(filePath, new JavaScriptSerializer().Serialize(records));
        }
    }

    public class SteamLinkException : Exception
    {
        public SteamLinkException(string message) : base(message)
        {
        }

        public SteamLinkException(string message, Exception inner) : base(message, inner)
        {
        }
    }

    public sealed class SteamRestartRequiredException : SteamLinkException
    {
        public SteamRestartRequiredException()
            : base("Steam is running: it must be restarted before the changes can be applied.")
        {
        }
    }

    public sealed class GameLinkResult
    {
        public string GameName { get; set; }
        public string Url { get; set; }
        public string Reason { get; set; }
    }

    public sealed class SteamApplyResult
    {
        public List<GameLinkResult> Linked { get; } = new List<GameLinkResult>();
        public List<GameLinkResult> Skipped { get; } = new List<GameLinkResult>();
        public bool SteamWasRestarted { get; set; }
        public int ArtworkFiles { get; set; }
        public int SeededPlaytime { get; set; }
    }

    public sealed class PlaytimePushEntry
    {
        public string GameName { get; set; }
        public ulong Seconds { get; set; }
        public long Minutes { get; set; }
        public ulong PreviousSteamSeconds { get; set; }
    }

    public sealed class PlaytimePushResult
    {
        public List<PlaytimePushEntry> Pushed { get; } = new List<PlaytimePushEntry>();
        public List<GameLinkResult> Skipped { get; } = new List<GameLinkResult>();
        public bool SteamWasRestarted { get; set; }
    }

    public sealed class PlaytimePushPreview
    {
        public string GameName { get; set; }
        public ulong PlayniteSeconds { get; set; }
        public ulong SteamSeconds { get; set; }

        /// <summary>True when pushing would lower (or keep equal) Steam's time.</summary>
        public bool WouldLower { get; set; }
    }

    /// <summary>A Steam shortcut that was not created by this plugin.</summary>
    public sealed class ManualSteamShortcut
    {
        public string Name { get; set; }
        public uint AppId { get; set; }
        public string Target { get; set; }
        public bool IsUrlTarget { get; set; }
        public ulong SteamSeconds { get; set; }
        public Guid GameId { get; set; }
        public string GameName { get; set; }
        public ulong PlayniteSeconds { get; set; }
    }

    public sealed class RemoveShortcutResult
    {
        public List<GameLinkResult> Removed { get; } = new List<GameLinkResult>();
        public List<GameLinkResult> Skipped { get; } = new List<GameLinkResult>();
        public bool SteamWasRestarted { get; set; }
    }

    public sealed class PlaytimeImportEntry
    {
        public string GameName { get; set; }
        public long Minutes { get; set; }
        public ulong Seconds { get; set; }
        public ulong PreviousSeconds { get; set; }
    }

    public sealed class PlaytimeImportResult
    {
        public List<PlaytimeImportEntry> Imported { get; } = new List<PlaytimeImportEntry>();
        public List<GameLinkResult> Skipped { get; } = new List<GameLinkResult>();
    }

    public sealed class PlaytimeMixEntry
    {
        public string GameName { get; set; }
        public ulong PlayniteSeconds { get; set; }
        public ulong SteamSeconds { get; set; }
        public ulong TotalSeconds { get; set; }
    }

    public sealed class PlaytimeMixResult
    {
        public List<PlaytimeMixEntry> Mixed { get; } = new List<PlaytimeMixEntry>();
        public List<GameLinkResult> Skipped { get; } = new List<GameLinkResult>();
        public bool SteamWasRestarted { get; set; }
    }

    /// <summary>
    /// Adds shortcuts to Steam and rewrites the Playnite play actions to point at them.
    /// </summary>
    public sealed class SteamLinkService
    {
        private readonly IPlayniteAPI api;
        private readonly PlayniteSteamShortcutSettings settings;
        private readonly LinkRecordStore store;
        private readonly ILogger logger;

        public SteamLinkService(
            IPlayniteAPI api,
            PlayniteSteamShortcutSettings settings,
            LinkRecordStore store,
            ILogger logger)
        {
            this.api = api;
            this.settings = settings;
            this.store = store;
            this.logger = logger;
        }

        public SteamInstallation DetectSteam()
        {
            return SteamLocator.Detect(settings.SteamPathOverride);
        }

        public SteamApplyResult Apply(IEnumerable<Game> games, bool restartSteamIfRunning)
        {
            if (games == null)
            {
                throw new ArgumentNullException(nameof(games));
            }

            var result = new SteamApplyResult();
            var steam = DetectSteam();
            if (steam == null)
            {
                throw new SteamLinkException(
                    "Steam was not found. Install Steam or set the path to steam.exe in the plugin settings.");
            }

            if (!steam.HasUserData)
            {
                throw new SteamLinkException(
                    "The Steam user data folder (userdata) was not found. Sign in to Steam at least once and try again.");
            }

            // A game already linked by this plugin has a Steam URL as play action, so
            // its executable has to be recovered from the record, the saved backup
            // action or the existing Steam shortcut.
            var lookupFile = SteamShortcutsFile.Load(steam.ShortcutsPath);
            var candidates = BuildCandidates(games, result, lookupFile);
            if (candidates.Count == 0)
            {
                return result;
            }

            var wasRunning = SteamProcess.IsRunning();
            if (wasRunning)
            {
                if (!restartSteamIfRunning)
                {
                    throw new SteamRestartRequiredException();
                }

                if (!SteamProcess.Shutdown(steam.SteamExePath, TimeSpan.FromSeconds(30)))
                {
                    throw new SteamLinkException(
                        "Steam did not close within 30 seconds. Close it manually and try again: the process is never killed.");
                }

                result.SteamWasRestarted = true;
            }

            try
            {
                var gridDirectory = Path.Combine(steam.UserDataPath, "config", "grid");
                var artwork = settings.UsePlayniteArtwork
                    ? new SteamArtworkService(
                        path => api.Database.GetFullFilePath(path),
                        settings.OverwriteExistingArtwork,
                        logger)
                    : null;

                var file = SteamShortcutsFile.Load(steam.ShortcutsPath);
                var entries = new List<Tuple<Candidate, SteamShortcut>>();

                foreach (var candidate in candidates)
                {
                    var entry = file.AddOrUpdate(
                        candidate.Name,
                        candidate.Target,
                        candidate.StartDir,
                        candidate.Arguments,
                        null);

                    if (artwork != null)
                    {
                        var icon = artwork.PrepareIcon(candidate.Game, entry, gridDirectory);
                        if (!string.IsNullOrEmpty(icon))
                        {
                            entry.Data.Set("icon", icon);
                        }
                    }

                    entries.Add(Tuple.Create(candidate, entry));
                }

                file.Save(steam.ShortcutsPath);
                logger.Info("shortcuts.vdf updated: " + steam.ShortcutsPath);

                if (artwork != null)
                {
                    foreach (var pair in entries)
                    {
                        result.ArtworkFiles += artwork.Apply(pair.Item1.Game, pair.Item2, gridDirectory);
                    }
                }

                result.SeededPlaytime = SeedSteamPlaytime(steam, entries);

                using (api.Database.Games.BufferedUpdate())
                {
                    foreach (var pair in entries)
                    {
                        var candidate = pair.Item1;
                        var entry = pair.Item2;
                        var url = entry.LaunchUrl;

                        var changed = PlayniteActionService.LinkToSteam(candidate.Game, url);
                        if (changed)
                        {
                            api.Database.Games.Update(candidate.Game);
                        }

                        store.Upsert(new LinkRecord
                        {
                            GameId = candidate.Game.Id,
                            GameName = candidate.Game.Name,
                            ExePath = candidate.Target,
                            IsUrlTarget = candidate.IsUrlTarget,
                            AppId = entry.AppId,
                            Url = url,
                            LinkedAtUtc = DateTime.UtcNow,
                            AddedPlayAction = candidate.AddedPlayAction,
                            IncludeLibraryAction = candidate.IncludeLibraryAction
                        });

                        result.Linked.Add(new GameLinkResult
                        {
                            GameName = candidate.Game.Name,
                            Url = url
                        });
                    }
                }

                store.Save();
                return result;
            }
            finally
            {
                if (result.SteamWasRestarted)
                {
                    SteamProcess.Start(steam.SteamExePath);
                }
            }
        }

        /// <summary>
        /// Re-reads shortcuts.vdf and repairs URLs whose app id Steam changed on its own.
        /// Only games whose play action is still a Steam link are touched.
        /// </summary>
        public int Sync()
        {
            var steam = DetectSteam();
            if (steam == null || !steam.HasUserData)
            {
                return 0;
            }

            var file = SteamShortcutsFile.Load(steam.ShortcutsPath);
            var updated = 0;
            var gridDirectory = Path.Combine(steam.UserDataPath, "config", "grid");
            var artwork = settings.UsePlayniteArtwork
                ? new SteamArtworkService(
                    path => api.Database.GetFullFilePath(path),
                    settings.OverwriteExistingArtwork,
                    logger)
                : null;

            using (api.Database.Games.BufferedUpdate())
            {
                foreach (var record in store.Records.ToList())
                {
                    var entry = file.FindByTarget(record.ExePath);
                    if (entry == null)
                    {
                        continue;
                    }

                    var url = entry.LaunchUrl;
                    if (entry.AppId == record.AppId &&
                        string.Equals(url, record.Url, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (artwork != null && entry.AppId != record.AppId)
                    {
                        artwork.SyncAppId(gridDirectory, record.AppId, entry.AppId);
                    }

                    record.AppId = entry.AppId;
                    record.Url = url;
                    updated++;

                    var game = api.Database.Games.Get(record.GameId);
                    if (game != null &&
                        PlayniteActionService.IsSteamLink(PlayniteActionService.GetPlayAction(game)))
                    {
                        PlayniteActionService.LinkToSteam(game, url);
                        api.Database.Games.Update(game);
                    }
                }
            }

            if (updated > 0)
            {
                store.Save();
            }

            return updated;
        }

        public bool RestoreOriginal(Game game)
        {
            if (game == null)
            {
                return false;
            }

            var record = store.Get(game.Id);
            var backup = PlayniteActionService.GetBackupAction(game, record?.ExePath);
            var backupPath = backup?.Path;

            if (!PlayniteActionService.RestoreOriginal(
                    game,
                    record?.ExePath,
                    record?.AddedPlayAction ?? false,
                    record?.IncludeLibraryAction ?? game.IncludeLibraryPluginAction))
            {
                return false;
            }

            api.Database.Games.Update(game);
            store.Remove(game.Id);
            store.Save();
            logger.Info("Original action restored for \"" + game.Name + "\" (" + backupPath + ").");
            return true;
        }

        /// <summary>
        /// Sets Playnite's playtime (seconds) to Steam's per-game total (whole minutes x 60).
        /// Only games linked by this plugin are considered.
        /// </summary>
        public PlaytimeImportResult ImportPlaytime(IEnumerable<Game> games)
        {
            var steam = DetectSteam();
            if (steam == null)
            {
                throw new SteamLinkException(
                    "Steam was not found. Install Steam or set the path to steam.exe in the plugin settings.");
            }

            var localConfig = SteamLocalPlaytime.GetLocalConfigPath(steam);
            if (string.IsNullOrEmpty(localConfig) || !File.Exists(localConfig))
            {
                throw new SteamLinkException(
                    "config/localconfig.vdf was not found in the Steam user data folder.");
            }

            var result = new PlaytimeImportResult();
            var manualFile = SteamShortcutsFile.Load(steam.ShortcutsPath);

            using (api.Database.Games.BufferedUpdate())
            {
                foreach (var game in games)
                {
                    if (game == null)
                    {
                        continue;
                    }

                    if (!TryResolveAppId(game, manualFile, out var appId))
                    {
                        SkipPlaytime(result, game, "no linked or matching manual Steam shortcut");
                        continue;
                    }

                    if (!SteamLocalPlaytime.TryGetMinutes(localConfig, appId, out var minutes))
                    {
                        SkipPlaytime(result, game, "Steam has no playtime for this game");
                        continue;
                    }

                    if (minutes <= 0)
                    {
                        SkipPlaytime(result, game, "Steam reports 0 minutes");
                        continue;
                    }

                    var seconds = (ulong)minutes * 60UL;
                    if (game.Playtime == seconds)
                    {
                        SkipPlaytime(result, game, "already in sync with Steam");
                        continue;
                    }

                    var previous = game.Playtime;
                    game.Playtime = seconds;
                    api.Database.Games.Update(game);

                    result.Imported.Add(new PlaytimeImportEntry
                    {
                        GameName = game.Name,
                        Minutes = minutes,
                        Seconds = seconds,
                        PreviousSeconds = previous
                    });
                }
            }

            if (result.Imported.Count > 0)
            {
                logger.Info("Imported Steam playtime for " + result.Imported.Count + " game(s).");
            }

            return result;
        }

        public PlaytimeImportResult ImportPlaytimeForAllLinked()
        {
            return ImportPlaytime(GetLinkedGames());
        }

        /// <summary>
        /// Adds Playnite and Steam playtime together and writes the same total
        /// (rounded to whole Steam minutes) to both sides.
        /// </summary>
        public PlaytimeMixResult MixPlaytime(IEnumerable<Game> games, bool restartSteamIfRunning)
        {
            var result = new PlaytimeMixResult();
            var steam = DetectSteam();
            if (steam == null)
            {
                throw new SteamLinkException(
                    "Steam was not found. Install Steam or set the path to steam.exe in the plugin settings.");
            }

            if (!steam.HasUserData)
            {
                throw new SteamLinkException(
                    "The Steam user data folder (userdata) was not found. Sign in to Steam at least once and try again.");
            }

            var localConfig = SteamLocalPlaytime.GetLocalConfigPath(steam);
            if (string.IsNullOrEmpty(localConfig) || !File.Exists(localConfig))
            {
                throw new SteamLinkException(
                    "config/localconfig.vdf was not found in the Steam user data folder.");
            }

            var manualFile = SteamShortcutsFile.Load(steam.ShortcutsPath);
            var wasRunning = SteamProcess.IsRunning();
            if (wasRunning)
            {
                if (!restartSteamIfRunning)
                {
                    throw new SteamRestartRequiredException();
                }

                if (!SteamProcess.Shutdown(steam.SteamExePath, TimeSpan.FromSeconds(30)))
                {
                    throw new SteamLinkException(
                        "Steam did not close within 30 seconds. Close it manually and try again: the process is never killed.");
                }

                result.SteamWasRestarted = true;
            }

            try
            {
                using (api.Database.Games.BufferedUpdate())
                {
                    foreach (var game in games)
                    {
                        if (game == null)
                        {
                            continue;
                        }

                        if (!TryResolveAppId(game, manualFile, out var appId))
                        {
                            SkipMix(result, game, "no linked or matching manual Steam shortcut");
                            continue;
                        }

                        var steamMinutes = SteamLocalPlaytime.TryGetMinutes(localConfig, appId, out var minutes)
                            ? minutes
                            : 0;
                        if (steamMinutes < 0)
                        {
                            steamMinutes = 0;
                        }

                        var steamSeconds = (ulong)steamMinutes * 60UL;
                        var playniteSeconds = game.Playtime;
                        var total = playniteSeconds + steamSeconds;

                        // Steam only stores whole minutes: align both counters to that value.
                        var totalMinutes = (long)((total + 30UL) / 60UL);
                        var alignedSeconds = (ulong)totalMinutes * 60UL;

                        if (!SteamLocalPlaytime.TrySetMinutes(localConfig, appId, totalMinutes))
                        {
                            SkipMix(result, game, "could not write playtime to Steam");
                            continue;
                        }

                        game.Playtime = alignedSeconds;
                        api.Database.Games.Update(game);

                        result.Mixed.Add(new PlaytimeMixEntry
                        {
                            GameName = game.Name,
                            PlayniteSeconds = playniteSeconds,
                            SteamSeconds = steamSeconds,
                            TotalSeconds = alignedSeconds
                        });
                    }
                }
            }
            finally
            {
                if (wasRunning)
                {
                    SteamProcess.Start(steam.SteamExePath);
                }
            }

            if (result.Mixed.Count > 0)
            {
                logger.Info("Mixed Steam and Playnite playtime for " + result.Mixed.Count + " game(s).");
            }

            return result;
        }

        public PlaytimeMixResult MixPlaytimeForAllLinked(bool restartSteamIfRunning)
        {
            return MixPlaytime(GetLinkedGames(), restartSteamIfRunning);
        }

        /// <summary>
        /// Writes Playnite's playtime to Steam (whole minutes). An existing higher
        /// Steam value is never lowered.
        /// </summary>
        public PlaytimePushResult PushPlaytime(
            IEnumerable<Game> games,
            bool restartSteamIfRunning,
            bool overwrite)
        {
            var result = new PlaytimePushResult();
            var steam = DetectSteam();
            if (steam == null)
            {
                throw new SteamLinkException(
                    "Steam was not found. Install Steam or set the path to steam.exe in the plugin settings.");
            }

            if (!steam.HasUserData)
            {
                throw new SteamLinkException(
                    "The Steam user data folder (userdata) was not found. Sign in to Steam at least once and try again.");
            }

            var localConfig = SteamLocalPlaytime.GetLocalConfigPath(steam);
            if (string.IsNullOrEmpty(localConfig) || !File.Exists(localConfig))
            {
                throw new SteamLinkException(
                    "config/localconfig.vdf was not found in the Steam user data folder.");
            }

            var manualFile = SteamShortcutsFile.Load(steam.ShortcutsPath);
            var wasRunning = SteamProcess.IsRunning();
            if (wasRunning)
            {
                if (!restartSteamIfRunning)
                {
                    throw new SteamRestartRequiredException();
                }

                if (!SteamProcess.Shutdown(steam.SteamExePath, TimeSpan.FromSeconds(30)))
                {
                    throw new SteamLinkException(
                        "Steam did not close within 30 seconds. Close it manually and try again: the process is never killed.");
                }

                result.SteamWasRestarted = true;
            }

            try
            {
                foreach (var game in games)
                {
                    if (game == null)
                    {
                        continue;
                    }

                    if (!TryResolveAppId(game, manualFile, out var appId))
                    {
                        SkipPush(result, game, "no linked or matching manual Steam shortcut");
                        continue;
                    }

                    var seconds = game.Playtime;
                    if (seconds == 0)
                    {
                        SkipPush(result, game, "Playnite reports 0 seconds");
                        continue;
                    }

                    var minutes = (long)((seconds + 30UL) / 60UL);
                    if (minutes <= 0)
                    {
                        SkipPush(result, game, "Playnite reports 0 minutes");
                        continue;
                    }

                    var current = SteamLocalPlaytime.TryGetMinutes(localConfig, appId, out var existing)
                        ? existing
                        : 0;

                    if (!overwrite && minutes <= current)
                    {
                        SkipPush(result, game, "Steam already has equal or more time");
                        continue;
                    }

                    if (!SteamLocalPlaytime.TrySetMinutes(localConfig, appId, minutes))
                    {
                        SkipPush(result, game, "could not write playtime to Steam");
                        continue;
                    }

                    result.Pushed.Add(new PlaytimePushEntry
                    {
                        GameName = game.Name,
                        Seconds = seconds,
                        Minutes = minutes,
                        PreviousSteamSeconds = (ulong)Math.Max(0, current) * 60UL
                    });
                }
            }
            finally
            {
                if (wasRunning)
                {
                    SteamProcess.Start(steam.SteamExePath);
                }
            }

            if (result.Pushed.Count > 0)
            {
                logger.Info("Wrote Playnite playtime to Steam for " + result.Pushed.Count + " game(s).");
            }

            return result;
        }

        public PlaytimePushResult PushPlaytimeForAllLinked(bool restartSteamIfRunning, bool overwrite)
        {
            return PushPlaytime(GetLinkedGames(), restartSteamIfRunning, overwrite);
        }

        /// <summary>
        /// Shows which games would have their Steam time lowered (or kept equal)
        /// by pushing Playnite's value, so the user can confirm the overwrite.
        /// </summary>
        public List<PlaytimePushPreview> PreviewPush(IEnumerable<Game> games)
        {
            var result = new List<PlaytimePushPreview>();
            var steam = DetectSteam();
            if (steam == null || !steam.HasUserData)
            {
                return result;
            }

            var localConfig = SteamLocalPlaytime.GetLocalConfigPath(steam);
            if (string.IsNullOrEmpty(localConfig) || !File.Exists(localConfig))
            {
                return result;
            }

            var manualFile = SteamShortcutsFile.Load(steam.ShortcutsPath);

            foreach (var game in games)
            {
                if (game == null || !TryResolveAppId(game, manualFile, out var appId))
                {
                    continue;
                }

                var steamMinutes = SteamLocalPlaytime.TryGetMinutes(localConfig, appId, out var minutes)
                    ? Math.Max(0, minutes)
                    : 0;

                var playniteSeconds = game.Playtime;
                var playniteMinutes = (long)((playniteSeconds + 30UL) / 60UL);

                result.Add(new PlaytimePushPreview
                {
                    GameName = game.Name,
                    PlayniteSeconds = playniteSeconds,
                    SteamSeconds = (ulong)steamMinutes * 60UL,
                    WouldLower = playniteMinutes <= steamMinutes
                });
            }

            return result;
        }

        public List<PlaytimePushPreview> PreviewPushForAllLinked()
        {
            return PreviewPush(GetLinkedGames());
        }

        /// <summary>
        /// Lists Steam shortcuts that were not created by this plugin but can be
        /// matched to a Playnite game (by Steam URL app id, name or executable).
        /// </summary>
        public List<ManualSteamShortcut> GetManualShortcuts()
        {
            var result = new List<ManualSteamShortcut>();
            var steam = DetectSteam();
            if (steam == null || !steam.HasUserData)
            {
                return result;
            }

            var localConfig = SteamLocalPlaytime.GetLocalConfigPath(steam);
            var file = SteamShortcutsFile.Load(steam.ShortcutsPath);

            var managed = new HashSet<uint>();
            foreach (var record in store.Records)
            {
                managed.Add(record.AppId);
            }

            var games = api.Database.Games.GetClone().ToList();

            foreach (var shortcut in file.Shortcuts)
            {
                if (managed.Contains(shortcut.AppId))
                {
                    continue;
                }

                var game = MatchPlayniteGame(shortcut, games);
                if (game == null)
                {
                    continue;
                }

                var minutes = 0L;
                if (!string.IsNullOrEmpty(localConfig) && File.Exists(localConfig))
                {
                    SteamLocalPlaytime.TryGetMinutes(localConfig, shortcut.AppId, out minutes);
                }

                if (minutes < 0)
                {
                    minutes = 0;
                }

                result.Add(new ManualSteamShortcut
                {
                    Name = shortcut.AppName,
                    AppId = shortcut.AppId,
                    Target = shortcut.Target,
                    IsUrlTarget = shortcut.IsUrlTarget,
                    SteamSeconds = (ulong)minutes * 60UL,
                    GameId = game.Id,
                    GameName = game.Name,
                    PlayniteSeconds = game.Playtime
                });
            }

            return result
                .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        /// <summary>Steam → Playnite for a manual shortcut.</summary>
        public PlaytimeImportResult ImportManual(ManualSteamShortcut shortcut)
        {
            var result = new PlaytimeImportResult();
            var steam = DetectSteam();
            if (steam == null || !steam.HasUserData)
            {
                throw new SteamLinkException("Steam was not found.");
            }

            var localConfig = SteamLocalPlaytime.GetLocalConfigPath(steam);
            if (string.IsNullOrEmpty(localConfig) || !File.Exists(localConfig))
            {
                throw new SteamLinkException(
                    "config/localconfig.vdf was not found in the Steam user data folder.");
            }

            var game = api.Database.Games.Get(shortcut.GameId);
            if (game == null)
            {
                throw new SteamLinkException("The Playnite game no longer exists.");
            }

            if (!SteamLocalPlaytime.TryGetMinutes(localConfig, shortcut.AppId, out var minutes))
            {
                throw new SteamLinkException("Steam has no playtime for this shortcut.");
            }

            if (minutes < 0)
            {
                minutes = 0;
            }

            var seconds = (ulong)minutes * 60UL;
            var previous = game.Playtime;

            game.Playtime = seconds;
            api.Database.Games.Update(game);

            result.Imported.Add(new PlaytimeImportEntry
            {
                GameName = game.Name,
                Minutes = minutes,
                Seconds = seconds,
                PreviousSeconds = previous
            });

            return result;
        }

        /// <summary>Playnite + Steam → both, for a manual shortcut.</summary>
        public PlaytimeMixResult MixManual(ManualSteamShortcut shortcut, bool restartSteamIfRunning)
        {
            var result = new PlaytimeMixResult();
            var steam = DetectSteam();
            if (steam == null || !steam.HasUserData)
            {
                throw new SteamLinkException("Steam was not found.");
            }

            var localConfig = SteamLocalPlaytime.GetLocalConfigPath(steam);
            if (string.IsNullOrEmpty(localConfig) || !File.Exists(localConfig))
            {
                throw new SteamLinkException(
                    "config/localconfig.vdf was not found in the Steam user data folder.");
            }

            var game = api.Database.Games.Get(shortcut.GameId);
            if (game == null)
            {
                throw new SteamLinkException("The Playnite game no longer exists.");
            }

            var wasRunning = SteamProcess.IsRunning();
            if (wasRunning)
            {
                if (!restartSteamIfRunning)
                {
                    throw new SteamRestartRequiredException();
                }

                if (!SteamProcess.Shutdown(steam.SteamExePath, TimeSpan.FromSeconds(30)))
                {
                    throw new SteamLinkException(
                        "Steam did not close within 30 seconds. Close it manually and try again: the process is never killed.");
                }

                result.SteamWasRestarted = true;
            }

            try
            {
                var steamMinutes = SteamLocalPlaytime.TryGetMinutes(localConfig, shortcut.AppId, out var minutes)
                    ? Math.Max(0, minutes)
                    : 0;
                var steamSeconds = (ulong)steamMinutes * 60UL;
                var playniteSeconds = game.Playtime;
                var total = playniteSeconds + steamSeconds;
                var totalMinutes = (long)((total + 30UL) / 60UL);
                var alignedSeconds = (ulong)totalMinutes * 60UL;

                if (!SteamLocalPlaytime.TrySetMinutes(localConfig, shortcut.AppId, totalMinutes))
                {
                    throw new SteamLinkException("Could not write playtime to Steam.");
                }

                game.Playtime = alignedSeconds;
                api.Database.Games.Update(game);

                result.Mixed.Add(new PlaytimeMixEntry
                {
                    GameName = game.Name,
                    PlayniteSeconds = playniteSeconds,
                    SteamSeconds = steamSeconds,
                    TotalSeconds = alignedSeconds
                });
            }
            finally
            {
                if (wasRunning)
                {
                    SteamProcess.Start(steam.SteamExePath);
                }
            }

            return result;
        }

        /// <summary>Removes the Steam shortcut and restores the Playnite action.</summary>
        public RemoveShortcutResult RemoveFromSteam(IEnumerable<Game> games, bool restartSteamIfRunning)
        {
            var result = new RemoveShortcutResult();
            var steam = DetectSteam();
            if (steam == null)
            {
                throw new SteamLinkException(
                    "Steam was not found. Install Steam or set the path to steam.exe in the plugin settings.");
            }

            if (!steam.HasUserData)
            {
                throw new SteamLinkException(
                    "The Steam user data folder (userdata) was not found. Sign in to Steam at least once and try again.");
            }

            var lookup = SteamShortcutsFile.Load(steam.ShortcutsPath);
            var removals = new List<RemovalTarget>();

            foreach (var game in games)
            {
                if (game == null)
                {
                    continue;
                }

                var record = store.Get(game.Id);
                SteamShortcut shortcut = null;

                if (record != null && !string.IsNullOrWhiteSpace(record.ExePath))
                {
                    shortcut = lookup.FindByTarget(record.ExePath);
                }

                if (shortcut == null)
                {
                    var play = PlayniteActionService.GetPlayAction(game);
                    if (play != null)
                    {
                        if (play.Type == GameActionType.URL &&
                            PlayniteActionService.TryGetSteamAppId(play.Path, out var appId))
                        {
                            shortcut = lookup.FindByAppId(appId);
                        }
                        else if (play.Type == GameActionType.File)
                        {
                            var expanded = Expand(game, play);
                            shortcut = lookup.FindByTarget(expanded?.Path);
                        }
                    }
                }

                if (shortcut == null)
                {
                    result.Skipped.Add(new GameLinkResult
                    {
                        GameName = game.Name,
                        Reason = "no Steam shortcut found"
                    });
                    continue;
                }

                removals.Add(new RemovalTarget { Game = game, Shortcut = shortcut });
            }

            if (removals.Count == 0)
            {
                return result;
            }

            var wasRunning = SteamProcess.IsRunning();
            if (wasRunning)
            {
                if (!restartSteamIfRunning)
                {
                    throw new SteamRestartRequiredException();
                }

                if (!SteamProcess.Shutdown(steam.SteamExePath, TimeSpan.FromSeconds(30)))
                {
                    throw new SteamLinkException(
                        "Steam did not close within 30 seconds. Close it manually and try again: the process is never killed.");
                }

                result.SteamWasRestarted = true;
            }

            try
            {
                var file = SteamShortcutsFile.Load(steam.ShortcutsPath);
                var gridDirectory = Path.Combine(steam.UserDataPath, "config", "grid");
                var artwork = new SteamArtworkService(
                    path => api.Database.GetFullFilePath(path),
                    settings.OverwriteExistingArtwork,
                    logger);

                using (api.Database.Games.BufferedUpdate())
                {
                    foreach (var removal in removals)
                    {
                        var record = store.Get(removal.Game.Id);
                        var appId = removal.Shortcut.AppId;

                        file.RemoveByExe(removal.Shortcut.Target);
                        artwork.DeleteArtwork(gridDirectory, appId);

                        var restored = PlayniteActionService.RestoreOriginal(
                            removal.Game,
                            record?.ExePath,
                            record?.AddedPlayAction ?? false,
                            record?.IncludeLibraryAction ?? removal.Game.IncludeLibraryPluginAction);

                        if (!restored)
                        {
                            PlayniteActionService.RemoveSteamPlayAction(removal.Game);
                        }

                        api.Database.Games.Update(removal.Game);
                        store.Remove(removal.Game.Id);

                        result.Removed.Add(new GameLinkResult
                        {
                            GameName = removal.Game.Name
                        });
                    }
                }

                file.Save(steam.ShortcutsPath);
                store.Save();
            }
            finally
            {
                if (wasRunning)
                {
                    SteamProcess.Start(steam.SteamExePath);
                }
            }

            return result;
        }

        private static Game MatchPlayniteGame(SteamShortcut shortcut, List<Game> games)
        {
            // 1. A Steam URL play action with the same app id (manual or plugin link).
            foreach (var game in games)
            {
                var play = PlayniteActionService.GetPlayAction(game);
                if (play != null &&
                    PlayniteActionService.TryGetSteamAppId(play.Path, out var appId) &&
                    appId == shortcut.AppId)
                {
                    return game;
                }
            }

            // 2. Same name (exact first, then ignoring spaces/punctuation).
            foreach (var game in games)
            {
                if (string.Equals(
                        (game.Name ?? string.Empty).Trim(),
                        (shortcut.AppName ?? string.Empty).Trim(),
                        StringComparison.OrdinalIgnoreCase))
                {
                    return game;
                }
            }

            var normalizedShortcut = NormalizeName(shortcut.AppName);
            if (!string.IsNullOrEmpty(normalizedShortcut))
            {
                foreach (var game in games)
                {
                    if (string.Equals(NormalizeName(game.Name), normalizedShortcut, StringComparison.Ordinal))
                    {
                        return game;
                    }
                }
            }

            // 3. Same executable (play action or saved original action).
            if (!shortcut.IsUrlTarget)
            {
                foreach (var game in games)
                {
                    var play = PlayniteActionService.GetPlayAction(game);
                    if (play != null &&
                        play.Type == GameActionType.File &&
                        SteamShortcutsFile.TargetsEqual(play.Path, shortcut.Target))
                    {
                        return game;
                    }

                    var backup = PlayniteActionService.GetBackupAction(game, shortcut.Target);
                    if (backup != null && SteamShortcutsFile.TargetsEqual(backup.Path, shortcut.Target))
                    {
                        return game;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Finds the Steam shortcut app id for a game: from the plugin record, from a
        /// steam://rungameid/ play action, or from a matching manual Steam shortcut.
        /// </summary>
        private bool TryResolveAppId(Game game, SteamShortcutsFile manualShortcuts, out uint appId)
        {
            appId = 0;

            var record = store.Get(game.Id);
            if (record != null)
            {
                appId = record.AppId;
                return true;
            }

            var play = PlayniteActionService.GetPlayAction(game);
            if (play != null && PlayniteActionService.TryGetSteamAppId(play.Path, out appId))
            {
                return true;
            }

            if (manualShortcuts != null)
            {
                var shortcut = MatchManualShortcut(game, manualShortcuts);
                if (shortcut != null)
                {
                    appId = shortcut.AppId;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Finds a Steam shortcut created outside this plugin for the given game,
        /// by executable first and then by name.
        /// </summary>
        private SteamShortcut MatchManualShortcut(Game game, SteamShortcutsFile file)
        {
            var play = PlayniteActionService.GetPlayAction(game);
            if (play != null && play.Type == GameActionType.File)
            {
                var expanded = Expand(game, play);
                var byExecutable = file.FindByTarget(expanded?.Path);
                if (byExecutable != null)
                {
                    return byExecutable;
                }
            }

            var exactName = file.Shortcuts.FirstOrDefault(s => string.Equals(
                (s.AppName ?? string.Empty).Trim(),
                (game.Name ?? string.Empty).Trim(),
                StringComparison.OrdinalIgnoreCase));

            if (exactName != null)
            {
                return exactName;
            }

            var normalized = NormalizeName(game.Name);
            if (string.IsNullOrEmpty(normalized))
            {
                return null;
            }

            return file.Shortcuts.FirstOrDefault(s => string.Equals(
                NormalizeName(s.AppName),
                normalized,
                StringComparison.Ordinal));
        }

        private List<Game> GetLinkedGames()
        {
            var games = new List<Game>();
            foreach (var record in store.Records)
            {
                var game = api.Database.Games.Get(record.GameId);
                if (game != null)
                {
                    games.Add(game);
                }
            }

            return games;
        }

        /// <summary>
        /// When a shortcut is created for a game Playnite already tracked, seed Steam
        /// with that time (never lowering an existing Steam counter).
        /// </summary>
        private int SeedSteamPlaytime(
            SteamInstallation steam,
            IEnumerable<Tuple<Candidate, SteamShortcut>> entries)
        {
            var localConfig = SteamLocalPlaytime.GetLocalConfigPath(steam);
            if (string.IsNullOrEmpty(localConfig) || !File.Exists(localConfig))
            {
                return 0;
            }

            var seeded = 0;

            foreach (var pair in entries)
            {
                var seconds = pair.Item1.Game.Playtime;
                if (seconds == 0)
                {
                    continue;
                }

                var minutes = (long)((seconds + 30UL) / 60UL);
                if (minutes <= 0)
                {
                    continue;
                }

                var current = SteamLocalPlaytime.TryGetMinutes(localConfig, pair.Item2.AppId, out var existing)
                    ? existing
                    : 0;

                if (minutes <= current)
                {
                    continue;
                }

                if (SteamLocalPlaytime.TrySetMinutes(localConfig, pair.Item2.AppId, minutes))
                {
                    seeded++;
                    logger.Info("Seeded Steam playtime for \"" + pair.Item1.Name + "\": " + minutes + " minute(s).");
                }
            }

            return seeded;
        }

        private static void SkipPlaytime(PlaytimeImportResult result, Game game, string reason)
        {
            result.Skipped.Add(new GameLinkResult
            {
                GameName = game.Name,
                Reason = reason
            });
        }

        private static void SkipPush(PlaytimePushResult result, Game game, string reason)
        {
            result.Skipped.Add(new GameLinkResult
            {
                GameName = game.Name,
                Reason = reason
            });
        }

        private static void SkipMix(PlaytimeMixResult result, Game game, string reason)
        {
            result.Skipped.Add(new GameLinkResult
            {
                GameName = game.Name,
                Reason = reason
            });
        }

        private List<Candidate> BuildCandidates(
            IEnumerable<Game> games,
            SteamApplyResult result,
            SteamShortcutsFile shortcutsFile)
        {
            var candidates = new List<Candidate>();

            foreach (var game in games)
            {
                if (game == null)
                {
                    continue;
                }

                var play = PlayniteActionService.GetPlayAction(game);
                if (play != null && play.Type == GameActionType.Emulator)
                {
                    Skip(result, game, "game launched by an emulator");
                    continue;
                }

                var record = store.Get(game.Id);
                string target = null;
                var isUrlTarget = false;
                string arguments = null;
                string workingDir = null;

                if (record != null && !string.IsNullOrWhiteSpace(record.ExePath))
                {
                    // Reuse the target chosen the first time so re-applying never
                    // creates a duplicate shortcut.
                    target = record.ExePath;
                    isUrlTarget = record.IsUrlTarget || SteamShortcutsFile.IsUrlTarget(record.ExePath);

                    var recordBackup = PlayniteActionService.GetBackupAction(game, target);
                    if (recordBackup != null)
                    {
                        var expandedBackup = Expand(game, recordBackup);
                        arguments = expandedBackup?.Arguments;
                        workingDir = expandedBackup?.WorkingDir;
                    }
                }
                else if (play != null &&
                         play.Type == GameActionType.URL &&
                         !PlayniteActionService.IsSteamLink(play))
                {
                    // Launcher-provided action (Epic, GOG, ...): keep its URI so the
                    // launcher can validate the game.
                    var expanded = Expand(game, play);
                    target = expanded?.Path;
                    isUrlTarget = true;
                    workingDir = game.InstallDirectory;
                }
                else if (play != null && PlayniteActionService.IsSteamLink(play))
                {
                    // Linked without a plugin record (e.g. manual link): recover the
                    // target from the saved action or from the Steam shortcut.
                    var backup = PlayniteActionService.GetBackupAction(game, null);
                    if (backup != null)
                    {
                        var expandedBackup = Expand(game, backup);
                        target = expandedBackup?.Path;
                        arguments = expandedBackup?.Arguments;
                        workingDir = expandedBackup?.WorkingDir;
                    }

                    if (target == null &&
                        shortcutsFile != null &&
                        PlayniteActionService.TryGetSteamAppId(play.Path, out var appId))
                    {
                        var shortcut = shortcutsFile.FindByAppId(appId);
                        if (shortcut != null)
                        {
                            target = shortcut.ExePath;
                        }
                    }

                    if (target != null)
                    {
                        isUrlTarget = SteamShortcutsFile.IsUrlTarget(target);
                    }
                }
                else
                {
                    var epic = EpicLauncherCatalog.FindForGame(game);
                    if (epic != null)
                    {
                        target = EpicLauncherCatalog.BuildLaunchUri(epic.AppName);
                        isUrlTarget = true;
                        workingDir = epic.InstallLocation;
                    }
                    else if (play == null)
                    {
                        Skip(result, game, "no play action and no supported launcher found");
                        continue;
                    }
                    else if (play.Type == GameActionType.File)
                    {
                        var expanded = Expand(game, play);
                        target = ResolveExe(expanded?.Path);
                        arguments = expanded?.Arguments;
                        workingDir = expanded?.WorkingDir;
                    }
                    else
                    {
                        Skip(result, game, play.Type +
                                           " action (launcher or library integration: not supported yet)");
                        continue;
                    }
                }

                if (string.IsNullOrWhiteSpace(target))
                {
                    Skip(result, game, "empty executable or launcher target");
                    continue;
                }

                if (isUrlTarget)
                {
                    target = SteamShortcutsFile.NormalizeTarget(target);
                }
                else
                {
                    target = ResolveExe(target);
                    if (string.IsNullOrWhiteSpace(target))
                    {
                        Skip(result, game, "empty executable path");
                        continue;
                    }

                    if (!File.Exists(target))
                    {
                        Skip(result, game, "executable not found: " + target);
                        continue;
                    }
                }

                var startDir = workingDir;
                if (string.IsNullOrWhiteSpace(startDir))
                {
                    startDir = isUrlTarget ? game.InstallDirectory : Path.GetDirectoryName(target);
                }

                candidates.Add(new Candidate
                {
                    Game = game,
                    Name = game.Name,
                    Target = target,
                    IsUrlTarget = isUrlTarget,
                    StartDir = startDir,
                    Arguments = arguments,
                    AddedPlayAction = play == null,
                    IncludeLibraryAction = game.IncludeLibraryPluginAction
                });
            }

            return candidates;
        }

        private GameAction Expand(Game game, GameAction action)
        {
            try
            {
                return api.ExpandGameVariables(game, action) ?? action;
            }
            catch (Exception)
            {
                return action;
            }
        }

        private static string NormalizeName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }

            var builder = new System.Text.StringBuilder(name.Length);
            foreach (var character in name)
            {
                if (char.IsLetterOrDigit(character))
                {
                    builder.Append(char.ToLowerInvariant(character));
                }
            }

            return builder.ToString();
        }

        private static string ResolveExe(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            try
            {
                return SteamShortcutsFile.NormalizePath(
                    Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"')));
            }
            catch (Exception)
            {
                return raw;
            }
        }

        private static void Skip(SteamApplyResult result, Game game, string reason)
        {
            result.Skipped.Add(new GameLinkResult
            {
                GameName = game.Name,
                Reason = reason
            });
        }

        private sealed class RemovalTarget
        {
            public Game Game { get; set; }
            public SteamShortcut Shortcut { get; set; }
        }

        private sealed class Candidate
        {
            public Game Game { get; set; }
            public string Name { get; set; }
            public string Target { get; set; }
            public bool IsUrlTarget { get; set; }
            public string StartDir { get; set; }
            public string Arguments { get; set; }
            public bool AddedPlayAction { get; set; }
            public bool IncludeLibraryAction { get; set; }
        }
    }
}

