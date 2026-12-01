using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Ambilight.Chroma;
using Ambilight.DesktopDuplication;
using Ambilight.GUI;
using Ambilight.Util;
using NLog;

namespace Ambilight.Logic
{
    /// <summary>
    /// This Class manages the Logic of the software. Handling the settings, Image Manipulation and logic functions
    /// </summary>
    class LogicManager
    {
        private readonly Logger logger = LogManager.GetCurrentClassLogger();

        private readonly TraySettings settings;
        private ChromaSdk _chroma;

        private KeyboardLogic _keyboardLogic;
        private MousePadLogic _mousePadLogic;
        private MouseLogic _mouseLogic;
        private LinkLogic _linkLogic;
        private HeadsetLogic _headsetLogic;
        private KeypadLogic _keypadLogic;

        private DesktopDuplicatorReader _reader;
        private SynapseWatcher _watcher;

        public LogicManager(TraySettings settings)
        {
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            StartLogic();
        }

        private void StartLogic()
        {
            _chroma = new ChromaSdk();

            // Registers the app once Synapse is ready, and again whenever Synapse or the
            // Chroma SDK service restarts. Frames sent before that are simply skipped.
            _watcher = new SynapseWatcher(
                _chroma,
                () => _chroma.Initialize(
                    "Ambilight for Razer devices",
                    "Shows an ambilight effect on your Razer Chroma devices",
                    // Title kept unchanged: Synapse may know the app by it
                    "Bl4nk4242 (fork of Razer Ambilight by Nico Jeske)",
                    "https://github.com/Bl4nk4242/Razer-Ambilight-Updated"),
                ex =>
                {
                    MessageBox.Show(
                        ex.Message + "\n\nMake sure Razer Synapse and the Razer Chroma app are installed and running, " +
                        "and that \"Chroma Connect\" / third-party apps are allowed in the Chroma app.",
                        "Razer Ambilight", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    Environment.Exit(1);
                });
            _watcher.AutoRestartEnabled = () => settings.AutoRestartSynapseEnabled;
            _watcher.AnyDeviceEnabled = () => settings.AnyDeviceEnabled;
            _watcher.Notify = settings.ShowNotification;
            settings.ReconnectRequested += (s, e) => _watcher.RequestReconnect();
            _watcher.Start();

            AppDomain.CurrentDomain.ProcessExit += (s, e) =>
            {
                _watcher.Dispose();
                _chroma.Dispose();
            };

            _keyboardLogic = new KeyboardLogic(settings, _chroma);
            _mousePadLogic = new MousePadLogic(settings, _chroma);
            _mouseLogic = new MouseLogic(settings, _chroma);
            _linkLogic = new LinkLogic(settings, _chroma);
            _headsetLogic = new HeadsetLogic(settings, _chroma);
            _keypadLogic = new KeypadLogic(settings, _chroma);

            _reader = new DesktopDuplicatorReader(this, settings);
        }

        /// <summary>
        /// Processes a captured Screenshot and create an Ambilight effect for the selected devices
        /// </summary>
        public void ProcessNewImage(Bitmap img)
        {
            // Nothing to do while the SDK is (re)connecting or when every device is disabled
            if (_chroma == null || !_chroma.IsInitialized || !settings.AnyDeviceEnabled) return;

            // The frame is reduced once; every device reads its grid from the same buffer
            _frame.Load(img);

            foreach (IDeviceLogic logic in EnabledDevices())
            {
                try
                {
                    logic.Process(_frame);
                }
                catch (Exception ex)
                {
                    logger.Error(ex, $"{logic.GetType().Name} failed");
                }
            }
        }

        private readonly FrameSampler _frame = new FrameSampler();

        private IEnumerable<IDeviceLogic> EnabledDevices()
        {
            if (settings.KeyboardEnabled) yield return _keyboardLogic;
            if (settings.PadEnabled) yield return _mousePadLogic;
            if (settings.MouseEnabled) yield return _mouseLogic;
            if (settings.LinkEnabled) yield return _linkLogic;
            if (settings.HeadsetEnabled) yield return _headsetLogic;
            if (settings.KeypadEnabled) yield return _keypadLogic;
        }
    }
}
