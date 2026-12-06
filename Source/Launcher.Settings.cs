using Oracle_Lite.Controls;
using Oracle_Lite.Dialogs;
using Oracle_Lite.Library;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Oracle_Lite
{
    /// <summary>
    /// Launcher 2.0 phase 3: Settings screen - side menu and the Game folder page
    /// (both clients: status, folder, Change / Open folder / Check files, free space).
    /// Graphics / Display / Sound / Interface: Launcher.GameSettings.cs (phase 4); Maintenance: Launcher.Maintenance.cs (phase 6).
    /// </summary>
    public partial class Launcher
    {
        private readonly DispatcherTimer folderToastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        private bool checkToastPending;    // "Check files" pressed: say the result when the check ends
        private string settingsSub = "Graphics";

        /// <summary>Opens Settings on one of its pages (Folder, Graphics, Display, Sound, Interface, Maintenance).</summary>
        public void ShowSettings(string sub)
        {
            NavSettings.IsChecked = true;
            ShowPage("Settings");
            foreach (var tab in new[] { SetNavGraphics, SetNavDisplay, SetNavSound, SetNavInterface, SetNavFolder, SetNavMaintenance })
            {
                if ((string)tab.Tag == sub)
                    tab.IsChecked = true;
            }
        }

        private void SettingsNav_Checked(object sender, RoutedEventArgs e)
        {
            if (!(sender is RadioButton tab) || !(tab.Tag is string sub) || SettingsHost == null)
                return;

            if (sub == "Credits")
            {
                // About & Credits lives on the About screen; keep the Settings menu where it was
                RestoreSettingsTab();
                NavAbout.IsChecked = true;
                return;
            }

            settingsSub = sub;
            bool folder = sub == "Folder";
            bool game = IsGameSub(sub);
            SetFolder.Visibility = folder ? Visibility.Visible : Visibility.Collapsed;
            SetGame.Visibility = game ? Visibility.Visible : Visibility.Collapsed;
            SetMaint.Visibility = sub == "Maintenance" ? Visibility.Visible : Visibility.Collapsed;
            Animations.FadeIn(folder ? (FrameworkElement)SetFolder : game ? (FrameworkElement)SetGame : SetMaint, 200);
            if (sub == "Maintenance")
                OpenMaintenance();
            if (folder)
                RefreshFolderPage();
            if (game)
                OpenGameSettings(sub);
        }

        private void RestoreSettingsTab()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                foreach (var tab in new[] { SetNavGraphics, SetNavDisplay, SetNavSound, SetNavInterface, SetNavFolder, SetNavMaintenance })
                {
                    if ((string)tab.Tag == settingsSub)
                        tab.IsChecked = true;
                }
            }), DispatcherPriority.Background);
        }

        // ---------------- Game folder page ----------------

        private bool FolderPageVisible => PageSettings.Visibility == Visibility.Visible && SetFolder.Visibility == Visibility.Visible;

        /// <summary>Called by the 300 ms row timer (only does work while the page is shown).</summary>
        private void RefreshFolderPage()
        {
            if (!FolderPageVisible)
                return;
            Work work = CurrentWork(out bool workIsHD);
            FillFolderCard(false, work, workIsHD);
            FillFolderCard(true, work, workIsHD);
        }

        private void FillFolderCard(bool hd, Work work, bool workIsHD)
        {
            string path = hd ? ClientPaths.HD : ClientPaths.Standard;
            bool installed = path != null;
            bool busy = work != Work.None;
            bool busyHere = busy && workIsHD == hd;

            var (badge, brush) = FolderBadge(hd, path, work, busyHere);

            Ellipse dot = hd ? FolderHdDot : FolderStdDot;
            TextBlock badgeText = hd ? FolderHdBadge : FolderStdBadge;
            TextBox box = hd ? FolderHdPath : FolderStdPath;
            TextBlock note = hd ? FolderHdNote : FolderStdNote;

            dot.Fill = brush;
            if (badgeText.Text != badge) badgeText.Text = badge;
            badgeText.Foreground = brush;

            string shown = installed ? path : "Not set yet";
            if (box.Text != shown) box.Text = shown;
            box.Foreground = installed ? Brushes.White : (Brush)FindResource("Fw.TextFaint");

            string noteText = installed ? Folder_Picker.FreeSpaceText(path) : (hd ? "Download size: about 40 GB" : "Download size: about 17 GB");
            if (note.Text != noteText) note.Text = noteText;

            Visibility whenInstalled = installed ? Visibility.Visible : Visibility.Collapsed;
            Visibility whenMissing = installed ? Visibility.Collapsed : Visibility.Visible;
            (hd ? FolderHdChange : FolderStdChange).Visibility = whenInstalled;
            (hd ? FolderHdOpen : FolderStdOpen).Visibility = whenInstalled;
            (hd ? FolderHdCheck : FolderStdCheck).Visibility = whenInstalled;
            (hd ? FolderHdChoose : FolderStdChoose).Visibility = whenMissing;
            (hd ? FolderHdDownload : FolderStdDownload).Visibility = whenMissing;

            // Open folder always works; the rest waits while the launcher is busy
            (hd ? FolderHdChange : FolderStdChange).IsEnabled = !busy;
            (hd ? FolderHdCheck : FolderStdCheck).IsEnabled = !busy;
            (hd ? FolderHdChoose : FolderStdChoose).IsEnabled = !busy;
            (hd ? FolderHdDownload : FolderStdDownload).IsEnabled = !busy || busyHere;
        }

        private (string, Brush) FolderBadge(bool hd, string path, Work work, bool busyHere)
        {
            Brush gold = (Brush)FindResource("Fw.Gold");
            if (busyHere)
            {
                switch (work)
                {
                    case Work.Check: return ("CHECKING FILES…", gold);
                    case Work.Update: return ($"UPDATING… {DownloadBar.Value:0}%", gold);
                    case Work.StdDownload:
                    case Work.HDDownload:
                        return ((hd ? hdDownloadPaused : stdDownloadPaused) ? "DOWNLOAD PAUSED" : $"DOWNLOADING… {DownloadBar.Value:0}%", gold);
                    case Work.Launch: return ("STARTING GAME…", ClientRow.ReadyText);
                }
            }
            if (path == null)
                return (!hd && ClientPaths.HasPausedDownload(S.GamePath) ? "DOWNLOAD PAUSED" : "NOT FOUND", ClientRow.DimText);

            bool active = ClientPaths.Same(path, S.GamePath);
            if (active && UpdateButton.Visibility == Visibility.Visible)
                return ("UPDATE AVAILABLE", gold);
            if (active && ClientPaths.Same(path, verifiedPath))
                return ("READY · ALL FILES VERIFIED", ClientRow.ReadyText);
            return ("INSTALLED · NOT CHECKED YET", ClientRow.DimText);
        }

        private static bool IsHDTag(object sender) => sender is FrameworkElement el && (el.Tag as string) == "HD";

        private async void FolderChange_Click(object sender, RoutedEventArgs e)
        {
            await ChooseClientFolder(IsHDTag(sender));
        }

        private void FolderOpen_Click(object sender, RoutedEventArgs e)
        {
            string path = IsHDTag(sender) ? ClientPaths.HD : ClientPaths.Standard;
            if (path == null)
                return;
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                ShowFolderToast("The folder could not be opened: " + ex.Message);
            }
        }

        private async void FolderCheck_Click(object sender, RoutedEventArgs e)
        {
            bool hd = IsHDTag(sender);
            string path = hd ? ClientPaths.HD : ClientPaths.Standard;
            if (path == null || AnyWork)
                return;

            // The 1.x folder dialog also cleared read-only flags (attrib -r): a read-only file
            // can not be updated. Done here for this client only; the game is never closed.
            int fixedFiles = await Task.Run(() => ClearReadOnly(path));

            checkToastPending = true;
            pendingRepair = false;
            pendingPlayPath = null;
            MakeActive(path);
            verifiedPath = null;
            if (fixedFiles > 0)
                ShowFolderToast($"{fixedFiles} read-only file(s) made writable. Checking files…");
            CheckForUpdates();
        }

        private void FolderDownload_Click(object sender, RoutedEventArgs e)
        {
            bool hd = IsHDTag(sender);
            // progress is shown on Home, in the row of that client
            NavHome.IsChecked = true;
            RowDownload(hd);
        }

        /// <summary>Called at the end of every update check (from AfterUpdateCheck).</summary>
        private void SayCheckResult(bool updatesFound)
        {
            if (!checkToastPending && !addonsCheckPending)
                return;
            string name = ClientPaths.IsHDFolder(S.GamePath) ? "HD client" : "Standard client";
            string message = gameUpdater.LastListFailed
                ? $"{name}: the file list could not be loaded from the server. Check your internet connection and try again."
                : updatesFound
                ? $"{name}: {gameUpdater.FilesToDownload} file(s) need to be downloaded ({Extensions.SizeSuffix(gameUpdater.TotalSizeToDownload, 1)}). Press Update on Home."
                : $"{name}: all files are fine.";
            SayAddonsCheckResult(updatesFound || gameUpdater.LastListFailed ? message : name + ": Frostworn addons and all other files are up to date.");
            if (!checkToastPending)
                return;
            checkToastPending = false;
            ShowFolderToast(message);
        }

        private void ShowFolderToast(string text)
        {
            FolderToastText.Text = text;
            FolderToast.Visibility = Visibility.Visible;
            folderToastTimer.Stop();
            folderToastTimer.Tick -= FolderToastTimer_Tick;
            folderToastTimer.Tick += FolderToastTimer_Tick;
            folderToastTimer.Start();
        }

        private void FolderToastTimer_Tick(object sender, EventArgs e)
        {
            folderToastTimer.Stop();
            FolderToast.Visibility = Visibility.Collapsed;
        }

        private static int ClearReadOnly(string root)
        {
            int count = 0;
            try
            {
                foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        FileAttributes attr = File.GetAttributes(file);
                        if ((attr & FileAttributes.ReadOnly) != 0)
                        {
                            File.SetAttributes(file, attr & ~FileAttributes.ReadOnly);
                            count++;
                        }
                    }
                    catch
                    {
                        // a file in use or without access is skipped
                    }
                }
            }
            catch
            {
            }
            return count;
        }

        // ---------------- choosing folders (shared with the Home rows) ----------------

        /// <summary>"Already installed? Choose folder" and "Change…": the in-launcher folder picker.</summary>
        private async Task ChooseClientFolder(bool hd)
        {
            if (AnyWork || FolderPicker.IsOpen)
                return;

            string current = hd ? ClientPaths.HD : ClientPaths.Standard;
            string other = hd ? ClientPaths.Standard : ClientPaths.HD;
            string start = current ?? (other != null ? System.IO.Path.GetDirectoryName(other) : null) ?? @"C:\";

            string folder = await FolderPicker.Pick(
                hd ? "Where is your HD client?" : "Where is your Standard client?",
                "Browse This PC: open any drive and folder, then pick the one that contains Wow.exe.",
                start, true);
            if (folder == null || AnyWork)
                return;

            bool isHD = ClientPaths.IsHDFolder(folder);
            if (isHD != hd)
            {
                Custom_MessageBox.Show(isHD
                        ? "That folder holds the HD client, so it was added as your HD client."
                        : "That folder holds the standard client, so it was added as your standard client.",
                    "Game folder", MessageBoxButton.OK, MessageBoxImage.Information);
            }

            if (isHD) S.HDGamePath = folder; else S.StdGamePath = folder;
            S.Save();

            // make it the active client and check its files right away
            checkToastPending = FolderPageVisible;
            MakeActive(folder);
            verifiedPath = null;
            CheckForUpdates();
        }

        /// <summary>Where a fresh download goes (any existing folder; a client folder is made inside it).</summary>
        private Task<string> PickInstallFolder(bool hd)
        {
            string other = hd ? ClientPaths.Standard : ClientPaths.HD;
            string start = other != null ? System.IO.Path.GetDirectoryName(other) : @"C:\";
            return FolderPicker.Pick(
                hd ? "Where should the HD client be installed?" : "Where should the game be installed?",
                (hd ? "About 40 GB of free space is needed. A \"Frostworn WoW 3.3.5a HD\" folder is made inside the folder you pick."
                    : "About 17 GB of free space is needed. A \"Frostworn WoW 3.3.5a\" folder is made inside the folder you pick."),
                start, false);
        }
    }
}
