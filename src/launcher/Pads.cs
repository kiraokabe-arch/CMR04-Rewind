using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Rewind
{
    // The controllers connected now, for the guided setup: Xbox ones (XInput) and the DualSense.
    static class Pads
    {
        [DllImport("xinput9_1_0")] static extern int XInputGetState(int user, byte[] state);

        [StructLayout(LayoutKind.Sequential)]
        struct RawDevice { public IntPtr Handle; public uint Type; }

        [DllImport("user32", SetLastError = true)]
        static extern uint GetRawInputDeviceList([Out] RawDevice[] list, ref uint count, uint size);
        [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetRawInputDeviceInfoW(IntPtr device, uint what, StringBuilder data, ref uint size);

        public static List<string> Connected()
        {
            var found = new List<string>();
            try
            {
                for (int i = 0; i < 4; i++)
                    if (XInputGetState(i, new byte[16]) == 0) found.Add("Controller Xbox");
            }
            catch (DllNotFoundException) { }

            const uint DeviceName = 0x20000007;
            uint count = 0, size = (uint)Marshal.SizeOf(typeof(RawDevice));
            GetRawInputDeviceList(null, ref count, size);
            var list = new RawDevice[count + 8];
            count = (uint)list.Length;
            uint n = GetRawInputDeviceList(list, ref count, size);
            for (uint i = 0; n != uint.MaxValue && i < n; i++)
            {
                uint length = 512;
                var name = new StringBuilder(512);
                if ((int)GetRawInputDeviceInfoW(list[i].Handle, DeviceName, name, ref length) <= 0) continue;
                // by cable "vid_054c&pid_0ce6", by Bluetooth "vid&0002054c_pid&0ce6"; 0df2 is the Edge
                string id = name.ToString().ToLowerInvariant().Replace('&', '_');
                if (id.Contains("054c") && (id.Contains("pid_0ce6") || id.Contains("pid_0df2")) && !found.Contains("DualSense")) found.Add("DualSense");
            }
            return found;
        }
    }
}
