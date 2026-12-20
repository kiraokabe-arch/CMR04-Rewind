using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Rewind.Hd;

namespace Rewind
{
    // HD textures: track textures rebuilt on this PC from the user's own copy of DiRT Rally 2.0,
    // one country at a time. Nothing is downloaded and nothing of DR2 is kept as it is: the
    // launcher only knows which DR2 material suits which CMR04 texture.
    sealed partial class MainWindow
    {
        string dr2Dir;
        bool dr2Known;
        Thread hdThread;
        volatile bool hdCancel;
        double hdShare;
        string hdText;
        HashSet<string> hdChosen;       // null until the page has been seen
        Action hdProgress;              // shows hdShare and hdText on the open page

        static string CountryName(string key)
        {
            switch (key)
            {
                case "spa": return T.L("Spagna", "Spain");
                case "uk": return T.L("Regno Unito", "United Kingdom");
                case "gre": return T.L("Grecia", "Greece");
                case "usa": return T.L("Stati Uniti", "USA");
                case "jap": return T.L("Giappone", "Japan");
                case "swe": return T.L("Svezia", "Sweden");
                case "aus": return "Australia";
                case "fin": return T.L("Finlandia", "Finland");
                default: return T.L("Piste di prova", "Test tracks");
            }
        }

        string Dr2()
        {
            if (dr2Known) return dr2Dir;
            dr2Known = true;
            dr2Dir = Prefs.Dr2Folder();
            return HdTextures.IsDr2(dr2Dir) ? dr2Dir : dr2Dir = HdTextures.FindDr2();
        }

        FrameworkElement HdPage()
        {
            bool dr2 = HdTextures.IsDr2(Dr2()), busy = hdThread != null;
            Dictionary<string, int> built = HdTextures.Countries.ToDictionary(c => c.Key, c => dir == null ? 0 : HdTextures.Built(dir, c));
            if (hdChosen == null) hdChosen = new HashSet<string>(built.Where(b => b.Value != 2).Select(b => b.Key));

            Button browse = Ui.Button(dr2 ? T.L("Cambia…", "Change…") : T.L("Scegli…", "Choose…"), BrowseDr2);
            browse.IsEnabled = !busy;
            var source = new Ui.Row("DiRT Rally 2.0", dr2 ? dr2Dir : string.IsNullOrEmpty(dr2Dir) ? T.L("Scegli la cartella dove è installato: serve la tua copia", "Choose the folder where it is installed: it takes your own copy") : T.L("dirtrally2.exe non è in ", "dirtrally2.exe is not in ") + dr2Dir,
                Ui.Line(Ui.Space(Ui.Icon(dr2 ? "\uEC61" : "\uE7BA", dr2 ? "Ok" : "Warn"), 0, 0, 16), browse));

            var rows = new Grid();
            for (int i = 0; i < 3; i++) rows.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < (HdTextures.Countries.Length + 2) / 3; i++) rows.RowDefinitions.Add(new RowDefinition());
            Button build = null, remove = null;
            Action choice = () =>
            {
                int n = hdChosen.Count;
                ((TextBlock)build.Content).Text = busy ? T.L("Interrompi", "Stop") : n == 0 ? T.L("Costruisci", "Build") : n == 1 ? T.L("Costruisci 1 paese", "Build 1 country") : string.Format(T.Culture, T.L("Costruisci {0} paesi", "Build {0} countries"), n);
                build.IsEnabled = busy || dr2 && dir != null && n > 0;
                remove.IsEnabled = !busy && dir != null && built.Any(b => b.Value > 0 && hdChosen.Contains(b.Key));
            };
            for (int i = 0; i < HdTextures.Countries.Length; i++)
            {
                string key = HdTextures.Countries[i].Key;
                int state = built[key];
                TextBlock about = Ui.Text(state == 2 ? T.L("Pronte", "Ready") : state == 1 ? T.L("Da completare", "Incomplete") : T.L("Da costruire", "Not built"), "Caption", state == 2 ? "Ok" : state == 1 ? "Warn" : "Ink2");
                var c = new CheckBox { IsChecked = hdChosen.Contains(key), IsEnabled = !busy, Margin = new Thickness(0, 8, 8, 8), Content = Ui.Stack(Ui.Text(CountryName(key), "Body"), about) };
                System.Windows.Automation.AutomationProperties.SetName(c, CountryName(key) + ", " + about.Text);
                Ui.OnCheck(c, on => { if (on) hdChosen.Add(key); else hdChosen.Remove(key); choice(); });
                Grid.SetColumn(c, i % 3);
                Grid.SetRow(c, i / 3);
                rows.Children.Add(c);
            }
            build = Ui.Button("", () => { if (hdThread != null) hdCancel = true; else Run(StartHd); });
            remove = Ui.Button(T.L("Rimuovi", "Remove"), () => Run(RemoveHd));
            Button all = Ui.Link(T.L("Tutti o nessuno", "All or none"), () =>
            {
                bool on = hdChosen.Count < HdTextures.Countries.Length;
                hdChosen = new HashSet<string>(HdTextures.Countries.Where(c => on).Select(c => c.Key));
                Rebuild();
            });
            all.IsEnabled = !busy;
            choice();

