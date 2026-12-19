using System;

namespace Rewind.Hd
{
    enum Filter { Nearest, Box, Bicubic, Lanczos }

    // An 8-bit picture and the handful of operations the texture recipes are made of.
    // C bytes per pixel: 1 grey, 3 RGB, 4 RGBA (alpha not premultiplied).
    sealed class Pic
    {
        public readonly int W, H, C;
        public readonly byte[] D;

        public Pic(int w, int h, int c) { W = w; H = h; C = c; D = new byte[w * h * c]; }
        public Pic(int w, int h, int c, byte[] d) { W = w; H = h; C = c; D = d; }

        public Pic Copy() { return new Pic(W, H, C, (byte[])D.Clone()); }

        public static Pic Solid(int w, int h, params byte[] colour)
        {
            var p = new Pic(w, h, colour.Length);
            for (int i = 0; i < p.D.Length; i++) p.D[i] = colour[i % colour.Length];
            return p;
        }

        static byte Clip(double v) { return v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)v; }
        static byte Round(double v) { return v <= 0 ? (byte)0 : v >= 254.5 ? (byte)255 : (byte)(v + 0.5); }
        static int MulDiv255(int a, int b) { int t = a * b + 128; return (t + (t >> 8)) >> 8; }

        // ---- channels

        public Pic Rgb()
        {
            if (C == 3) return this;
            var o = new Pic(W, H, 3);
            for (int i = 0, n = W * H; i < n; i++)
                for (int c = 0; c < 3; c++) o.D[i * 3 + c] = D[i * C + (C == 1 ? 0 : c)];
            return o;
        }

        public Pic Rgba()
        {
            if (C == 4) return this;
            var o = new Pic(W, H, 4);
            for (int i = 0, n = W * H; i < n; i++)
            {
                for (int c = 0; c < 3; c++) o.D[i * 4 + c] = D[i * C + (C == 1 ? 0 : c)];
                o.D[i * 4 + 3] = 255;
            }
            return o;
        }

        public Pic Band(int c)
        {
            var o = new Pic(W, H, 1);
            for (int i = 0, n = W * H; i < n; i++) o.D[i] = D[i * C + c];
            return o;
        }

        public Pic Alpha() { return Band(3); }

        public static Pic Merge(Pic r, Pic g, Pic b)
        {
            var o = new Pic(r.W, r.H, 3);
            for (int i = 0, n = r.W * r.H; i < n; i++) { o.D[i * 3] = r.D[i]; o.D[i * 3 + 1] = g.D[i]; o.D[i * 3 + 2] = b.D[i]; }
            return o;
        }

        // The colour of this picture with another alpha.
        public Pic WithAlpha(Pic alpha)
        {
            var o = new Pic(W, H, 4);
            for (int i = 0, n = W * H; i < n; i++)
            {
                for (int c = 0; c < 3; c++) o.D[i * 4 + c] = D[i * C + (C == 1 ? 0 : c)];
                o.D[i * 4 + 3] = alpha.D[i];
            }
            return o;
        }

        public Pic Luma()
        {
            var o = new Pic(W, H, 1);
            for (int i = 0, n = W * H; i < n; i++)
                o.D[i] = (byte)((D[i * C] * 19595 + D[i * C + 1] * 38470 + D[i * C + 2] * 7471 + 0x8000) >> 16);
            return o;
        }

        // ---- pieces

        public Pic Crop(int x0, int y0, int x1, int y1)
        {
            var o = new Pic(x1 - x0, y1 - y0, C);
            for (int y = y0; y < y1; y++) Buffer.BlockCopy(D, (y * W + x0) * C, o.D, (y - y0) * o.W * C, o.W * C);
            return o;
        }

        public void Paste(Pic src, int x, int y)
        {
            int x0 = Math.Max(0, x), x1 = Math.Min(W, x + src.W);
            if (x0 >= x1) return;
            for (int sy = Math.Max(0, -y); sy < src.H && y + sy < H; sy++)
                Buffer.BlockCopy(src.D, (sy * src.W + x0 - x) * C, D, ((y + sy) * W + x0) * C, (x1 - x0) * C);
        }

        public void FillRect(int x0, int y0, int x1, int y1, byte v)
        {
            for (int y = y0; y < y1; y++)
                for (int i = (y * W + x0) * C, e = (y * W + x1) * C; i < e; i++) D[i] = v;
        }

