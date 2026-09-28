using System;
using System.Windows.Forms;

namespace Rewind
{
    static class Program
    {
        // CMR04Rewind.exe [--folder "C:\Games\CMR04"]
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Prefs.LoadLanguage();
            string folder = null, capture = null;
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "--folder") folder = args[i + 1];
                if (args[i] == "--capture") capture = args[i + 1];
                if (args[i] == "--lang") T.Italian = args[i + 1] == "it";
            }
            Application.Run(new MainForm(folder) { CaptureDir = capture });
        }
    }
}
