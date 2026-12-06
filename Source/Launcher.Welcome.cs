using Oracle_Lite.Library;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Oracle_Lite
{
    /// <summary>
    /// Launcher 2.0 phase 7c: first start (approved mockup: Welcome) - shown when no client is known yet and no
    /// download is paused. 1 Game folder (new install, or an existing 3.3.5a folder = check and fix only),
    /// 2 Client (Standard / HD), 3 Realms (information only). "Start download" uses the same code as the Home
    /// rows (ContinueDownload: disk space check, then StartGameDownload / StartHDClientDownload).
    /// "I'll do this later" closes it; the Home rows still offer Download / Choose folder.
    /// </summary>
    public partial class Launcher
    {
        private int welcomeStep = 1;
        private string welcomeFolder;
        private bool welcomeHD;
        private bool welcomeExisting;     // the folder already holds Wow.exe

        private void ShowWelcomeIfNeeded()
        {
            if (ClientPaths.Standard != null || ClientPaths.HD != null || ClientPaths.HasPausedDownload(S.GamePath) || AnyWork)
                return;
            welcomeFolder = DefaultInstallFolder();
            welcomeStep = 1;
            ShowWelcomeStep();
            WelcomeOverlay.Visibility = Visibility.Visible;
        }

        /// <summary>"Games" on the fixed drive with the most free space (e.g. D:\Games).</summary>
        private static string DefaultInstallFolder()
        {
            try
            {
                DriveInfo best = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
                                          .OrderByDescending(d => d.AvailableFreeSpace).FirstOrDefault();
                if (best != null)
                    return Path.Combine(best.RootDirectory.FullName, "Games");
            }
            catch
            {
            }
            return @"C:\Games";
        }

        private void ShowWelcomeStep()
        {
            WelcomeStep1.Visibility = welcomeStep == 1 ? Visibility.Visible : Visibility.Collapsed;
            WelcomeStep2.Visibility = welcomeStep == 2 ? Visibility.Visible : Visibility.Collapsed;
            WelcomeStep3.Visibility = welcomeStep == 3 ? Visibility.Visible : Visibility.Collapsed;
            WelcomeError.Visibility = Visibility.Collapsed;
            WelcomeBack.IsEnabled = welcomeStep > 1;
            WelcomeBack.Opacity = welcomeStep > 1 ? 1 : 0.4;
            WelcomeNext.Content = welcomeStep < 3 ? "Next" : welcomeExisting ? "Check my game" : "Start download";

            // step dots: number, ✓ when done, gold when current
            WelcomeSteps.Children.Clear();
            string[] names = { "Game folder", "Client", "Realms" };
            for (int i = 0; i < 3; i++)
            {
                int n = i + 1;
                bool on = n == welcomeStep, done = n < welcomeStep;
                Brush gold = (Brush)FindResource("Fw.Gold");
                var dot = new Border
                {
                    Width = 30,
                    Height = 30,
                    CornerRadius = new CornerRadius(15),
                    BorderThickness = new Thickness(1),
                    BorderBrush = on || done ? gold : (Brush)FindResource("Fw.LineStrong"),
                    Background = done ? gold : Brushes.Transparent,
                    Child = new TextBlock
                    {
                        Text = done ? "✓" : n.ToString(),
                        FontSize = 13,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Foreground = done ? new SolidColorBrush(Color.FromRgb(0x17, 0x15, 0x1B)) : on ? gold : (Brush)FindResource("Fw.TextDim")
                    }
                };
                var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 28, 0) };
                item.Children.Add(dot);
                item.Children.Add(new TextBlock { Text = names[i], FontSize = 16, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = on ? Brushes.White : (Brush)FindResource("Fw.TextDim") });
                WelcomeSteps.Children.Add(item);
            }

            if (welcomeStep == 1)
                CheckWelcomeFolder();
            if (welcomeStep == 2)
                BuildWelcomeClients();
        }

        // ---------------- step 1: folder ----------------

        private async void WelcomeBrowse_Click(object sender, RoutedEventArgs e)
        {
            string start = Directory.Exists(welcomeFolder) ? welcomeFolder : Path.GetPathRoot(welcomeFolder) ?? @"C:\";
            string folder = await FolderPicker.Pick("Where should we install the game?",
                "Pick a folder for a new install, or the folder of a World of Warcraft 3.3.5a client you already have.",
                start, false);
            if (folder == null)
                return;
            welcomeFolder = folder;
            CheckWelcomeFolder();
        }

        /// <summary>Writable (a test file, removed again) and free space; an existing client is recognised by Wow.exe.</summary>
        private bool CheckWelcomeFolder()
        {
            WelcomeFolder.Text = welcomeFolder;
            welcomeExisting = File.Exists(Path.Combine(welcomeFolder, "Wow.exe"));
            if (welcomeExisting)
                welcomeHD = ClientPaths.IsHDFolder(welcomeFolder);

            bool writable = false;
            bool created = false;
            try
            {
                if (!Directory.Exists(welcomeFolder))
                {
                    Directory.CreateDirectory(welcomeFolder);
                    created = true;
                }
                string probe = Path.Combine(welcomeFolder, ".frostworn-write-test");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                writable = true;
            }
            catch
            {
            }
            finally
            {
                if (created)
                    try { Directory.Delete(welcomeFolder); } catch { }
            }

            WelcomeFolderCheck.Text = welcomeExisting
                ? $"✓ {(welcomeHD ? "HD" : "Standard")} client found - it will be checked, only what is needed is fixed"
                : writable ? "✓ Folder is writable" : "✗ The launcher cannot write here - pick another folder";
            WelcomeFolderCheck.Foreground = writable || welcomeExisting ? (Brush)FindResource("Fw.Green") : (Brush)FindResource("Fw.Red");
            try
            {
                WelcomeFreeSpace.Text = "Free space: " + GB(new DriveInfo(Path.GetPathRoot(welcomeFolder)).AvailableFreeSpace);
            }
            catch
            {
                WelcomeFreeSpace.Text = "";
            }
            return writable || welcomeExisting;
        }

        // ---------------- step 2: client ----------------

        private void BuildWelcomeClients()
        {
            WelcomeClients.Children.Clear();
            foreach (bool hd in new[] { false, true })
            {
                bool picked = hd == welcomeHD;
                var content = new StackPanel();
                content.Children.Add(new TextBlock { Text = hd ? "HD" : "Standard", FontSize = 20, FontWeight = FontWeights.Bold, Foreground = picked ? (Brush)FindResource("Fw.Gold") : Brushes.White });
                content.Children.Add(new TextBlock
                {
                    Text = hd ? "HD character models, textures and effects. Needs a stronger PC." : "The classic 3.3.5a look. Runs on almost any PC.",
                    FontSize = 14,
                    Foreground = (Brush)FindResource("Fw.TextSoft"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 8, 0, 0)
                });
                content.Children.Add(new TextBlock
                {
                    Text = $"Needs about {NeededBytes(hd) / (1024 * 1024 * 1024)} GB of free space",
                    FontFamily = (FontFamily)FindResource("FwMono"),
                    FontSize = 12,
                    Foreground = (Brush)FindResource("Fw.TextDim"),
                    Margin = new Thickness(0, 10, 0, 0)
                });
                var card = new Border
                {
                    Child = content,
                    Margin = new Thickness(6),
                    Padding = new Thickness(20, 18, 20, 18),
                    CornerRadius = new CornerRadius(10),
                    BorderThickness = new Thickness(1),
                    BorderBrush = picked ? (Brush)FindResource("Fw.Gold") : (Brush)FindResource("Fw.Track"),
                    Background = new SolidColorBrush(picked ? Color.FromRgb(0x21, 0x1C, 0x2B) : Color.FromRgb(0x17, 0x15, 0x1B)),
                    Cursor = Cursors.Hand
                };
                bool choice = hd;
                card.MouseLeftButtonUp += (s, e) => { welcomeHD = choice; BuildWelcomeClients(); };
                WelcomeClients.Children.Add(card);
            }
        }

        // ---------------- buttons ----------------

        private void SayWelcome(string text)
        {
            WelcomeError.Text = text;
            WelcomeError.Visibility = Visibility.Visible;
        }

        private void WelcomeBack_Click(object sender, RoutedEventArgs e)
        {
            if (welcomeStep == 1)
                return;
            welcomeStep = welcomeStep == 3 && welcomeExisting ? 1 : welcomeStep - 1;
            ShowWelcomeStep();
        }

        private void WelcomeNext_Click(object sender, RoutedEventArgs e)
        {
            if (welcomeStep == 1)
            {
                if (!CheckWelcomeFolder())
                {
                    SayWelcome("The launcher cannot write to this folder. Please pick another one with Browse….");
                    return;
                }
                welcomeStep = welcomeExisting ? 3 : 2;   // an existing client needs no choice
                ShowWelcomeStep();
                return;
            }
            if (welcomeStep == 2)
            {
                try
                {
                    long free = new DriveInfo(Path.GetPathRoot(welcomeFolder)).AvailableFreeSpace;
                    if (free < NeededBytes(welcomeHD))
                    {
                        SayWelcome($"Not enough disk space: the {(welcomeHD ? "HD" : "Standard")} client needs about {NeededBytes(welcomeHD) / (1024 * 1024 * 1024)} GB, only {GB(free)} is free. Go back and pick a folder on another drive.");
                        return;
                    }
                }
                catch
                {
                }
                welcomeStep = 3;
                ShowWelcomeStep();
                return;
            }
            FinishWelcome();
        }

        private void FinishWelcome()
        {
            if (AnyWork)
            {
                SayWelcome("The launcher is busy, please try again in a moment.");
                return;
            }
            WelcomeOverlay.Visibility = Visibility.Collapsed;
            if (welcomeExisting)
            {
                // the same as Settings › Game folder › Change: remember, make it active, check the files
                if (welcomeHD) S.HDGamePath = welcomeFolder; else S.StdGamePath = welcomeFolder;
                S.Save();
                MakeActive(welcomeFolder);
                verifiedPath = null;
                CheckForUpdates();
                return;
            }
            try
            {
                Directory.CreateDirectory(welcomeFolder);
            }
            catch
            {
                WelcomeOverlay.Visibility = Visibility.Visible;
                SayWelcome("The folder could not be created. Please pick another one.");
                return;
            }
            ContinueDownload(welcomeHD, welcomeFolder);
        }

        private void WelcomeLater_Click(object sender, RoutedEventArgs e) => WelcomeOverlay.Visibility = Visibility.Collapsed;

        private void WelcomeSite_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo("https://frostworn.com/") { UseShellExecute = true }); } catch { }
        }
    }
}
