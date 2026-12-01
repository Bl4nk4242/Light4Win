using System;
using System.Runtime.InteropServices;

namespace Ambilight.Chroma
{
    /// <summary>
    /// Low level bindings to the native Razer Chroma SDK (RzChromaSDK64.dll).
    /// The library is loaded at runtime with LoadLibrary/GetProcAddress, as recommended by Razer,
    /// so the application can report a clean error when Synapse / the Chroma SDK is not installed.
    /// Layouts follow RzChromaSDKTypes.h of Chroma SDK v4.x.
    /// </summary>
    internal static class ChromaNative
    {
        // --- Effect types (RzChromaSDKTypes.h) -------------------------------------------------

        public static class KeyboardEffect
        {
            public const int None = 0;
            public const int Custom = 2;     // Color[6][22]
            public const int Static = 4;
            public const int CustomKey = 8;  // Color[6][22] + Key[6][22]
            public const int Custom2 = 9;    // Keyboard::v2 : Color[8][24] + Key[6][22]
        }

        public static class MouseEffect
        {
            public const int None = 0;
            public const int Custom = 3;     // Color[30]
            public const int Static = 6;
            public const int Custom2 = 8;    // Color[9][7]
        }

        public static class MousepadEffect
        {
            public const int None = 0;
            public const int Custom = 2;     // Color[15]
            public const int Static = 4;
            public const int Custom2 = 6;    // Mousepad::v2 : Color[20]
        }

        public static class HeadsetEffect
        {
            public const int None = 0;
            public const int Static = 1;
            public const int Custom = 4;     // Color[5]
        }

        public static class KeypadEffect
        {
            public const int None = 0;
            public const int Custom = 2;     // Color[4][5]
            public const int Static = 5;
        }

        public static class ChromaLinkEffect
        {
            public const int None = 0;
            public const int Custom = 1;     // Color[5]
            public const int Static = 2;
        }

        // --- APPINFOTYPE -----------------------------------------------------------------------

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct AppInfo
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string Title;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 1024)]
            public string Description;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string AuthorName;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string AuthorContact;

            /// <summary>Bit field: 0x01 keyboard, 0x02 mouse, 0x04 headset, 0x08 mousepad, 0x10 keypad, 0x20 ChromaLink.</summary>
            public uint SupportedDevice;

            /// <summary>0x01 = utility / application, 0x02 = game.</summary>
            public uint Category;
        }

        public const uint DeviceKeyboard = 0x01;
        public const uint DeviceMouse = 0x02;
        public const uint DeviceHeadset = 0x04;
        public const uint DeviceMousepad = 0x08;
        public const uint DeviceKeypad = 0x10;
        public const uint DeviceChromaLink = 0x20;

        public const uint CategoryApplication = 0x01;

        // --- Function pointers -----------------------------------------------------------------

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int InitDelegate();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int InitSdkDelegate(ref AppInfo appInfo);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int UnInitDelegate();

        /// <summary>
        /// Create&lt;Device&gt;Effect(EFFECT_TYPE, PRZPARAM, RZEFFECTID*). Passing IntPtr.Zero as the
        /// effect id makes the SDK apply the effect immediately without storing it.
        /// </summary>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int CreateEffectDelegate(int effect, [In] uint[] param, IntPtr effectId);

        public static InitDelegate Init;
        public static InitSdkDelegate InitSdk;
        public static UnInitDelegate UnInit;
        public static CreateEffectDelegate CreateKeyboardEffect;
        public static CreateEffectDelegate CreateMouseEffect;
        public static CreateEffectDelegate CreateMousepadEffect;
        public static CreateEffectDelegate CreateHeadsetEffect;
        public static CreateEffectDelegate CreateKeypadEffect;
        public static CreateEffectDelegate CreateChromaLinkEffect;

        private static IntPtr _library = IntPtr.Zero;

        /// <summary>Ambilight is built for x64 only, so only the 64-bit SDK library is used.</summary>
        public const string LibraryName = "RzChromaSDK64.dll";

        /// <summary>Loads the native library and resolves all entry points.</summary>
        /// <returns>false if the Chroma SDK is not installed.</returns>
        public static bool Load()
        {
            if (_library != IntPtr.Zero) return true;

            _library = LoadLibrary(LibraryName);
            if (_library == IntPtr.Zero) return false;

            Init = Resolve<InitDelegate>("Init");
            InitSdk = Resolve<InitSdkDelegate>("InitSDK", optional: true);
            UnInit = Resolve<UnInitDelegate>("UnInit");
            CreateKeyboardEffect = Resolve<CreateEffectDelegate>("CreateKeyboardEffect");
            CreateMouseEffect = Resolve<CreateEffectDelegate>("CreateMouseEffect");
            CreateMousepadEffect = Resolve<CreateEffectDelegate>("CreateMousepadEffect");
            CreateHeadsetEffect = Resolve<CreateEffectDelegate>("CreateHeadsetEffect");
            CreateKeypadEffect = Resolve<CreateEffectDelegate>("CreateKeypadEffect");
            CreateChromaLinkEffect = Resolve<CreateEffectDelegate>("CreateChromaLinkEffect");
            return true;
        }

        private static T Resolve<T>(string name, bool optional = false) where T : class
        {
            IntPtr proc = GetProcAddress(_library, name);
            if (proc == IntPtr.Zero)
            {
                if (optional) return null;
                throw new EntryPointNotFoundException($"{LibraryName} does not export '{name}'.");
            }
            return Marshal.GetDelegateForFunctionPointer(proc, typeof(T)) as T;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string fileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true, ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string procName);
    }
}
