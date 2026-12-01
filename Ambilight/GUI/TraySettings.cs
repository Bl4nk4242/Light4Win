using Microsoft.VisualBasic;
using Microsoft.Win32;
using NLog;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Ambilight.Chroma;

namespace Ambilight.GUI
{
    /// <summary>
    /// This class handles the settings, as well as the tray icon
    /// </summary>
    public class TraySettings
    {
        public int Tickrate { get; private set; }
        public float Saturation { get; private set; }
        /// <summary>Stored keyboard width, &lt;= 0 means "use the full grid of the active layout".</summary>
        public int KeyboardWidth { get; private set; }
        /// <summary>Stored keyboard height, &lt;= 0 means "use the full grid of the active layout".</summary>
        public int KeyboardHeight { get; private set; }
        /// <summary>Use the Chroma SDK v4 extended layouts (keyboard 8x24, mousepad 20 LEDs).</summary>
        public bool ExtendedLayoutsEnabled { get; private set; }
        /// <summary>Restart Razer Synapse automatically when it ignores Ambilight.</summary>
        public bool AutoRestartSynapseEnabled { get; private set; }

        /// <summary>True when at least one device type is enabled.</summary>
        public bool AnyDeviceEnabled => KeyboardEnabled || MouseEnabled || PadEnabled || HeadsetEnabled || KeypadEnabled || LinkEnabled;
        public bool KeyboardEnabled { get; private set; }
        public bool MouseEnabled { get; private set; }
        public bool LinkEnabled { get; private set; }
        public bool PadEnabled { get; private set; }
        public bool HeadsetEnabled { get; private set; }
        public bool KeypadEnabled { get; private set; }
        public bool AmbiModeEnabled { get; private set; }
        /// <summary>Ultrawide screen mode: which centred part of the screen is mapped to the keyboard / keypad.</summary>
        public UltrawideMode Ultrawide { get; private set; }
        public bool UltrawideModeEnabled => Ultrawide != UltrawideMode.Off;

        /// <summary>Fraction of the screen width kept (centred): the 16:9 part of a 21:9 or 32:9 screen.</summary>
        public double UltrawideKeepWidth
        {
            get
            {
                switch (Ultrawide)
                {
                    case UltrawideMode.Ratio21x9: return 16.0 / 21.0;
                    case UltrawideMode.Ratio32x9: return 16.0 / 32.0;
                    default: return 1.0;
                }
            }
        }
        public bool AutostartEnabled { get; private set; }
        public int SelectedMonitor { get; set; }

        private NotifyIcon notifyIcon;

        /// <summary>Raised by the "Reconnect to Razer Chroma" tray entry.</summary>
        public event EventHandler ReconnectRequested;

        private readonly Logger logger = LogManager.GetCurrentClassLogger();


        public TraySettings()
        {
            KeyboardWidth = -1;
            KeyboardHeight = -1;
            loadConfig();
            Thread trayThread = new Thread(InitializeTray) { Name = "Tray" };
            trayThread.SetApartmentState(ApartmentState.STA); // required by WinForms
            trayThread.Start();
        }

        /// <summary>
        /// Loads stored config values from storage.
        /// </summary>
        private void loadConfig()
        {
            try
            {
                Tickrate = Math.Abs(Properties.Settings.Default.tickrate);
                Saturation = Properties.Settings.Default.saturation;
                int _keyboardHeightProperty = Properties.Settings.Default.keyboardHeight;
                int _keyboardWidthProperty = Properties.Settings.Default.keyboardWidth;
                AutostartEnabled = Properties.Settings.Default.autostartEnabled;
                SelectedMonitor = Properties.Settings.Default.monitor;
               


                ExtendedLayoutsEnabled = Properties.Settings.Default.extendedLayoutsEnabled;
                AutoRestartSynapseEnabled = Properties.Settings.Default.autoRestartSynapse;

                // <= 0 or out of range = automatic (full grid of the active layout)
                KeyboardWidth = _keyboardWidthProperty > 0 && _keyboardWidthProperty <= ChromaLayout.KeyboardExtendedColumns
                    ? _keyboardWidthProperty : -1;
                KeyboardHeight = _keyboardHeightProperty > 0 && _keyboardHeightProperty <= ChromaLayout.KeyboardExtendedRows
                    ? _keyboardHeightProperty : -1;
            }
            catch (SettingsPropertyNotFoundException)
            {
                Tickrate = 5;
                Saturation = 1f;
            }

            logger.Info("Autostart: " + AutostartEnabled);
            logger.Info("Keyboard width: " + KeyboardWidth);
            logger.Info("Keyboard height: " + KeyboardHeight);
            logger.Info("Max FPS: " + Tickrate);
            logger.Info("Saturation: " + Saturation);
            logger.Info("Extended layouts (Chroma SDK v4): " + ExtendedLayoutsEnabled);
        }

