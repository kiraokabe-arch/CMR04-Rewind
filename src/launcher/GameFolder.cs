using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Rewind
{
    // Everything that touches the game folder: detection, compatibility scan, install/uninstall,
    // dxvk.conf.
    static class GameFolder
    {
        public const string Exe = "cmr4.exe", Dll = "dinput8.dll", IniName = "CMR04Rewind.ini", LogName = "CMR04Rewind.log";
        const string Backup = "dinput8.dll.rewind-backup";
        const string RegKey = @"SOFTWARE\Codemasters\Colin McRae Rally 04";
        const string VirtualStoreKey = @"Software\Classes\VirtualStore\MACHINE\SOFTWARE\WOW6432Node\Codemasters\Colin McRae Rally 04";

        public static bool HasGame(string dir) { return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, Exe)); }

        // Install folder recorded by the game's installer, if any (32-bit registry view).
        public static string FromRegistry()
        {
            foreach (var root in new[] { Registry.CurrentUser.OpenSubKey(VirtualStoreKey), Registry.LocalMachine.OpenSubKey(RegKey) })
            {
                using (root)
                {
                    string p = root == null ? null : root.GetValue("INSTALL_PATH") as string;
                    if (HasGame(p)) return p;
                }
            }
            return null;
        }

        // The game in or around the folder someone pointed at: above it, or up to two folders below.
        public static string Near(string dir)
        {
            for (var d = new DirectoryInfo(dir); d != null; d = d.Parent)
                if (HasGame(d.FullName)) return d.FullName;
            return Below(dir, 2, DateTime.MaxValue);
        }

        // For a game that its installer has not recorded: the folders of the fixed disks, the
        // shallow ones first.
        public static string FindOnDisks(TimeSpan atMost)
        {
            DateTime until = DateTime.UtcNow + atMost;
            List<string> roots = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName).ToList();
            for (int depth = 1; depth <= 4; depth++)
                foreach (string root in roots)
                {
                    string found = Below(root, depth, until);
                    if (found != null) return found;
                }
            return null;
        }

        static string Below(string dir, int depth, DateTime until)
        {
            if (HasGame(dir)) return dir;
            if (depth == 0 || DateTime.UtcNow > until) return null;
            string[] inside;
            try { inside = Directory.GetDirectories(dir); }
            catch (UnauthorizedAccessException) { return null; }
            catch (IOException) { return null; }
            string[] skip = { "windows", "windows.old", "programdata", "appdata", "node_modules" };
            foreach (string d in inside)
            {
                string name = Path.GetFileName(d).ToLowerInvariant();
                if (skip.Contains(name) || name.StartsWith("$") || name.StartsWith(".")) continue;
                string found = Below(d, depth - 1, until);
                if (found != null) return found;
            }
            return null;
        }

        // Resolution saved by the game (the virtualised copy wins, as for the game itself).
        public static void GameResolution(out int w, out int h)
        {
            w = h = 0;
            foreach (var root in new[] { Registry.CurrentUser.OpenSubKey(VirtualStoreKey), Registry.LocalMachine.OpenSubKey(RegKey) })
            {
                using (root)
                {
                    if (root == null || w > 0) continue;
                    object a = root.GetValue("WIDTH"), b = root.GetValue("HEIGHT");
                    if (a is int && b is int) { w = (int)a; h = (int)b; }
                }
            }
        }

        public static bool GameRunning() { return Process.GetProcessesByName("cmr4").Length > 0; }

        // ---- the core DLL embedded in the launcher ----

        static byte[] coreBytes;
        public static byte[] Core
        {
            get
            {
                if (coreBytes == null)
                    using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Rewind.core.dll"))
                    using (var m = new MemoryStream())
                    {
                        s.CopyTo(m);
                        coreBytes = m.ToArray();
                    }
                return coreBytes;
            }
        }

        static bool IsRewindDll(string path)
        {
            return File.Exists(path) && Contains(File.ReadAllBytes(path), "RewindScanFile");
        }

        public static bool Installed(string dir) { return IsRewindDll(Path.Combine(dir, Dll)); }

        // The DLL in the folder is the one this launcher carries.
        public static bool UpToDate(string dir)
        {
            string p = Path.Combine(dir, Dll);
            return File.Exists(p) && File.ReadAllBytes(p).SequenceEqual(Core);
        }

        public static bool ForeignDinput(string dir)
        {
            string p = Path.Combine(dir, Dll);
            return File.Exists(p) && !IsRewindDll(p);
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryW(string path);
        [DllImport("kernel32", CharSet = CharSet.Ansi)]
        static extern IntPtr GetProcAddress(IntPtr module, string name);
        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        delegate int ScanFile(string exe, string ini, int width, int height, byte[] output, int size);

        static ScanFile scan;

        // Dry run of the core on the game executable: number of features that would apply
        // (-1 = not a compatible executable) and the log text.
        public static int Scan(string dir, string iniPath, int w, int h, out string report)
        {
            report = "";
            if (scan == null)
            {
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CMR04Rewind");
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, "core-" + Core.Length + "-" + Hash(Core) + ".dll");
                if (!File.Exists(path)) Extract(path);
                IntPtr lib = LoadLibraryW(path);
                IntPtr fn = lib == IntPtr.Zero ? IntPtr.Zero : GetProcAddress(lib, "RewindScanFile");
                if (fn == IntPtr.Zero) { report = "cannot load the Rewind core"; return -1; }
                scan = (ScanFile)Marshal.GetDelegateForFunctionPointer(fn, typeof(ScanFile));
            }
            var buf = new byte[64 * 1024];
            int n = scan(Path.Combine(dir, Exe), File.Exists(iniPath) ? iniPath : null, w, h, buf, buf.Length);
            int len = Array.IndexOf(buf, (byte)0);
            report = Encoding.ASCII.GetString(buf, 0, len < 0 ? buf.Length : len).Replace("\n", "\r\n");
            return n;
        }

        // Another window may be doing the same: the file gets its name only when it is whole. The
        // copies of earlier versions go, unless a window still uses them.
        static void Extract(string path)
        {
            string mine = path + "." + Process.GetCurrentProcess().Id;
            File.WriteAllBytes(mine, Core);
            try { File.Move(mine, path); }
            catch (IOException) when (File.Exists(path)) { File.Delete(mine); }
            foreach (string other in Directory.GetFiles(Path.GetDirectoryName(path), "core-*.dll"))
            {
                if (other.Equals(path, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(other); }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }
        }

        static string Hash(byte[] b)
        {
            uint h = 2166136261;
            foreach (byte x in b) h = (h ^ x) * 16777619;
            return h.ToString("x8");
        }

        // ---- install / uninstall ----

        // An antivirus likes to open a file just when it changes: insist for three seconds.
        public static void Patiently(Action action)
        {
            for (int i = 0; ; i++)
            {
                try { action(); return; }
                catch (IOException e) when (i < 30 && ((uint)e.HResult == 0x80070020 || (uint)e.HResult == 0x80070021)) { Thread.Sleep(100); }
            }
        }

        public static void Install(string dir, Settings s, bool replaceForeign)
        {
            string dll = Path.Combine(dir, Dll);
            if (ForeignDinput(dir))
            {
                if (!replaceForeign) throw new InvalidOperationException("foreign dinput8.dll");
                File.Copy(dll, Path.Combine(dir, Backup), true);
            }
            if (!UpToDate(dir)) Patiently(() => File.WriteAllBytes(dll, Core));
            s.Save(Path.Combine(dir, IniName));
        }

        public static void Uninstall(string dir)
        {
            string dll = Path.Combine(dir, Dll), backup = Path.Combine(dir, Backup);
            if (IsRewindDll(dll)) File.Delete(dll);
            if (File.Exists(backup) && !File.Exists(dll)) File.Move(backup, dll);
            foreach (string f in new[] { IniName, LogName })
                if (File.Exists(Path.Combine(dir, f))) File.Delete(Path.Combine(dir, f));
        }

        // True if the folder accepts new files (false e.g. under Program Files without elevation).
        public static bool Writable(string dir)
        {
            try
            {
                string probe = Path.Combine(dir, ".rewind-write-test");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch (UnauthorizedAccessException) { return false; }
            catch (IOException) { return false; }
        }

        // ---- dxvk.conf ----

        public static void ReadDxvkConf(string dir, out int aniso, out int fps)
        {
            aniso = fps = 0;
            string p = Path.Combine(dir, "dxvk.conf");
            if (!File.Exists(p)) return;
            foreach (string raw in File.ReadAllLines(p))
            {
                string line = raw.Trim();
                if (line.StartsWith("#")) continue;
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string key = line.Substring(0, eq).Trim();
                int v;
                if (!int.TryParse(line.Substring(eq + 1).Trim(), out v)) continue;
                if (key == "d3d9.samplerAnisotropy") aniso = v;
                if (key == "d3d9.maxFrameRate") fps = v;
            }
        }

        // Updates the two keys Rewind manages and keeps every other line.
        public static void WriteDxvkConf(string dir, int aniso, int fps)
        {
            string p = Path.Combine(dir, "dxvk.conf");
            var lines = File.Exists(p) ? File.ReadAllLines(p).ToList() : new List<string> { "# DXVK options (CMR04 Rewind manages the two below)" };
            Set(lines, "d3d9.samplerAnisotropy", aniso > 0 ? aniso.ToString() : null);
            Set(lines, "d3d9.maxFrameRate", fps > 0 ? fps.ToString() : null);
            File.WriteAllLines(p, lines);
        }

        static void Set(List<string> lines, string key, string value)
        {
            int i = lines.FindIndex(l => { string t = l.Trim(); return !t.StartsWith("#") && t.StartsWith(key) && t.Contains("="); });
            if (value == null) { if (i >= 0) lines.RemoveAt(i); return; }
            string line = key + " = " + value;
            if (i >= 0) lines[i] = line; else lines.Add(line);
        }

        static bool Contains(byte[] data, string ascii)
        {
            byte[] lo = Encoding.ASCII.GetBytes(ascii.ToLowerInvariant());
            for (int i = 0; i + lo.Length <= data.Length; i++)
            {
                int j = 0;
                while (j < lo.Length && (data[i + j] | 0x20) == (lo[j] | 0x20)) j++;
                if (j == lo.Length) return true;
            }
            return false;
        }
    }
}
