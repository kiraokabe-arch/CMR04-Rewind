using System;
using System.Collections.Generic;
using System.IO;

namespace Rewind.Hd
{
    // Block-compressed textures: reading DXT1/3/5 and BC7, writing DXT1 and DXT5 with mip levels.
    static class Dds
    {
        // -> size, mip levels and format of a DDS file with a legacy header (CMR04's).
        public static string Info(byte[] blob, out int w, out int h, out int mips)
        {
            if (blob.Length < 128 || blob[0] != 'D' || blob[1] != 'D' || blob[2] != 'S') throw new InvalidDataException("not a DDS file");
            h = BitConverter.ToInt32(blob, 12);
            w = BitConverter.ToInt32(blob, 16);
            mips = Math.Max(1, BitConverter.ToInt32(blob, 28));
            return System.Text.Encoding.ASCII.GetString(blob, 84, 4);
        }

        // The 128-byte header of an original texture, with new size, mip count and format.
        static byte[] Header(byte[] template, int w, int h, int mips, string fourcc)
        {
            var o = new byte[128];
            Array.Copy(template, o, 128);
            Put(o, 12, h);
            Put(o, 16, w);
            Put(o, 20, Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * (fourcc == "DXT1" ? 8 : 16));
            Put(o, 28, mips);
            Put(o, 8, BitConverter.ToInt32(o, 8) | 0x1 | 0x2 | 0x4 | 0x1000 | 0x80000 | (mips > 1 ? 0x20000 : 0));
            for (int i = 0; i < 4; i++) o[84 + i] = (byte)fourcc[i];
            if (mips > 1) Put(o, 108, BitConverter.ToInt32(o, 108) | 0x400008);
            return o;
        }

        static void Put(byte[] d, int at, int v) { Array.Copy(BitConverter.GetBytes(v), 0, d, at, 4); }

        // The largest level of a CMR04 texture, as RGBA.
        public static Pic Decode(byte[] blob)
        {
            int w, h, mips;
            string fourcc = Info(blob, out w, out h, out mips);
            return Decode(blob, 128, w, h, fourcc.ToLowerInvariant());
        }

        // format: dxt1, dxt3, dxt5 or bc7.
        public static Pic Decode(byte[] d, int at, int w, int h, string format)
        {
            var o = new Pic(w, h, 4);
            var px = new byte[64];
            int step = format == "dxt1" ? 8 : 16;
            for (int by = 0; by < (h + 3) / 4; by++)
                for (int bx = 0; bx < (w + 3) / 4; bx++, at += step)
                {
                    if (format == "bc7") Bc7Block(d, at, px);
                    else
                    {
                        ColourBlock(d, at + step - 8, px, format == "dxt1");
                        if (format == "dxt3") for (int i = 0; i < 16; i++) px[i * 4 + 3] = (byte)(((d[at + i / 2] >> (i % 2 * 4)) & 15) * 17);
                        else if (format == "dxt5") AlphaBlock(d, at, px);
                    }
                    for (int y = 0; y < 4 && by * 4 + y < h; y++)
                        Buffer.BlockCopy(px, y * 16, o.D, ((by * 4 + y) * w + bx * 4) * 4, Math.Min(4, w - bx * 4) * 4);
                }
            return o;
        }

        static void Unpack565(int c, int[] o, int at)
        {
            int r = c >> 11 & 31, g = c >> 5 & 63, b = c & 31;
            o[at] = r << 3 | r >> 2; o[at + 1] = g << 2 | g >> 4; o[at + 2] = b << 3 | b >> 2;
        }

        static void Palette(int c0, int c1, bool threeColours, int[] p)
        {
            Unpack565(c0, p, 0);
            Unpack565(c1, p, 4);
            for (int c = 0; c < 3; c++)
            {
                p[8 + c] = threeColours ? (p[c] + p[4 + c]) / 2 : (2 * p[c] + p[4 + c]) / 3;
                p[12 + c] = threeColours ? 0 : (p[c] + 2 * p[4 + c]) / 3;
            }
            p[3] = p[7] = p[11] = 255;
            p[15] = threeColours ? 0 : 255;
        }

        static void ColourBlock(byte[] d, int at, byte[] px, bool dxt1)
        {
            int c0 = d[at] | d[at + 1] << 8, c1 = d[at + 2] | d[at + 3] << 8;
            var p = new int[16];
            Palette(c0, c1, dxt1 && c0 <= c1, p);
            for (int i = 0; i < 16; i++)
            {
                int k = (d[at + 4 + i / 4] >> (i % 4 * 2)) & 3;
                for (int c = 0; c < 4; c++) px[i * 4 + c] = (byte)p[k * 4 + c];
            }
        }

