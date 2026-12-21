using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Rewind.Hd
{
    // Sharp text and HUD, made from the game's own files into Rewind\HD (nothing is shipped).
    // The game draws its interface in a 640x480 space, so on a screen H pixels high every texel of a
    // font or HUD picture covers H/480 pixels. Each picture is written that many times larger, with
    // its original size marked in the DDS header; the core (src/core/features/uitex.cpp) tells the
    // game that size, so everything keeps its place and is drawn about one texel per screen pixel.
    //  - fonts: each glyph is drawn again from Arial (the Windows fonts of the player) in its
    //    original cell, on its baseline, as tall and as wide as the original; a glyph that does not
    //    look like its Arial letter (a segment digit, a symbol) is the original's outline enlarged;
    //  - the big menu digits (the "04"): their outline enlarged and made sharp;
    //  - the words printed in the HUD pictures (Turbo, Water, Oil, x 1000, TIME, SPLIT, Mph, Km/h):
    //    drawn again from Arial Bold where they were;
    //  - the rest of the HUD pictures: enlarged.
    static class SharpInterface
    {
        const string Version = "2";  // a change here makes them again
        static readonly string[] FontFolders = { "fonts" };
        static readonly string[] Pictures = { @"Data\Textures\2p_dial3.dds", @"Data\Textures\led.dds", @"Data\Textures\padlock.dds", @"Data\Osd\CoDriver\*.dds" };
        static readonly string[] HudArchives = { @"Data\Textures\osd_50.big", @"Data\Textures\Misc.big" };
        static readonly string[] DigitArchives = { @"Data\FrontEnd\BigText.big", @"Data\FrontEnd\FrontEnd\BigText.big" };
        // the words printed in HUD pictures, in reading order (rows from the top, then left to right)
        static readonly Dictionary<string, string[]> Words = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "Dial_002.dds", new[] { "x 1000", "Turbo", "Water", "Oil" } },
            { "Dial_003.dds", new[] { "x 1000", "Water", "Oil" } },
            { "split_01.dds", new[] { "TIME", "Mph", "SPLIT", "Km/h", "SPLIT" } },
        };

        // Texels per original texel for a screen this many pixels high.
        public static int ScaleFor(int screenHeight)
        {
            return Math.Max(2, Math.Min(4, (int)Math.Ceiling((screenHeight <= 0 ? 1080 : screenHeight) / 480.0 - 0.01)));
        }

        static string Stamp(int scale) { return Version + " " + scale; }

        // They are there, made by this version for this scale.
        public static bool Made(string gameDir, int scale)
        {
            string stamp = Path.Combine(HdTextures.OutRoot(gameDir), "interface.txt");
            try { return File.Exists(stamp) && File.ReadAllText(stamp).Trim() == Stamp(scale); }
            catch (IOException) { return false; }
        }

        // Makes them unless they are there already. out: where to (default the game's Rewind\HD).
        public static void Make(string gameDir, int scale, string outRoot = null)
        {
            outRoot = outRoot ?? HdTextures.OutRoot(gameDir);
            string stamp = Path.Combine(outRoot, "interface.txt");
            var fonts = new List<string>();
            foreach (string d in FontFolders)
                if (Directory.Exists(Path.Combine(gameDir, d)))
                    fonts.AddRange(Directory.GetFiles(Path.Combine(gameDir, d), "*.dds").Select(f => Relative(gameDir, f)));
            var pictures = new List<string>();
            foreach (string p in Pictures)
            {
                string folder = Path.Combine(gameDir, Path.GetDirectoryName(p));
                if (Directory.Exists(folder)) pictures.AddRange(Directory.GetFiles(folder, Path.GetFileName(p)).Select(f => Relative(gameDir, f)));
            }
            List<string> huds = HudArchives.Where(a => File.Exists(Path.Combine(gameDir, a))).ToList();
            List<string> digits = DigitArchives.Where(a => File.Exists(Path.Combine(gameDir, a))).ToList();
            if (fonts.Count + pictures.Count + huds.Count + digits.Count == 0) return;  // not the whole game: nothing to make
            if (File.Exists(stamp) && File.ReadAllText(stamp).Trim() == Stamp(scale) &&
                fonts.Concat(pictures).Concat(huds).Concat(digits).All(r => File.Exists(Path.Combine(outRoot, r)))) return;
            foreach (string f in fonts)
            {
                string pcf = Path.Combine(gameDir, Path.ChangeExtension(f, ".pcf"));
                byte[] blob = File.ReadAllBytes(Path.Combine(gameDir, f));
                Write(Path.Combine(outRoot, f), File.Exists(pcf) ? Font(blob, File.ReadAllBytes(pcf), scale) : Mark(blob, Outline(Dds.Decode(blob), scale)));
            }
            foreach (string p in pictures)
                Write(Path.Combine(outRoot, p), Convert(Path.GetFileName(p), File.ReadAllBytes(Path.Combine(gameDir, p)), scale, false));
            foreach (string a in huds) Archive(gameDir, outRoot, a, scale, false);
            foreach (string a in digits) Archive(gameDir, outRoot, a, scale, true);
            File.WriteAllText(stamp, Stamp(scale));
        }

        static void Archive(string gameDir, string outRoot, string rel, int scale, bool digits)
        {
            var src = new BigFile(Path.Combine(gameDir, rel));
            string target = Path.Combine(outRoot, rel), temp = target + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            using (var w = new BigFile.Writer(temp, src.Names, src.Signature, src.Align))
                for (int i = 0; i < src.Names.Count; i++)
                {
                    byte[] blob = src.Read(i);
                    w.Add(IsDds(blob) ? Convert(src.Names[i], blob, scale, digits) : blob);
                }
            Replace(temp, target);
        }

        static string Relative(string root, string path) { return path.Substring(root.TrimEnd('\\').Length + 1); }
        static bool IsDds(byte[] b) { return b.Length > 128 && b[0] == 'D' && b[1] == 'D' && b[2] == 'S' && b[3] == ' '; }

        static void Write(string target, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.WriteAllBytes(target + ".tmp", data);
            Replace(target + ".tmp", target);
        }

        static void Replace(string temp, string target)
        {
            if (File.Exists(target)) File.Delete(target);
            File.Move(temp, target);
        }

        // ---- one picture

        public static byte[] Convert(string name, byte[] blob, int k, bool digits)
        {
            Pic im = Dds.Decode(blob);
            Pic made = digits ? Outline(im, k) : Enlarge(im, k);
            string[] words;
            if (!digits && Words.TryGetValue(name, out words)) made = Relabel(im, made, k, words);
            return Mark(blob, made);
        }

        // Encoded with as many mip levels as the original (usually one), its size in the header.
        static byte[] Mark(byte[] blob, Pic made)
        {
            int w, h, mips;
            Dds.Info(blob, out w, out h, out mips);
            byte[] o = Dds.Encode(made, blob, false, Math.Max(1, mips), true);
            o[0x20] = (byte)'R'; o[0x21] = (byte)'W'; o[0x22] = (byte)'U'; o[0x23] = (byte)'I';
            Array.Copy(BitConverter.GetBytes(w), 0, o, 0x24, 4);
            Array.Copy(BitConverter.GetBytes(h), 0, o, 0x28, 4);
            return o;
        }

        // A HUD picture: enlarged, the softening of the enlargement taken back; soft edges stay soft.
        static Pic Enlarge(Pic im, int k)
        {
            int w = im.W * k, h = im.H * k, least, most;
            Pic alpha = im.Alpha();
            alpha.Extrema(out least, out most);
            Pic rgb = least < 255 ? Recipes.Bleed(im.Rgb(), alpha, 2) : im.Rgb();
            return rgb.Resize(w, h, Filter.Lanczos).Unsharp(k * 0.7, 70, 2).WithAlpha(alpha.Resize(w, h, Filter.Lanczos));
        }

        static Pic Edge(Pic big, double centre, double ramp) { return big.Point(v => (int)Math.Max(0, Math.Min(255, (v - centre) * ramp + 128))); }

        // Shapes drawn in the alpha (letters, digits): the outline enlarged, its steps smoothed away,
        // the edge made sharp again (about one texel wide), as heavy as before.
        static Pic OutlineAlpha(Pic alpha, int k)
        {
            double want = alpha.Mean()[0], ramp = Math.Max(1.5, 1.05 * k), lo = 30, hi = 225;
            Pic big = alpha.Resize(alpha.W * k, alpha.H * k, Filter.Bicubic).Blur(k * 0.5);
            for (int i = 0; i < 14; i++)
            {   // the edge where the shapes, shrunk back, cover as much as the original's
                double centre = (lo + hi) / 2, got = Edge(big, centre, ramp).Resize(alpha.W, alpha.H, Filter.Box).Mean()[0];
                if (got > want) lo = centre; else hi = centre;
            }
            return Edge(big, (lo + hi) / 2, ramp);
        }

        static Pic Colour(Pic im, int k)
        {
            Pic rgb = im.Rgb();
            return rgb.D.Min() == 255 ? Pic.Solid(im.W * k, im.H * k, 255, 255, 255) : Recipes.Bleed(rgb, im.Alpha(), 2).Resize(im.W * k, im.H * k, Filter.Lanczos);
        }

        static Pic Outline(Pic im, int k) { return Colour(im, k).WithAlpha(OutlineAlpha(im.Alpha(), k)); }

        // ---- fonts

        struct Glyph { public int X, Y, W, H; public string Text; }

        // The glyphs of a .pcf file: x, y, w, h in texels of the sheet and the character.
        static List<Glyph> Glyphs(byte[] pcf)
        {
            var list = new List<Glyph>();
            int count = BitConverter.ToInt32(pcf, 4), at = 24 + 512;
            Encoding cp = Encoding.GetEncoding(1252);
            for (int i = 0; i < count && at + 16 * i + 9 <= pcf.Length; i++)
            {
                int o = at + 16 * i;
                var g = new Glyph { X = BitConverter.ToInt16(pcf, o), Y = BitConverter.ToInt16(pcf, o + 2), W = BitConverter.ToInt16(pcf, o + 4), H = BitConverter.ToInt16(pcf, o + 6) };
                g.Text = cp.GetString(new[] { pcf[o + 8] });
                if (g.W > 0 && g.H > 0 && g.X >= 0 && g.Y >= 0 && g.W < 256 && g.H < 256) list.Add(g);
            }
            return list;
        }

        // Ink box of a glyph in its cell (alpha over half), or null.
        static Rectangle? Ink(Pic alpha, Glyph g)
        {
            int l = int.MaxValue, t = int.MaxValue, r = -1, b = -1;
            for (int y = 0; y < g.H && g.Y + y < alpha.H; y++)
                for (int x = 0; x < g.W && g.X + x < alpha.W; x++)
                    if (alpha.D[(g.Y + y) * alpha.W + g.X + x] >= 128) { l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y); }
            return r < 0 ? (Rectangle?)null : new Rectangle(l, t, r - l + 1, b - t + 1);
        }

        const float Em = 200;  // the size the outlines are read at

        static GraphicsPath Shape(string text, FontFamily family, FontStyle style)
        {
            var p = new GraphicsPath();
            p.AddString(text, family, (int)style, Em, new PointF(0, 0), StringFormat.GenericTypographic);
            return p;
        }

        static byte[] Font(byte[] blob, byte[] pcf, int k)
        {
            Pic sheet = Dds.Decode(blob), alpha = sheet.Alpha();
            List<Glyph> glyphs = Glyphs(pcf);
            Pic enlarged = OutlineAlpha(alpha, k), drawn;
            using (var family = new FontFamily("Arial")) drawn = DrawFont(alpha, glyphs, k, family, FontStyle.Regular, enlarged);
            return Mark(blob, Colour(sheet, k).WithAlpha(drawn ?? enlarged));
        }

        // The sheet with every glyph drawn from the font, or null if the font does not fit it.
        static Pic DrawFont(Pic alpha, List<Glyph> glyphs, int k, FontFamily family, FontStyle style, Pic enlarged)
        {
            if (!family.IsStyleAvailable(style)) return null;
            float ascent = Em * family.GetCellAscent(style) / family.GetEmHeight(style);
            // the height of capitals (or digits) and the baseline, from the original
            List<Glyph> models = glyphs.Where(g => g.Text == "H").Concat(glyphs.Where(g => g.Text == "0")).ToList();
            if (models.Count == 0) return null;
            Glyph model = models[0];
            Rectangle? modelInk = Ink(alpha, model);
            if (modelInk == null || modelInk.Value.Height < 4) return null;
            int baseline = modelInk.Value.Bottom;  // rows from the top of the cell
            RectangleF capital;
            using (GraphicsPath p = Shape(model.Text, family, style)) capital = p.GetBounds();
            // the weight: the outline is drawn as much bolder as the upright of the original is wider
            // than Arial's (CMR04's Helvetica is between Arial and Arial Bold)
            Rectangle mo = modelInk.Value;
            double place = model.Text == "H" ? 0.25 : 0.5, stem = 0;
            for (int d = -1; d <= 1; d++)
            {
                int row = model.Y + mo.Top + (int)(place * mo.Height) + d;
                for (int x = mo.Left; x < mo.Left + (mo.Width + 1) / 2; x++) stem += alpha.D[row * alpha.W + model.X + x] / 255.0 / 3;
            }
            double arialStem = Stem(model.Text, family, style, ascent, capital, place);
            float stemBold = 0;  // the weight from the uprights, a first guess
            for (int i = 0; i < 3; i++)
                stemBold = (float)Math.Max(0, Math.Min(stem * k - arialStem * (mo.Height * k - stemBold) / (ascent - capital.Top), mo.Height * k * 0.15));
            var ink = new Rectangle?[glyphs.Count];
            for (int i = 0; i < glyphs.Count; i++) ink[i] = Ink(alpha, glyphs[i]);
            int W = alpha.W * k, H = alpha.H * k;
            var keep = new bool[glyphs.Count];  // glyphs left to the original's outline

            // The sheet drawn with the outline this much bolder (texels of the new sheet).
            Func<float, Pic> render = bold =>
            {
                float scale = (mo.Height * k - bold) / (ascent - capital.Top);  // texels of the new sheet per unit of the outline
                // one width factor for the whole font: how much wider or narrower its letters are than Arial's
                var ratios = new List<double>();
                for (int i = 0; i < glyphs.Count; i++)
                {
                    if (ink[i] == null || ink[i].Value.Width < 3 || !char.IsLetterOrDigit(glyphs[i].Text[0])) continue;
                    using (GraphicsPath p = Shape(glyphs[i].Text, family, style))
                    {
                        RectangleF b = p.GetBounds();
                        if (b.Width > 0) ratios.Add((ink[i].Value.Width * k - bold) / (b.Width * scale));
                    }
                }
                if (ratios.Count < 5) return null;
                ratios.Sort();
                double widen = ratios[ratios.Count / 2];
                const int ss = 4;  // drawn 4 times finer, then reduced: smooth edges
                using (var bmp = new Bitmap(W * ss, H * ss, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (Graphics gr = Graphics.FromImage(bmp))
                    {
                        gr.SmoothingMode = SmoothingMode.AntiAlias;
                        gr.Clear(Color.Transparent);
                        for (int i = 0; i < glyphs.Count; i++)
                        {
                            Glyph g = glyphs[i];
                            if (ink[i] == null || string.IsNullOrWhiteSpace(g.Text)) { keep[i] = true; continue; }
                            Rectangle o = ink[i].Value;
                            using (GraphicsPath p = Shape(g.Text, family, style))
                            {
                                RectangleF b = p.GetBounds();
                                if (b.Width <= 0) { keep[i] = true; continue; }
                                // as wide as the original letter, within a third of the font's own proportion
                                double fit = (o.Width * k - bold) / (b.Width * scale);
                                float sx = (float)(scale * Math.Max(widen * 0.67, Math.Min(widen * 1.33, fit))), sy = scale;
                                sx = Math.Min(sx, (g.W * k - 1 - bold) / b.Width);
                                // centred on the original's ink, standing on its baseline
                                float cx = (g.X + o.Left + o.Width / 2f) * k, by = (g.Y + baseline) * k - bold / 2;
                                using (var m = new Matrix(sx * ss, 0, 0, sy * ss, (cx - (b.Left + b.Width / 2) * sx) * ss, (by - ascent * sy) * ss))
                                    p.Transform(m);
                                gr.SetClip(new Rectangle(g.X * k * ss, g.Y * k * ss, g.W * k * ss, g.H * k * ss));
                                gr.FillPath(Brushes.White, p);
                                if (bold > 0)
                                    using (var pen = new Pen(Color.White, bold * ss) { LineJoin = LineJoin.Round })
                                        gr.DrawPath(pen, p);
                                gr.ResetClip();
                            }
                        }
                    }
                    return AlphaOf(bmp).Resize(W, H, Filter.Box);
                }
            };
            // ink of the drawn glyphs, shrunk back, against the original's: the same at the right weight
            Func<Pic, double> ink0 = d =>
            {
                Pic small = d.Resize(alpha.W, alpha.H, Filter.Box);
                double sum = 0;
                for (int i = 0; i < glyphs.Count; i++)
                    if (!keep[i])
                        for (int y = glyphs[i].Y; y < glyphs[i].Y + glyphs[i].H && y < alpha.H; y++)
                            for (int x = glyphs[i].X; x < glyphs[i].X + glyphs[i].W && x < alpha.W; x++) sum += small.D[y * alpha.W + x] - alpha.D[y * alpha.W + x];
                return sum;
            };
            float b0 = stemBold, b1 = stemBold + mo.Height * k * 0.04f;
            Pic drawn = render(b0);
            if (drawn == null) return null;
            double e0 = ink0(drawn), e1 = ink0(render(b1));
            if (Math.Abs(e1 - e0) > 1e-6)
            {
                float best = (float)Math.Max(0, Math.Min(mo.Height * k * 0.2, b0 - e0 * (b1 - b0) / (e1 - e0)));
                drawn = render(best);
            }
            // each glyph against the original: where it does not look the same, the original's outline
            for (int i = 0; i < glyphs.Count; i++)
            {
                Glyph g = glyphs[i];
                if (keep[i] || Similar(drawn.Crop(g.X * k, g.Y * k, (g.X + g.W) * k, (g.Y + g.H) * k).Resize(g.W, g.H, Filter.Box),
                                       alpha.Crop(g.X, g.Y, g.X + g.W, g.Y + g.H)) < 0.75)
                    drawn.Paste(enlarged.Crop(g.X * k, g.Y * k, (g.X + g.W) * k, (g.Y + g.H) * k), g.X * k, g.Y * k);
            }
            return drawn;
        }

        // Width of the left upright of a letter of the font, place of the way down, in units of the outline.
        static double Stem(string text, FontFamily family, FontStyle style, float ascent, RectangleF bounds, double place)
        {
            using (GraphicsPath p = Shape(text, family, style))
            using (var bmp = new Bitmap((int)bounds.Right + 4, (int)ascent + 4, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics gr = Graphics.FromImage(bmp))
                {
                    gr.SmoothingMode = SmoothingMode.AntiAlias;
                    gr.Clear(Color.Transparent);
                    gr.FillPath(Brushes.White, p);
                }
                Pic a = AlphaOf(bmp);
                int row = (int)(bounds.Top + place * (ascent - bounds.Top));
                double sum = 0;
                for (int x = (int)bounds.Left; x < (int)(bounds.Left + bounds.Width / 2); x++) sum += a.D[row * a.W + x] / 255.0;
                return sum;
            }
        }

        // Correlation of two pictures of the same size (1: the same shape).
        static double Similar(Pic a, Pic b)
        {
            int n = a.D.Length;
            double ma = a.D.Average(v => (double)v), mb = b.D.Average(v => (double)v), ab = 0, aa = 0, bb = 0;
            for (int i = 0; i < n; i++) { double x = a.D[i] - ma, y = b.D[i] - mb; ab += x * y; aa += x * x; bb += y * y; }
            return aa <= 0 || bb <= 0 ? 0 : ab / Math.Sqrt(aa * bb);
        }

        static Pic AlphaOf(Bitmap bmp)
        {
            var o = new Pic(bmp.Width, bmp.Height, 1);
            BitmapData d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[bmp.Width * 4];
                for (int y = 0; y < bmp.Height; y++)
                {
                    Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, row.Length);
                    for (int x = 0; x < bmp.Width; x++) o.D[y * bmp.Width + x] = row[x * 4 + 3];
                }
            }
            finally { bmp.UnlockBits(d); }
            return o;
        }

        // ---- words printed in pictures

        // The white words of the original found again (in reading order), wiped from the enlarged
        // picture and drawn from Arial Bold in their place. If they are not the expected ones, the
        // picture stays as it is.
        static Pic Relabel(Pic im, Pic made, int k, string[] words)
        {
            List<Rectangle> boxes = WordBoxes(im);
            if (boxes.Count != words.Length) return made;
            int W = made.W, H = made.H;
            Pic rgb = made.Rgb(), alpha = made.Alpha(), ink;
            const int ss = 4;
            using (var bmp = new Bitmap(W * ss, H * ss, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (var family = new FontFamily("Arial"))
            {
                using (Graphics gr = Graphics.FromImage(bmp))
                {
                    gr.SmoothingMode = SmoothingMode.AntiAlias;
                    gr.Clear(Color.Transparent);
                    for (int i = 0; i < words.Length; i++)
                    {
                        Rectangle o = boxes[i];
                        Wipe(im, rgb, alpha, o, k);
                        using (GraphicsPath p = Shape(words[i], family, FontStyle.Bold))
                        {
                            RectangleF b = p.GetBounds();
                            float sy = o.Height * k / b.Height, sx = Math.Max(sy * 0.85f, Math.Min(sy * 1.15f, o.Width * k / b.Width));
                            using (var m = new Matrix(sx * ss, 0, 0, sy * ss, (o.Left * k - b.Left * sx) * ss, (o.Bottom * k - b.Bottom * sy) * ss))
                                p.Transform(m);
                            gr.FillPath(Brushes.White, p);
                        }
                    }
                }
                ink = AlphaOf(bmp).Resize(W, H, Filter.Box);
            }
            // white words over what is left
            var o2 = new Pic(W, H, 4);
            for (int i = 0; i < W * H; i++)
            {
                int a = ink.D[i], under = alpha.D[i], outA = a + under * (255 - a) / 255;
                for (int c = 0; c < 3; c++)
                {
                    int v = outA == 0 ? rgb.D[i * 3 + c] : (255 * a + rgb.D[i * 3 + c] * under * (255 - a) / 255) / outA;
                    o2.D[i * 4 + c] = (byte)Math.Min(255, v);
                }
                o2.D[i * 4 + 3] = (byte)outA;
            }
            return o2;
        }

        // Boxes of the white words of a picture, rows from the top, then left to right.
        static List<Rectangle> WordBoxes(Pic im)
        {
            int w = im.W, h = im.H;
            var white = new bool[w * h];
            for (int i = 0; i < w * h; i++)
                white[i] = im.D[i * 4 + 3] >= 128 && Math.Min(im.D[i * 4], Math.Min(im.D[i * 4 + 1], im.D[i * 4 + 2])) >= 150;
            var pieces = new List<Rectangle>();  // 8-connected
            var seen = new bool[w * h];
            var stack = new Stack<int>();
            for (int s = 0; s < w * h; s++)
            {
                if (!white[s] || seen[s]) continue;
                int l = w, t = h, r = -1, b = -1;
                seen[s] = true;
                stack.Push(s);
                while (stack.Count > 0)
                {
                    int p = stack.Pop(), x = p % w, y = p / w;
                    l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y);
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                            int q = yy * w + xx;
                            if (white[q] && !seen[q]) { seen[q] = true; stack.Push(q); }
                        }
                }
                pieces.Add(Rectangle.FromLTRB(l, t, r + 1, b + 1));
            }
            pieces.RemoveAll(p => p.Height > 12 || p.Width > 40);  // a white area is not a word
            // words: pieces side by side on one line, less than 4 texels apart
            var words = new List<Rectangle>();
            foreach (Rectangle p in pieces.OrderBy(p => p.Left))
            {
                int j = words.FindIndex(q => p.Left - q.Right < 4 && Math.Min(p.Bottom, q.Bottom) - Math.Max(p.Top, q.Top) > Math.Min(p.Height, q.Height) / 2);
                if (j < 0) words.Add(p); else words[j] = Rectangle.Union(words[j], p);
            }
            words.RemoveAll(q => q.Width < 3 || q.Height < 4);
            // rows: tops less than 3 texels apart
            var rows = new List<List<Rectangle>>();
            foreach (Rectangle q in words.OrderBy(q => q.Top))
            {
                if (rows.Count > 0 && q.Top - rows[rows.Count - 1][0].Top < 3) rows[rows.Count - 1].Add(q);
                else rows.Add(new List<Rectangle> { q });
            }
            return rows.SelectMany(row => row.OrderBy(q => q.Left)).ToList();
        }

        // The word and its soft edge taken out of the enlarged picture: transparent where the
        // original is transparent around it, else the colour around it.
        static void Wipe(Pic im, Pic rgb, Pic alpha, Rectangle o, int k)
        {
            Rectangle r = Rectangle.Intersect(Rectangle.Inflate(o, 1, 1), new Rectangle(0, 0, im.W, im.H));
            long[] sum = new long[4];
            int n = 0;
            for (int y = r.Top - 1; y <= r.Bottom; y++)  // the ring just outside it
                for (int x = r.Left - 1; x <= r.Right; x++)
                {
                    if (x < 0 || y < 0 || x >= im.W || y >= im.H || r.Contains(x, y)) continue;
                    int i = (y * im.W + x) * 4;
                    if (Math.Min(im.D[i], Math.Min(im.D[i + 1], im.D[i + 2])) >= 150 && im.D[i + 3] >= 128) continue;  // more words
                    for (int c = 0; c < 4; c++) sum[c] += im.D[i + c];
                    n++;
                }
            if (n == 0) return;
            byte[] around = sum.Select(v => (byte)(v / n)).ToArray();
            bool clear = around[3] < 128;
            for (int y = r.Top * k; y < r.Bottom * k; y++)
                for (int x = r.Left * k; x < r.Right * k; x++)
                {
                    int i = y * rgb.W + x;
                    // what is darker than the words stays (the warning lights next to them)
                    if (clear && rgb.D[i * 3] + rgb.D[i * 3 + 1] + rgb.D[i * 3 + 2] < 240 && alpha.D[i] > 64) continue;
                    for (int c = 0; c < 3; c++) rgb.D[i * 3 + c] = around[c];
                    alpha.D[i] = clear ? (byte)0 : around[3];
                }
        }
    }
}
