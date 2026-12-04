using System;
using System.Collections.ObjectModel;
using System.Globalization;
using Playnite.SDK.Models;

namespace PlayniteSteamShortcut.Services
{
    /// <summary>
    /// Replaces the Playnite play action with a Steam URL and keeps the previous
    /// action around so it can be restored.
    /// </summary>
    public static class PlayniteActionService
    {
        public static GameAction GetPlayAction(Game game)
        {
            if (game?.GameActions == null)
            {
                return null;
            }

            foreach (var action in game.GameActions)
            {
                if (action.IsPlayAction)
                {
                    return action;
                }
            }

            return null;
        }

        public static bool IsSteamLink(GameAction action)
        {
            return action != null &&
                   action.Type == GameActionType.URL &&
                   IsSteamLinkUrl(action.Path);
        }

        public static bool IsSteamLinkUrl(string url)
        {
            return !string.IsNullOrEmpty(url) &&
                   url.StartsWith("steam://rungameid/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Extracts the 32 bit shortcut app id from a steam://rungameid/ URL.
        /// Handles both the 64 bit desktop form and the plain 32 bit form.
        /// </summary>
        public static bool TryGetSteamAppId(string url, out uint appId)
        {
            appId = 0;

            if (!IsSteamLinkUrl(url))
            {
                return false;
            }

            var raw = url.Substring("steam://rungameid/".Length).Trim().TrimEnd('/');
            if (!ulong.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            {
                return false;
            }

            appId = value > uint.MaxValue ? (uint)(value >> 32) : (uint)value;
            return true;
        }

        public static GameAction GetBackupAction(Game game, string originalExePath)
        {
            if (game?.GameActions == null)
            {
                return null;
            }

            var expected = SteamShortcutsFile.NormalizeTarget(originalExePath);
            GameAction firstBackup = null;
            foreach (var action in game.GameActions)
            {
                // Launcher actions are URL actions too (e.g. com.epicgames.launcher://...).
                if (action.IsPlayAction ||
                    IsSteamLink(action) ||
                    (action.Type != GameActionType.File && action.Type != GameActionType.URL))
                {
                    continue;
                }

                firstBackup = firstBackup ?? action;
                if (!string.IsNullOrEmpty(expected) &&
                    SteamShortcutsFile.TargetsEqual(action.Path, expected))
                {
                    return action;
                }
            }

            return firstBackup;
        }

        /// <summary>
        /// Sets the play action to the given Steam URL. Returns true when the game
        /// was modified. The original File action is preserved as a non-play action.
        /// </summary>
        public static bool LinkToSteam(Game game, string url)
        {
            if (game == null)
            {
                throw new ArgumentNullException(nameof(game));
            }

            if (string.IsNullOrWhiteSpace(url))
            {
                throw new ArgumentException("Empty Steam URL.", nameof(url));
            }

            if (game.GameActions == null)
            {
                game.GameActions = new ObservableCollection<GameAction>();
            }

            var play = GetPlayAction(game);
            if (play == null)
            {
                // The play action comes from a library integration (Epic and friends):
                // add our own and disable the plugin-provided one.
                game.GameActions.Add(new GameAction
                {
                    Type = GameActionType.URL,
                    Path = url,
                    IsPlayAction = true
                });
                game.IncludeLibraryPluginAction = false;
                return true;
            }

            if (IsSteamLink(play) && string.Equals(play.Path, url, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!IsSteamLink(play) && GetBackupAction(game, play.Path) == null)
            {
                var backup = play.GetCopy();
                backup.IsPlayAction = false;
                game.GameActions.Add(backup);
            }

            // Once linked, the game must start through Steam only.
            game.IncludeLibraryPluginAction = false;

            var replacement = play.GetCopy();
            replacement.Type = GameActionType.URL;
            replacement.Path = url;
            replacement.Arguments = null;
            replacement.WorkingDir = null;
            replacement.OverrideDefaultArgs = false;
            replacement.IsPlayAction = true;

            var index = IndexOf(game.GameActions, play);
            if (index >= 0)
            {
                game.GameActions[index] = replacement;
            }
            else
            {
                game.GameActions.Add(replacement);
            }

            return true;
        }

        /// <summary>
        /// Restores the action saved when the game was linked to Steam, or removes
        /// the added action when the original came from a library integration.
        /// </summary>
        public static bool RestoreOriginal(
            Game game,
            string originalTarget,
            bool addedPlayAction,
            bool includeLibraryAction)
        {
            if (game?.GameActions == null)
            {
                return false;
            }

            var play = GetPlayAction(game);
            if (!IsSteamLink(play))
            {
                game.IncludeLibraryPluginAction = includeLibraryAction;
                return false;
            }

            if (addedPlayAction)
            {
                var index = IndexOf(game.GameActions, play);
                if (index >= 0)
                {
                    game.GameActions.RemoveAt(index);
                }

                game.IncludeLibraryPluginAction = includeLibraryAction;
                return true;
            }

            var backup = GetBackupAction(game, originalTarget);
            if (backup == null)
            {
                return false;
            }

            var restored = backup.GetCopy();
            restored.IsPlayAction = true;

            var playIndex = IndexOf(game.GameActions, play);
            var backupIndex = IndexOf(game.GameActions, backup);

            if (playIndex >= 0)
            {
                game.GameActions[playIndex] = restored;
            }

            // The replacement above did not shift the collection, so the backup is
            // still at its original index. Removing it is safe even when it comes
            // before the play action: the restored object stays in the collection.
            if (backupIndex >= 0 && backupIndex != playIndex)
            {
                game.GameActions.RemoveAt(backupIndex);
            }

            game.IncludeLibraryPluginAction = includeLibraryAction;
            return true;
        }

        /// <summary>
        /// Removes our Steam play action when there is nothing to restore, so the
        /// game does not keep a dead steam:// link, and re-enables library actions.
        /// </summary>
        public static bool RemoveSteamPlayAction(Game game)
        {
            if (game?.GameActions == null)
            {
                return false;
            }

            var play = GetPlayAction(game);
            if (!IsSteamLink(play))
            {
                return false;
            }

            var index = IndexOf(game.GameActions, play);
            if (index >= 0)
            {
                game.GameActions.RemoveAt(index);
            }

            game.IncludeLibraryPluginAction = true;
            return true;
        }

        private static int IndexOf(ObservableCollection<GameAction> actions, GameAction target)
        {
            for (var i = 0; i < actions.Count; i++)
            {
                if (ReferenceEquals(actions[i], target))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
