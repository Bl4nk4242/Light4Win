using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using NLog;

namespace Ambilight.Chroma
{
    /// <summary>
    /// Works around a Razer Synapse 4 issue: the hidden Synapse dashboard page that hands the
    /// lighting over to Chroma SDK apps ("ChromaConnect UI - onAppsChange") is hibernated about
    /// two minutes after Synapse starts. An SDK app started after that is registered by the SDK
    /// but ignored by Synapse, which keeps its own effects ("software" lighting state) until it
    /// is restarted. On start, Synapse looks at the running SDK apps and takes them over.
    /// </summary>
    internal static class SynapseLightingState
    {
        private static readonly Logger Log = LogManager.GetCurrentClassLogger();

        private static readonly string LogDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Razer", "RazerAppEngine", "User Data", "Logs");

        // e.g. "[2026/11/29 13:16:34.734] info: LightingManager.setLightingState(chromaConnect, callerFn:...) ==><== lightingState:chromaConnect"
        private static readonly Regex StateLine = new Regex(
            @"^\[(\d{4}/\d\d/\d\d \d\d:\d\d:\d\d\.\d{3})\][^\r\n]*setLightingState\([^\r\n]*==><== lightingState:(\w+)",
            RegexOptions.Compiled | RegexOptions.Multiline);

        public enum Takeover
        {
            /// <summary>Log not found or unreadable: no decision possible.</summary>
            Unknown,
            /// <summary>Synapse has not changed its lighting state since the given time.</summary>
            NoChange,
            /// <summary>Synapse switched to SDK lighting (chromaConnect) since the given time.</summary>
            TakenOver,
            /// <summary>Synapse went back to its own effects since the given time.</summary>
            Ignored
        }

        /// <summary>
        /// Looks at the lighting states Synapse logged since <paramref name="since"/> (local time).
        /// A hibernated Synapse page logs nothing, so "no change since we registered" means ignored too.
        /// </summary>
        public static Takeover GetTakeover(DateTime since)
        {
            try
            {
                if (!Directory.Exists(LogDirectory)) return Takeover.Unknown;

                var files = new DirectoryInfo(LogDirectory).GetFiles("lighting-engine*.log")
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .Take(2)
                    .Reverse();

                string last = null;
                bool any = false;
                foreach (FileInfo file in files)
                {
                    foreach (Match m in StateLine.Matches(ReadTail(file.FullName)))
                    {
                        any = true;
                        if (DateTime.TryParseExact(m.Groups[1].Value, "yyyy/MM/dd HH:mm:ss.fff",
                                System.Globalization.CultureInfo.InvariantCulture,
                                System.Globalization.DateTimeStyles.AssumeLocal, out DateTime at) && at >= since)
                        {
                            last = m.Groups[2].Value;
                        }
                    }
                }

                if (!any) return Takeover.Unknown;
                if (last == null) return Takeover.NoChange;
                return last == "software" ? Takeover.Ignored : Takeover.TakenOver;
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Could not read the Synapse lighting engine log");
                return Takeover.Unknown;
            }
        }

        private const string DefaultSynapseArguments = "--url-params=apps=synapse,chroma-app --launch-force-hidden=synapse,chroma-app";

        /// <summary>
        /// Last lighting state written by the Synapse lighting engine ("chromaConnect" when an SDK app
        /// drives the devices, "software" when Synapse shows its own effects), or null if unknown.
        /// </summary>
        public static string ReadCurrentState()
        {
            try
            {
                if (!Directory.Exists(LogDirectory)) return null;

                // lighting-engine.log, lighting-engine1.log ... rotate: take the most recently written ones
                var files = new DirectoryInfo(LogDirectory).GetFiles("lighting-engine*.log")
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .Take(2);

                foreach (FileInfo file in files)
                {
                    string state = LastStateIn(file.FullName);
                    if (state != null) return state;
                }
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Could not read the Synapse lighting engine log");
            }
            return null;
        }

