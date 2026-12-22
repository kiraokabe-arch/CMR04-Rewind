using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Rewind
{
    static class Web
    {
        // The whole file in memory. progress: 0-1. Cancelled: null.
        public static byte[] Download(string url, Action<double> progress = null, Func<bool> cancelled = null)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "CMR04Rewind/" + Updates.Current;
            request.Timeout = request.ReadWriteTimeout = 20000;
            using (var response = (HttpWebResponse)request.GetResponse())
            using (Stream from = response.GetResponseStream())
            using (var to = new MemoryStream())
            {
                var buffer = new byte[64 * 1024];
                for (int n; (n = from.Read(buffer, 0, buffer.Length)) > 0;)
                {
                    if (cancelled != null && cancelled()) { request.Abort(); return null; }
                    to.Write(buffer, 0, n);
                    if (progress != null && response.ContentLength > 0) progress((double)to.Length / response.ContentLength);
                }
                if (response.ContentLength > 0 && to.Length < response.ContentLength) throw new IOException(T.L("La connessione si è interrotta.", "The connection was interrupted."));
                return to.ToArray();
            }
        }

        public static string Sha256(byte[] data)
        {
            using (var sha = SHA256.Create()) return string.Concat(sha.ComputeHash(data).Select(b => b.ToString("x2")));
        }
    }

    // DXVK, the one component Rewind does not carry: downloaded from its authors' releases on
    // GitHub, checked against the SHA-256 written here, and only its 32-bit d3d9.dll is kept.
    // The archive never touches the disk (some antivirus programs dislike it).
    static class Dxvk
    {
        public sealed class Build
        {
            public string Version, Sha256, DllSha256;
            public Version Vulkan;  // what the graphics driver must offer
            public int Bytes;
            public string Url { get { return "https://github.com/doitsujin/dxvk/releases/download/v" + Version + "/dxvk-" + Version + ".tar.gz"; } }
        }

        // 2.6.2 is the last one for drivers that stopped at Vulkan 1.3 (AMD Polaris and Vega).
        public static readonly Build[] Builds =
        {
            new Build { Version = "3.2.1", Vulkan = new Version(1, 4), Bytes = 18671440, Sha256 = "18798917339c189a6b310f7f72a52fb85bbffc3b2c947b7934b5d271e522405c",
                        DllSha256 = "a55b3977be2d0772acdecab9c8dd77737ca796482cc9153ebd98e4a915bcfa99" },
            new Build { Version = "2.6.2", Vulkan = new Version(1, 3), Bytes = 10107492, Sha256 = "17761876556afd55736cb895d184f5a1c55d43350f1b1e3b129f8d28706d7992",
                        DllSha256 = "00bc142e98ddad1e334a4d88fa630038e092b0758b3d79e295172b181a4c772d" },
        };

        public const string ProjectPage = "https://github.com/doitsujin/dxvk";

        // The build for a graphics driver, or null if none runs on it.
        public static Build For(Version vulkan)
        {
            return vulkan == null ? null : Builds.FirstOrDefault(b => vulkan >= b.Vulkan);
        }

        public enum State { None, Installed, Other }

        static string DllPath(string dir) { return Path.Combine(dir, "d3d9.dll"); }

        // ERROR_VIRUS_INFECTED, ERROR_VIRUS_DELETED
        static bool Blocked(Exception e) { return (uint)e.HResult == 0x800700E1 || (uint)e.HResult == 0x800700E2; }

        // version: of the installed copy when it can be told, or null.
        public static State Installed(string dir, out string version)
        {
            version = null;
            if (!File.Exists(DllPath(dir))) return State.None;
            byte[] dll;
            try { dll = File.ReadAllBytes(DllPath(dir)); }
            // blocked by the antivirus: the game cannot load it either, so it counts as missing
            catch (IOException e) when (e is FileNotFoundException || Blocked(e)) { return State.None; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return State.Other; }
            string hash = Web.Sha256(dll);
            Build known = Builds.FirstOrDefault(b => b.DllSha256 == hash);
            if (known != null) { version = known.Version; return State.Installed; }
            string text = Encoding.ASCII.GetString(dll);
            if (text.IndexOf("dxvk", StringComparison.OrdinalIgnoreCase) < 0) return State.Other;
            Match m = Regex.Match(text, @"\0v([123]\.\d{1,2}(?:\.\d{1,2})?)\0");
            if (m.Success) version = m.Groups[1].Value;
            return State.Installed;
        }

        // Downloads a build and puts its d3d9.dll in the game folder. progress: 0-1.
        public static void Install(string dir, Build build, Action<double> progress, Func<bool> cancelled)
        {
            byte[] archive;
            try { archive = Web.Download(build.Url, progress, cancelled); }
            catch (Exception e) when (e is WebException || e is IOException)
            {
                if (cancelled()) return;
                throw new IOException(T.L("GitHub non risponde: controlla la connessione a Internet e riprova.", "GitHub does not answer: check your Internet connection and try again.") + "\n\n" + e.Message);
            }
            if (archive == null) return;
            if (Web.Sha256(archive) != build.Sha256) throw new InvalidDataException(T.L(
                "Il file scaricato non è quello atteso e non è stato installato. Riprova più tardi.",
                "The downloaded file is not the expected one and was not installed. Try again later."));
            byte[] dll = Extract(archive, "/x32/d3d9.dll");
            if (dll == null || Web.Sha256(dll) != build.DllSha256) throw new InvalidDataException("d3d9.dll");
            string version;
            if (Installed(dir, out version) == State.Other) throw new InvalidOperationException("d3d9.dll");
            try
            {
                GameFolder.Patiently(() => File.WriteAllBytes(DllPath(dir), dll));
                if (Web.Sha256(File.ReadAllBytes(DllPath(dir))) != build.DllSha256) throw new FileNotFoundException();
            }
            catch (Exception e) when (e is FileNotFoundException || Blocked(e))
            {
                throw new IOException(T.L("L'antivirus ha bloccato d3d9.dll. Controlla la sua cronologia: il file è quello ufficiale di DXVK.",
                                          "Your antivirus blocked d3d9.dll. Check its history: the file is the official one from DXVK."));
            }
        }

        public static void Remove(string dir)
        {
            string version;
            if (Installed(dir, out version) == State.Installed) File.Delete(DllPath(dir));
        }

        // One file out of a .tar.gz, by the end of its path. Enough tar for DXVK's releases: plain
        // files with short names; every other kind of entry is stepped over.
        static byte[] Extract(byte[] archive, string suffix)
        {
            using (var tar = new GZipStream(new MemoryStream(archive), CompressionMode.Decompress))
            {
                var header = new byte[512];
                while (Fill(tar, header) && header[0] != 0)
                {
                    string name = Field(header, 0, 100);
                    if (Field(header, 257, 5) == "ustar" && Field(header, 345, 155) != "") name = Field(header, 345, 155) + "/" + name;
                    int size = Convert.ToInt32(Field(header, 124, 12).Trim(), 8);
                    var data = new byte[(size + 511) / 512 * 512];
                    if (!Fill(tar, data)) return null;
                    bool file = header[156] == '0' || header[156] == 0;
                    if (file && name.EndsWith(suffix, StringComparison.Ordinal)) { Array.Resize(ref data, size); return data; }
                }
            }
            return null;
        }

        static string Field(byte[] h, int at, int size) { return Encoding.ASCII.GetString(h, at, size).Split('\0')[0]; }

        static bool Fill(Stream s, byte[] into)
        {
            for (int at = 0; at < into.Length;)
            {
                int n = s.Read(into, at, into.Length - at);
                if (n == 0) return false;
                at += n;
            }
            return true;
        }

    }

    // What the graphics driver offers to a 32-bit program. Asked in a separate process: overlays
    // and drivers load themselves into whoever asks, and must not take the launcher down.
    sealed class Vulkan
    {
        public Version Version;  // null: no Vulkan driver
        public string Card = "";
        public uint Vendor;

        public string DriverPage
        {
            get
            {
                return Vendor == 0x10de ? "https://www.nvidia.com/drivers" : Vendor == 0x1002 ? "https://www.amd.com/support"
                     : Vendor == 0x8086 ? "https://www.intel.com/content/www/us/en/download-center/home.html" : null;
            }
        }

        public const string ProbeArgument = "--vulkan-probe";

        public static Vulkan Ask()
        {
            var v = new Vulkan();
            try
            {
                var start = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, ProbeArgument)
                { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
                start.EnvironmentVariables["VK_LOADER_LAYERS_DISABLE"] = "~implicit~";
                using (Process p = Process.Start(start))
                {
                    var reading = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(15000)) { p.Kill(); return v; }
                    string[] f = reading.Result.Trim().Split(new[] { '|' }, 3);
                    if (f.Length < 3) return v;
                    v.Version = new Version(f[0]);
                    v.Vendor = uint.Parse(f[1]);
                    v.Card = f[2];
                }
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException || e is FormatException || e is ArgumentException) { }
            return v;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ApplicationInfo { public int Type; public IntPtr Next, Name; public uint Version; public IntPtr Engine; public uint EngineVersion, Api; }
        [StructLayout(LayoutKind.Sequential)]
        struct InstanceInfo { public int Type; public IntPtr Next; public uint Flags; public IntPtr App; public uint Layers; public IntPtr LayerNames; public uint Extensions; public IntPtr ExtensionNames; }
        [DllImport("vulkan-1")] static extern int vkCreateInstance(ref InstanceInfo info, IntPtr allocator, out IntPtr instance);
        [DllImport("vulkan-1")] static extern int vkEnumeratePhysicalDevices(IntPtr instance, ref uint count, [In, Out] IntPtr[] devices);
        [DllImport("vulkan-1")] static extern void vkGetPhysicalDeviceProperties(IntPtr device, [Out] byte[] properties);

        // The other process: prints "version|vendor|name" of the card a game would use.
        public static int Probe()
        {
            try
            {
                var app = new ApplicationInfo { Type = 0, Api = 1u << 22 | 3u << 12 };
                GCHandle pin = GCHandle.Alloc(app, GCHandleType.Pinned);
                var info = new InstanceInfo { Type = 1, App = pin.AddrOfPinnedObject() };
                IntPtr instance;
                if (vkCreateInstance(ref info, IntPtr.Zero, out instance) != 0) return 1;
                uint n = 0;
                vkEnumeratePhysicalDevices(instance, ref n, null);
                var devices = new IntPtr[n];
                vkEnumeratePhysicalDevices(instance, ref n, devices);
                byte[] best = null;
                foreach (IntPtr d in devices)
                {
                    var p = new byte[2048];  // VkPhysicalDeviceProperties is under 1 KB
                    vkGetPhysicalDeviceProperties(d, p);
                    int type = BitConverter.ToInt32(p, 16);  // 1 integrated, 2 discrete, 4 software
                    if (type != 4 && (best == null || type == 2 && BitConverter.ToInt32(best, 16) != 2)) best = p;
                }
                if (best == null) return 1;
                uint api = BitConverter.ToUInt32(best, 0);
                string name = Encoding.UTF8.GetString(best, 20, 256).Split('\0')[0];
                Console.Out.Write("{0}.{1}.{2}|{3}|{4}", api >> 22 & 0x7f, api >> 12 & 0x3ff, api & 0xfff, BitConverter.ToUInt32(best, 8), name);
                Console.Out.Flush();
                return 0;
            }
            catch (DllNotFoundException) { return 1; }
            catch (EntryPointNotFoundException) { return 1; }
        }
    }

    static class WindowsMedia
    {
        // The game plays its .wmv videos through Windows; the "N" editions come without the decoders.
        public static bool Present()
        {
            string sys = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);
            return File.Exists(Path.Combine(sys, "wmvcore.dll")) && File.Exists(Path.Combine(sys, "qasf.dll"));
        }
    }
}