        /// <summary>Keyboard width to use for the given layout (6x22 legacy or 8x24 extended).</summary>
        public int GetKeyboardWidth(bool extended)
        {
            int max = extended ? ChromaLayout.KeyboardExtendedColumns : ChromaLayout.KeyboardColumns;
            if (KeyboardWidth <= 0 || KeyboardWidth > max || IsLegacyFullSize(extended)) return max;
            return KeyboardWidth;
        }

        /// <summary>Keyboard height to use for the given layout (6x22 legacy or 8x24 extended).</summary>
        public int GetKeyboardHeight(bool extended)
        {
            int max = extended ? ChromaLayout.KeyboardExtendedRows : ChromaLayout.KeyboardRows;
            if (KeyboardHeight <= 0 || KeyboardHeight > max || IsLegacyFullSize(extended)) return max;
            return KeyboardHeight;
        }

        /// <summary>A stored 22x6 size (the old default) is upgraded to the full 24x8 grid in extended mode.</summary>
        private bool IsLegacyFullSize(bool extended)
        {
            return extended && KeyboardWidth == ChromaLayout.KeyboardColumns && KeyboardHeight == ChromaLayout.KeyboardRows;
        }

        /// <summary>
        /// Initializes the tray icons
        /// </summary>
        private void InitializeTray()
        {
            // (DPI awareness is set for the whole process at the start of Program.Main)
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            
            ToolStripMenuItem _keyboardEnabled = new ToolStripMenuItem("Keyboard enabled", null, (sender, args) =>
            {
                EnableMenuItemOnClick(sender, args);
                Properties.Settings.Default.keyboardEnabled = (sender as ToolStripMenuItem).Checked;
                KeyboardEnabled = (sender as ToolStripMenuItem).Checked;
                Properties.Settings.Default.Save();
            });

            ToolStripMenuItem _mouseEnabled = new ToolStripMenuItem("Mouse enabled", null, (sender, args) =>
            {
                EnableMenuItemOnClick(sender, args);
                Properties.Settings.Default.mouseEnabled = (sender as ToolStripMenuItem).Checked;
                MouseEnabled = (sender as ToolStripMenuItem).Checked;
                Properties.Settings.Default.Save();
            });

            ToolStripMenuItem _mousematEnabled = new ToolStripMenuItem("Mousemat enabled", null, (sender, args) =>
            {
                EnableMenuItemOnClick(sender, args);
                Properties.Settings.Default.mousematEnabled = (sender as ToolStripMenuItem).Checked;
                PadEnabled = (sender as ToolStripMenuItem).Checked;
                Properties.Settings.Default.Save();
            });
            
            ToolStripMenuItem _headsetEnabled = new ToolStripMenuItem("Headset enabled", null, (sender, args) =>
            {
                EnableMenuItemOnClick(sender, args);
                Properties.Settings.Default.headsetEnabled = (sender as ToolStripMenuItem).Checked;
                HeadsetEnabled = (sender as ToolStripMenuItem).Checked;
                Properties.Settings.Default.Save();
            });
            
            ToolStripMenuItem _keypadEnabled = new ToolStripMenuItem("Keypad enabled", null, (sender, args) =>
            {
                EnableMenuItemOnClick(sender, args);
                Properties.Settings.Default.keypadEnabled = (sender as ToolStripMenuItem).Checked;
                KeypadEnabled = (sender as ToolStripMenuItem).Checked;
                Properties.Settings.Default.Save();
            });

            ToolStripMenuItem _linkEnabled = new ToolStripMenuItem("LinkChroma enabled", null, (sender, args) =>
            {
                EnableMenuItemOnClick(sender, args);
                Properties.Settings.Default.linkEnabled = (sender as ToolStripMenuItem).Checked;
                LinkEnabled = (sender as ToolStripMenuItem).Checked;
                Properties.Settings.Default.Save();
            });

            ToolStripMenuItem _ambiModeEnabled = new ToolStripMenuItem("'Real' ambient mode (screen edges)", null, (sender, args) =>
            {
                EnableMenuItemOnClick(sender, args);
                Properties.Settings.Default.ambiEnabled = (sender as ToolStripMenuItem).Checked;
                AmbiModeEnabled = (sender as ToolStripMenuItem).Checked;
                Properties.Settings.Default.Save();
            });

            // "Ultrawide" sub menu: Off / 21:9 / 32:9 (radio items)
            var _ultrawideMenu = new ToolStripMenuItem("Ultrawide");
            var ultrawideItems = new[]
            {
                (Mode: UltrawideMode.Off, Item: new ToolStripMenuItem("Off (whole screen)")),
                (Mode: UltrawideMode.Ratio21x9, Item: new ToolStripMenuItem("21:9 (keep the 16:9 centre)")),
                (Mode: UltrawideMode.Ratio32x9, Item: new ToolStripMenuItem("32:9 (keep the 16:9 centre)")),
            };
            foreach (var entry in ultrawideItems)
            {
                entry.Item.Click += (sender, args) =>
                {
                    Ultrawide = entry.Mode;
                    foreach (var other in ultrawideItems) other.Item.Checked = other.Mode == entry.Mode;
                    _ultrawideMenu.Checked = UltrawideModeEnabled;
                    Properties.Settings.Default.ultrawideMode = (int)entry.Mode;
                    Properties.Settings.Default.ultrawideEnabled = UltrawideModeEnabled;
                    Properties.Settings.Default.Save();
                    logger.Info("Ultrawide mode: " + entry.Mode);
                };
                _ultrawideMenu.DropDownItems.Add(entry.Item);
            }

            ToolStripMenuItem _extendedLayouts = new ToolStripMenuItem("Extended layouts (Chroma SDK v4)", null, (sender, args) =>
            {
                EnableMenuItemOnClick(sender, args);
                Properties.Settings.Default.extendedLayoutsEnabled = (sender as ToolStripMenuItem).Checked;
                ExtendedLayoutsEnabled = (sender as ToolStripMenuItem).Checked;
                Properties.Settings.Default.Save();
            });

            ToolStripMenuItem _autoRestartSynapse = new ToolStripMenuItem("Auto-restart Synapse if it ignores Light4Win", null, (sender, args) =>
            {
                EnableMenuItemOnClick(sender, args);
                Properties.Settings.Default.autoRestartSynapse = (sender as ToolStripMenuItem).Checked;
                AutoRestartSynapseEnabled = (sender as ToolStripMenuItem).Checked;
                Properties.Settings.Default.Save();
            });

            ToolStripMenuItem _autostart = new ToolStripMenuItem("Autostart", null, (sender, args) =>
            {
                EnableMenuItemOnClick(sender, args);
                Properties.Settings.Default.autostartEnabled = (sender as ToolStripMenuItem).Checked;
                SetAutostart((sender as ToolStripMenuItem).Checked);
                AutostartEnabled = (sender as ToolStripMenuItem).Checked;
                Properties.Settings.Default.Save();
            });

            _keyboardEnabled.Checked = Properties.Settings.Default.keyboardEnabled;
            KeyboardEnabled = Properties.Settings.Default.keyboardEnabled;
            _mouseEnabled.Checked = Properties.Settings.Default.mouseEnabled;
            MouseEnabled = Properties.Settings.Default.mouseEnabled;
            _mousematEnabled.Checked = Properties.Settings.Default.mousematEnabled;
            PadEnabled = Properties.Settings.Default.mousematEnabled;
            _headsetEnabled.Checked = Properties.Settings.Default.headsetEnabled;
            HeadsetEnabled = Properties.Settings.Default.headsetEnabled;
            _keypadEnabled.Checked = Properties.Settings.Default.keypadEnabled;
            KeypadEnabled = Properties.Settings.Default.keypadEnabled;
            _linkEnabled.Checked = Properties.Settings.Default.linkEnabled;
            LinkEnabled = Properties.Settings.Default.linkEnabled;
            _ambiModeEnabled.Checked = Properties.Settings.Default.ambiEnabled;
            AmbiModeEnabled = Properties.Settings.Default.ambiEnabled;
            int storedUltrawide = Properties.Settings.Default.ultrawideMode;
            Ultrawide = Enum.IsDefined(typeof(UltrawideMode), storedUltrawide)
                ? (UltrawideMode)storedUltrawide
                // not set yet: the former on/off option meant 21:9
                : Properties.Settings.Default.ultrawideEnabled ? UltrawideMode.Ratio21x9 : UltrawideMode.Off;
            foreach (var entry in ultrawideItems) entry.Item.Checked = entry.Mode == Ultrawide;
            _ultrawideMenu.Checked = UltrawideModeEnabled;
            _extendedLayouts.Checked = ExtendedLayoutsEnabled;
            _autoRestartSynapse.Checked = AutoRestartSynapseEnabled;
            _autostart.Checked = IsAutostartEnabled();
            AutostartEnabled = _autostart.Checked;
            if (AutostartEnabled && AutostartNeedsRefresh()) SetAutostart(true);

            var components = new System.ComponentModel.Container();
            var contextMenu = new ContextMenuStrip();

            contextMenu.Items.Add("Change max fps", null, ChangeTickrateHandler);
            contextMenu.Items.Add("Change Saturation", null, ChangeSaturationHandler);
            contextMenu.Items.Add("Set Manual keyboard size", null, changeKeyboardSizeHandler);
            contextMenu.Items.Add("Change Monitor", null, changeMonitorHandler);
            contextMenu.Items.Add("Reconnect to Razer Chroma", null, (sender, args) => ReconnectRequested?.Invoke(this, EventArgs.Empty));
            contextMenu.Items.Add(new ToolStripSeparator());
            contextMenu.Items.Add(_ambiModeEnabled);
            contextMenu.Items.Add(_ultrawideMenu);
            contextMenu.Items.Add(_extendedLayouts);
            contextMenu.Items.Add(_autoRestartSynapse);
            contextMenu.Items.Add(_autostart);
            contextMenu.Items.Add(new ToolStripSeparator());

            contextMenu.Items.Add(_keyboardEnabled);
            contextMenu.Items.Add(_mouseEnabled);
            contextMenu.Items.Add(_mousematEnabled);
            contextMenu.Items.Add(_headsetEnabled);
            contextMenu.Items.Add(_keypadEnabled);
            contextMenu.Items.Add(_linkEnabled);
            
            contextMenu.Items.Add(new ToolStripSeparator());
            contextMenu.Items.Add("Exit", null, (sender, args) => { notifyIcon.Dispose();Environment.Exit(0); });


             notifyIcon = new NotifyIcon(components)
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application,
                Text = "Light4Win",
                Visible = true
            };