        private static string LastStateIn(string path)
        {
            const int tailBytes = 256 * 1024;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long start = Math.Max(0, stream.Length - tailBytes);
            stream.Seek(start, SeekOrigin.Begin);
            var buffer = new byte[stream.Length - start];
            int read = stream.Read(buffer, 0, buffer.Length);
            string text = Encoding.UTF8.GetString(buffer, 0, read);

            MatchCollection matches = StateLine.Matches(text);
            return matches.Count > 0 ? matches[matches.Count - 1].Groups[2].Value : null;
        }

        private static string ReadTail(string path)
        {
            const int tailBytes = 512 * 1024;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long start = Math.Max(0, stream.Length - tailBytes);
            stream.Seek(start, SeekOrigin.Begin);
            var buffer = new byte[stream.Length - start];
            int read = stream.Read(buffer, 0, buffer.Length);
            return Encoding.UTF8.GetString(buffer, 0, read);
        }

        /// <summary>
        /// Closes Razer Synapse through its official switch (--exit-application, used by the Razer
        /// installer) and starts it again hidden, with the command line of its Windows autostart entry.
        /// </summary>
        /// <returns>true if Synapse was started again.</returns>
        public static bool RestartSynapse(CancellationToken token)
        {
            string exe = FindSynapseExecutable(out string arguments);
            if (exe == null)
            {
                Log.Warn("RazerAppEngine.exe not found, cannot restart Synapse");
                return false;
            }

            Log.Info($"Restarting Razer Synapse: {exe} --exit-application");
            try
            {
                using (Process.Start(new ProcessStartInfo(exe, "--exit-application") { UseShellExecute = false })) { }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not ask Synapse to exit");
                return false;
            }

            // Wait for every RazerAppEngine process to be gone
            var waited = Stopwatch.StartNew();
            while (Process.GetProcessesByName("RazerAppEngine").Length > 0)
            {
                if (waited.Elapsed > TimeSpan.FromSeconds(45))
                {
                    Log.Warn("Synapse did not exit within 45 s, giving up the restart");
                    return false;
                }
                if (token.WaitHandle.WaitOne(500)) return false;
            }

            if (token.WaitHandle.WaitOne(2000)) return false;

            Log.Info($"Starting Razer Synapse: {exe} {arguments}");
            try
            {
                using (Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) })) { }
                return true;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not start Synapse again");
                return false;
            }
        }

        /// <summary>Location and autostart arguments of RazerAppEngine.exe (Synapse 4).</summary>
        private static string FindSynapseExecutable(out string arguments)
        {
            arguments = DefaultSynapseArguments;

            // The Windows autostart entry holds the exact command line Synapse is normally started with
            foreach (RegistryKey root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                using RegistryKey run = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
                if (run?.GetValue("RazerAppEngine") is string command && SplitCommand(command, out string exe, out string args) && File.Exists(exe))
                {
                    if (!string.IsNullOrWhiteSpace(args)) arguments = args;
                    return exe;
                }
            }

            // Fallback: a running instance, then the default install folder
            foreach (Process p in Process.GetProcessesByName("RazerAppEngine"))
            {
                try
                {
                    string path = p.MainModule?.FileName;
                    if (path != null)
                    {
                        // app-4.x.y\RazerAppEngine.exe -> the launcher one folder up starts the current version
                        string launcher = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(path)) ?? "", "RazerAppEngine.exe");
                        return File.Exists(launcher) ? launcher : path;
                    }
                }
                catch (Exception)
                {
                    // access denied: try the next one
                }
                finally
                {
                    p.Dispose();
                }
            }

            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string fallback = Path.Combine(programFiles, "Razer", "RazerAppEngine", "RazerAppEngine.exe");
            return File.Exists(fallback) ? fallback : null;
        }

        private static bool SplitCommand(string command, out string exe, out string args)
        {
            command = command.Trim();
            if (command.StartsWith("\""))
            {
                int end = command.IndexOf('"', 1);
                if (end > 0)
                {
                    exe = command.Substring(1, end - 1);
                    args = command.Substring(end + 1).Trim();
                    return true;
                }
            }
            else
            {
                int exeEnd = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (exeEnd > 0)
                {
                    exe = command.Substring(0, exeEnd + 4);
                    args = command.Substring(exeEnd + 4).Trim();
                    return true;
                }
            }
            exe = args = null;
            return false;
        }
    }
}
