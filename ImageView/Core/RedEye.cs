namespace ImageView.Core;

public readonly record struct FaceBox(double X, double Y, double Width, double Height);

/// <summary>A pupil that is red: the pixels to recolour, as strengths from 0 to 1 in a small rectangle of the picture.</summary>
public sealed record RedPupil(int X, int Y, int Width, int Height, float[] Strength)
{
    public double CentreX => X + Width / 2.0;
    public double CentreY => Y + Height / 2.0;

    public bool IsNear(double x, double y) =>
        Math.Abs(x - CentreX) <= Width * 0.75 && Math.Abs(y - CentreY) <= Height * 0.75;
}

/// <summary>Finds pupils that the flash has turned red, and makes them dark again.</summary>
public static class RedEye
{
    private sealed record Spot(bool[] Pixels, int Left, int Top, int Right, int Bottom, int Count, double Score, double Strength)
    {
        public int Width => Right - Left + 1;
        public int Height => Bottom - Top + 1;
        public double CentreX => (Left + Right + 1) / 2.0;
        public double CentreY => (Top + Bottom + 1) / 2.0;
    }

    /// <summary>The red pupils in the faces: at most one in the left and one in the right half of each.</summary>
    public static IReadOnlyList<RedPupil> Find(byte[] bgra, int width, int height, IEnumerable<FaceBox> faces)
    {
        var found = new List<RedPupil>();
        foreach (FaceBox face in faces)
        {
            double skin = FaceRedness(bgra, width, height, face);
            Spot? left = FindInEyeArea(0.08, 0.5), right = FindInEyeArea(0.5, 0.92);

            // Two eyes are about the same size and height. If these aren't, one of them is something else.
            if (left is not null && right is not null)
            {
                double tilt = Math.Abs(left.CentreY - right.CentreY) / face.Height;
                double size = Math.Max(left.Count, right.Count) / (double)Math.Min(left.Count, right.Count);
                if (tilt > 0.18 || size > 6)
                {
                    if (left.Score < right.Score) left = null;
                    else right = null;
                }
            }
            foreach (Spot? spot in new[] { left, right })
                if (spot is not null && !found.Any(f => f.IsNear(spot.CentreX, spot.CentreY)))
                    found.Add(ToPupil(spot, bgra, width, height));

            Spot? FindInEyeArea(double from, double to)
            {
                // The eyes are in the upper middle of a face; lips, which are red too, are below it
                int x0 = Clamp(face.X + from * face.Width, width), x1 = Clamp(face.X + to * face.Width, width);
                int y0 = Clamp(face.Y + 0.2 * face.Height, height), y1 = Clamp(face.Y + 0.56 * face.Height, height);
                double threshold = Math.Max(0.42, skin + 0.16);
                return Spots(bgra, width, x0, y0, x1, y1, threshold)
                    .Where(s => s.Strength >= 40 && IsPupil(s, face.Width * 0.018, face.Width * 0.16)) // a dark eye is only faintly red
                    .MaxBy(s => s.Score);
            }
        }
        return found;
    }

    /// <summary>The red pupil at or close to a point that someone clicked, or null if nothing there is red.</summary>
    public static RedPupil? FindAt(byte[] bgra, int width, int height, double x, double y)
    {
        // How large the eye is isn't known, so look close by first and further away after that
        int largest = Math.Max(12, Math.Min(width, height) / 12);
        for (int reach = Math.Max(6, largest / 8); ; reach = Math.Min(reach * 2, largest))
        {
            int x0 = Clamp(x - reach, width), x1 = Clamp(x + reach + 1, width);
            int y0 = Clamp(y - reach, height), y1 = Clamp(y + reach + 1, height);

            double peak = 0, sum = 0;
            for (int yy = y0; yy < y1; yy++)
            for (int xx = x0; xx < x1; xx++)
            {
                double red = Redness(bgra, (yy * width + xx) * 4);
                sum += red;
                peak = Math.Max(peak, red);
            }
            double around = sum / Math.Max(1, (x1 - x0) * (y1 - y0));
            double threshold = Math.Max(0.3, (peak + around) / 2);
            Spot? spot = Spots(bgra, width, x0, y0, x1, y1, threshold)
                .Where(s => IsPupil(s, 2, reach * 1.6))
                // One that touches the edge goes on outside; a wider look will show all of it
                .Where(s => s.Left > x0 && s.Top > y0 && s.Right < x1 - 1 && s.Bottom < y1 - 1)
                .MaxBy(s => s.Score / (1 + Distance(s) / reach * 2));
            if (spot is not null) return ToPupil(spot, bgra, width, height);
            if (reach == largest) return null;
        }

        double Distance(Spot s) => Math.Sqrt(Math.Pow(s.CentreX - x, 2) + Math.Pow(s.CentreY - y, 2));
    }

    /// <summary>Returns a copy with the pupils made dark and grey. The glint in the eye isn't red, so it stays.</summary>
    public static byte[] Fix(byte[] bgra, int width, IEnumerable<RedPupil> pupils)
    {
        var result = (byte[])bgra.Clone();
        foreach (RedPupil pupil in pupils)
            for (int y = 0; y < pupil.Height; y++)
            for (int x = 0; x < pupil.Width; x++)
            {
                float strength = pupil.Strength[y * pupil.Width + x];
                if (strength <= 0) continue;
                int p = ((pupil.Y + y) * width + pupil.X + x) * 4;
                // Green and blue show the eye as it would be without the flash's reflection
                float grey = (bgra[p] + bgra[p + 1]) / 2f;
                // In the glint all three colours are strong; elsewhere a pupil is a bit darker than that
                float dark = grey * (0.75f + 0.25f * Math.Clamp((grey - 100) / 100, 0, 1));
                for (int c = 0; c < 3; c++) result[p + c] = (byte)(bgra[p + c] + (dark - bgra[p + c]) * strength + 0.5f);
            }
        return result;
    }