        static void AlphaLevels(int a0, int a1, int[] a)
        {
            a[0] = a0; a[1] = a1;
            if (a0 > a1) for (int i = 1; i < 7; i++) a[i + 1] = ((7 - i) * a0 + i * a1) / 7;
            else { for (int i = 1; i < 5; i++) a[i + 1] = ((5 - i) * a0 + i * a1) / 5; a[6] = 0; a[7] = 255; }
        }

        static void AlphaBlock(byte[] d, int at, byte[] px)
        {
            var a = new int[8];
            AlphaLevels(d[at], d[at + 1], a);
            ulong bits = 0;
            for (int i = 0; i < 6; i++) bits |= (ulong)d[at + 2 + i] << (8 * i);
            for (int i = 0; i < 16; i++) px[i * 4 + 3] = (byte)a[(int)(bits >> (3 * i)) & 7];
        }

        // ---- BC7

        // per mode: subsets, partition bits, rotation bits, index selection bit, colour bits, alpha
        // bits, a p-bit per endpoint, a p-bit per subset, index bits, second index bits
        static readonly byte[][] Modes =
        {
            new byte[] { 3, 4, 0, 0, 4, 0, 1, 0, 3, 0 }, new byte[] { 2, 6, 0, 0, 6, 0, 0, 1, 3, 0 },
            new byte[] { 3, 6, 0, 0, 5, 0, 0, 0, 2, 0 }, new byte[] { 2, 6, 0, 0, 7, 0, 1, 0, 2, 0 },
            new byte[] { 1, 0, 2, 1, 5, 6, 0, 0, 2, 3 }, new byte[] { 1, 0, 2, 0, 7, 8, 0, 0, 2, 2 },
            new byte[] { 1, 0, 0, 0, 7, 7, 1, 0, 4, 0 }, new byte[] { 2, 6, 0, 0, 5, 5, 1, 0, 2, 0 },
        };
        // which subset each of the 16 texels belongs to: one bit each for two subsets, two for three
        static readonly ushort[] Two =
        {
            0xcccc, 0x8888, 0xeeee, 0xecc8, 0xc880, 0xfeec, 0xfec8, 0xec80, 0xc800, 0xffec, 0xfe80, 0xe800, 0xffe8, 0xff00, 0xfff0, 0xf000,
            0xf710, 0x008e, 0x7100, 0x08ce, 0x008c, 0x7310, 0x3100, 0x8cce, 0x088c, 0x3110, 0x6666, 0x366c, 0x17e8, 0x0ff0, 0x718e, 0x399c,
            0xaaaa, 0xf0f0, 0x5a5a, 0x33cc, 0x3c3c, 0x55aa, 0x9696, 0xa55a, 0x73ce, 0x13c8, 0x324c, 0x3bdc, 0x6996, 0xc33c, 0x9966, 0x0660,
            0x0272, 0x04e4, 0x4e40, 0x2720, 0xc936, 0x936c, 0x39c6, 0x639c, 0x9336, 0x9cc6, 0x817e, 0xe718, 0xccf0, 0x0fcc, 0x7744, 0xee22,
        };
        static readonly uint[] Three =
        {
            0xaa685050, 0x6a5a5040, 0x5a5a4200, 0x5450a0a8, 0xa5a50000, 0xa0a05050, 0x5555a0a0, 0x5a5a5050,
            0xaa550000, 0xaa555500, 0xaaaa5500, 0x90909090, 0x94949494, 0xa4a4a4a4, 0xa9a59450, 0x2a0a4250,
            0xa5945040, 0x0a425054, 0xa5a5a500, 0x55a0a0a0, 0xa8a85454, 0x6a6a4040, 0xa4a45000, 0x1a1a0500,
            0x0050a4a4, 0xaaa59090, 0x14696914, 0x69691400, 0xa08585a0, 0xaa821414, 0x50a4a450, 0x6a5a0200,
            0xa9a58000, 0x5090a0a8, 0xa8a09050, 0x24242424, 0x00aa5500, 0x24924924, 0x24499224, 0x50a50a50,
            0x500aa550, 0xaaaa4444, 0x66660000, 0xa5a0a5a0, 0x50a050a0, 0x69286928, 0x44aaaa44, 0x66666600,
            0xaa444444, 0x54a854a8, 0x95809580, 0x96969600, 0xa85454a8, 0x80959580, 0xaa141414, 0x96960000,
            0xaaaa1414, 0xa05050a0, 0xa0a5a5a0, 0x96000000, 0x40804080, 0xa9a8a9a8, 0xaaaaaa44, 0x2a4a5254,
        };
        // the texel of the second and third subset whose index has one bit less
        static readonly byte[] Anchor2 =
        {
            15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2,
            15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6, 6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15,
        };
        static readonly byte[] Anchor3a =
        {
            3, 3, 15, 15, 8, 3, 15, 15, 8, 8, 6, 6, 6, 5, 3, 3, 3, 3, 8, 15, 3, 3, 6, 10, 5, 8, 8, 6, 8, 5, 15, 15,
            8, 15, 3, 5, 6, 10, 8, 15, 15, 3, 15, 5, 15, 15, 15, 15, 3, 15, 5, 5, 5, 8, 5, 10, 5, 10, 8, 13, 15, 12, 3, 3,
        };
        static readonly byte[] Anchor3b =
        {
            15, 8, 8, 3, 15, 15, 3, 8, 15, 15, 15, 15, 15, 15, 15, 8, 15, 8, 15, 3, 15, 8, 15, 8, 3, 15, 6, 10, 15, 15, 10, 8,
            15, 3, 15, 10, 10, 8, 9, 10, 6, 15, 8, 15, 3, 6, 6, 8, 15, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 3, 15, 15, 8,
        };
        static readonly byte[][] Steps =
        {
            null, null, new byte[] { 0, 21, 43, 64 }, new byte[] { 0, 9, 18, 27, 37, 46, 55, 64 },
            new byte[] { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 },
        };

