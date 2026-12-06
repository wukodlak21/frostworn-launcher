using Oracle_Lite.Library;
using System;
using System.Diagnostics;
using System.Reflection;
using System.Windows;

namespace Oracle_Lite
{
    /// <summary>Launcher 2.0 phase 7: the About screen (version, credits, links, check for updates).</summary>
    public partial class Launcher
    {
        private void OpenAbout()
        {
            Version v = Assembly.GetExecutingAssembly().GetName().Version;
            AboutVersion.Text = $"Version {v.Major}.{v.Minor}.{v.Build}.{v.Revision} · Released under the MIT License";
        }

        private void AboutLink_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is string url && Uri.TryCreate(url, UriKind.Absolute, out Uri uri)
                && uri.Scheme == Uri.UriSchemeHttps)
            {
                try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
            }
        }

        private async void AboutCheckUpdate_Click(object sender, RoutedEventArgs e)
        {
            AboutCheckUpdate.IsEnabled = false;
            AboutNote.Foreground = (System.Windows.Media.Brush)FindResource("Fw.TextSoft");
            AboutNote.Text = "Checking...";
            var response = await Api_Caller.LauncherVersionResponse();
            string current = Assembly.GetExecutingAssembly().GetName().Version.ToString();
            if (response == null)
            {
                AboutNote.Foreground = (System.Windows.Media.Brush)FindResource("Fw.Red");
                AboutNote.Text = "Could not reach the server. Check your internet connection and try again.";
            }
            else if (response.Version == current)
            {
                AboutNote.Foreground = (System.Windows.Media.Brush)FindResource("Fw.Green");
                AboutNote.Text = "You have the latest version.";
            }
            else
            {
                AboutNote.Foreground = (System.Windows.Media.Brush)FindResource("Fw.Gold");
                AboutNote.Text = $"Version {response.Version} is available. The launcher updates and starts again by itself.";
                await CheckForLauncherUpdate();
            }
            AboutCheckUpdate.IsEnabled = true;
        }
    }
}
