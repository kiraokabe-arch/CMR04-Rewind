using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly: AssemblyTitle("CMR04 Rewind")]
[assembly: AssemblyProduct("CMR04 Rewind")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion(Rewind.Updates.Current + ".0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]  // sharp on every monitor, TLS 1.2

namespace Rewind
{
    static class Program
    {
        public static string CaptureDir;

        // CMR04Rewind.exe [--folder "C:\Games\CMR04"]
        // CMR04Rewind.exe --hd spa|uk|...|all --dr2 "C:\Games\DiRT Rally 2.0" [--folder ...] [--hd-stage spa11] [--hd-out DIR]
        //   builds the HD textures without the window; what it did is in <out>\build.log
        // CMR04Rewind.exe --folder GAME [--size WxH] --interface OUT   development: the sharp fonts and HUD pictures into OUT
        // CMR04Rewind.exe --capture DIR [--lang it|en] [--size 1160x800] [--folder ...]   development: a picture of every page
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == Vulkan.ProbeArgument) return Vulkan.Probe();
            Prefs.LoadLanguage();
            string size = null, folder = null, hd = null, dr2 = null, hdOut = null, hdStage = null, restore = null, updated = null, setup = null;
            bool update = false;
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "--folder") folder = args[i + 1];
                if (args[i] == "--capture") CaptureDir = args[i + 1];
                if (args[i] == "--size") size = args[i + 1];
                if (args[i] == "--lang") T.Italian = args[i + 1] == "it";
                if (args[i] == "--hd") hd = args[i + 1];
                if (args[i] == "--dr2") dr2 = args[i + 1];
                if (args[i] == "--hd-out") hdOut = args[i + 1];
                if (args[i] == "--hd-stage") hdStage = args[i + 1];
                if (args[i] == "--restore") restore = args[i + 1];
                if (args[i] == "--updated") updated = args[i + 1];
                if (args[i] == "--update") update = true;
                if (args[i] == "--setup") setup = args[i + 1];
                if (args[i] == "--interface") { Hd.SharpInterface.Make(folder ?? Prefs.LastFolder(), Hd.SharpInterface.ScaleFor(size == null ? 0 : int.Parse(size.Split('x')[1])), args[i + 1]); return 0; }
            }
            if (hd != null) return BuildHd(hd, dr2, folder, hdOut, hdStage);

            var app = new Application();
            app.Resources = Ui.LoadTheme();
            var window = new MainWindow(folder, restore) { UpdatedFrom = updated, UpdateNow = update, SetupAgain = setup };
            Updates.CleanUp();
            if (CaptureDir != null)
            {
                // out of sight, so it does not disturb who is using the PC
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = -20000;
                if (size != null) { window.Width = int.Parse(size.Split('x')[0]); window.Height = int.Parse(size.Split('x')[1]); }
                window.ShowActivated = window.ShowInTaskbar = false;
                // once: the window says it again each time its content is built anew, which the pictures of the setup do
                bool begun = false;
                window.ContentRendered += (o, e) =>
                {
                    if (begun) return;
                    begun = true;
                    window.Capture(CaptureDir);
                    app.Shutdown();
                };
            }
            return app.Run(window);
        }

        // Pictures of the pages at twice the size of a normal screen, then of a message and a question.
        static void Capture(this MainWindow w, string folder)
        {
            Directory.CreateDirectory(folder);
            for (int i = 0; i < MainWindow.PageKeys.Length; i++)
            {
                w.Select(MainWindow.PageKeys[i]);
                do w.Settle(); while (w.Waiting);
                w.Settle();
                w.Picture(folder, i + "-" + MainWindow.PageKeys[i]);
            }
            w.Select("home");
            w.CaptureSetup(name => w.Picture(folder, "setup-" + name));
            w.ShowSamples(() => w.Picture(folder, "toast"), () => w.Picture(folder, "dialog"));
        }

        static void Picture(this MainWindow w, string folder, string name)
        {
            var root = (FrameworkElement)w.Content;
            var bmp = new RenderTargetBitmap((int)(root.ActualWidth * 2), (int)(root.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
            bmp.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using (FileStream f = File.Create(Path.Combine(folder, name + (T.Italian ? "-it" : "-en") + ".png"))) png.Save(f);
        }

        static int BuildHd(string which, string dr2, string folder, string outRoot, string stage)
        {
            folder = folder ?? Prefs.LastFolder() ?? GameFolder.FromRegistry();
            dr2 = dr2 ?? Prefs.Dr2Folder() ?? Hd.HdTextures.FindDr2();
            outRoot = outRoot ?? Hd.HdTextures.OutRoot(folder);
            Directory.CreateDirectory(outRoot);
            string log = Path.Combine(outRoot, "build.log");
            File.WriteAllText(log, "");
            try
            {
                foreach (var c in Hd.HdTextures.Countries.Where(c => which == "all" || c.Key == which))
                    Hd.HdTextures.Build(dr2, folder, c, outRoot, null, null, line => File.AppendAllText(log, line + Environment.NewLine), stage);
                File.AppendAllText(log, "done" + Environment.NewLine);
                return 0;
            }
            catch (Exception e)
            {
                File.AppendAllText(log, "error: " + e + Environment.NewLine);
                return 1;
            }
        }
    }
}
