using System;
using System.Drawing;
using System.Threading;
using NLog;

namespace Ambilight.Chroma
{
    /// <summary>
    /// Grid sizes of the Razer Chroma SDK v4 (RzChromaSDKTypes.h).
    /// </summary>
    public static class ChromaLayout
    {
        // Keyboard (legacy CHROMA_CUSTOM)
        public const int KeyboardRows = 6;
        public const int KeyboardColumns = 22;

        // Keyboard::v2 (CHROMA_CUSTOM2, extended grid incl. underglow / extra keys)
        public const int KeyboardExtendedRows = 8;
        public const int KeyboardExtendedColumns = 24;

        // Mouse (CHROMA_CUSTOM2)
        public const int MouseRows = 9;
        public const int MouseColumns = 7;

        // Mousepad
        public const int MousepadLeds = 15;
        public const int MousepadExtendedLeds = 20; // Mousepad::v2 (e.g. Firefly V2)

        public const int HeadsetLeds = 5;

        public const int KeypadRows = 4;
        public const int KeypadColumns = 5;

        public const int ChromaLinkLeds = 5;
    }

    /// <summary>
    /// Thin, thread-safe wrapper over the native Chroma SDK.
    /// </summary>
    public sealed class ChromaSdk : IDisposable
    {
        public const int RzResultSuccess = 0;

        private static readonly Logger Log = LogManager.GetCurrentClassLogger();

        private readonly object _lock = new object();
        private bool _initialized;

        // Reused buffers (layout = the native CUSTOM_EFFECT_TYPE structs)
        private readonly uint[] _keyboard = new uint[ChromaLayout.KeyboardRows * ChromaLayout.KeyboardColumns];
        private readonly uint[] _keyboardExtended = new uint[ChromaLayout.KeyboardExtendedRows * ChromaLayout.KeyboardExtendedColumns
                                                             + ChromaLayout.KeyboardRows * ChromaLayout.KeyboardColumns];
        private readonly uint[] _mousepad = new uint[ChromaLayout.MousepadLeds];
        private readonly uint[] _mousepadExtended = new uint[ChromaLayout.MousepadExtendedLeds];

        /// <summary>True when extended (CUSTOM2) keyboard effects were rejected by the SDK.</summary>
        public bool KeyboardExtendedUnsupported { get; private set; }

        /// <summary>True when extended (v2) mousepad effects were rejected by the SDK.</summary>
        public bool MousepadExtendedUnsupported { get; private set; }

        public bool IsInitialized => _initialized;

        /// <summary>Local time of the last successful registration with the SDK.</summary>
        public DateTime ConnectedAt { get; private set; } = DateTime.MinValue;

        /// <summary>
        /// Loads and initializes the SDK. Uses InitSDK (with application info, shown in the
        /// Razer Chroma app "Connect" list) when available, Init otherwise.
        /// </summary>
        public void Initialize(string title, string description, string author, string contact)
        {
            _appInfo = new ChromaNative.AppInfo
            {
                Title = title,
                Description = description,
                AuthorName = author,
                AuthorContact = contact,
                SupportedDevice = ChromaNative.DeviceKeyboard | ChromaNative.DeviceMouse | ChromaNative.DeviceHeadset
                                  | ChromaNative.DeviceMousepad | ChromaNative.DeviceKeypad | ChromaNative.DeviceChromaLink,
                Category = ChromaNative.CategoryApplication
            };
            Connect();
        }

        /// <summary>
        /// Unregisters and registers the application again. Synapse then sees a fresh
        /// "app started" event and gives the lighting back to this app, e.g. after
        /// Synapse / the Chroma services were restarted.
        /// </summary>
        public void Reconnect()
        {
            lock (_lock)
            {
                if (_initialized)
                {
                    _initialized = false;
                    try { ChromaNative.UnInit(); } catch (Exception ex) { Log.Warn(ex, "UnInit failed during reconnect"); }
                }
            }
            Thread.Sleep(500);
            Connect();
        }

        private ChromaNative.AppInfo _appInfo;

