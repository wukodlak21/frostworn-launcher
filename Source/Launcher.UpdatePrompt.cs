using Newtonsoft.Json.Linq;
using Oracle_Lite.Library;
using System;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Oracle_Lite
{
    /// <summary>
    /// Launcher 2.0 phase 7c: "A new launcher is ready" (approved mockup: Update).
    /// Version current → new and the download size; WHAT'S NEW = the newest "launcher" entry of the patch notes on
    /// the server when its title names the new version (no section otherwise - never the notes of this old launcher);
    /// Full patch notes / Later (until the next start) / Restart and update (InstallLauncherUpdate).
    /// </summary>
    public partial class Launcher
    {
        private bool launcherUpdateLater;
        private Newton_Workloader.LauncherVersionResponse launcherUpdate;

        private async void ShowUpdateOverlay(Newton_Workloader.LauncherVersionResponse response)
        {
            if (UpdateOverlay.Visibility == Visibility.Visible)
                return;
            launcherUpdate = response;
            Version current = Assembly.GetExecutingAssembly().GetName().Version;
            UpdateVersion.Text = $"Version {current} → {response.Version}";
            UpdateNews.Children.Clear();
            UpdateNewsBox.Visibility = Visibility.Collapsed;
            UpdateProgressBox.Visibility = Visibility.Collapsed;
            UpdateStatus.Visibility = Visibility.Collapsed;
            UpdateNow.IsEnabled = UpdateLater.IsEnabled = true;
            UpdateOverlay.Visibility = Visibility.Visible;

            // size and what's new: best effort, the window works without them
            long? size = await Task.Run(() => DownloadSize(response.Url));
            if (size > 0)
                UpdateVersion.Text += $" · {size.Value / (1024.0 * 1024):0.#} MB";
            JObject notes = await Task.Run(() => LoadPatchNotes(false));   // only the server file knows the new version
            ShowUpdateNews(notes, response.Version);
        }

        private static long? DownloadSize(string url)
        {
            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("FrostwornLauncher");
                    var head = new HttpRequestMessage(HttpMethod.Head, url);
                    HttpResponseMessage r = http.SendAsync(head).Result;
                    return r.IsSuccessStatusCode ? r.Content.Headers.ContentLength : null;
                }
            }
            catch
            {
                return null;
            }
        }

        private void ShowUpdateNews(JObject notes, string newVersion)
        {
            JObject entry = (notes?["launcher"] as JArray)?.OfType<JObject>().FirstOrDefault();
            string[] parts = (newVersion ?? "").Split('.');
            string shortVersion = parts.Length >= 2 ? parts[0] + "." + parts[1] : newVersion;
            if (entry == null || string.IsNullOrEmpty(shortVersion) || !((string)entry["title"] ?? "").Contains(shortVersion))
                return;
            foreach (JObject note in (entry["notes"] as JArray)?.OfType<JObject>().Take(5) ?? Enumerable.Empty<JObject>())
            {
                string tag = ((string)note["tag"] ?? "").ToUpperInvariant();
                Brush color = tag == "FIX" ? new SolidColorBrush(Color.FromRgb(0x7F, 0xB3, 0xE6))
                    : tag == "NEW" ? (Brush)FindResource("Fw.Green") : (Brush)FindResource("Fw.Gold");
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                var badge = new Border
                {
                    BorderBrush = color,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(0, 1, 12, 0),
                    MinWidth = 74,
                    VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = tag, FontFamily = (FontFamily)FindResource("FwMono"), FontSize = 11, Foreground = color, HorizontalAlignment = HorizontalAlignment.Center }
                };
                DockPanel.SetDock(badge, Dock.Left);
                row.Children.Add(badge);
                row.Children.Add(new TextBlock { Text = (string)note["text"], FontSize = 14, TextWrapping = TextWrapping.Wrap });
                UpdateNews.Children.Add(row);
            }
            UpdateNewsBox.Visibility = UpdateNews.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateLater_Click(object sender, RoutedEventArgs e)
        {
            launcherUpdateLater = true;
            UpdateOverlay.Visibility = Visibility.Collapsed;
        }

        private void UpdateNotes_Click(object sender, RoutedEventArgs e)
        {
            launcherUpdateLater = true;
            UpdateOverlay.Visibility = Visibility.Collapsed;
            ShowPage("PatchNotes");
            PatchTabLauncher.IsChecked = true;
        }

        private async void UpdateNow_Click(object sender, RoutedEventArgs e)
        {
            if (launcherUpdate == null)
                return;
            if (AnyWork)
            {
                UpdateStatus.Text = "Please wait until the current download or check is finished, or stop it first.";
                UpdateStatus.Foreground = (Brush)FindResource("Fw.Red");
                UpdateStatus.Visibility = Visibility.Visible;
                return;
            }
            UpdateNow.IsEnabled = UpdateLater.IsEnabled = false;
            UpdateProgressBox.Visibility = Visibility.Visible;
            UpdateStatus.Foreground = (Brush)FindResource("Fw.TextDim");
            UpdateStatus.Text = "Downloading the new launcher…";
            UpdateStatus.Visibility = Visibility.Visible;
            await InstallLauncherUpdate(launcherUpdate);
        }

        private void ShowUpdateProgress(long done, long total)
        {
            if (total <= 0)
                return;
            double part = Math.Min(1, (double)done / total);
            UpdateProgress.Width = Math.Max(0, ((FrameworkElement)UpdateProgress.Parent).ActualWidth * part);
            UpdateStatus.Text = $"Downloading the new launcher… {part * 100:0}%";
        }

        private void UpdateFailed()
        {
            StatusHolder.Text = "";
            TipHolder.Text = "";
            if (UpdateOverlay.Visibility != Visibility.Visible)
                return;
            UpdateNow.IsEnabled = UpdateLater.IsEnabled = true;
            UpdateProgressBox.Visibility = Visibility.Collapsed;
            UpdateStatus.Text = "The update could not be downloaded. Check your internet connection and try again, or choose Later.";
            UpdateStatus.Foreground = (Brush)FindResource("Fw.Red");
            UpdateStatus.Visibility = Visibility.Visible;
        }
    }
}
