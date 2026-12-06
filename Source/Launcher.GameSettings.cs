using Newtonsoft.Json.Linq;
using Oracle_Lite.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Oracle_Lite
{
    /// <summary>
    /// Launcher 2.0 phase 4: Settings › Graphics / Display / Sound / Interface.
    /// Every row is built from Resources/frostworn/settings_spec.json (taken 1:1 from the approved
    /// mockup) and maps to one CVar in WTF\Config.wtf of the client chosen at the top
    /// (Standard or HD). Apply writes only the CVars that changed; nothing is written while
    /// the game runs from that folder (the game saves its own settings on exit).
    /// </summary>
    public partial class Launcher
    {
        private static readonly string[] GameSubs = { "Graphics", "Display", "Sound", "Interface" };

        private JObject gameSpec;
        private string gameSub = "Graphics";
        private bool gameHd;                                         // which client the page edits
        private readonly Dictionary<bool, Dictionary<string, string>> gameVals = new Dictionary<bool, Dictionary<string, string>>();
        private readonly Dictionary<bool, Dictionary<string, string>> gameSaved = new Dictionary<bool, Dictionary<string, string>>();
        private readonly Dictionary<bool, DateTime> gameFileTime = new Dictionary<bool, DateTime>();
        private readonly DispatcherTimer gameToastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        private string gameCapturing;                                // key row waiting for a key press
        private bool gameBuilding;
        private bool gameClientPicked;

        private static bool IsGameSub(string sub) => Array.IndexOf(GameSubs, sub) >= 0;

        private JObject GameSpec
        {
            get
            {
                if (gameSpec == null)
                {
                    var info = Application.GetResourceStream(new Uri("/FrostwornLauncher;component/Resources/frostworn/settings_spec.json", UriKind.Relative));
                    using (var reader = new StreamReader(info.Stream))
                        gameSpec = JObject.Parse(reader.ReadToEnd());
                }
                return gameSpec;
            }
        }

        private JObject PageSpec => (JObject)GameSpec[gameSub];

        private string GameClientPath => gameHd ? ClientPaths.HD : ClientPaths.Standard;

        /// <summary>Shows one of the four game pages (called from the Settings side menu).</summary>
        private void OpenGameSettings(string sub)
        {
            gameSub = sub;
            gameCapturing = null;
            if (!gameClientPicked)
            {
                // start on the client the player uses (the active one), Standard when both are missing
                gameHd = ClientPaths.HD != null && (ClientPaths.Standard == null || ClientPaths.Same(Properties.Settings.Default.GamePath, ClientPaths.HD));
                gameClientPicked = true;
            }
            gameBuilding = true;
            GameClientSd.IsChecked = !gameHd;
            GameClientHd.IsChecked = gameHd;
            gameBuilding = false;
            LoadGameValues(gameHd, false);
            BuildGamePage();
        }

        private void GameClient_Checked(object sender, RoutedEventArgs e)
        {
            if (gameBuilding || GameRows == null)
                return;
            gameHd = sender == GameClientHd;
            gameCapturing = null;
            LoadGameValues(gameHd, false);
            BuildGamePage();
        }

        /// <summary>Reads Config.wtf of a client again when it changed on disk and nothing is waiting to be saved.</summary>
        private void LoadGameValues(bool hd, bool force)
        {
            string path = hd ? ClientPaths.HD : ClientPaths.Standard;
            if (path == null)
            {
                gameVals.Remove(hd);
                gameSaved.Remove(hd);
                return;
            }
            DateTime stamp = File.Exists(WtfConfig.FileOf(path)) ? File.GetLastWriteTimeUtc(WtfConfig.FileOf(path)) : DateTime.MinValue;
            bool loaded = gameVals.ContainsKey(hd);
            if (!force && loaded && (CountChanges(hd, null) > 0 || (gameFileTime.TryGetValue(hd, out DateTime old) && old == stamp)))
                return;

            Dictionary<string, string> file = WtfConfig.Read(path);
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string sub in GameSubs)
            {
                foreach (var pair in (JObject)GameSpec[sub]["defaults"])
                {
                    string key = pair.Key;
                    values[key] = file.TryGetValue(key, out string v) ? v : (string)pair.Value;
                }
            }
            gameVals[hd] = values;
            gameSaved[hd] = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
            gameFileTime[hd] = stamp;
        }

        /// <summary>Settings page opened again (e.g. after playing): pick up what the game saved.</summary>
        private void RefreshGamePageIfShown()
        {
            if (SetGame.Visibility != Visibility.Visible)
                return;
            LoadGameValues(gameHd, false);
            BuildGamePage();
        }

        // ---------------- building the page ----------------

        private void BuildGamePage()
        {
            JObject page = PageSpec;
            GameTitle.Text = (string)page["title"];
            GameDesc.Text = (string)page["desc"];
            GameRows.Children.Clear();
            GamePresetGrid.Children.Clear();

            string path = GameClientPath;
            bool hasClient = path != null && gameVals.ContainsKey(gameHd);
            GamePresets.Visibility = hasClient && page["presets"] != null ? Visibility.Visible : Visibility.Collapsed;
            GameApply.Visibility = hasClient ? Visibility.Visible : Visibility.Collapsed;
            GameReset.Visibility = hasClient ? Visibility.Visible : Visibility.Collapsed;

            if (!hasClient)
            {
                GameRows.Children.Add(new TextBlock
                {
                    Text = (gameHd ? "The HD client" : "The Standard client") + " is not installed yet. Download it on Home, or choose its folder in Game folder if you already have it.",
                    FontSize = 15,
                    Foreground = (Brush)FindResource("Fw.TextSoft"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 18, 0, 12)
                });
                var go = new Button { Content = "Open Game folder", Style = (Style)FindResource("FwOutlineGoldButton"), HorizontalAlignment = HorizontalAlignment.Left };
                go.Click += (s, e) => ShowSettings("Folder");
                GameRows.Children.Add(go);
                ShowGameNote(null);
                return;
            }

            Dictionary<string, string> V = gameVals[gameHd];
            JArray rows = (JArray)page["rows"];
            for (int i = 0; i < rows.Count; i++)
            {
                var row = (JObject)rows[i];
                string type = (string)row["type"];
                switch (type)
                {
                    case "header":
                        GameRows.Children.Add(new TextBlock
                        {
                            Text = (string)row["label"],
                            FontFamily = (FontFamily)FindResource("FwMono"),
                            FontSize = 11,
                            Foreground = (Brush)FindResource("Fw.Gold"),
                            Margin = new Thickness(0, 18, 0, 4)
                        });
                        break;
                    case "note":
                        GameRows.Children.Add(new Border
                        {
                            BorderBrush = new SolidColorBrush(Color.FromRgb(0x7F, 0xB3, 0xE6)),
                            BorderThickness = new Thickness(3, 0, 0, 0),
                            Background = new SolidColorBrush(Color.FromArgb(0x14, 0x7F, 0xB3, 0xE6)),
                            Padding = new Thickness(12, 10, 12, 10),
                            Margin = new Thickness(0, 10, 0, 0),
                            Child = new TextBlock { Text = (string)row["label"], FontSize = 13, Foreground = (Brush)FindResource("Fw.TextSoft"), TextWrapping = TextWrapping.Wrap }
                        });
                        break;
                    default:
                        GameRows.Children.Add(BuildGameRow(row, V, i >= rows.Count - 3));
                        break;
                }
            }
            UpdateGameFooter();
        }

        private FrameworkElement BuildGameRow(JObject row, Dictionary<string, string> V, bool nearEnd)
        {
            string type = (string)row["type"];
            string key = (string)row["k"];
            bool enabled = RowEnabled(row, V);

            var labels = new StackPanel { Margin = new Thickness(0, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center };
            labels.Children.Add(new TextBlock { Text = (string)row["label"], FontSize = 15 });
            if (row["hint"] != null)
                labels.Children.Add(new TextBlock { Text = (string)row["hint"], FontSize = 13, Foreground = (Brush)FindResource("Fw.TextDim"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });

            FrameworkElement control = null;
            string value = key != null && V.TryGetValue(key, out string v) ? v : "";

            switch (type)
            {
                case "slider":
                    control = BuildSlider(row, key, value, enabled);
                    break;
                case "toggle":
                {
                    string on = (string)row["on"] ?? "1";
                    string off = (string)row["off"] ?? "0";
                    var sw = new ToggleButton { Style = (Style)FindResource("FwSwitch"), IsChecked = WtfConfig.SameValue(value, on), IsEnabled = enabled, ToolTip = (string)row["label"] };
                    sw.Click += (s, e) => SetGameValue(key, sw.IsChecked == true ? on : off, true);
                    control = sw;
                    break;
                }
                case "select":
                    control = BuildSelect(row, key, value, enabled, nearEnd);
                    break;
                case "key":
                {
                    bool capturing = gameCapturing == key;
                    var b = new Button
                    {
                        Content = capturing ? "Press a key…" : (value == "" ? "Not set" : value),
                        Style = (Style)FindResource("FwOutlineButton"),
                        MinWidth = 140,
                        FontFamily = (FontFamily)FindResource("FwMono"),
                        BorderBrush = capturing ? (Brush)FindResource("Fw.Gold") : (Brush)FindResource("Fw.LineStrong"),
                        Margin = new Thickness(0),
                        IsEnabled = enabled
                    };
                    b.Click += (s, e) =>
                    {
                        gameCapturing = gameCapturing == key ? null : key;
                        BuildGamePage();
                        Focus();
                    };
                    control = b;
                    break;
                }
                case "link":
                {
                    var b = new Button { Content = (string)row["text"], Style = (Style)FindResource("FwOutlineButton"), Margin = new Thickness(0) };
                    b.Click += (s, e) => NavAddons.IsChecked = true;
                    control = b;
                    break;
                }
            }

            var grid = new Grid
            {
                Opacity = enabled ? 1 : 0.4,
                Margin = new Thickness(0)
            };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(labels);
            if (control != null)
            {
                control.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(control, 1);
                grid.Children.Add(control);
            }
            return new Border
            {
                BorderBrush = (Brush)FindResource("Fw.IceBorder"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 10, 0, 10),
                Child = grid
            };
        }

        private FrameworkElement BuildSlider(JObject row, string key, string value, bool enabled)
        {
            double min = (double)row["min"], max = (double)row["max"], step = (double)row["step"];
            bool invert = (bool?)row["invert"] ?? false;
            double num = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : min;
            if (invert)
                num = min + max - num;
            num = Math.Max(min, Math.Min(max, num));

            var slider = new Slider
            {
                Style = (Style)FindResource("FwSlider"),
                Minimum = min,
                Maximum = max,
                TickFrequency = step,
                SmallChange = step,
                LargeChange = step,
                IsEnabled = enabled
            };
            // values that are not on a step (e.g. written by the game) are shown as they are
            slider.IsSnapToTickEnabled = false;
            slider.Value = num;
            slider.IsSnapToTickEnabled = true;

            var shown = new TextBlock
            {
                Width = 74,
                TextAlignment = TextAlignment.Right,
                FontFamily = (FontFamily)FindResource("FwMono"),
                FontSize = 13,
                Text = SliderText(row, num),
                VerticalAlignment = VerticalAlignment.Center
            };
            slider.ValueChanged += (s, e) =>
            {
                double x = Math.Round((slider.Value - min) / step) * step + min;
                shown.Text = SliderText(row, x);
                double stored = invert ? min + max - x : x;
                SetGameValue(key, WtfConfig.Number(stored), false);
            };
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(slider);
            panel.Children.Add(shown);
            return panel;
        }

        private static string SliderText(JObject row, double n)
        {
            double min = (double)row["min"], step = (double)row["step"], max = (double)row["max"];
            if (row["labels"] is JArray labels)
            {
                int i = (int)Math.Round((n - min) / step);
                return i >= 0 && i < labels.Count ? (string)labels[i] : WtfConfig.Number(n);
            }
            switch ((string)row["fmt"])
            {
                case "pct": return Math.Round(n * 100) + "%";
                case "x": return "×" + n.ToString("0.00", CultureInfo.InvariantCulture);
                case "dec": return n.ToString("0.00", CultureInfo.InvariantCulture);
                case "lvl": return Math.Round(n) + " / " + max;
                case "yd": return Math.Round(n) + " yd";
                default: return Math.Round(n).ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Options of a dropdown: from the spec, or from this PC for screen and sound devices.</summary>
        private List<(string value, string text)> SelectOptions(JObject row, string current)
        {
            var list = new List<(string, string)>();
            switch ((string)row["source"])
            {
                case "resolutions":
                    list.AddRange(SystemLists.Resolutions().Select(r => (r, r)));
                    break;
                case "refresh":
                    list.AddRange(SystemLists.RefreshRates().Select(r => (r, r + " Hz")));
                    break;
                case "audioOut":
                    list.AddRange(SystemLists.AudioOutputs().Select(r => (r, r)));
                    break;
                case "audioIn":
                    list.AddRange(SystemLists.AudioInputs().Select(r => (r, r)));
                    break;
            }
            if (list.Count == 0)
                list.AddRange(((JArray)row["opts"]).Select(o => ((string)o[0], (string)o[1])));
            // keep what is in Config.wtf even when this PC doesn't list it right now (unplugged headset, other monitor)
            if (!string.IsNullOrEmpty(current) && !list.Any(o => WtfConfig.SameValue(o.Item1, current)))
            {
                string text = (string)row["source"] == "refresh" ? current + " Hz" : current;
                if ((string)row["k"] == "gxMultisample")
                    text = "24-bit color 24-bit depth, " + current + "x";
                list.Add((current, text + ((string)row["source"] == "audioOut" || (string)row["source"] == "audioIn" ? " (not connected)" : "")));
            }
            return list;
        }

        private FrameworkElement BuildSelect(JObject row, string key, string value, bool enabled, bool openUp)
        {
            var options = SelectOptions(row, value);
            var current = options.FirstOrDefault(o => WtfConfig.SameValue(o.value, value));
            var button = new Button
            {
                Content = new TextBlock { Text = current.text ?? value, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320 },
                Style = (Style)FindResource("FwSelectButton"),
                IsEnabled = enabled
            };

            var list = new StackPanel();
            var popup = new Popup
            {
                PlacementTarget = button,
                Placement = openUp ? PlacementMode.Top : PlacementMode.Bottom,
                VerticalOffset = openUp ? -4 : 4,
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
                    Child = new ScrollViewer
                    {
                        MaxHeight = 260,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        Content = list,
                        Resources = { [typeof(ScrollBar)] = new Style(typeof(ScrollBar), (Style)FindResource("FwScrollBar")) }
                    }
                }
            };
            foreach (var option in options)
            {
                bool selected = WtfConfig.SameValue(option.value, value);
                var b = new Button
                {
                    Content = option.text,
                    Style = (Style)FindResource("FwSelectOption"),
                    Background = selected ? new SolidColorBrush(Color.FromArgb(0x33, 0xD9, 0xA4, 0x41)) : Brushes.Transparent
                };
                string chosen = option.value;
                b.Click += (s, e) =>
                {
                    popup.IsOpen = false;
                    SetGameValue(key, chosen, true);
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

        private static bool RowEnabled(JObject row, Dictionary<string, string> V)
        {
            if (!(row["when"] is JArray when))
                return true;
            foreach (JArray w in when)
            {
                string k = (string)w[0], want = (string)w[1];
                bool negate = w.Count > 2 && (bool)w[2];
                bool equal = V.TryGetValue(k, out string have) && WtfConfig.SameValue(have, want);
                if (equal == negate)
                    return false;
            }
            return true;
        }

        // ---------------- changing values ----------------

        /// <summary>One value changed. rebuild = true when other rows may depend on it (toggles, dropdowns).</summary>
        private void SetGameValue(string key, string value, bool rebuild)
        {
            if (!gameVals.TryGetValue(gameHd, out var V))
                return;
            if (key != null)
                V[key] = value;
            gameCapturing = null;
            if (rebuild)
            {
                double offset = GameRowsScroll.VerticalOffset;
                BuildGamePage();
                GameRowsScroll.UpdateLayout();
                GameRowsScroll.ScrollToVerticalOffset(offset);
            }
            else
            {
                UpdateGameFooter();
            }
        }

        /// <summary>Keys of the current page (or all pages when sub is null) that differ from the file.</summary>
        private List<string> ChangedKeys(bool hd, string sub)
        {
            var keys = new List<string>();
            if (!gameVals.TryGetValue(hd, out var V) || !gameSaved.TryGetValue(hd, out var S))
                return keys;
            foreach (string page in sub == null ? GameSubs : new[] { sub })
            {
                foreach (var pair in (JObject)GameSpec[page]["defaults"])
                {
                    if (!WtfConfig.SameValue(V[pair.Key], S[pair.Key]))
                        keys.Add(pair.Key);
                }
            }
            return keys;
        }

        private int CountChanges(bool hd, string sub) => ChangedKeys(hd, sub).Count;

        private void UpdateGameFooter()
        {
            int changed = CountChanges(gameHd, gameSub);
            GameApply.Content = changed > 0 ? $"Apply ({changed})" : "Apply";
            GameApply.Opacity = changed > 0 ? 1 : 0.55;

            if (PageSpec["presets"] is JArray presets && gameVals.TryGetValue(gameHd, out var V))
            {
                string name = "Custom";
                GamePresetGrid.Children.Clear();
                foreach (JObject p in presets)
                {
                    var vals = (JObject)p["vals"];
                    bool on = vals.Properties().All(x => WtfConfig.SameValue(V[x.Name], (string)x.Value));
                    if (on)
                        name = (string)p["name"];
                    var content = new StackPanel();
                    content.Children.Add(new TextBlock { Text = (string)p["name"], FontSize = 16, FontWeight = FontWeights.Bold });
                    content.Children.Add(new TextBlock { Text = (string)p["hint"], FontSize = 12, Foreground = (Brush)FindResource("Fw.TextDim"), Margin = new Thickness(0, 3, 0, 0) });
                    var card = new Button
                    {
                        Content = content,
                        Style = (Style)FindResource("FwPresetCard"),
                        Margin = new Thickness(0, 0, p == presets.Last ? 0 : 10, 0),
                        BorderBrush = on ? (Brush)FindResource("Fw.Gold") : (Brush)FindResource("Fw.Line"),
                        Background = on ? new SolidColorBrush(Color.FromRgb(0x21, 0x1C, 0x2B)) : new SolidColorBrush(Color.FromArgb(0xBD, 0x17, 0x15, 0x1B))
                    };
                    card.Click += (s, e) =>
                    {
                        foreach (var x in vals.Properties())
                            V[x.Name] = (string)x.Value;
                        SetGameValue(null, null, true);
                    };
                    GamePresetGrid.Children.Add(card);
                }
                GamePresetName.Text = name;
            }
            if (!gameToastTimer.IsEnabled)
                ShowGameNote(null);
        }

        /// <summary>Bottom-left line: the file path, or a short message for a few seconds.</summary>
        private void ShowGameNote(string message, bool error = false)
        {
            gameToastTimer.Stop();
            if (message == null)
            {
                string path = GameClientPath;
                GameNote.Text = path == null ? "" : WtfConfig.FileOf(path);
                GameNote.FontFamily = (FontFamily)FindResource("FwMono");
                GameNote.FontSize = 12;
                GameNote.Foreground = (Brush)FindResource("Fw.TextDim");
                return;
            }
            GameNote.Text = message;
            GameNote.FontFamily = (FontFamily)FindResource("FwSerif");
            GameNote.FontSize = 13;
            GameNote.Foreground = error ? (Brush)FindResource("Fw.Red") : (Brush)FindResource("Fw.Green");
            gameToastTimer.Tick -= GameToastTimer_Tick;
            gameToastTimer.Tick += GameToastTimer_Tick;
            gameToastTimer.Interval = TimeSpan.FromSeconds(error ? 8 : 4);
            gameToastTimer.Start();
        }

        private void GameToastTimer_Tick(object sender, EventArgs e)
        {
            gameToastTimer.Stop();
            ShowGameNote(null);
        }

        private void GameApply_Click(object sender, RoutedEventArgs e)
        {
            string path = GameClientPath;
            if (path == null || !gameVals.TryGetValue(gameHd, out var V))
                return;
            List<string> keys = ChangedKeys(gameHd, gameSub);
            if (keys.Count == 0)
            {
                ShowGameNote("Nothing to save, no changes.");
                return;
            }

            var changes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in keys)
                changes[key] = V[key];
            AddLinkedCVars(changes);

            string error = WtfConfig.Write(path, changes);
            if (error != null)
            {
                ShowGameNote(error, true);
                return;
            }
            foreach (string key in keys)
                gameSaved[gameHd][key] = V[key];
            gameFileTime[gameHd] = File.GetLastWriteTimeUtc(WtfConfig.FileOf(path));
            UpdateGameFooter();
            ShowGameNote($"Saved {keys.Count} {(keys.Count == 1 ? "change" : "changes")} to {(gameHd ? "HD" : "Standard")} Config.wtf.");
        }

        /// <summary>CVars the game keeps next to the ones on the page.</summary>
        private static void AddLinkedCVars(Dictionary<string, string> changes)
        {
            if (changes.ContainsKey("gxMultisample"))
            {
                changes["gxColorBits"] = "24";
                changes["gxDepthBits"] = "24";
            }
            // the game also stores the device number; 0 = System Default, then DirectSound order
            if (changes.TryGetValue("Sound_OutputDriverName", out string output))
            {
                int i = SystemLists.AudioOutputs().FindIndex(n => string.Equals(n, output, StringComparison.OrdinalIgnoreCase));
                if (i >= 0)
                    changes["Sound_OutputDriverIndex"] = i.ToString(CultureInfo.InvariantCulture);
            }
            if (changes.TryGetValue("Sound_VoiceChatInputDriverName", out string input))
            {
                int i = SystemLists.AudioInputs().FindIndex(n => string.Equals(n, input, StringComparison.OrdinalIgnoreCase));
                if (i >= 0)
                    changes["Sound_VoiceChatInputDriverIndex"] = i.ToString(CultureInfo.InvariantCulture);
            }
        }

        private void GameReset_Click(object sender, RoutedEventArgs e)
        {
            if (!gameVals.TryGetValue(gameHd, out var V))
                return;
            foreach (var pair in (JObject)PageSpec["defaults"])
                V[pair.Key] = (string)pair.Value;
            SetGameValue(null, null, true);
            ShowGameNote("Default values loaded. Press Apply to save them.");
        }

        // ---------------- push-to-talk key ----------------

        /// <summary>Window PreviewKeyDown: while a key row waits, the next key press becomes its value.</summary>
        private void GameSettings_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (gameCapturing == null)
                return;
            e.Handled = true;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            string name = WowKeyName(key);
            string target = gameCapturing;
            gameCapturing = null;
            if (key != Key.Escape && name != null)
                SetGameValue(target, name, true);
            else
                BuildGamePage();
        }

        /// <summary>Key names as the 3.3.5a client writes them in Config.wtf.</summary>
        private static string WowKeyName(Key key)
        {
            if (key >= Key.A && key <= Key.Z) return key.ToString();
            if (key >= Key.D0 && key <= Key.D9) return ((int)(key - Key.D0)).ToString(CultureInfo.InvariantCulture);
            if (key >= Key.F1 && key <= Key.F12) return key.ToString();
            if (key >= Key.NumPad0 && key <= Key.NumPad9) return "NUMPAD" + (int)(key - Key.NumPad0);
            switch (key)
            {
                case Key.Oem3: return "`";
                case Key.Space: return "SPACE";
                case Key.Tab: return "TAB";
                case Key.LeftShift: return "LSHIFT";
                case Key.RightShift: return "RSHIFT";
                case Key.LeftCtrl: return "LCTRL";
                case Key.RightCtrl: return "RCTRL";
                case Key.LeftAlt: return "LALT";
                case Key.RightAlt: return "RALT";
                case Key.CapsLock: return "CAPSLOCK";
                case Key.OemMinus: return "-";
                case Key.OemPlus: return "=";
                case Key.OemOpenBrackets: return "[";
                case Key.Oem6: return "]";
                case Key.Oem1: return ";";
                case Key.OemQuotes: return "'";
                case Key.Oem5: return "\\";
                case Key.OemComma: return ",";
                case Key.OemPeriod: return ".";
                case Key.OemQuestion: return "/";
                case Key.Insert: return "INSERT";
                case Key.Delete: return "DELETE";
                case Key.Home: return "HOME";
                case Key.End: return "END";
                case Key.PageUp: return "PAGEUP";
                case Key.PageDown: return "PAGEDOWN";
                case Key.Up: return "UP";
                case Key.Down: return "DOWN";
                case Key.Left: return "LEFT";
                case Key.Right: return "RIGHT";
                case Key.Escape: return null;
            }
            return null;
        }
    }
}
