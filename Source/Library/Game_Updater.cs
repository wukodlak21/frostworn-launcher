using Oracle_Lite.Dialogs;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;

namespace Oracle_Lite.Library
{
    internal class Game_Updater
    {
        // Define a delegate for the progress change event
        public delegate void ProgressChangedEventHandler(object sender, DownloadProgressChangedEventArgs e);
        // Define a delegate for the completed event
        public delegate void CompletedEventHandler(object sender, AsyncCompletedEventArgs e);

        // Declare the progress change event using the delegate
        public event ProgressChangedEventHandler ProgressChangedEvent;
        // Declare the completed event using the delegate
        public event CompletedEventHandler CompletedEvent;
        // Declare the completed event using the delegate
        public event CompletedEventHandler StoppedEvent;

        // Hook for ProgressChangedEvent
        private void OnProgressChanged(DownloadProgressChangedEventArgs e) => ProgressChangedEvent?.Invoke(this, e);
        // Hook for CompletedEvent
        private void OnCompleted(AsyncCompletedEventArgs e) => CompletedEvent?.Invoke(this, e);
        // Hook for StoppedEvent
        private void OnStopped(AsyncCompletedEventArgs e) => StoppedEvent?.Invoke(this, e);

        private List<Newton_Workloader.GameFilesListResponse> DownloadList = new List<Newton_Workloader.GameFilesListResponse>();

        /// <summary>Launcher 2.0: how many files the last check found to download.</summary>
        public int FilesToDownload => DownloadList.Count;
        /// <summary>Launcher 2.0 phase 7c: names of the files the last check found (for the Home notice).</summary>
        public System.Collections.Generic.IEnumerable<string> FileNames => DownloadList.Select(f => f.Name);
        private WebClient updater = new WebClient();
        public Stopwatch SWSpeed = new Stopwatch();
        private DateTime WstartTime;

        public bool StopRequested = false;

        public long TotalSizeToDownload; // in bytes
        public long TotalSizeDownloaded; // in bytes

        /// <summary>
        /// Returns true only if there is something new to download
        /// </summary>
        /// <returns>true or false</returns>
        /// <summary>Launcher 2.0: true when the last UpdateList could not get the file list from the server.</summary>
        public bool LastListFailed { get; private set; }

        public async Task<bool> UpdateList()
        {
            DownloadList.Clear();
            TotalSizeToDownload = 0;
            TotalSizeDownloaded = 0;

            List<Newton_Workloader.GameFilesListResponse> gameFilesList = await Api_Caller.GameFilesListResponse();
            // Launcher 2.0: "nothing to download" and "the file list could not be read" are not the same
            LastListFailed = gameFilesList == null;

            if (gameFilesList != null)
            {
                Launcher launcherWindow = Application.Current.MainWindow as Launcher;

                bool playingHD = IsHDClient();
                string gamePath = Properties.Settings.Default.GamePath;
                bool hdTextures = Properties.Settings.Default.HDTextures;

                // Launcher 2.0 (06.12, live test: "checking files ide mnogo sporo"): the 1.x loop waited
                // Task.Delay(5) per file - about 15 ms on Windows - and hashed on the UI thread, so ~4300 files
                // took over a minute and the window stuttered. Same checks now run on a background thread;
                // the file name on screen is refreshed ten times a second.
                var progress = new Progress<string>(name => { if (launcherWindow != null) launcherWindow.StatusHolder.Text = $"CHECKING FILE {name}.."; });
                IProgress<string> report = progress;
                bool full = FullCheck;
                List<Newton_Workloader.GameFilesListResponse> found = await Task.Run(() =>
                {
                    var check = new List<Newton_Workloader.GameFilesListResponse>();
                    foreach (Newton_Workloader.GameFilesListResponse file in gameFilesList)
                    {
                        // Launcher 1.1: the Classless set, the radio and the new addons built for the
                        // standard client - skipped on the HD client.
                        if (file.IsSDOnly && playingHD)
                            continue;
                        // Launcher 1.3: the same set built for the HD client (its own data, glue and
                        // Wow.exe) - skipped on the standard client.
                        if (file.IsHDOnly && !playingHD)
                            continue;
                        // HD textures off: HD texture files are not checked at all (as in 1.x)
                        if (!hdTextures && file.IsHD)
                            continue;

                        // Launcher 2.0.1: only HTTPS files from frostworn.com, written inside the game folder
                        if (!SafePaths.IsTrustedDownload(file.Url) || SafePaths.ResolveInside(gamePath, file.TargetPath) == null)
                            continue;

                        file.TargetPath = gamePath + file.TargetPath;
                        check.Add(file);
                    }

                    // 4 files at a time (measured: 2.1 s -> 1.2 s for the standard client); the list order is kept
                    var different = new bool[check.Count];
                    var shown = Stopwatch.StartNew();
                    object gate = new object();
                    Parallel.For(0, check.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
                    {
                        different[i] = FileIsDifferentAsync(check[i], full);
                        lock (gate)
                        {
                            if (shown.ElapsedMilliseconds >= 100)
                            {
                                report.Report(check[i].Name);
                                shown.Restart();
                            }
                        }
                    });
                    HashCache.Save();
                    return check.Where((f, i) => different[i]).ToList();
                });
                DownloadList.AddRange(found);

                TotalSizeToDownload = DownloadList.Sum(item => item.Size);

                return DownloadList.Count > 0;
            }
            else
            {
                // ..
            }

            return false;
        }