        static int Bits(byte[] d, int at, ref int pos, int n)
        {
            int v = 0;
            for (int i = 0; i < n; i++, pos++) v |= ((d[at + (pos >> 3)] >> (pos & 7)) & 1) << i;
            return v;
        }

        static void Bc7Block(byte[] d, int at, byte[] px)
        {
            int mode = 0;
            while (mode < 8 && (d[at] >> mode & 1) == 0) mode++;
            if (mode == 8) { Array.Clear(px, 0, 64); return; }
            byte[] m = Modes[mode];
            int pos = mode + 1, ns = m[0], part = Bits(d, at, ref pos, m[1]), rot = Bits(d, at, ref pos, m[2]), sel = Bits(d, at, ref pos, m[3]);
            int cb = m[4], ab = m[5];
            var e = new int[6 * 4];
            for (int c = 0; c < 3; c++)
                for (int i = 0; i < 2 * ns; i++) e[i * 4 + c] = Bits(d, at, ref pos, cb);
            for (int i = 0; ab > 0 && i < 2 * ns; i++) e[i * 4 + 3] = Bits(d, at, ref pos, ab);
            if (m[6] != 0 || m[7] != 0)
            {
                for (int i = 0; i < (m[6] != 0 ? 2 * ns : ns); i++)
                {
                    int p = Bits(d, at, ref pos, 1);
                    for (int k = m[6] != 0 ? i : 2 * i; k <= (m[6] != 0 ? i : 2 * i + 1); k++)
                        for (int c = 0; c < (ab > 0 ? 4 : 3); c++) e[k * 4 + c] = e[k * 4 + c] << 1 | p;
                }
                cb++;
                if (ab > 0) ab++;
            }
            for (int i = 0; i < 2 * ns; i++)
            {
                for (int c = 0; c < 3; c++) { int v = e[i * 4 + c] << (8 - cb); e[i * 4 + c] = v | v >> cb; }
                if (ab > 0) { int v = e[i * 4 + 3] << (8 - ab); e[i * 4 + 3] = v | v >> ab; } else e[i * 4 + 3] = 255;
            }
            int ib = m[8], ib2 = m[9];
            int[] first = new int[16], second = new int[16], subset = new int[16];
            for (int i = 0; i < 16; i++)
            {
                subset[i] = ns == 1 ? 0 : ns == 2 ? Two[part] >> i & 1 : (int)(Three[part] >> (2 * i) & 3);
                bool anchor = i == 0 || (ns == 2 && i == Anchor2[part]) || (ns == 3 && (i == Anchor3a[part] || i == Anchor3b[part]));
                first[i] = Bits(d, at, ref pos, anchor ? ib - 1 : ib);
            }
            for (int i = 0; ib2 > 0 && i < 16; i++) second[i] = Bits(d, at, ref pos, i == 0 ? ib2 - 1 : ib2);
            for (int i = 0; i < 16; i++)
            {
                int e0 = subset[i] * 8, e1 = e0 + 4, ci = first[i], cbits = ib, ai = first[i], abits = ib;
                if (ib2 > 0)
                {
                    if (sel == 0) { ai = second[i]; abits = ib2; }
                    else { ci = second[i]; cbits = ib2; }
                }
                int wc = Steps[cbits][ci], wa = Steps[abits][ai];
                int r = ((64 - wc) * e[e0] + wc * e[e1] + 32) >> 6, g = ((64 - wc) * e[e0 + 1] + wc * e[e1 + 1] + 32) >> 6;
                int b = ((64 - wc) * e[e0 + 2] + wc * e[e1 + 2] + 32) >> 6, a = ((64 - wa) * e[e0 + 3] + wa * e[e1 + 3] + 32) >> 6;
                if (rot == 1) { int t = a; a = r; r = t; }
                else if (rot == 2) { int t = a; a = g; g = t; }
                else if (rot == 3) { int t = a; a = b; b = t; }
                px[i * 4] = (byte)r; px[i * 4 + 1] = (byte)g; px[i * 4 + 2] = (byte)b; px[i * 4 + 3] = (byte)a;
            }
        }

