using Newtonsoft.Json.Linq;
using Oracle_Lite.Library;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Oracle_Lite
{
    /// <summary>
    /// Launcher 2.0 phase 7: the News screen (real posts from frostworn.com, the newest one featured
    /// with its picture) and the Patch Notes screen (vision_lite/patchnotes.json when the team puts it
    /// on the server - new notes then need no new launcher - otherwise the copy built into the launcher).
    /// </summary>
    public partial class Launcher
    {
        private const string PatchNotesUrl = "https://frostworn.com/vision_lite/patchnotes.json";
        private bool newsShown;
        private JObject patchNotes;
        private string patchTab = "server";
        private int patchSelected;

        // ---------------- News ----------------

        private async void OpenNews()
        {
            if (newsShown)
                return;
            List<SiteNews.Post> posts = await SiteNews.LatestAsync();
            bool any = posts.Count > 0;
            NewsBody.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            NewsEmpty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            if (!any)
                return;
            newsShown = true;

            SiteNews.Post top = posts[0];
            NewsFeaturedMeta.Text = NewsDate(top);
            NewsFeaturedTitle.Text = top.Title;
            NewsFeaturedText.Text = top.Excerpt;
            NewsFeaturedLink.Tag = top.Link;
            // a post without a featured image gets the Icecrown artwork instead of an empty box
            NewsFeaturedImage.Source = null;
            {
                try
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.UriSource = top.Image != null ? new Uri(top.Image) : new Uri("pack://application:,,,/FrostwornLauncher;component/Resources/frostworn/bg_icecrown.jpg");
                    image.DecodePixelWidth = 1120;
                    image.EndInit();
                    NewsFeaturedImage.Source = image;   // downloads in the background
                }
                catch
                {
                }
            }

            NewsList.Children.Clear();
            foreach (SiteNews.Post post in posts.Skip(1))
            {
                var content = new StackPanel();
                content.Children.Add(new TextBlock { Text = NewsDate(post), FontFamily = (FontFamily)FindResource("FwMono"), FontSize = 11, Foreground = (Brush)FindResource("Fw.TextDim") });
                content.Children.Add(new TextBlock { Text = post.Title, FontSize = 16, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
                content.Children.Add(new TextBlock { Text = post.Excerpt, FontSize = 13, Foreground = (Brush)FindResource("Fw.TextSoft"), TextWrapping = TextWrapping.Wrap, MaxHeight = 58, TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(0, 6, 0, 0) });
                var card = new Button
                {
                    Style = (Style)FindResource("FwNewsCard"),
                    Content = content,
                    Tag = post.Link,
                    Margin = new Thickness(0, 0, 0, 10),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                card.Click += NewsLink_Click;
                NewsList.Children.Add(card);
            }
        }

        private static string NewsDate(SiteNews.Post post) =>
            post.Date == DateTime.MinValue ? "NEWS" : post.Date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture).ToUpperInvariant() + " · NEWS";

        private void NewsLink_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is string url && Uri.TryCreate(url, UriKind.Absolute, out Uri uri)
                && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            {
                try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
            }
        }

        // ---------------- Patch Notes ----------------

        private async void OpenPatchNotes()
        {
            if (patchNotes == null)
            {
                patchNotes = await Task.Run(() => LoadPatchNotes());
            }
            ShowPatchNotes();
        }

        private static JObject LoadPatchNotes() => LoadPatchNotes(true);

        /// <param name="builtInFallback">false: only the file on the server (null without it).</param>
        private static JObject LoadPatchNotes(bool builtInFallback)
        {
            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("FrostwornLauncher");
                    HttpResponseMessage response = http.GetAsync(PatchNotesUrl).Result;
                    if (response.IsSuccessStatusCode)
                    {
                        JObject online = JObject.Parse(response.Content.ReadAsStringAsync().Result);
                        if (online["server"] is JArray)
                            return online;
                    }
                }
            }
            catch
            {
            }
            if (!builtInFallback)
                return null;
            // No file on the server (yet) or no internet: the notes built into this launcher.
            try
            {
                var info = Application.GetResourceStream(new Uri("pack://application:,,,/FrostwornLauncher;component/Resources/frostworn/patchnotes.json"));
                using (var reader = new System.IO.StreamReader(info.Stream))
                    return JObject.Parse(reader.ReadToEnd());
            }
            catch
            {
                return null;
            }
        }

        private void PatchTab_Checked(object sender, RoutedEventArgs e)
        {
            if (PatchList == null)
                return;
            patchTab = (string)((FrameworkElement)sender).Tag;
            patchSelected = 0;
            ShowPatchNotes();
        }

        private void ShowPatchNotes()
        {
            PatchList.Children.Clear();
            PatchNotesList.Children.Clear();
            var entries = (patchNotes?[patchTab] as JArray)?.OfType<JObject>().ToList() ?? new List<JObject>();
            if (entries.Count == 0)
            {
                PatchMeta.Text = "";
                PatchTitle.Text = "No patch notes yet";
                PatchIntro.Text = patchNotes == null
                    ? "Patch notes could not be loaded. Check your internet connection and open this screen again."
                    : "Nothing here yet.";
                return;
            }
            patchSelected = Math.Max(0, Math.Min(patchSelected, entries.Count - 1));

            for (int i = 0; i < entries.Count; i++)
            {
                JObject entry = entries[i];
                int index = i;
                var content = new StackPanel();
                content.Children.Add(new TextBlock { Text = (string)entry["title"], FontSize = 15, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
                content.Children.Add(new TextBlock { Text = PatchDate(entry), FontFamily = (FontFamily)FindResource("FwMono"), FontSize = 11, Foreground = (Brush)FindResource("Fw.TextDim"), Margin = new Thickness(0, 3, 0, 0) });
                var tab = new RadioButton
                {
                    Style = (Style)FindResource("FwSideTab"),
                    GroupName = "PatchEntry",
                    Content = content,
                    IsChecked = i == patchSelected,
                    Foreground = Brushes.White
                };
                tab.Checked += (s, e) => { patchSelected = index; ShowPatchEntry(entries[index]); };
                PatchList.Children.Add(tab);
            }
            ShowPatchEntry(entries[patchSelected]);
        }

        private static string PatchDate(JObject entry) =>
            DateTime.TryParse((string)entry["date"], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d)
                ? d.ToString("dd MMM yyyy", CultureInfo.InvariantCulture).ToUpperInvariant()
                : (string)entry["date"] ?? "";

        private void ShowPatchEntry(JObject entry)
        {
            PatchMeta.Text = ((string)entry["realm"] ?? "").ToUpperInvariant() + " · " + PatchDate(entry);
            PatchTitle.Text = (string)entry["title"];
            PatchIntro.Text = (string)entry["intro"] ?? "";
            PatchNotesList.Children.Clear();
            foreach (JObject note in (entry["notes"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            {
                string tag = ((string)note["tag"] ?? "").ToUpperInvariant();
                Brush color = tag == "FIX" ? new SolidColorBrush(Color.FromRgb(0x7F, 0xB3, 0xE6))
                    : tag == "NEW" ? (Brush)FindResource("Fw.Green")
                    : (Brush)FindResource("Fw.Gold");
                var row = new DockPanel();
                var badge = new Border
                {
                    BorderBrush = color,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(0, 2, 12, 0),
                    MinWidth = 74,
                    VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = tag, FontFamily = (FontFamily)FindResource("FwMono"), FontSize = 11, Foreground = color, HorizontalAlignment = HorizontalAlignment.Center }
                };
                DockPanel.SetDock(badge, Dock.Left);
                row.Children.Add(badge);
                row.Children.Add(new TextBlock { Text = (string)note["text"], FontSize = 15, TextWrapping = TextWrapping.Wrap });
                PatchNotesList.Children.Add(new Border
                {
                    Margin = new Thickness(0, 0, 0, 10),
                    Padding = new Thickness(14, 12, 14, 12),
                    CornerRadius = new CornerRadius(8),
                    BorderBrush = (Brush)FindResource("Fw.IceBorder"),
                    BorderThickness = new Thickness(1),
                    Background = new SolidColorBrush(Color.FromArgb(0xBD, 0x17, 0x15, 0x1B)),
                    Child = row
                });
            }
        }
    }
}
