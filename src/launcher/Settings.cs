using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Rewind
{
    // Options of CMR04Rewind.ini (read by the core DLL at every game start).
    class Settings
    {
        public int Width, Height;            // 0 = keep the resolution chosen in the game
        public double FovAspect = 1.6;       // aspect whose vertical view is kept, 0 = original
        public bool WidescreenHud = true;
        public bool NarrowText = true;       // squeeze text too; off with pre-narrowed font files
        public int Grass = 240;              // metres, 60 = original
        public double Objects = 2.0;         // 1 = original
        public double Detail = 1.5;          // 1 = original
        public bool SplitVertical = true, SplitThree = true, ArrowsTopRight = true;
        public bool UnlockAll;
        public string QuickRaceClass = "random";  // original, random, 4wd, 2wd, groupb, bonus
        public bool FinishBoxFix = true;
        public string Window = "fullscreen";     // fullscreen, borderless, windowed
        public bool SkipIntros = true;
        // [Controller]: Xbox controllers as DirectInput gamepads
        public bool XInput = true, StartPauses = true, SkipGameDeadzone = true;
        public int Deadzone = 8, TriggerDeadzone = 4, Vibration = 50;
        public double SteeringCurve = 1.0;
        public string TriggerRange = "half";
        // [Camera] chase camera and per-view field of view, [HUD]
        public double ChaseDistance = 1.0, ChaseHeight = 1.0;
        public int FovChase, FovCockpit, FovBumper;
        public bool HudSpeedo = true, HudTime = true, HudBar = true, HudNotes = true;
        public string HudKey = "F7";
        // Alt+F4 quits; in-game menu for the options that need no restart
        public bool AltF4 = true, Overlay = true;
        public bool HdTextures = true;
        public string OverlayKey = "F8";
        // [Performance]: off, compact, full; auto, topleft, topright, bottomleft, bottomright
        public string Monitor = "off", MonitorKey = "F9", MonitorPosition = "auto";

        // [Online]: lobbies with a code, the matches of cmr04.com; another lobby service, or none
        public bool Online = true, Community = true;
        public string Service = "";

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static Settings Recommended(double aspect)
        {
            return new Settings
            {
                FovAspect = aspect > 1.65 ? 1.6 : 0,
                WidescreenHud = aspect > 1.4,
                SplitVertical = aspect >= 1.9,
                SplitThree = aspect >= 1.9,
            };
        }

        public static Settings Maximum(double aspect)
        {
            Settings s = Recommended(aspect);
            s.FovAspect = aspect > 1.34 ? 4.0 / 3.0 : 0;
            return s;
        }

        public static Settings Original()
        {
            return new Settings
            {
                FovAspect = 0, WidescreenHud = false, Grass = 60, Objects = 1, Detail = 1,
                SplitVertical = false, SplitThree = false, ArrowsTopRight = false,
                QuickRaceClass = "original", FinishBoxFix = false, SkipIntros = false, XInput = false, StartPauses = false,
                AltF4 = false, Overlay = false, HdTextures = false,
            };
        }

        // A preset decides how the game looks and plays; the screen, the keys and the feel of the
        // controller stay as the user set them.
        public static Settings Preset(string name, double aspect, Settings own)
        {
            Settings p = name == "original" ? Original() : name == "maximum" ? Maximum(aspect) : Recommended(aspect);
            p.Width = own.Width; p.Height = own.Height; p.Window = own.Window;
            p.NarrowText = own.NarrowText; p.HudKey = own.HudKey; p.OverlayKey = own.OverlayKey;
            p.Monitor = own.Monitor; p.MonitorKey = own.MonitorKey; p.MonitorPosition = own.MonitorPosition;
            p.Deadzone = own.Deadzone; p.TriggerDeadzone = own.TriggerDeadzone; p.TriggerRange = own.TriggerRange;
            p.SkipGameDeadzone = own.SkipGameDeadzone; p.SteeringCurve = own.SteeringCurve; p.Vibration = own.Vibration;
            p.Online = own.Online; p.Community = own.Community; p.Service = own.Service;
            if (name != "original") p.UnlockAll = own.UnlockAll;
            return p;
        }

        public Settings Clone() { return (Settings)MemberwiseClone(); }

        // ---- INI ----

        public static Settings Load(string path, double aspect)
        {
            return File.Exists(path) ? From(Ini.Read(path), aspect) : Recommended(aspect);
        }

        // These options over the ones a file has now: only what differs from `before` is taken from
        // here. The in-game menu writes the same file, and its changes must survive.
        public Settings MergedInto(string path, Settings before, double aspect)
        {
            if (!File.Exists(path) || before == null) return Clone();
            Ini file = Ini.Read(path);
            file.Apply(Ini.Parse(before.Text()), Ini.Parse(Text()));
            return From(file, aspect);
        }

        public bool Same(Settings other) { return Text() == other.Text(); }

        static Settings From(Ini ini, double aspect)
        {
            Settings s = Recommended(aspect);
            s.Width = ini.Int("Display", "Width", 0);
            s.Height = ini.Int("Display", "Height", 0);
            s.FovAspect = ParseAspect(ini.Str("Camera", "FieldOfView", null), s.FovAspect);
            s.WidescreenHud = ini.Bool("Camera", "WidescreenHud", s.WidescreenHud);
            s.NarrowText = ini.Bool("Camera", "NarrowText", s.NarrowText);
            s.Grass = (int)Math.Round(Clamp(ini.Num("Distance", "Grass", s.Grass), 60, 240));
            s.Objects = Clamp(ini.Num("Distance", "Objects", s.Objects), 1, 2);
            s.Detail = Clamp(ini.Num("Distance", "Detail", s.Detail), 1, 1.5);
            s.SplitVertical = ini.Bool("SplitScreen", "Vertical", s.SplitVertical);
            s.SplitThree = ini.Bool("SplitScreen", "ThreeColumns", s.SplitThree);
            s.ArrowsTopRight = ini.Bool("SplitScreen", "ArrowsTopRight", s.ArrowsTopRight);
            s.UnlockAll = ini.Bool("Gameplay", "UnlockAll", s.UnlockAll);
            s.QuickRaceClass = (ini.Str("Gameplay", "QuickRaceClass", s.QuickRaceClass) ?? "random").ToLowerInvariant();
            s.FinishBoxFix = ini.Bool("Fixes", "FinishBoxPerPlayer", s.FinishBoxFix);
            string w = (ini.Str("Display", "Window", s.Window) ?? "").ToLowerInvariant();
            s.Window = w == "borderless" || w == "windowed" ? w : "fullscreen";
            s.SkipIntros = ini.Bool("Gameplay", "SkipIntros", s.SkipIntros);
            s.XInput = ini.Bool("Controller", "XInput", s.XInput);
            s.Deadzone = (int)Math.Round(Clamp(ini.Num("Controller", "Deadzone", s.Deadzone), 0, 40));
            s.SteeringCurve = Clamp(ini.Num("Controller", "SteeringCurve", s.SteeringCurve), 1, 3);
            s.TriggerDeadzone = (int)Math.Round(Clamp(ini.Num("Controller", "TriggerDeadzone", s.TriggerDeadzone), 0, 30));
            s.TriggerRange = (ini.Str("Controller", "TriggerRange", s.TriggerRange) ?? "half").ToLowerInvariant() == "full" ? "full" : "half";
            s.SkipGameDeadzone = ini.Bool("Controller", "SkipGameDeadzone", s.SkipGameDeadzone);
            s.Vibration = (int)Math.Round(Clamp(ini.Num("Controller", "Vibration", s.Vibration), 0, 100));
            s.StartPauses = ini.Bool("Controller", "StartPauses", s.StartPauses);
            s.ChaseDistance = Clamp(ini.Num("Camera", "ChaseDistance", s.ChaseDistance), 0.6, 2);
            s.ChaseHeight = Clamp(ini.Num("Camera", "ChaseHeight", s.ChaseHeight), 0.5, 2.5);
            s.FovChase = (int)Math.Round(Clamp(ini.Num("Camera", "FovChase", s.FovChase), -20, 30));
            s.FovCockpit = (int)Math.Round(Clamp(ini.Num("Camera", "FovCockpit", s.FovCockpit), -20, 30));
            s.FovBumper = (int)Math.Round(Clamp(ini.Num("Camera", "FovBumper", s.FovBumper), -20, 30));
            s.HudSpeedo = ini.Bool("HUD", "Speedometer", s.HudSpeedo);
            s.HudTime = ini.Bool("HUD", "TimeBox", s.HudTime);
            s.HudBar = ini.Bool("HUD", "ProgressBar", s.HudBar);
            s.HudNotes = ini.Bool("HUD", "PaceNotes", s.HudNotes);
            s.HudKey = (ini.Str("HUD", "HideKey", s.HudKey) ?? "F7").ToUpperInvariant();
            s.AltF4 = ini.Bool("Gameplay", "AltF4", s.AltF4);
            s.HdTextures = ini.Bool("Graphics", "HdTextures", s.HdTextures);
            s.Overlay = ini.Bool("Overlay", "Enabled", s.Overlay);
            s.OverlayKey = (ini.Str("Overlay", "Key", s.OverlayKey) ?? "F8").ToUpperInvariant();
            s.Monitor = OneOf(ini.Str("Performance", "Monitor", null), "off", "compact", "full");
            s.MonitorPosition = OneOf(ini.Str("Performance", "Position", null), "auto", "topleft", "topright", "bottomleft", "bottomright");
            s.Online = ini.Bool("Online", "Enabled", s.Online);
            s.Community = ini.Bool("Online", "Community", s.Community);
            s.Service = ini.Str("Online", "Service", s.Service);
            // files older than the monitor may already use F9 for something else
            s.MonitorKey = (ini.Str("Performance", "Key", null) ?? new[] { "F9", "F10", "F11" }.First(k => k != s.HudKey && k != s.OverlayKey)).ToUpperInvariant();
            return s;
        }

        // The value if it is one of the names, else the first name.
        static string OneOf(string value, params string[] names)
        {
            return names.FirstOrDefault(n => n.Equals(value, StringComparison.OrdinalIgnoreCase)) ?? names[0];
        }

        public void Save(string path) { File.WriteAllText(path, Text(), new UTF8Encoding(false)); }

        string Text()
        {
            var b = new StringBuilder();
            b.AppendLine("; CMR04 Rewind options. Edit with CMR04Rewind.exe or by hand; read at every game start.");
            b.AppendLine();
            b.AppendLine("[Display]");
            b.AppendLine("; 0 = keep the resolution chosen in the game");
            b.AppendLine("Width=" + Width);
            b.AppendLine("Height=" + Height);
            b.AppendLine("; fullscreen, borderless or windowed");
            b.AppendLine("Window=" + Window);
            b.AppendLine();
            b.AppendLine("[Camera]");
            b.AppendLine("; vertical view to keep: original, 16:9, 16:10, 4:3 or an aspect ratio such as 1.6");
            b.AppendLine("FieldOfView=" + FormatAspect(FovAspect));
            b.AppendLine("WidescreenHud=" + (WidescreenHud ? 1 : 0));
            b.AppendLine("; squeeze text as well (turn off if you use narrowed font files from another widescreen patch)");
            b.AppendLine("NarrowText=" + (NarrowText ? 1 : 0));
            b.AppendLine("; chase camera distance (0.6-2) and height (0.5-2.5) multipliers, 1 = original");
            b.AppendLine("ChaseDistance=" + ChaseDistance.ToString("0.0#", Inv));
            b.AppendLine("ChaseHeight=" + ChaseHeight.ToString("0.0#", Inv));
            b.AppendLine("; degrees added to the field of view of each view (-20 to 30)");
            b.AppendLine("FovChase=" + FovChase);
            b.AppendLine("FovCockpit=" + FovCockpit);
            b.AppendLine("FovBumper=" + FovBumper);
            b.AppendLine();
            b.AppendLine("[Distance]");
            b.AppendLine("; grass metres (60-240), objects and detail multipliers (1-2, 1-1.5); 60/1/1 = original");
            b.AppendLine("Grass=" + Grass);
            b.AppendLine("Objects=" + Objects.ToString("0.0#", Inv));
            b.AppendLine("Detail=" + Detail.ToString("0.0#", Inv));
            b.AppendLine();
            b.AppendLine("[SplitScreen]");
            b.AppendLine("Vertical=" + (SplitVertical ? 1 : 0));
            b.AppendLine("ThreeColumns=" + (SplitThree ? 1 : 0));
            b.AppendLine("ArrowsTopRight=" + (ArrowsTopRight ? 1 : 0));
            b.AppendLine();
            b.AppendLine("[Gameplay]");
            b.AppendLine("UnlockAll=" + (UnlockAll ? 1 : 0));
            b.AppendLine("; original, random, 4wd, 2wd, groupb, bonus");
            b.AppendLine("QuickRaceClass=" + QuickRaceClass);
            b.AppendLine("; start at the title screen (no logo videos and legal screens)");
            b.AppendLine("SkipIntros=" + (SkipIntros ? 1 : 0));
            b.AppendLine("; Alt+F4 (or closing the window) quits the game");
            b.AppendLine("AltF4=" + (AltF4 ? 1 : 0));
            b.AppendLine();
            b.AppendLine("[Overlay]");
            b.AppendLine("; in-game menu for the options that need no restart: key F1-F12, or Back + Start on a controller");
            b.AppendLine("Enabled=" + (Overlay ? 1 : 0));
            b.AppendLine("Key=" + OverlayKey);
            b.AppendLine();
            b.AppendLine("[Performance]");
            b.AppendLine("; monitor over the game: off, compact or full; the key (F1-F12 or none) shows the next one");
            b.AppendLine("Monitor=" + Monitor);
            b.AppendLine("Key=" + MonitorKey);
            b.AppendLine("; auto, topleft, topright, bottomleft or bottomright");
            b.AppendLine("Position=" + MonitorPosition);
            b.AppendLine();
            b.AppendLine("[HUD]");
            b.AppendLine("Speedometer=" + (HudSpeedo ? 1 : 0));
            b.AppendLine("TimeBox=" + (HudTime ? 1 : 0));
            b.AppendLine("ProgressBar=" + (HudBar ? 1 : 0));
            b.AppendLine("PaceNotes=" + (HudNotes ? 1 : 0));
            b.AppendLine("; key that hides and shows the whole HUD in a race: F1-F12 or none");
            b.AppendLine("HideKey=" + HudKey);
            b.AppendLine();
            b.AppendLine("[Graphics]");
            b.AppendLine("; use the files of Rewind\\HD (HD textures built from your own DiRT Rally 2.0) in place of the game's");
            b.AppendLine("HdTextures=" + (HdTextures ? 1 : 0));
            b.AppendLine();
            b.AppendLine("[Online]");
            b.AppendLine("; Internet matches become lobbies opened with a code, which also works as the address in Fixed server");
            b.AppendLine("Enabled=" + (Online ? 1 : 0));
            b.AppendLine("; the game's Internet list shows the matches of cmr04.com");
            b.AppendLine("Community=" + (Community ? 1 : 0));
            b.AppendLine("; address of another lobby service (online\\worker.js in the source code); empty = the usual one");
            b.AppendLine("Service=" + Service);
            b.AppendLine();
            b.AppendLine("[Fixes]");
            b.AppendLine("FinishBoxPerPlayer=" + (FinishBoxFix ? 1 : 0));
            b.AppendLine();
            b.AppendLine("[Controller]");
            b.AppendLine("; Xbox and DualSense controllers as gamepads with separate triggers and vibration");
            b.AppendLine("XInput=" + (XInput ? 1 : 0));
            b.AppendLine("; stick deadzone % (0-40), steering curve (1 = linear, up to 3 = finer near the centre)");
            b.AppendLine("Deadzone=" + Deadzone);
            b.AppendLine("SteeringCurve=" + SteeringCurve.ToString("0.0#", Inv));
            b.AppendLine("TriggerDeadzone=" + TriggerDeadzone);
            b.AppendLine("; half = released triggers rest at the centre of their axis (what the game expects)");
            b.AppendLine("TriggerRange=" + TriggerRange);
            b.AppendLine("; start past the game's own deadzones on sticks and triggers");
            b.AppendLine("SkipGameDeadzone=" + (SkipGameDeadzone ? 1 : 0));
            b.AppendLine("; vibration strength % (0 = off)");
            b.AppendLine("Vibration=" + Vibration);
            b.AppendLine("; Start also acts as Esc (pause)");
            b.AppendLine("StartPauses=" + (StartPauses ? 1 : 0));
            return b.ToString();
        }

        public static string FormatAspect(double a)
        {
            if (a <= 0) return "original";
            if (Math.Abs(a - 16.0 / 9) < 0.001) return "16:9";
            if (Math.Abs(a - 1.6) < 0.001) return "16:10";
            if (Math.Abs(a - 4.0 / 3) < 0.001) return "4:3";
            return a.ToString("0.0000", Inv);
        }

        public static double ParseAspect(string s, double def)
        {
            if (string.IsNullOrWhiteSpace(s)) return def;
            s = s.Trim();
            if (s.Equals("original", StringComparison.OrdinalIgnoreCase)) return 0;
            int c = s.IndexOf(':');
            double a, b;
            if (c > 0 && double.TryParse(s.Substring(0, c), NumberStyles.Float, Inv, out a) &&
                double.TryParse(s.Substring(c + 1), NumberStyles.Float, Inv, out b) && a > 0 && b > 0)
                return a / b;
            return double.TryParse(s.Replace(',', '.'), NumberStyles.Float, Inv, out a) && a >= 1 && a <= 4 ? a : def;
        }

        static double Clamp(double v, double lo, double hi) { return v < lo ? lo : v > hi ? hi : v; }
    }

    // Minimal INI reader: sections, key=value, ';' comments. Keys are case-insensitive.
    class Ini
    {
        readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static Ini Read(string path) { return Parse(File.ReadAllText(path)); }

        // Takes over the values that changed between two versions of a file.
        public void Apply(Ini before, Ini after)
        {
            foreach (var v in after.values)
            {
                string old;
                if (!before.values.TryGetValue(v.Key, out old) || old != v.Value) values[v.Key] = v.Value;
            }
        }

        public static Ini Parse(string text)
        {
            var ini = new Ini();
            string section = "";
            foreach (string raw in text.Split('\n'))
            {
                string line = raw;
                int sc = line.IndexOf(';');
                if (sc >= 0) line = line.Substring(0, sc);
                line = line.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("[") && line.EndsWith("]")) { section = line.Substring(1, line.Length - 2).Trim(); continue; }
                int eq = line.IndexOf('=');
                if (eq > 0) ini.values[section + "/" + line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return ini;
        }

        public string Str(string sec, string key, string def)
        {
            string v;
            return values.TryGetValue(sec + "/" + key, out v) ? v : def;
        }

        public int Int(string sec, string key, int def)
        {
            int v;
            return int.TryParse(Str(sec, key, null), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        public double Num(string sec, string key, double def)
        {
            double v;
            string s = Str(sec, key, null);
            return s != null && double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        public bool Bool(string sec, string key, bool def)
        {
            string s = Str(sec, key, null);
            if (s == null) return def;
            s = s.ToLowerInvariant();
            return !(s == "0" || s == "false" || s == "off" || s == "no");
        }
    }
}