            var bar = new ProgressBar { Margin = new Thickness(0, 16, 0, 0) };
            TextBlock text = Ui.Space(Ui.Text("", "Caption"), 0, 8);
            hdProgress = () =>
            {
                bar.Visibility = hdThread != null ? Visibility.Visible : Visibility.Collapsed;
                bar.Value = hdShare;
                text.Text = hdText ?? (!dr2 ? T.L("Per costruirle scegli prima la cartella di DiRT Rally 2.0.", "To build them, choose the DiRT Rally 2.0 folder first.") : dir == null ? T.L("Scegli prima la cartella del gioco.", "Choose the game folder first.") : T.L("Circa 2-3 minuti e 700 MB per paese.", "About 2-3 minutes and 700 MB per country."));
            };
            hdProgress();

            Ui.Row use = Ui.Toggle(T.L("Usa le texture HD", "Use the HD textures"), T.L("I file del gioco non vengono toccati: spente, torna tutto com'era", "The game's own files are not touched: turn them off and everything is as before"), s.HdTextures, v => { s.HdTextures = v; Touch(); });
            return Column(Heading(T.L("Texture HD", "HD textures")),
                Intro(T.L("Strade, terreno, rocce e piante ricostruiti a risoluzione 4× sul tuo PC, a partire dalla tua copia di DiRT Rally 2.0. Rewind non contiene e non scarica nulla di quel gioco.",
                    "Roads, ground, rocks and plants rebuilt at 4× resolution on your PC, from your own copy of DiRT Rally 2.0. Rewind neither contains nor downloads anything of that game.")),
                use, source, Section(T.L("Paesi", "Countries")),
                Ui.Card(Ui.Stack(rows, bar, text, Ui.Space(Ui.Sides(Ui.Line(build, Ui.Space(remove, 8, 0)), all), 0, 12))));
        }

        void BrowseDr2()
        {
            string d = Native.PickFolder(this, T.L("Scegli la cartella che contiene dirtrally2.exe", "Choose the folder that contains dirtrally2.exe"), dr2Dir);
            if (d == null) return;
            dr2Dir = d;
            if (HdTextures.IsDr2(d)) Prefs.SaveDr2Folder(d);
            Rebuild();
        }

        async Task StartHd()
        {
            List<HdTextures.Country> todo = HdTextures.Countries.Where(c => hdChosen.Contains(c.Key)).ToList();
            string game = dir, dr2 = dr2Dir;
            if (todo.Count == 0 || !await Ready()) return;
            long need = todo.Count * 900L << 20, free = long.MaxValue;
            try { free = new DriveInfo(Path.GetPathRoot(game)).AvailableFreeSpace; }
            catch (ArgumentException) { }  // a network folder
            if (free < need)
            {
                await Tell(T.L("Spazio insufficiente", "Not enough space"), string.Format(T.Culture, T.L("Servono circa {0:0.0} GB liberi sul disco del gioco, ce ne sono {1:0.0}.", "About {0:0.0} GB of free space are needed on the game's disk, there are {1:0.0}."), need / 1073741824.0, free / 1073741824.0));
                return;
            }
            hdCancel = false;
            hdShare = 0;
            hdText = T.L("Preparazione…", "Getting ready…");
            hdThread = new Thread(() =>
            {
                Exception failed = null;
                try
                {
                    for (int k = 0; k < todo.Count && !hdCancel; k++)
                    {
                        HdTextures.Country c = todo[k];
                        int at = k;
                        List<string> stages = c.Maps.SelectMany(m => new HdMap(m, HdTextures.MapText).Stages).ToList();
                        HdTextures.Build(dr2, game, c, null, (stage, i, n) =>
                        {
                            double share = (at + (stages.IndexOf(stage) + (double)i / n) / stages.Count) / todo.Count;
                            string text = string.Format(T.Culture, T.L("{0}, prova {1} di {2}: {3} texture su {4}", "{0}, stage {1} of {2}: {3} of {4} textures"), CountryName(c.Key), stages.IndexOf(stage) + 1, stages.Count, i, n);
                            Dispatcher.BeginInvoke((Action)(() => { if (hdThread == null) return; hdShare = share; hdText = text; hdProgress?.Invoke(); }));
                        }, () => hdCancel, null);
                    }
                }
                catch (Exception e) { failed = e; }
                Dispatcher.BeginInvoke((Action)(() => Run(() => EndHd(failed))));
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            hdThread.Start();
            Rebuild();
        }

        async Task EndHd(Exception failed)
        {
            hdThread = null;
            hdText = failed != null || hdCancel ? T.L("Interrotto: le prove già completate restano.", "Stopped: the finished stages are kept.") : null;
            hdChosen = null;
            if (page == "hd") Rebuild();
            if (failed != null) await Tell(T.L("Le texture HD non sono state completate", "The HD textures were not completed"), failed.Message);
            else if (!hdCancel) Toast(T.L("Texture HD pronte: le vedrai al prossimo avvio del gioco", "HD textures ready: you will see them the next time the game starts"));
        }

        async Task RemoveHd()
        {
            List<HdTextures.Country> todo = HdTextures.Countries.Where(c => hdChosen.Contains(c.Key) && HdTextures.Built(dir, c) > 0).ToList();
            if (await Ask(T.L("Rimuovere le texture HD?", "Remove the HD textures?"), string.Join(", ", todo.Select(c => CountryName(c.Key))) + ". " + T.L("Per riaverle andranno costruite di nuovo.", "To have them back they must be built again."),
                T.L("Rimuovi", "Remove"), T.L("Annulla", "Cancel")) != 0 || !await Ready()) return;
            foreach (HdTextures.Country c in todo) HdTextures.Remove(dir, c);
            Rebuild();
        }
    }
}