    /// <summary>
    /// How much of the red is more than the other two colours have: 0 for grey, about 0.3 for skin, and up to 1.
    /// Brown has clearly more green than blue, which red eyes don't, so that counts against it.
    /// </summary>
    private static double Redness(byte[] bgra, int p)
    {
        int r = bgra[p + 2], other = Other(bgra, p);
        return r < 50 || r <= other ? 0 : (r - other) / (double)r;
    }

    private static int Other(byte[] bgra, int p)
    {
        int b = bgra[p], g = bgra[p + 1];
        return Math.Max(b, g + Math.Max(0, g - b) / 2);
    }

    private static double FaceRedness(byte[] bgra, int width, int height, FaceBox face)
    {
        var values = new List<double>();
        for (int y = 1; y < 24; y++)
        for (int x = 4; x < 21; x++)
            values.Add(Redness(bgra, (Clamp(face.Y + y / 24.0 * face.Height, height - 1) * width
                + Clamp(face.X + x / 24.0 * face.Width, width - 1)) * 4));
        values.Sort();
        return values[values.Count / 2];
    }

    private static bool IsPupil(Spot s, double smallest, double largest)
    {
        double shape = s.Width / (double)s.Height, size = Math.Max(s.Width, s.Height);
        return size >= Math.Max(2, smallest) && size <= largest && shape is > 0.45 and < 2.2
            && s.Count >= 0.45 * s.Width * s.Height;
    }

    /// <summary>The separate areas in a rectangle that are redder than the threshold.</summary>
    private static List<Spot> Spots(byte[] bgra, int stride, int x0, int y0, int x1, int y1, double threshold)
    {
        int w = x1 - x0, h = y1 - y0;
        var spots = new List<Spot>();
        if (w <= 0 || h <= 0) return spots;

        var seen = new bool[w * h];
        var queue = new Queue<int>();
        for (int start = 0; start < seen.Length; start++)
        {
            if (seen[start] || Red(start) < threshold) continue;
            var members = new List<int>();
            double sum = 0, strength = 0;
            int left = w, top = h, right = 0, bottom = 0;
            seen[start] = true;
            queue.Enqueue(start);
            while (queue.TryDequeue(out int i))
            {
                members.Add(i);
                sum += Red(i);
                int p = At(i);
                strength += bgra[p + 2] - Other(bgra, p);
                int x = i % w, y = i / w;
                (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
                if (x > 0) Visit(i - 1);
                if (x < w - 1) Visit(i + 1);
                if (y > 0) Visit(i - w);
                if (y < h - 1) Visit(i + w);
            }

            int sw = right - left + 1, sh = bottom - top + 1;
            var pixels = new bool[sw * sh];
            foreach (int i in members) pixels[(i / w - top) * sw + i % w - left] = true;
            double round = Math.Min(1, members.Count / (sw * sh * 0.785)) * Math.Min(sw, sh) / Math.Max(sw, sh);
            double score = sum / members.Count * round * Math.Sqrt(members.Count);
            spots.Add(new Spot(pixels, x0 + left, y0 + top, x0 + right, y0 + bottom, members.Count, score, strength / members.Count));
        }
        return spots;

        int At(int i) => ((y0 + i / w) * stride + x0 + i % w) * 4;

        double Red(int i) => Redness(bgra, At(i));

        void Visit(int i)
        {
            if (seen[i] || Red(i) < threshold) return;
            seen[i] = true;
            queue.Enqueue(i);
        }
    }

    /// <summary>Grows the spot a little to take in its pink rim, and gives it a soft edge.</summary>
    private static RedPupil ToPupil(Spot spot, byte[] bgra, int width, int height)
    {
        int grow = Math.Max(1, (int)Math.Round(Math.Max(spot.Width, spot.Height) * 0.12)), margin = grow * 2 + 1;
        int x0 = Math.Max(0, spot.Left - margin), y0 = Math.Max(0, spot.Top - margin);
        int w = Math.Min(width, spot.Right + 1 + margin) - x0, h = Math.Min(height, spot.Bottom + 1 + margin) - y0;

        var mask = new float[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            for (int dy = -grow; dy <= grow && mask[y * w + x] == 0; dy++)
            for (int dx = -grow; dx <= grow; dx++)
            {
                int sx = x0 + x + dx - spot.Left, sy = y0 + y + dy - spot.Top;
                if (dx * dx + dy * dy > grow * grow + 1 || sx < 0 || sy < 0 || sx >= spot.Width || sy >= spot.Height) continue;
                if (!spot.Pixels[sy * spot.Width + sx]) continue;
                mask[y * w + x] = 1;
                break;
            }

        float[] soft = GuidedFilter.BoxBlur(mask, w, h, Math.Max(1, grow / 2));
        // Skin and the white of the eye aren't very red, so the rim only changes as far as it is
        for (int i = 0; i < soft.Length; i++)
        {
            double red = Redness(bgra, ((y0 + i / w) * width + x0 + i % w) * 4);
            soft[i] *= (float)Math.Clamp((red - 0.1) / 0.2, 0, 1);
        }
        return new RedPupil(x0, y0, w, h, soft);
    }

    private static int Clamp(double value, int max) => (int)Math.Clamp(value, 0, max);
}
