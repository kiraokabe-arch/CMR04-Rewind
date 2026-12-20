using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Rewind
{
    // The bar over the pages that tells about a new version and installs it.
    sealed partial class MainWindow
    {
        public string UpdatedFrom;           // this window was opened by an update: the version before it
        public bool UpdateNow;               // opened as administrator to finish an update already asked for

        Updates.Release release;             // newer than this program
        bool updateHidden, updating;
        ContentControl updateHost;
        ProgressBar updateBar;
        Button updateLink;                   // in the title bar, after the bar was closed

        async Task StartUpdates()
        {
            if (Program.CaptureDir != null) return;
            if (UpdatedFrom != null) await Updated();
            if (!UpdateNow && !Prefs.CheckUpdates()) return;
            try { release = await Task.Run(() => Updates.Latest()); }
            catch (Exception) { return; }    // offline, rate limited: nothing to say at every start
            ShowUpdate();
            if (UpdateNow && release != null) await Update();
        }

        // First start of a new version: the copy in the game folder follows, if nothing is in the way.
        async Task Updated()
        {
            bool core = installed && !upToDate && !running && GameFolder.Writable(dir) && await Install();
            Toast(T.L("Rewind aggiornato alla versione ", "Rewind updated to version ") + Updates.Current + (core ? T.L(", anche nel gioco", ", in the game too") : ""),
                T.L("Novità", "What's new"), () => Open(Updates.ProjectPage + "/releases/tag/v" + Updates.Current));
        }

        async Task CheckNow()
        {
            try { release = await Task.Run(() => Updates.Latest()); }
            catch (Exception)
            {
                Toast(T.L("GitHub non risponde: riprova tra qualche minuto", "GitHub does not answer: try again in a few minutes"));
                return;
            }
            updateHidden = false;
            ShowUpdate();
            if (release == null) Toast(T.L("Hai già l'ultima versione", "You already have the latest version"));
        }

        void ShowUpdate()
        {
            updateLink.Visibility = release != null && updateHidden ? Visibility.Visible : Visibility.Collapsed;
            updateBar = null;
            updateHost.Content = null;
            if (release == null || updateHidden) return;
            ((TextBlock)updateLink.Content).Text = T.L("Nuova versione ", "New version ") + release.Version;

            TextBlock head = Ui.Text(updating ? T.L("Scaricamento di Rewind ", "Downloading Rewind ") + release.Version + "…" : T.L("È disponibile Rewind ", "Rewind ") + release.Version + T.L("", " is available"), "Body");
            head.FontWeight = FontWeights.SemiBold;
            FrameworkElement words, actions = null;
            if (updating)
            {
                updateBar = new ProgressBar { Margin = new Thickness(0, 8, 0, 4) };
                words = Ui.Stack(head, updateBar);
            }
            else
            {
                string size = release.Size > 0 ? " · " + (release.Size / 1048576.0).ToString("0.0", T.Culture) + " MB" : "";
                words = Ui.Stack(head, Ui.Text(T.L("Hai la ", "You have ") + Updates.Current + size, "Caption"));
                Button close = Ui.Button("", () => { updateHidden = true; ShowUpdate(); }, "QuietButton");
                close.Content = Ui.Icon("\uE711", "Ink2", 12);
                close.Width = 36;
                close.Padding = new Thickness(0);
                AutomationProperties.SetName(close, T.L("Più tardi", "Later"));
                close.ToolTip = T.L("Più tardi", "Later");
                actions = Ui.Line(Ui.Link(T.L("Novità", "What's new"), () => Run(ShowNotes)),
                    Ui.Space(Ui.Button(release.Url == null ? T.L("Apri la pagina", "Open the page") : T.L("Aggiorna ora", "Update now"), () => Run(Update), "AccentButton"), 8, 0, 8), close);
            }
            TextBlock icon = Ui.Icon("\uE896", "AccentInk", 20);
            icon.VerticalAlignment = VerticalAlignment.Center;
            icon.Margin = new Thickness(0, 0, 16, 0);
            var left = new DockPanel();
            left.Children.Add(icon);
            left.Children.Add(words);
            updateHost.Content = new Border { Background = Ui.Brush("Card"), BorderBrush = Ui.Brush("CardLine"), BorderThickness = new Thickness(0, 1, 0, 1), Padding = new Thickness(32, 10, 20, 10), Child = Ui.Sides(left, actions, 24) };
        }

        async Task ShowNotes()
        {
            var text = new ScrollViewer { MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = Ui.Space(Ui.Text(Plain(release.Notes), "Body", "Ink2"), 0, 0, 12) };
            if (await Dialog(T.L("Novità di Rewind ", "What's new in Rewind ") + release.Version, text, release.Url == null ? T.L("Apri la pagina", "Open the page") : T.L("Aggiorna ora", "Update now"), T.L("Più tardi", "Later")) == 0) await Update();
        }

        // Release notes without their Markdown.
        static string Plain(string markdown)
        {
            string t = Regex.Replace(markdown.Replace("\r", ""), @"!\[[^\]]*\]\([^)]*\)|<[^>\n]+>|^\s*\|?[-:| ]{5,}\|?\s*$", "", RegexOptions.Multiline);
            t = Regex.Replace(t, @"\[([^\]]+)\]\([^)]*\)", "$1");
            t = Regex.Replace(t, @"^#+\s*", "", RegexOptions.Multiline);
            t = Regex.Replace(t, @"^\s*\|(.+)\|\s*$", m => m.Groups[1].Value.Replace("|", "–").Trim(), RegexOptions.Multiline);  // table rows
            t = Regex.Replace(t, @"^(\s*)[-*]\s+", "$1•  ", RegexOptions.Multiline);
            return Regex.Replace(t.Replace("**", "").Replace("`", ""), @"\n{3,}", "\n\n").Trim();
        }

        async Task Update()
        {
            if (updating) return;
            if (release.Url == null) { Open(Updates.ReleasePage); return; }
            if (hdThread != null || dxvkWork != null)
            {
                await Tell(T.L("C'è un lavoro in corso", "Something is still going on"), T.L("Aspetta che finiscano le texture HD o il download di DXVK, poi aggiorna.", "Wait for the HD textures or the DXVK download to finish, then update."));
                return;
            }
            if (!Updates.Writable)
            {
                if (UpdateNow) throw new IOException(T.L("Windows non lascia scrivere nella cartella di questo programma. Spostalo in un'altra cartella e riprova.", "Windows does not allow writing to this program's folder. Move it to another folder and try again."));
                if (await Ask(T.L("Servono i diritti di amministratore", "Administrator rights are needed"), T.L("Questo programma è in una cartella protetta. Si riapre da solo e completa l'aggiornamento.", "This program is in a protected folder. It opens again by itself and finishes the update."),
                    T.L("Continua", "Continue"), T.L("Annulla", "Cancel")) == 0) Elevate(" --update yes");
                return;
            }
            updating = true;
            updateHidden = false;
            ShowUpdate();
            try
            {
                Updates.Release r = release;
                byte[] program = await Task.Run(() => Updates.Download(r, share => Dispatcher.BeginInvoke((Action)(() => { if (updateBar != null) updateBar.Value = share; }))));
                Flush();
                Updates.Replace(program, r, Arguments(dirty));
            }
            finally
            {
                updating = false;
                ShowUpdate();
            }
            dirty = false;
            Close();
        }
    }
}
