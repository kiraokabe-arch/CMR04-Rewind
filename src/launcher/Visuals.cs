using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Rewind
{
    // Pictures drawn in code: nothing of the game's artwork is in the launcher.
    abstract class Art : FrameworkElement
    {
        protected static Brush Fill(string colour, double opacity = 1)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colour)) { Opacity = opacity };
            b.Freeze();
            return b;
        }

        protected static Pen Line(string colour, double width, double opacity = 1)
        {
            var p = new Pen(Fill(colour, opacity), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            p.Freeze();
            return p;
        }

        protected static Geometry Path(string data)
        {
            Geometry g = Geometry.Parse(data);
            g.Freeze();
            return g;
        }

        protected static Geometry Polygon(params Point[] p)
        {
            var g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open()) { c.BeginFigure(p[0], true, true); c.PolyLineTo(p.Skip(1).ToList(), false, false); }
            g.Freeze();
            return g;
        }

        protected static Brush Gradient(Point from, Point to, params object[] stops)
        {
            var b = new LinearGradientBrush { StartPoint = from, EndPoint = to };
            for (int i = 0; i < stops.Length; i += 2)
                b.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString((string)stops[i]), Convert.ToDouble(stops[i + 1])));
            b.Freeze();
            return b;
        }

        protected static Brush Glow(double x, double y, double r, string inner, string outer)
        {
            var b = new RadialGradientBrush((Color)ColorConverter.ConvertFromString(inner), (Color)ColorConverter.ConvertFromString(outer))
            { MappingMode = BrushMappingMode.Absolute, Center = new Point(x, y), GradientOrigin = new Point(x, y), RadiusX = r, RadiusY = r };
            b.Freeze();
            return b;
        }

        // A spruce, from the middle of its foot.
        protected static void Spruce(StreamGeometryContext c, double x, double y, double h)
        {
            c.BeginFigure(new Point(x, y - h), true, true);
            double w = h * 0.19;
            for (int side = 1; side >= -1; side -= 2)
                for (int k = 0; k < 4; k++)
                {
                    int i = side > 0 ? k : 3 - k;
                    Point tip = new Point(x + side * w * (i + 1) / 4, y - h * (3 - i) / 4 - h * 0.06), notch = new Point(x + side * w * (i + 1) / 8, y - h * (3 - i) / 4 - h * 0.1);
                    c.LineTo(side > 0 ? tip : notch, false, false);
                    c.LineTo(side > 0 ? notch : tip, false, false);
                }
        }

        protected static FormattedText Label(Visual on, string text, double size, Brush brush)
        {
            return new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, brush, VisualTreeHelper.GetDpi(on).PixelsPerDip);
        }
    }

    // The two arrows of the project: rewind.
    sealed class Logo : Art
    {
        public Logo(double height) { Height = height; Width = height * 1.375; }

        protected override void OnRender(DrawingContext d)
        {
            d.PushTransform(new ScaleTransform(Height / 64, Height / 64));
            d.DrawGeometry(Fill("#F0562E"), null, Path("M40,0 L0,32 L40,64 Z M88,0 L48,32 L88,64 Z"));
        }
    }

    // The picture behind the title of the first page: a gravel road at sunset.
    sealed class HeroArt : Art
    {
        const double W = 1280, H = 300;

        protected override void OnRender(DrawingContext d)
        {
            double k = Math.Max(ActualWidth / W, ActualHeight / H);
            d.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
            d.PushTransform(new MatrixTransform(k, 0, 0, k, ActualWidth - W * k, ActualHeight - H * k));

            d.DrawRectangle(Gradient(new Point(0, 0), new Point(0, 1), "#14171D", 0, "#241F23", 0.35, "#5A2C22", 0.62, "#B4532B", 0.8), null, new Rect(0, 0, W, H));
            d.DrawRectangle(Glow(930, 178, 330, "#C8FFB25E", "#00FFB25E"), null, new Rect(0, 0, W, H));
            d.DrawEllipse(Fill("#FFD9A0"), null, new Point(930, 176), 24, 24);

            d.DrawGeometry(Fill("#6B3527"), null, Path("M0,190 L90,160 190,182 300,138 420,178 540,148 680,186 800,152 900,184 1010,150 1120,180 1210,156 1280,172 V300 H0 Z"));
            d.DrawGeometry(Fill("#3F2522"), null, Path("M0,214 C150,186 260,212 400,200 C560,186 640,210 780,204 C900,198 1010,214 1120,194 C1190,182 1240,190 1280,186 V300 H0 Z"));
            Forest(d, "#2A1C1D", 7, 46, (x, r) => 216 - 8 * Math.Sin(x / 130), 18, 30, x => x > 820 && x < 1010);
            d.DrawGeometry(Fill("#241A1B"), null, Path("M0,226 C200,206 420,224 640,216 C840,208 1000,226 1280,206 V300 H0 Z"));

            // the road comes over the crest and sweeps towards the viewer
            d.DrawGeometry(Gradient(new Point(0, 0), new Point(0, 1), "#E08A4A", 0, "#A85A2D", 0.35, "#5B2F1B", 1), null,
                Path("M893,215 C880,222 800,226 772,236 C736,250 900,252 872,270 C846,286 650,288 520,300 H1010 C1060,282 1030,262 966,250 C918,241 892,236 918,226 C930,221 926,217 921,215 Z"));
            d.DrawGeometry(null, Line("#3A1F16", 2, 0.6), Path("M905,218 C880,228 800,230 796,240 C794,252 930,252 920,274 C914,288 800,292 740,300"));
            Car(d, 862, 259);

            d.DrawGeometry(Fill("#121014"), null, Path("M0,252 C120,236 260,250 380,262 C470,272 540,284 600,300 H0 Z"));
            d.DrawGeometry(Fill("#121014"), null, Path("M1280,232 C1200,236 1130,252 1090,276 C1078,284 1074,292 1072,300 H1280 Z"));
            Forest(d, "#121014", 3, 20, (x, r) => x < 640 ? 262 + x / 26 : 262 - (x - 1100) / 8, 64, 120, x => x > 330 && x < 1110);

            // the title sits on the left
            d.DrawRectangle(Gradient(new Point(0, 0), new Point(1, 0), "#F0101216", 0, "#B0101216", 0.38, "#00101216", 0.66), null, new Rect(0, 0, W, H));
            d.DrawRectangle(Gradient(new Point(0, 0), new Point(0, 1), "#FF101216", 0, "#00101216", 0.3, "#00101216", 0.72, "#FF101216", 1), null, new Rect(0, 0, W, H + 1));
        }

        static void Forest(DrawingContext d, string colour, int seed, int count, Func<double, double, double> ground, double low, double high, Func<double, bool> clearing)
        {
            var random = new Random(seed);
            var g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open())
                for (int i = 0; i < count; i++)
                {
                    double x = (i + random.NextDouble()) * W / count, r = random.NextDouble();
                    if (!clearing(x)) Spruce(c, x, ground(x, r) + 4, low + r * (high - low));
                }
            g.Freeze();
            d.DrawGeometry(Fill(colour), null, g);
        }

        // A hatchback sliding towards us, with its dust behind.
        static void Car(DrawingContext d, double x, double y)
        {
            for (int i = 0; i < 7; i++) d.DrawEllipse(Fill("#F0B27A", 0.16 - i * 0.016), null, new Point(x + 30 + i * 15, y + 2 - i * 2.2), 15 + i * 5, 6 + i * 2.8);
            d.PushTransform(new TranslateTransform(x, y));
            d.DrawEllipse(Fill("#000000", 0.35), null, new Point(0, 7), 30, 4);
            d.DrawGeometry(Fill("#14161B"), null, Path("M-30,4 C-31,-3 -27,-6 -17,-8 L-9,-16 C-7,-18 9,-19 13,-17 L22,-9 C28,-8 30,-4 29,4 Z"));
            d.DrawGeometry(Fill("#14161B"), null, Path("M13,-19 H27 V-16.5 H24 L22,-9 H18 L19,-16.5 H13 Z"));
            d.DrawGeometry(Fill("#D98B57"), null, Path("M-12,-9 L-6,-15 H2 V-9 Z M4.5,-9 V-15 H11 L17,-9 Z"));
            d.DrawGeometry(Fill("#D93A1E"), null, Path("M-29,-1 L29,-3 V0 L-30,2 Z"));
            foreach (int w in new[] { -18, 17 }) { d.DrawEllipse(Fill("#0B0C0F"), null, new Point(w, 4), 6, 6); d.DrawEllipse(Fill("#C9CED6"), null, new Point(w, 4), 2.6, 2.6); }
            d.DrawEllipse(Glow(0, 0, 1, "#FFFFE9B8", "#00FFE9B8"), null, new Point(-29, -2), 1, 1);
            d.DrawGeometry(Gradient(new Point(1, 0), new Point(0, 0), "#B0FFE3A8", 0, "#00FFE3A8", 1), null, Path("M-29,-3.5 L-96,-9 V11 L-29,-0.5 Z"));
            d.DrawEllipse(Fill("#FFF3D6"), null, new Point(-29, -2), 2.2, 2.2);
            d.Pop();
        }
    }

    // What the player sees: the scene grows with the field of view, the dashed frame is what the
    // original game would show, and the HUD follows its switches.
    class ViewArt : Art
    {
        public double Aspect = 16.0 / 9, Factor = 1;
        public bool Wide = true, Speedo = true, Times = true, Bar = true, Notes = true;

        // The screen: as large as it fits.
        protected Rect Frame
        {
            get
            {
                double w = Math.Min(ActualWidth, ActualHeight * Aspect), h = w / Aspect;
                return new Rect((ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h);
            }
        }

        protected override void OnRender(DrawingContext d)
        {
            Rect frame = Frame;
            double w = frame.Width, h = frame.Height;
            d.PushClip(new RectangleGeometry(frame, 6, 6));
            Scene(d, frame, w / 2 / Factor);
            Hud(d, frame);
            d.Pop();
            d.DrawRoundedRectangle(null, Line("#454D5B", 1), frame, 6, 6);
            if (Factor < 1.01) return;
            var old = new Rect(frame.X + w / 2 * (1 - 1 / Factor), frame.Y + h / 2 * (1 - 1 / Factor), w / Factor, h / Factor);
            var dashes = new Pen(Brushes.White, 1.5) { DashStyle = new DashStyle(new double[] { 5, 4 }, 0) };
            d.DrawRectangle(null, dashes, old);
            FormattedText text = Label(this, T.L("Originale", "Original"), 12, Brushes.White);
            d.DrawRectangle(Fill("#101216", 0.8), null, new Rect(old.X + 1, old.Bottom - text.Height - 7, text.Width + 12, text.Height + 6));
            d.DrawText(text, new Point(old.X + 7, old.Bottom - text.Height - 4));
        }

        // Pinhole view of a road through a forest; unit: pixels per tangent.
        void Scene(DrawingContext d, Rect f, double unit)
        {
            double cx = f.X + f.Width / 2, cy = f.Y + f.Height * 0.46;
            Func<double, double, double, Point> at = (x, y, z) => new Point(cx + x / z * unit, cy + y / z * unit);
            d.DrawRectangle(Gradient(new Point(0, 0), new Point(0, 1), "#3B5B78", 0, "#9FB6C2", 0.46), null, f);
            d.DrawRectangle(Gradient(new Point(0, 0), new Point(0, 1), "#7C8458", 0, "#4B5A32", 0.4, "#33411F", 1), null, new Rect(f.X, cy, f.Width, f.Bottom - cy));
            d.DrawGeometry(Fill("#5E7B80"), null, Polygon(at(-40, 0, 10), at(-26, -5, 10), at(-15, -2, 10), at(-5, -4, 10), at(6, -1.5, 10), at(17, -5.5, 10), at(28, -2, 10), at(40, 0, 10)));
            d.DrawGeometry(Gradient(new Point(0, 0), new Point(0, 1), "#C39A6B", 0, "#8D6238", 1), null, Polygon(at(-1.3, 1, 40), at(1.3, 1, 40), at(1.3, 1, 0.45), at(-1.3, 1, 0.45)));
            foreach (double x in new[] { -0.5, 0.5 }) d.DrawGeometry(Fill("#7A532F", 0.55), null, Polygon(at(x - 0.12, 1, 40), at(x + 0.12, 1, 40), at(x + 0.12, 1, 0.45), at(x - 0.12, 1, 0.45)));
            var random = new Random(11);
            for (int i = 0; i < 17; i++)
            {
                double z = 22 * Math.Pow(0.865, i), far = Math.Min(1, z / 16);
                var g = new StreamGeometry();
                using (StreamGeometryContext c = g.Open())
                    foreach (int side in new[] { -1, 1 })
                        for (int k = 0; k < 6; k++)
                        {
                            double x = side * (2.7 + k * 2.6 + random.NextDouble() * 1.8), tall = 2.4 + random.NextDouble() * 1.8;
                            Point foot = at(x, 1, z);
                            if (foot.X > f.X - 200 && foot.X < f.Right + 200) Spruce(c, foot.X, foot.Y, tall / z * unit);
                        }
                g.Freeze();
                Func<int, int, byte> mix = (a, b) => (byte)(a + (b - a) * far);
                var brush = new SolidColorBrush(Color.FromRgb(mix(0x1C, 0x58), mix(0x2F, 0x76), mix(0x1E, 0x6C)));
                d.DrawGeometry(brush, null, g);
            }
            Car(d, cx, at(0, 1, 1.75).Y, unit * 0.36);
        }

        // The player's car from behind, s wide.
        static void Car(DrawingContext d, double x, double y, double s)
        {
            d.PushTransform(new MatrixTransform(s / 100, 0, 0, s / 100, x, y));
            d.DrawEllipse(Fill("#000000", 0.35), null, new Point(0, 0), 58, 6);
            d.DrawGeometry(Fill("#101216"), null, Path("M-46,-14 H-28 V2 H-46 Z M28,-14 H46 V2 H28 Z"));
            d.DrawGeometry(Fill("#C9371D"), null, Path("M-50,-10 C-52,-30 -46,-40 -40,-42 L-30,-66 C-28,-70 28,-70 30,-66 L40,-42 C46,-40 52,-30 50,-10 Z"));
            d.DrawGeometry(Fill("#1A2430"), null, Path("M-33,-44 L-25,-63 H25 L33,-44 Z"));
            d.DrawGeometry(Fill("#8F2512"), null, Path("M-44,-74 H44 V-69 H-44 Z M-34,-70 H-28 V-62 H-34 Z M28,-70 H34 V-62 H28 Z"));
            d.DrawGeometry(Fill("#FF6A4A"), null, Path("M-48,-36 H-30 V-27 H-49 Z M30,-36 H48 L49,-27 H30 Z"));
            d.DrawGeometry(Fill("#F4F5F7"), null, Path("M-15,-30 H15 V-22 H-15 Z"));
            d.DrawGeometry(Fill("#2A1210"), null, Path("M-50,-16 H50 V-9 H-50 Z"));
            d.Pop();
        }

        // Places and sizes of the game's own 640 x 480 layout.
        void Hud(DrawingContext d, Rect f)
        {
            double kx = f.Width / 640, ky = f.Height / 480, s = Wide ? Math.Min(1, 4.0 / 3 / Aspect) : 1;
            Func<double, double, double, double, Rect> box = (x, y, bw, bh) => new Rect(f.X + x * kx, f.Y + y * ky, bw * kx, bh * ky);
            if (Bar)
            {
                d.DrawRectangle(Brushes.White, null, box(30, 42, 580, 3));
                d.DrawEllipse(Fill("#E3122D"), null, new Point(f.X + 190 * kx, f.Y + 43.5 * ky), 4, 4);
            }
            if (Times)
                foreach (double x in new[] { 54 * s, 640 - (640 - 503) * s })
                {
                    d.DrawRoundedRectangle(Fill("#101216", 0.7), null, box(x, 66, 82 * s, 40), 2, 2);
                    d.DrawRectangle(Fill("#F5BD54"), null, box(x + 8 * s, 74, 34 * s, 6));
                    d.DrawRectangle(Brushes.White, null, box(x + 8 * s, 88, 62 * s, 9));
                }
            if (Notes)
            {
                d.PushTransform(new MatrixTransform(kx * s, 0, 0, ky, f.X + 320 * kx, f.Y + 100 * ky));
                d.DrawGeometry(null, Line("#101216", 20), Path("M-16,28 V4 C-16,-12 -8,-16 14,-16"));
                d.DrawGeometry(null, Line("#FFFFFF", 12), Path("M-16,28 V4 C-16,-12 -8,-16 14,-16"));
                d.DrawGeometry(Fill("#FFFFFF"), Line("#101216", 3), Path("M14,-36 L42,-16 L14,4 Z"));
                d.Pop();
            }
            if (Speedo)
            {
                d.PushTransform(new MatrixTransform(kx * s, 0, 0, ky, f.X + (640 - 100 * s) * kx, f.Y + 388 * ky));
                d.DrawEllipse(Fill("#101216", 0.55), Line("#FFFFFF", 4), new Point(), 62, 62);
                for (int i = 0; i < 9; i++)
                {
                    double a = (135 + i * 27) * Math.PI / 180;
                    d.DrawLine(Line(i > 6 ? "#FF4A33" : "#FFFFFF", 5), new Point(Math.Cos(a) * 46, Math.Sin(a) * 46), new Point(Math.Cos(a) * 54, Math.Sin(a) * 54));
                }
                d.DrawLine(Line("#FF4A33", 6), new Point(), new Point(-34, -26));
                d.DrawEllipse(Brushes.White, null, new Point(), 6, 6);
                d.Pop();
            }
        }
    }

    // The performance monitor over the game, as perf.cpp of the core draws it but larger.
    sealed class MonitorArt : ViewArt
    {
        public bool On, Full;
        public string Place = "auto", Screen = "";

        DrawingContext d;  // none: only measuring
        double k;  // pixels per unit; the panel is measured on a screen 1080 high

        double Text(string text, double size, double x, double y, string colour = "#F4F5F7", bool right = false, bool bold = false)
        {
            var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size * k, Fill(colour), VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if (d != null) d.DrawText(t, new Point(x * k - (right ? t.Width : 0), y * k - t.Baseline));
            return t.Width / k;
        }

        void Box(double x, double y, double w, double h, double radius, string colour, double opacity = 1) { if (d != null) d.DrawRoundedRectangle(Fill(colour, opacity), null, new Rect(x * k, y * k, w * k, h * k), radius * k, radius * k); }

        // frame times in ms out of 25
        void Graph(double x, double y, double w, double h)
        {
            if (d == null) return;
            var random = new Random(5);
            var p = Enumerable.Range(0, (int)(w / 2)).Select(i =>
            {
                double ms = 6.6 + random.NextDouble() * 0.8 + 0.5 * Math.Sin(i / 9.0);
                if (i % 47 == 30) ms += 6 + 5 * random.NextDouble();
                return new Point((x + i * 2) * k, (y + h * (1 - ms / 25)) * k);
            }).ToList();
            var under = new[] { new Point(p[0].X, (y + h) * k) }.Concat(p).Concat(new[] { new Point(p[p.Count - 1].X, (y + h) * k) }).ToArray();
            d.DrawGeometry(Gradient(new Point(0, 0), new Point(0, 1), "#90F0562E", 0, "#14F0562E", 1), null, Polygon(under));
            var g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open()) { c.BeginFigure(p[0], false, false); c.PolyLineTo(p.Skip(1).ToList(), true, true); }
            d.DrawGeometry(null, Line("#FF8A6B", 1.7 * k), g);
        }

        protected override void OnRender(DrawingContext context)
        {
            Speedo = Times = Bar = Notes = !On;
            base.OnRender(context);
            if (!On) return;
            d = null;
            k = 1;
            Rect f = Frame;
            double w = Full ? 376 : Strip(0, 0), h = Full ? 320 : 38;
            d = context;
            k = Math.Min(f.Height / 1080 * (Full ? 2.4 : 2.0), f.Width * 0.94 / w);
            string place = Place != "auto" ? Place : Full ? "topright" : "topleft";
            double gap = f.Height * 0.04;
            d.PushClip(new RectangleGeometry(f, 6, 6));
            d.PushTransform(new TranslateTransform(place.EndsWith("right") ? f.Right - gap - w * k : f.X + gap, place.StartsWith("bottom") ? f.Bottom - gap - h * k : f.Y + gap));
            if (Full) Panel(w, h); else Strip(w, h);
            d.Pop();
            d.Pop();
        }

        static string Number(double v, int digits = 0) { return v.ToString("F" + digits, T.Culture); }

        void Panel(double w, double h)
        {
            const string soft = "#B4BBC7";
            Box(0, 0, w, h, 12, "#101216", 0.92);
            double x = 18 + Text("144", 52, 16, 58, bold: true);
            Text("FPS", 17, x + 4, 58, "#FF8A6B", bold: true);
            Text("1% low", 13, 258, 29, soft, true);
            Text("118", 26, 258, 58, right: true);
            Text("Frame time", 13, 358, 29, soft, true);
            double unit = Text("ms", 14, 358, 58, soft, true);
            Text(Number(6.9, 1), 26, 354 - unit, 58, right: true);
            Box(18, 76, 340, 90, 6, "#FFFFFF", 0.06);
            for (int i = 1; i <= 2; i++)
            {
                Box(56, 76 + 30 * i, 302, 1, 0, "#FFFFFF", 0.16);
                Text(Number(25.0 * (3 - i) / 3, 1), 12, 49, 80.5 + 30 * i, soft, true);
            }
            Graph(56, 76, 302, 90);
            double y = 194;
            Action<string, double, string, string> load = (name, part, value, more) =>
            {
                Text(name, 14, 18, y, soft);
                Box(68, y - 7.5, 96, 6, 3, "#FFFFFF", 0.12);
                Box(68, y - 7.5, 96 * part, 6, 3, "#F0562E");
                Text(value, 16, 254, y, right: true);
                Text(more, 14, 358, y, soft, true);
                y += 25;
            };
            load("CPU", 0.23, "23%", T.L("core max 71%", "top core 71%"));
            load("GPU", 0.48, "48%", "61 °C");
            load("VRAM", 0.26, Number(2.1, 1) + " GB", T.L("di 8 GB", "of 8 GB"));
            load("RAM", 0.44, Number(14.2, 1) + " GB", T.L("di 32 GB", "of 32 GB"));
            Box(18, y - 11, 340, 1, 0, "#FFFFFF", 0.16);
            Text(Screen, 16, 18, y + 12);
            Text(T.L("La tua scheda video", "Your graphics card"), 14, 358, y + 12, soft, true);
        }

        // Returns the width it takes.
        double Strip(double w, double h)
        {
            const string soft = "#B4BBC7";
            Box(0, 0, w, h, 9, "#101216", 0.92);
            double x = 14;
            Action next = () => { Box(x + 12, 11, 1, 16, 0, "#FFFFFF", 0.2); x += 24; };
            Action<string, string, string> figure = (name, value, unit) =>
            {
                if (name != null) x += Text(name, 13, x, 25.5, soft) + 6;
                x += Text(value, 17, x, 25.5);
                if (unit != null) x += 4 + Text(unit, 13, x + 4, 25.5, soft);
            };
            x += Text("144", 24, x, 25.5, bold: true) + 5;
            x += Text("FPS", 13, x, 25.5, "#FF8A6B", bold: true);
            next(); figure("1% low", "118", null);
            next(); Box(x, 7, 120, 24, 4, "#FFFFFF", 0.06); Graph(x, 7, 120, 24); x += 128; figure(null, Number(6.9, 1), "ms");
            next(); figure("CPU", "23%", null);
            next(); figure("GPU", "48%", null);
            next(); figure("RAM", Number(14.2, 1), "GB");
            next(); return x + Text(Screen, 16, x, 25.5) + 14;
        }
    }

    // How the screen is shared out between the players.
    sealed class SplitArt : Art
    {
        readonly int players, style;  // 0 stacked halves, 1 side by side, 2 quarters, 3 columns
        public SplitArt(int players, int style) { this.players = players; this.style = style; Height = 92; }

        protected override void OnRender(DrawingContext d)
        {
            double h = ActualHeight, w = Math.Min(ActualWidth, h * 21 / 9);
            h = w * 9 / 21;
            double x = (ActualWidth - w) / 2, y = (ActualHeight - h) / 2, g = 3;
            string[] colours = { "#F0562E", "#4C8DD6", "#56CC93" };
            d.DrawRoundedRectangle(Fill("#0B0D10"), Line("#454D5B", 1), new Rect(x, y, w, h), 5, 5);
            int cols = style == 0 ? 1 : style == 3 ? 3 : 2, rows = style == 0 || style == 2 ? 2 : 1;
            double cw = (w - g * (cols + 1)) / cols, ch = (h - g * (rows + 1)) / rows;
            for (int i = 0; i < cols * rows; i++)
            {
                var r = new Rect(x + g + i % cols * (cw + g), y + g + i / cols * (ch + g), cw, ch);
                if (i >= players) { d.DrawRoundedRectangle(Fill("#1E2229"), null, r, 3, 3); continue; }
                d.PushClip(new RectangleGeometry(r, 3, 3));
                d.DrawRectangle(Fill(colours[i], 0.24), null, r);
                double cx = r.X + r.Width / 2, top = r.Y + r.Height * 0.42;
                d.DrawGeometry(Fill(colours[i], 0.55), null, Polygon(new Point(cx - 2, top), new Point(cx + 2, top), new Point(cx + r.Height * 0.62, r.Bottom), new Point(cx - r.Height * 0.62, r.Bottom)));
                d.Pop();
                FormattedText n = Label(this, (i + 1).ToString(), 15, Brushes.White);
                d.DrawText(n, new Point(r.X + 7, r.Y + 3));
            }
        }
    }

    // Steering answer: stick to the right, wheels upwards.
    sealed class CurveArt : Art
    {
        public double Curve = 1, Deadzone;  // deadzone 0-1

        protected override void OnRender(DrawingContext d)
        {
            double w = ActualWidth, h = ActualHeight;
            Pen grid = Line("#2E343F", 1);
            for (int i = 0; i <= 4; i++)
            {
                d.DrawLine(grid, new Point(w * i / 4, 0), new Point(w * i / 4, h));
                d.DrawLine(grid, new Point(0, h * i / 4), new Point(w, h * i / 4));
            }
            if (Deadzone > 0) d.DrawRectangle(Fill("#F5BD54", 0.16), null, new Rect(0, 0, w * Deadzone, h));
            d.DrawLine(new Pen(Fill("#7B8494"), 1.5) { DashStyle = DashStyles.Dash }, new Point(0, h), new Point(w, 0));
            var g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open())
            {
                c.BeginFigure(new Point(0, h), false, false);
                for (int i = 1; i <= 60; i++)
                {
                    double x = i / 60.0, v = x <= Deadzone ? 0 : Math.Pow((x - Deadzone) / (1 - Deadzone), Curve);
                    c.LineTo(new Point(x * w, h - v * h), true, true);
                }
            }
            d.DrawGeometry(null, Line("#F0562E", 3), g);
        }
    }
}