        // ---- writing

        // Mip chain by box filtering; cut-outs keep their coverage so plants do not thin out far away.
        // levels: at most this many (0: down to one texel). plain: no coverage kept for cut-outs
        // (text and HUD pictures are blended, not cut out).
        static List<Pic> Mips(Pic image, int most = 0, bool plain = false)
        {
            var levels = new List<Pic> { image };
            bool cutout = false;
            double want = 0;
            if (image.C == 4)
            {
                int lo, hi;
                Pic alpha = image.Alpha();
                alpha.Extrema(out lo, out hi);
                cutout = !plain && lo < 16 && hi > 240;
                want = alpha.Covered();
            }
            for (int w = image.W, h = image.H; (w > 1 || h > 1) && (most == 0 || levels.Count < most);)
            {
                w = Math.Max(1, w / 2);
                h = Math.Max(1, h / 2);
                Pic level = image.Resize(w, h, Filter.Box);
                if (cutout)
                {
                    Pic alpha = level.Alpha();
                    double lo = 1, hi = 4;
                    for (int i = 0; i < 8; i++)
                    {
                        double mid = (lo + hi) / 2;
                        if (alpha.Point(v => Math.Min(255, (int)(v * mid))).Covered() < want) lo = mid; else hi = mid;
                    }
                    level = level.WithAlpha(alpha.Point(v => Math.Min(255, (int)(v * hi))));
                }
                levels.Add(level);
            }
            return levels;
        }

        // DXT1 for opaque pictures, DXT5 with alpha, in a copy of the original texture's header.
        // holes: DXT1 all the same, each texel there or not, black where it is not. That is what the
        // original has in these slots, and the game also uses them on surfaces it draws without holes.
        public static byte[] Encode(Pic image, byte[] template, bool holes = false, int most = 0, bool plain = false)
        {
            bool alpha = image.C == 4 && !holes;
            List<Pic> levels = Mips(image, most, plain);
            var body = new MemoryStream();
            byte[] px = new byte[64], block = new byte[16];
            foreach (Pic l in levels)
            {
                Pic p = l.W < 4 || l.H < 4 ? l.Resize(Math.Max(l.W, 4), Math.Max(l.H, 4), Filter.Nearest) : l;
                for (int by = 0; by < p.H; by += 4)
                    for (int bx = 0; bx < p.W; bx += 4)
                    {
                        for (int i = 0; i < 16; i++)
                        {
                            int s = (Math.Min(p.H - 1, by + i / 4) * p.W + Math.Min(p.W - 1, bx + i % 4)) * p.C;
                            px[i * 4] = p.D[s]; px[i * 4 + 1] = p.D[s + 1]; px[i * 4 + 2] = p.D[s + 2]; px[i * 4 + 3] = p.C == 4 ? p.D[s + 3] : (byte)255;
                        }
                        if (alpha) { WriteAlpha(px, block, 0); WriteColour(px, block, 8); body.Write(block, 0, 16); }
                        else { if (!holes || !WriteHoles(px, block)) WriteColour(px, block, 0); body.Write(block, 0, 8); }
                    }
            }
            byte[] head = Header(template, image.W, image.H, levels.Count, alpha ? "DXT5" : "DXT1");
            var o = new byte[128 + body.Length];
            Array.Copy(head, o, 128);
            Array.Copy(body.GetBuffer(), 0, o, 128, (int)body.Length);
            return o;
        }

