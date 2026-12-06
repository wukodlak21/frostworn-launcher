using Microsoft.Win32;
using Newtonsoft.Json.Linq;
using Oracle_Lite.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Oracle_Lite
{
    /// <summary>
    /// Launcher 2.0 phase 7b: the "Report a bug" screen (approved mockup: ReportBug).
    /// A report goes to https://frostworn.com/vision_lite/report.php (no account, no secret in the launcher);
    /// the server answers with a 5-letter code. The launcher keeps the codes (setting BugReports) and asks the
    /// same address for their status and the team's reply, shown under "Your reports".
    /// Screenshots are scaled to at most 1920 px and sent as JPEG; the "launcher log" is a short diagnostic text
    /// (versions, client folders, free space, the launcher's crash log) without the account name.
    /// </summary>
    public partial class Launcher
    {
        private const string ReportUrl = "https://frostworn.com/vision_lite/report.php";
        private static readonly string[] ReportCategories = { "Quest", "NPC or creature", "Item", "Spell or talent", "Dungeon or raid", "Launcher", "Other" };
        private static readonly string[] ReportRealms = { "Legacy x5", "Chimera x5" };
        private const int MaxShots = 3;

        private string reportCategory = "Quest";
        private string reportRealm;
        private readonly List<string> reportShots = new List<string>();
        private bool reportBusy;

        // ---------------- opening the screen ----------------

        /// <summary>From the header button (and Maintenance › "Send log" with category "Launcher").</summary>
        public void OpenReportBug(string category = null)
        {
            if (category != null)
                reportCategory = category;
            if (reportRealm == null)
                reportRealm = S.SelectedRealm == "CHM" ? "Chimera x5" : "Legacy x5";
            if (string.IsNullOrEmpty(ReportCharacter.Text))
                ReportCharacter.Text = (string)ReportStore()["character"] ?? "";
            ReportCategoryHost.Content = MakeSelect(ReportCategories, reportCategory, v => { reportCategory = v; });
            ReportRealmHost.Content = MakeSelect(ReportRealms, reportRealm, v => { reportRealm = v; });
            ReportField_TextChanged(null, null);
            ShowReportShots();
            ShowMyReports();
            ReportBugBadge.Visibility = Visibility.Collapsed;
            _ = RefreshMyReportsAsync();
        }

        // ---------------- live status (owner 06.12: "svaka da bude live") ----------------

        private System.Windows.Threading.DispatcherTimer reportWatch;
        private int reportWatchTicks;
        private DateTime reportsChecked;

        /// <summary>
        /// From the end of the start-up: the answers and status of the player's reports are fetched every minute while
        /// Report Bug is open, every 5 minutes otherwise (the server updates them every 2 minutes). A change while the
        /// player is elsewhere lights a gold dot on the Report Bug button; the changed report is highlighted.
        /// </summary>
        private void StartReportWatch()
        {
            if (reportWatch != null)
                return;
            reportWatchTicks = 4;   // first check one minute after the start
            reportWatch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            reportWatch.Tick += (s, e) =>
            {
                reportWatchTicks++;
                if (currentPage == "ReportBug" || reportWatchTicks % 5 == 0)
                    _ = RefreshMyReportsAsync();
                else
                    ShowReportsChecked();
            };
            reportWatch.Start();
            ShowReportsChecked();
        }

        private void ShowReportsChecked()
        {
            int n = (ReportStore()["reports"] as JArray)?.Count ?? 0;
            ReportMineHeader.Text = n > 0 ? $"YOUR REPORTS · {n} OF 30" : "YOUR REPORTS";
            if (n == 0)
                ReportMineChecked.Text = "";
            else if (reportsChecked == DateTime.MinValue)
                ReportMineChecked.Text = "Checking for answers…";
            else
            {
                int min = (int)(DateTime.Now - reportsChecked).TotalMinutes;
                ReportMineChecked.Text = "Live · checked " + (min < 1 ? "just now" : min == 1 ? "1 min ago" : min + " min ago");
            }
        }

        /// <summary>Maintenance › "Send us a report with the launcher log": category Launcher, log attached.</summary>
        private void MaintSendLog_Click(object sender, RoutedEventArgs e)
        {
            ShowPage("ReportBug");
            OpenReportBug("Launcher");
            ReportAttachLog.IsChecked = true;
        }

        private FrameworkElement MakeSelect(string[] options, string current, Action<string> picked)
        {
            var label = new TextBlock { Text = current, TextTrimming = TextTrimming.CharacterEllipsis };
            var button = new Button { Content = label, Style = (Style)FindResource("FwSelectButton"), HorizontalAlignment = HorizontalAlignment.Stretch };
            var list = new StackPanel();
            var popup = new Popup
            {
                PlacementTarget = button,
                Placement = PlacementMode.Bottom,
                VerticalOffset = 4,
                StaysOpen = false,
                AllowsTransparency = true,
                PopupAnimation = PopupAnimation.Fade,
                Child = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0xFA, 0x14, 0x13, 0x19)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x4D, 0xBE, 0xE1, 0xFF)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(4),
                    Child = list
                }
            };
            foreach (string option in options)
            {
                var b = new Button
                {
                    Content = option,
                    Style = (Style)FindResource("FwSelectOption"),
                    Background = option == current ? new SolidColorBrush(Color.FromArgb(0x33, 0xD9, 0xA4, 0x41)) : Brushes.Transparent
                };
                b.Click += (s, e) =>
                {
                    popup.IsOpen = false;
                    label.Text = option;
                    foreach (Button other in list.Children)
                        other.Background = (string)other.Content == option ? new SolidColorBrush(Color.FromArgb(0x33, 0xD9, 0xA4, 0x41)) : Brushes.Transparent;
                    picked(option);
                };
                list.Children.Add(b);
            }
            button.Click += (s, e) =>
            {
                ((Border)popup.Child).MinWidth = button.ActualWidth;
                popup.IsOpen = !popup.IsOpen;
            };
            var host = new Grid();
            host.Children.Add(button);
            host.Children.Add(popup);
            return host;
        }

        private void ReportField_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (ReportCharacterHint == null)
                return;
            ReportCharacterHint.Visibility = ReportCharacter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            ReportTitleHint.Visibility = ReportTitle.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            ReportTextHint.Visibility = ReportText.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---------------- screenshots ----------------

        private void ReportAddShots_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Pick screenshots",
                Filter = "Screenshots (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png",
                Multiselect = true
            };
            string folder = ClientPaths.Valid(S.GamePath) ? Path.Combine(S.GamePath, "Screenshots") : null;
            if (folder != null && Directory.Exists(folder))
                dialog.InitialDirectory = folder;
            if (dialog.ShowDialog(this) == true)
                AddReportShots(dialog.FileNames);
        }

        private void ReportShots_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void ReportShots_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
                AddReportShots(files);
        }

        private void AddReportShots(IEnumerable<string> files)
        {
            foreach (string f in files)
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if ((ext == ".jpg" || ext == ".jpeg" || ext == ".png") && File.Exists(f)
                    && !reportShots.Contains(f, StringComparer.OrdinalIgnoreCase) && reportShots.Count < MaxShots)
                    reportShots.Add(f);
            }
            ShowReportShots();
        }

        private void ShowReportShots()
        {
            ReportShotList.Children.Clear();
            foreach (string file in reportShots)
            {
                string f = file;
                var remove = new Button { Content = "✕", Style = (Style)FindResource("FwLinkButton"), Foreground = (Brush)FindResource("Fw.TextDim"), Margin = new Thickness(10, 0, 0, 0), ToolTip = "Remove" };
                remove.Click += (s, e) => { reportShots.Remove(f); ShowReportShots(); };
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(new TextBlock { Text = Path.GetFileName(f), FontFamily = (FontFamily)FindResource("FwMono"), FontSize = 12, Foreground = (Brush)FindResource("Fw.TextSoft"), VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(remove);
                ReportShotList.Children.Add(new Border
                {
                    Child = row,
                    Padding = new Thickness(10, 4, 10, 4),
                    Margin = new Thickness(0, 0, 8, 6),
                    CornerRadius = new CornerRadius(12),
                    BorderBrush = (Brush)FindResource("Fw.Line"),
                    BorderThickness = new Thickness(1),
                    Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x12, 0x10, 0x15))
                });
            }
            ReportAddShots.IsEnabled = reportShots.Count < MaxShots;
            ReportAddShots.Opacity = reportShots.Count < MaxShots ? 1 : 0.5;
        }

        /// <summary>At most 1920 px wide, JPEG; quality lowered until it is under 1.9 MB (server limit 2 MB).</summary>
        private static byte[] ShotForUpload(string file)
        {
            var source = new BitmapImage();
            source.BeginInit();
            source.CacheOption = BitmapCacheOption.OnLoad;
            source.UriSource = new Uri(file);
            source.EndInit();
            BitmapSource bitmap = source;
            if (source.PixelWidth > 1920)
            {
                double scale = 1920.0 / source.PixelWidth;
                bitmap = new TransformedBitmap(source, new ScaleTransform(scale, scale));
            }
            bitmap.Freeze();
            foreach (int quality in new[] { 85, 70, 55 })
            {
                var encoder = new JpegBitmapEncoder { QualityLevel = quality };
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var ms = new MemoryStream())
                {
                    encoder.Save(ms);
                    if (ms.Length < 1900 * 1024)
                        return ms.ToArray();
                }
            }
            return null;
        }

        // ---------------- the launcher log ----------------

        private string BuildLauncherLog()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string Hide(string text) => string.IsNullOrEmpty(home) || text == null ? text : text.Replace(home, "%USERPROFILE%");
            var sb = new StringBuilder();
            sb.AppendLine("Frostworn Launcher " + Assembly.GetExecutingAssembly().GetName().Version);
            sb.AppendLine("Time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture));
            sb.AppendLine("Windows: " + Environment.OSVersion.VersionString + (Environment.Is64BitOperatingSystem ? " 64-bit" : " 32-bit") + ", .NET " + Environment.Version);
            sb.AppendLine("Launcher folder: " + Hide(AppDomain.CurrentDomain.BaseDirectory));
            sb.AppendLine("Selected realm: " + S.SelectedRealm + ", active client: " + Hide(S.GamePath));
            foreach (var (name, path) in new[] { ("Standard", ClientPaths.Standard ?? S.StdGamePath), ("HD", ClientPaths.HD ?? S.HDGamePath) })
            {
                sb.AppendLine();
                sb.AppendLine(name + " client: " + (string.IsNullOrEmpty(path) ? "(not set)" : Hide(path)));
                if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
                    continue;
                try
                {
                    sb.AppendLine("  Wow.exe: " + (File.Exists(Path.Combine(path, "Wow.exe")) ? new FileInfo(Path.Combine(path, "Wow.exe")).Length + " bytes" : "missing"));
                    string data = Path.Combine(path, "Data");
                    if (Directory.Exists(data))
                        sb.AppendLine("  Data: " + string.Join(", ", Directory.GetFiles(data, "*.mpq", SearchOption.AllDirectories)
                            .Select(f => f.Substring(data.Length + 1) + " " + new FileInfo(f).Length / (1024 * 1024) + " MB")));
                    var cfg = WtfConfig.Read(path);
                    foreach (string key in new[] { "realmList", "realmName", "locale", "gxApi", "gxResolution", "gxWindow", "hwDetect" })
                        if (cfg.TryGetValue(key, out string v))
                            sb.AppendLine("  " + key + " = " + v);
                    sb.AppendLine("  Free space: " + new DriveInfo(Path.GetPathRoot(path)).AvailableFreeSpace / (1024 * 1024) + " MB");
                    sb.AppendLine("  Game running: " + WtfConfig.IsGameRunning(path));
                }
                catch (Exception ex)
                {
                    sb.AppendLine("  (could not read: " + ex.Message + ")");
                }
            }
            sb.AppendLine();
            sb.AppendLine("Launcher status: " + StatusHolder.Text + " | " + TipHolder.Text);
            try
            {
                string crash = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log");
                if (File.Exists(crash))
                {
                    string text = File.ReadAllText(crash);
                    sb.AppendLine();
                    sb.AppendLine("crash.log (last part):");
                    sb.AppendLine(Hide(text.Length > 48000 ? text.Substring(text.Length - 48000) : text));
                }
            }
            catch
            {
            }
            return sb.ToString();
        }

        // ---------------- sending ----------------

        private void ReportCancel_Click(object sender, RoutedEventArgs e)
        {
            ClearReportForm();
            ShowPage("Home");
        }

        private void ClearReportForm()
        {
            ReportTitle.Text = "";
            ReportText.Text = "";
            reportShots.Clear();
            ShowReportShots();
            ReportNote.Visibility = Visibility.Collapsed;
        }

        private void SayReport(string text, string brush)
        {
            ReportNote.Text = text;
            ReportNote.Foreground = (Brush)FindResource(brush);
            ReportNote.Visibility = Visibility.Visible;
        }

        private async void ReportSend_Click(object sender, RoutedEventArgs e)
        {
            if (reportBusy)
                return;
            string character = ReportCharacter.Text.Trim();
            string title = ReportTitle.Text.Trim();
            string text = ReportText.Text.Trim();
            if (character.Length > 0 && (character.Length < 2 || !character.All(char.IsLetter)))
            {
                SayReport("The character name can only have letters (2 to 12).", "Fw.Red");
                return;
            }
            if (title.Length < 4)
            {
                SayReport("Please write a short title (at least 4 characters).", "Fw.Red");
                return;
            }
            if (text.Length < 10)
            {
                SayReport("Please tell us a bit more about what happened (at least 10 characters).", "Fw.Red");
                return;
            }

            reportBusy = true;
            ReportSend.IsEnabled = false;
            SayReport("Sending...", "Fw.TextSoft");
            string category = reportCategory, realm = reportRealm;
            string log = ReportAttachLog.IsChecked == true ? BuildLauncherLog() : null;
            string client = ClientPaths.HD != null && ClientPaths.Same(S.GamePath, ClientPaths.HD) ? "HD" : "Standard";
            string version = Assembly.GetExecutingAssembly().GetName().Version.ToString();
            var shots = reportShots.ToList();

            (int status, string code) result = await Task.Run(async () =>
            {
                try
                {
                    using (var form = new MultipartFormDataContent())
                    using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) })
                    {
                        http.DefaultRequestHeaders.UserAgent.ParseAdd("FrostwornLauncher");
                        form.Add(new StringContent(category), "category");
                        form.Add(new StringContent(realm), "realm");
                        form.Add(new StringContent(character), "character");
                        form.Add(new StringContent(title), "title");
                        form.Add(new StringContent(text), "text");
                        form.Add(new StringContent(version), "version");
                        form.Add(new StringContent(client), "client");
                        int n = 0;
                        foreach (string shot in shots)
                        {
                            byte[] jpeg = null;
                            try { jpeg = ShotForUpload(shot); } catch { }
                            if (jpeg == null)
                                continue;
                            var part = new ByteArrayContent(jpeg);
                            part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
                            form.Add(part, "shot" + (++n), "shot" + n + ".jpg");
                        }
                        if (log != null)
                        {
                            byte[] bytes = Encoding.UTF8.GetBytes(log.Length > 200000 ? log.Substring(log.Length - 200000) : log);
                            var part = new ByteArrayContent(bytes);
                            part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");
                            form.Add(part, "log", "launcher.log");
                        }
                        HttpResponseMessage response = await http.PostAsync(ReportUrl, form).ConfigureAwait(false);
                        string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        string code = null;
                        try { code = (string)JObject.Parse(body)["code"]; } catch { }
                        return ((int)response.StatusCode, code);
                    }
                }
                catch
                {
                    return (0, (string)null);
                }
            });

            reportBusy = false;
            ReportSend.IsEnabled = true;
            if (result.status == 200 && result.code != null)
            {
                JObject store = ReportStore();
                store["character"] = character;
                var list = store["reports"] as JArray ?? new JArray();
                list.Insert(0, new JObject
                {
                    ["code"] = result.code,
                    ["title"] = title,
                    ["date"] = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["status"] = "received",
                    ["reply"] = ""
                });
                while (list.Count > 30)
                    list.RemoveAt(list.Count - 1);
                store["reports"] = list;
                SaveReportStore(store);
                ClearReportForm();
                SayReport($"Thank you! Your report #{result.code} was sent. The team's answer will appear on the right.", "Fw.Green");
                ShowMyReports();
            }
            else if (result.status == 429)
                SayReport("You have sent a lot of reports today. Please try again later.", "Fw.Red");
            else if (result.status == 413 || result.status == 415)
                SayReport("A screenshot could not be sent (too large or not a picture). Remove it and try again.", "Fw.Red");
            else if (result.status == 400)
                SayReport("Please check the fields and try again.", "Fw.Red");
            else
                SayReport("The report could not be sent. Check your internet connection and try again, or tell us on Discord.", "Fw.Red");
        }

        // ---------------- your reports ----------------

        private static JObject ReportStore()
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(S.BugReports))
                    return JObject.Parse(S.BugReports);
            }
            catch
            {
            }
            return new JObject { ["character"] = "", ["reports"] = new JArray() };
        }

        private static void SaveReportStore(JObject store)
        {
            S.BugReports = store.ToString(Newtonsoft.Json.Formatting.None);
            S.Save();
        }

        private void ShowMyReports()
        {
            ReportMine.Children.Clear();
            var reports = (ReportStore()["reports"] as JArray)?.OfType<JObject>().ToList() ?? new List<JObject>();
            if (reports.Count == 0)
            {
                ReportMine.Children.Add(new TextBlock
                {
                    Text = "Reports you send from here appear in this list, with the team's answer.",
                    FontSize = 13,
                    Foreground = (Brush)FindResource("Fw.TextDim"),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }
            foreach (JObject r in reports)
            {
                string status = ((string)r["status"] ?? "received").ToUpperInvariant();
                status = status == "RECEIVED" ? "OPEN" : status == "FIXED" ? "RESOLVED" : status;
                bool fresh = (bool?)r["new"] == true;
                Brush color = status == "RESOLVED" ? (Brush)FindResource("Fw.Green")
                    : status == "ANSWERED" || status == "IN PROGRESS" ? (Brush)FindResource("Fw.Gold")
                    : status == "CLOSED" ? (Brush)FindResource("Fw.TextDim")
                    : new SolidColorBrush(Color.FromRgb(0x7F, 0xB3, 0xE6));
                DateTime.TryParse((string)r["date"], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date);
                var top = new DockPanel();
                var badge = new TextBlock { Text = status, FontFamily = (FontFamily)FindResource("FwMono"), FontSize = 11, Foreground = color };
                DockPanel.SetDock(badge, Dock.Right);
                top.Children.Add(badge);
                top.Children.Add(new TextBlock
                {
                    Text = "#" + (string)r["code"] + " · " + (date == DateTime.MinValue ? "" : date.ToString("dd MMM", CultureInfo.InvariantCulture).ToUpperInvariant()),
                    FontFamily = (FontFamily)FindResource("FwMono"),
                    FontSize = 11,
                    Foreground = (Brush)FindResource("Fw.TextDim")
                });
                var content = new StackPanel();
                content.Children.Add(top);
                content.Children.Add(new TextBlock { Text = (string)r["title"], FontSize = 14, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
                string reply = (string)r["reply"];
                if (!string.IsNullOrWhiteSpace(reply))
                    content.Children.Add(new TextBlock { Text = "Team: " + reply, FontSize = 13, Foreground = (Brush)FindResource("Fw.TextSoft"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
                ReportMine.Children.Add(new Border
                {
                    Child = content,
                    Padding = new Thickness(14, 12, 14, 12),
                    Margin = new Thickness(0, 0, 0, 10),
                    CornerRadius = new CornerRadius(8),
                    BorderBrush = fresh ? (Brush)FindResource("Fw.Gold") : (Brush)FindResource("Fw.IceBorder"),
                    BorderThickness = new Thickness(1),
                    Background = new SolidColorBrush(Color.FromArgb(0xBD, 0x17, 0x15, 0x1B))
                });
            }
            ShowReportsChecked();
        }

        private async Task RefreshMyReportsAsync()
        {
            JObject store = ReportStore();
            var reports = (store["reports"] as JArray)?.OfType<JObject>().ToList() ?? new List<JObject>();
            if (reports.Count == 0)
                return;
            string codes = string.Join(",", reports.Select(r => (string)r["code"]).Where(c => !string.IsNullOrEmpty(c)));
            JObject answer = await Task.Run(async () =>
            {
                try
                {
                    using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) })
                    {
                        http.DefaultRequestHeaders.UserAgent.ParseAdd("FrostwornLauncher");
                        string body = await http.GetStringAsync(ReportUrl + "?status=" + WebUtility.UrlEncode(codes)).ConfigureAwait(false);
                        return JObject.Parse(body)["reports"] as JObject;
                    }
                }
                catch
                {
                    return null;
                }
            });
            if (answer == null)
            {
                ShowReportsChecked();
                return;
            }
            reportsChecked = DateTime.Now;
            bool changed = false, seen = currentPage == "ReportBug";
            foreach (JObject r in reports)
            {
                if (seen && r["new"] != null)
                {
                    r.Remove("new");   // highlighted once on screen: no longer new
                    changed = true;
                }
                if (answer[(string)r["code"]] is JObject now)
                {
                    foreach (string key in new[] { "status", "reply" })
                    {
                        if ((string)now[key] != null && (string)r[key] != (string)now[key])
                        {
                            r[key] = (string)now[key];
                            r["new"] = true;
                            changed = true;
                        }
                    }
                }
            }
            if (changed)
            {
                SaveReportStore(store);
                if (!seen && reports.Any(r => (bool?)r["new"] == true))
                    ReportBugBadge.Visibility = Visibility.Visible;
            }
            ShowMyReports();
        }
    }
}
