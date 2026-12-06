using Oracle_Lite.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Oracle_Lite
{
    /// <summary>
    /// Launcher 2.0 phase 7c: "When something goes wrong" (approved mockup: Errors). One notice card on Home
    /// above the client rows, always with what happened, what to do next and one clear button:
    ///   net    - NO INTERNET: the status server cannot be reached; tries again every 30 s
    ///   realm  - REALM OFFLINE: the chosen realm is offline, the other one can be picked with one click
    ///   space  - NOT ENOUGH SPACE: before a download into a drive without room
    ///   files  - FILES TO UPDATE: the file check found files (names of the first three)
    ///   good   - ALL GOOD: repair finished / nothing to repair
    ///   nolist - the file list could not be loaded, so nothing was checked
    /// A notice the player closed stays closed until something new happens.
    /// </summary>
    public partial class Launcher
    {
        private string noticeKind;
        private Action noticePrimary, noticeSecondary;
        private readonly HashSet<string> noticeClosed = new HashSet<string>();
        private bool? lastLegacyOnline, lastChimeraOnline;
        private int repairFileCount = -1;      // files a Repair is downloading (-1 = no repair running)
        private bool repairHD;

        private void ShowNotice(string kind, string tag, Brush color, string title, string text, IEnumerable<string> items,
                                string primary, Action primaryAction, string secondary = null, Action secondaryAction = null)
        {
            if (noticeClosed.Contains(kind))
                return;
            noticeKind = kind;
            NoticeTag.Text = tag;
            NoticeTag.Foreground = color;
            HomeNotice.BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, ((SolidColorBrush)color).Color.R, ((SolidColorBrush)color).Color.G, ((SolidColorBrush)color).Color.B));
            NoticeTitle.Text = title;
            NoticeText.Text = text;
            NoticeHint.Text = "";
            NoticeItems.Children.Clear();
            foreach (string item in items ?? Enumerable.Empty<string>())
                NoticeItems.Children.Add(new TextBlock { Text = "• " + item, FontFamily = (FontFamily)FindResource("FwMono"), FontSize = 12, Foreground = (Brush)FindResource("Fw.TextSoft"), Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            NoticeItems.Visibility = NoticeItems.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            NoticePrimary.Content = primary;
            NoticePrimary.Visibility = primary != null ? Visibility.Visible : Visibility.Collapsed;
            noticePrimary = primaryAction;
            NoticeSecondary.Content = secondary;
            NoticeSecondary.Visibility = secondary != null ? Visibility.Visible : Visibility.Collapsed;
            noticeSecondary = secondaryAction;
            HomeNotice.Visibility = Visibility.Visible;
        }

        private void HideNotice(string kind)
        {
            noticeClosed.Remove(kind);   // the problem is gone: show it again if it ever comes back
            if (noticeKind == kind)
            {
                noticeKind = null;
                HomeNotice.Visibility = Visibility.Collapsed;
            }
        }

        private void NoticeClose_Click(object sender, RoutedEventArgs e)
        {
            if (noticeKind != null)
                noticeClosed.Add(noticeKind);
            noticeKind = null;
            HomeNotice.Visibility = Visibility.Collapsed;
        }

        private void NoticePrimary_Click(object sender, RoutedEventArgs e)
        {
            Action a = noticePrimary;
            string kind = noticeKind;
            if (kind != "net" && kind != "space")
            {
                noticeKind = null;
                HomeNotice.Visibility = Visibility.Collapsed;
            }
            a?.Invoke();
        }

        private void NoticeSecondary_Click(object sender, RoutedEventArgs e) => noticeSecondary?.Invoke();

        private Brush Red => (Brush)FindResource("Fw.Red");
        private Brush Gold => (Brush)FindResource("Fw.Gold");
        private Brush Green => (Brush)FindResource("Fw.Green");

        // ---------------- no internet ----------------

        /// <summary>From RefreshServerStatus: reachable or not.</summary>
        private void NoticeNetwork(bool reachable)
        {
            if (reachable)
            {
                HideNotice("net");
                return;
            }
            ShowNotice("net", "NO INTERNET", Red, "Can’t reach Frostworn",
                "Check your internet connection. The launcher will try again by itself every 30 seconds.", null,
                "Try again", () => { NoticeHint.Text = "Trying…"; _ = RefreshServerStatus(); });
        }

        /// <summary>Every second (server status timer): the countdown on the NO INTERNET notice.</summary>
        private void TickNetworkNotice(int secondsLeft)
        {
            if (noticeKind == "net" && HomeNotice.Visibility == Visibility.Visible)
                NoticeHint.Text = "Next try in " + Math.Max(0, secondsLeft) + " s";
        }

        // ---------------- realm offline ----------------

        private void NoticeRealms(bool? legacyOnline, bool? chimeraOnline)
        {
            lastLegacyOnline = legacyOnline;
            lastChimeraOnline = chimeraOnline;
            EvaluateRealmNotice();
        }

        private void EvaluateRealmNotice()
        {
            if (HomeNotice == null)
                return;
            bool chimera = SelectedRealmKey == "CHM";
            bool? mine = chimera ? lastChimeraOnline : lastLegacyOnline;
            bool? other = chimera ? lastLegacyOnline : lastChimeraOnline;
            string myName = chimera ? ChimeraRealmName : LegacyRealmName;
            string otherName = chimera ? LegacyRealmName : ChimeraRealmName;
            if (mine != false)
            {
                HideNotice("realm");
                return;
            }
            if (other == true)
                ShowNotice("realm", "REALM OFFLINE", Red, myName + " is offline",
                    "The realm is not reachable right now, usually because of a restart or maintenance. " + otherName + " is online.", null,
                    "Play on " + otherName.Replace(" x5", ""), () => { if (chimera) RealmLegacy.IsChecked = true; else RealmChimera.IsChecked = true; });
            else
                ShowNotice("realm", "REALMS OFFLINE", Red, "Both realms are offline",
                    "Usually a restart or maintenance. The launcher checks again every 30 seconds; news about longer work is on Discord.", null,
                    "Open Discord", () => ButtonCommunity_Click(this, null));
        }

        // ---------------- disk space ----------------

        /// <summary>About how much a fresh install needs (zip + unpacked files), the same numbers the folder picker shows.</summary>
        private static long NeededBytes(bool hd) => (hd ? 40L : 17L) * 1024 * 1024 * 1024;

        /// <summary>False (and the notice) when the drive of that folder has too little room.</summary>
        private bool EnoughSpace(bool hd, string folder, Action retry)
        {
            long free;
            string drive;
            try
            {
                var info = new DriveInfo(Path.GetPathRoot(folder));
                free = info.AvailableFreeSpace;
                drive = info.Name.TrimEnd('\\');
            }
            catch
            {
                return true;   // cannot tell: let the download try
            }
            if (free >= NeededBytes(hd))
            {
                HideNotice("space");
                return true;
            }
            noticeClosed.Remove("space");
            ShowNotice("space", "NOT ENOUGH SPACE", Red, "Not enough disk space",
                $"The {(hd ? "HD" : "Standard")} client needs about {NeededBytes(hd) / (1024 * 1024 * 1024)} GB. Only {GB(free)} is free on drive {drive}.", null,
                "Check again", retry, "Choose another folder", () => { HideNotice("space"); RowDownload(hd); });
            return false;
        }

        private static string GB(long bytes) => bytes >= 1024L * 1024 * 1024
            ? (bytes / (1024.0 * 1024 * 1024)).ToString("0.#") + " GB"
            : (bytes / (1024 * 1024)) + " MB";

        // ---------------- files ----------------

        private bool ActiveIsHD => ClientPaths.HD != null && ClientPaths.Same(S.GamePath, ClientPaths.HD);

        /// <summary>The check found files and nobody asked for them yet (start-up check / refresh).</summary>
        private void NoticeFiles()
        {
            int n = gameUpdater.FilesToDownload;
            if (n <= 0)
                return;
            bool hd = ActiveIsHD;
            var names = gameUpdater.FileNames.Take(3).Select(f => f.Replace('\\', '/')).ToList();
            if (n > 3)
                names.Add($"and {n - 3} more");
            noticeClosed.Remove("files");
            ShowNotice("files", "FILES TO UPDATE", Gold, n == 1 ? "1 file needs an update" : $"{n} files need an update",
                $"Some files of the {(hd ? "HD" : "Standard")} client are new on the server, damaged or were changed. PLAY downloads them first.", names,
                "Update now", () => { if (UpdateButton.Visibility == Visibility.Visible) UpdateButton_Click(this, null); });
        }

        private void NoticeRepairDone(bool hd, int fixedFiles)
        {
            noticeClosed.Remove("good");
            ShowNotice("good", "ALL GOOD", Green, fixedFiles > 0 ? "Repair complete" : "All files verified",
                (fixedFiles == 1 ? "1 file was fixed. " : fixedFiles > 1 ? $"{fixedFiles} files were fixed. " : "Nothing needed to be repaired. ")
                + $"Your {(hd ? "HD" : "Standard")} client is ready to play.", null,
                "PLAY", () => RowPlay(hd));
        }

        private void NoticeNoList()
        {
            noticeClosed.Remove("nolist");
            ShowNotice("nolist", "NO CONNECTION", Red, "Files could not be checked",
                "The file list could not be loaded from the server, so nothing was checked or repaired. Check your internet connection and try again.", null,
                "Try again", () => RowRepair(ActiveIsHD));
        }
    }
}
