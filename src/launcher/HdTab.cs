using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Rewind.Hd;

namespace Rewind
{
    // The "HD textures" tab: track textures rebuilt on this PC from the user's own copy of
    // DiRT Rally 2.0, one country at a time. Nothing is downloaded and nothing of DR2 is kept
    // as it is: the launcher only knows which DR2 material suits which CMR04 texture.
    partial class MainForm
    {
        CheckBox hdCheck;
        TextBox dr2Box;
        Label dr2Status, hdProgressLbl;
        CheckedListBox hdList;
        Button hdBuildBtn, hdRemoveBtn, hdBrowseBtn;
        ProgressBar hdBar;
        Thread hdThread;
        volatile bool hdCancel;
        string dr2Dir;

        void BuildHdTab(TabPage t)
        {
            hdCheck = Add(t, new CheckBox { Text = T.S("hdUse"), AutoSize = true }, 12, 10);
            hdCheck.CheckedChanged += Changed;
            Text_(t, T.S("hdAbout"), 12, 32, 655, 40).ForeColor = SystemColors.GrayText;

            Text_(t, T.S("hdDr2"), 12, 76, 300);
            dr2Box = Add(t, new TextBox { ReadOnly = true }, 12, 94, 530);
            hdBrowseBtn = Add(t, new Button { Text = T.S("browse") }, 550, 93, 117, 25);
            hdBrowseBtn.Click += (o, e) => BrowseDr2();
            dr2Status = Text_(t, "", 12, 122, 655, 18);

            hdList = Add(t, new CheckedListBox { CheckOnClick = true, IntegralHeight = false, MultiColumn = true, ColumnWidth = 214 }, 12, 144, 655, 74);
            hdBuildBtn = Add(t, new Button(), 12, 228, 190, 27);
            hdBuildBtn.Click += (o, e) => { if (hdThread != null) hdCancel = true; else StartHd(); };
            hdRemoveBtn = Add(t, new Button { Text = T.S("hdRemove") }, 208, 228, 190, 27);
            hdRemoveBtn.Click += (o, e) => RemoveHd();
            var all = Add(t, new LinkLabel { Text = T.S("hdAll"), AutoSize = true }, 412, 234);
            all.LinkClicked += (o, e) => { bool on = hdList.CheckedIndices.Count < hdList.Items.Count; for (int i = 0; i < hdList.Items.Count; i++) hdList.SetItemChecked(i, on); };
            hdBar = Add(t, new ProgressBar { Maximum = 1000 }, 12, 264, 655, 14);
            hdProgressLbl = Text_(t, "", 12, 282, 655, 18);

            dr2Dir = Prefs.Dr2Folder();
            if (!HdTextures.IsDr2(dr2Dir)) dr2Dir = HdTextures.FindDr2();
            RefreshHd();
        }

        void BrowseDr2()
        {
            using (var d = new FolderBrowserDialog { Description = T.S("hdPickDr2"), ShowNewFolderButton = false, SelectedPath = dr2Dir ?? "" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                dr2Dir = d.SelectedPath;
                if (HdTextures.IsDr2(dr2Dir)) Prefs.SaveDr2Folder(dr2Dir);
                RefreshHd();
            }
        }

        // The state of every country in the list, and what the buttons can do now.
        void RefreshHd()
        {
            if (hdList == null) return;
            bool dr2 = HdTextures.IsDr2(dr2Dir), busy = hdThread != null;
            dr2Box.Text = dr2Dir ?? "";
            dr2Status.Text = dr2 ? "✔ " + T.S("hdDr2Ok") : "✖ " + T.S(string.IsNullOrEmpty(dr2Dir) ? "hdDr2None" : "hdDr2Bad");
            dr2Status.ForeColor = dr2 ? Ok : Bad;
            var marked = new HashSet<int>(hdList.CheckedIndices.Cast<int>());
            hdList.Items.Clear();
            foreach (var c in HdTextures.Countries)
            {
                int built = dir == null ? 0 : HdTextures.Built(dir, c);
                hdList.Items.Add(T.S("hd_" + c.Key) + ": " + T.S(built == 2 ? "hdBuilt" : built == 1 ? "hdPartial" : "hdMissing"), marked.Contains(hdList.Items.Count));
            }
            hdBuildBtn.Text = T.S(busy ? "hdStop" : "hdBuild");
            hdBuildBtn.Enabled = busy || (dr2 && dir != null);
            hdRemoveBtn.Enabled = hdBrowseBtn.Enabled = hdList.Enabled = !busy;
            if (!busy) hdRemoveBtn.Enabled = dir != null;
        }

        void StartHd()
        {
            var todo = hdList.CheckedIndices.Cast<int>().Select(i => HdTextures.Countries[i]).ToList();
            if (todo.Count == 0) { hdProgressLbl.Text = T.S("hdNone"); return; }
            string game = dir, dr2 = dr2Dir;
            long need = todo.Count * 900L << 20;
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(game));
                if (drive.AvailableFreeSpace < need) { Error(new IOException(string.Format(T.S("hdNoSpace"), need >> 20, drive.AvailableFreeSpace >> 20))); return; }
            }
            catch (ArgumentException) { }
            hdCancel = false;
            hdThread = new Thread(() =>
            {
                Exception failed = null;
                bool finished = false;
                try
                {
                    for (int k = 0; k < todo.Count && !hdCancel; k++)
                    {
                        HdTextures.Country c = todo[k];
                        int at = k;
                        var stages = c.Maps.SelectMany(m => new HdMap(m, HdTextures.MapText).Stages).ToList();
                        HdTextures.Build(dr2, game, c, null, (stage, i, n) =>
                        {
                            double part = (stages.IndexOf(stage) + (double)i / n) / stages.Count;
                            Report((at + part) / todo.Count, string.Format(T.S("hdWorking"), T.S("hd_" + c.Key), stage, i, n));
                        }, () => hdCancel, null);
                    }
                    finished = !hdCancel;
                }
                catch (Exception e) { failed = e; }
                BeginInvoke((Action)(() =>
                {
                    hdThread = null;
                    hdBar.Value = finished ? 1000 : 0;
                    hdProgressLbl.Text = failed != null ? "" : T.S(finished ? "hdDone" : "hdStopped");
                    RefreshHd();
                    if (failed != null) Error(failed);
                }));
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            hdThread.Start();
            RefreshHd();
        }

        void Report(double share, string text)
        {
            try { BeginInvoke((Action)(() => { hdBar.Value = Math.Max(0, Math.Min(1000, (int)(share * 1000))); hdProgressLbl.Text = text; })); }
            catch (InvalidOperationException) { }  // the window has gone
        }

        void RemoveHd()
        {
            var todo = hdList.CheckedIndices.Cast<int>().Select(i => HdTextures.Countries[i]).ToList();
            if (todo.Count == 0) { hdProgressLbl.Text = T.S("hdNone"); return; }
            if (MessageBox.Show(this, T.S("hdRemoveAsk"), "CMR04 Rewind", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            try { foreach (var c in todo) HdTextures.Remove(dir, c); }
            catch (IOException e) { Error(e); }
            catch (UnauthorizedAccessException e) { Error(e); }
            hdBar.Value = 0;
            hdProgressLbl.Text = "";
            RefreshHd();
        }
    }
}
