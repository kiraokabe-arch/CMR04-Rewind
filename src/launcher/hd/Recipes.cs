using System;
using System.Collections.Generic;
using System.Linq;

namespace Rewind.Hd
{
    // How a CMR04 texture slot is rebuilt from DiRT Rally 2.0 material.
    //
    // Blend    surfaces (road, ground, rock, walls): the slot keeps its own layout and colours
    //          below a crossover frequency and takes everything finer from a DR2 tile, so painted
    //          lines, manholes and the transitions between ground types stay where the track
    //          mesh expects them.
    // Upscale  plain enlargement (cut-outs get a cleaner edge).
    // Canopy   leafy plants: CMR04 plant textures are 1-bit cut-outs drawn for the blur of a CRT,
    //          and enlarging them only makes bigger steps. A plant keeps its shape down to a
    //          couple of texels and where it is light or dark; the edge and the leaves inside
    //          are DR2 cut-outs (leaf clusters, fronds) drawn whole.
    // Tufts    grass cards: DR2 tufts standing on the bottom edge, as many as the original covers.
    // Carpet   foliage seen from above (ground tiles of scrub): a material for Blend.
    static class Recipes
    {
        static byte Clip(double v) { return v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)v; }

        // The whole DR2 tile, repeated `repeat` times along the longer side of the slot, so every
        // slot that uses it lines up with its neighbours. cell: the tile that many texels wide.
        static Pic Tile(Func<int, Pic> cell, int w, int h, double repeat)
        {
            Pic c = cell(Math.Max(4, (int)Math.Round(Math.Max(w, h) / repeat))), o = new Pic(w, h, 3);
            for (int x = 0; x < w; x += c.W)
                for (int y = 0; y < h; y += c.H) o.Paste(c, x, y);
            return o;
        }

        // A DR2 texture as the cell of a tile `period` texels wide.
        public static Pic Cell(Pic source, int period)
        {
            return source.Rgb().Resize(period, Math.Max(4, (int)Math.Round((double)period * source.H / source.W)), Filter.Lanczos);
        }

        // DR2 colour maps carry no lighting: darken the steep parts of the normal map (sun overhead).
        static Pic Relief(Pic tile, Pic normal, double amount)
        {
            var o = new Pic(tile.W, tile.H, 3);
            for (int i = 0, n = tile.W * tile.H; i < n; i++)
            {
                double x = (normal.D[i * 3] - 127.5) / 127.5, y = (normal.D[i * 3 + 1] - 127.5) / 127.5, shade = 1 - amount * Math.Min(3 * (x * x + y * y), 1);
                for (int c = 0; c < 3; c++) o.D[i * 3 + c] = Clip(tile.D[i * 3 + c] * shade);
            }
            return o;
        }

        static Pic BlurWrap(Pic im, double sigma)
        {
            int m = Math.Min((int)Math.Ceiling(sigma * 3) + 1, Math.Min(im.W, im.H));
            return im.WrapPad(m).Blur(sigma).Crop(m, m, m + im.W, m + im.H);
        }

        // Enlarges a tiling texture so that its opposite edges still match.
        static Pic UpscaleWrap(Pic im, int scale)
        {
            const int m = 6;
            return im.WrapPad(m).Resize((im.W + 2 * m) * scale, (im.H + 2 * m) * scale, Filter.Lanczos).Crop(m * scale, m * scale, (m + im.W) * scale, (m + im.H) * scale);
        }

