using System;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Rewind
{
    // Looks up the latest release on GitHub when the launcher opens. It only tells: nothing is
    // downloaded, the link opens the release page in the browser.
    static class Updates
    {
        public const string Current = "0.2.0";
        const string Repo = "kiraokabe-arch/CMR04-Rewind";
        public const string ProjectPage = "https://github.com/" + Repo;
        public const string ReleasePage = "https://github.com/" + Repo + "/releases/latest";

        // found is called on another thread.
        public static void CheckAsync(Action<string> found)
        {
            Task.Run(() =>
            {
                try
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    using (var web = new WebClient())
                    {
                        web.Headers[HttpRequestHeader.UserAgent] = "CMR04Rewind/" + Current;
                        web.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                        string json = web.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest");
                        Match m = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?([0-9]+(?:\\.[0-9]+){1,3})");
                        if (m.Success && Newer(m.Groups[1].Value, Current)) found(m.Groups[1].Value);
                    }
                }
                catch (Exception) { }  // offline, no release yet, rate limited: say nothing
            });
        }

        static bool Newer(string a, string b)
        {
            Version va, vb;
            return Version.TryParse(a, out va) && Version.TryParse(b, out vb) && va > vb;
        }
    }
}
