using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Rewind.Hd;

namespace Rewind
{
    // Everything the game and Rewind need from elsewhere, with its state on this PC.
    sealed partial class MainWindow
    {
        Task<Vulkan> vulkanTask;        // asked once: it takes a moment
        Task dxvkWork;                  // a download going on
        volatile bool dxvkCancel;
        double dxvkShare;
        ProgressBar dxvkBar;

        public bool Waiting { get { return page == "downloads" && Driver == null; } }
        Vulkan Driver { get { return vulkanTask != null && vulkanTask.IsCompleted ? vulkanTask.Result : null; } }

        async Task AskDriver()
        {
            if (vulkanTask == null) vulkanTask = Task.Run(() => Vulkan.Ask());
            if (vulkanTask.IsCompleted) return;
            await vulkanTask;
            if (page == "downloads") Rebuild();
        }

        FrameworkElement DownloadsPage()
        {
            Run(AskDriver);
            return Column(Heading(T.L("Download", "Downloads")),
                Intro(T.L("Tutto quello che serve oltre al gioco. Rewind è già dentro questo programma; DirectX, .NET e Visual C++ non vanno installati.",
                    "Everything needed besides the game. Rewind is already inside this program; DirectX, .NET and Visual C++ need no installing.")),
                DxvkItem(), DriverItem(), VideoItem(),
                Section(T.L("Solo per le texture HD", "Only for the HD textures")), Dr2Item());
        }

        // glyph and name, what it is for, its state, and what can be done
        static Border Item(string glyph, string name, string about, int state, string stateText, UIElement extra, params Button[] actions)
        {
            TextBlock head = Ui.Text(name, "Body");
            head.FontWeight = FontWeights.SemiBold;
            var line = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            TextBlock mark = Ui.Icon(state == 2 ? "\uEC61" : state == 1 ? "\uE946" : "\uE7BA", state == 2 ? "Ok" : state == 1 ? "Ink2" : "Warn", 14);
            mark.VerticalAlignment = VerticalAlignment.Top;
            mark.Margin = new Thickness(0, 1, 8, 0);
            line.Children.Add(mark);
            line.Children.Add(Ui.Text(stateText, "Caption", "Ink"));
            var buttons = new StackPanel { Width = 208 };
            foreach (Button b in actions) if (b != null) { b.HorizontalAlignment = HorizontalAlignment.Stretch; if (buttons.Children.Count > 0) b.Margin = new Thickness(0, 8, 0, 0); buttons.Children.Add(b); }
            Grid body = Ui.Sides(Ui.Stack(head, Ui.Text(about, "Caption"), line, extra), buttons, 24);
            TextBlock icon = Ui.Icon(glyph, "Ink2", 24);
            icon.VerticalAlignment = VerticalAlignment.Top;
            icon.Margin = new Thickness(4, 2, 20, 0);
            var row = new DockPanel();
            row.Children.Add(icon);
            row.Children.Add(body);
            Border card = Ui.Card(row);
            card.Margin = new Thickness(0, 0, 0, 8);
            return card;
        }

        static string Size(double bytes) { return (bytes / 1048576).ToString("0", T.Culture) + " MB"; }

        Border DxvkItem()
        {
            const string About = "DXVK";
            string about = T.L("Fa girare il gioco su Vulkan al posto del vecchio Direct3D 9 e aggiunge il filtro anisotropico fino a 16× e il limite di FPS. Facoltativo, consigliato.",
                "Runs the game on Vulkan instead of the old Direct3D 9, and adds anisotropic filtering up to 16× and a frame rate limit. Optional, recommended.");
            Button site = Ui.Link(T.L("Sito del progetto", "Project page"), () => Open(Dxvk.ProjectPage));
            if (dxvkWork != null)
            {
                dxvkBar = new ProgressBar { Margin = new Thickness(0, 12, 0, 0), Value = dxvkShare };
                return Item("\uE896", About, about, 1, T.L("Scaricamento da GitHub…", "Downloading from GitHub…"), dxvkBar, Ui.Button(T.L("Annulla", "Cancel"), () => dxvkCancel = true));
            }
            Dxvk.Build build = Driver == null ? null : Dxvk.For(Driver.Version);
            string offer = build == null ? "" : " " + build.Version;
            Button install = Ui.Button(T.L("Scarica e installa", "Download and install"), () => Run(InstallDxvk));
            Button remove = Ui.Button(T.L("Rimuovi", "Remove"), () => Run(RemoveDxvk));
            if (dxvk == Dxvk.State.Other)
                return Item("\uE896", About, about, 0, T.L("Nella cartella del gioco c'è un d3d9.dll che non è DXVK (un'altra mod?). Rewind non lo tocca: spostalo tu se vuoi DXVK.", "The game folder has a d3d9.dll that is not DXVK (another mod?). Rewind leaves it alone: move it yourself if you want DXVK."), null, site);
            if (dxvk == Dxvk.State.Installed)
            {
                Version have;
                bool newer = build != null && Version.TryParse(dxvkVersion ?? "", out have) && new Version(build.Version) > have;
                string state = T.L("Installato", "Installed") + (dxvkVersion == null ? "" : T.L(", versione ", ", version ") + dxvkVersion) + (newer ? T.L(". È disponibile la ", ". Version ") + build.Version + T.L("", " is available") : "");
                return Item("\uE896", About, about, 2, state, null, newer ? Ui.Button(T.L("Aggiorna alla ", "Update to ") + build.Version, () => Run(InstallDxvk)) : null, remove, newer ? null : site);
            }
            if (Driver != null && build == null)
            {
                install.IsEnabled = false;
                return Item("\uE896", About, about, 0, T.L("Il driver grafico non offre Vulkan 1.3: aggiornalo, poi torna qui. Il gioco funziona anche senza DXVK.", "The graphics driver does not offer Vulkan 1.3: update it, then come back here. The game also works without DXVK."), null, install, site);
            }
            install.IsEnabled = dir != null;
            return Item("\uE896", About, about, 1, dir == null ? T.L("Scegli prima la cartella del gioco", "Choose the game folder first") : T.L("Non installato. Versione", "Not installed. Version") + offer + T.L(" dal sito ufficiale, ", " from the official site, ") + Size(build == null ? 18671440 : build.Bytes), null, install, site);
        }

