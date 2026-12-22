using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Rewind
{
    sealed partial class MainWindow
    {
        FrameworkElement BuildPage(string key)
        {
            switch (key)
            {
                case "display": return DisplayPage();
                case "view": return ViewPage();
                case "split": return SplitPage();
                case "perf": return PerformancePage();
                case "game": return GamePage();
                case "pad": return PadPage();
                case "hd": return HdPage();
                case "online": return OnlinePage();
                case "downloads": return DownloadsPage();
                case "about": return AboutPage();
                default: return HomePage();
            }
        }

        // One column, never wider than comfortable to read.
        static StackPanel Column(params UIElement[] items)
        {
            StackPanel p = Ui.Stack(items);
            p.MaxWidth = 1000;
            p.Margin = new Thickness(32, 12, 32, 32);
            return p;
        }

        static TextBlock Heading(string text) { return Ui.Space(Ui.Text(text, "Title"), 0, 0, 0, 8); }
        static TextBlock Intro(string text) { return Ui.Space(Ui.Text(text, "Body", "Ink2"), 0, 0, 0, 16); }
        static TextBlock Section(string text) { return Ui.Text(text, "Section"); }

        // ================ home ================

        FrameworkElement HomePage()
        {
            var hero = new Grid { Height = 208 };
            hero.Children.Add(new HeroArt());
            TextBlock name = Ui.Text("CMR04 Rewind", "Title");
            name.FontSize = 40;
            name.LineHeight = 48;
            StackPanel words = Ui.Stack(Ui.Line(new Logo(28) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 16, 0) }, name),
                Ui.Space(Ui.Text(T.L("Colin McRae Rally 04, a suo agio sui PC di oggi", "Colin McRae Rally 04, at home on today's PCs"), "Body"), 0, 6));
            words.VerticalAlignment = VerticalAlignment.Center;
            words.HorizontalAlignment = HorizontalAlignment.Stretch;
            words.MaxWidth = 1000;
            words.Margin = new Thickness(32, 0, 32, 0);
            hero.Children.Add(words);

            FrameworkElement setup = Ui.Columns(12,
                Tile(T.L("Cartella del gioco", "Game folder"), dir != null ? 2 : 0, dir ?? (picked == null ? T.L("Da scegliere", "Not chosen yet") : T.L("cmr4.exe non è in questa cartella", "cmr4.exe is not in this folder")),
                    Ui.Button(dir != null ? T.L("Cambia…", "Change…") : T.L("Scegli…", "Choose…"), Browse)),
                Tile("Rewind", dir == null ? 1 : installed ? 2 : 0,
                    !installed ? T.L("Non installato", "Not installed") : upToDate ? T.L("Installato, versione ", "Installed, version ") + Updates.Current : T.L("Installato, c'è la versione ", "Installed, can be updated to ") + Updates.Current,
                    !installed ? Ui.Button(T.L("Installa", "Install"), () => Run(InstallOnly)) : upToDate ? Ui.Button(T.L("Rimuovi…", "Remove…"), () => Run(Uninstall)) : Ui.Button(T.L("Aggiorna", "Update"), () => Run(InstallOnly))),
                Tile("DXVK", dir == null ? 1 : dxvk == Dxvk.State.Installed ? 2 : 1,
                    dxvk == Dxvk.State.Installed ? T.L("Installato", "Installed") + (dxvkVersion == null ? "" : T.L(", versione ", ", version ") + dxvkVersion)
                        : T.L("Facoltativo: filtro anisotropico e limite di FPS", "Optional: anisotropic filtering and frame rate limit"),
                    dxvk == Dxvk.State.Installed ? Ui.Button(T.L("Gestisci", "Manage"), () => Select("downloads")) : Ui.Button(T.L("Scarica e installa", "Download and install"), () => { Select("downloads"); Run(InstallDxvk); })));
            ((Tile_)((Grid)setup).Children[1]).Action.IsEnabled = ((Tile_)((Grid)setup).Children[2]).Action.IsEnabled = dir != null;

            StackPanel column = Column(Ui.Space(Ui.Sides(Ui.Space(Section(T.L("Preparazione", "Setup")), 1, 0), Ui.Link(T.L("Configurazione guidata", "Guided setup"), () => OpenSetup())), 0, 4, 0, 4), setup, Section(T.L("Preset", "Presets")), Presets(), Section(T.L("Profili", "Profiles")), Profiles());
            column.Margin = new Thickness(32, 0, 32, 32);
            return Ui.Stack(hero, column);
        }

        sealed class Tile_ : Border { public Button Action; }

        // state 0: to do, 1: optional, 2: done
        static FrameworkElement Tile(string title, int state, string text, Button action)
        {
            TextBlock about = Ui.Text(text, "Caption");
            about.TextTrimming = TextTrimming.CharacterEllipsis;
            about.MaxHeight = 32;
            about.ToolTip = text;
            action.HorizontalAlignment = HorizontalAlignment.Left;
            action.Margin = new Thickness(0, 12, 0, 0);
            TextBlock head = Ui.Text(title, "Body");
            head.FontWeight = FontWeights.SemiBold;
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(Ui.Stack(Ui.Space(Ui.Line(Ui.Space(Ui.Icon(state == 2 ? "\uEC61" : state == 0 ? "\uE7BA" : "\uE946", state == 2 ? "Ok" : state == 0 ? "Warn" : "Ink2"), 0, 0, 10), head), 0, 0, 0, 4), about));
            Grid.SetRow(action, 1);
            g.Children.Add(action);
            Border card = Ui.Card(null);
            return new Tile_ { Background = card.Background, BorderBrush = card.BorderBrush, BorderThickness = card.BorderThickness, CornerRadius = card.CornerRadius, Padding = card.Padding, Child = g, Action = action };
        }

        async Task InstallOnly()
        {
            if (await Install()) Toast(T.L("Rewind è installato", "Rewind is installed"));
        }

        FrameworkElement Presets()
        {
            string[] keys = { "original", "recommended", "maximum" };
            string[] names = { T.L("Originale", "Original"), T.L("Consigliato", "Recommended"), T.L("Massimo", "Maximum") };
            string[] about =
            {
                T.L("Il gioco com'era nel 2004, nessuna modifica attiva.", "The game as it was in 2004, nothing changed."),
                T.L("Visuale per gli schermi larghi, HUD in proporzione e oggetti visibili da più lontano.", "A view made for wide screens, HUD in proportion and objects visible from farther away."),
                T.L("Come Consigliato, con la visuale più ampia possibile.", "Like Recommended, with the widest possible view."),
            };
            double a = Aspect();
            int current = Array.FindIndex(keys, k => Settings.Preset(k, a, s).Same(s));
            var cards = new FrameworkElement[3];
            for (int i = 0; i < 3; i++)
            {
                int n = i;
                TextBlock head = Ui.Text(names[i], "Body");
                head.FontWeight = FontWeights.SemiBold;
                cards[i] = Ui.Choice("preset", Ui.Stack(Ui.Space(head, 0, 0, 24, 4), Ui.Text(about[i], "Caption")), i == current,
                    () => Apply(Settings.Preset(keys[n], Aspect(), s), n > 0 && aniso == 0 && dxvk == Dxvk.State.Installed ? 16 : aniso, T.L("Preset applicato: ", "Preset applied: ") + names[n]), names[i]);
            }
            return Ui.Columns(12, cards);
        }

        string profile;

        FrameworkElement Profiles()
        {
            List<string> all = Prefs.Profiles();
            if (!all.Contains(profile)) profile = null;
            Button delete = Ui.Button(T.L("Elimina", "Delete"), () => Run(DeleteProfile));
            delete.IsEnabled = profile != null;
            ComboBox list = Ui.Combo(new[] { all.Count == 0 ? T.L("Nessun profilo", "No profiles") : T.L("Scegli…", "Choose…") }.Concat(all).ToArray(), profile == null ? 0 : all.IndexOf(profile) + 1, i =>
            {
                profile = i == 0 ? null : all[i - 1];
                if (profile == null) { delete.IsEnabled = false; return; }
                Apply(Settings.Load(Prefs.ProfilePath(profile), Aspect()), aniso, T.L("Profilo applicato: ", "Profile applied: ") + profile);
            }, 200);
            list.IsEnabled = all.Count > 0;
            AutomationProperties.SetName(list, T.L("Profilo", "Profile"));
            return new Ui.Row(T.L("Le tue combinazioni", "Your own sets"), T.L("Salva tutte le opzioni con un nome, per esempio \"Da solo\" o \"Divano in tre\"", "Save every option under a name, for example \"Solo\" or \"Couch for three\""),
                Ui.Line(list, Ui.Space(Ui.Button(T.L("Salva…", "Save…"), () => Run(SaveProfile)), 8, 0, 8), delete));
        }

        async Task SaveProfile()
        {
            string name = await Prompt(T.L("Salva profilo", "Save profile"), T.L("Un nome già usato viene sostituito.", "A name already in use is replaced."), profile ?? "");
            if (string.IsNullOrEmpty(name)) return;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            Directory.CreateDirectory(Path.GetDirectoryName(Prefs.ProfilePath(name)));
            s.Save(Prefs.ProfilePath(name));
            profile = name;
            Rebuild();
            Toast(T.L("Profilo salvato: ", "Profile saved: ") + name);
        }

        async Task DeleteProfile()
        {
            if (await Ask(T.L("Eliminare il profilo?", "Delete the profile?"), "\"" + profile + "\"", T.L("Elimina", "Delete"), T.L("Annulla", "Cancel")) != 0) return;
            File.Delete(Prefs.ProfilePath(profile));
            profile = null;
            Rebuild();
        }

        // ================ display ================

        static readonly int[] AnisoValues = { 0, 2, 4, 8, 16 };
        static readonly string[] WindowValues = { "fullscreen", "borderless", "windowed" };

        FrameworkElement DisplayPage()
        {
            int gw, gh;
            GameFolder.GameResolution(out gw, out gh);
            if (s.Width > 0 && !modes.Any(m => m.Key == s.Width && m.Value == s.Height)) modes.Add(new KeyValuePair<int, int>(s.Width, s.Height));
            string[] sizes = new[] { T.L("Quella del gioco", "The game's own") + (gw > 0 ? string.Format(" ({0} × {1})", gw, gh) : "") }.Concat(modes.Select(m => m.Key + " × " + m.Value)).ToArray();

            int[] rates = new[] { 0, 30, 60, 75, 120, 144, 165, 240, deskHz, fps }.Distinct().OrderBy(v => v).ToArray();
            bool dx = dxvk == Dxvk.State.Installed;
            string need = T.L("Richiede DXVK", "Needs DXVK");
            Ui.Row filter = Ui.Pick(T.L("Filtro anisotropico", "Anisotropic filtering"), T.L("Strade e terreno nitidi anche in lontananza", "Roads and ground stay sharp in the distance"),
                AnisoValues.Select(v => v == 0 ? T.L("Spento", "Off") : v + "×").ToArray(), Math.Max(0, Array.IndexOf(AnisoValues, aniso)), i => { aniso = AnisoValues[i]; Touch(); });
            Ui.Row cap = Ui.Pick(T.L("Limite di FPS", "Frame rate limit"), T.L("Utile per tenere fresco e silenzioso il PC", "Useful to keep the PC cool and quiet"),
                rates.Select(v => v == 0 ? T.L("Nessuno", "None") : v + " FPS").ToArray(), Array.IndexOf(rates, fps), i => { fps = rates[i]; Touch(); });
            filter.Enable(dx, need);
            cap.Enable(dx, need);

            return Column(Heading(T.L("Schermo", "Display")),
                Ui.Pick(T.L("Risoluzione", "Resolution"), T.L("Rewind la imposta a ogni avvio, anche se il gioco la dimentica", "Rewind sets it at every start, even when the game forgets it"), sizes,
                    s.Width > 0 ? modes.FindIndex(m => m.Key == s.Width && m.Value == s.Height) + 1 : 0, i => { s.Width = i == 0 ? 0 : modes[i - 1].Key; s.Height = i == 0 ? 0 : modes[i - 1].Value; Touch(); }),
                Ui.Pick(T.L("Modalità", "Mode"), T.L("Senza bordi è comoda per passare ad altri programmi", "Borderless makes it easy to switch to other programs"),
                    new[] { T.L("Schermo intero", "Fullscreen"), T.L("Finestra senza bordi", "Borderless window"), T.L("In finestra", "Windowed") },
                    Math.Max(0, Array.IndexOf(WindowValues, s.Window)), i => { s.Window = WindowValues[i]; Touch(); }),
                Section(T.L("Distanza visiva", "Draw distance")),
                Ui.Slide(T.L("Erba", "Grass"), T.L("Nell'originale si ferma a 60 metri", "The original stops at 60 metres"), 60, 240, 10, s.Grass, v => v + " m", v => { s.Grass = (int)v; Touch(); }),
                Ui.Slide(T.L("Alberi e oggetti", "Trees and objects"), T.L("Quanto più lontano compaiono", "How much farther away they appear"), 1, 2, 0.1, s.Objects, Times, v => { s.Objects = v; Touch(); }),
                Ui.Slide(T.L("Modelli dettagliati", "Detailed models"), T.L("Quanto più lontano restano al massimo dettaglio", "How much farther away they keep full detail"), 1, 1.5, 0.05, s.Detail, Times, v => { s.Detail = v; Touch(); }),
                Section("DXVK"),
                dx ? null : Ui.Note("\uE946", "Ink2", T.L("Queste due opzioni funzionano con DXVK, che si scarica e si installa con un clic.", "These two options work with DXVK, one click to download and install."), Ui.Button(T.L("Vai a Download", "Go to Downloads"), () => Select("downloads"))),
                filter, cap);
        }

        static string Times(double v) { return v.ToString("0.0#", T.Culture) + "×"; }

        // ================ view and HUD ================

        static readonly double[] FovChoices = { 0, 16.0 / 9, 1.6, 4.0 / 3 };
        const double OriginalFov = 1.375;  // radians, horizontal

        // How much more the player sees than in the original, as a ratio of the view's width.
        static double Widening(double aspect, double keep) { return keep > 0 ? Math.Max(1, aspect / keep) : 1; }

        static double Degrees(double factor) { return 2 * Math.Atan(Math.Tan(OriginalFov / 2) * factor) * 180 / Math.PI; }

        FrameworkElement ViewPage()
        {
            int w, h;
            ScreenSize(out w, out h);
            double aspect = (double)w / h;
            var art = new ViewArt { Height = 264, Aspect = aspect };
            TextBlock result = Ui.Space(Ui.Text("", "Caption"), 0, 10);
            result.HorizontalAlignment = HorizontalAlignment.Center;

            List<double> choices = FovChoices.ToList();
            if (!choices.Any(c => Math.Abs(c - s.FovAspect) < 0.001)) choices.Add(s.FovAspect);
            var cards = choices.Select(c =>
            {
                string name = c == 0 ? T.L("Originale", "Original") : T.L("Come in ", "Like ") + (Settings.FormatAspect(c).Contains(":") ? Settings.FormatAspect(c) : c.ToString("0.00", T.Culture) + ":1");
                TextBlock head = Ui.Text(name, "Body");
                head.FontWeight = FontWeights.SemiBold;
                return (FrameworkElement)Ui.Choice("fov", Ui.Stack(Ui.Space(head, 0, 0, 20), Ui.Text(string.Format("{0:0}°", Degrees(Widening(aspect, c))), "Caption")), Math.Abs(c - s.FovAspect) < 0.001, () => { s.FovAspect = c; Touch(); }, name);
            }).ToArray();

            Ui.Row wide = Ui.Toggle(T.L("HUD in proporzione", "HUD in proportion"), T.L("Tachimetro e riquadri non vengono stirati sugli schermi larghi", "The speedometer and the boxes are not stretched on wide screens"), s.WidescreenHud, v => { s.WidescreenHud = v; Touch(); });
            Ui.Row text = Ui.Toggle(T.L("Testo in proporzione", "Text in proportion"), T.L("Spegnilo se usi i caratteri già ristretti di un altro widescreen fix", "Turn it off if you use the narrowed fonts of another widescreen fix"), s.NarrowText, v => { s.NarrowText = v; Touch(); });
            var pieces = new WrapPanel();
            pieces.Children.Add(Piece(T.L("Tachimetro", "Speedometer"), s.HudSpeedo, v => s.HudSpeedo = v));
            pieces.Children.Add(Piece(T.L("Tempi", "Times"), s.HudTime, v => s.HudTime = v));
            pieces.Children.Add(Piece(T.L("Barra del percorso", "Progress bar"), s.HudBar, v => s.HudBar = v));
            pieces.Children.Add(Piece(T.L("Note del copilota", "Pace notes"), s.HudNotes, v => s.HudNotes = v));

            changed = () =>
            {
                double f = Widening(aspect, s.FovAspect);
                art.Factor = f;
                art.Wide = s.WidescreenHud; art.Speedo = s.HudSpeedo; art.Times = s.HudTime; art.Bar = s.HudBar; art.Notes = s.HudNotes;
                art.InvalidateVisual();
                result.Text = f > 1.01
                    ? string.Format(T.Culture, T.L("{0} × {1}: vedi {2:0}° in orizzontale, {3:0}° nell'originale", "{0} × {1}: you see {2:0}° across, {3:0}° in the original"), w, h, Degrees(f), Degrees(1))
                    : string.Format(T.Culture, T.L("{0} × {1}: {2:0}° in orizzontale, come nell'originale", "{0} × {1}: {2:0}° across, as in the original"), w, h, Degrees(1));
                text.Enable(s.WidescreenHud);
            };
            changed();

            return Column(Heading(T.L("Visuale e HUD", "View and HUD")),
                Ui.Card(Ui.Stack(art, result)),
                Section(T.L("Campo visivo", "Field of view")),
                Ui.Space(Ui.Text(T.L("Quanto mondo si vede in altezza: il gioco originale lo taglia sugli schermi larghi.", "How much of the world you see from top to bottom: the original game crops it on wide screens."), "Caption"), 1, 0, 0, 8),
                Ui.Columns(8, cards),
                Section("HUD"), wide, text,
                new Ui.Row(T.L("Elementi in gara", "Shown in a race"), null, pieces),
                KeyRow(T.L("Tasto per nascondere l'HUD", "Key that hides the HUD"), T.L("Per foto e video, durante la gara", "For photos and videos, during a race"), true, s.HudKey, k => s.HudKey = k),
                Section(T.L("Telecamera esterna", "Chase camera")),
                Ui.Slide(T.L("Distanza", "Distance"), null, 0.6, 2, 0.1, s.ChaseDistance, Times, v => { s.ChaseDistance = v; Touch(); }),
                Ui.Slide(T.L("Altezza", "Height"), null, 0.5, 2.5, 0.1, s.ChaseHeight, Times, v => { s.ChaseHeight = v; Touch(); }),
                Section(T.L("Gradi in più per ogni visuale", "Extra degrees for each view")),
                Ui.Slide(T.L("Esterna", "Chase"), null, -20, 30, 1, s.FovChase, Plus, v => { s.FovChase = (int)v; Touch(); }),
                Ui.Slide(T.L("Abitacolo", "Cockpit"), null, -20, 30, 1, s.FovCockpit, Plus, v => { s.FovCockpit = (int)v; Touch(); }),
                Ui.Slide(T.L("Paraurti", "Bumper"), null, -20, 30, 1, s.FovBumper, Plus, v => { s.FovBumper = (int)v; Touch(); }));
        }

        static string Plus(double v) { return (v > 0 ? "+" : "") + v + "°"; }

        CheckBox Piece(string name, bool on, Action<bool> set)
        {
            var c = new CheckBox { Content = name, IsChecked = on, Margin = new Thickness(20, 4, 0, 4) };
            Ui.OnCheck(c, v => { set(v); Touch(); });
            return c;
        }

        // ================ split screen ================

        FrameworkElement SplitPage()
        {
            RadioButton three = null;
            TextBlock why = Ui.Space(Ui.Text("", "Caption"), 1, 8);
            FrameworkElement two = Ui.Columns(12,
                Split("two", 2, 0, T.L("Sopra e sotto", "Top and bottom"), T.L("Come nell'originale", "As in the original"), !s.SplitVertical, () => s.SplitVertical = false),
                Split("two", 2, 1, T.L("Affiancati", "Side by side"), T.L("Consigliato da 21:9 in su", "Recommended from 21:9 up"), s.SplitVertical, () => s.SplitVertical = true));
            FrameworkElement trio = Ui.Columns(12,
                Split("three", 3, 2, T.L("Quattro riquadri", "Four panes"), T.L("Come nell'originale, uno resta vuoto", "As in the original, one stays empty"), !s.SplitThree || !s.SplitVertical, () => s.SplitThree = false),
                three = Split("three", 3, 3, T.L("Tre colonne", "Three columns"), T.L("Tutto lo schermo, niente vuoti", "The whole screen, nothing empty"), s.SplitThree && s.SplitVertical, () => s.SplitThree = true));
            changed = () =>
            {
                bool columns = s.SplitVertical && s.SplitThree;
                three.IsEnabled = s.SplitVertical;
                why.Text = s.SplitVertical ? T.L("Ogni giocatore vede quasi quanto su uno schermo 4:3.", "Each player sees about as much as on a 4:3 screen.") : T.L("Le tre colonne richiedono i due giocatori affiancati.", "Three columns need the two players side by side.");
                // only shows what is in force: the wish for three columns is kept while they cannot be
                showing = true;
                (columns ? three : (RadioButton)((Grid)trio).Children[0]).IsChecked = true;
                showing = false;
            };
            changed();
            return Column(Heading(T.L("Schermo condiviso", "Split screen")),
                Ui.Space(Section(T.L("Due giocatori", "Two players")), 1, 8, 0, 8), two,
                Section(T.L("Tre giocatori", "Three players")), trio, why,
                Section(T.L("Copilota", "Co-driver")),
                Ui.Toggle(T.L("Frecce in alto a destra", "Arrows at the top right"), T.L("Lasciano libera la strada al centro di ogni riquadro", "They leave the road in the middle of each pane clear"), s.ArrowsTopRight, v => { s.ArrowsTopRight = v; Touch(); }));
        }

        bool showing;

        RadioButton Split(string group, int players, int style, string name, string about, bool on, Action set)
        {
            TextBlock head = Ui.Space(Ui.Text(name, "Body"), 0, 12);
            head.FontWeight = FontWeights.SemiBold;
            return Ui.Choice(group, Ui.Stack(new SplitArt(players, style), head, Ui.Text(about, "Caption")), on, () => { if (showing) return; set(); Touch(); }, name);
        }

        // ================ performance ================

        static readonly string[] MonitorValues = { "off", "compact", "full" };
        static readonly string[] PositionValues = { "auto", "topleft", "topright", "bottomleft", "bottomright" };

        FrameworkElement PerformancePage()
        {
            int w, h;
            ScreenSize(out w, out h);
            var art = new MonitorArt { Height = 300, Aspect = (double)w / h, Screen = w + " × " + h, Wide = s.WidescreenHud };
            TextBlock note = Ui.Space(Ui.Text("", "Caption"), 0, 10);
            note.HorizontalAlignment = HorizontalAlignment.Center;
            string[] names = { T.L("Spento", "Off"), T.L("Compatto", "Compact"), T.L("Completo", "Full") };
            string[] about =
            {
                T.L("Niente sullo schermo.", "Nothing on the screen."),
                T.L("Una riga sopra la barra del percorso.", "One line above the progress bar."),
                T.L("Un riquadro con il grafico grande, la memoria e la temperatura della scheda video.", "A panel with a large graph, and the memory and temperature of the graphics card."),
            };
            var cards = new FrameworkElement[3];
            for (int i = 0; i < 3; i++)
            {
                string value = MonitorValues[i];
                TextBlock head = Ui.Text(names[i], "Body");
                head.FontWeight = FontWeights.SemiBold;
                cards[i] = Ui.Choice("monitor", Ui.Stack(Ui.Space(head, 0, 0, 24, 4), Ui.Text(about[i], "Caption")), s.Monitor == value, () => { s.Monitor = value; Touch(); }, names[i]);
            }
            changed = () =>
            {
                art.Full = s.Monitor == "full";
                art.On = s.Monitor != "off";
                art.Place = s.MonitorPosition;
                art.InvalidateVisual();
                note.Text = art.On ? T.L("Qui è ingrandito: nel gioco occupa meno spazio", "Enlarged here: it takes less room in the game") :
                    s.MonitorKey == "NONE" || s.MonitorKey == "none" ? T.L("Il misuratore è spento", "The monitor is off") : T.L("Spento all'avvio: nel gioco si accende con ", "Off at the start: in the game, turn it on with ") + s.MonitorKey;
            };
            changed();
            return Column(Heading(T.L("Prestazioni", "Performance")),
                Intro(T.L("Un misuratore davanti al gioco: fluidità, carico del PC e memoria, aggiornati mentre corri.", "A monitor over the game: smoothness, load of the PC and memory, live while you race.")),
                Ui.Card(Ui.Stack(art, note)),
                Section(T.L("Misuratore", "Monitor")), Ui.Columns(12, cards),
                Section(T.L("Durante il gioco", "In the game")),
                KeyRow(T.L("Tasto", "Key"), T.L("Passa da spento a compatto a completo", "Goes from off to compact to full"), true, s.MonitorKey, k => s.MonitorKey = k),
                Ui.Pick(T.L("Posizione", "Position"), T.L("Automatica sta alla larga da tempi, note e tachimetro", "Automatic keeps clear of times, pace notes and speedometer"),
                    new[] { T.L("Automatica", "Automatic"), T.L("In alto a sinistra", "Top left"), T.L("In alto a destra", "Top right"), T.L("In basso a sinistra", "Bottom left"), T.L("In basso a destra", "Bottom right") },
                    Array.IndexOf(PositionValues, s.MonitorPosition), i => { s.MonitorPosition = PositionValues[i]; Touch(); }),
                Section(T.L("Come si legge", "How to read it")),
                Ui.Card(Ui.Stack(
                    Meaning("Frame time", T.L("Quanto dura ogni fotogramma: a 60 FPS sono 16,7 ms. Una linea piatta è un gioco fluido, ogni picco è uno scatto. Con un limite di FPS è normale che sia un po' frastagliata.", "How long each frame takes: 16.7 ms at 60 FPS. A flat line is a smooth game, every spike is a stutter. With a frame rate limit it is normally a little jagged.")),
                    Meaning("1% low", T.L("Gli FPS nei momenti peggiori: negli ultimi 30 secondi, 99 fotogrammi su 100 sono stati più veloci di così. Più è vicino agli FPS, meglio è.", "The FPS in the worst moments: over the last 30 seconds, 99 frames out of 100 were faster than this. The closer to the FPS, the better.")),
                    Meaning("CPU", T.L("L'uso di tutto il processore e del core più carico. Il gioco ne usa soprattutto uno: se è lui a essere pieno, la scheda video aspetta.", "The use of the whole processor and of its busiest core. The game mostly uses one: when that one is full, the graphics card waits.")),
                    Meaning("GPU, VRAM", T.L("Il lavoro e la memoria della scheda video. Vicino al 100% è lei a decidere gli FPS.", "The work and the memory of the graphics card. Near 100%, it is what sets the FPS.")))));
        }

        static FrameworkElement Meaning(string word, string text)
        {
            var d = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            TextBlock n = Ui.Text(word, "Body");
            n.FontWeight = FontWeights.SemiBold;
            n.Width = 112;
            d.Children.Add(n);
            d.Children.Add(Ui.Text(text, "Body", "Ink2"));
            return d;
        }

        // Chooses a key among those the other shortcuts of Rewind do not use.
        Ui.Row KeyRow(string title, string about, bool none, string key, Action<string> set)
        {
            string[] taken = { s.HudKey, s.OverlayKey, s.MonitorKey };
            string[] keys = Enumerable.Range(none ? 0 : 1, none ? 13 : 12).Select(k => k == 0 ? "none" : "F" + k).Where(k => k == key || !taken.Contains(k)).ToArray();
            return Ui.Pick(title, about, keys.Select(k => k == "none" ? T.L("Nessuno", "None") : k).ToArray(), Math.Max(0, Array.IndexOf(keys, key)), i => { set(keys[i]); Touch(); }, 120);
        }

        // ================ game ================

        static readonly string[] QrValues = { "original", "random", "4wd", "2wd", "groupb", "bonus" };

        FrameworkElement GamePage()
        {
            Ui.Row key = KeyRow(T.L("Tasto del menu", "Menu key"), T.L("Sul controller: Back + Start", "On a controller: Back + Start"), false, s.OverlayKey, k => s.OverlayKey = k);
            changed = () => key.Enable(s.Overlay);
            changed();
            return Column(Heading(T.L("Gioco", "Game")),
                Ui.Toggle(T.L("Tutto sbloccato", "Everything unlocked"), T.L("Auto, rally e prove. Il salvataggio non viene toccato", "Cars, rallies and stages. The save game is not touched"), s.UnlockAll, v => { s.UnlockAll = v; Touch(); }),
                Ui.Pick(T.L("Auto nella Partita rapida", "Cars in Quick Race"), T.L("L'originale usa sempre le 4WD", "The original always uses 4WD cars"),
                    new[] { T.L("Sempre 4WD (originale)", "Always 4WD (original)"), T.L("Classe a caso ogni gara", "Random class every race"), "4WD", "2WD", T.L("Gruppo B", "Group B"), "Bonus" },
                    Math.Max(0, Array.IndexOf(QrValues, s.QuickRaceClass)), i => { s.QuickRaceClass = QrValues[i]; Touch(); }),
                Ui.Toggle(T.L("Salta l'introduzione", "Skip the intro"), T.L("Niente video e schermate legali: si parte dal titolo", "No videos or legal screens: it starts at the title"), s.SkipIntros, v => { s.SkipIntros = v; Touch(); }),
                Ui.Toggle(T.L("Alt+F4 chiude il gioco", "Alt+F4 quits the game"), T.L("Vale anche per la X della finestra", "The window's close button too"), s.AltF4, v => { s.AltF4 = v; Touch(); }),
                Ui.Toggle(T.L("Posizione corretta all'arrivo", "Right position at the finish"), T.L("In schermo condiviso ogni giocatore vede la sua", "In split screen every player sees their own"), s.FinishBoxFix, v => { s.FinishBoxFix = v; Touch(); }),
                Section(T.L("Menu in gioco", "In-game menu")),
                Ui.Toggle(T.L("Menu di Rewind durante la gara", "Rewind's menu during a race"), T.L("Cambia visuale, HUD, distanze e controller senza riavviare", "Change view, HUD, distances and controller without a restart"), s.Overlay, v => { s.Overlay = v; Touch(); }),
                key);
        }

        // ================ controller ================

        FrameworkElement PadPage()
        {
            var art = new CurveArt { Width = 200, Height = 200 };
            Ui.Row dead = Ui.Slide(T.L("Zona morta", "Deadzone"), T.L("Aumentala se l'auto sterza da sola", "Raise it if the car steers by itself"), 0, 30, 1, Math.Min(30, s.Deadzone), v => v + "%", v => { s.Deadzone = (int)v; Touch(); }, true);
            Ui.Row curve = Ui.Slide(T.L("Curva", "Curve"), T.L("Più alta, più precisione vicino al centro", "Higher gives finer control near the centre"), 1, 3, 0.1, s.SteeringCurve, v => v.ToString("0.0", T.Culture), v => { s.SteeringCurve = v; Touch(); }, true);
            Ui.Row rumble = Ui.Slide(T.L("Vibrazione", "Vibration"), null, 0, 100, 5, s.Vibration, v => v == 0 ? T.L("Spenta", "Off") : v + "%", v => { s.Vibration = (int)v; Touch(); });
            Ui.Row pause = Ui.Toggle(T.L("Start mette in pausa", "Start pauses the game"), null, s.StartPauses, v => { s.StartPauses = v; Touch(); });
            changed = () =>
            {
                foreach (Ui.Row r in new[] { dead, curve, rumble, pause }) r.Enable(s.XInput);
                art.Opacity = s.XInput ? 1 : 0.4;
                art.Curve = s.SteeringCurve;
                art.Deadzone = s.Deadzone / 100.0;
                art.InvalidateVisual();
            };
            changed();
            dead.Margin = new Thickness(0, 0, 0, 4);
            StackPanel graph = Ui.Stack(art, Ui.Space(Ui.Text(T.L("Stick → ruote", "Stick → wheels"), "Caption"), 0, 8));
            ((TextBlock)graph.Children[1]).HorizontalAlignment = HorizontalAlignment.Center;
            Grid steering = Ui.Sides(Ui.Stack(dead, curve), Ui.Card(graph, 12), 8);
            ((FrameworkElement)steering.Children[0]).VerticalAlignment = VerticalAlignment.Top;
            foreach (Ui.Row r in new[] { dead, curve }) r.MinHeight = 123;
            curve.Margin = new Thickness(0);

            return Column(Heading("Controller"),
                Ui.Toggle(T.L("Xbox e DualSense", "Xbox and DualSense"), T.L("Grilletti separati, sterzo analogico e vibrazione. Accendi il controller prima del gioco", "Separate triggers, analog steering and vibration. Turn the controller on before the game"), s.XInput, v => { s.XInput = v; Touch(); }),
                Section(T.L("Sterzo", "Steering")), steering,
                Section(T.L("Altro", "More")), rumble, pause,
                Section(T.L("La prima volta, nel gioco", "The first time, in the game")),
                Ui.Card(Ui.Stack(
                    Step("1", T.L("Apri Opzioni → Controlli e scegli \"Xbox Controller 1\" o \"DualSense 1\".", "Open Options → Controls and pick \"Xbox Controller 1\" or \"DualSense 1\".")),
                    Step("2", T.L("Assegna lo sterzo allo stick sinistro, l'acceleratore al grilletto destro e il freno al sinistro.", "Assign steering to the left stick, accelerate to the right trigger and brake to the left one.")),
                    Step("3", T.L("Chiudi i programmi che trasformano il controller in tastiera, come JoyToKey o Steam Input.", "Close programs that turn the controller into a keyboard, such as JoyToKey or Steam Input.")))));
        }

        static FrameworkElement Step(string number, string text)
        {
            var d = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            TextBlock n = Ui.Text(number, "Body", "AccentInk");
            n.FontWeight = FontWeights.SemiBold;
            n.Width = 24;
            d.Children.Add(n);
            d.Children.Add(Ui.Text(text, "Body"));
            return d;
        }

        // ================ info ================

        FrameworkElement AboutPage()
        {
            TextBlock name = Ui.Text("CMR04 Rewind " + Updates.Current, "Subtitle");
            var links = new WrapPanel { Margin = new Thickness(-10, 12, 0, 0) };
            links.Children.Add(Ui.Link(T.L("Progetto su GitHub", "Project on GitHub"), () => Open(Updates.ProjectPage)));
            links.Children.Add(Ui.Link(T.L("Novità delle versioni", "Release notes"), () => Open(Updates.ProjectPage + "/releases")));
            links.Children.Add(Ui.Link(T.L("Segnala un problema", "Report a problem"), () => Open(Updates.ProjectPage + "/issues")));

            string[] state = { T.L("Scegli prima la cartella del gioco", "Choose the game folder first"), T.L("Eseguibile non riconosciuto", "Executable not recognised"),
                T.L("Alcune funzioni non sono disponibili", "Some features are not available"), T.L("La tua copia del gioco è compatibile", "Your copy of the game is compatible") };
            if (dir != null) Scan();
            Button remove = Ui.Button(T.L("Rimuovi…", "Remove…"), () => Run(Uninstall)), folder = Ui.Button(T.L("Apri", "Open"), () => Open(dir));
            remove.IsEnabled = installed;
            folder.IsEnabled = dir != null;

            return Column(Heading("Info"),
                Ui.Card(Ui.Stack(Ui.Line(new Logo(18) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 12, 0) }, name),
                    Ui.Space(Ui.Text(T.L("Progetto amatoriale open source con licenza MIT, non affiliato a Codemasters o Electronic Arts. Serve la tua copia del gioco: qui dentro non c'è nessun suo file. Grazie ad AuToMaNiAk005 per il primo Widescreen Fix di CMR04 e agli autori di DXVK.",
                        "An open-source fan project under the MIT license, not affiliated with Codemasters or Electronic Arts. It needs your own copy of the game: none of its files are in here. Thanks to AuToMaNiAk005 for the first CMR04 Widescreen Fix and to the authors of DXVK."), "Body", "Ink2"), 0, 12), links)),
                Section(T.L("Launcher", "Launcher")),
                Ui.Toggle(T.L("Avvisa delle nuove versioni", "Tell me about new versions"), T.L("Controlla su GitHub all'apertura. Si scarica e si installa solo quando lo dici tu", "Looks on GitHub when it opens. Downloads and installs only when you say so"), Prefs.CheckUpdates(), Prefs.SaveCheckUpdates),
                new Ui.Row(T.L("Aggiornamenti", "Updates"), T.L("Hai la versione ", "You have version ") + Updates.Current, Ui.Button(T.L("Controlla ora", "Check now"), () => Run(CheckNow))),
                new Ui.Row(T.L("Cartella del gioco", "Game folder"), dir ?? state[0], folder),
                new Ui.Row(T.L("Configurazione guidata", "Guided setup"), T.L("Le domande del primo avvio, da capo", "The questions of the first start, again"), Ui.Button(T.L("Apri", "Open"), () => OpenSetup())),
                new Ui.Row(T.L("Rimuovi Rewind", "Remove Rewind"), T.L("Il gioco torna originale", "The game goes back to original"), remove),
                Section(T.L("Diagnostica", "Diagnostics")),
                Ui.Disclosure(T.L("Controllo di compatibilità", "Compatibility check"), state[dir == null ? 0 : features < 0 ? 1 : partial ? 2 : 3], () => new TextBox { Style = Ui.Style("LogBox"), Text = report }),
                Ui.Disclosure(T.L("Ultimo avvio del gioco", "Last start of the game"), T.L("Che cosa ha fatto Rewind, riga per riga", "What Rewind did, line by line"), () => new TextBox { Style = Ui.Style("LogBox"), Text = LastLog() }));
        }

        string LastLog()
        {
            string log = dir == null ? null : Path.Combine(dir, GameFolder.LogName);
            if (log == null || !File.Exists(log)) return T.L("Il gioco non è ancora stato avviato con Rewind.", "The game has not been started with Rewind yet.");
            using (var r = new StreamReader(new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) return r.ReadToEnd();
        }
    }
}
