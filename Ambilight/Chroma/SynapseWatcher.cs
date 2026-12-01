using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using NLog;

namespace Ambilight.Chroma
{
    /// <summary>
    /// Keeps the Chroma SDK registration alive across Synapse restarts.
    ///
    /// Synapse only hands the lighting over to an SDK app when it sees that app start
    /// ("ChromaConnect onAppsChange"). When Synapse (RazerAppEngine) or the Chroma SDK service is
    /// restarted while Ambilight runs (update, sleep/resume, crash...), the new instance never
    /// sees that event and keeps its own effects. This watcher detects such restarts and
    /// re-registers the app once Synapse has finished loading.
    /// </summary>
    internal sealed class SynapseWatcher : IDisposable
    {
        private static readonly Logger Log = LogManager.GetCurrentClassLogger();

        /// <summary>Synapse 4 (RazerAppEngine) and Synapse 3 front-end processes.</summary>
        private static readonly string[] SynapseProcesses = { "RazerAppEngine", "Razer Synapse 3", "Razer Synapse" };

        /// <summary>Chroma SDK service processes.</summary>
        private static readonly string[] SdkProcesses = { "RzSDKService", "RzSDKServer", "RzChromaSDKService" };

        private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

        /// <summary>Time Synapse needs after starting before it reacts to SDK apps.</summary>
        private static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(15);

        /// <summary>Give up waiting for Synapse at startup after this time and connect anyway.</summary>
        private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(60);

        private readonly ChromaSdk _chroma;
        private readonly Action _connect;
        private readonly Action<Exception> _onFatal;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly ManualResetEventSlim _reconnectRequested = new ManualResetEventSlim(false);

        /// <param name="connect">First registration (ChromaSdk.Initialize with the app info).</param>
        /// <param name="onFatal">Called on the watcher thread when the Chroma SDK is not installed.</param>
        public SynapseWatcher(ChromaSdk chroma, Action connect, Action<Exception> onFatal)
        {
            _chroma = chroma;
            _connect = connect;
            _onFatal = onFatal;
        }

        public void Start()
        {
            new Thread(Run) { IsBackground = true, Name = "SynapseWatcher" }.Start();
        }

        /// <summary>Asks the watcher thread to re-register now (tray menu).</summary>
        public void RequestReconnect() => _reconnectRequested.Set();

        private void Run()
        {
            try
            {
                Watch(_cts.Token);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Synapse watcher stopped");
                _onFatal(ex);
            }
        }

        private void Watch(CancellationToken token)
        {

            WaitForSynapseAtStartup(token);
            if (token.IsCancellationRequested) return;

            ConnectWithRetry(initial: true, token);
            string signature = Signature();

            while (!token.IsCancellationRequested)
            {
                bool manual = _reconnectRequested.Wait(PollInterval, CancellationToken.None);
                if (token.IsCancellationRequested) return;

                if (manual)
                {
                    _reconnectRequested.Reset();
                    Log.Info("Manual reconnect requested");
                    ConnectWithRetry(initial: false, token);
                    signature = Signature();
                    continue;
                }

                string current = Signature();
                if (current == signature)
                {
                    if (CheckTakeover(token)) signature = Signature();
                    continue;
                }

                Log.Info($"Synapse / Chroma SDK restart detected ({signature} -> {current})");
                signature = current;
                if (!IsSynapseRunning())
                {
                    // Synapse closed: nothing to do until it comes back (signature changes again)
                    continue;
                }

                // Let Synapse load its lighting engine before registering again
                if (token.WaitHandle.WaitOne(SettleDelay)) return;
                ConnectWithRetry(initial: false, token);
                signature = Signature();
            }
        }

        // ---------------------------------------------------------------------------------------
        // Takeover check: is Synapse really letting Ambilight drive the lighting?
        // ---------------------------------------------------------------------------------------

        private static readonly TimeSpan TakeoverCheckInterval = TimeSpan.FromSeconds(30);

        /// <summary>Synapse must stay in "software" lighting this long before it is restarted.</summary>
        private static readonly TimeSpan TakeoverGracePeriod = TimeSpan.FromSeconds(60);

        private static readonly TimeSpan RestartCooldown = TimeSpan.FromMinutes(10);
        private const int MaxFailedRestarts = 2;

        private readonly Stopwatch _sinceTakeoverCheck = Stopwatch.StartNew();
        private DateTime? _ignoredSince;
        private DateTime _lastRestart = DateTime.MinValue;
        private int _failedRestarts;
        private bool _restartPending;
        private DateTime _restartedAt = DateTime.MinValue;

        /// <summary>Returns whether to restart Synapse automatically (tray setting).</summary>
        public Func<bool> AutoRestartEnabled { get; set; } = () => true;

        /// <summary>Returns whether at least one device is enabled in Ambilight.</summary>
        public Func<bool> AnyDeviceEnabled { get; set; } = () => true;

        /// <summary>Shows a notification to the user (tray balloon).</summary>
        public Action<string> Notify { get; set; } = _ => { };