        // The picture surrounded by m texels of its own repeats.
        public Pic WrapPad(int m)
        {
            var o = new Pic(W + 2 * m, H + 2 * m, C);
            for (int dx = -W; dx <= W; dx += W)
                for (int dy = -H; dy <= H; dy += H) o.Paste(this, m + dx, m + dy);
            return o;
        }

        public Pic FlipX()
        {
            var o = new Pic(W, H, C);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    for (int c = 0; c < C; c++) o.D[(y * W + x) * C + c] = D[(y * W + W - 1 - x) * C + c];
            return o;
        }

        // Shifted right and down, what leaves on one side coming back on the other.
        public Pic Offset(int dx, int dy)
        {
            var o = new Pic(W, H, C);
            for (int y = 0; y < H; y++)
            {
                int sy = ((y - dy) % H + H) % H;
                for (int x = 0; x < W; x++)
                {
                    int sx = ((x - dx) % W + W) % W;
                    for (int c = 0; c < C; c++) o.D[(y * W + x) * C + c] = D[(sy * W + sx) * C + c];
                }
            }
            return o;
        }

        // ---- numbers

        public int[] Histogram()
        {
            var h = new int[256];
            for (int i = 0; i < D.Length; i++) h[D[i]]++;
            return h;
        }

        public int Count255() { int n = 0; for (int i = 0; i < D.Length; i++) if (D[i] == 255) n++; return n; }

        // Share of the texels that are 128 or more.
        public double Covered()
        {
            int n = 0;
            for (int i = 0; i < D.Length; i++) if (D[i] >= 128) n++;
            return (double)n / Math.Max(1, D.Length);
        }

        public void Extrema(out int lo, out int hi)
        {
            lo = 255; hi = 0;
            for (int i = 0; i < D.Length; i++) { if (D[i] < lo) lo = D[i]; if (D[i] > hi) hi = D[i]; }
        }

        public double[] Mean() { return Mean(null); }

        // Mean of each channel over the texels where the mask is not zero.
        public double[] Mean(Pic mask)
        {
            var sum = new double[C];
            long n = 0;
            for (int i = 0, t = W * H; i < t; i++)
            {
                if (mask != null && mask.D[i] == 0) continue;
                n++;
                for (int c = 0; c < C; c++) sum[c] += D[i * C + c];
            }
            for (int c = 0; c < C; c++) sum[c] /= Math.Max(1, n);
            return sum;
        }

        // The mean colour, rounded as a picture reduced to one texel would be.
        public int[] MeanColour()
        {
            var m = Mean();
            var o = new int[C];
            for (int c = 0; c < C; c++) o[c] = (int)(m[c] + 0.5);
            return o;
        }

        // ---- texel by texel

        public Pic Point(Func<int, int> f)
        {
            var lut = new byte[256];
            for (int v = 0; v < 256; v++) lut[v] = (byte)Math.Max(0, Math.Min(255, f(v)));
            var o = new Pic(W, H, C);
            for (int i = 0; i < D.Length; i++) o.D[i] = lut[D[i]];
            return o;
        }

        public Pic Threshold(int from) { return Point(v => v >= from ? 255 : 0); }

        // Colour times a factor, alpha as it is.
        public Pic Shaded(double factor)
        {
            var lut = new byte[256];
            for (int v = 0; v < 256; v++) lut[v] = (byte)Math.Min(255, (int)(v * factor));
            var o = new Pic(W, H, C);
            for (int i = 0; i < D.Length; i++) o.D[i] = C == 4 && (i & 3) == 3 ? D[i] : lut[D[i]];
            return o;
        }

        public static Pic Multiply(Pic a, Pic b)
        {
            var o = new Pic(a.W, a.H, a.C);
            for (int i = 0; i < o.D.Length; i++) o.D[i] = (byte)MulDiv255(a.D[i], b.D[b.C == a.C ? i : i / a.C]);
            return o;
        }

        public static Pic Lighter(Pic a, Pic b)
        {
            var o = new Pic(a.W, a.H, a.C);
            for (int i = 0; i < o.D.Length; i++) o.D[i] = Math.Max(a.D[i], b.D[i]);
            return o;
        }

        public static Pic Subtract(Pic a, Pic b)
        {
            var o = new Pic(a.W, a.H, a.C);
            for (int i = 0; i < o.D.Length; i++) o.D[i] = (byte)Math.Max(0, a.D[i] - b.D[i]);
            return o;
        }

        public static Pic Difference(Pic a, Pic b)
        {
            var o = new Pic(a.W, a.H, a.C);
            for (int i = 0; i < o.D.Length; i++) o.D[i] = (byte)Math.Abs(a.D[i] - b.D[i]);
            return o;
        }

