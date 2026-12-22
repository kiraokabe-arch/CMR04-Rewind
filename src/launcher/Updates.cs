using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Rewind
{
    // New versions of this program, from its releases on GitHub. The launcher looks when it opens;
    // it downloads and replaces itself only after a click.
    static class Updates
    {
        public const string Numbers = "0.4.0", Current = Numbers + "-rc2";  // -rcN: a release candidate, tried before the release
        const string Repo = "kiraokabe-arch/CMR04-Rewind", FileName = "CMR04Rewind.exe";
        public const string ProjectPage = "https://github.com/" + Repo;
        public const string ReleasePage = ProjectPage + "/releases/latest";

        public sealed class Release
        {
            public string Version, Notes, Url, Sha256;  // no Url: it has to be downloaded by hand
            public long Size;
        }

        // GitHub's answer, only the parts used here
        [DataContract] sealed class Answer
        {
            [DataMember] public string tag_name { get; set; }
            [DataMember] public string body { get; set; }
            [DataMember] public Asset[] assets { get; set; }
        }
        [DataContract] sealed class Asset
        {
            [DataMember] public string name { get; set; }
            [DataMember] public string browser_download_url { get; set; }
            [DataMember] public string digest { get; set; }
            [DataMember] public long size { get; set; }
        }

        // Where to look: GitHub, or a server on this same PC for the tests.
        static string TestFeed
        {
            get
            {
                Uri u;
                string f = Environment.GetEnvironmentVariable("CMR04REWIND_UPDATES");
                return Uri.TryCreate(f, UriKind.Absolute, out u) && u.IsLoopback ? f : null;
            }
        }

        // The latest release when it is newer than this program, or null.
        public static Release Latest()
        {
            Answer a;
            using (var json = new MemoryStream(Web.Download(TestFeed ?? "https://api.github.com/repos/" + Repo + "/releases/latest")))
                a = (Answer)new DataContractJsonSerializer(typeof(Answer)).ReadObject(json);
            Match m = Regex.Match(a.tag_name ?? "", @"^v?(\d+(?:\.\d+){1,3})$");
            if (!m.Success || Number(m.Groups[1].Value) <= Number(Current)) return null;
            var r = new Release { Version = m.Groups[1].Value, Notes = a.body ?? "" };
            Asset file = (a.assets ?? new Asset[0]).FirstOrDefault(x => x.name == FileName);
            // only a file of this project whose SHA-256 is known
            if (file != null && Regex.IsMatch(file.digest ?? "", "^sha256:[0-9a-fA-F]{64}$") && Trusted(file.browser_download_url))
            {
                r.Url = file.browser_download_url;
                r.Sha256 = file.digest.Substring(7).ToLowerInvariant();
                r.Size = file.size;
            }
            return r;
        }

        static bool Trusted(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            return TestFeed != null ? u.IsLoopback : url.StartsWith(ProjectPage + "/releases/download/", StringComparison.Ordinal);
        }

        // 0.4 and 0.4.0 are the same version, and 0.4.0-rc1 comes before both. GitHub offers no
        // candidate as the latest release: who tries one gets the release when it is out.
        static Version Number(string v)
        {
            Match rc = Regex.Match(v, @"-rc(\d+)$");
            if (rc.Success) v = v.Substring(0, rc.Index);
            int[] n = v.Split('.').Select(int.Parse).Concat(new[] { 0, 0 }).ToArray();
            return new Version(n[0], n[1], n[2], rc.Success ? int.Parse(rc.Groups[1].Value) : 65535);
        }

        public static string ProgramPath { get { return Assembly.GetExecutingAssembly().Location; } }
        public static bool Writable { get { return GameFolder.Writable(Path.GetDirectoryName(ProgramPath)); } }

        public static byte[] Download(Release r, Action<double> progress)
        {
            byte[] program = Web.Download(r.Url, progress);
            if (Web.Sha256(program) != r.Sha256) throw new InvalidDataException(T.L(
                "Il file scaricato non è quello pubblicato e non è stato usato. Riprova più tardi.",
                "The downloaded file is not the published one and was not used. Try again later."));
            return program;
        }

        // Puts the new program in the place of this one and starts it. Windows lets a running .exe be
        // renamed but not overwritten: this one steps aside, and CleanUp() of the new one deletes it.
        // If anything goes wrong everything goes back as it was.
        public static void Replace(byte[] program, Release r, string arguments)
        {
            string exe = ProgramPath, fresh = exe + ".new", old = null;
            bool moved = false, replaced = false;
            try
            {
                GameFolder.Patiently(() => File.WriteAllBytes(fresh, program));
                if (Web.Sha256(File.ReadAllBytes(fresh)) != r.Sha256) throw new IOException("SHA-256");
                AssemblyName name = AssemblyName.GetAssemblyName(fresh);
                if (name.Name != "CMR04Rewind" || Number(name.Version.ToString()) != Number(r.Version)) throw new InvalidDataException(T.L(
                    "Il file pubblicato non corrisponde alla versione annunciata e non è stato usato.",
                    "The published file does not match the announced version and was not used."));
                for (int i = 1; old == null; i++)
                {
                    try { File.Delete(exe + ".old" + i); old = exe + ".old" + i; }
                    catch (UnauthorizedAccessException) when (i < 9) { }  // another window still runs from it
                }
                GameFolder.Patiently(() => File.Move(exe, old));
                moved = true;
                GameFolder.Patiently(() => File.Move(fresh, exe));
                replaced = true;
                Process.Start(new ProcessStartInfo(exe, "--updated " + Current + arguments) { UseShellExecute = false });
            }
            catch (Exception)
            {
                if (replaced) GameFolder.Patiently(() => File.Delete(exe));
                if (moved) GameFolder.Patiently(() => File.Move(old, exe));
                try { File.Delete(fresh); }
                catch (IOException) { }  // still in use: CleanUp() gets it at the next start
                throw;
            }
        }

        // Deletes the previous program, once it has closed, and what a failed update left.
        public static void CleanUp()
        {
            string dir = Path.GetDirectoryName(ProgramPath), name = Path.GetFileName(ProgramPath);
            Task.Run(() =>
            {
                for (int i = 0; i < 20; i++)
                {
                    try
                    {
                        string[] left = Directory.GetFiles(dir, name + ".old?").Concat(Directory.GetFiles(dir, name + ".new")).ToArray();
                        if (left.Length == 0) return;
                        foreach (string f in left) File.Delete(f);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    Thread.Sleep(500);
                }
            });
        }
    }
}