        // orig: RGB slot. crossover: in texels of the original; below it the slot, above it DR2.
        // reach: how large the DR2 structures let through are, in texels (0: the crossover, so
        // only what is finer than the original). With a larger reach the stones, cracks and tufts
        // of the DR2 tile show at their own size, over the layout and the colours of the slot.
        // clean: drop the single-texel noise of the original first (its edges stay), so the grain
        // of the result is DR2's and not the two on top of each other.
        public static Pic Blend(Pic orig, int scale, Func<int, Pic> tileCell, Func<int, Pic> normalCell, double repeat = 1, double crossover = 0.4,
                                double strength = 1, double relief = 0.5, double reach = 0, bool clean = false)
        {
            int w = orig.W * scale, h = orig.H * scale;
            Pic tile = Tile(tileCell, w, h, repeat);
            if (normalCell != null && relief > 0) tile = Relief(tile, Tile(normalCell, w, h, repeat), relief);
            if (clean)
            {
                Pic plain = orig.WrapPad(2).Median3().Crop(2, 2, 2 + orig.W, 2 + orig.H);
                double before = orig.Mean().Sum(), after = plain.Mean().Sum();
                // where the single texels carry the light of the slot (glints on wet tarmac, frost)
                // they are no noise: taking them out would leave it dark and blotchy
                if (Math.Abs(after - before) <= 0.08 * before) orig = plain;
            }
            double sigma = Math.Max(crossover * scale * 0.75, 0.5);
            Pic low = BlurWrap(tile, Math.Max(reach * scale * 0.75, sigma));
            float s = (float)strength;
            // The slot times how much lighter or darker the DR2 tile is than its surroundings. A
            // stone or a crack is at most so much lighter or darker than the surface around it
            // (or pale pebbles on a dark wet road turn into white specks), and what the tile adds
            // to a pale surface is fitted into the room left below white.
            return Pic.Math3(BlurWrap(UpscaleWrap(orig, scale), sigma), tile, low, (b, t, l) =>
            {
                float ratio = Math.Min(Math.Max(1 + s * (t / (l + 1) - 1), 0.4f), 1.8f), more = Math.Max(b * (ratio - 1), 0), room = 256 - b;
                return b * Math.Min(ratio, 1) + more * room / (room + more);
            });
        }

        // Fills the colour under transparent texels with the colour next to them (no dark fringes).
        public static Pic Bleed(Pic rgb, Pic alpha, double sigma = 6)
        {
            int lo, hi;
            alpha.Extrema(out lo, out hi);
            double[] m = hi > 0 ? rgb.Mean(alpha) : new double[3];
            Pic pm = Pic.Multiply(rgb, alpha).Blur(sigma), ab = alpha.Blur(sigma), fill = new Pic(rgb.W, rgb.H, 3);
            for (int i = 0, n = rgb.W * rgb.H; i < n; i++)
                for (int c = 0; c < 3; c++) fill.D[i * 3 + c] = Clip(pm.D[i * 3 + c] * 255.0 / (ab.D[i] + 0.5));
            fill = Pic.Composite(fill, Pic.Solid(rgb.W, rgb.H, (byte)m[0], (byte)m[1], (byte)m[2]), ab.Point(v => v > 2 ? 255 : 0));
            return Pic.Composite(rgb, fill, alpha.Point(v => v > 8 ? 255 : 0));
        }

        public static Pic Upscale(Pic orig, int scale)
        {
            int w = orig.W * scale, h = orig.H * scale;
            Pic rgb = orig.Rgb().Resize(w, h, Filter.Lanczos).Unsharp(scale * 0.7, 70, 2);  // what the enlargement softened
            if (orig.C != 4) return rgb;
            Pic a0 = orig.Alpha(), alpha = a0.Resize(w, h, Filter.Lanczos);
            int lo, hi;
            a0.Extrema(out lo, out hi);
            if (lo < 16 && hi > 240) alpha = alpha.Point(v => (int)((v - 127.5) * 2.5 + 127.5));  // cut-out: steepen the edge the enlargement has blurred
            return Bleed(rgb, alpha).WithAlpha(alpha);
        }

