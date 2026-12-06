using Newtonsoft.Json;
using Oracle_Lite.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// Launcher 2.0 phase 6: Settings › Maintenance (approved mockup: SettingsMaintenance).
    ///  * Check both clients: file check of Standard, then HD; broken or missing files are downloaded.
    ///  * Reset game settings: Config.wtf is set aside, only realm, language and login name are written back.
    ///  * Reset interface: WTF\Account (UI layout, addon settings) and the player's own addons move to a
    ///    dated backup folder; the Frostworn addons stay and are checked again.
    /// Nothing is deleted. "Send log" from the mockup comes with the Report Bug screen (it needs a server endpoint).
    /// </summary>
    public partial class Launcher
    {
        private readonly Queue<bool> maintQueue = new Queue<bool>();
        private bool maintActive;                    // "Check both clients" is running
        private bool maintCurrentHd;
        private int maintFixing;                     // files the current client needs
        private readonly Dictionary<bool, string> maintResult = new Dictionary<bool, string>();
        private readonly Dictionary<bool, int> maintRepaired = new Dictionary<bool, int>();
        private bool maintHd;                        // client of the two reset sections
        private bool maintPicked;
        private bool maintBuilding;
        private readonly DispatcherTimer maintToastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };

        private string MaintClientPath => maintHd ? ClientPaths.HD : ClientPaths.Standard;
        private string MaintClientName => maintHd ? "HD" : "Standard";

        private void OpenMaintenance()
        {
            if (!maintPicked)
            {
                maintHd = ClientPaths.HD != null && (ClientPaths.Standard == null || ClientPaths.Same(S.GamePath, ClientPaths.HD));
                maintPicked = true;
            }
            maintBuilding = true;
            MaintClientSd.IsChecked = !maintHd;
            MaintClientHd.IsChecked = maintHd;
            maintBuilding = false;
            MaintAskSettings.Visibility = Visibility.Collapsed;
            MaintAskUi.Visibility = Visibility.Collapsed;
            RefreshMaintenance();
        }

        private void MaintClient_Checked(object sender, RoutedEventArgs e)
        {
            if (maintBuilding || MaintAskSettings == null)
                return;
            maintHd = sender == MaintClientHd;
            MaintAskSettings.Visibility = Visibility.Collapsed;
            MaintAskUi.Visibility = Visibility.Collapsed;
            RefreshMaintenance();
        }

        /// <summary>Called by the 300 ms row timer; only works while the page is shown.</summary>
        private void RefreshMaintenance()
        {
            if (SetMaint == null || SetMaint.Visibility != Visibility.Visible || PageSettings.Visibility != Visibility.Visible)
                return;
            Work work = CurrentWork(out bool workIsHD);
            FillMaintBar(false, work, workIsHD);
            FillMaintBar(true, work, workIsHD);

            bool busy = work != Work.None || maintActive;
            MaintRepair.Content = maintActive ? "Checking…" : "Check both clients";
            MaintRepair.IsEnabled = !busy && (ClientPaths.Standard != null || ClientPaths.HD != null);
            bool hasClient = MaintClientPath != null;
            MaintResetSettings.IsEnabled = hasClient && !busy;
            MaintResetUi.IsEnabled = hasClient && !busy;

            string note = S.ClearCache
                ? "Cache is cleared automatically before every PLAY, no button needed. Last cleared: " + CacheClearedText(false) + " · " + CacheClearedText(true) + "."
                : "Clearing the Cache folder before PLAY is turned off.";
            if (MaintCacheNote.Text != note)
                MaintCacheNote.Text = note;
        }

        private void FillMaintBar(bool hd, Work work, bool workIsHD)
        {
            Border bar = hd ? MaintHdBar : MaintStdBar;
            TextBlock status = hd ? MaintHdStatus : MaintStdStatus;
            string path = hd ? ClientPaths.HD : ClientPaths.Standard;
            double width = ((FrameworkElement)bar.Parent).ActualWidth;

            double pct;
            string text;
            Brush brush = (Brush)FindResource("Fw.Green");
            Brush gold = (Brush)FindResource("Fw.Gold");
            if (path == null)
            {
                pct = 0;
                text = "Not installed";
            }
            else if (maintActive && maintCurrentHd == hd && work != Work.None && workIsHD == hd)
            {
                brush = gold;
                if (work == Work.Update)
                {
                    pct = DownloadBar.Value;
                    text = $"Repairing {maintFixing} file(s)… {pct:0}%";
                }
                else
                {
                    pct = 0;
                    text = "Checking files…";
                }
            }
            else if (maintActive && (maintQueue.Contains(hd) || maintCurrentHd == hd))
            {
                brush = gold;
                pct = 0;
                text = maintCurrentHd == hd ? "Checking files…" : "Waiting…";
            }
            else if (maintResult.TryGetValue(hd, out string result))
            {
                pct = 100;
                text = result;
                if (!result.EndsWith("OK") && !result.StartsWith("All"))
                {
                    brush = (Brush)FindResource("Fw.Red");
                    pct = 0;
                }
            }
            else if (ClientPaths.Same(verifiedPath, path))
            {
                pct = 100;
                text = "All files verified";
            }
            else
            {
                pct = 0;
                text = "Not checked yet";
            }

            bar.Width = Math.Max(0, width * Math.Max(0, Math.Min(100, pct)) / 100);
            bar.Background = brush;
            if (status.Text != text)
                status.Text = text;
            status.Foreground = brush == (Brush)FindResource("Fw.Red") ? brush : (pct > 0 || brush == gold ? brush : (Brush)FindResource("Fw.TextDim"));
        }

        // ---------------- check both clients ----------------

        private void MaintRepair_Click(object sender, RoutedEventArgs e)
        {
            if (maintActive || AnyWork)
                return;
            maintQueue.Clear();
            maintResult.Clear();
            maintRepaired.Clear();
            if (ClientPaths.Standard != null) maintQueue.Enqueue(false);
            if (ClientPaths.HD != null) maintQueue.Enqueue(true);
            if (maintQueue.Count == 0)
                return;
            maintActive = true;
            pendingRepair = false;
            pendingPlayPath = null;
            MaintNext();
        }

        private void MaintNext()
        {
            if (maintQueue.Count == 0)
            {
                maintActive = false;
                RefreshMaintenance();
                var fixedIn = maintRepaired.Where(p => p.Value > 0).ToList();
                bool failed = maintResult.Values.Any(r => !r.EndsWith("OK") && !r.StartsWith("All"));
                string both = maintResult.Count > 1 ? "Both clients checked." : (maintResult.ContainsKey(true) ? "HD client checked." : "Standard client checked.");
                string detail = failed ? " Something went wrong, see above."
                    : fixedIn.Count == 0 ? " All files are fine."
                    : " " + string.Join(", ", fixedIn.Select(p => $"{p.Value} file(s) were repaired in the {(p.Key ? "HD" : "Standard")} client")) + ".";
                ShowMaintToast(both + detail, failed);
                return;
            }
            maintCurrentHd = maintQueue.Dequeue();
            string path = maintCurrentHd ? ClientPaths.HD : ClientPaths.Standard;
            if (path == null)
            {
                MaintNext();
                return;
            }
            maintFixing = 0;
            _ = MaintCheckAsync(path);
        }

        private async Task MaintCheckAsync(string path)
        {
            await Task.Run(() => ClearReadOnly(path));   // read-only files can not be repaired
            MakeActive(path);
            verifiedPath = null;
            CheckForUpdates();
        }

        /// <summary>From AfterUpdateCheck while "Check both clients" runs.</summary>
        private void MaintAfterCheck(bool updatesFound)
        {
            if (gameUpdater.LastListFailed)
            {
                maintResult[maintCurrentHd] = "Server not reachable, not checked";
                MaintNext();
                return;
            }
            if (updatesFound)
            {
                maintFixing = gameUpdater.FilesToDownload;
                UpdateButton_Click(this, null);   // downloads only the broken or missing files
                return;
            }
            verifiedPath = S.GamePath;
            maintResult[maintCurrentHd] = "All files verified";
            MaintNext();
        }

        /// <summary>From AfterUpdateCompleted while "Check both clients" runs.</summary>
        private void MaintAfterRepair()
        {
            verifiedPath = S.GamePath;
            maintRepaired[maintCurrentHd] = maintFixing;
            maintResult[maintCurrentHd] = $"Repaired {maintFixing} file(s) · OK";
            MaintNext();
        }

        /// <summary>From OnGameUpdateStopped: the player stopped the repair download.</summary>
        private void MaintStopped()
        {
            if (!maintActive)
                return;
            maintResult[maintCurrentHd] = "Stopped";
            maintQueue.Clear();
            MaintNext();
        }

        // ---------------- resets ----------------

        private void MaintAsk_Click(object sender, RoutedEventArgs e)
        {
            bool ui = (string)((FrameworkElement)sender).Tag == "ui";
            MaintAskSettingsText.Text = $"Reset the {MaintClientName} client settings? The game detects your hardware again on the next start. The old Config.wtf is kept as a backup.";
            MaintAskUiText.Text = $"Reset the {MaintClientName} client interface? Nothing is deleted, the old files stay in the backup folder.";
            MaintAskSettings.Visibility = ui ? Visibility.Collapsed : Visibility.Visible;
            MaintAskUi.Visibility = ui ? Visibility.Visible : Visibility.Collapsed;
        }

        private void MaintCancel_Click(object sender, RoutedEventArgs e)
        {
            MaintAskSettings.Visibility = Visibility.Collapsed;
            MaintAskUi.Visibility = Visibility.Collapsed;
        }

        private void MaintResetSettings_Click(object sender, RoutedEventArgs e)
        {
            MaintAskSettings.Visibility = Visibility.Collapsed;
            string path = MaintClientPath;
            if (path == null)
                return;
            string error = ResetGameSettings(path);
            if (error != null)
            {
                ShowMaintToast(error, true);
                return;
            }
            // the Settings pages read the new file next time
            gameVals.Remove(maintHd);
            gameSaved.Remove(maintHd);
            ShowMaintToast($"{MaintClientName} Config.wtf reset. Realm and language were written back, so you can log in as usual.");
        }

        /// <summary>Config.wtf → Config.wtf.reset-&lt;date&gt;; the new file keeps only what is needed to log in.</summary>
        private string ResetGameSettings(string path)
        {
            if (WtfConfig.IsGameRunning(path))
                return "The game is running from this folder. Close it first.";
            try
            {
                string file = WtfConfig.FileOf(path);
                var old = WtfConfig.Read(path);
                if (File.Exists(file))
                    File.Move(file, UniquePath(file + ".reset-" + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));

                var keep = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string key in new[] { "realmList", "accountName", "readTOS", "readEULA" })
                {
                    if (old.TryGetValue(key, out string v))
                        keep[key] = v;
                }
                if (!keep.ContainsKey("realmList"))
                    keep["realmList"] = S.RealmList;
                // no hwDetect line: the game detects the hardware again and picks fitting video settings
                string error = WtfConfig.Write(path, keep, keepHardware: false);
                if (error != null)
                    return error;
                // realm and language exactly as PLAY writes them
                WriteRealmToConfig(path, SelectedRealmKey, setLocale: Locale_Set.Ensure(path) == null);
                return null;
            }
            catch (Exception ex)
            {
                return "The settings could not be reset: " + ex.Message;
            }
        }

        private async void MaintResetUi_Click(object sender, RoutedEventArgs e)
        {
            MaintAskUi.Visibility = Visibility.Collapsed;
            string path = MaintClientPath;
            if (path == null)
                return;
            bool hd = maintHd;
            string name = MaintClientName;
            MaintResetUi.IsEnabled = false;
            string result = await Task.Run(() => ResetInterface(path, out string backup) ?? backup);
            MaintResetUi.IsEnabled = true;
            if (result.StartsWith("ERR:"))
            {
                ShowMaintToast(result.Substring(4), true);
                return;
            }
            addonsScan = null;
            ShowMaintToast($"{name} interface reset. Backup: {result}. The Frostworn addons are checked now.");
            // the Frostworn addons are part of the file check: missing or changed files come back
            if (!AnyWork)
            {
                pendingRepair = false;
                pendingPlayPath = null;
                checkToastPending = false;
                MakeActive(hd ? ClientPaths.HD : ClientPaths.Standard);
                verifiedPath = null;
                CheckForUpdates();
            }
        }

        /// <summary>
        /// Moves WTF\Account and the addons that are not Frostworn's (not in the catalog) into
        /// &lt;client&gt;\Interface_backup_&lt;date&gt; and &lt;client&gt;\WTF_backup_&lt;date&gt;. Returns an "ERR:..." text on failure.
        /// </summary>
        private static string ResetInterface(string path, out string backupNames)
        {
            backupNames = null;
            if (WtfConfig.IsGameRunning(path))
                return "ERR:The game is running from this folder. Close it first.";
            try
            {
                string date = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                string wtfBackup = UniquePath(Path.Combine(path, "WTF_backup_" + date));
                string uiBackup = UniquePath(Path.Combine(path, "Interface_backup_" + date));
                var names = new List<string>();

                string account = Path.Combine(path, "WTF", "Account");
                if (Directory.Exists(account))
                {
                    Directory.CreateDirectory(wtfBackup);
                    Directory.Move(account, Path.Combine(wtfBackup, "Account"));
                    names.Add(Path.GetFileName(wtfBackup));
                }

                var own = AddonManager.Scan(path).Where(a => a.Own).SelectMany(a => a.Folders).ToList();
                if (own.Count > 0)
                {
                    string target = Path.Combine(uiBackup, "AddOns");
                    Directory.CreateDirectory(target);
                    foreach (string folder in own)
                        Directory.Move(Path.Combine(AddonManager.AddOnsFolder(path), folder), Path.Combine(target, folder));
                    names.Add(Path.GetFileName(uiBackup));
                }

                backupNames = names.Count > 0 ? string.Join(" and ", names) : "nothing needed to be moved";
                return null;
            }
            catch (Exception ex)
            {
                return "ERR:The interface could not be reset: " + ex.Message;
            }
        }

        private static string UniquePath(string wanted)
        {
            string path = wanted;
            for (int i = 2; File.Exists(path) || Directory.Exists(path); i++)
                path = wanted + "_" + i;
            return path;
        }

        private void ShowMaintToast(string text, bool error = false)
        {
            MaintToast.Text = text;
            MaintToast.Foreground = error ? (Brush)FindResource("Fw.Red") : (Brush)FindResource("Fw.Green");
            MaintToast.Visibility = Visibility.Visible;
            maintToastTimer.Stop();
            maintToastTimer.Interval = TimeSpan.FromSeconds(error ? 10 : 7);
            maintToastTimer.Tick -= MaintToastTimer_Tick;
            maintToastTimer.Tick += MaintToastTimer_Tick;
            maintToastTimer.Start();
        }

        private void MaintToastTimer_Tick(object sender, EventArgs e)
        {
            maintToastTimer.Stop();
            MaintToast.Visibility = Visibility.Collapsed;
        }

        // ---------------- cache: when it was cleared ----------------
        // CacheClearedAt = {"sd": "2026-12-06T12:00:00", "hd": ...}

        private static void RememberCacheCleared(bool hd)
        {
            try
            {
                var map = string.IsNullOrWhiteSpace(S.CacheClearedAt)
                    ? new Dictionary<string, DateTime>()
                    : JsonConvert.DeserializeObject<Dictionary<string, DateTime>>(S.CacheClearedAt) ?? new Dictionary<string, DateTime>();
                map[hd ? "hd" : "sd"] = DateTime.Now;
                S.CacheClearedAt = JsonConvert.SerializeObject(map);
                S.Save();
            }
            catch
            {
            }
        }

        private static string CacheClearedText(bool hd)
        {
            string name = hd ? "HD" : "Standard";
            try
            {
                if (!string.IsNullOrWhiteSpace(S.CacheClearedAt))
                {
                    var map = JsonConvert.DeserializeObject<Dictionary<string, DateTime>>(S.CacheClearedAt);
                    if (map != null && map.TryGetValue(hd ? "hd" : "sd", out DateTime at))
                    {
                        string day = at.Date == DateTime.Today ? "today" : at.Date == DateTime.Today.AddDays(-1) ? "yesterday" : at.ToString("dd.MM.", CultureInfo.InvariantCulture);
                        return $"{name} {day} {at:HH:mm}";
                    }
                }
            }
            catch
            {
            }
            return name + " never";
        }
    }
}