        /// <summary>
        /// Returns true or false if file is different or doesn't exist. A size
        /// match alone doesn't prove the content is intact - a corrupted file
        /// of the exact same byte length (bit-flip, partial overwrite) used to
        /// be silently treated as up to date. When the server provides a
        /// Sha256, a same-size local file is hashed and compared too.
        /// </summary>
        /// <param name="file"></param>
        /// <returns>true or false</returns>
        /// <summary>
        /// Launcher 2.0: true = hash every file (Repair, Maintenance); false = a file whose size and
        /// last-write time are the same as at the last check keeps its remembered hash (start / PLAY).
        /// </summary>
        public bool FullCheck;

        private bool FileIsDifferentAsync(Newton_Workloader.GameFilesListResponse file, bool full)
        {
            try
            {
                if (file.TargetPath.ToLower().Contains("config.wtf"))
                {
                    return false;
                }

                FileInfo localFile = new FileInfo(file.TargetPath);

                if (localFile.Length != file.Size)
                    return true;

                if (!string.IsNullOrEmpty(file.Sha256))
                {
                    string localHash = HashCache.Get(localFile, full) ?? HashCache.Put(localFile, ComputeSha256(file.TargetPath));
                    return !string.Equals(localHash, file.Sha256, StringComparison.OrdinalIgnoreCase);
                }

                return false;
            }
            catch (Exception)
            {
                // file doesn't exist
                return true;
            }
        }