        // The alpha of a surface (wet patches, gloss), enlarged. CMR04 dithers it between two
        // levels, texel by texel, for the blur of a CRT; enlarged as it is, a wet road would be
        // covered in dots, so a dithered alpha is first turned into the smooth one it stands for.
        public static Pic Gloss(Pic alpha, int w, int h)
        {
            int[] jumps = Pic.Difference(alpha, alpha.Median3()).Histogram();
            if (jumps.Skip(60).Sum() > 0.05 * jumps.Sum()) alpha = alpha.WrapPad(3).Blur(1).Crop(3, 3, 3 + alpha.W, 3 + alpha.H);
            return alpha.Resize(w, h, Filter.Bicubic);
        }

        // ---- burnt trees

        static readonly byte[] PaleBark = { 206, 201, 190 };  // the trunk of a gum tree in CMR04's Australia

        // Nearly black wood (the burnt trees of the 2004 game) made pale like the gum trees around
        // it. The grain and the light and shade of the trunk stay; leaves, embers and earth are left
        // alone. across: the trunks run across the picture (a far tree drawn on its side).
        public static Pic Whiten(Pic image, int scale, bool across)
        {
            int w = image.W, h = image.H, n = w * h;
            Pic rgb = image.Rgb(), alpha = image.Alpha(), wood = new Pic(w, h, 1), other = new Pic(w, h, 1);
            for (int i = 0; i < n; i++)
            {
                int r = rgb.D[i * 3], g = rgb.D[i * 3 + 1], b = rgb.D[i * 3 + 2], hi = Math.Max(r, b);
                bool green = g * 100 > hi * 108;
                if (green || (r - b) * 100 > r * 30 + 800) other.D[i] = 255;  // leaves; earth and dead leaves are brown
                if (!green && r + g + b < 165 && alpha.D[i] > 127 && (hi - Math.Min(g, b)) * 100 < hi * 40 + 1200) wood.D[i] = 255;  // charcoal is grey
            }
            // charcoal has light flecks: close them, so the trunk is one piece
            int k = 2 * (scale / 2) + 1;
            wood = Majority(wood.Rank(k, true).Rank(k, false), k);
            // a trunk is long; dark gaps between the leaves and dark ground are not, along the trunks
            int reach = 3 * scale;
            wood = Line(Line(wood, reach, across, false), reach, across, true);
            for (int i = 0; i < n; i++) if (other.D[i] == 255 || alpha.D[i] <= 127) wood.D[i] = 0;
            Pic lum = rgb.Luma(), low = lum.Blur(scale * 1.5 + 0.5), shade = lum.Blur(scale * 4 + 1);
            double mean = wood.Count255() > 0 ? Math.Max(lum.Mean(wood)[0], 1) : 1;
            Pic pale = new Pic(w, h, 3);
            for (int i = 0; i < n; i++)
            {
                double light = Math.Min(Math.Max(0.72 + 0.28 * shade.D[i] / mean, 0.72), 1.12);
                int grain = Math.Max(0, Math.Min(255, lum.D[i] - low.D[i] + 128)) - 128;
                for (int c = 0; c < 3; c++) pale.D[i * 3 + c] = Clip(PaleBark[c] * light + grain * 0.9);
            }
            return Pic.Composite(pale, rgb, wood.Blur(Math.Max(0.6, scale * 0.35))).WithAlpha(alpha);
        }

