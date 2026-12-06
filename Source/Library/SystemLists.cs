using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Oracle_Lite.Library
{
    /// <summary>
    /// Launcher 2.0 phase 4: lists from the player's own PC for the Display and Sound pages.
    ///  * screen resolutions and refresh rates of the main monitor (the 3.3.5a client always opens there)
    ///  * sound outputs and microphones in DirectSound order - the same order the game numbers
    ///    them in Sound_OutputDriverIndex / Sound_VoiceChatInputDriverIndex (0 = System Default).
    /// </summary>
    internal static class SystemLists
    {
        public const string SystemDefault = "System Default";

        // ---------------- display ----------------

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion;
            public short dmDriverVersion;
            public short dmSize;
            public short dmDriverExtra;
            public int dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public int dmDisplayOrientation;
            public int dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel;
            public int dmPelsWidth;
            public int dmPelsHeight;
            public int dmDisplayFlags;
            public int dmDisplayFrequency;
            public int dmICMMethod;
            public int dmICMIntent;
            public int dmMediaType;
            public int dmDitherType;
            public int dmReserved1;
            public int dmReserved2;
            public int dmPanningWidth;
            public int dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);

        private static List<(int w, int h, int hz)> modes;

        private static List<(int w, int h, int hz)> Modes()
        {
            if (modes != null)
                return modes;
            var list = new List<(int, int, int)>();
            try
            {
                var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
                for (int i = 0; EnumDisplaySettings(null, i, ref dm); i++)
                {
                    if (dm.dmBitsPerPel >= 24 && dm.dmPelsWidth >= 800 && dm.dmPelsHeight >= 600)
                        list.Add((dm.dmPelsWidth, dm.dmPelsHeight, dm.dmDisplayFrequency));
                }
            }
            catch
            {
            }
            modes = list;
            return modes;
        }

        /// <summary>"1920x1080" ..., smallest first.</summary>
        public static List<string> Resolutions()
        {
            return Modes().Select(m => (m.w, m.h)).Distinct()
                .OrderBy(m => m.w).ThenBy(m => m.h)
                .Select(m => $"{m.w}x{m.h}").ToList();
        }

        /// <summary>Refresh rates the main monitor offers, lowest first.</summary>
        public static List<string> RefreshRates()
        {
            return Modes().Select(m => m.hz).Where(hz => hz > 1).Distinct()
                .OrderBy(hz => hz).Select(hz => hz.ToString()).ToList();
        }

        // ---------------- sound ----------------

        private delegate bool DSEnumCallback(IntPtr guid, [MarshalAs(UnmanagedType.LPWStr)] string description, [MarshalAs(UnmanagedType.LPWStr)] string module, IntPtr context);

        [DllImport("dsound.dll", EntryPoint = "DirectSoundEnumerateW")]
        private static extern int DirectSoundEnumerate(DSEnumCallback callback, IntPtr context);

        [DllImport("dsound.dll", EntryPoint = "DirectSoundCaptureEnumerateW")]
        private static extern int DirectSoundCaptureEnumerate(DSEnumCallback callback, IntPtr context);

        /// <summary>Sound outputs: [0] = System Default, then the devices in the game's order.</summary>
        public static List<string> AudioOutputs() => Enumerate(false);

        /// <summary>Microphones: [0] = System Default, then the devices in the game's order.</summary>
        public static List<string> AudioInputs() => Enumerate(true);

        private static List<string> Enumerate(bool capture)
        {
            var names = new List<string> { SystemDefault };
            try
            {
                DSEnumCallback callback = (guid, description, module, context) =>
                {
                    // the first entry (no GUID) is Windows' "Primary Sound Driver" = System Default
                    if (guid != IntPtr.Zero && !string.IsNullOrWhiteSpace(description))
                        names.Add(description);
                    return true;
                };
                if (capture)
                    DirectSoundCaptureEnumerate(callback, IntPtr.Zero);
                else
                    DirectSoundEnumerate(callback, IntPtr.Zero);
                GC.KeepAlive(callback);
            }
            catch
            {
                // no DirectSound: only System Default
            }
            return names;
        }
    }
}
