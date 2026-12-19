using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Rewind
{
    partial class MainForm : Form
    {
        string dir;
        Settings s = new Settings();
        int aniso, fps;
        bool loading;
        readonly List<KeyValuePair<int, int>> modes = Display.Modes();
        int deskW, deskH, deskHz;

        TextBox folderBox, reportBox, logBox;
        Label status, resHint, dxvkStatus, fovResult, grassLbl, objLbl, detailLbl;
        ComboBox resCombo, anisoCombo, fpsCombo, fovCombo, qrCombo, windowCombo, profileCombo;
        Button dxvkButton, installBtn, uninstallBtn, playBtn;
        CheckBox hudCheck, textCheck, splitV, split3, arrows, unlock, finish, introCheck, padCheck, pauseCheck, updateCheck;
        TrackBar grassBar, objBar, detailBar, deadzoneBar, curveBar, vibrationBar;
        Label deadzoneLbl, curveLbl, vibrationLbl, chaseDistLbl, chaseHeightLbl;
        TrackBar chaseDistBar, chaseHeightBar;
        NumericUpDown fovChaseNum, fovCockpitNum, fovBumperNum;
        CheckBox hudSpeedoCheck, hudTimeCheck, hudBarCheck, hudNotesCheck, altF4Check, overlayCheck;
        ComboBox hudKeyCombo, overlayKeyCombo;
        LinkLabel updateLink;
        TabControl tabs;

        // Development aid: --capture DIR saves a picture of every tab and exits.
        public string CaptureDir;

        static readonly double[] FovChoices = { 0, 16.0 / 9, 1.6, 4.0 / 3 };
        static readonly string[] QrValues = { "original", "random", "4wd", "2wd", "groupb", "bonus" };
        static readonly int[] AnisoValues = { 0, 2, 4, 8, 16 };
        static readonly string[] WindowValues = { "fullscreen", "borderless", "windowed" };
        static readonly Color Accent = Color.FromArgb(0xd9, 0x3a, 0x1e), Ok = Color.FromArgb(0x1f, 0x8a, 0x3c), Bad = Color.FromArgb(0xb3, 0x26, 0x1e);

        public MainForm(string startFolder)
        {
            Display.Current(out deskW, out deskH, out deskHz);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(720, 640);
            Text = "CMR04 Rewind";
            Build();
            string d = startFolder ?? Prefs.LastFolder();
            if (!GameFolder.HasGame(d)) d = GameFolder.FromRegistry();
            if (!GameFolder.HasGame(d) && GameFolder.HasGame(AppDomain.CurrentDomain.BaseDirectory)) d = AppDomain.CurrentDomain.BaseDirectory;
            SetFolder(d);
            Shown += (o, e) =>
            {
                FormClosing += (o2, e2) => hdCancel = true;
                if (CaptureDir != null) CaptureTabs();
                else if (Prefs.CheckUpdates()) Updates.CheckAsync(this, ShowUpdate);
            };
        }

        void CaptureTabs()
        {
            Directory.CreateDirectory(CaptureDir);
            for (int i = 0; i < tabs.TabCount; i++)
            {
                tabs.SelectedIndex = i;
                Application.DoEvents();
                using (var bmp = new Bitmap(Width, Height))
                {
                    DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                    bmp.Save(Path.Combine(CaptureDir, string.Format("tab{0}-{1}.png", i, T.Italian ? "it" : "en")));
                }
            }
            Close();
        }

        // ---------------- layout ----------------

        T Add<T>(Control parent, T c, int x, int y, int w = 0, int h = 0) where T : Control
        {
            c.Location = new Point(x, y);
            if (w > 0) c.Width = w;
            if (h > 0) c.Height = h;
            parent.Controls.Add(c);
            return c;
        }

        Label Text_(Control p, string text, int x, int y, int w = 660, int h = 20)
        {
            return Add(p, new Label { Text = text, AutoSize = false }, x, y, w, h);
        }

        void Build()
        {
            SuspendLayout();
            Controls.Clear();
            var header = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = Color.FromArgb(0x1c, 0x22, 0x30) };
            Controls.Add(header);
            Add(header, new Label { Text = "CMR04 Rewind", ForeColor = Color.White, Font = new Font("Segoe UI", 16f, FontStyle.Bold), AutoSize = true, BackColor = Color.Transparent }, 14, 4);
            Add(header, new Label { Text = T.S("subtitle"), ForeColor = Color.FromArgb(0xb8, 0xc0, 0xcc), AutoSize = true, BackColor = Color.Transparent }, 18, 42);
            var lang = Add(header, new LinkLabel { Text = T.S("language"), AutoSize = true, LinkColor = Color.FromArgb(0xb8, 0xc0, 0xcc), BackColor = Color.Transparent }, 640, 10);
            lang.LinkClicked += (o, e) => { T.Italian = !T.Italian; Prefs.SaveLanguage(T.Italian); Rebuild(); };
            updateLink = Add(header, new LinkLabel { AutoSize = true, Visible = false, LinkColor = Color.FromArgb(0xff, 0xc8, 0x57), BackColor = Color.Transparent }, 400, 42);
            updateLink.LinkClicked += (o, e) => { try { Process.Start(Updates.ReleasePage); } catch (Exception) { } };

            Text_(this, T.S("folder"), 16, 76, 300);
            folderBox = Add(this, new TextBox { ReadOnly = true }, 16, 96, 560);
            var browse = Add(this, new Button { Text = T.S("browse") }, 584, 95, 120, 25);
            browse.Click += (o, e) => Browse();
            status = Text_(this, "", 16, 126, 690, 20);
            status.Font = new Font("Segoe UI", 9f, FontStyle.Bold);

            tabs = Add(this, new TabControl(), 16, 152, 690, 340);
            BuildDisplayTab(NewTab(tabs, "tabDisplay"));
            BuildViewTab(NewTab(tabs, "tabView"));
            BuildDistanceTab(NewTab(tabs, "tabDistance"));
            BuildSplitTab(NewTab(tabs, "tabSplit"));
            BuildGameTab(NewTab(tabs, "tabGame"));
            BuildControllerTab(NewTab(tabs, "tabController"));
            BuildHdTab(NewTab(tabs, "tabHd"));
            BuildInfoTab(NewTab(tabs, "tabInfo"));

            Text_(this, T.S("presets"), 16, 512, 60);
            int px = 76;
            foreach (var p in new[] { "presetOriginal", "presetRecommended", "presetMax" })
            {
                string key = p;
                var b = Add(this, new Button { Text = T.S(p) }, px, 507, 120, 27);
                b.Click += (o, e) => ApplyPreset(key);
                px += 124;
            }
            Text_(this, T.S("profile"), 16, 550, 60);
            profileCombo = Add(this, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 76, 546, 244);
            profileCombo.SelectedIndexChanged += (o, e) => { if (!loading && profileCombo.SelectedIndex > 0) LoadProfile((string)profileCombo.SelectedItem); };
            var saveProfile = Add(this, new Button { Text = T.S("profileSave") }, 324, 545, 120, 27);
            saveProfile.Click += (o, e) => SaveProfile();
            var deleteProfile = Add(this, new Button { Text = T.S("profileDelete") }, 448, 545, 120, 27);
            deleteProfile.Click += (o, e) => DeleteProfile();
            FillProfiles(null);

            uninstallBtn = Add(this, new Button { Text = T.S("uninstall") }, 16, 592, 120, 32);
            uninstallBtn.Click += (o, e) => DoUninstall();
            installBtn = Add(this, new Button { Text = T.S("install") }, 440, 592, 130, 32);
            installBtn.Click += (o, e) => DoInstall(false);
            playBtn = Add(this, new Button { Text = T.S("play"), BackColor = Accent, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 11f, FontStyle.Bold) }, 580, 586, 126, 40);
            playBtn.FlatAppearance.BorderSize = 0;
            playBtn.Click += (o, e) => DoInstall(true);
            ResumeLayout();
        }

        static TabPage NewTab(TabControl tabs, string key)
        {
            var t = new TabPage(T.S(key)) { UseVisualStyleBackColor = true };
            tabs.TabPages.Add(t);
            return t;
        }

        void BuildDisplayTab(TabPage t)
        {
            Text_(t, T.S("resolution"), 12, 12, 300);
            resCombo = Add(t, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 12, 32, 360);
            resCombo.SelectedIndexChanged += (o, e) => { if (loading) return; ReadUi(); RefreshLabels(); };
            Text_(t, T.S("window"), 390, 12, 270);
            windowCombo = Add(t, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 390, 32, 270);
            windowCombo.Items.AddRange(new object[] { T.S("windowFull"), T.S("windowBorderless"), T.S("windowWindowed") });
            windowCombo.SelectedIndexChanged += Changed;
            resHint = Text_(t, T.S("resHint"), 12, 60, 650);
            resHint.ForeColor = SystemColors.GrayText;

            var g = Add(t, new GroupBox { Text = T.S("dxvk") }, 12, 88, 655, 170);
            dxvkStatus = Text_(g, "", 12, 26, 440);
            dxvkButton = Add(g, new Button(), 490, 21, 150, 27);
            dxvkButton.Click += (o, e) => ToggleDxvk();
            Text_(g, T.S("aniso"), 12, 64, 170);
            anisoCombo = Add(g, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 190, 60, 120);
            anisoCombo.Items.Add(T.S("none"));
            foreach (int a in AnisoValues.Skip(1)) anisoCombo.Items.Add(a + "x");
            Text_(g, T.S("fpsCap"), 12, 98, 170);
            fpsCombo = Add(g, new ComboBox { DropDownStyle = ComboBoxStyle.DropDown }, 190, 94, 120);
            fpsCombo.Items.Add(T.S("none"));
            foreach (int f in new[] { 30, 60, 75, 120, 144, 165, 240 }.Union(new[] { deskHz }).OrderBy(v => v)) fpsCombo.Items.Add(f.ToString());
            var hint = Text_(g, T.S("dxvkHint"), 12, 132, 620);
            hint.ForeColor = SystemColors.GrayText;
        }

        void BuildViewTab(TabPage t)
        {
            Text_(t, T.S("fov"), 12, 12, 300);
            fovCombo = Add(t, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 12, 32, 460);
            fovCombo.Items.AddRange(new object[] { T.S("fovOriginal"), T.F("fovLike", "16:9"), T.F("fovLike", "16:10"), T.S("fovFull") });
            fovCombo.SelectedIndexChanged += (o, e) => { if (loading) return; ReadUi(); RefreshLabels(); };
            fovResult = Text_(t, "", 12, 62, 650);
            fovResult.ForeColor = SystemColors.GrayText;
            hudCheck = Add(t, new CheckBox { Text = T.S("hud"), AutoSize = true }, 12, 100);
            hudCheck.CheckedChanged += Changed;
            textCheck = Add(t, new CheckBox { Text = T.S("narrowText"), AutoSize = true }, 32, 128);
            textCheck.CheckedChanged += Changed;
            chaseDistLbl = Text_(t, "", 12, 166, 300);
            chaseDistBar = Add(t, new TrackBar { Minimum = 6, Maximum = 20, TickFrequency = 2, SmallChange = 1, LargeChange = 2 }, 12, 184, 300);
            chaseHeightLbl = Text_(t, "", 12, 222, 300);
            chaseHeightBar = Add(t, new TrackBar { Minimum = 5, Maximum = 25, TickFrequency = 5, SmallChange = 1, LargeChange = 5 }, 12, 240, 300);
            foreach (var b in new[] { chaseDistBar, chaseHeightBar }) b.ValueChanged += Changed;
            Text_(t, T.S("fovPerView"), 340, 166, 320);
            string[] views = { "fovChaseView", "fovCockpitView", "fovBumperView" };
            var nums = new NumericUpDown[3];
            for (int i = 0; i < 3; i++)
            {
                Text_(t, T.S(views[i]), 340, 190 + 24 * i, 160);
                nums[i] = Add(t, new NumericUpDown { Minimum = -20, Maximum = 30 }, 510, 188 + 24 * i, 70);
                nums[i].ValueChanged += Changed;
            }
            fovChaseNum = nums[0]; fovCockpitNum = nums[1]; fovBumperNum = nums[2];
        }

        void BuildDistanceTab(TabPage t)
        {
            grassLbl = Text_(t, "", 12, 12, 400);
            grassBar = Add(t, new TrackBar { Minimum = 6, Maximum = 24, TickFrequency = 3, SmallChange = 1, LargeChange = 3 }, 12, 32, 420);
            objLbl = Text_(t, "", 12, 84, 400);
            objBar = Add(t, new TrackBar { Minimum = 10, Maximum = 20, TickFrequency = 2, SmallChange = 1, LargeChange = 2 }, 12, 104, 420);
            detailLbl = Text_(t, "", 12, 156, 400);
            detailBar = Add(t, new TrackBar { Minimum = 20, Maximum = 30, TickFrequency = 2, SmallChange = 1, LargeChange = 2 }, 12, 176, 420);
            foreach (var b in new[] { grassBar, objBar, detailBar }) b.ValueChanged += (o, e) => { if (loading) return; ReadUi(); RefreshLabels(); };
            var hint = Text_(t, T.S("distanceHint"), 12, 232, 650);
            hint.ForeColor = SystemColors.GrayText;
        }

        void BuildSplitTab(TabPage t)
        {
            splitV = Add(t, new CheckBox { Text = T.S("splitVertical"), AutoSize = true }, 12, 16);
            split3 = Add(t, new CheckBox { Text = T.S("splitThree"), AutoSize = true }, 32, 44);
            arrows = Add(t, new CheckBox { Text = T.S("arrows"), AutoSize = true }, 12, 72);
            foreach (var c in new[] { splitV, split3, arrows }) c.CheckedChanged += Changed;
            var hint = Text_(t, T.S("splitHint"), 12, 110, 650, 40);
            hint.ForeColor = SystemColors.GrayText;
        }

        void BuildGameTab(TabPage t)
        {
            unlock = Add(t, new CheckBox { Text = T.S("unlock"), AutoSize = true }, 12, 12);
            Text_(t, T.S("qrClass"), 12, 44, 400);
            qrCombo = Add(t, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 12, 64, 300);
            qrCombo.Items.AddRange(new object[] { T.S("qrOriginal"), T.S("qrRandom"), "4WD", "2WD", T.Italian ? "Gruppo B" : "Group B", "Bonus" });
            qrCombo.SelectedIndexChanged += Changed;
            finish = Add(t, new CheckBox { Text = T.S("finishFix"), AutoSize = true }, 12, 100);
            introCheck = Add(t, new CheckBox { Text = T.S("skipIntros"), AutoSize = true }, 12, 126);
            altF4Check = Add(t, new CheckBox { Text = T.S("altF4"), AutoSize = true }, 12, 152);
            foreach (var c in new[] { unlock, finish, introCheck, altF4Check }) c.CheckedChanged += Changed;
            var g = Add(t, new GroupBox { Text = "HUD" }, 12, 180, 655, 84);
            hudSpeedoCheck = Add(g, new CheckBox { Text = T.S("hudSpeedo"), AutoSize = true }, 12, 22);
            hudTimeCheck = Add(g, new CheckBox { Text = T.S("hudTime"), AutoSize = true }, 150, 22);
            hudBarCheck = Add(g, new CheckBox { Text = T.S("hudBar"), AutoSize = true }, 260, 22);
            hudNotesCheck = Add(g, new CheckBox { Text = T.S("hudNotes"), AutoSize = true }, 450, 22);
            foreach (var c in new[] { hudSpeedoCheck, hudTimeCheck, hudBarCheck, hudNotesCheck }) c.CheckedChanged += Changed;
            Text_(g, T.S("hudKey"), 12, 54, 360);
            hudKeyCombo = Add(g, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 380, 50, 100);
            hudKeyCombo.Items.Add(T.S("none"));
            for (int k = 1; k <= 12; k++) hudKeyCombo.Items.Add("F" + k);
            hudKeyCombo.SelectedIndexChanged += Changed;
            overlayCheck = Add(t, new CheckBox { Text = T.S("overlay"), AutoSize = true }, 12, 276);
            overlayCheck.CheckedChanged += Changed;
            overlayKeyCombo = Add(t, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 567, 273, 100);
            for (int k = 1; k <= 12; k++) overlayKeyCombo.Items.Add("F" + k);
            overlayKeyCombo.SelectedIndexChanged += Changed;
        }

        void BuildControllerTab(TabPage t)
        {
            padCheck = Add(t, new CheckBox { Text = T.S("padXInput"), AutoSize = true }, 12, 12);
            deadzoneLbl = Text_(t, "", 12, 44, 300);
            deadzoneBar = Add(t, new TrackBar { Minimum = 0, Maximum = 30, TickFrequency = 5, SmallChange = 1, LargeChange = 5 }, 12, 62, 300);
            curveLbl = Text_(t, "", 340, 44, 320);
            curveBar = Add(t, new TrackBar { Minimum = 10, Maximum = 30, TickFrequency = 5, SmallChange = 1, LargeChange = 5 }, 340, 62, 300);
            vibrationLbl = Text_(t, "", 12, 112, 300);
            vibrationBar = Add(t, new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10, SmallChange = 5, LargeChange = 10 }, 12, 130, 300);
            pauseCheck = Add(t, new CheckBox { Text = T.S("padPause"), AutoSize = true }, 340, 134);
            foreach (var c in new[] { padCheck, pauseCheck }) c.CheckedChanged += Changed;
            foreach (var b in new[] { deadzoneBar, curveBar, vibrationBar }) b.ValueChanged += Changed;
            var hint = Text_(t, T.S("padHint"), 12, 186, 655, 80);
            hint.ForeColor = SystemColors.GrayText;
        }

        void BuildInfoTab(TabPage t)
        {
            Text_(t, T.S("about"), 12, 6, 655, 72);
            Text_(t, T.S("report"), 12, 100, 320);
            reportBox = Add(t, new TextBox { Multiline = true, ReadOnly = true, TabStop = false, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 8f) }, 12, 120, 322, 146);
            Text_(t, T.S("lastLog"), 344, 100, 320);
            logBox = Add(t, new TextBox { Multiline = true, ReadOnly = true, TabStop = false, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 8f) }, 344, 120, 322, 146);
            updateCheck = Add(t, new CheckBox { Text = T.S("checkUpdates"), AutoSize = true, Checked = Prefs.CheckUpdates() }, 12, 76);
            updateCheck.CheckedChanged += (o, e) => Prefs.SaveCheckUpdates(updateCheck.Checked);
        }

        void ShowUpdate(string version)
        {
            updateLink.Text = T.F("updateAvailable", version);
            updateLink.Visible = true;
        }

        // ---------------- profiles ----------------

        void FillProfiles(string select)
        {
            bool was = loading;
            loading = true;
            profileCombo.Items.Clear();
            profileCombo.Items.Add(T.S("profileNone"));
            foreach (string n in Prefs.Profiles()) profileCombo.Items.Add(n);
            int i = select == null ? -1 : profileCombo.Items.IndexOf(select);
            profileCombo.SelectedIndex = i > 0 ? i : 0;
            loading = was;
        }

        void LoadProfile(string name)
        {
            s = Settings.Load(Prefs.ProfilePath(name), Aspect());
            Fill();
        }

        void SaveProfile()
        {
            ReadUi();
            string current = profileCombo.SelectedIndex > 0 ? (string)profileCombo.SelectedItem : "";
            string name = Prompt.Show(this, T.S("profileName"), current);
            if (string.IsNullOrWhiteSpace(name)) return;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Prefs.ProfilePath(name)));
                s.Save(Prefs.ProfilePath(name));
            }
            catch (Exception ex) { Error(ex); return; }
            FillProfiles(name);
        }

        void DeleteProfile()
        {
            if (profileCombo.SelectedIndex <= 0) return;
            string name = (string)profileCombo.SelectedItem;
            if (MessageBox.Show(this, T.F("profileDeleteAsk", name), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { File.Delete(Prefs.ProfilePath(name)); }
            catch (Exception ex) { Error(ex); }
            FillProfiles(null);
        }

        void Rebuild()
        {
            ReadUi();
            Build();
            Fill();
            RefreshStatus();
        }

        // ---------------- state <-> UI ----------------

        void Changed(object sender, EventArgs e)
        {
            if (loading) return;
            ReadUi();
            RefreshLabels();
        }

        double Aspect()
        {
            int w = s.Width, h = s.Height;
            if (w <= 0) GameFolder.GameResolution(out w, out h);
            if (w <= 0) { w = deskW; h = deskH; }
            return (double)w / h;
        }

        void ScreenSize(out int w, out int h)
        {
            w = s.Width; h = s.Height;
            if (w <= 0) GameFolder.GameResolution(out w, out h);
            if (w <= 0) { w = deskW; h = deskH; }
        }

        void Fill()
        {
            loading = true;
            int gw, gh;
            GameFolder.GameResolution(out gw, out gh);
            resCombo.Items.Clear();
            resCombo.Items.Add(T.S("gameRes") + (gw > 0 ? string.Format(" ({0} × {1})", gw, gh) : ""));
            foreach (var m in modes) resCombo.Items.Add(string.Format("{0} × {1}", m.Key, m.Value));
            int ri = modes.FindIndex(m => m.Key == s.Width && m.Value == s.Height);
            if (s.Width > 0 && ri < 0) { modes.Add(new KeyValuePair<int, int>(s.Width, s.Height)); resCombo.Items.Add(string.Format("{0} × {1}", s.Width, s.Height)); ri = modes.Count - 1; }
            resCombo.SelectedIndex = s.Width > 0 ? ri + 1 : 0;

            int fi = Array.FindIndex(FovChoices, a => Math.Abs(a - s.FovAspect) < 0.001);
            if (fi < 0) { fovCombo.Items.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.000}:1", s.FovAspect)); fi = fovCombo.Items.Count - 1; }
            fovCombo.SelectedIndex = fi;
            hudCheck.Checked = s.WidescreenHud;
            textCheck.Checked = s.NarrowText;
            grassBar.Value = Math.Max(6, Math.Min(24, s.Grass / 10));
            objBar.Value = (int)Math.Round(s.Objects * 10);
            detailBar.Value = (int)Math.Round(s.Detail * 20);
            splitV.Checked = s.SplitVertical;
            split3.Checked = s.SplitThree;
            arrows.Checked = s.ArrowsTopRight;
            unlock.Checked = s.UnlockAll;
            qrCombo.SelectedIndex = Math.Max(0, Array.IndexOf(QrValues, s.QuickRaceClass));
            finish.Checked = s.FinishBoxFix;
            windowCombo.SelectedIndex = Math.Max(0, Array.IndexOf(WindowValues, s.Window));
            introCheck.Checked = s.SkipIntros;
            hdCheck.Checked = s.HdTextures;
            padCheck.Checked = s.XInput;
            deadzoneBar.Value = Math.Max(0, Math.Min(30, s.Deadzone));
            curveBar.Value = (int)Math.Round(s.SteeringCurve * 10);
            vibrationBar.Value = s.Vibration;
            pauseCheck.Checked = s.StartPauses;
            chaseDistBar.Value = Math.Max(6, Math.Min(20, (int)Math.Round(s.ChaseDistance * 10)));
            chaseHeightBar.Value = Math.Max(5, Math.Min(25, (int)Math.Round(s.ChaseHeight * 10)));
            fovChaseNum.Value = s.FovChase;
            fovCockpitNum.Value = s.FovCockpit;
            fovBumperNum.Value = s.FovBumper;
            hudSpeedoCheck.Checked = s.HudSpeedo;
            hudTimeCheck.Checked = s.HudTime;
            hudBarCheck.Checked = s.HudBar;
            hudNotesCheck.Checked = s.HudNotes;
            int ki = hudKeyCombo.Items.IndexOf(s.HudKey);
            hudKeyCombo.SelectedIndex = ki > 0 ? ki : 0;
            altF4Check.Checked = s.AltF4;
            overlayCheck.Checked = s.Overlay;
            int oi = overlayKeyCombo.Items.IndexOf(s.OverlayKey);
            overlayKeyCombo.SelectedIndex = oi >= 0 ? oi : 7;
            anisoCombo.SelectedIndex = Math.Max(0, Array.IndexOf(AnisoValues, aniso));
            fpsCombo.Text = fps > 0 ? fps.ToString() : T.S("none");
            loading = false;
            RefreshLabels();
        }

        void ReadUi()
        {
            if (resCombo == null) return;
            if (resCombo.SelectedIndex > 0) { var m = modes[resCombo.SelectedIndex - 1]; s.Width = m.Key; s.Height = m.Value; }
            else if (resCombo.SelectedIndex == 0) { s.Width = s.Height = 0; }
            if (fovCombo.SelectedIndex >= 0 && fovCombo.SelectedIndex < FovChoices.Length) s.FovAspect = FovChoices[fovCombo.SelectedIndex];
            s.WidescreenHud = hudCheck.Checked;
            s.NarrowText = textCheck.Checked;
            s.Grass = grassBar.Value * 10;
            s.Objects = objBar.Value / 10.0;
            s.Detail = detailBar.Value / 20.0;
            s.SplitVertical = splitV.Checked;
            s.SplitThree = split3.Checked;
            s.ArrowsTopRight = arrows.Checked;
            s.UnlockAll = unlock.Checked;
            if (qrCombo.SelectedIndex >= 0) s.QuickRaceClass = QrValues[qrCombo.SelectedIndex];
            s.FinishBoxFix = finish.Checked;
            if (windowCombo.SelectedIndex >= 0) s.Window = WindowValues[windowCombo.SelectedIndex];
            s.SkipIntros = introCheck.Checked;
            s.HdTextures = hdCheck.Checked;
            s.XInput = padCheck.Checked;
            s.Deadzone = deadzoneBar.Value;
            s.SteeringCurve = curveBar.Value / 10.0;
            s.Vibration = vibrationBar.Value;
            s.StartPauses = pauseCheck.Checked;
            s.ChaseDistance = chaseDistBar.Value / 10.0;
            s.ChaseHeight = chaseHeightBar.Value / 10.0;
            s.FovChase = (int)fovChaseNum.Value;
            s.FovCockpit = (int)fovCockpitNum.Value;
            s.FovBumper = (int)fovBumperNum.Value;
            s.HudSpeedo = hudSpeedoCheck.Checked;
            s.HudTime = hudTimeCheck.Checked;
            s.HudBar = hudBarCheck.Checked;
            s.HudNotes = hudNotesCheck.Checked;
            s.HudKey = hudKeyCombo.SelectedIndex > 0 ? (string)hudKeyCombo.SelectedItem : "none";
            s.AltF4 = altF4Check.Checked;
            s.Overlay = overlayCheck.Checked;
            if (overlayKeyCombo.SelectedIndex >= 0) s.OverlayKey = (string)overlayKeyCombo.SelectedItem;
            aniso = AnisoValues[Math.Max(0, anisoCombo.SelectedIndex)];
            int f;
            fps = int.TryParse(fpsCombo.Text, out f) && f > 0 ? f : 0;
        }

        void RefreshLabels()
        {
            int w, h;
            ScreenSize(out w, out h);
            double aspect = (double)w / h, orig = 1.375;
            double factor = s.FovAspect > 0 ? Math.Max(1.0, aspect / s.FovAspect) : 1.0;
            double fov = 2 * Math.Atan(Math.Tan(orig / 2) * factor);
            fovResult.Text = T.F("fovResult", w, h, fov * 180 / Math.PI, orig * 180 / Math.PI);
            grassLbl.Text = T.F("grass", s.Grass);
            objLbl.Text = T.F("objects", s.Objects);
            detailLbl.Text = T.F("detail", s.Detail);
            split3.Enabled = splitV.Checked;
            textCheck.Enabled = hudCheck.Checked;
            overlayKeyCombo.Enabled = overlayCheck.Checked;
            chaseDistLbl.Text = T.F("chaseDistance", s.ChaseDistance);
            chaseHeightLbl.Text = T.F("chaseHeight", s.ChaseHeight);
            deadzoneLbl.Text = T.F("padDeadzone", s.Deadzone);
            curveLbl.Text = T.F("padCurve", s.SteeringCurve);
            vibrationLbl.Text = s.Vibration > 0 ? T.F("padVibration", s.Vibration) : T.S("padVibrationOff");
            foreach (Control c in new Control[] { deadzoneBar, curveBar, vibrationBar, pauseCheck, deadzoneLbl, curveLbl, vibrationLbl }) c.Enabled = padCheck.Checked;
        }

        void ApplyPreset(string key)
        {
            ReadUi();
            int w = s.Width, h = s.Height;
            double a = Aspect();
            s = key == "presetOriginal" ? Settings.Original() : key == "presetMax" ? Settings.Maximum(a) : Settings.Recommended(a);
            s.Width = w; s.Height = h;
            if (key != "presetOriginal" && aniso == 0 && dir != null && GameFolder.Dxvk(dir) == GameFolder.DxvkState.Dxvk) aniso = 16;
            Fill();
        }

        // ---------------- folder and status ----------------

        void Browse()
        {
            using (var d = new FolderBrowserDialog { Description = T.S("pickFolder"), ShowNewFolderButton = false })
            {
                if (GameFolder.HasGame(dir)) d.SelectedPath = dir;
                if (d.ShowDialog(this) == DialogResult.OK) SetFolder(d.SelectedPath);
            }
        }

        void SetFolder(string d)
        {
            dir = GameFolder.HasGame(d) ? d : null;
            folderBox.Text = d ?? "";
            if (dir != null)
            {
                Prefs.SaveFolder(dir);
                int gw, gh;
                GameFolder.GameResolution(out gw, out gh);
                double aspect = gw > 0 ? (double)gw / gh : (double)deskW / deskH;
                s = Settings.Load(Path.Combine(dir, GameFolder.IniName), aspect);
                GameFolder.ReadDxvkConf(dir, out aniso, out fps);
            }
            Fill();
            RefreshStatus();
            RefreshHd();
        }

        void RefreshStatus()
        {
            bool ok = dir != null;
            foreach (Control c in new Control[] { installBtn, playBtn, uninstallBtn, dxvkButton }) c.Enabled = ok;
            reportBox.Text = logBox.Text = "";
            if (!ok)
            {
                status.Text = "✖ " + (string.IsNullOrEmpty(folderBox.Text) ? T.S("noFolder") : T.S("noExe"));
                status.ForeColor = Bad;
                dxvkStatus.Text = "";
                return;
            }
            // dry run of the core with the options on screen
            ReadUi();
            string tmp = Path.Combine(Path.GetTempPath(), "CMR04Rewind-scan.ini");
            s.Save(tmp);
            int w, h;
            ScreenSize(out w, out h);
            string report;
            int n = GameFolder.Scan(dir, tmp, w, h, out report);
            reportBox.Text = report;
            bool installed = GameFolder.Installed(dir);
            uninstallBtn.Enabled = installed;
            var m = System.Text.RegularExpressions.Regex.Match(report, @"Signatures: (\d+) of (\d+)");
            bool partial = m.Success && m.Groups[1].Value != m.Groups[2].Value;
            if (n < 0)
            {
                status.Text = "✖ " + T.S("incompatible");
                status.ForeColor = Bad;
            }
            else if (partial)
            {
                status.Text = "⚠ " + T.S("partial");
                status.ForeColor = Color.FromArgb(0x9a, 0x6a, 0x00);
            }
            else
            {
                status.Text = "✔ " + (installed ? T.S("installed") : T.S("notInstalled"));
                status.ForeColor = installed ? Ok : Color.FromArgb(0x9a, 0x6a, 0x00);
            }
            string log = Path.Combine(dir, GameFolder.LogName);
            logBox.Text = File.Exists(log) ? File.ReadAllText(log).Replace("\n", "\r\n").Replace("\r\r", "\r") : T.S("noLog");
            RefreshDxvk();
        }

        void RefreshDxvk()
        {
            var st = GameFolder.Dxvk(dir);
            bool bundled = GameFolder.BundledDxvk() != null;
            dxvkStatus.Text = st == GameFolder.DxvkState.Dxvk ? T.S("dxvkOn") : st == GameFolder.DxvkState.Other ? T.S("dxvkOther") : bundled ? T.S("dxvkOff") : T.S("dxvkMissing");
            dxvkButton.Text = st == GameFolder.DxvkState.Dxvk ? T.S("dxvkRemove") : T.S("dxvkInstall");
            dxvkButton.Enabled = st == GameFolder.DxvkState.Dxvk || (st == GameFolder.DxvkState.None && bundled);
            anisoCombo.Enabled = fpsCombo.Enabled = st == GameFolder.DxvkState.Dxvk;
        }

        void ToggleDxvk()
        {
            if (!Ready()) return;
            try
            {
                if (GameFolder.Dxvk(dir) == GameFolder.DxvkState.Dxvk) GameFolder.RemoveDxvk(dir);
                else GameFolder.InstallDxvk(dir);
            }
            catch (Exception ex) { Error(ex); }
            RefreshDxvk();
        }

        // ---------------- actions ----------------

        // Game closed and folder writable (offers to restart elevated when it is not).
        bool Ready()
        {
            if (GameFolder.GameRunning()) { MessageBox.Show(this, T.S("running"), Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return false; }
            if (GameFolder.Writable(dir)) return true;
            if (MessageBox.Show(this, T.S("needAdmin"), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--folder \"" + dir + "\"") { Verb = "runas", UseShellExecute = true });
                    Close();
                }
                catch (System.ComponentModel.Win32Exception) { }
            }
            return false;
        }

        void DoInstall(bool play)
        {
            if (dir == null || !Ready()) return;
            ReadUi();
            try
            {
                bool replace = false;
                if (GameFolder.ForeignDinput(dir))
                {
                    if (MessageBox.Show(this, T.S("foreignDinput"), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                    replace = true;
                }
                GameFolder.Install(dir, s, replace);
                if (GameFolder.Dxvk(dir) == GameFolder.DxvkState.Dxvk) GameFolder.WriteDxvkConf(dir, aniso, fps);
            }
            catch (Exception ex) { Error(ex); return; }
            RefreshStatus();
            if (play)
            {
                Process.Start(new ProcessStartInfo(Path.Combine(dir, GameFolder.Exe)) { WorkingDirectory = dir, UseShellExecute = true });
                WindowState = FormWindowState.Minimized;
            }
            else
            {
                MessageBox.Show(this, T.S("saved"), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        void DoUninstall()
        {
            if (dir == null || !Ready()) return;
            try { GameFolder.Uninstall(dir); }
            catch (Exception ex) { Error(ex); return; }
            MessageBox.Show(this, T.S("removed"), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            SetFolder(dir);
        }

        void Error(Exception ex)
        {
            MessageBox.Show(this, ex.Message, T.S("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // Launcher preferences in %APPDATA%\CMR04Rewind.
    static class Prefs
    {
        static string Folder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CMR04Rewind"); } }

        public static string LastFolder()
        {
            string p = Path.Combine(Folder, "folder.txt");
            return File.Exists(p) ? File.ReadAllText(p).Trim() : null;
        }

        public static void SaveFolder(string dir) { Write("folder.txt", dir); }

        // The user's DiRT Rally 2.0 folder, for the HD textures.
        public static string Dr2Folder()
        {
            string p = Path.Combine(Folder, "dr2.txt");
            return File.Exists(p) ? File.ReadAllText(p).Trim() : null;
        }

        public static void SaveDr2Folder(string dir) { Write("dr2.txt", dir); }

        public static void LoadLanguage()
        {
            string p = Path.Combine(Folder, "language.txt");
            if (File.Exists(p)) T.Italian = File.ReadAllText(p).Trim() == "it";
        }

        public static void SaveLanguage(bool italian) { Write("language.txt", italian ? "it" : "en"); }

        public static bool CheckUpdates()
        {
            string p = Path.Combine(Folder, "updates.txt");
            return !File.Exists(p) || File.ReadAllText(p).Trim() != "0";
        }

        public static void SaveCheckUpdates(bool on) { Write("updates.txt", on ? "1" : "0"); }

        // Profiles: complete option sets saved as INI files, applied with "Save and install".
        public static string ProfilePath(string name) { return Path.Combine(Folder, "profiles", name.Trim() + ".ini"); }

        public static IEnumerable<string> Profiles()
        {
            string d = Path.Combine(Folder, "profiles");
            if (!Directory.Exists(d)) return Enumerable.Empty<string>();
            return Directory.GetFiles(d, "*.ini").Select(f => Path.GetFileNameWithoutExtension(f)).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase);
        }

        static void Write(string name, string text)
        {
            try { Directory.CreateDirectory(Folder); File.WriteAllText(Path.Combine(Folder, name), text); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
