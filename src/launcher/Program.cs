using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Rewind
{
    static class Program
    {
        // CMR04Rewind.exe [--folder "C:\Games\CMR04"]
        // CMR04Rewind.exe --hd spa|uk|...|all --dr2 "C:\Games\DiRT Rally 2.0" [--folder ...] [--hd-stage spa11] [--hd-out DIR]
        //   builds the HD textures without the window; what it did is in <out>uild.log
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Prefs.LoadLanguage();
            string folder = null, capture = null, hd = null, dr2 = null, hdOut = null, hdStage = null;
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "--folder") folder = args[i + 1];
                if (args[i] == "--capture") capture = args[i + 1];
                if (args[i] == "--lang") T.Italian = args[i + 1] == "it";
                if (args[i] == "--hd") hd = args[i + 1];
                if (args[i] == "--dr2") dr2 = args[i + 1];
                if (args[i] == "--hd-out") hdOut = args[i + 1];
                if (args[i] == "--hd-stage") hdStage = args[i + 1];
            }
            if (hd != null) { Environment.Exit(BuildHd(hd, dr2, folder, hdOut, hdStage)); return; }
            Application.Run(new MainForm(folder) { CaptureDir = capture });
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
