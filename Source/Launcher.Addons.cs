using Oracle_Lite.Library;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Oracle_Lite
{
    /// <summary>
    /// Launcher 2.0 phase 5: the Addons screen (approved mockup: Addons). Shows the addons of the
    /// chosen client grouped as Frostworn / Libraries / Included addons / Your addons; the switch
    /// turns an addon on or off for every character of the chosen realm (AddonManager).
    /// </summary>
    public partial class Launcher
    {
        private bool addonsHd;
        private string addonsRealm;                 // ICC = Legacy x5, CHM = Chimera x5
        private bool addonsPicked;
        private bool addonsBuilding;
        private bool addonsCheckPending;            // "Check for updates" pressed here
        private List<AddonManager.Addon> addonsScan;
        private string addonsScanPath;
        private readonly DispatcherTimer addonsNoteTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };

        private static string RealmName(string key) => key == "CHM" ? ChimeraRealmName : LegacyRealmName;

        private string AddonsClientPath => addonsHd ? ClientPaths.HD : ClientPaths.Standard;

        /// <summary>Called every time the Addons screen is shown: folders and AddOns.txt are read again.</summary>
        private void OpenAddons()
        {
            if (!addonsPicked)
            {
                addonsHd = ClientPaths.HD != null && (ClientPaths.Standard == null || ClientPaths.Same(S.GamePath, ClientPaths.HD));
                addonsRealm = SelectedRealmKey;
                addonsPicked = true;
            }
            addonsBuilding = true;
            AddonsClientSd.IsChecked = !addonsHd;
            AddonsClientHd.IsChecked = addonsHd;
            AddonsRealmLegacy.IsChecked = addonsRealm == "ICC";
            AddonsRealmChimera.IsChecked = addonsRealm == "CHM";
            addonsBuilding = false;
            addonsScan = null;
            BuildAddonsPage();
        }

        private void AddonsRealm_Checked(object sender, RoutedEventArgs e)
        {
            if (addonsBuilding || AddonsList == null)
                return;
            addonsRealm = (string)((FrameworkElement)sender).Tag;
            BuildAddonsPage();
        }

        private void AddonsClient_Checked(object sender, RoutedEventArgs e)
        {
            if (addonsBuilding || AddonsList == null)
                return;
            addonsHd = sender == AddonsClientHd;
            BuildAddonsPage();
        }

        private void AddonsSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            AddonsSearchHint.Visibility = AddonsSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!addonsBuilding && AddonsList != null)
                BuildAddonsPage();
        }

        private List<AddonManager.Addon> AddonsOfClient()
        {
            string path = AddonsClientPath;
            if (path == null)
                return new List<AddonManager.Addon>();
            if (addonsScan == null || !ClientPaths.Same(addonsScanPath, path))
            {
                addonsScan = AddonManager.Scan(path);
                addonsScanPath = path;
            }
            return addonsScan;
        }

        private void BuildAddonsPage()
        {
            double offset = AddonsScroll.VerticalOffset;
            AddonsList.Children.Clear();
            string path = AddonsClientPath;
            var all = AddonsOfClient();

            // realm tabs: name + how many addons work there
            foreach (var (tab, key) in new[] { (AddonsRealmLegacy, "ICC"), (AddonsRealmChimera, "CHM") })
            {
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                content.Children.Add(new TextBlock { Text = RealmName(key), VerticalAlignment = VerticalAlignment.Center });
                content.Children.Add(new Border
                {
                    Margin = new Thickness(8, 0, 0, 0),
                    Padding = new Thickness(6, 1, 6, 1),
                    CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush(key == addonsRealm ? Color.FromArgb(0x40, 0x17, 0x15, 0x1B) : Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = path == null ? "0" : all.Count(a => a.Realms.Contains(key)).ToString(), FontFamily = (FontFamily)FindResource("FwMono"), FontSize = 11, FontWeight = FontWeights.Normal }
                });
                tab.Content = content;
            }

            AddonsOpenFolder.IsEnabled = path != null;
            AddonsCheck.IsEnabled = path != null && !AnyWork;

            if (path == null)
            {
                AddonsList.Children.Add(new TextBlock
                {
                    Text = (addonsHd ? "The HD client" : "The Standard client") + " is not installed yet. Download it on Home, or choose its folder in Settings › Game folder if you already have it.",
                    FontSize = 15,
                    Foreground = (Brush)FindResource("Fw.TextSoft"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 8, 0, 0)
                });
                ShowAddonsNote(null);
                return;
            }

            string q = AddonsSearch.Text.Trim();
            var forRealm = all.Where(a => a.Realms.Contains(addonsRealm)).ToList();
            var shown = forRealm.Where(a => q.Length == 0
                || a.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                || a.Desc.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                || a.Folders.Any(f => f.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            var characters = AddonManager.CharacterFolders(path, RealmName(addonsRealm));

            var groups = new List<(string, List<AddonManager.Addon>)>
            {
                ("FROSTWORN", shown.Where(a => !a.Own && (a.Tag == "FROSTWORN" || a.Id == "classless")).ToList()),
                ("LIBRARIES", shown.Where(a => !a.Own && a.Tag == "REQUIRED" && a.Id != "classless").ToList()),
                ("INCLUDED ADDONS", shown.Where(a => !a.Own && a.Tag == "").OrderBy(a => a.Name.TrimStart('_'), StringComparer.OrdinalIgnoreCase).ToList()),
                ("YOUR ADDONS", shown.Where(a => a.Own).OrderBy(a => a.Name.TrimStart('_', '!'), StringComparer.OrdinalIgnoreCase).ToList()),
            };
            foreach (var (title, items) in groups)
            {
                if (items.Count == 0)
                    continue;
                AddonsList.Children.Add(new TextBlock
                {
                    Text = title + " · " + items.Count,
                    FontFamily = (FontFamily)FindResource("FwMono"),
                    FontSize = 11,
                    Foreground = (Brush)FindResource("Fw.Gold"),
                    Margin = new Thickness(0, AddonsList.Children.Count == 0 ? 0 : 14, 0, 8)
                });
                var grid = new UniformGrid { Columns = 2 };
                foreach (var addon in items)
                    grid.Children.Add(AddonCard(addon, characters));
                AddonsList.Children.Add(grid);
            }
            if (shown.Count == 0)
            {
                AddonsList.Children.Add(new TextBlock
                {
                    Text = q.Length > 0 ? "No addon matches your search." : "There are no addons in this client's Interface\\AddOns folder yet.",
                    FontSize = 14,
                    Foreground = (Brush)FindResource("Fw.TextDim")
                });
            }

            AddonsScroll.UpdateLayout();
            AddonsScroll.ScrollToVerticalOffset(offset);
            ShowAddonsNote(null);
        }

        /// <summary>On = the launcher's choice, otherwise what the characters' AddOns.txt say (off only when off for all of them).</summary>
        private bool AddonIsOn(AddonManager.Addon addon, List<string> characters, out int offCount)
        {
            offCount = characters.Count == 0 ? 0 : AddonManager.CountOff(addon, characters);
            if (addon.Locked)
                return true;
            bool? choice = AddonManager.Choice(addonsHd, addonsRealm, addon.Folders[0]);
            if (choice.HasValue)
                return choice.Value;
            return !(characters.Count > 0 && offCount == characters.Count);
        }

        private FrameworkElement AddonCard(AddonManager.Addon addon, List<string> characters)
        {
            bool on = AddonIsOn(addon, characters, out int offCount);

            var text = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
            var title = new WrapPanel();
            title.Children.Add(new TextBlock { Text = addon.Name, FontSize = 15, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 8, 0) });
            if (addon.Tag != "")
            {
                Brush tagBrush = addon.Tag == "REQUIRED" ? (Brush)FindResource("Fw.Red") : (Brush)FindResource("Fw.Gold");
                title.Children.Add(new Border
                {
                    BorderBrush = tagBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 1, 6, 1),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = addon.Tag, FontFamily = (FontFamily)FindResource("FwMono"), FontSize = 10, Foreground = tagBrush }
                });
            }
            text.Children.Add(title);
            if (addon.Desc.Length > 0)
                text.Children.Add(new TextBlock { Text = addon.Desc, FontSize = 13, Foreground = (Brush)FindResource("Fw.TextSoft"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });

            string source = addon.Own ? "Added by you" : (addon.Managed || !addonsHd ? "Updated by the launcher" : "Came with the HD client");
            string meta = source + " · " + (addon.Folders.Count > 1 ? addon.Folders.Count + " folders" : "1 folder");
            if (!addon.Own && addon.Realms.Length == 1)
                meta += " · only on " + RealmName(addon.Realms[0]);
            // honest about characters that differ from the switch (e.g. switched off in the game for one character)
            int differ = on ? offCount : characters.Count - offCount;
            if (characters.Count > 0 && differ > 0 && !addon.Locked)
                meta += $" · {(on ? "off" : "on")} for {differ} of {characters.Count} characters";
            text.Children.Add(new TextBlock { Text = meta, FontFamily = (FontFamily)FindResource("FwMono"), FontSize = 11, Foreground = (Brush)FindResource("Fw.TextDim"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });

            var sw = new ToggleButton
            {
                Style = (Style)FindResource("FwSwitch"),
                IsChecked = on,
                IsEnabled = !addon.Locked,
                Opacity = addon.Locked ? 0.6 : 1,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = addon.Locked ? "Needed by other addons, always on." : addon.Name
            };
            sw.Click += (s, e) => SwitchAddon(addon, sw.IsChecked == true);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(text);
            Grid.SetColumn(sw, 1);
            grid.Children.Add(sw);

            return new Border
            {
                Margin = new Thickness(0, 0, 10, 10),
                Padding = new Thickness(14, 12, 14, 12),
                CornerRadius = new CornerRadius(8),
                BorderBrush = (Brush)FindResource("Fw.IceBorder"),
                BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(Color.FromArgb(0xBD, 0x17, 0x15, 0x1B)),
                Opacity = on ? 1 : 0.55,
                Child = grid
            };
        }

        private void SwitchAddon(AddonManager.Addon addon, bool on)
        {
            string path = AddonsClientPath;
            if (path == null || addon.Locked)
                return;
            string realm = RealmName(addonsRealm);
            var folders = addon.Folders.ToDictionary(f => f, f => on, StringComparer.OrdinalIgnoreCase);
            string error = AddonManager.Apply(path, realm, folders);
            if (error != null)
            {
                BuildAddonsPage();
                ShowAddonsNote(error, true);
                return;
            }
            AddonManager.Remember(addonsHd, addonsRealm, addon.Folders, on);
            BuildAddonsPage();
            ShowAddonsNote($"{addon.Name} switched {(on ? "on" : "off")} on {realm}. Takes effect at your next login.");
        }

        /// <summary>Footer: summary of the realm, or a message for a few seconds.</summary>
        private void ShowAddonsNote(string message, bool error = false)
        {
            addonsNoteTimer.Stop();
            if (message == null)
            {
                string path = AddonsClientPath;
                if (path == null)
                {
                    AddonsNote.Text = "";
                    return;
                }
                var forRealm = AddonsOfClient().Where(a => a.Realms.Contains(addonsRealm)).ToList();
                var characters = AddonManager.CharacterFolders(path, RealmName(addonsRealm));
                int onCount = forRealm.Count(a => AddonIsOn(a, characters, out _));
                AddonsNote.Text = $"{RealmName(addonsRealm)}: {onCount} of {forRealm.Count} addons on · {AddonManager.AddOnsFolder(path)}";
                AddonsNote.Foreground = (Brush)FindResource("Fw.TextDim");
                return;
            }
            AddonsNote.Text = message;
            AddonsNote.Foreground = error ? (Brush)FindResource("Fw.Red") : (Brush)FindResource("Fw.Green");
            addonsNoteTimer.Interval = TimeSpan.FromSeconds(error ? 8 : 4);
            addonsNoteTimer.Tick -= AddonsNoteTimer_Tick;
            addonsNoteTimer.Tick += AddonsNoteTimer_Tick;
            addonsNoteTimer.Start();
        }

        private void AddonsNoteTimer_Tick(object sender, EventArgs e)
        {
            addonsNoteTimer.Stop();
            ShowAddonsNote(null);
        }

        private void AddonsOpenFolder_Click(object sender, RoutedEventArgs e)
        {
            string path = AddonsClientPath;
            if (path == null)
                return;
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + AddonManager.AddOnsFolder(path) + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                ShowAddonsNote("The folder could not be opened: " + ex.Message, true);
            }
        }

        /// <summary>The Frostworn addons are part of the launcher's file check: run it for this client.</summary>
        private async void AddonsCheck_Click(object sender, RoutedEventArgs e)
        {
            string path = AddonsClientPath;
            if (path == null || AnyWork)
                return;
            await Task.Run(() => ClearReadOnly(path));
            addonsCheckPending = true;
            pendingRepair = false;
            pendingPlayPath = null;
            MakeActive(path);
            verifiedPath = null;
            AddonsCheck.Content = "Checking…";
            AddonsCheck.IsEnabled = false;
            CheckForUpdates();
        }

        /// <summary>From SayCheckResult: the answer for a check started on this screen.</summary>
        private void SayAddonsCheckResult(string message)
        {
            if (!addonsCheckPending)
                return;
            addonsCheckPending = false;
            AddonsCheck.Content = "Check for updates";
            AddonsCheck.IsEnabled = true;
            ShowAddonsNote(message);
        }
    }
}