        /// <returns>true when Synapse was restarted (the caller refreshes its restart signature).</returns>
        private bool CheckTakeover(CancellationToken token)
        {
            if (_sinceTakeoverCheck.Elapsed < TakeoverCheckInterval) return false;
            _sinceTakeoverCheck.Restart();

            if (!_chroma.IsInitialized || !IsSynapseRunning() || !AnyDeviceEnabled())
            {
                _ignoredSince = null;
                return false;
            }

            // Only lighting changes logged after our registration (or after our Synapse restart) count
            DateTime since = _chroma.ConnectedAt > _restartedAt ? _chroma.ConnectedAt : _restartedAt;
            var takeover = SynapseLightingState.GetTakeover(since);
            if (takeover == SynapseLightingState.Takeover.Unknown) return false; // log not found: do nothing

            if (takeover == SynapseLightingState.Takeover.TakenOver)
            {
                if (_restartPending || _ignoredSince != null)
                    Log.Info("Synapse lets Ambilight drive the lighting (chromaConnect)");
                _restartPending = false;
                _failedRestarts = 0;
                _ignoredSince = null;
                return false;
            }

            // NoChange (hibernated Synapse page never reacted) or Ignored (back to its own effects)
            DateTime reference = since > DateTime.Now - TakeoverGracePeriod ? since : DateTime.Now;
            _ignoredSince ??= reference;
            if (DateTime.Now - _ignoredSince < TakeoverGracePeriod) return false;
            Log.Info($"Synapse has not taken Ambilight over ({takeover}) since {_ignoredSince:HH:mm:ss}");

            if (_restartPending)
            {
                _restartPending = false;
                _failedRestarts++;
                Log.Warn($"Synapse still ignores Ambilight after a restart ({_failedRestarts}/{MaxFailedRestarts})");
                if (_failedRestarts >= MaxFailedRestarts)
                {
                    Notify("Razer Synapse keeps ignoring Ambilight. Check that Ambilight is allowed in Razer Chroma > Connect.");
                }
            }

            if (!AutoRestartEnabled() || _failedRestarts >= MaxFailedRestarts) return false;
            if (DateTime.Now - _lastRestart < RestartCooldown) return false;

            Log.Warn("Restarting Razer Synapse so that it takes Ambilight over");
            Notify("Razer Synapse ignored Ambilight: restarting Synapse...");
            _lastRestart = DateTime.Now;
            _ignoredSince = null;

            DateTime restartStarted = DateTime.Now;
            if (!SynapseLightingState.RestartSynapse(token)) return false;

            // When it starts, Synapse takes over the SDK apps already running (initLightingState):
            // no need to register again, just check what it logs from now on.
            _restartedAt = restartStarted;
            _restartPending = true;
            return true;
        }

        private void WaitForSynapseAtStartup(CancellationToken token)
        {
            var waited = Stopwatch.StartNew();
            if (IsSynapseRunning())
            {
                // Started together with Windows: Synapse may still be loading
                TimeSpan age = DateTime.Now - SynapseStartTime();
                if (age < SettleDelay) token.WaitHandle.WaitOne(SettleDelay - age);
                return;
            }

            Log.Info("Waiting for Razer Synapse to start...");
            while (!token.IsCancellationRequested && waited.Elapsed < StartupTimeout)
            {
                if (token.WaitHandle.WaitOne(PollInterval)) return;
                if (IsSynapseRunning())
                {
                    token.WaitHandle.WaitOne(SettleDelay);
                    return;
                }
            }
            Log.Warn("Razer Synapse not detected, connecting to the Chroma SDK anyway");
        }

        private void ConnectWithRetry(bool initial, CancellationToken token)
        {
            for (int attempt = 1; !token.IsCancellationRequested; attempt++)
            {
                try
                {
                    if (initial && !_chroma.IsInitialized) _connect();
                    else _chroma.Reconnect();
                    return;
                }
                catch (ChromaException ex) when (ex.Result == -1)
                {
                    throw; // SDK not installed: retrying is pointless
                }
                catch (Exception ex)
                {
                    TimeSpan delay = TimeSpan.FromSeconds(Math.Min(30, 2 * attempt));
                    Log.Warn(ex, $"Chroma SDK connection failed (attempt {attempt}), retrying in {delay.TotalSeconds}s");
                    if (token.WaitHandle.WaitOne(delay)) return;
                }
            }
        }

        private static bool IsSynapseRunning() => SynapseProcesses.Any(n => Process.GetProcessesByName(n).Length > 0);

        private static DateTime SynapseStartTime() => EarliestStart(SynapseProcesses) ?? DateTime.MinValue;

        /// <summary>Start times of Synapse and of the SDK service: changes when either restarts.</summary>
        private static string Signature()
        {
            return $"synapse={InstanceKey(SynapseProcesses)};sdk={InstanceKey(SdkProcesses)}";
        }

        private static DateTime? EarliestStart(string[] names)
        {
            DateTime? earliest = null;
            ForEachProcess(names, p =>
            {
                try
                {
                    DateTime start = p.StartTime;
                    if (earliest == null || start < earliest) earliest = start;
                }
                catch (Exception)
                {
                    // Service processes may deny access to StartTime
                }
            });
            return earliest;
        }

        /// <summary>
        /// Identifies the running instance: earliest start time when readable, otherwise the
        /// lowest process id (services running as SYSTEM deny access to StartTime).
        /// </summary>
        private static string InstanceKey(string[] names)
        {
            DateTime? start = EarliestStart(names);
            // second precision: the launcher process exits right after starting Synapse
            if (start != null) return start.Value.ToString("HH:mm:ss");

            int? lowestPid = null;
            ForEachProcess(names, p => lowestPid = lowestPid == null ? p.Id : Math.Min(lowestPid.Value, p.Id));
            return lowestPid?.ToString() ?? "none";
        }

        private static void ForEachProcess(string[] names, Action<Process> action)
        {
            foreach (string name in names)
            {
                foreach (Process p in Process.GetProcessesByName(name))
                {
                    try { action(p); }
                    finally { p.Dispose(); }
                }
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
        }
    }
}
