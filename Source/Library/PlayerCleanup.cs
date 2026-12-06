using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace Oracle_Lite.Library
{
    /// <summary>
    /// Launcher 2.0 phase 6: files players must not keep. Old HD client downloads (before 06.12.2026)
    /// still contain the GM addon AzerothCoreAdmin; it is moved to the Recycle Bin of the player.
    /// A folder that holds a file named ".owner" is left alone (the team's own clients).
    /// Runs when the launcher starts and before every PLAY. Never throws.
    /// </summary>
    internal static class PlayerCleanup
    {
        private static readonly string[] RemovedFolders =
        {
            @"Interface\AddOns\AzerothCoreAdmin",
        };

        public const string KeepMarker = ".owner";

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

        private const uint FO_DELETE = 3;
        private const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400;

        /// <summary>Moves a folder to the Recycle Bin without any dialog.</summary>
        private static bool ToRecycleBin(string path)
        {
            var op = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                pFrom = Path.GetFullPath(path) + "\0\0",
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI
            };
            return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
        }

        /// <summary>Returns the folders that were removed (empty when there was nothing to do).</summary>
        public static List<string> Run(string gamePath)
        {
            var removed = new List<string>();
            if (string.IsNullOrEmpty(gamePath) || !Directory.Exists(gamePath))
                return removed;
            foreach (string rel in RemovedFolders)
            {
                try
                {
                    string dir = Path.Combine(gamePath, rel);
                    if (!Directory.Exists(dir) || File.Exists(Path.Combine(dir, KeepMarker)))
                        continue;
                    // Recycle Bin, not a hard delete: nothing is lost for good
                    if (ToRecycleBin(dir) && !Directory.Exists(dir))
                        removed.Add(rel);
                }
                catch
                {
                    // locked (game running) or no rights: tried again next time
                }
            }
            return removed;
        }
    }
}