        private void Connect()
        {
            if (!ChromaNative.Load())
            {
                throw new ChromaException(
                    $"{ChromaNative.LibraryName} not found. Please install Razer Synapse / Razer Chroma (Chroma SDK).", -1);
            }

            int result;
            // Synapse reacts within milliseconds of InitSDK: keep the time from just before the call
            DateTime registeredAt = DateTime.Now.AddSeconds(-1);
            lock (_lock)
            {
                if (ChromaNative.InitSdk != null)
                {
                    result = ChromaNative.InitSdk(ref _appInfo);
                }
                else
                {
                    Log.Warn("InitSDK not exported by the installed Chroma SDK, falling back to Init()");
                    result = ChromaNative.Init();
                }
            }

            if (result != RzResultSuccess)
            {
                throw new ChromaException($"Chroma SDK initialization failed ({Describe(result)}).", result);
            }

            // Razer recommends waiting a moment after init before sending the first effect:
            // access is granted about one second later (see "Access state = 1" in the SDK logs).
            Thread.Sleep(1000);

            lock (_lock) _initialized = true;
            ConnectedAt = registeredAt;
            Log.Info($"Chroma SDK connected via {ChromaNative.LibraryName}");
        }

        // ------------------------------------------------------------------------------------
        // Keyboard
        // ------------------------------------------------------------------------------------

        /// <summary>Sets the keyboard. colors is [rows, columns] and may be 6x22 or 8x24.</summary>
        public void SetKeyboard(Color[,] colors, bool extended)
        {
            lock (_lock)
            {
                if (!_initialized) return;

                if (extended && !KeyboardExtendedUnsupported)
                {
                    Array.Clear(_keyboardExtended, 0, _keyboardExtended.Length); // Key[6][22] stays 0 = unused
                    Fill(colors, _keyboardExtended, ChromaLayout.KeyboardExtendedRows, ChromaLayout.KeyboardExtendedColumns);
                    int result = ChromaNative.CreateKeyboardEffect(ChromaNative.KeyboardEffect.Custom2, _keyboardExtended, IntPtr.Zero);
                    if (result == RzResultSuccess) return;

                    Log.Warn($"Extended keyboard effect rejected ({Describe(result)}), falling back to 6x22 grid");
                    KeyboardExtendedUnsupported = true;
                }

                Array.Clear(_keyboard, 0, _keyboard.Length);
                Fill(colors, _keyboard, ChromaLayout.KeyboardRows, ChromaLayout.KeyboardColumns);
                Check(ChromaNative.CreateKeyboardEffect(ChromaNative.KeyboardEffect.Custom, _keyboard, IntPtr.Zero), "keyboard");
            }
        }

        // ------------------------------------------------------------------------------------
        // Mouse (9x7 CUSTOM2 grid)
        // ------------------------------------------------------------------------------------

        private readonly uint[] _mouse = new uint[ChromaLayout.MouseRows * ChromaLayout.MouseColumns];

        public void SetMouse(Color[,] colors)
        {
            lock (_lock)
            {
                if (!_initialized) return;
                Fill(colors, _mouse, ChromaLayout.MouseRows, ChromaLayout.MouseColumns);
                Check(ChromaNative.CreateMouseEffect(ChromaNative.MouseEffect.Custom2, _mouse, IntPtr.Zero), "mouse");
            }
        }

        // ------------------------------------------------------------------------------------
        // Mousepad
        // ------------------------------------------------------------------------------------

        /// <summary>
        /// Sets the mousepad. 20 LEDs (Mousepad::v2, CHROMA_CUSTOM2) or 15 LEDs (legacy CHROMA_CUSTOM).
        /// If the SDK rejects the v2 effect, <see cref="MousepadExtendedUnsupported"/> becomes true and
        /// callers should send 15 LEDs from then on.
        /// </summary>
        public void SetMousepad(Color[] leds)
        {
            lock (_lock)
            {
                if (!_initialized) return;

                if (leds.Length >= ChromaLayout.MousepadExtendedLeds && !MousepadExtendedUnsupported)
                {
                    for (int i = 0; i < _mousepadExtended.Length; i++) _mousepadExtended[i] = ToRz(leds[i]);
                    int result = ChromaNative.CreateMousepadEffect(ChromaNative.MousepadEffect.Custom2, _mousepadExtended, IntPtr.Zero);
                    if (result == RzResultSuccess) return;

                    Log.Warn($"Extended mousepad effect rejected ({Describe(result)}), falling back to 15 LEDs");
                    MousepadExtendedUnsupported = true;
                    return;
                }

                for (int i = 0; i < _mousepad.Length; i++) _mousepad[i] = i < leds.Length ? ToRz(leds[i]) : 0;
                Check(ChromaNative.CreateMousepadEffect(ChromaNative.MousepadEffect.Custom, _mousepad, IntPtr.Zero), "mousepad");
            }
        }

        // ------------------------------------------------------------------------------------
        // Headset / Keypad / ChromaLink
        // ------------------------------------------------------------------------------------

