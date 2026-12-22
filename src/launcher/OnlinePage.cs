using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Rewind
{
    // Lobbies with a code, and the public matches of the community.
    sealed partial class MainWindow
    {
        string player = Prefs.Player(), hostPassword = "", joinCode = "", joinPassword = "";
        List<Online.Match_> matches;    // null: not asked yet
        Task matchesWork;
        string matchesError;
        Online.State lobby = new Online.State();
        string copied;                  // the code already on the clipboard
        DispatcherTimer lobbyTimer;     // while the game runs

        FrameworkElement OnlinePage()
        {
            if (Program.CaptureDir != null) Samples();
            else if (matches == null && matchesError == null) Run(FindMatches);

            var name = Field(player, Online.NameLength, T.L("Il tuo nome", "Your name"), t => { player = t; Prefs.SavePlayer(t); });
            name.Width = 240;
            var password = Field(hostPassword, Online.PasswordLength, T.L("Password della lobby da creare", "Password of the lobby to create"), t => hostPassword = t);
            var code = Field(joinCode, 12, T.L("Codice", "Code"), t => joinCode = t);
            code.CharacterCasing = CharacterCasing.Upper;
            var joinWith = Field(joinPassword, Online.PasswordLength, T.L("Password della lobby in cui entrare", "Password of the lobby to enter"), t => joinPassword = t);

            string optional = T.L("Password (facoltativa)", "Password (optional)");
            Grid cards = Ui.Columns(12,
                Panel("\uE710", T.L("Crea una lobby", "Create a lobby"), T.L("Il gioco si apre già in attesa dei giocatori, fino a 8. Il codice compare sullo schermo e finisce negli appunti, pronto da mandare agli amici.", "The game opens ready for the players, up to 8. The code shows on the screen and goes to the clipboard, ready to send to your friends."),
                    Ui.Button(T.L("Crea lobby", "Create lobby"), () => Run(HostLobby), "AccentButton"), Labelled(optional, password)),
                Panel("\uE8D7", T.L("Entra con un codice", "Enter with a code"), T.L("Scrivi il codice che ti ha mandato chi ospita. Va bene anche nel gioco, in \"Server fisso\" al posto dell'indirizzo.", "Type the code sent by the host. It also works in the game, in \"Fixed server\" in place of the address."),
                    Ui.Button(T.L("Entra", "Enter"), () => Run(JoinLobby)), Labelled(T.L("Codice", "Code"), code), Labelled(T.L("Password, se c'è", "Password, if any"), joinWith)));

            StackPanel column = Column(Heading("Online"),
                Intro(T.L("Gioca con gli amici via Internet senza toccare il router.", "Play with your friends over the Internet without touching the router.")),
                LobbyCard(), new Ui.Row(T.L("Il tuo nome", "Your name"), T.L("Come ti vedono gli altri: lettere, cifre, spazi e punti", "How the others see you: letters, digits, spaces and full stops"), name),
                Ui.Space(cards, 0, 8, 0, 8),
                Ui.Note("\uE946", "Ink2", T.L("Quando possibile i PC si collegano direttamente: gli altri giocatori della lobby possono vedere il tuo indirizzo IP. Dai il codice solo a chi conosci.", "When possible the PCs link directly: the other players of the lobby can see your IP address. Give the code only to people you know.")),
                Ui.Sides(Section(T.L("Partite pubbliche", "Public matches")), Ui.Space(Ui.Button(T.L("Aggiorna elenco", "Refresh list"), () => Run(FindMatches), "QuietButton", "\uE72C"), 0, 16)),
                Ui.Space(Ui.Text(T.L("Dal server della comunità cmr04.com, che non fa parte di Rewind.", "From the community server cmr04.com, which is not part of Rewind."), "Caption"), 0, 0, 0, 12));
            foreach (UIElement e in MatchRows()) column.Children.Add(e);
            column.Children.Add(Ui.Space(Ui.Toggle(T.L("Anche nel menu Internet del gioco", "Also in the game's Internet menu"), T.L("L'elenco dei server del gioco, chiuso nel 2014, usa quello di cmr04.com", "The game's list of servers, closed in 2014, uses the one of cmr04.com"), s.Community, on => { s.Community = on; Touch(); }), 0, 8));
            return column;
        }

        static TextBox Field(string value, int length, string name, Action<string> set)
        {
            var t = new TextBox { Text = value, MaxLength = length };
            AutomationProperties.SetName(t, name);
            t.TextChanged += (o, e) => set(t.Text);
            return t;
        }

        static StackPanel Labelled(string label, TextBox field) { return Ui.Space(Ui.Stack(Ui.Space(Ui.Text(label, "Caption"), 0, 0, 0, 4), field), 0, 12); }

        static Border Panel(string glyph, string title, string about, Button action, params UIElement[] fields)
        {
            TextBlock head = Ui.Text(title, "Subtitle");
            var top = new StackPanel { Children = { Ui.Line(Ui.Space(Ui.Icon(glyph, "Ink2", 18), 0, 4, 12), head), Ui.Space(Ui.Text(about, "Caption"), 0, 6) } };
            foreach (UIElement f in fields) top.Children.Add(f);
            action.HorizontalAlignment = HorizontalAlignment.Stretch;
            action.Margin = new Thickness(0, 16, 0, 0);
            var all = new DockPanel();
            DockPanel.SetDock(action, Dock.Bottom);
            all.Children.Add(action);
            all.Children.Add(top);
            return Ui.Card(all);
        }

        // The lobby of the game that is running.
        FrameworkElement LobbyCard()
        {
            if (lobby.Phase == "off") return new Border();
            if (lobby.Phase != "open" || lobby.Code == null)
            {
                bool failed = lobby.Phase == "failed";
                return Ui.Space(Ui.Note(failed ? "\uE7BA" : "\uE895", failed ? "Warn" : "Ink2", failed ? LobbyError(lobby.Error) : T.L("Mi collego alla lobby…", "Linking to the lobby…")), 0, 0, 0, 8);
            }
            TextBlock code = Ui.Text(lobby.Code, "Title");
            code.FontFamily = new FontFamily("Consolas");
            code.FontSize = 40;
            code.LineHeight = 48;
            string who = lobby.Players == 1 ? T.L("Lobby aperta: in attesa degli altri giocatori", "Lobby open: waiting for the other players") : T.L("Lobby aperta, giocatori collegati: ", "Lobby open, players linked: ") + lobby.Players;
            Border card = Ui.Card(Ui.Sides(Ui.Stack(Ui.Text(who, "Caption"), code), Ui.Button(T.L("Copia", "Copy"), () => { if (Copy(lobby.Code)) Toast(T.L("Codice copiato", "Code copied")); }, null, "\uE8C8")));
            AutomationProperties.SetName(card, who + ", " + lobby.Code);
            return Ui.Space(card, 0, 0, 0, 8);
        }

        static string LobbyError(string error)
        {
            switch (error)
            {
                case "notfound": return T.L("Nessuna lobby aperta con questo codice.", "No open lobby has this code.");
                case "full": return T.L("La lobby è piena.", "The lobby is full.");
                case "busy": return T.L("Il servizio delle lobby è al limite. Riprova più tardi.", "The lobby service has reached its limit. Try again later.");
                default: return T.L("Il servizio delle lobby non risponde. Controlla la connessione.", "The lobby service does not answer. Check your connection.");
            }
        }

        IEnumerable<UIElement> MatchRows()
        {
            if (matchesError != null) return new[] { Ui.Note("\uE7BA", "Warn", matchesError) };
            if (matches == null) return new[] { Ui.Note("\uE895", "Ink2", T.L("Cerco le partite…", "Looking for matches…")) };
            if (matches.Count == 0) return new[] { Ui.Note("\uE946", "Ink2", T.L("Nessuna partita aperta in questo momento.", "No open match right now.")) };
            return matches.Select(m =>
            {
                string about = m.Players + "/" + m.Most + T.L(" giocatori", " players") + (m.Mode == "openwaiting" ? T.L(", in attesa", ", waiting") : m.Mode == "" ? "" : T.L(", gara in corso", ", racing"))
                    + ", ping " + m.Ping + " ms" + (m.Password ? T.L(", con password", ", with a password") : "");
                Button enter = Ui.Button(T.L("Entra", "Enter"), () => Run(() => JoinMatch(m)));
                enter.IsEnabled = m.Players < m.Most;
                return (UIElement)new Ui.Row(m.Name, about, enter);
            });
        }

        async Task FindMatches()
        {
            if (matchesWork != null) return;
            matchesError = null;
            matches = null;
            try
            {
                Task<List<Online.Match_>> work = Task.Run(() => Online.Matches());
                matchesWork = work;
                if (scroller != null && scroller.Content != null && page == "online") Rebuild();
                matches = await work;
            }
            catch (Exception e) when (Expected(e) || e is AggregateException) { matchesError = T.L("L'elenco di cmr04.com non è raggiungibile. Le lobby con codice funzionano lo stesso.", "The list of cmr04.com cannot be reached. The lobbies with a code still work."); }
            finally { matchesWork = null; }
            if (page == "online") Rebuild();
        }

        string PlayerArguments(string password)
        {
            string name = Online.Clean(player, Online.NameLength), secret = Online.Clean(password, Online.PasswordLength);
            return " -NAME \"" + (name == "" ? "Player" : name) + "\"" + (secret == "" ? "" : " -PASSWORD \"" + secret + "\"");
        }

        // A password is the same for everybody only if nothing of it is dropped.
        async Task<bool> GoodPassword(string password)
        {
            if (password.Trim() == Online.Clean(password, Online.PasswordLength)) return true;
            await Tell(T.L("Password non valida", "Password not valid"), T.L("Il gioco accetta solo lettere senza accento, cifre, spazi e punti.", "The game only accepts letters without accents, digits, spaces and full stops."));
            return false;
        }

        async Task HostLobby()
        {
            if (!await GoodPassword(hostPassword)) return;
            string name = Online.Clean(player, Online.NameLength);
            s.Online = true;
            await StartGame("-HOST -HOSTNAME \"" + (name == "" ? "CMR04 Rewind" : name) + "\"" + PlayerArguments(hostPassword));
        }

        async Task JoinLobby()
        {
            string code = Online.Code(joinCode);
            if (code == null)
            {
                await Tell(T.L("Codice non valido", "Code not valid"), T.L("Il codice ha 6 caratteri, lettere e cifre, per esempio K7QM2P.", "The code has 6 characters, letters and digits, for example K7QM2P."));
                return;
            }
            if (!await GoodPassword(joinPassword)) return;
            Online.Lobby found = await Task.Run(() => Online.Look(s.Service, code));
            if (found != Online.Lobby.Open)
            {
                await Tell(T.L("Non puoi entrare", "You cannot enter"), LobbyError(found == Online.Lobby.Full ? "full" : "notfound"));
                return;
            }
            s.Online = true;
            await StartGame("-JOIN " + code + PlayerArguments(joinPassword));
        }

        async Task JoinMatch(Online.Match_ m)
        {
            string password = "";
            if (m.Password)
            {
                var field = Field("", Online.PasswordLength, "Password", t => password = t);
                if (await Dialog(m.Name, Ui.Stack(Ui.Space(Ui.Text(T.L("Questa partita ha una password.", "This match has a password."), "Body", "Ink2"), 0, 0, 0, 12), field), T.L("Entra", "Enter"), T.L("Annulla", "Cancel")) != 0) return;
                if (!await GoodPassword(password)) return;
            }
            await StartGame("-JOIN " + m.Address.Address + " -PORT " + m.Address.Port + PlayerArguments(password));
        }

        static bool Copy(string text)
        {
            try { Clipboard.SetText(text); return true; }
            catch (ExternalException) { return false; }  // another program is using it
        }

        // The core tells through a file how the lobby goes, also one opened from the game's menus.
        void FollowLobby(System.Diagnostics.Process game)
        {
            if (lobbyTimer != null) lobbyTimer.Stop();
            copied = null;
            lobbyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            DispatcherTimer timer = lobbyTimer;
            timer.Tick += (o, e) =>
            {
                bool over;
                try { over = game.HasExited; }
                catch (System.ComponentModel.Win32Exception) { over = !GameFolder.GameRunning(); }
                Online.State now = over ? new Online.State() : Online.Read();
                if (over) timer.Stop();
                if (now.Phase == "open" && now.Code != null && now.Hosting && now.Code != copied && Copy(now.Code)) copied = now.Code;
                if (now.Phase == lobby.Phase && now.Code == lobby.Code && now.Players == lobby.Players && now.Error == lobby.Error) return;
                lobby = now;
                if (page == "online") Rebuild();
            };
            timer.Start();
        }

        // Pictures of the page do not depend on who is playing now.
        void Samples()
        {
            player = "Colin";
            lobby = new Online.State { Phase = "open", Code = "K7QM2P", Players = 3 };
            matches = new List<Online.Match_> { new Online.Match_ { Name = "DS1", Mode = "openwaiting", Players = 2, Most = 6, Ping = 48, Address = new IPEndPoint(IPAddress.Loopback, 30000) } };
        }
    }
}
