using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Oracle_Lite.Library
{
    /// <summary>
    /// Launcher 2.0 phase 4: reads and writes WTF\Config.wtf of one client.
    /// Lines look like:  SET farclip "727"
    /// Only the CVars that changed are touched; every other line (account, realm, addons'
    /// own settings, unknown CVars) stays exactly as it was. Before the first write a copy
    /// is kept as Config.wtf.frostworn-backup.
    /// </summary>
    internal static class WtfConfig
    {
        private static readonly Regex SetLine = new Regex("^\\s*SET\\s+(\\S+)\\s+\"(.*)\"\\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Latin-1 maps every byte to one char and back, so lines we don't touch stay byte-identical
        private static readonly Encoding Bytes = Encoding.GetEncoding(28591);

        public static string FileOf(string gamePath) => Path.Combine(gamePath, "WTF", "Config.wtf");

        /// <summary>All CVars in the file (case-insensitive names). Empty when there is no file yet.</summary>
        public static Dictionary<string, string> Read(string gamePath)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string file = FileOf(gamePath);
                if (!File.Exists(file))
                    return values;
                foreach (string line in File.ReadAllLines(file, Bytes))
                {
                    Match m = SetLine.Match(line);
                    if (m.Success)
                        values[m.Groups[1].Value] = m.Groups[2].Value;
                }
            }
            catch
            {
            }
            return values;
        }

        /// <summary>
        /// Writes the given CVars. Returns null when saved, otherwise a message for the player.
        /// </summary>
        public static string Write(string gamePath, IDictionary<string, string> changes, bool keepHardware = true)
        {
            if (changes == null || changes.Count == 0)
                return null;
            if (IsGameRunning(gamePath))
                return "The game is running from this folder. Close it first - the game saves its own settings when it exits and would undo these changes.";

            try
            {
                string wtf = Path.Combine(gamePath, "WTF");
                string file = FileOf(gamePath);
                Directory.CreateDirectory(wtf);

                var lines = File.Exists(file) ? File.ReadAllLines(file, Bytes).ToList() : new List<string>();

                string backup = file + ".frostworn-backup";
                if (File.Exists(file) && !File.Exists(backup))
                    File.Copy(file, backup);

                var all = new Dictionary<string, string>(changes, StringComparer.OrdinalIgnoreCase);
                // without hwDetect 0 the game detects the hardware again on start and replaces the video settings
                if (keepHardware && !lines.Any(l => IsSet(l, "hwDetect")))
                    all["hwDetect"] = "0";

                foreach (var pair in all)
                {
                    string newLine = $"SET {pair.Key} \"{pair.Value}\"";
                    int at = lines.FindIndex(l => IsSet(l, pair.Key));
                    if (at >= 0)
                        lines[at] = newLine;
                    else
                        lines.Add(newLine);
                }

                // byte-for-byte encoding: whatever the game wrote comes back unchanged
                File.WriteAllText(file, string.Join("\r\n", lines) + "\r\n", Bytes);
                return null;
            }
            catch (Exception ex)
            {
                return "Config.wtf could not be saved: " + ex.Message;
            }
        }

        private static bool IsSet(string line, string key)
        {
            Match m = SetLine.Match(line);
            return m.Success && string.Equals(m.Groups[1].Value, key, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True when Wow.exe from this folder is running (any Wow.exe when its path can't be read).</summary>
        public static bool IsGameRunning(string gamePath)
        {
            try
            {
                string exe = Path.GetFullPath(Path.Combine(gamePath, "Wow.exe"));
                foreach (Process p in Process.GetProcessesByName("Wow"))
                {
                    try
                    {
                        string running = p.MainModule?.FileName;
                        if (running == null || string.Equals(Path.GetFullPath(running), exe, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                    catch
                    {
                        return true;   // no access to its path: better safe
                    }
                    finally
                    {
                        p.Dispose();
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        /// <summary>"0.40000000596046" equals "0.4"; text values compare without case.</summary>
        public static bool SameValue(string a, string b)
        {
            if (a == null || b == null)
                return a == b;
            if (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
                return Math.Abs(x - y) < 0.0005;
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        public static string Number(double v)
        {
            v = Math.Round(v, 4);
            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }
}