        // a where the mask is white, b where it is black.
        public static Pic Composite(Pic a, Pic b, Pic mask)
        {
            var o = new Pic(a.W, a.H, a.C);
            for (int i = 0, n = a.W * a.H; i < n; i++)
            {
                int m = mask.D[i];
                for (int c = 0; c < a.C; c++) o.D[i * a.C + c] = (byte)MulDiv255Sum(a.D[i * a.C + c], m, b.D[i * a.C + c], 255 - m);
            }
            return o;
        }

        static int MulDiv255Sum(int a, int wa, int b, int wb) { int t = a * wa + b * wb + 128; return (t + (t >> 8)) >> 8; }

        // An RGBA picture drawn over this one (RGBA) at x, y.
        public void Over(Pic src, int x, int y)
        {
            int x0 = Math.Max(0, x), y0 = Math.Max(0, y), x1 = Math.Min(W, x + src.W), y1 = Math.Min(H, y + src.H);
            for (int py = y0; py < y1; py++)
                for (int px = x0; px < x1; px++)
                {
                    int s = ((py - y) * src.W + px - x) * 4, d = (py * W + px) * 4, sa = src.D[s + 3];
                    if (sa == 0) continue;
                    int da = D[d + 3];
                    if (sa == 255 || da == 0) { D[d] = src.D[s]; D[d + 1] = src.D[s + 1]; D[d + 2] = src.D[s + 2]; D[d + 3] = (byte)sa; continue; }
                    double rest = da * (255 - sa) / 255.0, outA = sa + rest;
                    for (int c = 0; c < 3; c++) D[d + c] = Round((src.D[s + c] * sa + D[d + c] * rest) / outA);
                    D[d + 3] = Round(outA);
                }
        }

        // ---- resampling

        static double Support(Filter f) { return f == Filter.Box ? 0.5 : f == Filter.Bicubic ? 2 : 3; }

        static double Kernel(Filter f, double x)
        {
            if (f == Filter.Box) return x > -0.5 && x <= 0.5 ? 1 : 0;
            if (x < 0) x = -x;
            if (f == Filter.Bicubic)
            {
                const double a = -0.5;
                if (x < 1) return ((a + 2) * x - (a + 3)) * x * x + 1;
                return x < 2 ? (((x - 5) * x + 8) * x - 4) * a : 0;
            }
            if (x >= 3) return 0;
            if (x == 0) return 1;
            double p = Math.PI * x;
            return Math.Sin(p) / p * (Math.Sin(p / 3) / (p / 3));
        }

        // For each output texel: the first input texel and the weights of it and of those after.
        static float[] Weights(int from, int to, Filter f, out int[] start, out int[] count, out int taps)
        {
            double scale = (double)from / to, fscale = Math.Max(scale, 1), support = Support(f) * fscale;
            taps = (int)Math.Ceiling(support) * 2 + 1;
            start = new int[to];
            count = new int[to];
            var k = new float[to * taps];
            var w = new double[taps];
            for (int i = 0; i < to; i++)
            {
                double centre = (i + 0.5) * scale, sum = 0;
                int lo = Math.Max(0, (int)(centre - support + 0.5)), n = Math.Min(from, (int)(centre + support + 0.5)) - lo;
                for (int x = 0; x < n; x++) { w[x] = Kernel(f, (x + lo - centre + 0.5) / fscale); sum += w[x]; }
                for (int x = 0; x < n; x++) k[i * taps + x] = (float)(sum != 0 ? w[x] / sum : w[x]);
                start[i] = lo;
                count[i] = n;
            }
            return k;
        }