        // Majority of a k x k square: the median of a black and white picture.
        static Pic Majority(Pic mask, int k)
        {
            int r = k / 2, w = mask.W, h = mask.H;
            var o = new Pic(w, h, 1);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int on = 0;
                    for (int dy = -r; dy <= r; dy++)
                        for (int dx = -r; dx <= r; dx++)
                            if (mask.D[Math.Max(0, Math.Min(h - 1, y + dy)) * w + Math.Max(0, Math.Min(w - 1, x + dx))] >= 128) on++;
                    o.D[y * w + x] = (byte)(on * 2 > k * k ? 255 : 0);
                }
            return o;
        }

        // The least (or largest) of 2r+1 texels along a line, across or up; nothing beyond the edges.
        static Pic Line(Pic mask, int r, bool across, bool largest)
        {
            int w = mask.W, h = mask.H;
            var o = new Pic(w, h, 1);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int best = largest ? 0 : 255;
                    for (int d = -r; d <= r; d++)
                    {
                        int xx = across ? x + d : x, yy = across ? y : y + d;
                        int v = xx < 0 || yy < 0 || xx >= w || yy >= h ? 0 : mask.D[yy * w + xx];
                        best = largest ? Math.Max(best, v) : Math.Min(best, v);
                    }
                    o.D[y * w + x] = (byte)best;
                }
            return o;
        }

        // ---- plants

        // Boxes of the separate cut-outs of a DR2 foliage atlas, largest first.
        public static List<Pic> Sprites(Pic atlas)
        {
            const int grid = 8;
            int w = Math.Max(1, atlas.W / grid), h = Math.Max(1, atlas.H / grid);
            Pic small = atlas.Alpha().Resize(w, h, Filter.Box);
            var solid = new bool[w * h];
            for (int i = 0; i < solid.Length; i++) solid[i] = small.D[i] > 12;
            var found = new List<int[]>();  // count, box
            var stack = new Stack<int>();
            for (int start = 0; start < solid.Length; start++)
            {
                if (!solid[start]) continue;
                solid[start] = false;
                stack.Push(start);
                int count = 0, x0 = w, y0 = h, x1 = 0, y1 = 0;
                while (stack.Count > 0)
                {
                    int p = stack.Pop(), x = p % w, y = p / w;
                    count++;
                    x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y);
                    for (int nx = x - 1; nx <= x + 1; nx++)
                        for (int ny = y - 1; ny <= y + 1; ny++)
                            if (nx >= 0 && nx < w && ny >= 0 && ny < h && solid[ny * w + nx]) { solid[ny * w + nx] = false; stack.Push(ny * w + nx); }
                }
                if (count >= 6) found.Add(new[] { count, x0 * grid, y0 * grid, Math.Min(atlas.W, (x1 + 1) * grid), Math.Min(atlas.H, (y1 + 1) * grid) });
            }
            return found.OrderByDescending(f => f[0]).Select(f => atlas.Crop(f[1], f[2], f[3], f[4])).ToList();
        }

        // Width of the bark strip some branch cards keep along their left edge.
        public static int Strip(Pic alpha)
        {
            int w = alpha.W, h = alpha.H, x = 0;
            Func<int, bool> opaque = col => { for (int y = 0; y < h; y++) if (alpha.D[y * w + col] <= 200) return false; return true; };
            while (x < w * 0.6 && opaque(x)) x++;
            if (x == 0 || x >= w * 0.6) return 0;
            for (int y = 0; y < h; y++) if (alpha.D[y * w + x] < 128) return x;
            return 0;
        }

        sealed class Rng
        {
            uint s;
            public Rng(int seed) { s = unchecked((uint)((ulong)(uint)seed * 2654435761UL)); if (s == 0) s = 1; }
            public double Next() { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return s / 4294967296.0; }
        }

        static Pic Scaled(Pic s, double k) { return s.Resize(Math.Max(2, (int)Math.Round(s.W * k)), Math.Max(2, (int)Math.Round(s.H * k)), Filter.Lanczos); }

        static List<Pic> Ready(List<Pic> sprites, double size) { return sprites.Select(s => Scaled(s, size / Math.Max(s.W, s.H))).ToList(); }

        static void Centred(Pic layer, Pic s, double x, double y) { layer.Over(s, (int)Math.Round(x - s.W / 2.0), (int)Math.Round(y - s.H / 2.0)); }

        // orig: RGBA plant card or billboard. sprites: RGBA cut-outs of DR2 foliage, drawn about
        // leaf (texels of the result) large wherever the original has leaves; a cut-out is drawn
        // whole or not at all, so the outline is made of leaves. Light and shade follow the
        // original down to `crossover` texels. wood: nearly black parts (trunk, stems) are kept,
        // smoothed, under the leaves. pale: so are white and pale grey ones (the trunk and boughs
        // of a birch or a gum tree). bark: the cell of a DR2 bark map for the strip along the edge.
        public static Pic Canopy(Pic orig, int scale, List<Pic> sprites, double leaf, Func<int, Pic> bark, double density, bool wood, double crossover, int seed, bool pale)
        {
            int w0 = orig.W, h0 = orig.H, W = w0 * scale, H = h0 * scale;
            Pic rgb0 = orig.Rgb(), a0 = orig.Alpha();
            int strip = Strip(a0);
            Pic leaf0 = new Pic(w0, h0, 1), dark0 = new Pic(w0, h0, 1), pale0 = new Pic(w0, h0, 1);
            for (int i = 0; i < w0 * h0; i++)
            {
                int r = rgb0.D[i * 3], g = rgb0.D[i * 3 + 1], b = rgb0.D[i * 3 + 2], hi = Math.Max(r, Math.Max(g, b)), lo = Math.Min(r, Math.Min(g, b));
                if (a0.D[i] < 128 || i % w0 < strip) continue;
                if (wood && r + g + b < 150 && g < Math.Max(r, b) * 1.15) dark0.D[i] = 255;
                else if (pale && r + g + b > 330 && hi - lo < 0.22 * hi && g <= Math.Max(r, b) * 1.04) pale0.D[i] = 255;
                else leaf0.D[i] = 255;
            }
            // a pale texel or two on their own are light on a leaf; three together are a bough
            Pic bough0 = Pic.Multiply(pale0, pale0.BoxBlur(1).Point(v => v > 80 ? 255 : 0));
            leaf0 = Pic.Lighter(leaf0, Pic.Subtract(pale0, bough0));
            // nearly black texels (trunk, stems, deep shade) are drawn as they are, smoothed, under
            // the leaves; those next to leaves get leaves over them as well, so only bare wood stays
            Pic wood0 = Pic.Lighter(dark0, bough0);
            leaf0 = Pic.Lighter(leaf0, Pic.Multiply(dark0, leaf0.Rank(5, true)));
            Pic up = Bleed(rgb0, a0.Threshold(128), 2).Resize(W, H, Filter.Lanczos);
            Pic shape = leaf0.Resize(W, H, Filter.Bicubic).Blur(scale * 0.7);
            Pic stems = wood0.Resize(W, H, Filter.Bicubic).Blur(scale * 0.45).Point(v => (int)((v - 127.5) * 4 + 127.5));

            var layer = new Pic(W, H, 4);
            layer.Over(up.WithAlpha(stems), 0, 0);
            var rand = new Rng(seed);
            List<Pic> ready = Ready(sprites, leaf);
            // two layers of clusters: a dense dark one well inside the outline (the shaded inside of
            // the plant, so no sky shows where the original was solid), then the lit ones up to it
            Pic deep = shape.Blur(leaf * 0.15);
            for (int pass = 0; pass < 2; pass++)
            {
                Pic inside = pass == 0 ? deep : shape;
                int level = pass == 0 ? 215 : 140;
                double dark = pass == 0 ? 0.42 : 0.62, lit = pass == 0 ? 0.6 : 1.0, step = Math.Max(3.0, leaf * (pass == 0 ? 0.26 : 0.36) / Math.Max(density, 0.05));
                var spots = new List<double[]>();
                for (double y = step / 2; y < H; y += step)
                    for (double x = step / 2; x < W; x += step)
                    {
                        double px = x + (rand.Next() - 0.5) * step, py = y + (rand.Next() - 0.5) * step;
                        if (strip * scale <= px && px < W && 0 <= py && py < H && inside.D[(int)py * W + (int)px] > level) spots.Add(new[] { px, py });
                    }
                double[] keys = spots.Select(s => rand.Next()).ToArray();
                int n = 0;
                foreach (int i in Enumerable.Range(0, spots.Count).OrderBy(i => keys[i]))
                {
                    Pic s = ready[(int)(rand.Next() * ready.Count) % ready.Count];
                    if (rand.Next() < 0.5) s = s.FlipX();
                    s = Scaled(s, 0.8 + 0.4 * rand.Next()).Rotate(rand.Next() * 360).Shaded(dark + (lit - dark) * ++n / spots.Count);
                    Centred(layer, s, spots[i][0], spots[i][1]);
                }
            }
            // thin foliage (a few leaves along a bough): where the clusters have left leaves bare,
            // small clusters are added until the plant covers what it covered, or it would come
            // out thinner
            double fine = Math.Max(3.0, leaf * 0.2), target = a0.Covered();
            for (int lap = 0; lap < 2 && layer.Alpha().Covered() < target; lap++)
            {
                Pic have = layer.Alpha().Blur(scale * 0.5);
                var spots = new List<int[]>();
                for (double y = fine / 2; y < H; y += fine)
                    for (double x = fine / 2; x < W; x += fine)
                    {
                        int px = (int)(x + (rand.Next() - 0.5) * fine), py = (int)(y + (rand.Next() - 0.5) * fine);
                        if (strip * scale <= px && px < W && 0 <= py && py < H && shape.D[py * W + px] > 100 && have.D[py * W + px] < 90) spots.Add(new[] { px, py });
                    }
                double[] keys = spots.Select(s => rand.Next()).ToArray();
                int n = 0;
                foreach (int i in Enumerable.Range(0, spots.Count).OrderBy(i => keys[i]))
                {
                    if (n++ % 24 == 0 && layer.Alpha().Covered() >= target) break;
                    Pic s = ready[(int)(rand.Next() * ready.Count) % ready.Count];
                    s = Scaled(s, 0.45 + 0.2 * rand.Next()).Rotate(rand.Next() * 360).Shaded(0.8 + 0.2 * rand.Next());
                    Centred(layer, s, spots[i][0], spots[i][1]);
                }
            }

            Pic alpha = layer.Alpha(), leaves = Bleed(layer.Rgb(), alpha, 3);
            double sigma = Math.Max(crossover * scale * 0.75, 0.5);
            Pic lowOrig = Bleed(up, Pic.Lighter(shape, stems), Math.Max(2.0, leaf * 0.3)).Blur(sigma);
            Pic rgb = Pic.Math3(lowOrig, leaves, leaves.Blur(sigma * 1.5), (b, t, l) => b * Math.Min(Math.Max(t / (l + 1), 0.5f), 2.0f));
            rgb = Pic.Composite(up, rgb, stems);
            if (strip > 0)
            {
                Pic column = rgb0.Crop(0, 0, strip, h0);
                rgb.Paste(bark != null ? Blend(column, scale, bark, null) : column.Resize(strip * scale, H, Filter.Lanczos), 0, 0);
                alpha.FillRect(0, 0, strip * scale, H, 255);
            }
            return Bleed(rgb, alpha).WithAlpha(alpha);
        }

        // Foliage seen from above, as a repeating square tile for Blend: DR2 leaf clusters about
        // leaf texels large over each other until nothing shows through, the lower ones darker.
        public static Pic Carpet(List<Pic> sprites, double leaf, int side)
        {
            var rand = new Rng(7);
            List<Pic> ready = Ready(sprites, leaf);
            double[] m = ready[0].Rgb().Mean();
            Pic tile = Pic.Solid(side, side, (byte)(int)((int)(m[0] + 0.5) * 0.35), (byte)(int)((int)(m[1] + 0.5) * 0.35), (byte)(int)((int)(m[2] + 0.5) * 0.35), 255);
            int count = (int)(14 * (side / leaf) * (side / leaf)) + 4;
            for (int n = 0; n < count; n++)
            {
                Pic s = ready[(int)(rand.Next() * ready.Count) % ready.Count];
                if (rand.Next() < 0.5) s = s.FlipX();
                s = Scaled(s, 0.8 + 0.4 * rand.Next()).Rotate(rand.Next() * 360).Shaded(0.45 + 0.55 * (n + 1) / count);
                int x = (int)(rand.Next() * side), y = (int)(rand.Next() * side);
                for (int dx = -side; dx <= 0; dx += side)
                    for (int dy = -side; dy <= 0; dy += side) tile.Over(s, x + dx, y + dy);
            }
            return tile.Rgb();
        }

        // Grass cards: DR2 tufts standing on the bottom edge, evenly spread, repeating across the
        // side edges, until they cover what the original covers. size: spacing, share of the
        // width. A tuft is as tall as the plants of the original card, whatever its width.
        public static Pic Tufts(Pic orig, int scale, List<Pic> sprites, double size, double density, double match, int seed)
        {
            int w0 = orig.W, h0 = orig.H, W = w0 * scale, H = h0 * scale;
            Pic a0 = orig.Alpha();
            int top = h0, bottom = 0;
            for (int i = 0; i < w0 * h0; i++) if (a0.D[i] >= 40) { top = Math.Min(top, i / w0); bottom = Math.Max(bottom, i / w0 + 1); }
            if (bottom == 0) { top = 0; bottom = h0; }
            double ground = bottom * scale, tall = (bottom - top) * scale, target = Math.Min(0.95, density * 1.15 * a0.Covered());
            var rand = new Rng(seed);
            var layer = new Pic(W, H, 4);
            int columns = Math.Max(2, (int)Math.Round(W / Math.Max(8.0, size * W)));
            double step = (double)W / columns;
            for (int lap = 0; lap < 12 && layer.Alpha().Covered() < target; lap++)  // whole rows of evenly spaced tufts until the cover is reached
            {
                double[] keys = Enumerable.Range(0, columns).Select(i => rand.Next()).ToArray();
                foreach (int i in Enumerable.Range(0, columns).OrderBy(i => keys[i]))
                {
                    Pic s = sprites[(int)(rand.Next() * sprites.Count) % sprites.Count];
                    if (rand.Next() < 0.5) s = s.FlipX();
                    s = Scaled(s, Math.Min(tall * (0.65 + 0.35 * rand.Next()) / s.H, 0.4 * scale)).Shaded(0.8 + 0.2 * rand.Next());  // not enlarged past its own detail
                    int x = (int)Math.Round((i + rand.Next()) * step - s.W / 2.0);
                    for (int dx = -W; dx <= W; dx += W) layer.Over(s, x + dx, (int)Math.Round(ground - s.H));
                }
            }
            Pic alpha = layer.Alpha(), rgb = layer.Rgb();
            int lo, hi;
            alpha.Extrema(out lo, out hi);
            if (match > 0 && hi > 0)
            {   // the colour of the original stalks
                int[] want = Pic.Composite(orig.Rgb(), new Pic(w0, h0, 3), a0.Threshold(128)).MeanColour(), have = Pic.Composite(rgb, new Pic(W, H, 3), alpha).MeanColour();
                double cw = Math.Max(1e-3, a0.Covered()), ch = Math.Max(1e-3, alpha.Mean()[0] / 255);
                var gain = new double[3];
                for (int c = 0; c < 3; c++) gain[c] = Math.Min(2.5, Math.Max(0.4, 1 + match * (want[c] / cw / Math.Max(1.0, have[c] / ch) - 1)));
                var o = new Pic(W, H, 3);
                for (int i = 0; i < o.D.Length; i++) o.D[i] = (byte)Math.Min(255, (int)(rgb.D[i] * gain[i % 3]));
                rgb = o;
            }
            return Bleed(rgb, alpha).WithAlpha(alpha);
        }
    }
}
