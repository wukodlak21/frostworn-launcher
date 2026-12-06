using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Oracle_Lite.Controls
{
    /// <summary>
    /// Launcher 2.0: one game client row on Home (status, progress bar, Choose folder,
    /// Download, Repair, PLAY). It only shows what the launcher tells it (Show) and
    /// raises the button events; all the work stays in Launcher.xaml.cs.
    /// </summary>
    public partial class ClientRow : UserControl
    {
        public event EventHandler ChooseClicked;
        public event EventHandler DownloadClicked;
        public event EventHandler RepairClicked;
        public event EventHandler PlayClicked;

        public static readonly Brush ReadyBar = Frozen(0x21, 0xA6, 0x42);
        public static readonly Brush WorkBar = Frozen(0xD9, 0xA4, 0x41);
        public static readonly Brush StartBar = Frozen(0x7F, 0xB3, 0xE6);
        public static readonly Brush ReadyText = Frozen(0x21, 0xA8, 0x43);
        public static readonly Brush DimText = Frozen(0xA9, 0xA7, 0xAE);
        public static readonly Brush WarnText = Frozen(0xE0, 0x48, 0x3E);
        private static readonly Brush ChooseText = Frozen(0xC9, 0xD6, 0xE8);
        private static readonly Brush ChooseLine = Frozen(0x4A, 0x5A, 0x75);

        public ClientRow()
        {
            InitializeComponent();
        }

        public string Title { set => TitleText.Text = value; }
        public string Subtitle { set => SubText.Text = value; }

        /// <summary>Everything the row shows, in one call (called a few times per second).</summary>
        public void Show(RowState s)
        {
            SetText(StatusText, s.Status);
            StatusText.Foreground = s.StatusBrush ?? Brushes.White;
            SetText(DetailText, s.Detail);
            DetailText.ToolTip = string.IsNullOrEmpty(s.Detail) ? null : s.Detail;

            double scale = Math.Max(0, Math.Min(100, s.Percent)) / 100.0;
            if (Math.Abs(BarScale.ScaleX - scale) > 0.0001)
                BarScale.ScaleX = scale;
            BarFill.Background = s.BarBrush ?? ReadyBar;

            // colours are set here (not only by the style) because they change with the state;
            // a local value would hide the style's "disabled" look, so disabled is handled here too
            Brush faint = (Brush)FindResource("Fw.TextFaint");

            ChooseButton.Visibility = s.ShowChoose ? Visibility.Visible : Visibility.Collapsed;
            ChooseButton.IsEnabled = s.ChooseEnabled;
            ChooseButton.Foreground = s.ChooseEnabled ? ChooseText : faint;
            ChooseButton.BorderBrush = s.ChooseEnabled ? ChooseLine : (Brush)FindResource("Fw.Line");

            SetText(DownloadButton, s.DownloadLabel);
            DownloadButton.IsEnabled = s.DownloadEnabled;
            bool highlight = s.DownloadEnabled && s.DownloadHighlight;
            DownloadButton.BorderBrush = highlight ? (Brush)FindResource("Fw.Gold") : (Brush)FindResource("Fw.Line");
            DownloadButton.Foreground = !s.DownloadEnabled ? faint : highlight ? (Brush)FindResource("Fw.Gold") : (Brush)FindResource("Fw.TextSoft");

            RepairButton.IsEnabled = s.RepairEnabled;

            SetText(PlayButton, s.PlayLabel ?? "PLAY");
            PlayButton.IsEnabled = s.PlayEnabled;
            PlayButton.ToolTip = s.PlayTip;
        }

        private static void SetText(TextBlock t, string text)
        {
            text = text ?? "";
            if (t.Text != text) t.Text = text;
        }

        private static void SetText(ContentControl c, string text)
        {
            text = text ?? "";
            if (!(c.Content is string cur) || cur != text) c.Content = text;
        }

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private void Choose_Click(object sender, RoutedEventArgs e) => ChooseClicked?.Invoke(this, EventArgs.Empty);
        private void Download_Click(object sender, RoutedEventArgs e) => DownloadClicked?.Invoke(this, EventArgs.Empty);
        private void Repair_Click(object sender, RoutedEventArgs e) => RepairClicked?.Invoke(this, EventArgs.Empty);
        private void Play_Click(object sender, RoutedEventArgs e) => PlayClicked?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>What one client row shows.</summary>
    public class RowState
    {
        public string Status;
        public Brush StatusBrush;
        public string Detail;
        public double Percent;
        public Brush BarBrush;
        public bool ShowChoose;
        public bool ChooseEnabled = true;
        public string DownloadLabel = "Download";
        public bool DownloadEnabled;
        public bool DownloadHighlight;
        public bool RepairEnabled;
        public string PlayLabel = "PLAY";
        public bool PlayEnabled;
        public string PlayTip;
    }
}