        // Colour is weighted by alpha, so what lies under transparent texels does not leak.
        public Pic Resize(int w, int h, Filter f)
        {
            if (w == W && h == H) return Copy();
            var o = new Pic(w, h, C);
            if (f == Filter.Nearest)
            {
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        Buffer.BlockCopy(D, ((int)((y + 0.5) * H / h) * W + (int)((x + 0.5) * W / w)) * C, o.D, (y * w + x) * C, C);
                return o;
            }
            int[] start, count;
            int taps;
            float[] k = Weights(W, w, f, out start, out count, out taps);
            var mid = new float[w * H * C];
            bool pre = C == 4;
            var line = new float[W * C];
            for (int y = 0; y < H; y++)
            {
                for (int x = 0, i = y * W * C; x < W; x++, i += C)
                {
                    float a = pre ? D[i + 3] / 255f : 1f;
                    for (int c = 0; c < C; c++) line[x * C + c] = pre && c < 3 ? D[i + c] * a : D[i + c];
                }
                for (int x = 0; x < w; x++)
                    for (int c = 0; c < C; c++)
                    {
                        float s = 0;
                        for (int t = 0, n = count[x], b = start[x] * C + c; t < n; t++) s += line[b + t * C] * k[x * taps + t];
                        mid[(y * w + x) * C + c] = s;
                    }
            }
            k = Weights(H, h, f, out start, out count, out taps);
            var row = new float[w * C];
            for (int y = 0; y < h; y++)
            {
                Array.Clear(row, 0, row.Length);
                for (int t = 0; t < count[y]; t++)
                {
                    float kk = k[y * taps + t];
                    for (int i = 0, b = (start[y] + t) * w * C; i < row.Length; i++) row[i] += mid[b + i] * kk;
                }
                for (int x = 0, i = y * w * C; x < w; x++, i += C)
                {
                    if (!pre) { for (int c = 0; c < C; c++) o.D[i + c] = Round(row[x * C + c]); continue; }
                    float a = row[x * 4 + 3];
                    o.D[i + 3] = Round(a);
                    for (int c = 0; c < 3; c++) o.D[i + c] = a > 0.5f ? Round(row[x * 4 + c] * 255f / a) : (byte)0;
                }
            }
            return o;
        }

        // Turned counter-clockwise (RGBA), in a picture large enough to hold it all.
        public Pic Rotate(double degrees)
        {
            double ang = -degrees * Math.PI / 180, cos = Math.Round(Math.Cos(ang), 15), sin = Math.Round(Math.Sin(ang), 15);
            double a = cos, b = sin, d = -sin, e = cos, cx = W / 2.0, cy = H / 2.0;
            double c0 = a * -cx + b * -cy + cx, f0 = d * -cx + e * -cy + cy;
            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
            foreach (var p in new[] { new[] { 0, 0 }, new[] { W, 0 }, new[] { W, H }, new[] { 0, H } })
            {
                double x = a * p[0] + b * p[1] + c0, y = d * p[0] + e * p[1] + f0;
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
            }
            int nw = (int)(Math.Ceiling(maxX) - Math.Floor(minX)), nh = (int)(Math.Ceiling(maxY) - Math.Floor(minY));
            double tx = -(nw - W) / 2.0, ty = -(nh - H) / 2.0, c1 = a * tx + b * ty + c0, f1 = d * tx + e * ty + f0;
            var pm = new float[W * H * 4];
            for (int i = 0; i < W * H; i++)
            {
                float al = D[i * 4 + 3] / 255f;
                pm[i * 4] = D[i * 4] * al; pm[i * 4 + 1] = D[i * 4 + 1] * al; pm[i * 4 + 2] = D[i * 4 + 2] * al; pm[i * 4 + 3] = D[i * 4 + 3];
            }
            var o = new Pic(nw, nh, 4);
            double[] col = new double[4], px = new double[4];
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                {
                    double xin = a * (x + 0.5) + b * (y + 0.5) + c1, yin = d * (x + 0.5) + e * (y + 0.5) + f1;
                    if (xin < 0 || xin >= W || yin < 0 || yin >= H) continue;
                    xin -= 0.5; yin -= 0.5;
                    int xi = (int)Math.Floor(xin), yi = (int)Math.Floor(yin);
                    double dx = xin - xi, dy = yin - yi;
                    int x0 = Math.Max(0, xi - 1) * 4, x1 = Math.Max(0, Math.Min(W - 1, xi)) * 4, x2 = Math.Min(W - 1, xi + 1) * 4, x3 = Math.Min(W - 1, xi + 2) * 4;
                    for (int c = 0; c < 4; c++)
                    {
                        for (int j = 0; j < 4; j++)
                        {
                            int row = Math.Max(0, Math.Min(H - 1, yi - 1 + j)) * W * 4 + c;
                            col[j] = Cubic(pm[row + x0], pm[row + x1], pm[row + x2], pm[row + x3], dx);
                        }
                        px[c] = Cubic(col[0], col[1], col[2], col[3], dy);
                    }
                    int di = (y * nw + x) * 4;
                    o.D[di + 3] = Round(px[3]);
                    for (int c = 0; c < 3; c++) o.D[di + c] = px[3] > 0.5 ? Round(px[c] * 255 / px[3]) : (byte)0;
                }
            return o;
        }

        static double Cubic(double v1, double v2, double v3, double v4, double d)
        {
            return v2 + d * (-v1 + v3 + d * (2 * (v1 - v2) + v3 - v4 + d * (-v1 + v2 - v3 + v4)));
        }