        static void WriteAlpha(byte[] px, byte[] o, int at)
        {
            int lo = 255, hi = 0;
            for (int i = 0; i < 16; i++) { lo = Math.Min(lo, px[i * 4 + 3]); hi = Math.Max(hi, px[i * 4 + 3]); }
            var a = new int[8];
            AlphaLevels(hi, lo, a);
            ulong bits = 0;
            for (int i = 0; i < 16 && hi > lo; i++)
            {
                int best = 0, v = px[i * 4 + 3];
                for (int k = 1; k < 8; k++) if (Math.Abs(a[k] - v) < Math.Abs(a[best] - v)) best = k;
                bits |= (ulong)best << (3 * i);
            }
            o[at] = (byte)hi; o[at + 1] = (byte)lo;
            for (int i = 0; i < 6; i++) o[at + 2 + i] = (byte)(bits >> (8 * i));
        }

        // A block with holes: three colours, and a fourth that is not there. -> false if it has none.
        static bool WriteHoles(byte[] px, byte[] o)
        {
            int[] mean = new int[3], p = new int[16];
            int solid = 0;
            for (int i = 0; i < 16; i++)
                if (px[i * 4 + 3] >= 128) { solid++; for (int c = 0; c < 3; c++) mean[c] += px[i * 4 + c]; }
            if (solid == 16) return false;
            for (int i = 0; i < 16 && solid > 0; i++)
                if (px[i * 4 + 3] < 128) for (int c = 0; c < 3; c++) px[i * 4 + c] = (byte)(mean[c] / solid);
            WriteColour(px, o, 0);  // its two end colours suit three as well as four
            int c1 = o[0] | o[1] << 8, c0 = o[2] | o[3] << 8;
            o[0] = (byte)c0; o[1] = (byte)(c0 >> 8); o[2] = (byte)c1; o[3] = (byte)(c1 >> 8);  // the smaller first: "three colours and a hole"
            Palette(c0, c1, true, p);
            for (int y = 0; y < 4; y++)
            {
                int row = 0;
                for (int x = 0; x < 4; x++)
                {
                    int i = (y * 4 + x) * 4, best = 3, error = int.MaxValue;
                    for (int k = 0; k < 3 && px[i + 3] >= 128; k++)
                    {
                        int dr = px[i] - p[k * 4], dg = px[i + 1] - p[k * 4 + 1], db = px[i + 2] - p[k * 4 + 2], e = dr * dr + dg * dg + db * db;
                        if (e < error) { error = e; best = k; }
                    }
                    row |= best << (2 * x);
                }
                o[4 + y] = (byte)row;
            }
            return true;
        }

        static int Pack565(double r, double g, double b)
        {
            int ri = (int)(Math.Max(0, Math.Min(255, r)) * 31 / 255 + 0.5), gi = (int)(Math.Max(0, Math.Min(255, g)) * 63 / 255 + 0.5);
            return ri << 11 | gi << 5 | (int)(Math.Max(0, Math.Min(255, b)) * 31 / 255 + 0.5);
        }

        // The index of the nearest of the four colours for each texel; -> the squared error.
        static int Nearest(byte[] px, int c0, int c1, int[] index, int[] p)
        {
            Palette(c0, c1, false, p);
            int total = 0;
            for (int i = 0; i < 16; i++)
            {
                int best = int.MaxValue;
                for (int k = 0; k < 4; k++)
                {
                    int dr = px[i * 4] - p[k * 4], dg = px[i * 4 + 1] - p[k * 4 + 1], db = px[i * 4 + 2] - p[k * 4 + 2], e = dr * dr + dg * dg + db * db;
                    if (e < best) { best = e; index[i] = k; }
                }
                total += best;
            }
            return total;
        }

