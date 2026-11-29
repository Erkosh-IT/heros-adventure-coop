using System;
using System.Collections.Generic;
using System.Drawing;

namespace HeroCoopCharacterQA
{
    // Compare native-size client-area captures. No game assembly, renderer, or network is loaded.
    public static class CharacterPixels
    {
        public sealed class Body
        {
            public Rectangle Box;
            public int Pixels, ColorBins, Width, Height, Left, Top, BottomFromFoot;
            public Point CenterOfMass;
            public double SceneAgreement;
            internal readonly Dictionary<Point, Color> Samples = new Dictionary<Point, Color>();
        }

        private static int Difference(Color a, Color b)
        {
            return Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
        }

        private static bool Cyan(Color c)
        {
            return c.R < 95 && c.G > 165 && c.B > 165;
        }

        public static Body Measure(Bitmap scene, Bitmap background, Rectangle box, Point foot)
        {
            if (scene.Size != background.Size || scene.Width < 320 || scene.Height < 200 ||
                (long)scene.Width * scene.Height > 12000000)
                throw new ArgumentException("Expected two unscaled matching game-window captures.");
            Rectangle screen = new Rectangle(Point.Empty, scene.Size);
            if (!screen.Contains(box) || box.Width < 10 || box.Height < 20 ||
                box.Width > 240 || box.Height > 300 || !Rectangle.Inflate(box, 10, 10).Contains(foot))
                throw new ArgumentException("Invalid character bounds or anchor. Use top-left screenshot coordinates.");

            int textured = 0, fixedPixels = 0;
            Rectangle exclude = Rectangle.Inflate(box, 6, 6);
            for (int y = scene.Height / 5; y < scene.Height * 4 / 5; y += 5)
                for (int x = scene.Width / 8; x < scene.Width * 7 / 8; x += 5)
                {
                    if (exclude.Contains(x, y)) continue;
                    Color original = background.GetPixel(x, y);
                    if (Math.Max(Difference(original, background.GetPixel(x + 3, y)),
                                 Difference(original, background.GetPixel(x, y + 3))) < 15) continue;
                    textured++;
                    if (Difference(original, scene.GetPixel(x, y)) <= 16) fixedPixels++;
                }
            double agreement = fixedPixels / (double)Math.Max(textured, 1);
            if (textured < 60 || agreement < 0.84)
                throw new ArgumentException("Scenery changed or too little texture. Keep camera, lighting, window and map fixed.");

            var changed = new bool[box.Width, box.Height];
            for (int y = 0; y < box.Height; y++)
                for (int x = 0; x < box.Width; x++)
                {
                    Color c = scene.GetPixel(x + box.X, y + box.Y);
                    Color b = background.GetPixel(x + box.X, y + box.Y);
                    changed[x, y] = !Cyan(c) && !Cyan(b) && Difference(c, b) >= 16;
                }

            var biggest = new List<Point>();
            var pending = new Queue<Point>();
            for (int y = 0; y < box.Height; y++)
                for (int x = 0; x < box.Width; x++)
                {
                    if (!changed[x, y]) continue;
                    var component = new List<Point>();
                    pending.Enqueue(new Point(x, y));
                    changed[x, y] = false;
                    while (pending.Count != 0)
                    {
                        Point p = pending.Dequeue();
                        component.Add(p);
                        for (int j = Math.Max(0, p.Y - 1); j <= Math.Min(box.Height - 1, p.Y + 1); j++)
                            for (int i = Math.Max(0, p.X - 1); i <= Math.Min(box.Width - 1, p.X + 1); i++)
                                if (changed[i, j])
                                {
                                    changed[i, j] = false;
                                    pending.Enqueue(new Point(i, j));
                                }
                    }
                    if (component.Count > biggest.Count) biggest = component;
                }

            var result = new Body { Box = box, Pixels = biggest.Count, SceneAgreement = agreement };
            var colors = new HashSet<int>();
            int left = box.Width, top = box.Height, right = -1, bottom = -1;
            long sumX = 0, sumY = 0;
            foreach (Point p in biggest)
            {
                var c = scene.GetPixel(p.X + box.X, p.Y + box.Y);
                colors.Add(((c.R >> 3) << 10) | ((c.G >> 3) << 5) | (c.B >> 3));
                result.Samples.Add(new Point(box.X + p.X - foot.X, box.Y + p.Y - foot.Y), c);
                sumX += box.X + p.X; sumY += box.Y + p.Y;
                left = Math.Min(left, p.X); top = Math.Min(top, p.Y);
                right = Math.Max(right, p.X); bottom = Math.Max(bottom, p.Y);
            }
            result.Width = right < left ? 0 : right - left + 1;
            result.Height = bottom < top ? 0 : bottom - top + 1;
            if (biggest.Count > 0)
            {
                result.Left = box.X + left; result.Top = box.Y + top;
                result.BottomFromFoot = box.Y + bottom - foot.Y;
                result.CenterOfMass = new Point((int)(sumX / biggest.Count), (int)(sumY / biggest.Count));
            }
            result.ColorBins = colors.Count;
            return result;
        }

        public static bool HasBody(Body b)
        {
            return b.Pixels >= 120 && b.ColorBins >= 8 && b.Width >= 9 && b.Height >= 20;
        }