        // ---- neighbourhoods (edges repeat the outermost texel)

        // Pillow's GaussianBlur: three box blurs of the width that gives the same spread.
        public Pic Blur(double radius)
        {
            if (radius <= 0) return Copy();
            double s2 = radius * radius / 3, l = Math.Floor((Math.Sqrt(12 * s2 + 1) - 1) / 2);
            double a = (2 * l + 1) * (l * (l + 1) - 3 * s2) / (6 * (s2 - (l + 1) * (l + 1)));
            return Box(l + a, 3);
        }

        public Pic BoxBlur(double radius) { return Box(radius, 1); }

        Pic Box(double radius, int passes)
        {
            var o = new Pic(W, H, C);
            int n = Math.Max(W, H);
            float[] a = new float[n], b = new float[n];
            var plane = new float[W * H];
            for (int c = 0; c < C; c++)
            {
                for (int y = 0; y < H; y++)
                {
                    for (int x = 0; x < W; x++) a[x] = D[(y * W + x) * C + c];
                    for (int p = 0; p < passes; p++) { BoxLine(a, b, W, radius); var t = a; a = b; b = t; }
                    Array.Copy(a, 0, plane, y * W, W);
                }
                for (int x = 0; x < W; x++)
                {
                    for (int y = 0; y < H; y++) a[y] = plane[y * W + x];
                    for (int p = 0; p < passes; p++) { BoxLine(a, b, H, radius); var t = a; a = b; b = t; }
                    for (int y = 0; y < H; y++) o.D[(y * W + x) * C + c] = Round(a[y]);
                }
            }
            return o;
        }

        static void BoxLine(float[] s, float[] d, int n, double radius)
        {
            int r = (int)radius, last = n - 1;
            float frac = (float)(radius - r), inv = (float)(1 / (2 * radius + 1)), acc = 0;
            for (int i = -r; i <= r; i++) acc += s[i < 0 ? 0 : i > last ? last : i];
            for (int x = 0; x < n; x++)
            {
                int lo = x - r - 1, hi = x + r + 1;
                float before = s[lo < 0 ? 0 : lo], after = s[hi > last ? last : hi];
                d[x] = (acc + frac * (before + after)) * inv;
                acc += after - s[lo + 1 < 0 ? 0 : lo + 1 > last ? last : lo + 1];
            }
        }

        public Pic Unsharp(double radius, int percent, int threshold)
        {
            Pic soft = Blur(radius), o = new Pic(W, H, C);
            for (int i = 0; i < D.Length; i++)
            {
                int diff = D[i] - soft.D[i];
                o.D[i] = Math.Abs(diff) > threshold ? (byte)Math.Max(0, Math.Min(255, D[i] + diff * percent / 100)) : D[i];
            }
            return o;
        }

        public Pic Median3()
        {
            var o = new Pic(W, H, C);
            var v = new byte[9];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    for (int c = 0; c < C; c++)
                    {
                        int n = 0;
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                                v[n++] = D[(Math.Max(0, Math.Min(H - 1, y + dy)) * W + Math.Max(0, Math.Min(W - 1, x + dx))) * C + c];
                        Array.Sort(v);
                        o.D[(y * W + x) * C + c] = v[4];
                    }
            return o;
        }

        // The largest (or smallest) texel of each size x size neighbourhood, for grey pictures.
        public Pic Rank(int size, bool largest)
        {
            int r = size / 2;
            Pic mid = new Pic(W, H, 1), o = new Pic(W, H, 1);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int best = D[y * W + x];
                    for (int d = -r; d <= r; d++) { int v = D[y * W + Math.Max(0, Math.Min(W - 1, x + d))]; if (largest ? v > best : v < best) best = v; }
                    mid.D[y * W + x] = (byte)best;
                }
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int best = mid.D[y * W + x];
                    for (int d = -r; d <= r; d++) { int v = mid.D[Math.Max(0, Math.Min(H - 1, y + d)) * W + x]; if (largest ? v > best : v < best) best = v; }
                    o.D[y * W + x] = (byte)best;
                }
            return o;
        }

        // Per channel: f(a, b, c) of three pictures of the same size, cut to 0..255.
        public static Pic Math3(Pic a, Pic b, Pic c, Func<float, float, float, float> f)
        {
            var o = new Pic(a.W, a.H, a.C);
            for (int i = 0; i < o.D.Length; i++) o.D[i] = Clip(f(a.D[i], b.D[i], c.D[i]));
            return o;
        }
    }
}