        Border DriverItem()
        {
            string name = T.L("Driver grafico con Vulkan", "Graphics driver with Vulkan"), about = T.L("Arriva con il driver della scheda video. Serve solo a DXVK.", "Comes with the driver of your graphics card. Only DXVK needs it.");
            if (Driver == null) return Item("\uE7F4", name, about, 1, T.L("Controllo in corso…", "Checking…"), null);
            bool ok = Dxvk.For(Driver.Version) != null;
            Button update = Driver.DriverPage == null ? null : Ui.Button(T.L("Sito del produttore", "Maker's site"), () => Open(Driver.DriverPage));
            string state = Driver.Version == null ? T.L("Vulkan non trovato. Installa il driver più recente dal sito del produttore della scheda video.", "Vulkan not found. Install the latest driver from the site of your graphics card's maker.")
                : (Program.CaptureDir == null ? Driver.Card + ", " : "") + "Vulkan " + Driver.Version.Major + "." + Driver.Version.Minor + (ok ? "" : T.L(": troppo vecchio, serve almeno 1.3", ": too old, 1.3 or later is needed"));
            return Item("\uE7F4", name, about, ok ? 2 : 0, state, null, ok ? null : update);
        }

        static Border VideoItem()
        {
            bool ok = WindowsMedia.Present();
            return Item("\uE714", T.L("Video di Windows", "Windows video"), T.L("I filmati del gioco sono in formato .wmv e li riproduce Windows.", "The game's videos are .wmv files and Windows plays them."), ok ? 2 : 0,
                ok ? T.L("Presente", "Present") : T.L("Manca (succede con le edizioni N di Windows). Aggiungi \"Media Feature Pack\" dalle funzionalità facoltative.", "Missing (the N editions of Windows lack it). Add \"Media Feature Pack\" from the optional features."), null,
                ok ? null : Ui.Button(T.L("Apri Impostazioni", "Open Settings"), () => Open("ms-settings:optionalfeatures")));
        }

        Border Dr2Item()
        {
            bool ok = HdTextures.IsDr2(Dr2());
            return Item("\uE8B9", "DiRT Rally 2.0", T.L("Gioco a pagamento di Codemasters: le texture HD si costruiscono dalla tua copia installata.", "A paid game by Codemasters: the HD textures are built from your own installed copy."), ok ? 2 : 1,
                ok ? dr2Dir : T.L("Non trovato su questo PC", "Not found on this PC"), null,
                Ui.Button(T.L("Vai a Texture HD", "Go to HD textures"), () => Select("hd")), ok ? null : Ui.Link(T.L("Pagina su Steam", "Steam page"), () => Open("https://store.steampowered.com/app/690790")));
        }

        async Task InstallDxvk()
        {
            if (dxvkWork != null || dir == null || !await Ready()) return;
            await AskDriver();
            Dxvk.Build build = Dxvk.For(Driver.Version);
            if (build == null || dxvk == Dxvk.State.Other) return;  // the page says why
            string game = dir;
            dxvkCancel = false;
            dxvkShare = 0;
            try
            {
                dxvkWork = Task.Run(() => Dxvk.Install(game, build, share => Dispatcher.BeginInvoke((Action)(() => { dxvkShare = share; if (dxvkBar != null) dxvkBar.Value = share; })), () => dxvkCancel));
                Rebuild();
                await dxvkWork;
            }
            finally
            {
                dxvkWork = null;
                dxvkBar = null;
                Look();
                if (page == "downloads") Rebuild();
            }
            if (dxvkCancel || game != dir) return;
            if (aniso == 0) { aniso = 16; Touch(); }
            if (page != "downloads") Rebuild();
            Toast("DXVK " + build.Version + T.L(" installato, con il filtro anisotropico ", " installed, with anisotropic filtering at ") + aniso + "×", T.L("Opzioni", "Options"), () => Select("display"));
        }

        async Task RemoveDxvk()
        {
            if (!await Ready()) return;
            Dxvk.Remove(dir);
            Look();
            Rebuild();
            Toast(T.L("DXVK rimosso: il gioco usa di nuovo Direct3D 9", "DXVK removed: the game uses Direct3D 9 again"));
        }
    }
}
