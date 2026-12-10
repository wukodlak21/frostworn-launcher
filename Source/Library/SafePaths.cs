using System;
using System.IO;

namespace Oracle_Lite.Library
{
    /// <summary>
    /// Launcher 2.0.1: checks for everything the launcher gets from the server before it is used.
    /// The server and the file storage are trusted for content, but a link, a download address or a
    /// file path coming from them must never point outside what the launcher is meant to touch:
    /// - links the player clicks open only as web pages (http/https), never as programs or files;
    /// - the launcher itself and the game files are downloaded only over HTTPS from frostworn.com;
    /// - a game file or a file from a client zip is written only inside the chosen game folder.
    /// </summary>
    public static class SafePaths
    {
        /// <summary>Hosts the launcher may download the launcher and the game files from.</summary>
        private static readonly string[] TrustedHosts = { "frostworn.com", "www.frostworn.com" };

        /// <summary>True for an absolute http/https address (a web page to open in the browser).</summary>
        public static bool IsWebLink(string url, out Uri uri)
        {
            uri = null;
            if (string.IsNullOrWhiteSpace(url))
                return false;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri parsed))
                return false;
            if (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp)
                return false;
            uri = parsed;
            return true;
        }

        /// <summary>True for an HTTPS address on frostworn.com (launcher update, game files).</summary>
        public static bool IsTrustedDownload(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return false;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri uri))
                return false;
            if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo))
                return false;
            foreach (string host in TrustedHosts)
                if (string.Equals(uri.Host, host, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>
        /// The full path of <paramref name="relative"/> inside <paramref name="root"/>, or null when it
        /// would end up outside the root ("..", a drive letter, an alternate data stream, invalid characters).
        /// Leading slashes are allowed: the server lists files as "/Data/patch-4.MPQ".
        /// </summary>
        public static string ResolveInside(string root, string relative)
        {
            if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(relative))
                return null;
            try
            {
                char sep = Path.DirectorySeparatorChar;
                string rel = relative.Replace('/', sep).Replace('\\', sep).TrimStart(sep);
                if (rel.Length == 0 || rel.IndexOf(':') >= 0 || Path.IsPathRooted(rel))
                    return null;

                string rootFull = Path.GetFullPath(root).TrimEnd(sep) + sep;
                string full = Path.GetFullPath(Path.Combine(rootFull, rel));
                return full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) ? full : null;
            }
            catch
            {
                return null;
            }
        }
    }
}
