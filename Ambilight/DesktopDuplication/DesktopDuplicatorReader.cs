using NLog;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;

namespace Ambilight.DesktopDuplication
{
    /// <summary>
    /// Capture loop: reads the screen with <see cref="DesktopDuplicator"/> and hands every frame to the logic.
    /// </summary>
    internal class DesktopDuplicatorReader : IDesktopDuplicatorReader
    {
        // Errors of the expected interruptions: lock screen, UAC prompt, Ctrl+Alt+Del, display mode change,
        // sleep, remote session... The capture is simply retried until the desktop is available again.
        private const int DxgiErrorAccessLost = unchecked((int)0x887A0026);
        private const int DxgiErrorModeChangeInProgress = unchecked((int)0x887A0025);
        private const int DxgiErrorSessionDisconnected = unchecked((int)0x887A0028);
        private const int EAccessDenied = unchecked((int)0x80070005);

        private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(1);

        private readonly Logger _log = LogManager.GetCurrentClassLogger();
        private readonly Logic.LogicManager _logic;
        private readonly GUI.TraySettings settings;

        private CancellationTokenSource _cancellationTokenSource;
        private DesktopDuplicator _desktopDuplicator;

        /// <summary>Time since the capture became unavailable, null while capturing.</summary>
        private Stopwatch _unavailableFor;

        public DesktopDuplicatorReader(Logic.LogicManager logic, GUI.TraySettings settings)
        {
            this._logic = logic;
            this.settings = settings;

            _cancellationTokenSource = new CancellationTokenSource();
            CancellationToken token = _cancellationTokenSource.Token;
            new Thread(() => Run(token))
            {
                IsBackground = true,
                Priority = ThreadPriority.Normal,
                Name = "DesktopDuplicatorReader"
            }.Start();

            _log.Info("DesktopDuplicatorReader created.");
        }

        public bool IsRunning { get; private set; }

        public void Run(CancellationToken token)
        {
            if (IsRunning) throw new InvalidOperationException(nameof(DesktopDuplicatorReader) + " is already running!");

            IsRunning = true;
            _log.Debug("Started Desktop Duplication Reader.");
            Bitmap image = null;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    var frameTime = Stopwatch.StartNew();

                    Bitmap newImage;
                    try
                    {
                        newImage = GetNextFrame(image);
                    }
                    catch (Exception ex)
                    {
                        // The capture thread must never die (that would close the app): wait, then start over
                        OnCaptureUnavailable(ex);
                        token.WaitHandle.WaitOne(RetryDelay);
                        continue;
                    }

                    if (newImage == null)
                    {
                        // Nothing changed on screen before the timeout: simply retry
                        continue;
                    }
                    if (!ReferenceEquals(newImage, image)) image?.Dispose();
                    image = newImage;
                    OnCaptureAvailable();

                    try
                    {
                        _logic.ProcessNewImage(newImage);
                    }
                    catch (Exception ex)
                    {
                        _log.Error(ex, "Processing a frame failed");
                    }

                    // Honour the "max fps" setting; the Chroma SDK itself is not meant to be driven faster than ~60 fps
                    int minFrameTimeInMs = 1000 / Math.Max(1, Math.Min(settings.Tickrate, 60));
                    var elapsedMs = (int)frameTime.ElapsedMilliseconds;
                    if (elapsedMs < minFrameTimeInMs)
                    {
                        Thread.Sleep(minFrameTimeInMs - elapsedMs);
                    }
                }
            }
            finally
            {
                image?.Dispose();

                _desktopDuplicator?.Dispose();
                _desktopDuplicator = null;

                _log.Debug("Stopped Desktop Duplication Reader.");
                IsRunning = false;
            }
        }

        private Bitmap GetNextFrame(Bitmap reusableBitmap)
        {
            _desktopDuplicator ??= new DesktopDuplicator(0, settings.SelectedMonitor);

            try
            {
                return _desktopDuplicator.GetLatestFrame(reusableBitmap);
            }
            catch
            {
                // This duplication cannot be used any more (access lost, mode change...): a new one is created on the next try
                _desktopDuplicator.Dispose();
                _desktopDuplicator = null;
                throw;
            }
        }

        private void OnCaptureUnavailable(Exception ex)
        {
            if (_unavailableFor != null)
            {
                _log.Debug(ex, "Screen capture still unavailable");
                return;
            }

            _unavailableFor = Stopwatch.StartNew();
            if (IsExpectedInterruption(ex))
                _log.Info($"Screen capture paused (lock screen, UAC prompt, display change...): {ex.Message} Retrying every second.");
            else
                _log.Warn(ex, "Screen capture failed, retrying every second");
        }

        private void OnCaptureAvailable()
        {
            if (_unavailableFor == null) return;
            _log.Info($"Screen capture resumed after {_unavailableFor.Elapsed.TotalSeconds:0} s");
            _unavailableFor = null;
        }

        private static bool IsExpectedInterruption(Exception ex)
        {
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                if (e.HResult is DxgiErrorAccessLost or DxgiErrorModeChangeInProgress or DxgiErrorSessionDisconnected or EAccessDenied)
                    return true;
            }
            return false;
        }
    }
}
