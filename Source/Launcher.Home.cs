using Oracle_Lite.Controls;
using Oracle_Lite.Dialogs;
using Oracle_Lite.Library;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Oracle_Lite
{
    /// <summary>
    /// Launcher 2.0 phase 2: Home screen - realm choice, latest news, Community and the two
    /// game client rows (Standard + HD).
    ///
    /// The 1.x download / update / play code is NOT rewritten. It still works on ONE active
    /// client (Settings.GamePath) and drives the hidden 1.x controls in EngineHost. The rows
    /// read that state a few times per second (RefreshClientRows) and their buttons call the
    /// same 1.x handlers, after making their client the active one when needed.
    /// </summary>
    public partial class Launcher
    {
        private readonly DispatcherTimer rowTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };

        private bool checkingUpdates;      // CheckForUpdates is running
        private bool launchingGame;        // PLAY pressed: clearing cache / starting Wow.exe
        private string launchingPath;
        private string verifiedPath;       // client whose files were last checked and found up to date
        private string pendingPlayPath;    // PLAY pressed on this client: start it once its files are up to date
        private bool pendingRepair;        // Repair pressed: download what the check finds without asking

        private const string LegacyRealmName = "Legacy x5";
        private const string ChimeraRealmName = "Chimera x5";

        private static Properties.Settings S => Properties.Settings.Default;

        /// <summary>Called first thing in Window_Loaded.</summary>
        private void InitHome()
        {
            PreviewKeyDown += GameSettings_PreviewKeyDown;   // push-to-talk key capture (Settings › Sound)
            ClientPaths.Migrate();
            // players must not keep the GM addon (old HD downloads); folders with ".owner" stay
            string std = ClientPaths.Standard, hdPath = ClientPaths.HD;
            Task.Run(() => { PlayerCleanup.Run(std); PlayerCleanup.Run(hdPath); });
            OpenGameSettings(settingsSub);                     // Settings opens on Graphics, like the mockup

            RowStandard.ChooseClicked += (s, e) => RowChoose(false);
            RowHD.ChooseClicked += (s, e) => RowChoose(true);
            RowStandard.DownloadClicked += (s, e) => RowDownload(false);
            RowHD.DownloadClicked += (s, e) => RowDownload(true);
            RowStandard.RepairClicked += (s, e) => RowRepair(false);
            RowHD.RepairClicked += (s, e) => RowRepair(true);
            RowStandard.PlayClicked += (s, e) => RowPlay(false);
            RowHD.PlayClicked += (s, e) => RowPlay(true);

            // realm chosen last time (Legacy on first start)
            if (S.SelectedRealm == "CHM")
                RealmChimera.IsChecked = true;
            else
                RealmLegacy.IsChecked = true;

            FillNewsCards();

            rowTimer.Tick += (s, e) => { RefreshClientRows(); RefreshFolderPage(); RefreshMaintenance(); };
            rowTimer.Start();
            RefreshClientRows();
        }

        // ---------------- realm ----------------

        private string SelectedRealmKey => RealmChimera.IsChecked == true ? "CHM" : "ICC";

        private void Realm_Checked(object sender, RoutedEventArgs e)
        {
            if (!(sender is FrameworkElement card) || !(card.Tag is string key))
                return;
            if (S.SelectedRealm != key)
            {
                S.SelectedRealm = key;
                S.Save();
            }
            ShowWantedForRealm(key);
            EvaluateRealmNotice();
        }

        /// <summary>Most Wanted follows the realm chosen on Home.</summary>
        public void ShowWantedForRealm(string realmKey)
        {
            if (realmKey == lastWantedRealmKey)
                return;
            lastWantedRealmKey = realmKey;
            WantedRealmHolder.Text = realmKey == "CHM" ? "CHIMERA X5" : "LEGACY X5";
            _ = RefreshWanted(realmKey);
        }

        /// <summary>Realm cards: online count and state (called from RefreshServerStatus).</summary>
        private void UpdateRealmCards(Newton_Workloader.ServerStatusRealm legacy, Newton_Workloader.ServerStatusRealm chimera, bool available)
        {
            SetRealmCard(RealmLegacyDot, RealmLegacyState, RealmLegacyPlayers, legacy, available);
            SetRealmCard(RealmChimeraDot, RealmChimeraState, RealmChimeraPlayers, chimera, available);
        }

        private static void SetRealmCard(System.Windows.Shapes.Ellipse dot, TextBlock state, System.Windows.Documents.Run players, Newton_Workloader.ServerStatusRealm realm, bool available)
        {
            if (!available)
            {
                dot.Fill = ClientRow.DimText;
                state.Text = "UNKNOWN";
                state.Foreground = ClientRow.DimText;
                players.Text = "— players";
            }
            else if (realm == null)
            {
                dot.Fill = ClientRow.WarnText;
                state.Text = "OFFLINE";
                state.Foreground = ClientRow.WarnText;
                players.Text = "0 players";
            }
            else
            {
                dot.Fill = ClientRow.ReadyText;
                state.Text = "ONLINE";
                state.Foreground = ClientRow.ReadyText;
                players.Text = realm.Online == 1 ? "1 player" : realm.Online.ToString("N0") + " players";
            }
        }

        /// <summary>
        /// Writes the chosen realm into WTF\Config.wtf so the game logs straight into it:
        /// Legacy = locale enUS, Chimera (classless) = locale enGB - the same switch the in-game
        /// realm list makes with Frostworn-restart-*.bat. Everything else in the file is kept.
        /// </summary>
        private static void WriteRealmToConfig(string gamePath, string realmKey, bool setLocale)
        {
            try
            {
                string wtf = Path.Combine(gamePath, "WTF");
                string file = Path.Combine(wtf, "Config.wtf");
                bool chimera = realmKey == "CHM";
                var wanted = new System.Collections.Generic.List<(string, string)>
                {
                    ("realmName", chimera ? ChimeraRealmName : LegacyRealmName),
                };
                // the classless data set (enGB) could not be prepared: keep the locale the game has
                if (setLocale)
                    wanted.Add(("locale", chimera ? "enGB" : "enUS"));

                var lines = File.Exists(file)
                    ? File.ReadAllLines(file).ToList()
                    : new System.Collections.Generic.List<string> { "SET realmList \"" + S.RealmList + "\"" };

                bool changed = !File.Exists(file);
                foreach (var (key, value) in wanted)
                {
                    string line = $"SET {key} \"{value}\"";
                    int at = lines.FindIndex(l => l.TrimStart().StartsWith("SET " + key + " ", StringComparison.OrdinalIgnoreCase));
                    if (at < 0)
                    {
                        lines.Add(line);
                        changed = true;
                    }
                    else if (lines[at] != line)
                    {
                        lines[at] = line;
                        changed = true;
                    }
                }

                if (changed)
                {
                    Directory.CreateDirectory(wtf);
                    File.WriteAllLines(file, lines);
                }
            }
            catch
            {
                // never block PLAY over this - the player can still pick the realm in game
            }
        }

        // ---------------- latest news ----------------

        /// <summary>
        /// The three newest REAL posts from the website (SiteNews), as in the mockup:
        /// "04 DEC · NEWS" + title; click opens the post. Hidden when the site cannot be reached.
        /// </summary>
        private async void FillNewsCards()
        {
            NewsCards.Visibility = Visibility.Hidden;   // keeps its space; nothing shown until real posts arrive
            var posts = await SiteNews.LatestAsync();
            ShowNewsCards(posts);
        }

        private void ShowNewsCards(System.Collections.Generic.List<SiteNews.Post> posts)
        {
            var cards = new[] { NewsCard1, NewsCard2, NewsCard3 };
            if (posts == null || posts.Count == 0)
            {
                NewsCards.Visibility = Visibility.Hidden;
                return;
            }

            for (int i = 0; i < cards.Length; i++)
            {
                if (i >= posts.Count)
                {
                    cards[i].Visibility = Visibility.Hidden;
                    continue;
                }
                var post = posts[i];
                var panel = new StackPanel();
                panel.Children.Add(new TextBlock
                {
                    Text = post.ShortDate.Length > 0 ? post.ShortDate + " · NEWS" : "NEWS",
                    FontFamily = (FontFamily)FindResource("FwMono"),
                    FontSize = 11,
                    Foreground = (Brush)FindResource("Fw.TextDim"),
                });
                panel.Children.Add(new TextBlock
                {
                    Text = post.Title,
                    FontSize = 15,
                    Margin = new Thickness(0, 6, 0, 0),
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    LineHeight = 20,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    MaxHeight = 40,
                });
                cards[i].Content = panel;
                cards[i].Tag = post.Link;
                cards[i].ToolTip = string.IsNullOrEmpty(post.Excerpt) ? post.Title : post.Title + Environment.NewLine + Environment.NewLine + Shorten(post.Excerpt, 240);
                cards[i].Visibility = Visibility.Visible;
            }
            NewsCards.Visibility = Visibility.Visible;
        }

        private static string Shorten(string text, int max)
        {
            if (text.Length <= max)
                return text;
            int cut = text.LastIndexOf(' ', max);
            return text.Substring(0, cut > 0 ? cut : max) + "…";
        }

        private void NewsCard_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button card && card.Tag is string url && Uri.TryCreate(url, UriKind.Absolute, out Uri uri)
                && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            {
                try { Process.Start(uri.AbsoluteUri); } catch { }
            }
        }

        // ---------------- client rows: state ----------------

        private enum Work { None, StdDownload, HDDownload, Update, Check, Launch }

        private Work CurrentWork(out bool workIsHD)
        {
            string active = S.GamePath;
            bool activeIsHD = ClientPaths.Valid(active) && ClientPaths.IsHDFolder(active);
            workIsHD = activeIsHD;

            if (stdDownloadActive) { workIsHD = false; return Work.StdDownload; }
            if (hdDownloadActive) { workIsHD = true; return Work.HDDownload; }
            if (isUpdating) return Work.Update;
            if (checkingUpdates) return Work.Check;
            if (launchingGame)
            {
                workIsHD = ClientPaths.IsHDFolder(launchingPath);
                return Work.Launch;
            }
            return Work.None;
        }

        private void RefreshClientRows()
        {
            ClientPaths.Sync();
            Work work = CurrentWork(out bool workIsHD);
            RowStandard.Show(RowStateFor(false, work, workIsHD));
            RowHD.Show(RowStateFor(true, work, workIsHD));
        }

        private RowState RowStateFor(bool hd, Work work, bool workIsHD)
        {
            string path = hd ? ClientPaths.HD : ClientPaths.Standard;
            bool installed = path != null;
            bool busyHere = work != Work.None && workIsHD == hd;
            bool busyElsewhere = work != Work.None && !busyHere;
            double pct = DownloadBar.Value;

            if (busyHere)
            {
                switch (work)
                {
                    case Work.StdDownload:
                    case Work.HDDownload:
                        bool paused = hd ? hdDownloadPaused : stdDownloadPaused;
                        Button toggle = hd ? ButtonHDClient : CancelUpdateButton;
                        return new RowState
                        {
                            Status = paused ? $"Download paused - {pct:0}%" : $"{Pretty(StatusHolder.Text, "Downloading")} {pct:0}%",
                            StatusBrush = paused ? ClientRow.DimText : Brushes.White,
                            Detail = SizeDetail(),
                            Percent = pct,
                            BarBrush = ClientRow.WorkBar,
                            DownloadLabel = paused ? "Resume" : "Pause",
                            DownloadEnabled = toggle.IsEnabled,
                            DownloadHighlight = paused,
                            PlayTip = "The game is still downloading",
                        };
                    case Work.Update:
                        return new RowState
                        {
                            Status = $"Updating… {pct:0}%",
                            StatusBrush = Brushes.White,
                            Detail = SizeDetail(),
                            Percent = pct,
                            BarBrush = ClientRow.WorkBar,
                            DownloadLabel = "Stop",
                            DownloadEnabled = CancelUpdateButton.IsEnabled,
                            PlayTip = "Wait for the update to finish",
                        };
                    case Work.Check:
                        return new RowState
                        {
                            Status = "Checking files…",
                            StatusBrush = Brushes.White,
                            Detail = CheckingDetail(),
                            Percent = 0,
                            BarBrush = ClientRow.WorkBar,
                            DownloadLabel = "Working…",
                            PlayTip = "Checking the game files",
                        };
                    case Work.Launch:
                        return new RowState
                        {
                            Status = "Starting game…",
                            StatusBrush = Brushes.White,
                            Detail = S.ClearCache ? "Cache cleared - Wow.exe is starting" : "Wow.exe is starting",
                            Percent = 100,
                            BarBrush = ClientRow.StartBar,
                            DownloadLabel = installed ? "Installed" : "Download",
                            PlayLabel = "…",
                        };
                }
            }

            RowState st;
            if (!installed)
            {
                bool pausedStd = !hd && ClientPaths.HasPausedDownload(S.GamePath);
                st = new RowState
                {
                    Status = pausedStd ? "Download paused" : "Not installed",
                    StatusBrush = ClientRow.DimText,
                    Detail = pausedStd ? "Press Resume to continue" : (hd ? "Download size: about 40 GB" : "Download size: about 17 GB"),
                    Percent = 0,
                    ShowChoose = true,
                    DownloadLabel = pausedStd ? "Resume" : "Download",
                    DownloadEnabled = true,
                    DownloadHighlight = true,
                    PlayTip = (hd ? "The HD client" : "The standard client") + " is not installed yet",
                };
            }
            else
            {
                bool active = ClientPaths.Same(path, S.GamePath);
                bool updateWaiting = active && UpdateButton.Visibility == Visibility.Visible;
                bool verified = active && !updateWaiting && ClientPaths.Same(path, verifiedPath);

                if (updateWaiting)
                {
                    st = new RowState
                    {
                        Status = "Update available",
                        StatusBrush = (Brush)FindResource("Fw.Gold"),
                        Detail = gameUpdater.TotalSizeToDownload > 0 ? "Download size: " + Extensions.SizeSuffix(gameUpdater.TotalSizeToDownload, 1) : path,
                        Percent = 0,
                        DownloadLabel = "Update",
                        DownloadEnabled = true,
                        DownloadHighlight = true,
                        RepairEnabled = true,
                        PlayEnabled = true,
                        PlayTip = "Downloads the update, then starts the game",
                    };
                }
                else if (verified)
                {
                    st = new RowState
                    {
                        Status = "Ready to play",
                        StatusBrush = ClientRow.ReadyText,
                        Detail = "All files verified - " + path,
                        Percent = 100,
                        BarBrush = ClientRow.ReadyBar,
                        DownloadLabel = "Installed",
                        RepairEnabled = true,
                        PlayEnabled = true,
                    };
                }
                else
                {
                    st = new RowState
                    {
                        Status = "Installed",
                        StatusBrush = ClientRow.DimText,
                        Detail = path,
                        Percent = 0,
                        DownloadLabel = "Installed",
                        RepairEnabled = true,
                        PlayEnabled = true,
                        PlayTip = "Checks for updates, then starts the game",
                    };
                }
            }

            if (busyElsewhere)
            {
                st.ChooseEnabled = false;
                st.DownloadEnabled = false;
                st.RepairEnabled = false;
                st.PlayEnabled = false;
                st.PlayTip = "Wait until the other client is done";
            }
            return st;
        }

        private string SizeDetail()
        {
            if (spDownloadStatus.Visibility != Visibility.Visible || string.IsNullOrEmpty(TotalSizeHolder.Text))
                return Pretty(TipHolder.Text, "");
            return $"{DownloadedHolder.Text} / {TotalSizeHolder.Text}  {SpeedHolder.Text}";
        }

        private string CheckingDetail()
        {
            string s = StatusHolder.Text ?? "";
            const string prefix = "CHECKING FILE ";
            if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return s.Substring(prefix.Length).TrimEnd('.', ' ');
            return "";
        }

        /// <summary>"DOWNLOADING HD CLIENT..." -> "Downloading HD client…"</summary>
        private static string Pretty(string engineText, string fallback)
        {
            if (string.IsNullOrWhiteSpace(engineText))
                return fallback;
            string t = engineText.Trim().TrimEnd('.', '!');
            if (t.Length == 0)
                return fallback;
            t = t.Substring(0, 1).ToUpperInvariant() + t.Substring(1).ToLowerInvariant();
            return t.Replace(" hd ", " HD ").Replace(" hd", " HD").Replace("wow", "WoW") + "…";
        }

        // ---------------- client rows: buttons ----------------

        private bool AnyWork => CurrentWork(out _) != Work.None;

        private void MakeActive(string path)
        {
            if (!ClientPaths.Same(S.GamePath, path))
            {
                S.GamePath = path;
                S.Save();
                verifiedPath = null;
                UpdateButton.Visibility = Visibility.Collapsed;
            }
        }

        private void RowChoose(bool hd)
        {
            _ = ChooseClientFolder(hd);   // Launcher.Settings.cs: in-launcher folder picker
        }

        private async void RowDownload(bool hd)
        {
            Work work = CurrentWork(out bool workIsHD);

            // Pause / Resume / Stop of the work running on this row
            if (work == Work.StdDownload && !hd) { CancelUpdateButton_Click(this, null); return; }
            if (work == Work.HDDownload && hd) { ButtonHDClient_Click(this, null); return; }
            if (work == Work.Update && workIsHD == hd) { CancelUpdateButton_Click(this, null); return; }
            if (work != Work.None || FolderPicker.IsOpen)
                return;

            string path = hd ? ClientPaths.HD : ClientPaths.Standard;
            if (path != null)
            {
                // installed: the button is "Update" when the check found new files
                if (ClientPaths.Same(path, S.GamePath) && UpdateButton.Visibility == Visibility.Visible)
                    UpdateButton_Click(this, null);
                return;
            }

            if (!hd && ClientPaths.HasPausedDownload(S.GamePath))
            {
                StartGameDownload();   // resumes the WoW_install.zip already there
                return;
            }

            string baseFolder = await PickInstallFolder(hd);
            if (baseFolder == null || AnyWork)
                return;
            ContinueDownload(hd, baseFolder);
        }

        /// <summary>Phase 7c: the drive must have room first (NOT ENOUGH SPACE notice otherwise).</summary>
        private void ContinueDownload(bool hd, string baseFolder)
        {
            if (AnyWork || !EnoughSpace(hd, baseFolder, () => ContinueDownload(hd, baseFolder)))
                return;
            if (hd)
            {
                StartHDClientDownload(askExisting: false, installBase: baseFolder);
                return;
            }
            S.GamePath = baseFolder;
            S.Save();
            StartGameDownload();
        }

        private void RowRepair(bool hd)
        {
            string path = hd ? ClientPaths.HD : ClientPaths.Standard;
            if (path == null || AnyWork)
                return;
            pendingRepair = true;
            pendingPlayPath = null;
            MakeActive(path);
            verifiedPath = null;
            CheckForUpdates();
        }

        private void RowPlay(bool hd)
        {
            string path = hd ? ClientPaths.HD : ClientPaths.Standard;
            if (path == null || AnyWork)
                return;

            bool active = ClientPaths.Same(path, S.GamePath);
            if (active && ClientPaths.Same(path, verifiedPath) && UpdateButton.Visibility != Visibility.Visible)
            {
                _ = StartGame();
                return;
            }

            // not checked yet (or another client was active): check, update if needed, then start
            pendingPlayPath = path;
            pendingRepair = false;
            MakeActive(path);
            if (active && UpdateButton.Visibility == Visibility.Visible)
                UpdateButton_Click(this, null);
            else
                CheckForUpdates();
        }

        /// <summary>End of CheckForUpdates (updatesFound = the check found files to download).</summary>
        private void AfterUpdateCheck(bool updatesFound)
        {
            SayCheckResult(updatesFound);
            if (maintActive)
            {
                MaintAfterCheck(updatesFound);   // Settings › Maintenance › Check both clients
                return;
            }
            if (gameUpdater.LastListFailed)
            {
                // no file list: nothing is "verified", but PLAY still works (as in 1.x) - the file
                // server being down must not keep players out of the game
                if (pendingRepair)
                    NoticeNoList();
                pendingRepair = false;
                StartPendingPlay();
                return;
            }
            if (updatesFound)
            {
                verifiedPath = null;
                if (pendingRepair)
                {
                    repairFileCount = gameUpdater.FilesToDownload;
                    repairHD = ActiveIsHD;
                }
                if (pendingRepair || pendingPlayPath != null)
                    UpdateButton_Click(this, null);
                else
                    NoticeFiles();
                pendingRepair = false;
                return;
            }
            HideNotice("files");

            verifiedPath = S.GamePath;
            if (pendingRepair)
            {
                pendingRepair = false;
                NoticeRepairDone(ActiveIsHD, 0);
            }
            StartPendingPlay();
        }

        /// <summary>End of a finished update.</summary>
        private void AfterUpdateCompleted()
        {
            if (maintActive)
            {
                MaintAfterRepair();
                return;
            }
            verifiedPath = S.GamePath;
            pendingRepair = false;
            HideNotice("files");
            if (repairFileCount >= 0)
                NoticeRepairDone(repairHD, repairFileCount);
            repairFileCount = -1;
            StartPendingPlay();
        }

        private void StartPendingPlay()
        {
            string play = pendingPlayPath;
            pendingPlayPath = null;
            if (play != null && ClientPaths.Same(play, S.GamePath))
                _ = StartGame();
        }

        /// <summary>Clears Cache (when the setting is on), writes the realm, starts Wow.exe.</summary>
        // ---------------- back on the desktop after the game (owner 06.12) ----------------

        private System.Windows.Threading.DispatcherTimer gameWatch;
        private bool gameSeen;
        private int gameGoneTicks;
        private DateTime gameWatchStart;

        /// <summary>
        /// After PLAY the launcher waits in the taskbar. When no Wow.exe of either client runs any more, it comes back
        /// to the desktop. 10 seconds of grace: switching the realm in the game restarts Wow.exe
        /// (Frostworn-restart-*.bat), that must not bring the launcher up.
        /// </summary>
        private void WatchGameForExit()
        {
            gameSeen = false;
            gameGoneTicks = 0;
            gameWatchStart = DateTime.Now;
            if (gameWatch == null)
            {
                gameWatch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                gameWatch.Tick += GameWatch_Tick;
            }
            gameWatch.Start();
        }

        private bool gameWatchBusy;

        private async void GameWatch_Tick(object sender, EventArgs e)
        {
            if (gameWatchBusy)
                return;
            gameWatchBusy = true;
            try
            {
                string std = ClientPaths.Standard, hd = ClientPaths.HD;
                bool running = await Task.Run(() => (std != null && WtfConfig.IsGameRunning(std)) || (hd != null && WtfConfig.IsGameRunning(hd)));
                if (running)
                {
                    gameSeen = true;
                    gameGoneTicks = 0;
                    return;
                }
                if (!gameSeen)
                {
                    if ((DateTime.Now - gameWatchStart).TotalSeconds > 90)
                        gameWatch.Stop();   // the game never showed up (closed at once, blocked): nothing to wait for
                    return;
                }
                if (++gameGoneTicks < 5)
                    return;
                gameWatch.Stop();
                BringLauncherBack();
            }
            finally
            {
                gameWatchBusy = false;
            }
        }

        private void BringLauncherBack()
        {
            try
            {
                Show();
                if (WindowState == WindowState.Minimized)
                    WindowState = WindowState.Normal;
                Activate();
                Topmost = true;    // Windows only lets a window jump to the front this way
                Topmost = false;
                Focus();
            }
            catch
            {
            }
        }

        private async Task StartGame()
        {
            string gamepath = S.GamePath;
            string wowExe = Path.Combine(gamepath, "Wow.exe");
            if (!File.Exists(wowExe) || launchingGame)
                return;

            launchingGame = true;
            launchingPath = gamepath;
            RefreshClientRows();
            try
            {
                if (S.ClearCache)
                {
                    string cache = Path.Combine(gamepath, "Cache");
                    try
                    {
                        if (Directory.Exists(cache))
                            await Task.Run(() => Directory.Delete(cache, true));
                        RememberCacheCleared(ClientPaths.Same(gamepath, ClientPaths.HD));
                    }
                    catch
                    {
                        // a locked cache file must not stop the game
                    }
                }

                // Launcher 1.1: keep the Classless (enGB) data set in step with enUS
                string localeProblem = Locale_Set.Ensure(gamepath);
                if (localeProblem != null)
                    Custom_MessageBox.Show(localeProblem, "Classless realm", MessageBoxButton.OK, MessageBoxImage.Warning);

                WriteRealmToConfig(gamepath, SelectedRealmKey, setLocale: localeProblem == null);
                await Task.Run(() => PlayerCleanup.Run(gamepath));
                // Launcher 2.0 phase 5: addons switched on the Addons screen, also for characters made since
                AddonManager.ApplyRemembered(gamepath, ClientPaths.Same(gamepath, ClientPaths.HD), SelectedRealmKey, RealmName(SelectedRealmKey));

                await Task.Delay(1200);
                WindowState = WindowState.Minimized;
                // Started from its own folder: the realm switch helper (Frostworn-restart-*.bat)
                // and the game's relative paths are found from there.
                Process.Start(new ProcessStartInfo(wowExe)
                {
                    WorkingDirectory = gamepath,
                    UseShellExecute = true,
                });
                await Task.Delay(1500);
                WatchGameForExit();
            }
            catch (Exception ex)
            {
                Custom_MessageBox.Show($"The game could not be started.\n\n{ex.Message}", "Play", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                launchingGame = false;
                launchingPath = null;
                RefreshClientRows();
            }
        }
    }
}
