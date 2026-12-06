using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;

namespace Oracle_Lite.Library
{
    /// <summary>
    /// Launcher 2.0 phase 5: addons of one client, grouped like the Addons screen of the approved
    /// mockup, and switching them on/off per realm.
    ///
    /// The 3.3.5a client keeps the on/off state per character in
    ///   WTF\Account\&lt;account&gt;\&lt;realm&gt;\&lt;character&gt;\AddOns.txt   ("Name: enabled" / "Name: disabled",
    /// an addon that is not listed is enabled). Switching an addon here writes that line for every
    /// character of the realm. The choice is also remembered by the launcher (setting AddonChoices)
    /// and written again before every start, so characters created later get it too.
    /// </summary>
    internal static class AddonManager
    {
        public class Addon
        {
            public string Id;
            public string Name;
            public string Desc;
            public string Tag;                 // FROSTWORN, REQUIRED or ""
            public bool Managed;               // updated by the launcher on the HD client too
            public bool Own;                   // not in the catalog: the player put it there
            public string[] Realms;            // realm keys: ICC (Legacy), CHM (Chimera)
            public List<string> Folders = new List<string>();
            public bool Locked => Tag == "REQUIRED";
        }

        private static readonly Encoding Bytes = Encoding.GetEncoding(28591);

        // never shown on the Addons screen: the GM addon is not for players (owner rule)
        private static readonly HashSet<string> Hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "AzerothCoreAdmin" };
        private static JArray catalog;

        private static JArray Catalog
        {
            get
            {
                if (catalog == null)
                {
                    var info = Application.GetResourceStream(new Uri("/FrostwornLauncher;component/Resources/frostworn/addons_catalog.json", UriKind.Relative));
                    using (var reader = new StreamReader(info.Stream))
                        catalog = (JArray)JObject.Parse(reader.ReadToEnd())["addons"];
                }
                return catalog;
            }
        }

        public static string AddOnsFolder(string gamePath) => Path.Combine(gamePath, "Interface", "AddOns");

