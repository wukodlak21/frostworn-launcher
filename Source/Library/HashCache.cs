using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text;

namespace Oracle_Lite.Library
{
    /// <summary>
    /// Launcher 2.0 (live test 06.12: "faster, but without mistakes"): remembers the SHA-256 of every checked
    /// game file together with its size and last-write time. A normal check (start, PLAY) re-hashes only files
    /// whose size or time changed; Repair and Maintenance always hash everything (Game_Updater.FullCheck), so a
    /// damaged file can never hide there. A new file on the server is still found: the remembered hash of the
    /// local file is compared with the server's hash every time.
    /// File: %LOCALAPPDATA%\Frostworn Launcher\filehash.cache, one line per file: sha|size|ticks|path.
    /// </summary>
    internal static class HashCache
    {
        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Frostworn Launcher", "filehash.cache");

        private static ConcurrentDictionary<string, (long size, long ticks, string sha)> entries;
        private static bool changed;
        private static readonly object saveGate = new object();

        private static ConcurrentDictionary<string, (long size, long ticks, string sha)> Entries
        {
            get
            {
                lock (saveGate)
                    return entries ?? (entries = Load());
            }
        }

        private static ConcurrentDictionary<string, (long size, long ticks, string sha)> Load()
        {
            {
                var d = new ConcurrentDictionary<string, (long size, long ticks, string sha)>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    if (File.Exists(FilePath))
                    {
                        foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                        {
                            string[] p = line.Split(new[] { '|' }, 4);
                            if (p.Length == 4 && p[0].Length == 64 && long.TryParse(p[1], out long size) && long.TryParse(p[2], out long ticks))
                                d[p[3]] = (size, ticks, p[0]);
                        }
                    }
                }
                catch
                {
                    d.Clear();   // a broken cache only means hashing again
                }
                return d;
            }
        }

        /// <summary>The remembered hash when size and last-write time are unchanged (never on a full check).</summary>
        public static string Get(FileInfo file, bool full)
        {
            if (full)
                return null;
            return Entries.TryGetValue(file.FullName, out var e) && e.size == file.Length && e.ticks == file.LastWriteTimeUtc.Ticks
                ? e.sha
                : null;
        }

        public static string Put(FileInfo file, string sha)
        {
            Entries[file.FullName] = (file.Length, file.LastWriteTimeUtc.Ticks, sha);
            changed = true;
            return sha;
        }

        public static void Save()
        {
            lock (saveGate)
            {
                if (!changed)
                    return;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    string tmp = FilePath + ".tmp";
                    File.WriteAllLines(tmp, Entries.Select(kv => kv.Value.sha + "|" + kv.Value.size + "|" + kv.Value.ticks + "|" + kv.Key), Encoding.UTF8);
                    if (File.Exists(FilePath))
                        File.Delete(FilePath);
                    File.Move(tmp, FilePath);
                    changed = false;
                }
                catch
                {
                }
            }
        }
    }
}