        private static string ComputeSha256(string path)
        {
            using (var sha256 = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                byte[] hash = sha256.ComputeHash(stream);
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }

        /// <summary>
        /// Starts downloading new or missing game files
        /// </summary>
        public bool Start()
        {
            StopRequested = false;

            Launcher launcherWindow = Application.Current.MainWindow as Launcher;
            launcherWindow.spDownloadStatus.Visibility = Visibility.Visible;

            if (DownloadList.Count > 0)
            {
                Newton_Workloader.GameFilesListResponse file = DownloadList[0]; // Get the first file

                if (!string.IsNullOrEmpty(Path.GetDirectoryName(file.TargetPath))
                    && !string.IsNullOrWhiteSpace(Path.GetDirectoryName(file.TargetPath)))
                    if (!Directory.Exists(Path.GetDirectoryName(file.TargetPath)))
                        Directory.CreateDirectory(Path.GetDirectoryName(file.TargetPath));

                launcherWindow.StatusHolder.Text = $"DOWNLOADING {file.Name}";
                PrepareForReplace(file.TargetPath);
                DownloadFile(file.Url, file.TargetPath);

                return true;
            }

            return false;
        }

        /// <summary>
        /// True when the selected game folder is the HD client.
        /// </summary>
        public static bool IsHDClient()
        {
            try
            {
                string game = Properties.Settings.Default.GamePath;
                string hd = Properties.Settings.Default.HDGamePath;
                if (string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(hd))
                    return false;
                return string.Equals(Path.GetFullPath(game).TrimEnd('\\', '/'),
                                     Path.GetFullPath(hd).TrimEnd('\\', '/'),
                                     StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Launcher 1.1: before a file is overwritten -
        ///  * Wow.exe: the player's own copy is kept once as Wow.exe.frostworn-original;
        ///  * dinput8.dll: a different mod's dinput8.dll (ReShade and the like) is kept as
        ///    dinput8_chain.dll, which the Frostworn radio loads in turn, so that mod keeps working.
        /// Called again on every retry, so everything here is safe to repeat.
        /// </summary>
        private static void PrepareForReplace(string targetPath)
        {
            try
            {
                if (!File.Exists(targetPath))
                    return;

                string name = Path.GetFileName(targetPath);
                string dir = Path.GetDirectoryName(targetPath);

                if (name.Equals("Wow.exe", StringComparison.OrdinalIgnoreCase))
                {
                    string original = Path.Combine(dir, "Wow.exe.frostworn-original");
                    if (!File.Exists(original))
                        File.Copy(targetPath, original);
                }
                else if (name.Equals("dinput8.dll", StringComparison.OrdinalIgnoreCase) && !IsFrostwornRadioDll(targetPath))
                {
                    string chain = Path.Combine(dir, "dinput8_chain.dll");
                    string kept = File.Exists(chain) ? Path.Combine(dir, "dinput8.dll.replaced-by-frostworn") : chain;
                    if (File.Exists(kept))
                        File.Delete(kept);
                    File.Move(targetPath, kept);
                }
            }
            catch
            {
                // best-effort: the download still replaces the file
            }
        }

        private static bool IsFrostwornRadioDll(string path)
        {
            try
            {
                byte[] data = File.ReadAllBytes(path);
                byte[] marker = System.Text.Encoding.ASCII.GetBytes("Frostworn Live Radio");
                for (int i = 0; i + marker.Length <= data.Length; i++)
                {
                    int j = 0;
                    while (j < marker.Length && data[i + j] == marker[j])
                        j++;
                    if (j == marker.Length)
                        return true;
                }
            }
            catch
            {
            }
            return false;
        }

        /// <summary>
        /// Stops the downloader but doesn't delete what's downloaded
        /// </summary>
        public void Stop()
        {
            StopRequested = true;
        }

        /// <summary>
        /// Downloads a file from specified url to destionation path
        /// </summary>
        /// <param name="url"></param>
        /// <param name="destination"></param>
        private void DownloadFile(string url, string destination)
        {
            WstartTime = DateTime.Now;

            using (updater = new WebClient())
            {
                updater.DownloadProgressChanged += new DownloadProgressChangedEventHandler(ProgressChanged); // progress change event

                updater.DownloadFileCompleted += new AsyncCompletedEventHandler(Completed); // completed event

                Uri downloadURL = new Uri(url);

                SWSpeed.Start(); // Start the stopwatch which we will be using to calculate the download speed

                updater.DownloadFileAsync(downloadURL, destination);
            }
        }

        /// <summary>
        /// Event for download progress
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ProgressChanged(object sender, DownloadProgressChangedEventArgs e)
        {
            TimeSpan span = DateTime.Now - WstartTime;

            if (span.TotalMilliseconds >= 250)
            {
                WstartTime = DateTime.Now;

                OnProgressChanged(e);
            }

            if (StopRequested)
            {
                CancelUpdating();
            }
        }

        /// <summary>
        /// Cancels the downloader
        /// </summary>
        private void CancelUpdating()
        {
            updater.CancelAsync();
        }

        private const int MaxFileRetries = 5;
        private int currentFileRetryCount = 0;

        /// <summary>
        /// Event for download completed. Previously this only checked
        /// e.Cancelled and treated ANY other outcome as success - a real
        /// network failure mid-file (e.Error != null) was silently marked
        /// done, the file removed from the queue, and the launcher would go
        /// on to report "UP TO DATE"/"COMPLETED" with a truncated/corrupt file
        /// left on disk. Now a failed file is deleted and retried a few times
        /// (with a short, growing delay) - a "check, then continue" step -
        /// before giving up and surfacing the failure instead of hiding it.
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private async void Completed(object sender, AsyncCompletedEventArgs e)
        {
            SWSpeed.Reset(); // download speed timer

            if (e.Cancelled == true)
            {
                currentFileRetryCount = 0;
                OnStopped(e);
                return;
            }

            if (e.Error != null)
            {
                currentFileRetryCount++;

                if (currentFileRetryCount <= MaxFileRetries && DownloadList.Count > 0)
                {
                    string failedPath = DownloadList[0].TargetPath;
                    if (File.Exists(failedPath))
                    {
                        try { File.Delete(failedPath); }
                        catch { /* best-effort - the retry will overwrite it anyway */ }
                    }

                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(10, 2 * currentFileRetryCount)));
                    Start(); // retries DownloadList[0]
                    return;
                }

                // Retries exhausted - stop rather than silently marking this file done.
                currentFileRetryCount = 0;
                string failedName = DownloadList.Count > 0 ? DownloadList[0].Name : "a game file";
                Custom_MessageBox.Show(
                    $"Failed to download {failedName} after several attempts:\n{e.Error.Message}\n\nCheck your connection and press Update again to retry.",
                    "Update Failed",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);

                OnStopped(e); // e.Error is already set (AsyncCompletedEventArgs' constructor is protected, so this is reused, not rebuilt)
                return;
            }

            // Launcher 2.0.1: check every downloaded file against the SHA256 from the file list right away
            // (before: only at the next check). A wrong file is removed and downloaded again like a failed one.
            if (DownloadList.Count > 0 && !string.IsNullOrEmpty(DownloadList[0].Sha256))
            {
                string donePath = DownloadList[0].TargetPath;
                string expected = DownloadList[0].Sha256;
                bool good;
                try { good = string.Equals(await Task.Run(() => ComputeSha256(donePath)), expected, StringComparison.OrdinalIgnoreCase); }
                catch { good = false; }

                if (!good)
                {
                    currentFileRetryCount++;
                    try { if (File.Exists(donePath)) File.Delete(donePath); } catch { }

                    if (currentFileRetryCount <= MaxFileRetries)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(Math.Min(10, 2 * currentFileRetryCount)));
                        Start(); // downloads DownloadList[0] again
                        return;
                    }

                    currentFileRetryCount = 0;
                    Custom_MessageBox.Show(
                        $"{DownloadList[0].Name} did not pass the file check after several attempts.\n\nCheck your connection and press Update again to retry.",
                        "Update Failed",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    OnStopped(new AsyncCompletedEventArgs(new InvalidDataException("checksum mismatch"), false, null));
                    return;
                }
            }

            currentFileRetryCount = 0;
            TotalSizeDownloaded += DownloadList[0].Size;

            DownloadList.RemoveAt(0);

            if (DownloadList.Count > 0) // continue what's left
            {
                Start();
            }
            else // all downloads completed
            {
                OnCompleted(e);
            }
        }
    }
}