        // Alternate idle check for software-rendered captures where the map's lighting
        // evolved by the time a disconnected background could be collected.
        public static int[] FixedRegionChanges(Bitmap a, Bitmap b, Rectangle box)
        {
            if (a.Size != b.Size || !new Rectangle(Point.Empty, a.Size).Contains(box) ||
                box.Width < 10 || box.Height < 20 || box.Width > 240 || box.Height > 300)
                throw new ArgumentException("Incompatible frame pair or bounds.");
            Rectangle neighborhood = Rectangle.Intersect(new Rectangle(Point.Empty, a.Size), Rectangle.Inflate(box, 16, 16));
            int body = 0, ring = 0, ringTotal = 0;
            for (int y = neighborhood.Top; y < neighborhood.Bottom; y++)
                for (int x = neighborhood.Left; x < neighborhood.Right; x++)
                {
                    Color p = a.GetPixel(x, y), q = b.GetPixel(x, y);
                    bool changed = !Cyan(p) && !Cyan(q) && Difference(p,q) >= 19;
                    if (box.Contains(x, y)) { if (changed) body++; }
                    else { ringTotal++; if (changed) ring++; }
                }
            return new[] { body, box.Width * box.Height, ring, ringTotal };
        }

        // Hand-inspected model-100 crops at the same pixel scale. The sample stays inside
        // hair and coat of the standing figure, away from nearby foliage and branch tips.
        public static Body StandingInterior(Bitmap image, Point foot)
        {
            var result = new Body();
            for (int y = -113; y <= -37; y++)
            {
                if (y > -78 && y < -68) continue;
                int radius = y <= -78 ? 14 : 10;
                for (int x = -radius; x <= radius; x++)
                    result.Samples.Add(new Point(x,y), image.GetPixel(foot.X + x, foot.Y + y));
            }
            return result;
        }

        // Compare interior texels from an actual local player to a rendered receiver.
        // Color correlations tolerate a lighting offset between the two maps. Only
        // textured pixels well inside the subtracted native silhouette can contribute.
        public static double[] MatchNative(Body native, Bitmap screen, Point foot, bool flip)
        {
            var samples = new List<KeyValuePair<Point, Color>>();
            foreach (var pair in native.Samples)
            {
                Point p = pair.Key;
                if ((p.X & 1) != 0 || (p.Y & 1) != 0) continue;
                Color left, right, up, down;
                if (!native.Samples.TryGetValue(new Point(p.X - 2, p.Y), out left) ||
                    !native.Samples.TryGetValue(new Point(p.X + 2, p.Y), out right) ||
                    !native.Samples.TryGetValue(new Point(p.X, p.Y - 2), out up) ||
                    !native.Samples.TryGetValue(new Point(p.X, p.Y + 2), out down)) continue;
                if (Math.Max(Difference(left, right), Difference(up, down)) < 12) continue;
                samples.Add(pair);
            }
            if (samples.Count < 60) throw new ArgumentException("Insufficient native interior detail for matching.");
            double best = -1;
            int bestX = 0, bestY = 0;
            for (int dx = -3; dx <= 3; dx++)
                for (int dy = -3; dy <= 3; dy++)
                {
                    double sx = 0, sy = 0, xx = 0, yy = 0, xy = 0;
                    foreach (var v in samples)
                    {
                        int x = foot.X + (flip ? -v.Key.X : v.Key.X) + dx, y = foot.Y + v.Key.Y + dy;
                        if (x < 0 || y < 0 || x >= screen.Width || y >= screen.Height)
                            throw new ArgumentException("Expected a fully on-screen character.");
                        Color target = screen.GetPixel(x,y);
                        // RGB-average intensity, sufficient to retain the character's
                        // hair, facial features, coat, belt and boots across scene tints.
                        double a = v.Value.R + v.Value.G + v.Value.B;
                        double b = target.R + target.G + target.B;
                        sx += a; sy += b; xx += a*a; yy += b*b; xy += a*b;
                    }
                    double n = samples.Count;
                    double denominator = Math.Sqrt(Math.Max(0, xx-sx*sx/n) * Math.Max(0, yy-sy*sy/n));
                    double corr = denominator > 0 ? (xy-sx*sy/n)/denominator : -1;
                    if (corr > best) { best = corr; bestX = dx; bestY = dy; }
                }
            return new[] { best, (double)samples.Count, (double)bestX, (double)bestY };
        }

        // Allow three pixels of registration error. A static cutout translated between two
        // cells must keep matching, even if screen-to-grid projection rounded the anchors.
        public static double PoseDifference(Body a, Body b)
        {
            if (!HasBody(a) || !HasBody(b)) throw new ArgumentException("Body pixels required in both frames.");
            double best = 1;
            for (int dx = -3; dx <= 3; dx++)
                for (int dy = -3; dy <= 3; dy++)
                {
                    int overlap = 0, differentColor = 0;
                    foreach (var item in a.Samples)
                    {
                        Color c;
                        if (!b.Samples.TryGetValue(new Point(item.Key.X + dx, item.Key.Y + dy), out c)) continue;
                        overlap++;
                        if (Difference(c, item.Value) > 18) differentColor++;
                    }
                    int union = a.Pixels + b.Pixels - overlap;
                    // Missing pixels may also come from scenery subtraction. Compare the
                    // shared textured interior, requiring substantial overlap for pose claims.
                    if (overlap < Math.Min(a.Pixels, b.Pixels) * 0.50 || union == 0) continue;
                    double score = differentColor / (double)overlap;
                    best = Math.Min(best, score);
                }
            // 1 can also mean the silhouettes were incomparable. Do not misclassify it.
            if (best >= 0.99) throw new ArgumentException("Incomparable silhouettes. Check anchors, occlusion and facing.");
            return best;
        }
    }
}
