using Oracle_Lite.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Oracle_Lite.Dialogs
{
    /// <summary>
    /// Launcher 2.0 phase 3: choose a folder without leaving the launcher.
    /// Pick() opens it and returns the chosen folder, or null on Cancel.
    /// With requireWow the folder must contain Wow.exe (game folder);
    /// without it any existing folder can be chosen (where to install).
    /// </summary>
    public partial class Folder_Picker : UserControl
    {
        private const int MaxItems = 300;

        private TaskCompletionSource<string> result;
        private bool requireWow;
        private bool triedSelect;
        private bool navigating;

        private static readonly Brush Gold = Frozen(0xD9, 0xA4, 0x41);
        private static readonly Brush Green = Frozen(0x21, 0xA8, 0x43);
        private static readonly Brush Dim = Frozen(0xA9, 0xA7, 0xAE);
        private static readonly Brush Soft = Frozen(0xC9, 0xC7, 0xCE);
        private static readonly Brush Warn = Frozen(0xFF, 0x8A, 0x80);

        public Folder_Picker()
        {
            InitializeComponent();
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { Finish(null); e.Handled = true; }
            };
        }

        public bool IsOpen => result != null;

        public Task<string> Pick(string title, string hint, string startPath, bool mustHaveWow)
        {
            result?.TrySetResult(null);
            result = new TaskCompletionSource<string>();
            requireWow = mustHaveWow;
            triedSelect = false;

            TitleText.Text = title;
            HintText.Text = hint;
            SelectButton.Content = "Select folder";
            WarnText.Text = "";

            BuildDrives();
            string start = NearestExisting(startPath) ?? NearestExisting(@"C:\");
            if (start != null)
                NavigateTo(start);

            Visibility = Visibility.Visible;
            Animations.FadeIn(this, 150);
            Keyboard.Focus(Tree);
            return result.Task;
        }

        private void Finish(string path)
        {
            if (result == null)
                return;
            var r = result;
            result = null;
            Visibility = Visibility.Collapsed;
            Tree.Items.Clear();
            Items.Items.Clear();
            r.TrySetResult(path);
        }

        // ---------------- tree ----------------

        private void BuildDrives()
        {
            Tree.Items.Clear();
            DriveInfo[] drives;
            try { drives = DriveInfo.GetDrives(); }
            catch { drives = new DriveInfo[0]; }

            foreach (DriveInfo drive in drives)
            {
                try
                {
                    if (!drive.IsReady || drive.DriveType == DriveType.CDRom)
                        continue;
                    string letter = drive.Name.TrimEnd('\\');
                    string label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                        ? (drive.DriveType == DriveType.Removable ? "USB drive" : drive.DriveType == DriveType.Network ? "Network drive" : "Local Disk")
                        : drive.VolumeLabel;
                    Tree.Items.Add(MakeNode(drive.RootDirectory.FullName, $"{label} ({letter})", true));
                }
                catch
                {
                    // a drive that disappears or refuses access is simply not listed
                }
            }
        }

        private TreeViewItem MakeNode(string path, string name, bool isDrive)
        {
            var header = new StackPanel { Orientation = Orientation.Horizontal };
            header.Children.Add(isDrive
                ? new Rectangle { Width = 16, Height = 10, RadiusX = 2, RadiusY = 2, Stroke = Dim, StrokeThickness = 1, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }
                : new Rectangle { Width = 14, Height = 11, RadiusX = 2, RadiusY = 2, Fill = Gold, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            header.Children.Add(new TextBlock { Text = name, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 250 });
            if (HasWow(path))
                header.Children.Add(new TextBlock { Text = "Wow.exe", FontFamily = (FontFamily)FindResource("FwMono"), FontSize = 10, Foreground = Green, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });

            var node = new TreeViewItem { Header = header, Tag = path };
            if (HasSubfolders(path))
                node.Items.Add(new TreeViewItem { Tag = null, Header = "…" });   // placeholder, loaded on expand
            node.Expanded += Node_Expanded;
            return node;
        }

        private void Node_Expanded(object sender, RoutedEventArgs e)
        {
            if (sender is TreeViewItem node && ReferenceEquals(e.OriginalSource, node))
                LoadChildren(node);
        }

        private void LoadChildren(TreeViewItem node)
        {
            if (node.Items.Count != 1 || !(node.Items[0] is TreeViewItem first) || first.Tag != null)
                return;   // already loaded
            node.Items.Clear();
            foreach (string dir in SubfoldersOf((string)node.Tag))
                node.Items.Add(MakeNode(dir, System.IO.Path.GetFileName(dir), false));
        }

        private void NavigateTo(string path)
        {
            path = NearestExisting(path);
            if (path == null)
                return;

            navigating = true;
            try
            {
                string root = System.IO.Path.GetPathRoot(path);
                TreeViewItem node = Tree.Items.OfType<TreeViewItem>()
                    .FirstOrDefault(n => string.Equals((string)n.Tag, root, StringComparison.OrdinalIgnoreCase));
                if (node == null)
                {
                    ShowFolder(path);
                    return;
                }

                string rest = path.Substring(root.Length).Trim('\\');
                foreach (string part in rest.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    LoadChildren(node);
                    node.IsExpanded = true;
                    TreeViewItem child = node.Items.OfType<TreeViewItem>()
                        .FirstOrDefault(n => string.Equals(System.IO.Path.GetFileName(((string)n.Tag ?? "").TrimEnd('\\')), part, StringComparison.OrdinalIgnoreCase));
                    if (child == null)
                        break;   // hidden / system folder that is not listed: stop at its parent in the tree
                    node = child;
                }
                node.IsSelected = true;
                node.BringIntoView();
                ShowFolder(path);
            }
            finally
            {
                navigating = false;
            }
        }

        private void Tree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (navigating)
                return;
            if (Tree.SelectedItem is TreeViewItem node && node.Tag is string path)
            {
                LoadChildren(node);
                node.IsExpanded = true;
                ShowFolder(path);
            }
        }

        // ---------------- right side ----------------

        private void ShowFolder(string path)
        {
            PathBox.Text = path;
            triedSelect = false;
            Items.Items.Clear();

            foreach (string dir in SubfoldersOf(path))
                Items.Items.Add(MakeItem(System.IO.Path.GetFileName(dir), dir, true));

            int shown = Items.Items.Count;
            try
            {
                foreach (string file in Directory.EnumerateFiles(path).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    if (shown++ >= MaxItems)
                        break;
                    Items.Items.Add(MakeItem(System.IO.Path.GetFileName(file), file, false));
                }
            }
            catch
            {
            }

            EmptyText.Visibility = Items.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateWarn();
        }

        private ListBoxItem MakeItem(string name, string fullPath, bool isFolder)
        {
            bool isGame = !isFolder && name.Equals("Wow.exe", StringComparison.OrdinalIgnoreCase);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 4, 4, 4) };
            row.Children.Add(isFolder
                ? new Rectangle { Width = 14, Height = 11, RadiusX = 2, RadiusY = 2, Fill = Gold, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }
                : new Rectangle { Width = 11, Height = 14, RadiusX = 2, RadiusY = 2, Stroke = Dim, StrokeThickness = 1, Margin = new Thickness(1, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = name, FontSize = 14, Foreground = isGame ? Green : isFolder ? Brushes.White : Soft, VerticalAlignment = VerticalAlignment.Center });
            if (isGame)
                row.Children.Add(new TextBlock { Text = "Game", FontFamily = (FontFamily)FindResource("FwMono"), FontSize = 11, Foreground = Green, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            return new ListBoxItem { Content = row, Tag = isFolder ? fullPath : null, Foreground = Brushes.White, Cursor = isFolder ? Cursors.Hand : Cursors.Arrow };
        }

        private void Items_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (Items.SelectedItem is ListBoxItem item && item.Tag is string folder)
                NavigateTo(folder);
        }

        private void PathBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                GoToTypedPath();
                e.Handled = true;
            }
        }

        private void PathBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (IsOpen)
                GoToTypedPath();
        }

        private void GoToTypedPath()
        {
            string typed = (PathBox.Text ?? "").Trim().Trim('"');
            if (typed.Length > 0 && SafeDirExists(typed) && !SamePath(typed, CurrentTreePath()))
                NavigateTo(typed);
            else
                UpdateWarn();
        }

        private string CurrentTreePath() => (Tree.SelectedItem as TreeViewItem)?.Tag as string;

        private void UpdateWarn()
        {
            string path = (PathBox.Text ?? "").Trim().Trim('"');
            if (requireWow)
            {
                if (HasWow(path))
                {
                    WarnText.Text = "Wow.exe found in this folder.";
                    WarnText.Foreground = Green;
                }
                else if (triedSelect)
                {
                    WarnText.Text = "No Wow.exe in this folder. Pick the folder where the game is installed.";
                    WarnText.Foreground = Warn;
                }
                else
                {
                    WarnText.Text = "";
                }
            }
            else
            {
                if (triedSelect && !SafeDirExists(path))
                {
                    WarnText.Text = "This folder does not exist.";
                    WarnText.Foreground = Warn;
                }
                else
                {
                    WarnText.Text = SafeDirExists(path) ? FreeSpaceText(path) : "";
                    WarnText.Foreground = Dim;
                }
            }
        }

        private void Select_Click(object sender, RoutedEventArgs e)
        {
            string path = (PathBox.Text ?? "").Trim().Trim('"');
            bool ok = requireWow ? HasWow(path) : SafeDirExists(path);
            if (!ok)
            {
                triedSelect = true;
                UpdateWarn();
                return;
            }
            string full = System.IO.Path.GetFullPath(path);
            if (full.Length > 3)   // keep "D:\" for a drive root, drop the trailing "\" of a folder
                full = full.TrimEnd('\\');
            Finish(full);
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => Finish(null);

        // ---------------- helpers ----------------

        private static IEnumerable<string> SubfoldersOf(string path)
        {
            var list = new List<string>();
            try
            {
                foreach (string dir in Directory.EnumerateDirectories(path))
                {
                    try
                    {
                        var attr = File.GetAttributes(dir);
                        if ((attr & FileAttributes.Hidden) != 0 || (attr & FileAttributes.System) != 0)
                            continue;
                    }
                    catch
                    {
                        continue;
                    }
                    list.Add(dir);
                }
            }
            catch
            {
                // no access - shown as empty
            }
            return list.OrderBy(d => d, StringComparer.OrdinalIgnoreCase);
        }

        private static bool HasSubfolders(string path)
        {
            try { return Directory.EnumerateDirectories(path).Any(); }
            catch { return false; }
        }

        private static bool HasWow(string path)
        {
            try { return !string.IsNullOrWhiteSpace(path) && File.Exists(System.IO.Path.Combine(path, "Wow.exe")); }
            catch { return false; }
        }

        private static bool SafeDirExists(string path)
        {
            try { return !string.IsNullOrWhiteSpace(path) && Directory.Exists(path); }
            catch { return false; }
        }

        private static bool SamePath(string a, string b) =>
            a != null && b != null && string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        private static string NearestExisting(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                    return null;
                string p = System.IO.Path.GetFullPath(path.Trim().Trim('"'));
                while (!string.IsNullOrEmpty(p) && !Directory.Exists(p))
                    p = System.IO.Path.GetDirectoryName(p);
                return string.IsNullOrEmpty(p) ? null : p;
            }
            catch
            {
                return null;
            }
        }

        public static string FreeSpaceText(string path)
        {
            try
            {
                var drive = new DriveInfo(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(path)));
                return "Free space: " + Extensions.SizeSuffix(drive.AvailableFreeSpace, 1);
            }
            catch
            {
                return "";
            }
        }

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