        /// <summary>Addons found in the client's Interface\AddOns, grouped (catalog first, then the player's own).</summary>
        public static List<Addon> Scan(string gamePath)
        {
            var result = new List<Addon>();
            string root = AddOnsFolder(gamePath);
            if (!Directory.Exists(root))
                return result;

            // only folders the game loads: they have a .toc with the folder's own name (Blizzard_* are part of the game)
            var left = new List<string>();
            foreach (string dir in Directory.GetDirectories(root))
            {
                string name = Path.GetFileName(dir);
                if (name.StartsWith("Blizzard_", StringComparison.OrdinalIgnoreCase) || Hidden.Contains(name))
                    continue;
                if (File.Exists(Path.Combine(dir, name + ".toc")) || IsLibraryWithoutToc(name))
                    left.Add(name);
            }

            var byId = new Dictionary<string, Addon>();
            // pass 1: exact folder names, pass 2: "X*" prefixes - so e.g. AtlasLoot_* never lands in Atlas
            for (int pass = 1; pass <= 2; pass++)
            {
                foreach (JObject entry in Catalog)
                {
                    foreach (string pattern in entry["folders"].Select(f => (string)f))
                    {
                        bool prefix = pattern.EndsWith("*");
                        if ((pass == 1) == prefix)
                            continue;
                        string p = prefix ? pattern.TrimEnd('*') : pattern;
                        var hits = left.Where(f => prefix
                            ? f.StartsWith(p, StringComparison.OrdinalIgnoreCase)
                            : string.Equals(f, p, StringComparison.OrdinalIgnoreCase)).ToList();
                        if (hits.Count == 0)
                            continue;
                        string id = (string)entry["id"];
                        if (!byId.TryGetValue(id, out Addon a))
                        {
                            a = new Addon
                            {
                                Id = id,
                                Name = (string)entry["name"],
                                Desc = (string)entry["desc"],
                                Tag = (string)entry["tag"] ?? "",
                                Managed = (bool?)entry["managed"] ?? false,
                                Realms = entry["realms"].Select(r => (string)r == "chimera" ? "CHM" : "ICC").ToArray()
                            };
                            byId[id] = a;
                        }
                        foreach (string hit in hits)
                        {
                            a.Folders.Add(hit);
                            left.Remove(hit);
                        }
                    }
                }
            }
            // keep the catalog order, the main folder first
            foreach (JObject entry in Catalog)
            {
                if (byId.TryGetValue((string)entry["id"], out Addon a))
                {
                    string main = ((string)entry["folders"][0]).TrimEnd('*');
                    a.Folders = a.Folders.OrderBy(f => string.Equals(f, main, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                    result.Add(a);
                }
            }

            // the rest: the player's own addons; folders that need another own folder join it
            var own = new Dictionary<string, Addon>(StringComparer.OrdinalIgnoreCase);
            foreach (string folder in left.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var toc = ReadToc(Path.Combine(root, folder, folder + ".toc"));
                string parent = toc.Deps.FirstOrDefault(d => own.ContainsKey(d));
                if (parent != null)
                {
                    own[parent].Folders.Add(folder);
                    own[folder] = own[parent];
                    continue;
                }
                var a = new Addon
                {
                    Id = "own:" + folder,
                    Name = string.IsNullOrWhiteSpace(toc.Title) ? folder : toc.Title,
                    Desc = toc.Notes ?? "",
                    Tag = "",
                    Own = true,
                    Realms = new[] { "ICC", "CHM" }
                };
                a.Folders.Add(folder);
                own[folder] = a;
                result.Add(a);
            }
            return result;
        }

        private static bool IsLibraryWithoutToc(string name) =>
            name.Equals("LibStub", StringComparison.OrdinalIgnoreCase) || name.Equals("CallbackHandler-1.0", StringComparison.OrdinalIgnoreCase);

        private class Toc { public string Title; public string Notes; public List<string> Deps = new List<string>(); }

        private static readonly Regex ColorCodes = new Regex(@"\|c[0-9a-fA-F]{8}|\|r", RegexOptions.Compiled);

        private static Toc ReadToc(string file)
        {
            var toc = new Toc();
            try
            {
                foreach (string raw in File.ReadLines(file, Bytes).Take(60))
                {
                    Match m = Regex.Match(raw, @"^##\s*([\w-]+)\s*:\s*(.*)$");
                    if (!m.Success)
                        continue;
                    string key = m.Groups[1].Value, value = ColorCodes.Replace(m.Groups[2].Value, "").Trim();
                    if (key.Equals("Title", StringComparison.OrdinalIgnoreCase)) toc.Title = value;
                    else if (key.Equals("Notes", StringComparison.OrdinalIgnoreCase)) toc.Notes = value;
                    else if (key.StartsWith("Dep", StringComparison.OrdinalIgnoreCase) || key.Equals("RequiredDeps", StringComparison.OrdinalIgnoreCase))
                        toc.Deps.AddRange(value.Split(',').Select(d => d.Trim()).Where(d => d.Length > 0));
                }
            }
            catch
            {
            }
            return toc;
        }

        // ---------------- characters and AddOns.txt ----------------

        /// <summary>Character folders of one realm, over every account in this client.</summary>
        public static List<string> CharacterFolders(string gamePath, string realmName)
        {
            var list = new List<string>();
            try
            {
                string accounts = Path.Combine(gamePath, "WTF", "Account");
                if (!Directory.Exists(accounts))
                    return list;
                foreach (string account in Directory.GetDirectories(accounts))
                {
                    string realm = Path.Combine(account, realmName);
                    if (!Directory.Exists(realm))
                        continue;
                    // a character folder holds the game's per-character files (SavedVariables is not a character)
                    list.AddRange(Directory.GetDirectories(realm).Where(d => !Path.GetFileName(d).Equals("SavedVariables", StringComparison.OrdinalIgnoreCase)));
                }
            }
            catch
            {
            }
            return list;
        }

        /// <summary>folder name -> enabled, as written in one character's AddOns.txt (missing = enabled).</summary>
        private static Dictionary<string, bool> ReadAddOnsTxt(string characterFolder)
        {
            var map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            string file = Path.Combine(characterFolder, "AddOns.txt");
            try
            {
                if (File.Exists(file))
                {
                    foreach (string line in File.ReadAllLines(file, Bytes))
                    {
                        int colon = line.LastIndexOf(':');
                        if (colon > 0)
                            map[line.Substring(0, colon).Trim()] = !line.Substring(colon + 1).Trim().Equals("disabled", StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
            catch
            {
            }
            return map;
        }

        /// <summary>How many characters of the realm have the addon's main folder switched off.</summary>
        public static int CountOff(Addon addon, List<string> characters)
        {
            string main = addon.Folders[0];
            return characters.Count(c => ReadAddOnsTxt(c).TryGetValue(main, out bool on) && !on);
        }

        /// <summary>Writes "Name: enabled/disabled" for all folders of the addons into every character of the realm.</summary>
        public static string Apply(string gamePath, string realmName, IDictionary<string, bool> folders)
        {
            if (folders.Count == 0)
                return null;
            if (WtfConfig.IsGameRunning(gamePath))
                return "The game is running from this folder. Close it first - the game saves the addon list when you log out and would undo this.";
            try
            {
                foreach (string character in CharacterFolders(gamePath, realmName))
                {
                    string file = Path.Combine(character, "AddOns.txt");
                    var lines = File.Exists(file) ? File.ReadAllLines(file, Bytes).ToList() : new List<string>();
                    bool changed = false;
                    foreach (var pair in folders)
                    {
                        string newLine = pair.Key + ": " + (pair.Value ? "enabled" : "disabled");
                        int at = lines.FindIndex(l =>
                        {
                            int colon = l.LastIndexOf(':');
                            return colon > 0 && l.Substring(0, colon).Trim().Equals(pair.Key, StringComparison.OrdinalIgnoreCase);
                        });
                        if (at >= 0)
                        {
                            if (lines[at] != newLine) { lines[at] = newLine; changed = true; }
                        }
                        else if (!pair.Value)
                        {
                            // not listed = enabled, so only "disabled" needs a new line
                            lines.Add(newLine);
                            changed = true;
                        }
                    }
                    if (changed)
                        File.WriteAllText(file, string.Join("\r\n", lines) + "\r\n", Bytes);
                }
                return null;
            }
            catch (Exception ex)
            {
                return "AddOns.txt could not be saved: " + ex.Message;
            }
        }

        // ---------------- the launcher's own memory of the choices ----------------
        // AddonChoices = {"sd|ICC": {"FrostwornRadioLive": false, ...}, "hd|CHM": {...}}

        private static Dictionary<string, Dictionary<string, bool>> LoadChoices()
        {
            try
            {
                string json = Properties.Settings.Default.AddonChoices;
                if (!string.IsNullOrWhiteSpace(json))
                    return JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, bool>>>(json)
                        ?? new Dictionary<string, Dictionary<string, bool>>();
            }
            catch
            {
            }
            return new Dictionary<string, Dictionary<string, bool>>();
        }

        private static string Key(bool hd, string realmKey) => (hd ? "hd|" : "sd|") + realmKey;

        /// <summary>The launcher's choice for an addon (by its main folder), null when the player never switched it here.</summary>
        public static bool? Choice(bool hd, string realmKey, string mainFolder)
        {
            var all = LoadChoices();
            return all.TryGetValue(Key(hd, realmKey), out var map) && map.TryGetValue(mainFolder, out bool on) ? on : (bool?)null;
        }

        public static void Remember(bool hd, string realmKey, IEnumerable<string> folders, bool on)
        {
            var all = LoadChoices();
            if (!all.TryGetValue(Key(hd, realmKey), out var map))
                all[Key(hd, realmKey)] = map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in folders)
                map[f] = on;
            Properties.Settings.Default.AddonChoices = JsonConvert.SerializeObject(all);
            Properties.Settings.Default.Save();
        }

        /// <summary>Before PLAY: writes the remembered choices again (new characters get them too). Never throws.</summary>
        public static void ApplyRemembered(string gamePath, bool hd, string realmKey, string realmName)
        {
            try
            {
                var all = LoadChoices();
                if (all.TryGetValue(Key(hd, realmKey), out var map) && map.Count > 0)
                    Apply(gamePath, realmName, map);
            }
            catch
            {
            }
        }
    }
}
