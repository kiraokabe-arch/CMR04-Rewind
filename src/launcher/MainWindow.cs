using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Rewind
{
    // The window: title bar, pages on the left, and at the bottom the state of the game folder with
    // the Play button. The pages are in Pages.cs, HdPage.cs, OnlinePage.cs and DownloadsPage.cs, the
    // news about updates in UpdateBar.cs.
    //
    // There is no "save": an option changed here reaches CMR04Rewind.ini a moment later. Only the
    // options that changed are written, because the in-game menu saves to the same file.
    sealed partial class MainWindow : Window
    {
        // ---- options ----
        Settings s = new Settings(), saved;  // on screen; as last read from or written to the folder
        int aniso, fps, savedAniso, savedFps;
        bool dirty, blocked;                 // not written yet; cannot be written, the folder is protected

        // ---- what is in the game folder ----
        string dir, picked;                  // the game's folder; the chosen one, also when the game is not there
        bool installed, upToDate, running, partial;
        int features;                        // -1: not a cmr4.exe Rewind knows
        string report = "", dxvkVersion, signature;
        Dxvk.State dxvk;

        readonly List<KeyValuePair<int, int>> modes = Display.Modes();
        readonly int deskW, deskH, deskHz;
        readonly DispatcherTimer saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        readonly DispatcherTimer toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };

        Grid shell;
        ListBox nav;
        ScrollViewer scroller;
        ContentControl statusHost, toastHost;
        Button play;
        TextBlock maximize;
        string page = "home";
        int dialogs;
        Action changed;                      // keeps the open page in step with the options

        public MainWindow(string folder, string restore)
        {
            Display.Current(out deskW, out deskH, out deskHz);
            Title = "CMR04 Rewind";
            Background = Ui.Brush("Back");
            Foreground = Ui.Brush("Ink");
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 14;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            Width = Math.Min(1160, SystemParameters.WorkArea.Width - 40);
            Height = Math.Min(800, SystemParameters.WorkArea.Height - 40);
            MinWidth = 900;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 40, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
            SourceInitialized += (o, e) => Native.DarkFrame(this);
            StateChanged += (o, e) => FitMaximized();
            saveTimer.Tick += (o, e) => Flush();
            toastTimer.Tick += (o, e) => HideToast();

            // the guided setup opens by itself only to who has never used Rewind, or left it half way
            bool? done = Prefs.SetupDone();
            bool known = folder != null || Prefs.LastFolder() != null;
            SetFolder(folder ?? Prefs.LastFolder() ?? GameFolder.FromRegistry());
            firstTime = Program.CaptureDir == null && (done == false || done == null && !known && !installed);
            if (restore != null && dir != null) Restore(restore);
            Build();

            Loaded += (o, e) =>
            {
                noDxvk = SetupAgain == "plain";
                if (SetupAgain != null) OpenSetup(Question.Install);
                else if (firstTime) OpenSetup();
                Run(StartUpdates);
            };
            Activated += (o, e) => LookAgain();
        }

        // ================ frame ================

        void Build()
        {
            shell = new Grid { Background = Ui.Brush("Back") };
            shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(232) });
            shell.ColumnDefinitions.Add(new ColumnDefinition());
            shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
            shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            shell.RowDefinitions.Add(new RowDefinition());
            shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Put(new Border { Background = Ui.Brush("Nav") }, 0, 0, 4);
            TextBlock name = Ui.Text("CMR04 Rewind", "Caption", "Ink");
            Put(Ui.Space(Ui.Line(new Logo(12) { VerticalAlignment = VerticalAlignment.Center }, Ui.Space(name, 10, 0)), 18, 0), 0, 0).VerticalAlignment = VerticalAlignment.Center;

            maximize = new TextBlock();
            var bar = Ui.Line(
                updateLink = Ui.Link("", () => { updateHidden = false; ShowUpdate(); }),
                Ui.Space(Ui.Button(T.L("English", "Italiano"), SwitchLanguage, "QuietButton", "\uE774"), 0, 0, 8),
                CaptionButton(new TextBlock { Text = "\uE921" }, "CaptionButton", T.L("Riduci a icona", "Minimise"), () => WindowState = WindowState.Minimized),
                CaptionButton(maximize, "CaptionButton", T.L("Ingrandisci", "Maximise"), () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized),
                CaptionButton(new TextBlock { Text = "\uE8BB" }, "CloseButton", T.L("Chiudi", "Close"), Close));
            bar.HorizontalAlignment = HorizontalAlignment.Right;
            foreach (UIElement b in bar.Children) WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            Put(bar, 1, 0);

            var panel = new FrameworkElementFactory(typeof(DockPanel));
            panel.SetValue(DockPanel.LastChildFillProperty, false);
            nav = new ListBox { Style = Ui.Style("NavList"), ItemsPanel = new ItemsPanelTemplate(panel), Margin = new Thickness(8, 8, 8, 8) };
            AutomationProperties.SetName(nav, T.L("Pagine", "Pages"));
            AddNav("home", "\uE80F", "Home");
            AddNav("display", "\uE7F4", T.L("Schermo", "Display"));
            AddNav("view", "\uE890", T.L("Visuale e HUD", "View and HUD"));
            AddNav("split", "\uE89A", T.L("Schermo condiviso", "Split screen"));
            AddNav("perf", "\uE9D2", T.L("Prestazioni", "Performance"));
            AddNav("game", "\uE804", T.L("Gioco", "Game"));
            AddNav("pad", "\uE7FC", "Controller");
            AddNav("hd", "\uE8B9", T.L("Texture HD", "HD textures"));
            AddNav("online", "\uE774", "Online");
            AddNav("downloads", "\uE896", T.L("Download", "Downloads"));
            AddNav("about", "\uE946", "Info", Dock.Bottom);
            nav.SelectionChanged += (o, e) => { if (nav.SelectedItem != null) Show((string)((ListBoxItem)nav.SelectedItem).Tag); };
            Put(nav, 0, 1, 3);

            updateHost = new ContentControl { Focusable = false };
            AutomationProperties.SetLiveSetting(updateHost, AutomationLiveSetting.Polite);
            Put(updateHost, 1, 1);
            ShowUpdate();

            scroller = new ScrollViewer { Style = Ui.Style("PageScroller") };
            Put(scroller, 1, 2);
            toastHost = new ContentControl { Focusable = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 24, 16) };
            AutomationProperties.SetLiveSetting(toastHost, AutomationLiveSetting.Polite);
            Put(toastHost, 1, 2);

            statusHost = new ContentControl { Focusable = false };
            play = Ui.Button("", () => Run(Play), "AccentButton");
            play.MinWidth = 172;
            play.Height = 44;
            play.FontSize = 16;
            var foot = new Border { BorderBrush = Ui.Brush("CardLine"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(32, 14, 32, 14), Child = Ui.Sides(statusHost, play, 24) };
            Put(foot, 1, 3);

            Content = new Grid { Background = Ui.Brush("Nav"), Children = { shell } };
            FitMaximized();
            ShowStatus();
            Select(page);
            setupLayer = null;
            if (guided) ShowSetup();
        }

        T Put<T>(T e, int column, int row, int rows = 1) where T : UIElement
        {
            Grid.SetColumn(e, column);
            Grid.SetRow(e, row);
            Grid.SetRowSpan(e, rows);
            shell.Children.Add(e);
            return e;
        }

        static Button CaptionButton(TextBlock glyph, string style, string name, Action click)
        {
            var b = new Button { Style = Ui.Style(style), Content = glyph, Focusable = false };
            AutomationProperties.SetName(b, name);
            b.Click += (o, e) => click();
            return b;
        }

        void AddNav(string key, string glyph, string text, Dock dock = Dock.Top)
        {
            var item = new ListBoxItem { Style = Ui.Style("NavItem"), Tag = key, Content = Ui.Line(Ui.Space(Ui.Icon(glyph), 0, 0, 14), new TextBlock { Text = text }) };
            AutomationProperties.SetName(item, text);
            DockPanel.SetDock(item, dock);
            nav.Items.Add(item);
        }

        // A maximised window reaches past the screen by the width of its frame.
        void FitMaximized()
        {
            bool max = WindowState == WindowState.Maximized;
            shell.Margin = new Thickness(max ? SystemParameters.WindowResizeBorderThickness.Left + 4 : 0);
            maximize.Text = max ? "\uE923" : "\uE922";
        }

        void SwitchLanguage()
        {
            if (dialogs > 0) return;
            T.Italian = !T.Italian;
            Prefs.SaveLanguage(T.Italian);
            HideToast();
            Build();
        }

        // Lets the layout and the drawing catch up (for the pictures of --capture).
        public void Settle() { Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); }

        public void ShowSamples(Action toast, Action dialog)
        {
            release = new Updates.Release { Version = "9.9.0", Url = "", Size = 1500000 };
            ShowUpdate();
            Toast(T.L("Preset applicato: Massimo", "Preset applied: Maximum"), T.L("Annulla", "Undo"), () => { });
            Settle();
            toast();
            HideToast();
            Run(Uninstall);
            Settle();
            dialog();
        }

        // ---- pages ----

        public static readonly string[] PageKeys = { "home", "display", "view", "split", "perf", "game", "pad", "hd", "online", "downloads", "about" };

        public void Select(string key) { nav.SelectedItem = nav.Items.Cast<ListBoxItem>().First(i => (string)i.Tag == key); }

        void Show(string key)
        {
            page = key;
            changed = null;
            scroller.Content = BuildPage(key);
            scroller.ScrollToTop();
            if (!SystemParameters.ClientAreaAnimation || Program.CaptureDir != null) return;
            var shift = new TranslateTransform();
            ((UIElement)scroller.Content).RenderTransform = shift;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
            ((UIElement)scroller.Content).BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        }

        // The same page again, after something other than its own controls changed.
        void Rebuild()
        {
            if (scroller == null) return;
            double at = scroller.VerticalOffset;
            changed = null;
            var focused = Keyboard.FocusedElement as FrameworkElement;
            string name = focused != null && scroller.IsAncestorOf(focused) ? AutomationProperties.GetName(focused) : "";
            scroller.Content = BuildPage(page);
            scroller.ScrollToVerticalOffset(at);
            if (name == "") return;
            // the keyboard goes on from the same control
            scroller.UpdateLayout();
            FrameworkElement same = Find(scroller, name);
            if (same != null) same.Focus();
        }

        static FrameworkElement Find(DependencyObject root, string name)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var c = VisualTreeHelper.GetChild(root, i) as FrameworkElement;
                if (c == null) continue;
                if (c.Focusable && c.IsEnabled && AutomationProperties.GetName(c) == name) return c;
                FrameworkElement inside = Find(c, name);
                if (inside != null) return inside;
            }
            return null;
        }

        // ---- status ----

        void ShowStatus(string detail = null)
        {
            if (statusHost == null) return;
            string glyph = "\uE7BA", brush = "Warn", text, more = null;
            Button action = null;
            if (dir == null)
            {
                text = T.L("Scegli la cartella del gioco", "Choose the game folder");
                more = picked == null ? T.L("È quella che contiene cmr4.exe", "The one that contains cmr4.exe") : T.L("cmr4.exe non è in ", "cmr4.exe is not in ") + picked;
                action = Ui.Button(T.L("Sfoglia…", "Browse…"), Browse);
            }
            else if (blocked)
            {
                text = T.L("Modifiche non salvate: la cartella è protetta", "Changes not saved: the folder is protected");
                more = T.L("Servono i diritti di amministratore per scriverci", "Writing there takes administrator rights");
                action = Ui.Button(T.L("Riavvia come amministratore", "Restart as administrator"), () => Elevate(), null, "\uE83D");
            }
            else if (features < 0)
            {
                glyph = "\uEA39"; brush = "Bad";
                text = T.L("Questo cmr4.exe non è riconosciuto", "This cmr4.exe is not recognised");
                more = T.L("Usa quello originale, non modificato da altre patch", "Use the original one, not modified by other patches");
            }
            else if (running)
            {
                glyph = "\uE768"; brush = "Ok";
                text = T.L("Il gioco è aperto", "The game is running");
                more = T.L("Le modifiche fatte qui valgono dal prossimo avvio", "Changes made here apply from the next start");
            }
            else if (!installed)
            {
                text = T.L("Rewind non è ancora installato", "Rewind is not installed yet");
                more = T.L("Si installa da solo quando premi Installa e gioca", "It installs itself when you press Install and play");
            }
            else if (!upToDate)
            {
                glyph = "\uE896"; brush = "Ok";
                text = T.L("Aggiornamento pronto", "Update ready");
                more = T.L("Rewind " + Updates.Current + " si installa quando premi Gioca", "Rewind " + Updates.Current + " installs when you press Play");
            }
            else if (partial)
            {
                text = T.L("Pronto, ma alcune funzioni non sono disponibili", "Ready, but some features are not available");
                more = T.L("cmr4.exe è già modificato da un'altra patch: i dettagli sono in Info", "cmr4.exe is already modified by another patch: see Info for details");
            }
            else
            {
                glyph = "\uEC61"; brush = "Ok";
                text = T.L("Pronto", "Ready");
                more = T.L("Le modifiche si salvano da sole", "Changes are saved as you make them");
            }
            TextBlock second = Ui.Text(detail ?? more, "Caption");
            second.TextTrimming = TextTrimming.CharacterEllipsis;
            second.TextWrapping = TextWrapping.NoWrap;
            statusHost.Content = Ui.Sides(Ui.Sides(new Border { Child = Ui.Icon(glyph, brush, 20), Width = 24 }, Ui.Stack(Ui.Text(text, "Body"), second), 12), action, 16);
            // the icon keeps its size, the words take the rest
            var g = (Grid)((Grid)statusHost.Content).Children[0];
            g.ColumnDefinitions[0].Width = GridLength.Auto;
            g.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);

            string label = dir != null && !installed ? T.L("Installa e gioca", "Install and play") : T.L("Gioca", "Play");
            play.Content = Ui.Line(Ui.Space(Ui.Icon("\uE768", null, 15), 0, 0, 10), new TextBlock { Text = label });
            AutomationProperties.SetName(play, label);
            play.IsEnabled = dir != null && !running;
        }

        // ================ messages ================

        void Toast(string text, string action = null, Action act = null)
        {
            Button b = action == null ? null : Ui.Link(action, () => { HideToast(); act(); });
            var card = new Border
            {
                Background = Ui.Brush("Float"), BorderBrush = Ui.Brush("FloatLine"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16, b == null ? 10 : 6, b == null ? 16 : 8, b == null ? 10 : 6), MaxWidth = 640, Child = Ui.Sides(Ui.Text(text, "Body"), b, 12),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 20, ShadowDepth = 4, Opacity = 0.5 },
            };
            toastHost.Content = card;
            toastTimer.Stop();
            toastTimer.Start();
        }

        void HideToast() { toastTimer.Stop(); if (toastHost != null) toastHost.Content = null; }

        // A question over the window. The answer is the index of the button, -1 for Esc; the first
        // button is the one that Enter presses.
        Task<int> Dialog(string title, UIElement body, params string[] buttons)
        {
            var done = new TaskCompletionSource<int>();
            var root = (Grid)Content;
            IInputElement before = Keyboard.FocusedElement;
            var scrim = new Grid { Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), Margin = new Thickness(0, 40, 0, 0) };
            Action<int> close = answer =>
            {
                if (!root.Children.Contains(scrim)) return;
                root.Children.Remove(scrim);
                dialogs--;
                if (before != null) before.Focus();
                done.SetResult(answer);
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0) };
            for (int i = 0; i < buttons.Length; i++)
            {
                int answer = i;
                Button b = Ui.Button(buttons[i], () => close(answer), i == 0 ? "AccentButton" : null);
                b.MinWidth = 96;
                b.IsDefault = i == 0;
                b.IsCancel = i > 0 && i == buttons.Length - 1 || buttons.Length == 1;
                if (i > 0) b.Margin = new Thickness(8, 0, 0, 0);
                row.Children.Add(b);
            }
            var box = new Border
            {
                Background = Ui.Brush("Card"), BorderBrush = Ui.Brush("FloatLine"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(24),
                Width = 480, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Child = Ui.Stack(Ui.Space(Ui.Text(title, "Subtitle"), 0, 0, 0, 12), body, row),
            };
            KeyboardNavigation.SetTabNavigation(box, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetControlTabNavigation(box, KeyboardNavigationMode.None);
            AutomationProperties.SetName(box, title);
            scrim.Children.Add(box);
            dialogs++;
            root.Children.Add(scrim);
            Dispatcher.BeginInvoke((Action)(() => box.MoveFocus(new TraversalRequest(FocusNavigationDirection.First))), DispatcherPriority.Input);
            return done.Task;
        }

        Task<int> Ask(string title, string text, params string[] buttons) { return Dialog(title, Ui.Text(text, "Body", "Ink2"), buttons); }
        Task<int> Tell(string title, string text) { return Ask(title, text, "OK"); }

        async Task<string> Prompt(string title, string text, string value)
        {
            var field = new TextBox { Text = value, MaxLength = 60 };
            AutomationProperties.SetName(field, title);
            field.SelectAll();
            int answer = await Dialog(title, Ui.Stack(Ui.Space(Ui.Text(text, "Body", "Ink2"), 0, 0, 0, 12), field), T.L("Salva", "Save"), T.L("Annulla", "Cancel"));
            return answer == 0 ? field.Text.Trim() : null;
        }

        // Runs something a button started and shows what went wrong.
        async void Run(Func<Task> action)
        {
            try { await action(); }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223) { }  // the user said no to Windows
            catch (Exception e) when (Expected(e))
            {
                Look();
                await Tell(T.L("Non è andata a buon fine", "That did not work"), e.Message);
            }
        }

        // What the disk, Windows or the network may refuse; anything else is a mistake of this program.
        static bool Expected(Exception e)
        {
            return e is IOException || e is UnauthorizedAccessException || e is Win32Exception || e is InvalidOperationException || e is InvalidDataException || e is BadImageFormatException || e is System.Net.WebException;
        }

        static void Open(string address) { try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); } catch (Win32Exception) { } }

        // ================ options ================

        string IniPath { get { return Path.Combine(dir, GameFolder.IniName); } }

        // An option changed on a page.
        void Touch()
        {
            dirty = true;
            saveTimer.Stop();
            saveTimer.Start();
            if (changed != null) changed();
        }

        void LoadOptions()
        {
            int gw, gh;
            GameFolder.GameResolution(out gw, out gh);
            double aspect = gw > 0 ? (double)gw / gh : (double)deskW / deskH;
            bool waiting = dir != null && !GameFolder.Installed(dir) && File.Exists(Prefs.PendingPath);
            s = dir == null ? Settings.Recommended(aspect) : Settings.Load(waiting ? Prefs.PendingPath : IniPath, aspect);
            aniso = fps = 0;
            if (dir != null) GameFolder.ReadDxvkConf(dir, out aniso, out fps);
            Remember();
        }

        void Remember() { saved = s.Clone(); savedAniso = aniso; savedFps = fps; dirty = false; }

        void Flush()
        {
            saveTimer.Stop();
            if (!dirty || dir == null) return;
            try
            {
                // until Rewind is installed the game folder is left alone
                if (!installed) Prefs.SavePending(s);
                else (s = s.MergedInto(IniPath, saved, Aspect())).Save(IniPath);
                WriteDxvkConf();
                Remember();
                blocked = false;
                signature = Signature();
                ShowStatus(T.L("Modifiche salvate", "Changes saved"));
            }
            catch (UnauthorizedAccessException) { blocked = true; ShowStatus(); }
            catch (IOException e) { Toast(e.Message, T.L("Riprova", "Try again"), Flush); }
        }

        void WriteDxvkConf()
        {
            if (dxvk == Dxvk.State.Installed && (aniso != savedAniso || fps != savedFps)) GameFolder.WriteDxvkConf(dir, aniso, fps);
        }

        double Aspect()
        {
            int w, h;
            ScreenSize(out w, out h);
            return (double)w / h;
        }

        // The resolution the game will use.
        void ScreenSize(out int w, out int h)
        {
            w = s.Width; h = s.Height;
            if (w <= 0) GameFolder.GameResolution(out w, out h);
            if (w <= 0) { w = deskW; h = deskH; }
        }

        // ================ game folder ================

        void Browse()
        {
            string d = Native.PickFolder(this, T.L("Scegli la cartella che contiene cmr4.exe", "Choose the folder that contains cmr4.exe"), dir ?? picked);
            if (d == null) return;
            SetFolder(GameFolder.Near(d) ?? d);
            Rebuild();
        }

        void SetFolder(string d)
        {
            Flush();
            picked = string.IsNullOrEmpty(d) ? null : d;
            dir = GameFolder.HasGame(d) ? d : null;
            blocked = false;
            if (dir != null && Program.CaptureDir == null) Prefs.SaveFolder(dir);
            LoadOptions();
            if (dir != null) Scan();
            Look();
        }

        // Dry run of the core on the game with the options on screen.
        void Scan()
        {
            string tmp = Path.GetTempFileName();
            s.Save(tmp);
            int w, h;
            ScreenSize(out w, out h);
            features = GameFolder.Scan(dir, tmp, w, h, out report);
            File.Delete(tmp);
            Match m = Regex.Match(report, @"Signatures: (\d+) of (\d+)");
            partial = m.Success && m.Groups[1].Value != m.Groups[2].Value;
        }

        void Look()
        {
            running = GameFolder.GameRunning();
            installed = upToDate = false;
            dxvk = Dxvk.State.None;
            if (dir != null)
            {
                installed = GameFolder.Installed(dir);
                upToDate = installed && GameFolder.UpToDate(dir);
                dxvk = Dxvk.Installed(dir, out dxvkVersion);
            }
            signature = Signature();
            ShowStatus();
        }

        // Changes when anything this window shows was changed by something else.
        string Signature()
        {
            if (dir == null) return "";
            return GameFolder.GameRunning() + string.Concat(new[] { GameFolder.Exe, GameFolder.Dll, GameFolder.IniName, "d3d9.dll", "dxvk.conf" }.Select(f =>
            {
                var i = new FileInfo(Path.Combine(dir, f));
                return "|" + (i.Exists ? i.LastWriteTimeUtc.Ticks + ":" + i.Length : "");
            }));
        }

        // The window is in front again: the game, its menu or another program may have changed things.
        void LookAgain()
        {
            if (dir == null || scroller == null || dxvkWork != null || Signature() == signature) return;
            if (!GameFolder.HasGame(dir)) { SetFolder(dir); Rebuild(); return; }
            if (!dirty) LoadOptions();
            Look();
            Rebuild();
        }

        // ================ actions ================

        // The game is closed and its folder can be written; otherwise says what to do.
        async Task<bool> Ready()
        {
            if (GameFolder.GameRunning())
            {
                await Tell(T.L("Il gioco è aperto", "The game is running"), T.L("Chiudilo e riprova.", "Close it and try again."));
                return false;
            }
            if (GameFolder.Writable(dir)) return true;
            if (await Ask(T.L("La cartella del gioco è protetta", "The game folder is protected"),
                T.L("Per scriverci servono i diritti di amministratore. Il launcher si riapre da solo con le opzioni che hai scelto.", "Writing there takes administrator rights. The launcher opens again with the options you chose."),
                T.L("Riavvia come amministratore", "Restart as administrator"), T.L("Annulla", "Cancel")) == 0) Elevate();
            return false;
        }

        // What another start of this program needs to go on from here; unsaved: with the options on screen.
        string Arguments(bool unsaved)
        {
            if (dir == null) return "";
            string folder = " --folder \"" + dir.TrimEnd('\\') + "\"";
            if (!unsaved) return folder;
            string keep = Path.Combine(Path.GetTempPath(), "CMR04Rewind-restart");
            Directory.CreateDirectory(keep);
            s.Save(Path.Combine(keep, GameFolder.IniName));
            GameFolder.WriteDxvkConf(keep, aniso, fps);
            return folder + " --restore \"" + keep + "\"";
        }

        void Elevate(string more = "")
        {
            try
            {
                Process.Start(new ProcessStartInfo(Updates.ProgramPath, Arguments(true) + more) { Verb = "runas", UseShellExecute = true });
                dirty = false;
                Close();
            }
            catch (Win32Exception) { }  // the user said no
        }

        void Restore(string keep)
        {
            string ini = Path.Combine(keep, GameFolder.IniName);
            if (!File.Exists(ini)) return;
            s = Settings.Load(ini, Aspect());
            GameFolder.ReadDxvkConf(keep, out aniso, out fps);
            Touch();
        }

        async Task<bool> Install()
        {
            if (dir == null || !await Ready()) return false;
            bool foreign = GameFolder.ForeignDinput(dir);
            if (foreign && await Ask(T.L("C'è già un'altra mod", "Another mod is already there"),
                T.L("Nella cartella del gioco c'è un dinput8.dll che non è di Rewind. Se lo sostituisci, una copia resta come dinput8.dll.rewind-backup e torna al suo posto quando rimuovi Rewind.",
                    "The game folder has a dinput8.dll that is not Rewind's. If you replace it, a copy stays as dinput8.dll.rewind-backup and goes back to its place when you remove Rewind."),
                T.L("Sostituisci", "Replace"), T.L("Annulla", "Cancel")) != 0) return false;
            saveTimer.Stop();
            if (installed) s = s.MergedInto(IniPath, saved, Aspect());
            GameFolder.Install(dir, s, foreign);
            // sharp text and HUD from the game's own pictures: made once, in a few seconds
            string game = dir;
            int sharp = Hd.SharpInterface.ScaleFor(s.Height > 0 ? s.Height : deskH);
            if (!Hd.SharpInterface.Made(game, sharp)) Toast(T.L("Preparo testo e HUD nitidi: solo la prima volta, qualche secondo", "Making the text and the HUD sharp: the first time only, a few seconds"));
            try { await Task.Run(() => Hd.SharpInterface.Make(game, sharp)); }
            catch (Exception e) when (Expected(e)) { }  // the game works without them
            File.Delete(Prefs.PendingPath);
            WriteDxvkConf();
            Remember();
            blocked = false;
            Look();
            Rebuild();
            return true;
        }

        Task Play() { return StartGame(""); }

        async Task StartGame(string arguments)
        {
            if (!await Install()) return;
            var start = new ProcessStartInfo(Path.Combine(dir, GameFolder.Exe), arguments) { WorkingDirectory = dir, UseShellExecute = false };
            // where the core writes how a lobby goes (OnlinePage.cs)
            File.Delete(Online.StatePath);
            start.EnvironmentVariables["CMR04REWIND_LOBBY"] = Online.StatePath;
            Process game;
            try { game = Process.Start(start); }
            catch (Win32Exception e) when (e.NativeErrorCode == 740)  // set to run as administrator: only the shell can ask
            {
                game = Process.Start(new ProcessStartInfo(start.FileName, arguments) { WorkingDirectory = dir, UseShellExecute = true });
            }
            WindowState = WindowState.Minimized;
            if (game == null) return;
            FollowLobby(game);
            // when the game closes, the window shows what its menu changed
            try { game.EnableRaisingEvents = true; game.Exited += (o, e) => Dispatcher.BeginInvoke((Action)LookAgain); }
            catch (Win32Exception) { }  // the game runs as administrator
            catch (InvalidOperationException) { }
        }

        async Task Uninstall()
        {
            if (dir == null || !await Ready()) return;
            if (await Ask(T.L("Rimuovere Rewind?", "Remove Rewind?"),
                T.L("Il gioco torna com'era e le opzioni vengono cancellate: salvale in un profilo se vuoi ritrovarle. DXVK e le texture HD restano dove sono.",
                    "The game goes back to how it was and the options are deleted: save them in a profile if you want them again. DXVK and the HD textures stay where they are."),
                T.L("Rimuovi", "Remove"), T.L("Annulla", "Cancel")) != 0) return;
            dirty = false;
            GameFolder.Uninstall(dir);
            File.Delete(Prefs.PendingPath);
            SetFolder(dir);
            Rebuild();
            Toast(T.L("Rewind rimosso: il gioco è di nuovo quello originale", "Rewind removed: the game is the original one again"));
        }

        // Applies a whole set of options; "Undo" brings the previous ones back.
        void Apply(Settings next, int filter, string message)
        {
            Settings before = s;
            int old = aniso;
            s = next;
            aniso = filter;
            Touch();
            Rebuild();
            Toast(message, T.L("Annulla", "Undo"), () => { s = before; aniso = old; Touch(); Rebuild(); });
        }

        bool closing;
        protected override async void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (!closing && hdThread != null)
            {
                e.Cancel = true;
                await Task.Yield();
                if (await Ask(T.L("Le texture HD non sono finite", "The HD textures are not finished"),
                    T.L("Se chiudi ora, le prove già completate restano e potrai riprendere da lì.", "If you close now, the finished stages are kept and you can go on from there."),
                    T.L("Interrompi e chiudi", "Stop and close"), T.L("Continua", "Keep going")) != 0) return;
                closing = true;
                Close();
                return;
            }
            hdCancel = dxvkCancel = true;
            Flush();
        }
    }
}