        // Two end colours along the main axis of the block's colours, then once more from the
        // texels each of the four colours got.
        static void WriteColour(byte[] px, byte[] o, int at)
        {
            double[] mean = new double[3], axis = new double[3], cov = new double[6];
            int[] lo = { 255, 255, 255 }, hi = { 0, 0, 0 };
            for (int i = 0; i < 16; i++)
                for (int c = 0; c < 3; c++) { int v = px[i * 4 + c]; mean[c] += v / 16.0; lo[c] = Math.Min(lo[c], v); hi[c] = Math.Max(hi[c], v); }
            for (int i = 0; i < 16; i++)
            {
                double r = px[i * 4] - mean[0], g = px[i * 4 + 1] - mean[1], b = px[i * 4 + 2] - mean[2];
                cov[0] += r * r; cov[1] += r * g; cov[2] += r * b; cov[3] += g * g; cov[4] += g * b; cov[5] += b * b;
            }
            for (int c = 0; c < 3; c++) axis[c] = hi[c] - lo[c];
            int c0, c1;
            if (axis[0] + axis[1] + axis[2] == 0)
            {   // one colour: the two nearest the format can hold, the four of them to choose from
                c0 = (int)Math.Ceiling(mean[0] * 31 / 255) << 11 | (int)Math.Ceiling(mean[1] * 63 / 255) << 5 | (int)Math.Ceiling(mean[2] * 31 / 255);
                c1 = (int)(mean[0] * 31 / 255) << 11 | (int)(mean[1] * 63 / 255) << 5 | (int)(mean[2] * 31 / 255);
            }
            else
            {
                for (int n = 0; n < 4; n++)
                {
                    double x = cov[0] * axis[0] + cov[1] * axis[1] + cov[2] * axis[2], y = cov[1] * axis[0] + cov[3] * axis[1] + cov[4] * axis[2];
                    double z = cov[2] * axis[0] + cov[4] * axis[1] + cov[5] * axis[2], big = Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z)));
                    if (big < 1e-9) break;
                    axis[0] = x / big; axis[1] = y / big; axis[2] = z / big;
                }
                double len = axis[0] * axis[0] + axis[1] * axis[1] + axis[2] * axis[2], tmin = double.MaxValue, tmax = double.MinValue;
                for (int i = 0; i < 16; i++)
                {
                    double t = ((px[i * 4] - mean[0]) * axis[0] + (px[i * 4 + 1] - mean[1]) * axis[1] + (px[i * 4 + 2] - mean[2]) * axis[2]) / len;
                    tmin = Math.Min(tmin, t); tmax = Math.Max(tmax, t);
                }
                c0 = Pack565(mean[0] + axis[0] * tmax, mean[1] + axis[1] * tmax, mean[2] + axis[2] * tmax);
                c1 = Pack565(mean[0] + axis[0] * tmin, mean[1] + axis[1] * tmin, mean[2] + axis[2] * tmin);
            }
            int[] index = new int[16], again = new int[16], p = new int[16];
            int error = Nearest(px, c0, c1, index, p);
            if (error > 0)
            {   // least squares: the end colours that suit these indices best
                double aa = 0, bb = 0, ab = 0;
                double[] ax = new double[3], bx = new double[3];
                for (int i = 0; i < 16; i++)
                {
                    double wa = index[i] == 0 ? 1 : index[i] == 1 ? 0 : index[i] == 2 ? 2 / 3.0 : 1 / 3.0, wb = 1 - wa;
                    aa += wa * wa; bb += wb * wb; ab += wa * wb;
                    for (int c = 0; c < 3; c++) { ax[c] += wa * px[i * 4 + c]; bx[c] += wb * px[i * 4 + c]; }
                }
                double det = aa * bb - ab * ab;
                if (Math.Abs(det) > 1e-6)
                {
                    int n0 = Pack565((ax[0] * bb - bx[0] * ab) / det, (ax[1] * bb - bx[1] * ab) / det, (ax[2] * bb - bx[2] * ab) / det);
                    int n1 = Pack565((bx[0] * aa - ax[0] * ab) / det, (bx[1] * aa - ax[1] * ab) / det, (bx[2] * aa - ax[2] * ab) / det);
                    if (Nearest(px, n0, n1, again, p) < error) { c0 = n0; c1 = n1; index = again; }
                }
            }
            if (c0 < c1)
            {   // the larger first: that is what says "four colours, none transparent"
                int t = c0; c0 = c1; c1 = t;
                for (int i = 0; i < 16; i++) index[i] ^= 1;
            }
            if (c0 == c1) Array.Clear(index, 0, 16);
            o[at] = (byte)c0; o[at + 1] = (byte)(c0 >> 8); o[at + 2] = (byte)c1; o[at + 3] = (byte)(c1 >> 8);
            for (int y = 0; y < 4; y++) o[at + 4 + y] = (byte)(index[y * 4] | index[y * 4 + 1] << 2 | index[y * 4 + 2] << 4 | index[y * 4 + 3] << 6);
        }
    }
}