        private readonly uint[] _headset = new uint[ChromaLayout.HeadsetLeds];
        private readonly uint[] _keypad = new uint[ChromaLayout.KeypadRows * ChromaLayout.KeypadColumns];
        private readonly uint[] _chromaLink = new uint[ChromaLayout.ChromaLinkLeds];

        public void SetHeadset(Color[] leds)
        {
            lock (_lock)
            {
                if (!_initialized) return;
                for (int i = 0; i < _headset.Length; i++) _headset[i] = i < leds.Length ? ToRz(leds[i]) : 0;
                Check(ChromaNative.CreateHeadsetEffect(ChromaNative.HeadsetEffect.Custom, _headset, IntPtr.Zero), "headset");
            }
        }

        public void SetKeypad(Color[,] colors)
        {
            lock (_lock)
            {
                if (!_initialized) return;
                Fill(colors, _keypad, ChromaLayout.KeypadRows, ChromaLayout.KeypadColumns);
                Check(ChromaNative.CreateKeypadEffect(ChromaNative.KeypadEffect.Custom, _keypad, IntPtr.Zero), "keypad");
            }
        }

        public void SetChromaLink(Color[] leds)
        {
            lock (_lock)
            {
                if (!_initialized) return;
                for (int i = 0; i < _chromaLink.Length; i++) _chromaLink[i] = i < leds.Length ? ToRz(leds[i]) : 0;
                Check(ChromaNative.CreateChromaLinkEffect(ChromaNative.ChromaLinkEffect.Custom, _chromaLink, IntPtr.Zero), "ChromaLink");
            }
        }

        // ------------------------------------------------------------------------------------

        public void Dispose()
        {
            lock (_lock)
            {
                if (!_initialized) return;
                _initialized = false;
                try
                {
                    ChromaNative.UnInit();
                    Log.Info("Chroma SDK uninitialized");
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "UnInit failed");
                }
            }
        }

        /// <summary>RZCOLOR / COLORREF = 0x00BBGGRR</summary>
        public static uint ToRz(Color c) => (uint)(c.R | (c.G << 8) | (c.B << 16));

        private static void Fill(Color[,] src, uint[] dst, int rows, int columns)
        {
            int srcRows = Math.Min(rows, src.GetLength(0));
            int srcCols = Math.Min(columns, src.GetLength(1));
            for (int r = 0; r < srcRows; r++)
                for (int c = 0; c < srcCols; c++)
                    dst[r * columns + c] = ToRz(src[r, c]);
        }

        private DateTime _lastErrorLog = DateTime.MinValue;

        private void Check(int result, string device)
        {
            if (result == RzResultSuccess) return;
            // Throttle: this is called for every frame
            if ((DateTime.UtcNow - _lastErrorLog).TotalSeconds < 10) return;
            _lastErrorLog = DateTime.UtcNow;
            Log.Warn($"Chroma SDK rejected {device} effect: {Describe(result)}");
        }

        public static string Describe(int result)
        {
            switch (result)
            {
                case 0: return "RZRESULT_SUCCESS";
                case 5: return "RZRESULT_ACCESS_DENIED";
                case 6: return "RZRESULT_INVALID_HANDLE";
                case 50: return "RZRESULT_NOT_SUPPORTED";
                case 87: return "RZRESULT_INVALID_PARAMETER";
                case 1062: return "RZRESULT_SERVICE_NOT_ACTIVE (is Razer Synapse / Chroma running?)";
                case 1152: return "RZRESULT_SINGLE_INSTANCE_APP";
                case 1167: return "RZRESULT_DEVICE_NOT_CONNECTED";
                case 1168: return "RZRESULT_NOT_FOUND";
                case 1235: return "RZRESULT_REQUEST_ABORTED";
                case 1247: return "RZRESULT_ALREADY_INITIALIZED";
                case 4309: return "RZRESULT_RESOURCE_DISABLED";
                case 4319: return "RZRESULT_DEVICE_NOT_AVAILABLE";
                case 5023: return "RZRESULT_NOT_VALID_STATE";
                case 259: return "RZRESULT_NO_MORE_ITEMS";
                case 126: return "RZRESULT_DLL_NOT_FOUND";
                case 127: return "RZRESULT_DLL_INVALID_SIGNATURE";
                case unchecked((int)0x80004005): return "RZRESULT_FAILED";
                default: return "RZRESULT " + result;
            }
        }
    }

    public class ChromaException : Exception
    {
        public int Result { get; }

        public ChromaException(string message, int result) : base(message)
        {
            Result = result;
        }
    }
}
