using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Rewind
{
    // The guided setup of the first start: one question at a time, each with an answer already
    // chosen, so that pressing Next all the way gives a game that is ready. It covers the pages
    // until it is finished or skipped, and can be opened again from Home and Info.
    sealed partial class MainWindow
    {
        enum Question { Game, Screen, Look, Pad, Extras, Install, Done }
        const int Questions = 6;             // Done asks nothing

        public string SetupAgain;            // opened as administrator by the setup itself: "dxvk" or "plain"
        readonly bool firstTime;

        bool guided, fresh;                  // the setup is open; Rewind is not installed yet
        Question question;
        Grid setupLayer;
        bool searching, searched;            // looking for the game on the disks; done that
        bool noDxvk, working;                // the player does not want DXVK; installing
        string padsNow, dxvkProblem, wrongFolder;
        Settings before;                     // the options before the setup, to go back to them
        string look;                         // the preset chosen, or "own" for the options before the setup
        DispatcherTimer padTimer;

        void OpenSetup(Question first = Question.Game)
        {
            guided = true;
            fresh = !installed;
            question = first;
            before = s.Clone();
            wrongFolder = dxvkProblem = null;
            working = false;
            if (Program.CaptureDir == null) Prefs.SaveSetup(false);
            if (fresh && first == Question.Game)
            {
                // the answers already chosen
                s.Width = deskW;
                s.Height = deskH;
                s.Window = "borderless";
                look = "recommended";
                s = Settings.Preset(look, Aspect(), s);
            }
            else look = new[] { "recommended", "maximum", "original" }.FirstOrDefault(k => Settings.Preset(k, Aspect(), s).Same(s)) ?? "own";
            ShowSetup();
            Run(AskCard);
            if (dir == null) Run(SearchDisks);
        }

        void CloseSetup()
        {
            guided = false;
            if (Program.CaptureDir == null) Prefs.SaveSetup(true);
            Flush();
            Build();
        }

        async Task AskCard()
        {
            if (Driver != null) return;
            await AskDriver();
            if (guided && question >= Question.Extras) ShowSetup();
        }

        Dxvk.Build CardBuild { get { return Driver == null ? null : Dxvk.For(Driver.Version); } }
        bool WillGetDxvk { get { return !noDxvk && dxvk == Dxvk.State.None && CardBuild != null; } }

        // ================ frame ================

        void ShowSetup()
        {
            if (setupLayer != null) shell.Children.Remove(setupLayer);
            // what is underneath is out of reach, of the keyboard and of screen readers too
            foreach (UIElement e in new[] { shell.Children[0], nav, updateHost, scroller, toastHost, (UIElement)((FrameworkElement)statusHost.Parent).Parent }) e.Visibility = Visibility.Collapsed;
            if (padTimer != null) padTimer.Stop();

            string title, text;
            FrameworkElement body = SetupBody(out title, out text);
            TextBlock head = Ui.Text(title, "Title");
            head.TextWrapping = TextWrapping.Wrap;
            StackPanel column = Ui.Stack(question == Question.Done ? null : Progress(), Ui.Space(head, 0, 12, 0, 4), Ui.Space(Ui.Text(text, "Body", "Ink2"), 0, 0, 0, 20), body);
            column.MaxWidth = 760;
            column.Margin = new Thickness(32, 20, 32, 24);

            Button next, back = null, skip = null;
            if (question == Question.Done)
            {
                next = Ui.Button(T.L("Gioca", "Play"), () => { CloseSetup(); Run(Play); }, "AccentButton", "\uE768");
                back = Ui.Button(T.L("Vai alle opzioni", "Go to the options"), CloseSetup);
            }
            else
            {
                bool ready = dir != null && features >= 0;
                next = question == Question.Install
                    ? Ui.Button(working ? T.L("Un momento…", "One moment…") : T.L("Installa", "Install"), () => Run(SetupInstall), "AccentButton", "\uE896")
                    : Ui.Button(T.L("Avanti", "Next"), () => Go(1), "AccentButton");
                next.IsEnabled = !working && (ready || question != Question.Game && question != Question.Install);
                if (question != Question.Game) back = Ui.Button(T.L("Indietro", "Back"), () => Go(-1));
                skip = Ui.Link(T.L("Salta, faccio da solo", "Skip, I'll do it myself"), CloseSetup);
                skip.IsEnabled = !working;
                if (back != null) back.IsEnabled = !working;
            }
            next.MinWidth = 172;
            next.Height = 44;
            next.FontSize = 16;
            next.IsDefault = true;
            if (back != null) { back.Height = 44; back.MinWidth = 120; }
            var foot = new Border
            {
                BorderBrush = Ui.Brush("CardLine"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(32, 14, 32, 14),
                Child = Ui.Sides(back == null ? (FrameworkElement)new Border() : Ui.Line(back), skip == null ? (FrameworkElement)next : Ui.Line(skip, Ui.Space(next, 8, 0)), 24),
            };

            setupLayer = new Grid { Background = Ui.Brush("Back") };
            setupLayer.RowDefinitions.Add(new RowDefinition());
            setupLayer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            setupLayer.Children.Add(new ScrollViewer { Style = Ui.Style("PageScroller"), Content = column });
            Grid.SetRow(foot, 1);
            setupLayer.Children.Add(foot);
            KeyboardNavigation.SetTabNavigation(setupLayer, KeyboardNavigationMode.Cycle);
            AutomationProperties.SetName(setupLayer, title);
            Grid.SetColumnSpan(setupLayer, 2);
            Put(setupLayer, 0, 1, 3);
            if (dialogs == 0) Dispatcher.BeginInvoke((Action)(() => { if (next.IsEnabled) next.Focus(); }), DispatcherPriority.Input);
        }

        void Go(int by)
        {
            question += by;
            ShowSetup();
        }

        // Where we are, in words and as a line that fills up.
        FrameworkElement Progress()
        {
            int at = (int)question;
            var bars = new FrameworkElement[Questions];
            for (int i = 0; i < Questions; i++) bars[i] = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Ui.Brush(i <= at ? "AccentFill" : "Field") };
            return Ui.Stack(Ui.Space(Ui.Text(string.Format(T.L("Passo {0} di {1}", "Step {0} of {1}"), at + 1, Questions), "Caption"), 0, 0, 0, 8), Ui.Columns(6, bars));
        }

        // ================ questions ================

        FrameworkElement SetupBody(out string title, out string text)
        {
            switch (question)
            {
                case Question.Screen:
                    title = T.L("Come vuoi vederlo?", "How do you want to see it?");
                    text = T.L("Se non sai cosa scegliere vai avanti: va già bene così.", "If you are not sure, press Next: it is fine as it is.");
                    return ScreenQuestion();
                case Question.Look:
                    title = T.L("Che aspetto deve avere?", "How should it look?");
                    text = T.L("Puoi cambiare idea quando vuoi, anche durante una gara.", "You can change your mind at any time, even during a race.");
                    return LookQuestion();
                case Question.Pad:
                    title = T.L("Con cosa giochi?", "What do you play with?");
                    text = T.L("Se usi un controller collegalo adesso: lo riconosco da solo.", "If you use a controller, connect it now: it is recognised by itself.");
                    return PadQuestion();
                case Question.Extras:
                    title = T.L("Vuoi qualcosa in più?", "Anything else?");
                    text = T.L("Tutto facoltativo, e si cambia quando vuoi.", "All optional, and easy to change later.");
                    return ExtrasQuestion();
                case Question.Install:
                    title = working ? T.L("Sto preparando il gioco…", "Getting the game ready…") : T.L("Tutto chiaro. Installo?", "All set. Install?");
                    text = T.L("I file originali del gioco non vengono modificati: puoi sempre tornare indietro con Info, Rimuovi Rewind.", "The game's own files are not modified: you can always go back with Info, Remove Rewind.");
                    return InstallQuestion();
                case Question.Done:
                    title = T.L("Fatto, il gioco è pronto!", "Done, the game is ready!");
                    text = T.L("Premi Gioca e buon divertimento. La prossima volta riapri questo programma e premi Gioca.", "Press Play and enjoy. Next time, open this program again and press Play.");
                    return DoneNotes();
                default:
                    title = T.L("Ciao! Prepariamo Colin McRae Rally 04", "Hi! Let's get Colin McRae Rally 04 ready");
                    text = T.L("Pochi passi facili, un minuto in tutto. La risposta consigliata è già scelta: puoi anche solo premere Avanti.", "A few easy steps, one minute in all. The recommended answer is already chosen: you can just press Next.");
                    return GameQuestion();
            }
        }

        // A large answer: picture, name, what it means.
        static RadioButton Answer(string group, string glyph, string name, string about, bool recommended, bool on, Action chosen)
        {
            TextBlock head = Ui.Text(name, "Body");
            head.FontWeight = FontWeights.SemiBold;
            head.FontSize = 16;
            TextBlock icon = Ui.Icon(glyph, "AccentInk", 24);
            icon.VerticalAlignment = VerticalAlignment.Center;
            icon.Margin = new Thickness(4, 0, 20, 0);
            StackPanel line = Ui.Line(head);
            if (recommended)
                line.Children.Add(new Border { Background = Ui.Brush("Field"), CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 1, 8, 2), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = Ui.Text(T.L("Consigliato", "Recommended"), "Caption", "Ok") });
            var d = new DockPanel { Margin = new Thickness(0, 4, 24, 4) };
            d.Children.Add(icon);
            d.Children.Add(Ui.Stack(line, Ui.Text(about, "Caption")));
            RadioButton r = Ui.Choice(group, d, on, chosen, name);
            AutomationProperties.SetHelpText(r, (recommended ? T.L("Consigliato. ", "Recommended. ") : "") + about);
            r.Margin = new Thickness(0, 0, 0, 8);
            return r;
        }

        // ---- the game ----

        FrameworkElement GameQuestion()
        {
            Button choose = Ui.Button(dir == null ? T.L("Scegli la cartella…", "Choose the folder…") : T.L("È un'altra…", "It is another one…"), SetupBrowse);
            FrameworkElement state;
            if (dir == null && searching) state = Ui.Note("\uE721", "Ink2", T.L("Cerco il gioco sui tuoi dischi, un attimo…", "Looking for the game on your disks, one moment…"));
            else if (dir == null)
                state = Ui.Note("\uE7BA", "Warn", (wrongFolder != null ? T.L("Qui il gioco non c'è: ", "The game is not here: ") + wrongFolder + "\n" : T.L("Non ho trovato il gioco. ", "The game was not found. "))
                    + T.L("Se non l'hai ancora installato, fallo adesso. Poi indicami la sua cartella: è quella con il file cmr4.exe.", "If you have not installed it yet, do it now. Then show me its folder: the one with the file cmr4.exe."), choose);
            else if (features < 0)
                state = Ui.Note("\uEA39", "Bad", dir + "\n" + T.L("Il gioco c'è, ma il suo cmr4.exe è stato modificato e non lo riconosco: serve quello originale.", "The game is there, but its cmr4.exe was modified and is not recognised: the original one is needed."), choose);
            else state = Ui.Note("\uEC61", "Ok", T.L("Trovato! Il gioco è in ", "Found! The game is in ") + dir, choose);
            AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);
            return Ui.Stack(new Border { Height = 172, Child = new HeroArt(), Margin = new Thickness(0, 0, 0, 12) }, state);
        }

        void SetupBrowse()
        {
            string d = Native.PickFolder(this, T.L("Scegli la cartella che contiene cmr4.exe", "Choose the folder that contains cmr4.exe"), dir ?? wrongFolder);
            if (d == null) return;
            string game = GameFolder.Near(d);
            wrongFolder = game == null ? d : null;
            if (game != null) TakeFolder(game);
            ShowSetup();
        }

        // A folder found or chosen here. The answers given so far are kept, unless Rewind is already
        // in there with options of its own.
        void TakeFolder(string d)
        {
            Settings mine = s;
            dirty = false;
            SetFolder(d);
            fresh = !installed;
            if (fresh) { s = mine; Touch(); }
            else { before = s.Clone(); look = "own"; }
        }

        async Task SearchDisks()
        {
            if (searching || searched || Program.CaptureDir != null) return;
            searching = true;
            ShowSetup();
            string game = await Task.Run(() => GameFolder.FindOnDisks(TimeSpan.FromSeconds(20)));
            searching = false;
            searched = true;
            if (!guided) return;
            if (game != null && dir == null) TakeFolder(game);
            if (question == Question.Game) ShowSetup();
        }

        // ---- the screen ----

        FrameworkElement ScreenQuestion()
        {
            Action<string> mode = v => { s.Window = v; Touch(); };
            var sizes = new List<KeyValuePair<int, int>>(modes);
            if (s.Width <= 0) sizes.Insert(0, new KeyValuePair<int, int>(0, 0));
            else if (!sizes.Any(m => m.Key == s.Width && m.Value == s.Height)) sizes.Insert(0, new KeyValuePair<int, int>(s.Width, s.Height));
            string[] names = sizes.Select(m => m.Key == 0 ? T.L("Quella del gioco", "The game's own") : m.Key + " × " + m.Value + (m.Key == deskW && m.Value == deskH ? T.L(" (il tuo schermo)", " (your screen)") : "")).ToArray();
            return Ui.Stack(
                Answer("setup-window", "\uE7F4", T.L("Tutto schermo, comodo", "Full screen, the handy way"), T.L("Occupa tutto lo schermo, e con Alt+Tab passi subito ad altri programmi.", "Fills the screen, and Alt+Tab takes you to other programs at once."), true, s.Window == "borderless", () => mode("borderless")),
                Answer("setup-window", "\uE740", T.L("Tutto schermo, classico", "Full screen, the classic way"), T.L("Come una volta: lo schermo è solo del gioco.", "As it used to be: the screen belongs to the game alone."), false, s.Window == "fullscreen", () => mode("fullscreen")),
                Answer("setup-window", "\uE737", T.L("In una finestra", "In a window"), T.L("Accanto agli altri programmi. Scegli una risoluzione più piccola del tuo schermo.", "Next to your other programs. Choose a resolution smaller than your screen."), false, s.Window == "windowed", () => mode("windowed")),
                Ui.Space(Ui.Pick(T.L("Risoluzione", "Resolution"), T.L("Quella del tuo schermo è la più nitida", "Your screen's own is the sharpest"), names, sizes.FindIndex(m => m.Key == Math.Max(0, s.Width) && (m.Key == 0 || m.Value == s.Height)), i =>
                {
                    s.Width = sizes[i].Key;
                    s.Height = sizes[i].Value;
                    if (look != "own") TakeLook(look);
                    Touch();
                }, 260), 0, 4));
        }

        // ---- the look ----

        // What the other questions ask about stays as it was answered.
        void TakeLook(string k)
        {
            Settings now = s;
            look = k;
            s = k == "own" ? before.Clone() : Settings.Preset(k, Aspect(), s);
            s.Width = now.Width; s.Height = now.Height; s.Window = now.Window;
            s.XInput = now.XInput; s.StartPauses = now.StartPauses;
            s.UnlockAll = now.UnlockAll; s.Monitor = now.Monitor;
        }

        FrameworkElement LookQuestion()
        {
            var art = new ViewArt { Height = ActualHeight < 760 ? 130 : 190, Aspect = Aspect() };
            Action draw = () =>
            {
                art.Factor = Widening(art.Aspect, s.FovAspect);
                art.Wide = s.WidescreenHud; art.Speedo = s.HudSpeedo; art.Times = s.HudTime; art.Bar = s.HudBar; art.Notes = s.HudNotes;
                art.InvalidateVisual();
            };
            draw();
            Func<string, Action> take = k => () => { TakeLook(k); Touch(); draw(); };
            return Ui.Stack(Ui.Space(Ui.Card(art, 12), 0, 0, 0, 12),
                fresh ? null : Answer("setup-look", "\uE74E", T.L("Com'è adesso", "As it is now"), T.L("Le opzioni che hai già scelto restano come sono.", "The options you already chose stay as they are."), false, look == "own", take("own")),
                Answer("setup-look", "\uE735", T.L("Rimesso a nuovo", "Refreshed"), T.L("Visuale giusta per gli schermi di oggi, scritte non stirate, alberi ed erba visibili da più lontano.", "A view that suits today's screens, text that is not stretched, trees and grass visible from farther away."), true, look == "recommended", take("recommended")),
                Answer("setup-look", "\uE7B3", T.L("Rimesso a nuovo, vista larga", "Refreshed, wide view"), T.L("Come sopra, ma vedi più mondo possibile intorno all'auto.", "As above, but you see as much as possible around the car."), false, look == "maximum", take("maximum")),
                Answer("setup-look", "\uE81C", T.L("Come nel 2004", "As in 2004"), T.L("Il gioco originale, senza modifiche.", "The original game, with nothing changed."), false, look == "original", take("original")));
        }

        // ---- the controls ----

        FrameworkElement PadQuestion()
        {
            List<string> pads = Program.CaptureDir != null ? new List<string> { "Controller Xbox" } : Pads.Connected();
            padsNow = string.Join(", ", pads);
            if (Program.CaptureDir == null)
            {
                if (padTimer == null)
                {
                    padTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                    padTimer.Tick += (o, e) =>
                    {
                        if (!guided || question != Question.Pad) padTimer.Stop();
                        else if (string.Join(", ", Pads.Connected()) != padsNow) ShowSetup();
                    };
                }
                padTimer.Start();
            }
            Border state = pads.Count > 0 ? Ui.Note("\uEC61", "Ok", T.L("Collegato: ", "Connected: ") + padsNow)
                : Ui.Note("\uE946", "Ink2", T.L("Nessun controller collegato per ora. Puoi collegarlo anche dopo, prima di avviare il gioco.", "No controller connected yet. You can also connect it later, before starting the game."));
            AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);
            state.Margin = new Thickness(0, 0, 0, 12);
            Func<bool, Action> take = on => () => { s.XInput = s.StartPauses = on; Touch(); };
            return Ui.Stack(state,
                Answer("setup-pad", "\uE7FC", T.L("Controller Xbox o PlayStation 5", "Xbox or PlayStation 5 controller"), T.L("Sterzo con la levetta, gas e freno con i grilletti, vibrazione.", "Steer with the stick, throttle and brake on the triggers, vibration."), true, s.XInput, take(true)),
                Answer("setup-pad", "\uE765", T.L("Tastiera o volante", "Keyboard or wheel"), T.L("Rewind non tocca i comandi: li gestisce il gioco, come sempre.", "Rewind leaves the controls alone: the game handles them, as always."), false, !s.XInput, take(false)));
        }

        // ---- the extras ----

        FrameworkElement ExtrasQuestion()
        {
            string name = T.L("Grafica più nitida", "Sharper graphics");
            Func<string, Ui.Row> told = about => new Ui.Row(name, about, Ui.Icon(dxvk == Dxvk.State.Installed ? "\uEC61" : "\uE946", dxvk == Dxvk.State.Installed ? "Ok" : "Ink2"));
            Ui.Row graphics =
                dxvk == Dxvk.State.Installed ? told(T.L("DXVK è già installato", "DXVK is already installed")) :
                dxvk == Dxvk.State.Other ? told(T.L("Nella cartella del gioco c'è già un'altra mod grafica: la lascio com'è", "The game folder already has another graphics mod: it stays as it is")) :
                Driver == null ? told(T.L("Controllo la scheda video…", "Checking the graphics card…")) :
                CardBuild == null ? told(T.L("Questa scheda video, o il suo driver, non lo permette. Il gioco funziona lo stesso", "This graphics card, or its driver, does not allow it. The game works all the same")) :
                Ui.Toggle(name, T.L("Strade nitide anche in lontananza. Scarica DXVK (", "Roads stay sharp in the distance. Downloads DXVK (") + Size(CardBuild.Bytes) + T.L("), gratuito, dal sito ufficiale. Consigliato", "), free, from the official site. Recommended"), !noDxvk, v => noDxvk = !v);
            return Ui.Stack(graphics,
                Ui.Toggle(T.L("Tutte le auto e i rally subito disponibili", "All cars and rallies available at once"), T.L("Senza doverli sbloccare. I tuoi salvataggi non vengono toccati", "With nothing to unlock. Your saved games are not touched"), s.UnlockAll, v => { s.UnlockAll = v; Touch(); }),
                Ui.Toggle(T.L("Mostra gli FPS mentre giochi", "Show the FPS while you play"), T.L("Una riga in alto sullo schermo", "One line at the top of the screen"), s.Monitor != "off", v => { s.Monitor = v ? "compact" : "off"; Touch(); }));
        }

        // ---- the installation ----

        FrameworkElement InstallQuestion()
        {
            string[] windows = { T.L("tutto schermo, classico", "full screen, the classic way"), T.L("tutto schermo", "full screen"), T.L("in una finestra", "in a window") };
            string[] looks = { T.L("Com'è adesso", "As it is now"), T.L("Rimesso a nuovo", "Refreshed"), T.L("Rimesso a nuovo, vista larga", "Refreshed, wide view"), T.L("Come nel 2004", "As in 2004") };
            int w, h;
            ScreenSize(out w, out h);
            StackPanel list = Ui.Stack(
                Meaning(T.L("Gioco", "Game"), dir ?? T.L("Da scegliere: torna al primo passo", "Not chosen: go back to the first step")),
                Meaning(T.L("Schermo", "Screen"), w + " × " + h + ", " + windows[Math.Max(0, Array.IndexOf(WindowValues, s.Window))]),
                Meaning(T.L("Aspetto", "Look"), looks[Array.IndexOf(new[] { "own", "recommended", "maximum", "original" }, look)]),
                Meaning(T.L("Comandi", "Controls"), s.XInput ? "Controller" : T.L("Tastiera o volante", "Keyboard or wheel")),
                Meaning("DXVK", dxvk == Dxvk.State.Installed ? T.L("Già installato", "Already installed") : WillGetDxvk ? T.L("Da scaricare e installare", "To download and install") : "No"));
            if (!working) return Ui.Card(list);
            dxvkBar = new ProgressBar { Value = dxvkShare };
            return Ui.Stack(Ui.Card(list), Ui.Space(dxvkBar, 0, 16));
        }

        async Task SetupInstall()
        {
            if (working) return;
            await AskCard();
            bool withDxvk = WillGetDxvk;
            // a protected folder: the program opens again as administrator and goes on from here
            if (!GameFolder.GameRunning() && !GameFolder.Writable(dir))
            {
                if (await Ask(T.L("Serve il tuo permesso", "Your permission is needed"),
                    T.L("Il gioco è in una cartella protetta di Windows. Questo programma si riapre da solo e Windows ti chiede conferma: rispondi Sì, poi premi di nuovo Installa.", "The game is in a protected Windows folder. This program opens again by itself and Windows asks you to confirm: answer Yes, then press Install again."),
                    T.L("Continua", "Continue"), T.L("Annulla", "Cancel")) == 0) Elevate(" --setup " + (withDxvk ? "dxvk" : "plain"));
                return;
            }
            dxvkProblem = null;
            dxvkShare = 0;
            working = true;
            ShowSetup();
            try
            {
                if (!await Install()) return;
                if (withDxvk)
                {
                    try { await InstallDxvk(); }
                    catch (Exception e) when (Expected(e)) { dxvkProblem = e.Message; }
                }
                question = Question.Done;
                if (Program.CaptureDir == null) Prefs.SaveSetup(true);
            }
            finally
            {
                working = false;
                ShowSetup();
            }
        }

        FrameworkElement DoneNotes()
        {
            var notes = new StackPanel();
            if (dxvkProblem != null)
                notes.Children.Add(Ui.Space(Ui.Note("\uE7BA", "Warn", T.L("DXVK non è stato installato, ma il gioco funziona lo stesso. Puoi riprovare dalla pagina Download. ", "DXVK was not installed, but the game works all the same. You can try again from the Downloads page. ") + dxvkProblem), 0, 0, 0, 12));
            if (s.XInput)
                notes.Children.Add(Ui.Space(Ui.Card(Ui.Stack(Ui.Space(Ui.Text(T.L("Solo la prima volta: i comandi", "The first time only: the controls"), "Subtitle"), 0, 0, 0, 8),
                    Step("1", T.L("Accendi il controller, poi premi Gioca.", "Turn the controller on, then press Play.")),
                    Step("2", T.L("Nel gioco apri Opzioni → Controlli e scegli \"Xbox Controller 1\" o \"DualSense 1\".", "In the game open Options → Controls and pick \"Xbox Controller 1\" or \"DualSense 1\".")),
                    Step("3", T.L("Assegna lo sterzo alla levetta sinistra, il gas al grilletto destro e il freno al sinistro.", "Assign steering to the left stick, throttle to the right trigger and brake to the left one.")))), 0, 0, 0, 12));
            notes.Children.Add(Ui.Card(Ui.Stack(Ui.Space(Ui.Text(T.L("Da ricordare", "Good to know"), "Subtitle"), 0, 0, 0, 8),
                s.Overlay ? Meaning(T.L("Tasto ", "Key ") + s.OverlayKey, T.L("Apre il menu di Rewind mentre giochi: visuale, scritte, controller.", "Opens Rewind's menu while you play: view, HUD, controller.")) : null,
                s.MonitorKey.ToLowerInvariant() == "none" ? null : Meaning(T.L("Tasto ", "Key ") + s.MonitorKey, T.L("Mostra o nasconde gli FPS.", "Shows or hides the FPS.")),
                Meaning(T.L("Texture HD", "HD textures"), T.L("Se hai DiRT Rally 2.0 puoi rifare strade e alberi in alta definizione, dalla pagina Texture HD.", "If you own DiRT Rally 2.0 you can have roads and trees in high definition, from the HD textures page.")))));
            return notes;
        }

        // Every step as someone who starts from nothing sees it, for --capture.
        public void CaptureSetup(Action<string> picture)
        {
            Settings keep = s;
            s = s.Clone();
            OpenSetup();
            fresh = true;
            TakeLook("recommended");
            foreach (Question q in Enum.GetValues(typeof(Question)))
            {
                question = q;
                ShowSetup();
                Settle();
                picture((int)q + "-" + q.ToString().ToLowerInvariant());
            }
            guided = false;
            s = keep;
            Build();
            Settle();
        }
    }
}
