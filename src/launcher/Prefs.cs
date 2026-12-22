using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Rewind
{
    // Launcher preferences in %APPDATA%\CMR04Rewind (or the folder in CMR04REWIND_PREFS, for tests).
    static class Prefs
    {
        static string Folder
        {
            get
            {
                return Environment.GetEnvironmentVariable("CMR04REWIND_PREFS")
                    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CMR04Rewind");
            }
        }

        public static string LastFolder() { return Read("folder.txt"); }
        public static void SaveFolder(string dir) { Write("folder.txt", dir); }

        // The user's DiRT Rally 2.0 folder, for the HD textures.
        public static string Dr2Folder() { return Read("dr2.txt"); }
        public static void SaveDr2Folder(string dir) { Write("dr2.txt", dir); }

        public static void LoadLanguage()
        {
            string p = Read("language.txt");
            if (p != null) T.Italian = p == "it";
        }
        public static void SaveLanguage(bool italian) { Write("language.txt", italian ? "it" : "en"); }

        // the name in the online matches
        public static string Player() { return Read("player.txt") ?? ""; }
        public static void SavePlayer(string name) { Write("player.txt", name); }

        public static bool CheckUpdates() { return Read("updates.txt") != "0"; }
        public static void SaveCheckUpdates(bool on) { Write("updates.txt", on ? "1" : "0"); }

        // The guided setup: null when it was never opened, false when it was left half way.
        public static bool? SetupDone() { string v = Read("setup.txt"); return v == null ? (bool?)null : v != "0"; }
        public static void SaveSetup(bool done) { Write("setup.txt", done ? "1" : "0"); }

        // Profiles: complete option sets saved as INI files.
        public static string ProfilePath(string name) { return Path.Combine(Folder, "profiles", name.Trim() + ".ini"); }

        public static List<string> Profiles()
        {
            string d = Path.Combine(Folder, "profiles");
            if (!Directory.Exists(d)) return new List<string>();
            return Directory.GetFiles(d, "*.ini").Select(Path.GetFileNameWithoutExtension).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        // Options chosen before Rewind is installed.
        public static string PendingPath { get { return Path.Combine(Folder, "pending.ini"); } }
        public static void SavePending(Settings s) { Directory.CreateDirectory(Folder); s.Save(PendingPath); }

        static string Read(string name)
        {
            try
            {
                string p = Path.Combine(Folder, name);
                return File.Exists(p) ? File.ReadAllText(p).Trim() : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        static void Write(string name, string text)
        {
            try { Directory.CreateDirectory(Folder); File.WriteAllText(Path.Combine(Folder, name), text); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
