using System;
using System.Threading;
using System.Windows.Forms;
using NLog;

namespace Ambilight
{
    /// <summary>
    /// Entry point
    /// </summary>
    internal class Program
    {
        private static readonly Logger logger = ConfigureLogging();

        private static Mutex _singleInstance;

        /// <summary>
        /// Logging is configured in code so that Ambilight.exe is a single file:
        /// %LOCALAPPDATA%\RazerAmbilight\logs\yyyy-MM-dd.log, Info and above, 7 days kept.
        /// </summary>
        private static Logger ConfigureLogging()
        {
            LogManager.Setup().LoadConfiguration(builder =>
                builder.ForLogger().FilterMinLevel(LogLevel.Info).WriteToFile(
                    fileName: "${specialfolder:folder=LocalApplicationData}/RazerAmbilight/logs/${shortdate}.log",
                    layout: "${longdate} ${uppercase:${level}} ${logger:shortName=true} ${message}${onexception:${newline}${exception:format=tostring}}",
                    maxArchiveFiles: 7,
                    archiveAboveSize: 5_000_000));
            return LogManager.GetLogger(typeof(Program).FullName);
        }

        private static void Main(string[] args)
        {
            // Process-wide, before any thread or window: the forms are created on the tray thread
            Application.SetHighDpiMode(HighDpiMode.SystemAware);

            // Two instances would fight over the Desktop Duplication API and the Chroma SDK
            _singleInstance = new Mutex(true, @"Local\RazerAmbilight", out bool firstInstance);
            if (!firstInstance)
            {
                MessageBox.Show("Razer Ambilight is already running (see the notification area).",
                    "Razer Ambilight", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                logger.Fatal(e.ExceptionObject as Exception, "Unhandled exception");

            logger.Info($" --- Razer Ambilight {typeof(Program).Assembly.GetName().Version} (.NET {Environment.Version}, Chroma SDK v4) ----");

            UpgradeSettings();

            GUI.TraySettings tray = new GUI.TraySettings();
            logger.Info("Tray Created");
            new Logic.LogicManager(tray);
        }

        /// <summary>
        /// .NET keeps the user settings per version (...\Ambilight_Path_hash\4.0.1.0\user.config):
        /// the first time a new version starts, take over the settings of the previous one.
        /// </summary>
        private static void UpgradeSettings()
        {
            Properties.Settings settings = Properties.Settings.Default;
            if (!settings.upgradeRequired) return;

            try
            {
                settings.Upgrade();
                settings.upgradeRequired = false;
                settings.Save();
                logger.Info("First start of this version: settings of the previous version carried over (if any)");
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Could not carry over the settings of the previous version");
            }
        }
    }
}
