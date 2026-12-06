using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Oracle_Lite.Library
{
    /// <summary>
    /// Launcher 2.0: the two game clients (Standard and HD) are remembered separately.
    ///
    ///  * StdGamePath  - Standard client folder (new setting)
    ///  * HDGamePath   - HD client folder (existing setting)
    ///  * GamePath     - the ACTIVE client, the one the updater / Play work on (existing setting,
    ///                   unchanged meaning, so all the 1.x download and update code keeps working)
    ///
    /// Before 2.0 the launcher never carried its settings over to a new version (Windows keeps
    /// user.config per version folder), so after every self-update the player had to pick the
    /// game folder again. Migrate() fixes that once and also looks through the configs of all
    /// older versions to find both clients again.
    /// </summary>
    internal static class ClientPaths
    {
        private static Properties.Settings S => Properties.Settings.Default;

        public static string Standard => Valid(S.StdGamePath) ? S.StdGamePath : null;
        public static string HD => Valid(S.HDGamePath) ? S.HDGamePath : null;

        /// <summary>True when the folder holds a game (Wow.exe).</summary>
        public static bool Valid(string path)
        {
            try
            {
                return !string.IsNullOrWhiteSpace(path) && File.Exists(Path.Combine(path, "Wow.exe"));
            }
            catch
            {
                return false;
            }
        }

        /// <summary>The HD client ships patchmenu.exe in its root; the standard client does not.</summary>
        public static bool IsHDFolder(string path)
        {
            try
            {
                return File.Exists(Path.Combine(path, "patchmenu.exe")) || Directory.Exists(Path.Combine(path, "patchmenu"));
            }
            catch
            {
                return false;
            }
        }

        public static bool Same(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
                return false;
            try
            {
                return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Run once at start, before anything reads the game paths.</summary>
        public static void Migrate()
        {
            try
            {
                if (S.UpgradeRequired)
                {
                    // copies the settings of the previous launcher version, if there is one
                    S.Upgrade();
                    S.UpgradeRequired = false;
                    S.Save();
                }
            }
            catch
            {
                // a broken old config must never stop the launcher
            }

            var candidates = new List<string> { S.GamePath, S.StdGamePath, S.HDGamePath };
            candidates.AddRange(PathsFromOlderVersions());

            foreach (string path in candidates.Where(Valid))
            {
                if (IsHDFolder(path))
                {
                    if (!Valid(S.HDGamePath))
                        S.HDGamePath = path;
                }
                else if (!Valid(S.StdGamePath))
                {
                    S.StdGamePath = path;
                }
            }

            // a remembered folder that no longer holds the game is forgotten
            if (!Valid(S.StdGamePath)) S.StdGamePath = "";
            if (!Valid(S.HDGamePath)) S.HDGamePath = "";

            // no active client yet: take the one we found (Standard first) - unless GamePath is the
            // base folder of a paused full download (WoW_install.zip), which resumes from there
            if (!Valid(S.GamePath) && !HasPausedDownload(S.GamePath))
                S.GamePath = Standard ?? HD ?? S.GamePath;

            S.Save();
        }

        /// <summary>
        /// Keeps StdGamePath / HDGamePath in step when older code changes GamePath
        /// (download finished, folder picked in the old dialog, ...). Cheap; call it often.
        /// </summary>
        public static void Sync()
        {
            string active = S.GamePath;
            if (!Valid(active))
                return;

            bool changed = false;
            if (IsHDFolder(active))
            {
                if (!Same(active, S.HDGamePath)) { S.HDGamePath = active; changed = true; }
            }
            else if (!Same(active, S.StdGamePath))
            {
                S.StdGamePath = active;
                changed = true;
            }
            if (changed)
                S.Save();
        }

        public static bool HasPausedDownload(string basePath)
        {
            try
            {
                return !string.IsNullOrWhiteSpace(basePath)
                    && File.Exists(Path.Combine(basePath, "Frostworn WoW 3.3.5a", "WoW_install.zip"));
            }
            catch
            {
                return false;
            }
        }

        /// <summary>GamePath / HDGamePath / StdGamePath from every older launcher config, newest version first.</summary>
        private static IEnumerable<string> PathsFromOlderVersions()
        {
            var found = new List<(Version ver, string path)>();
            try
            {
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Frostworn");
                if (!Directory.Exists(root))
                    return Enumerable.Empty<string>();

                foreach (string appDir in Directory.GetDirectories(root, "FrostwornLauncher.exe_*"))
                {
                    foreach (string verDir in Directory.GetDirectories(appDir))
                    {
                        string file = Path.Combine(verDir, "user.config");
                        if (!File.Exists(file) || !Version.TryParse(Path.GetFileName(verDir), out Version ver))
                            continue;
                        try
                        {
                            foreach (XElement setting in XDocument.Load(file).Descendants("setting"))
                            {
                                string name = (string)setting.Attribute("name");
                                if (name == "GamePath" || name == "HDGamePath" || name == "StdGamePath")
                                {
                                    string value = (string)setting.Element("value");
                                    if (!string.IsNullOrWhiteSpace(value))
                                        found.Add((ver, value.Trim()));
                                }
                            }
                        }
                        catch
                        {
                            // unreadable old config - skip it
                        }
                    }
                }
            }
            catch
            {
            }
            return found.OrderByDescending(f => f.ver).Select(f => f.path);
        }
    }
}
