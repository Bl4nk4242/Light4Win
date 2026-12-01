using System;
using System.Diagnostics;
using NLog;

namespace Ambilight.Util
{
    /// <summary>
    /// Logs the real capture frame rate: every second for the first 10 seconds
    /// (every second forever in DEBUG builds), then every 5 minutes.
    /// </summary>
    sealed class FpsLogger : IDisposable
    {
        private static readonly Logger Log = LogManager.GetCurrentClassLogger();

        private readonly string _name;
        private readonly Stopwatch _window = Stopwatch.StartNew();
        private readonly Stopwatch _sinceLastLog = Stopwatch.StartNew();
        private int _framesInWindow;
        private int _logCount;

        public FpsLogger(string name)
        {
            _name = name ?? throw new ArgumentNullException(nameof(name));
        }

        public int Fps { get; private set; }

        /// <summary>Tracks a single frame. Called from the capture thread only.</summary>
        public void TrackSingleFrame()
        {
            _framesInWindow++;
            if (_window.ElapsedMilliseconds < 1000) return;

            Fps = (int)Math.Round(_framesInWindow * 1000.0 / _window.ElapsedMilliseconds);
            _framesInWindow = 0;
            _window.Restart();

            if (_sinceLastLog.Elapsed >= NextLogInterval())
            {
                _logCount++;
                _sinceLastLog.Restart();
                Log.Debug($"there were {Fps} frames for {_name} in the last second.");
            }
        }

        private TimeSpan NextLogInterval()
        {
#if DEBUG
            return TimeSpan.FromSeconds(1);
#else
            return _logCount < 10 ? TimeSpan.FromSeconds(1) : TimeSpan.FromMinutes(5);
#endif
        }

        public void Dispose()
        {
        }
    }
}
