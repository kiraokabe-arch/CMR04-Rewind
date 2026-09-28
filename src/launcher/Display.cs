using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Rewind
{
    // Display modes of the primary monitor.
    static class Display
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [DllImport("user32", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE dm);

        const int CurrentSettings = -1;

        public static List<KeyValuePair<int, int>> Modes()
        {
            var set = new HashSet<long>();
            var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
            for (int i = 0; EnumDisplaySettings(null, i, ref dm); i++)
                if (dm.dmBitsPerPel >= 16 && dm.dmPelsWidth >= 640 && dm.dmPelsHeight >= 480)
                    set.Add(((long)dm.dmPelsWidth << 32) | (uint)dm.dmPelsHeight);
            return set.Select(v => new KeyValuePair<int, int>((int)(v >> 32), (int)(v & 0xffffffff)))
                      .OrderByDescending(p => (long)p.Key * p.Value).ToList();
        }

        public static void Current(out int w, out int h, out int hz)
        {
            var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
            if (EnumDisplaySettings(null, CurrentSettings, ref dm)) { w = dm.dmPelsWidth; h = dm.dmPelsHeight; hz = dm.dmDisplayFrequency; }
            else { w = 1920; h = 1080; hz = 60; }
        }
    }
}
