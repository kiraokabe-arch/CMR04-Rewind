using System;
using System.Drawing;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Rewind
{
    // Looks up the latest release on GitHub when the launcher opens. It only tells: nothing is
    // downloaded, the link opens the release page in the browser.
    static class Updates
    {
        public const string Current = "0.1.0";
        const string Repo = "kiraokabe-arch/CMR04-Rewind";
        public const string ReleasePage = "https://github.com/" + Repo + "/releases/latest";

        public static void CheckAsync(Control ui, Action<string> found)
        {
            Task.Run(() =>
            {
                try
                {
                    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;  // TLS 1.2
                    using (var web = new WebClient())
                    {
                        web.Headers[HttpRequestHeader.UserAgent] = "CMR04Rewind/" + Current;
                        web.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                        string json = web.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest");
                        Match m = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?([0-9]+(?:\\.[0-9]+){1,3})");
                        if (m.Success && Newer(m.Groups[1].Value, Current) && ui.IsHandleCreated)
                            ui.BeginInvoke(found, m.Groups[1].Value);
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

    // One-line text input dialog.
    static class Prompt
    {
        public static string Show(IWin32Window owner, string label, string text)
        {
            using (var f = new Form { Text = "CMR04 Rewind", FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
                                      StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(360, 110), Font = new Font("Segoe UI", 9f),
                                      AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96f, 96f) })
            {
                f.Controls.Add(new Label { Text = label, Location = new Point(12, 12), AutoSize = true });
                var box = new TextBox { Text = text, Location = new Point(12, 34), Width = 336 };
                f.Controls.Add(box);
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(192, 72), Width = 75 };
                var cancel = new Button { Text = T.S("cancel"), DialogResult = DialogResult.Cancel, Location = new Point(273, 72), Width = 75 };
                f.Controls.Add(ok);
                f.Controls.Add(cancel);
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                return f.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
            }
        }
    }
}