            logger.Info("Keyboard Enabled: " + _keyboardEnabled.Checked);
            logger.Info("Mouse Enabled: " + _mouseEnabled.Checked);
            logger.Info("Mousemat Enabled: " + _mousematEnabled.Checked);
            logger.Info("Headset Enabled: " + _headsetEnabled.Checked);
            logger.Info("Keypad Enabled: " + _keypadEnabled.Checked);
            logger.Info("ChromaLink Enabled: " + _linkEnabled.Checked);
            logger.Info("Ambilight mode: " + _ambiModeEnabled.Checked);
            logger.Info("Ultrawide mode: " + Ultrawide);

            notifyIcon.ContextMenuStrip = contextMenu;
            Application.Run();
        }

        /// <summary>Shows a balloon notification from the tray icon (any thread).</summary>
        public void ShowNotification(string message)
        {
            try
            {
                notifyIcon?.ShowBalloonTip(5000, "Light4Win", message, ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "Could not show the notification");
            }
        }

        private void changeMonitorHandler(object sender, EventArgs e)
        {
            Monitor monitorWindow = new Monitor(monitorChangedHandler,Properties.Settings.Default.monitor);
            monitorWindow.Show();
        }
        private void monitorChangedHandler(object sender, EventArgs e)
        {
            Properties.Settings.Default.monitor = ((ComboBox)sender).SelectedIndex;
            Properties.Settings.Default.Save();
            DialogResult result=MessageBox.Show("The application must be restarted to apply this change. Do you want to restart now ?", "Restart required", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (result == DialogResult.Yes)
            {
                notifyIcon.Dispose();
                System.Diagnostics.Process.Start(Application.ExecutablePath);
                Environment.Exit(0);
            }
                
        }

        /// <summary>
        /// Enables a MenuItem to be checkable
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private static void EnableMenuItemOnClick(object sender, EventArgs e)
        {
            ToolStripMenuItem item = sender as ToolStripMenuItem;
            item.Checked = !item.Checked;
        }
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "Light4Win";
        /// <summary>Run value used before the rename to Light4Win.</summary>
        private const string LegacyRunValueName = "RazerAmbilight";

        private static string AutostartCommand => $"\"{Environment.ProcessPath ?? Application.ExecutablePath}\"";

        /// <summary>Startup-folder shortcut used by the previous versions.</summary>
        private static string LegacyShortcutPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Ambilight.lnk");

        /// <summary>
        /// Enables or disables starting with Windows through the HKCU Run key
        /// (and removes the Startup-folder shortcut of the previous versions).
        /// </summary>
        private void SetAutostart(bool enabled)
        {
            try
            {
                using (RegistryKey run = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (enabled) run.SetValue(RunValueName, AutostartCommand);
                    else run.DeleteValue(RunValueName, false);
                    run.DeleteValue(LegacyRunValueName, false);
                }
                if (File.Exists(LegacyShortcutPath)) File.Delete(LegacyShortcutPath);
                logger.Info("Autostart " + (enabled ? "enabled" : "disabled"));
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Could not change the autostart setting");
                MessageBox.Show("Could not change the autostart setting: " + ex.Message, "Light4Win",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>True when the app starts with Windows (Run key, or a legacy value / shortcut).</summary>
        private static bool IsAutostartEnabled()
        {
            using (RegistryKey run = Registry.CurrentUser.OpenSubKey(RunKeyPath))
            {
                if (run?.GetValue(RunValueName) != null || run?.GetValue(LegacyRunValueName) != null) return true;
            }
            return File.Exists(LegacyShortcutPath);
        }

        /// <summary>
        /// True when autostart still uses a legacy entry or points to another exe (moved or renamed):
        /// it is then rewritten for this exe.
        /// </summary>
        private static bool AutostartNeedsRefresh()
        {
            using (RegistryKey run = Registry.CurrentUser.OpenSubKey(RunKeyPath))
            {
                if (run?.GetValue(LegacyRunValueName) != null || File.Exists(LegacyShortcutPath)) return true;
                return !string.Equals(run?.GetValue(RunValueName) as string, AutostartCommand, StringComparison.OrdinalIgnoreCase);
            }
        }
        private void changeKeyboardSizeHandler(object sender, EventArgs e)
        {
            KeyboardSizeControl k = new KeyboardSizeControl(keyboardSizeChangedHandler,
                GetKeyboardWidth(ExtendedLayoutsEnabled), GetKeyboardHeight(ExtendedLayoutsEnabled), MaxKeyboardColumns, MaxKeyboardRows);
            k.Show();
        }

        private int MaxKeyboardColumns => ExtendedLayoutsEnabled ? ChromaLayout.KeyboardExtendedColumns : ChromaLayout.KeyboardColumns;
        private int MaxKeyboardRows => ExtendedLayoutsEnabled ? ChromaLayout.KeyboardExtendedRows : ChromaLayout.KeyboardRows;

        private void keyboardSizeChangedHandler(object sender, EventArgs e)
        {
            KeyboardSizeControl k = sender as KeyboardSizeControl;
            int KeyboardWidthSetting = k.GetTxtWidth();
            int KeyboardHeightSetting = k.GetTxtHeight();

            if (KeyboardWidthSetting <= 0 || KeyboardWidthSetting > MaxKeyboardColumns || KeyboardHeightSetting <= 0 || KeyboardHeightSetting > MaxKeyboardRows)
            {
                k.errorReport("Input invalid");
                return;
            }

            KeyboardHeight = KeyboardHeightSetting;
            KeyboardWidth = KeyboardWidthSetting;


            Properties.Settings.Default.keyboardWidth = KeyboardWidthSetting;
            Properties.Settings.Default.keyboardHeight = KeyboardHeightSetting;
            Properties.Settings.Default.Save();

        }

        /// <summary>
        /// Enables the user to manually change the saturation
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ChangeSaturationHandler(object sender, EventArgs e)
        {
            SaturationControl c = new SaturationControl(SaturationChangedHandler, Saturation * 100);
            c.ShowDialog();
        }

        private void SaturationChangedHandler(object sender, EventArgs e)
        {
            var trackBar = (TrackBar)sender;
            float value = trackBar.Value;
            Saturation = value / 100f;
            Properties.Settings.Default.saturation = Saturation;
            Properties.Settings.Default.Save();
        }

        /// <summary>
        /// Enables the user to manually change the tickrate with the trayicon.
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ChangeTickrateHandler(object sender, EventArgs e)
        {
            var tickrateString = Interaction.InputBox("New max fps", "change max fps", Tickrate.ToString());
            var newTickrate = Tickrate;
            if (!int.TryParse(tickrateString, out newTickrate) || newTickrate < 1 || newTickrate > 200)
            {
                MessageBox.Show("Invalid input.", "Eror", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            Tickrate = newTickrate;
            Properties.Settings.Default["tickrate"] = Tickrate;
            Properties.Settings.Default.Save();
        }
    }
    /// <summary>Ultrawide screen handling: the keyboard / keypad show the 16:9 centre of the screen.</summary>
    public enum UltrawideMode
    {
        Off = 0,
        Ratio21x9 = 1,
        Ratio32x9 = 2
    }
}
