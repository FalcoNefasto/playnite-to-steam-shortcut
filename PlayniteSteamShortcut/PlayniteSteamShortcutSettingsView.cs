using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace PlayniteSteamShortcut
{
    /// <summary>
    /// Settings page built in code (no XAML) so the plugin keeps a single DLL
    /// and builds cleanly against .NET Framework 4.6.2.
    /// </summary>
    public class PlayniteSteamShortcutSettingsView : UserControl
    {
        public PlayniteSteamShortcutSettingsView()
        {
            var panel = new StackPanel { Margin = new Thickness(16) };

            panel.Children.Add(new TextBlock
            {
                Text = "Steam Play Link",
                FontSize = 22,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            });

            panel.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 620,
                Foreground = Brushes.DimGray,
                Text = "Adds the game to Steam as a non-Steam shortcut and replaces the Playnite play " +
                       "action with the steam://rungameid/... URL. Currently works with installed games " +
                       "that use a File play action (local executable)."
            });

            panel.Children.Add(new TextBlock
            {
                Text = "Steam path (empty = auto-detect)",
                Margin = new Thickness(0, 20, 0, 4)
            });

            var steamPathBox = new TextBox
            {
                Width = 520,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            steamPathBox.SetBinding(TextBox.TextProperty, new Binding(nameof(PlayniteSteamShortcutSettings.SteamPathOverride))
            {
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
            });
            panel.Children.Add(steamPathBox);

            panel.Children.Add(new TextBlock
            {
                Text = @"Example: C:\Program Files (x86)\Steam\steam.exe",
                Foreground = Brushes.Gray,
                Margin = new Thickness(0, 4, 0, 0)
            });

            var autoRestart = new CheckBox
            {
                Content = "Restart Steam automatically, without asking",
                Margin = new Thickness(0, 20, 0, 0)
            };
            autoRestart.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(PlayniteSteamShortcutSettings.AutoRestartSteam))
            {
                Mode = BindingMode.TwoWay
            });
            panel.Children.Add(autoRestart);

            panel.Children.Add(new TextBlock
            {
                Text = "Artwork",
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 22, 0, 6)
            });

            var useArtwork = new CheckBox
            {
                Content = "Use Playnite cover, background and icon in Steam"
            };
            useArtwork.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(PlayniteSteamShortcutSettings.UsePlayniteArtwork))
            {
                Mode = BindingMode.TwoWay
            });
            panel.Children.Add(useArtwork);

            var overwriteArtwork = new CheckBox
            {
                Content = "Overwrite artwork already present in Steam",
                Margin = new Thickness(0, 8, 0, 0)
            };
            overwriteArtwork.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(PlayniteSteamShortcutSettings.OverwriteExistingArtwork))
            {
                Mode = BindingMode.TwoWay
            });
            panel.Children.Add(overwriteArtwork);

            panel.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 620,
                Foreground = Brushes.Gray,
                Margin = new Thickness(0, 6, 0, 0),
                Text = "Cover -> portrait capsule, background -> hero, icon -> library icon. " +
                       "Missing images are copied; existing custom images are left untouched unless " +
                       "overwrite is enabled."
            });

            panel.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 620,
                Foreground = Brushes.Gray,
                Margin = new Thickness(0, 14, 0, 0),
                Text = "If Steam is running, changing its data requires closing and reopening it: " +
                       "the plugin never kills Steam and never reboots the PC."
            });

            Content = new ScrollViewer
            {
                Content = panel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
        }
    }
}
