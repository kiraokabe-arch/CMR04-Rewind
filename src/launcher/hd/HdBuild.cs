using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Rewind.Hd
{
    sealed class HdRule
    {
        public string Pattern, Recipe;
        public List<string> Args = new List<string>();
        public Dictionary<string, string> Opts = new Dictionary<string, string>();
        public int Line;

        public string Opt(string key, string fallback) { string v; return Opts.TryGetValue(key, out v) ? v : fallback; }
        public double Number(string key, double fallback) { string v; return Opts.TryGetValue(key, out v) ? double.Parse(v, CultureInfo.InvariantCulture) : fallback; }
    }

    // A map file: which DR2 texture goes on which CMR04 slot, and how. One rule per line, the
    // first matching rule wins. tools/hd/build.py (the reference implementation, used to write
    // and preview the maps) documents the format.
    sealed class HdMap
    {
        static readonly string[] Recipes = { "keep", "upscale", "blend", "impostor", "canopy", "tufts" };
        public string Location = "", Folder = "";
        public List<string> Stages = new List<string>();
        public int Scale = 4;
        public readonly List<HdRule> Rules = new List<HdRule>();
        public readonly Dictionary<string, List<string>> Pools = new Dictionary<string, List<string>>();
        public HdRule Cutout;
        readonly Dictionary<string, string[]> presets = new Dictionary<string, string[]>();
        readonly Func<string, string> text;

        // text: the contents of a map file by name.
        public HdMap(string name, Func<string, string> text) { this.text = text; Read(name); }

        void Read(string name)
        {
            int n = 0;
            foreach (string line in text(name).Split('\n'))
            {
                n++;
                string[] words = line.Split(';')[0].Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 0) continue;
                if (words[0] == "preset") { presets[words[1]] = words.Skip(2).ToArray(); continue; }
                if (words[0] == "include") { Read(words[1]); continue; }
                var all = new List<string>();
                foreach (string w in words)
                {
                    if (!w.StartsWith("@")) { all.Add(w); continue; }
                    if (!presets.ContainsKey(w.Substring(1))) throw new InvalidDataException(name + ":" + n + ": preset " + w.Substring(1) + " is not defined");
                    all.AddRange(presets[w.Substring(1)]);
                }
                words = all.ToArray();
                if (words[0] == "location") Location = words[1];
                else if (words[0] == "folder") Folder = words[1];
                else if (words[0] == "pool") Pools[words[1]] = words.Skip(2).Select(w => w.ToLowerInvariant()).ToList();
                else if (words[0] == "cutout") Cutout = Rule("", words.Skip(1).ToArray(), n);
                else if (words[0] == "stages") Stages.AddRange(words.Skip(1));
                else if (words[0] == "as") { Folder = words[1]; Stages = words.Skip(2).ToList(); }  // the rules read so far, for other stages
                else if (words[0] == "scale") Scale = int.Parse(words[1]);
                else if (words.Length >= 2 && Recipes.Contains(words[1])) Rules.Add(Rule(words[0].ToUpperInvariant(), words.Skip(1).ToArray(), Rules.Count + 1));
                else throw new InvalidDataException(name + ":" + n + ": unknown rule: " + line.Trim());
            }
        }

        static HdRule Rule(string pattern, string[] words, int line)
        {
            var r = new HdRule { Pattern = pattern, Recipe = words[0], Line = line };
            foreach (string w in words.Skip(1))
            {
                int eq = w.IndexOf('=');
                if (eq < 0) r.Args.Add(w); else r.Opts[w.Substring(0, eq)] = w.Substring(eq + 1);
            }
            return r;
        }

        public HdRule Find(string slot)
        {
            slot = slot.ToUpperInvariant();
            return Rules.FirstOrDefault(r => Match(slot, r.Pattern)) ?? new HdRule { Recipe = "keep" };
        }

        // Shell-style patterns: * any run, ? any character, [a-c] one of a set.
        public static bool Match(string s, string p) { return Match(s, 0, p, 0); }

        static bool Match(string s, int si, string p, int pi)
        {
            for (; pi < p.Length; pi++, si++)
            {
                if (p[pi] == '*')
                {
                    for (int k = si; k <= s.Length; k++) if (Match(s, k, p, pi + 1)) return true;
                    return false;
                }
                if (si >= s.Length) return false;
                int close = p[pi] == '[' ? p.IndexOf(']', pi + 2) : -1;
                if (close > 0)
                {
                    bool hit = false;
                    for (int k = pi + 1; k < close; k++)
                        if (k + 2 < close && p[k + 1] == '-') { hit |= s[si] >= p[k] && s[si] <= p[k + 2]; k += 2; } else hit |= s[si] == p[k];
                    if (!hit) return false;
                    pi = close;
                }
                else if (p[pi] != '?' && p[pi] != s[si]) return false;
            }
            return si == s.Length;
        }
    }

    // Rebuilds the textures of the stages of one map file.
    sealed class HdBuilder : IDisposable
    {
        readonly HdMap map;
        readonly Dr2Location location;
        readonly string materialsPath;
        readonly Dictionary<string, double[]> materials = new Dictionary<string, double[]>();  // DR2 texture -> r, g, b, seam, bands
        readonly Dictionary<string, List<string>> pools = new Dictionary<string, List<string>>();
        readonly Dictionary<string, Pic> cells = new Dictionary<string, Pic>();
        readonly Dictionary<string, List<Pic>> sprites = new Dictionary<string, List<Pic>>();
        readonly Dictionary<string, object[]> done = new Dictionary<string, object[]>();  // slot + hash of the original -> file, offset, size (null: kept)
        readonly object large = new object();
        long cellBytes;
        public readonly Dictionary<string, int> Stats = new Dictionary<string, int>();

        public HdBuilder(HdMap map, string dr2Dir, string cacheDir)
        {
            this.map = map;
            location = new Dr2Location(dr2Dir, map.Location, cacheDir);
            materialsPath = Path.Combine(cacheDir, map.Location + ".materials.txt");
            if (File.Exists(materialsPath))
                foreach (string[] v in File.ReadAllLines(materialsPath).Select(l => l.Split('\t')).Where(v => v.Length == 6))
                    materials[v[0]] = v.Skip(1).Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        }

        public void Dispose() { location.Dispose(); }

        Exception Bad(int line, string what) { return new InvalidDataException("map rule " + line + ": " + what); }

        string Key(string name, int line)
        {
            string key = location.Find(name);
            if (key == null) throw Bad(line, "DR2 texture \"" + name + "\" not found in " + map.Location);
            return key;
        }

        // A DR2 texture (or a picture made from them) as the cell of a tile so many texels wide.
        // The large originals are not kept: only the sizes that are used.
        Func<int, Pic> Cells(string name, Func<Pic> source)
        {
            return period =>
            {
                lock (cells)
                {
                    Pic c;
                    string key = name + "|" + period;
                    if (cells.TryGetValue(key, out c)) return c;
                    if (cellBytes > 160 << 20) { cells.Clear(); cellBytes = 0; }
                    cells[key] = c = Recipes.Cell(source(), period);
                    cellBytes += c.D.Length;
                    return c;
                }
            };
        }

        Func<int, Pic> Cells(string key) { return Cells(key, () => location.Image(key)); }

        // The cut-outs of a DR2 foliage atlas, largest first.
        List<Pic> Sprites(string name, int line)
        {
            lock (sprites)
            {
                List<Pic> cuts;
                if (!sprites.TryGetValue(name, out cuts)) sprites[name] = cuts = Recipes.Sprites(location.Image(Key(name, line)).Rgba());
                return cuts;
            }
        }

        List<Pic> Picked(HdRule rule)
        {
            List<Pic> cuts = Sprites(rule.Args[0].StartsWith("carpet:") ? rule.Args[0].Substring(7) : rule.Args[0], rule.Line);
            return rule.Opts.ContainsKey("sprites") ? rule.Opts["sprites"].Split(',').Select(i => cuts[int.Parse(i)]).ToList() : cuts.Take(6).ToList();
        }

        // -> r, g, b, seam, bands of a DR2 texture. seam: how much more its opposite edges differ
        // than neighbouring texels do (about 1 when it repeats, more for the atlas of an object).
        // bands: how far the colour of a strip across it is from the whole (a road with its verges).
        static double[] Material(Pic image)
        {
            Pic rgb = image.Rgb(), grey = rgb.Luma().Resize(256, 256, Filter.Box);
            int[] mean = rgb.MeanColour();
            double seam = 0;
            for (int dir = 0; dir < 2; dir++)
            {
                var steps = new double[256];  // [0]: across the edge
                for (int i = 0; i < 256; i++)
                    for (int k = 0; k < 256; k++)
                    {
                        int a = dir == 0 ? k * 256 + i : i * 256 + k, b = dir == 0 ? k * 256 + (i + 255) % 256 : (i + 255) % 256 * 256 + k;
                        steps[i] += Math.Abs(grey.D[a] - grey.D[b]) / 256.0;
                    }
                seam = Math.Max(seam, steps[0] / (steps.Skip(1).OrderBy(v => v).ElementAt(127) + 0.5));
            }
            Pic small = rgb.Resize(8, 8, Filter.Box);
            int bands = 0;
            foreach (Pic strips in new[] { small.Resize(8, 1, Filter.Box), small.Resize(1, 8, Filter.Box) })
                for (int i = 0; i < 24; i++) bands = Math.Max(bands, Math.Abs(strips.D[i] - mean[i % 3]));
            return new[] { mean[0], mean[1], mean[2], Math.Round(seam, 2), (double)bands };
        }

        // The DR2 texture of a pool whose overall colour is closest to the slot's: grey for grey,
        // tan for tan, green for green, so a slot gets the material it shows.
        string Pick(string pool, Pic orig, int line)
        {
            List<string> names;
            lock (pools)
            {
                if (!map.Pools.ContainsKey(pool)) throw Bad(line, "pool \"" + pool + "\" is not defined");
                if (!pools.TryGetValue(pool, out names))
                {
                    List<string> wanted = map.Pools[pool].Where(g => !g.StartsWith("!")).ToList(), unwanted = map.Pools[pool].Where(g => g.StartsWith("!")).Select(g => g.Substring(1)).ToList();
                    Func<string, string> bare = n => n.Contains('.') ? n.Substring(0, n.LastIndexOf('.')) : n;
                    names = location.Textures.Keys.Where(n => wanted.Any(g => HdMap.Match(bare(n), g)) && !unwanted.Any(g => HdMap.Match(bare(n), g))).OrderBy(n => n, StringComparer.Ordinal).ToList();
                    bool fresh = false;
                    foreach (string n in names.Where(n => !materials.ContainsKey(n))) { materials[n] = Material(location.Image(n)); fresh = true; }
                    if (fresh) File.WriteAllLines(materialsPath, materials.Select(m => m.Key + "\t" + string.Join("\t", m.Value.Select(v => v.ToString(CultureInfo.InvariantCulture)))));
                    // what covers a surface: it repeats and it is one material from edge to edge
                    pools[pool] = names = names.Where(n => materials[n][3] <= 2.5 && materials[n][4] <= 12).ToList();
                    if (names.Count == 0) throw Bad(line, "pool \"" + pool + "\" has no repeating DR2 texture in " + map.Location);
                }
            }
            Func<double, double, double, double[]> signature = (r, g, b) => { double t = r + g + b + 1e-6; return new[] { r / t, g / t, b / t, t / 765 }; };
            int[] c = orig.Rgb().MeanColour();
            double[] want = signature(c[0], c[1], c[2]);
            string best = null;
            double least = double.MaxValue;
            foreach (string n in names)
            {
                double[] m = materials[n], have = signature(m[0], m[1], m[2]);
                double d = 3 * (Math.Abs(want[0] - have[0]) + Math.Abs(want[1] - have[1]) + Math.Abs(want[2] - have[2])) + 0.35 * Math.Abs(want[3] - have[3]);
                if (d < least) { least = d; best = n; }
            }
            return best.Contains('.') ? best.Substring(0, best.LastIndexOf('.')) : best;
        }

        // Part of the picture is see-through. (A surface whose alpha only goes half-way down is
        // not cut out: there the alpha says how wet or glossy it is.)
        static bool IsCutout(Pic alpha)
        {
            int[] h = alpha.Histogram();
            return h.Take(32).Sum() > 0.25 * alpha.D.Length && h.Skip(240).Sum() > 0.02 * alpha.D.Length;
        }

        // Thin strokes standing on the bottom edge: grass, reeds, dry stalks.
        static bool IsStalks(Pic alpha)
        {
            Pic solid = alpha.Threshold(128);
            int w = solid.W, h = solid.H, band = Math.Max(1, h / 6);
            int cover = solid.Count255(), core = solid.Rank(5, false).Count255(), top = solid.Crop(0, 0, w, band).Count255(), bottom = solid.Crop(0, h - band, w, h).Count255();
            if (!(core < 0.2 * cover && bottom > 0.04 * w * band && bottom > 1.5 * top)) return false;
            // and the strokes are upright: a texel has one above it more often than one beside it
            // (the twigs and leaves of a bush go every way)
            return Pic.Multiply(solid, solid.Offset(0, 1)).Count255() > 1.105 * Pic.Multiply(solid, solid.Offset(1, 0)).Count255();
        }

        // Line art (bare twigs, a net, single stalks): hardly any texel is part of a solid 2x2
        // block. A recipe that draws leaves has nothing to hold on to there.
        static bool IsLines(Pic alpha)
        {
            Pic solid = alpha.Threshold(128);
            int strip = Recipes.Strip(alpha);
            if (strip > 0) solid.FillRect(0, 0, strip, solid.H, 0);
            Pic corner = Pic.Multiply(Pic.Multiply(solid, solid.Offset(-1, 0)), Pic.Multiply(solid.Offset(0, -1), solid.Offset(-1, -1)));
            Pic block = Pic.Lighter(Pic.Lighter(corner, corner.Offset(1, 0)), Pic.Lighter(corner.Offset(0, 1), corner.Offset(1, 1)));
            return block.Count255() < 0.5 * solid.Count255();
        }

        // -> the new DDS, or null to keep the original; recipe: what was done.
        byte[] Convert(string slot, byte[] blob, out string recipe)
        {
            HdRule rule = map.Find(slot);
            recipe = rule.Recipe;
            string whiten = rule.Opt("whiten", "");  // kept when the recipe is changed below
            if (recipe == "keep") return null;
            int w, h, mips;
            bool hasAlpha = Dds.Info(blob, out w, out h, out mips) != "DXT1";
            Pic orig = Dds.Decode(blob), alpha0 = orig.Alpha();
            int least, most;
            alpha0.Extrema(out least, out most);
            bool holes = !hasAlpha && least < 128;  // a DXT1 texture can have holes as well: railings, people, the stays of a lamp
            if (holes && most < 128) { recipe = "keep"; return null; }  // nothing but a hole: a wall nobody is to see
            if ((recipe == "blend" || recipe == "canopy") && (hasAlpha || holes && recipe == "blend") && IsCutout(alpha0))
            {
                if (map.Cutout != null && rule.Opt("stalks", "1") != "0" && IsStalks(alpha0)) rule = map.Cutout;  // a card of stalks, whatever its name says
                else if (recipe == "blend" || IsLines(alpha0)) rule = new HdRule { Recipe = "upscale", Opts = { { "scale", "2" } } };  // an object cut out of a surface, or twigs
                recipe = rule.Recipe;
            }
            int scale = (int)rule.Number("scale", map.Scale), line = rule.Line;
            int seed = 0;
            using (var sha = SHA1.Create()) { byte[] d = sha.ComputeHash(Encoding.UTF8.GetBytes(slot)); seed = d[0] << 16 | d[1] << 8 | d[2]; }
            holes &= recipe == "blend" || recipe == "upscale";
            if (holes) orig = Recipes.Bleed(orig.Rgb(), alpha0, 2).WithAlpha(alpha0);  // black, under the holes, would darken their edges
            Pic made;
            lock (orig.W * orig.H * scale * scale >= 2048 * 2048 ? large : new object())  // the largest one at a time: they take hundreds of MB each
            {
                if (recipe == "blend")
                {
                    Func<int, Pic> colour, normal = null;
                    string source = rule.Args[0];
                    if (source.StartsWith("carpet:"))
                    {   // foliage seen from above: a carpet of DR2 leaf clusters as the material
                        int side = Math.Max(orig.W, orig.H) * scale;
                        double leaf = rule.Number("leaf", 10) * scale;
                        List<Pic> picked = Picked(rule);
                        colour = Cells(source + "|" + rule.Opt("sprites", "") + "|" + side + "|" + leaf, () => Recipes.Carpet(picked, leaf, side));
                    }
                    else
                    {
                        if (source.StartsWith("pool:")) source = Pick(source.Substring(5), orig, line);
                        colour = Cells(Key(source, line));
                        string n = source.EndsWith("_d") ? source.Substring(0, source.Length - 2).ToLowerInvariant() + "_n.tga" : "";
                        if (location.Textures.ContainsKey(n)) normal = Cells(n);
                    }
                    made = Recipes.Blend(orig.Rgb(), scale, colour, normal, rule.Number("repeat", 1), rule.Number("crossover", 0.4), rule.Number("strength", 1),
                                         rule.Number("relief", 0.5), rule.Number("reach", 0), rule.Opt("clean", "0") == "1");
                    if (hasAlpha) made = made.WithAlpha(Recipes.Gloss(alpha0, made.W, made.H));  // the slot's own alpha (gloss or cut-out) is kept
                    else if (holes) made = made.WithAlpha(alpha0.Resize(made.W, made.H, Filter.Lanczos));
                }
                else if (recipe == "tufts")
                    made = Recipes.Tufts(orig, scale, Picked(rule), rule.Number("size", 0.25), rule.Number("density", 1), rule.Number("match", 1), seed);
                else if (recipe == "canopy")
                    made = Recipes.Canopy(orig, scale, Picked(rule), rule.Number("leaf", 12) * scale, rule.Opts.ContainsKey("bark") ? Cells(Key(rule.Opts["bark"], line)) : null,
                                          rule.Number("density", 1), rule.Opt("wood", "1") == "1", rule.Number("crossover", 1), seed, rule.Opt("pale", "1") == "1");
                else if (recipe == "upscale") made = Recipes.Upscale(hasAlpha || holes ? orig : orig.Rgb(), scale);
                else throw Bad(line, "recipe " + recipe + " is not available in the launcher");
                if ((recipe == "canopy" || recipe == "tufts") && made.Alpha().Covered() < 0.4 * alpha0.Covered())
                {   // the plant recipe lost most of the picture (not a plant after all): enlarge it instead
                    recipe = "upscale";
                    made = Recipes.Upscale(orig, 2);
                }
                if (whiten == "v" || whiten == "h") made = Recipes.Whiten(made, Math.Max(1, made.W / orig.W), whiten == "h");
                return Dds.Encode(made, blob, holes);
            }
        }

        // Reads <game>\Data\Tracks\<folder>\<stage>.TBF and writes the rebuilt one under outRoot.
        // progress: textures done, of how many. cancelled: asked now and then; true stops the work.
        public void Stage(string gameDir, string outRoot, string stage, Action<int, int> progress, Func<bool> cancelled)
        {
            string rel = Path.Combine("Data", "Tracks", map.Folder, stage + ".TBF"), target = Path.Combine(outRoot, rel), temp = target + ".tmp";
            var src = new BigFile(Path.Combine(gameDir, rel));
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            int count = src.Names.Count, threads = Math.Max(1, Math.Min(Environment.ProcessorCount - 1, 8));
            bool stopped = false;
            var fresh = new List<KeyValuePair<string, object[]>>();
            using (var sha = SHA1.Create())
            using (var writer = new BigFile.Writer(temp, src.Names, src.Signature, src.Align))
            {
                for (int first = 0; first < count && !stopped; first += threads * 2)
                {
                    int n = Math.Min(threads * 2, count - first);
                    byte[][] blobs = new byte[n][], made = new byte[n][];
                    string[] keys = new string[n], recipes = new string[n];
                    for (int i = 0; i < n; i++)
                    {
                        blobs[i] = src.Read(first + i);
                        keys[i] = Path.GetFileNameWithoutExtension(src.Names[first + i]) + "|" + BitConverter.ToString(sha.ComputeHash(blobs[i]));
                    }
                    try
                    {
                        Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = threads }, i =>
                        {
                            object[] before;
                            lock (done) done.TryGetValue(keys[i], out before);
                            if (before == null) made[i] = Convert(keys[i].Substring(0, keys[i].IndexOf('|')), blobs[i], out recipes[i]);
                            else
                            {
                                recipes[i] = (string)before[3];
                                if (before[0] == null) return;
                                made[i] = new byte[(int)before[2]];
                                using (var f = new FileStream((string)before[0], FileMode.Open, FileAccess.Read, FileShare.Read)) { f.Position = (long)before[1]; f.Read(made[i], 0, made[i].Length); }
                            }
                        });
                    }
                    catch (AggregateException e) { throw e.Flatten().InnerExceptions[0]; }
                    for (int i = 0; i < n; i++)
                    {
                        long at = writer.Add(made[i] ?? blobs[i]);
                        fresh.Add(new KeyValuePair<string, object[]>(keys[i], new object[] { made[i] == null ? null : target, at, made[i] == null ? 0 : made[i].Length, recipes[i] }));
                        int seen;
                        Stats.TryGetValue(recipes[i], out seen);
                        Stats[recipes[i]] = seen + 1;
                    }
                    if (progress != null) progress(first + n, count);
                    stopped = cancelled != null && cancelled();
                }
            }
            if (stopped) { File.Delete(temp); return; }
            if (File.Exists(target)) File.Delete(target);
            File.Move(temp, target);
            lock (done) foreach (var f in fresh) done[f.Key] = f.Value;
        }
    }

    // The HD textures as the launcher sees them: countries, whether they are built, building them.
    static class HdTextures
    {
        public sealed class Country
        {
            public string Key;
            public string[] Maps;
        }

        public static readonly Country[] Countries =
        {
            new Country { Key = "spa", Maps = new[] { "spa.map" } }, new Country { Key = "uk", Maps = new[] { "uk.map" } },
            new Country { Key = "gre", Maps = new[] { "gre.map" } }, new Country { Key = "usa", Maps = new[] { "usa.map" } },
            new Country { Key = "jap", Maps = new[] { "jap.map" } }, new Country { Key = "swe", Maps = new[] { "swe.map" } },
            new Country { Key = "aus", Maps = new[] { "aus.map" } }, new Country { Key = "fin", Maps = new[] { "fin.map" } },
            new Country { Key = "test", Maps = new[] { "test1.map", "test2.map", "test3.map", "test4.map", "test5.map", "test6.map" } },
        };

        public static string CacheDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CMR04Rewind", "cache"); } }

        public static string OutRoot(string gameDir) { return Path.Combine(gameDir, "Rewind", "HD"); }

        // The map files travel inside the launcher.
        public static string MapText(string name)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("hd." + name))
            {
                if (s == null) throw new FileNotFoundException("map file " + name + " is not part of this launcher");
                return new StreamReader(s, Encoding.UTF8).ReadToEnd();
            }
        }

        static IEnumerable<string> Files(string root, Country c)
        {
            foreach (string m in c.Maps)
            {
                var map = new HdMap(m, MapText);
                foreach (string stage in map.Stages) yield return Path.Combine(root, "Data", "Tracks", map.Folder, stage + ".TBF");
            }
        }

        // 0: none of the country's stages is built, 1: some, 2: all.
        public static int Built(string gameDir, Country c)
        {
            List<bool> there = Files(OutRoot(gameDir), c).Select(File.Exists).ToList();
            return there.All(t => t) ? 2 : there.Any(t => t) ? 1 : 0;
        }

        public static void Remove(string gameDir, Country c)
        {
            foreach (string f in Files(OutRoot(gameDir), c)) if (File.Exists(f)) File.Delete(f);
        }

        public static bool IsDr2(string dir) { return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "dirtrally2.exe")) && Directory.Exists(Path.Combine(dir, "locations")); }

        // Where Steam has DiRT Rally 2.0 installed (its uninstall entry, then its libraries), or null.
        public static string FindDr2()
        {
            try
            {
                using (RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 690790"))
                {
                    string dir = k == null ? null : k.GetValue("InstallLocation") as string;
                    if (IsDr2(dir)) return dir;
                }
                string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
                string list = steam == null ? null : Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                if (list == null || !File.Exists(list)) return null;
                foreach (string line in File.ReadAllLines(list))
                {
                    string[] q = line.Split('"');  // "path"  "D:\\SteamLibrary"
                    if (q.Length < 4 || q[1] != "path") continue;
                    string dir = Path.Combine(q[3].Replace(@"\\", @"\"), "steamapps", "common", "DiRT Rally 2.0");
                    if (IsDr2(dir)) return dir;
                }
                return null;
            }
            catch (Exception e) when (e is System.Security.SecurityException || e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { return null; }
        }

        // progress: stage, textures done, of how many. Returns false when cancelled.
        public static bool Build(string dr2Dir, string gameDir, Country c, string outRoot, Action<string, int, int> progress, Func<bool> cancelled, Action<string> log, string onlyStage = null)
        {
            foreach (string m in c.Maps)
            {
                var map = new HdMap(m, MapText);
                using (var builder = new HdBuilder(map, dr2Dir, CacheDir))
                {
                    foreach (string stage in map.Stages.Where(s => onlyStage == null || s == onlyStage))
                    {
                        builder.Stage(gameDir, outRoot ?? OutRoot(gameDir), stage, (i, n) => { if (progress != null) progress(stage, i, n); }, cancelled);
                        if (cancelled != null && cancelled()) return false;
                        if (log != null) log(stage + ": " + string.Join(", ", builder.Stats.OrderBy(s => s.Key).Select(s => s.Key + " " + s.Value)));
                    }
                }
                GC.Collect();
            }
            return true;
        }
    }
}
