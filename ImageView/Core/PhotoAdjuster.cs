namespace ImageView.Core;

/// <summary>The position of every adjustment. Each goes from -100 to 100 and does nothing at 0; sharpness starts at 0.</summary>
public sealed record AdjustSettings
{
    public double Brightness { get; init; }
    public double Contrast { get; init; }
    public double Highlights { get; init; }
    public double Shadows { get; init; }
    public double Whites { get; init; }
    public double Blacks { get; init; }
    public double Warmth { get; init; }
    public double Tint { get; init; }
    public double Saturation { get; init; }
    public double Sharpness { get; init; }
    public bool BlackAndWhite { get; init; }

    public bool IsNeutral => this == new AdjustSettings();
}

/// <summary>
/// Changes light, colour and sharpness of one picture. What doesn't depend on the settings is worked out once,
/// so Render is quick enough to follow a slider.
/// </summary>
public sealed class PhotoAdjuster
{
    private const int MapSize = 640;         // longest side of the light map
    private const int CurveSteps = 2048;
    private const float MaxGain = 4;         // keeps the noise in nearly black areas down
    private const float HaloLimit = 0.12f;   // the most that sharpening adds or takes away

    private readonly byte[] _source;
    private readonly int _width, _height;

    // The light map tells how bright the area around a pixel is: a * brightness + b, which follows the edges in the photo.
    private readonly float[] _mapA, _mapB;
    private readonly int _mapWidth, _mapHeight;

    private readonly Lazy<float[]> _detail;

    public PhotoAdjuster(byte[] bgra, int width, int height)
    {
        (_source, _width, _height) = (bgra, width, height);

        double scale = Math.Min(1, (double)MapSize / Math.Max(width, height));
        _mapWidth = Math.Max(1, (int)Math.Round(width * scale));
        _mapHeight = Math.Max(1, (int)Math.Round(height * scale));
        float[] small = ShrinkLuma(bgra, width, height, _mapWidth, _mapHeight);
        int radius = Math.Max(2, Math.Max(_mapWidth, _mapHeight) / 24);
        (_mapA, _mapB) = GuidedFilter.Fit(small, small, _mapWidth, _mapHeight, radius, 0.01f);

        _detail = new Lazy<float[]>(FindDetail);
    }

    private static float Luma(float r, float g, float b) => 0.299f * r + 0.587f * g + 0.114f * b;

    /// <summary>Returns a changed copy; transparency stays as it is.</summary>
    public byte[] Render(AdjustSettings settings, CancellationToken cancel = default)
    {
        if (settings.IsNeutral) return (byte[])_source.Clone();

        var result = new byte[_source.Length];
        var (gainR, gainG, gainB) = ColourGains(settings.Warmth, settings.Tint);
        float[] levels = Curve(y => Levels(y, settings));
        float[] tone = Curve(y => Tone(y, settings));
        float shadows = (float)settings.Shadows / 100 * 1.3f, highlights = (float)settings.Highlights / 100 * 1.3f;
        bool local = shadows != 0 || highlights != 0;
        float saturation = settings.BlackAndWhite ? -1 : (float)settings.Saturation / 100;
        float sharpness = (float)settings.Sharpness / 100 * 2;
        float[]? detail = sharpness > 0 ? _detail.Value : null;

        Parallel.For(0, _height, new ParallelOptions { CancellationToken = cancel }, y =>
        {
            for (int x = 0; x < _width; x++)
            {
                int i = y * _width + x, p = i * 4;
                result[p + 3] = _source[p + 3];
                float b = _source[p] / 255f * gainB, g = _source[p + 1] / 255f * gainG, r = _source[p + 2] / 255f * gainR;

                float before = Luma(r, g, b), light = Look(levels, before);
                if (local && light > 0)
                {
                    float around = Look(levels, AreaLight(x, y, before));
                    float dark = Ramp(1 - around / 0.6f), bright = Ramp((around - 0.4f) / 0.6f);
                    light = Math.Min(MathF.Pow(light, MathF.Exp(-0.6931f * (shadows * dark + highlights * bright))), light * MaxGain);
                }
                light = Look(tone, light);
                if (detail is not null) light = Math.Clamp(light + Math.Clamp(detail[i] * sharpness, -HaloLimit, HaloLimit), 0, 1);

                // Scale the colour along with the light, then keep what doesn't fit by moving it towards grey.
                float colour = Math.Min(light / Math.Max(before, 1e-4f), MaxGain);
                if (colour > 1) colour = MathF.Pow(colour, 0.7f); // dark colours that get all the light become garish
                float max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
                // More colour mostly goes to what has little of it, so that skin doesn't turn orange.
                colour *= saturation > 0 ? 1 + saturation * (1 - (max > 0 ? (max - min) / max : 0)) : 1 + saturation;
                float above = (max - before) * colour, below = (before - min) * colour;
                if (above > 1 - light) colour *= (1 - light) / above;
                if (below > light) colour = Math.Min(colour, light / (before - min));

                result[p] = ToByte(light + (b - before) * colour);
                result[p + 1] = ToByte(light + (g - before) * colour);
                result[p + 2] = ToByte(light + (r - before) * colour);
            }
        });
        return result;
    }

    // ---- Automatic ----

    /// <summary>Finds settings that improve this picture. A picture that is fine already hardly changes.</summary>
    public AdjustSettings Suggest()
    {
        // A sample is plenty for statistics
        int step = Math.Max(1, (int)Math.Sqrt(_width * (double)_height / 250_000));
        var histogram = new int[256];
        int count = 0, neutral = 0;
        double colourfulness = 0, sumR = 0, sumG = 0, sumB = 0;
        for (int y = step / 2; y < _height; y += step)
        for (int x = step / 2; x < _width; x += step)
        {
            int p = (y * _width + x) * 4;
            if (_source[p + 3] < 128) continue;
            int b = _source[p], g = _source[p + 1], r = _source[p + 2];
            int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            float luma = Luma(r, g, b);
            histogram[Math.Min(255, (int)luma)]++;
            count++;
            double colour = max == 0 ? 0 : (max - min) / (double)max;
            colourfulness += colour;
            if (colour < 0.22 && luma is > 60 and < 240)
            {
                neutral++;
                (sumR, sumG, sumB) = (sumR + r, sumG + g, sumB + b);
            }
        }
        if (count == 0) return new AdjustSettings();
        colourfulness /= count;

        // Stretch a flat picture to use all of the range from black to white, but leave a night photo dark
        double low = Percentile(histogram, count, 0.004), high = Percentile(histogram, count, 0.996);
        if (high - low < 0.04) return new AdjustSettings(); // one plain colour
        double black = Math.Min(low, 0.2) * 0.85, white = high < 0.97 ? Math.Max(high + 0.02, 0.7) : 1;
        var settings = new AdjustSettings
        {
            Blacks = 0 - Math.Round(black / BlackReach * 100),
            Whites = Math.Round((1 - white) / WhiteReach * 100),
            Sharpness = 20,
        };

        double mean = 0, square = 0, dark = 0, bright = 0;
        for (int i = 0; i < 256; i++)
        {
            double share = histogram[i] / (double)count, light = Levels(i / 255f, settings);
            mean += share * light;
            square += share * light * light;
            if (light < 0.22) dark += share;
            if (light > 0.88) bright += share;
        }
        double spread = Math.Sqrt(Math.Max(0, square - mean * mean));

        // Go some of the way towards a medium brightness. A picture that is mostly dark was probably taken at night.
        double day = 1 - 0.65 * Math.Clamp((dark - 0.35) / 0.3, 0, 1);
        double brightness = -Math.Log2(Math.Log(0.47) / Math.Log(Math.Clamp(mean, 0.05, 0.95))) * 0.45;
        settings = settings with
        {
            Brightness = Math.Round(Math.Clamp(brightness, -0.25, 0.45) * day * 100),
            Shadows = Math.Round(Math.Clamp((dark - 0.12) * 1.1, 0, 0.45) * day * 100),
            Highlights = 0 - Math.Round(Math.Clamp((bright - 0.06) * 1.3, 0, 0.4) * 100),
            Contrast = Math.Round(Math.Clamp(0.08 + (0.2 - spread) * 2, 0, 0.3) * 100),
        };
        if (colourfulness < 0.02) return settings; // black and white already

        settings = settings with { Saturation = Math.Round(Math.Clamp(0.1 + (0.3 - colourfulness) * 0.5, 0.05, 0.22) * 100) };
        if (neutral < count * 0.05) return settings;

        // What is nearly grey should be grey. Only part of the way: warm evening light is meant to be warm.
        double red = Math.Log2(sumR / sumG), blue = Math.Log2(sumB / sumG);
        return settings with
        {
            Warmth = Math.Round(Math.Clamp((blue - red) / 2 / WarmthReach * 0.5, -0.35, 0.35) * 100),
            Tint = Math.Round(Math.Clamp(-(red + blue) / 2 / (1.5 * TintReach) * 0.5, -0.25, 0.25) * 100),
        };
    }

    private static double Percentile(int[] histogram, int count, double share)
    {
        double left = count * share;
        for (int i = 0; i < histogram.Length; i++)
            if ((left -= histogram[i]) < 0) return i / 255.0;
        return 1;
    }

    // ---- Curves and colour ----

    private const double BlackReach = 0.25, WhiteReach = 0.35, WarmthReach = 0.35, TintReach = 0.2;

    /// <summary>Moves the points that become black and white.</summary>
    private static float Levels(float y, AdjustSettings s)
    {
        double black = -s.Blacks / 100 * BlackReach, white = 1 - s.Whites / 100 * WhiteReach;
        return (float)Math.Clamp((y - black) / (white - black), 0, 1);
    }

    private static float Tone(float y, AdjustSettings s)
    {
        double v = Math.Pow(y, Math.Pow(2, -s.Brightness / 100)), contrast = s.Contrast / 100;
        return (float)(contrast >= 0
            ? v + (v * v * (3 - 2 * v) - v) * contrast
            : v + (0.5 - v) * 0.6 * -contrast);
    }

    /// <summary>Warmth trades blue for red, tint trades green for magenta; neither changes how bright grey is.</summary>
    private static (float R, float G, float B) ColourGains(double warmth, double tint)
    {
        double w = warmth / 100 * WarmthReach, t = tint / 100 * TintReach;
        double r = Math.Pow(2, w + t / 2), g = Math.Pow(2, -t), b = Math.Pow(2, -w + t / 2);
        double grey = 0.299 * r + 0.587 * g + 0.114 * b;
        return ((float)(r / grey), (float)(g / grey), (float)(b / grey));
    }

    private static float[] Curve(Func<float, float> f)
    {
        var table = new float[CurveSteps + 1];
        for (int i = 0; i <= CurveSteps; i++) table[i] = f(i / (float)CurveSteps);
        return table;
    }

    private static float Look(float[] table, float y) => table[(int)(Math.Clamp(y, 0, 1) * CurveSteps + 0.5f)];

    private static float Ramp(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static byte ToByte(float v) => (byte)(Math.Clamp(v, 0, 1) * 255 + 0.5f);

    // ---- Light map and detail ----

    private float AreaLight(int x, int y, float luma)
    {
        float fx = Math.Clamp((x + 0.5f) * _mapWidth / _width - 0.5f, 0, _mapWidth - 1);
        float fy = Math.Clamp((y + 0.5f) * _mapHeight / _height - 0.5f, 0, _mapHeight - 1);
        int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(x0 + 1, _mapWidth - 1), y1 = Math.Min(y0 + 1, _mapHeight - 1);
        float tx = fx - x0, ty = fy - y0;
        float w00 = (1 - tx) * (1 - ty), w10 = tx * (1 - ty), w01 = (1 - tx) * ty, w11 = tx * ty;
        int i00 = y0 * _mapWidth + x0, i10 = y0 * _mapWidth + x1, i01 = y1 * _mapWidth + x0, i11 = y1 * _mapWidth + x1;
        float a = _mapA[i00] * w00 + _mapA[i10] * w10 + _mapA[i01] * w01 + _mapA[i11] * w11;
        float b = _mapB[i00] * w00 + _mapB[i10] * w10 + _mapB[i01] * w01 + _mapB[i11] * w11;
        return a * luma + b;
    }

    private static float[] ShrinkLuma(byte[] bgra, int width, int height, int w, int h)
    {
        var small = new float[w * h];
        Parallel.For(0, h, y =>
        {
            int top = (int)((long)y * height / h), bottom = Math.Max(top + 1, (int)((y + 1L) * height / h));
            for (int x = 0; x < w; x++)
            {
                int left = (int)((long)x * width / w), right = Math.Max(left + 1, (int)((x + 1L) * width / w));
                float sum = 0;
                for (int yy = top; yy < bottom; yy++)
                for (int xx = left; xx < right; xx++)
                {
                    int p = (yy * width + xx) * 4;
                    sum += Luma(bgra[p + 2], bgra[p + 1], bgra[p]);
                }
                small[y * w + x] = sum / ((bottom - top) * (right - left) * 255);
            }
        });
        return small;
    }

    /// <summary>The fine detail: how much each pixel differs from its surroundings. Very small differences are noise and count as none.</summary>
    private float[] FindDetail()
    {
        var luma = new float[_width * _height];
        Parallel.For(0, _height, y =>
        {
            for (int i = y * _width; i < (y + 1) * _width; i++)
                luma[i] = Luma(_source[i * 4 + 2], _source[i * 4 + 1], _source[i * 4]) / 255;
        });
        int radius = Math.Max(1, (int)Math.Round(Math.Max(_width, _height) / 3000.0));
        float[] soft = GuidedFilter.BoxBlur(GuidedFilter.BoxBlur(luma, _width, _height, radius), _width, _height, radius);
        const float noise = 0.008f;
        Parallel.For(0, _height, y =>
        {
            for (int i = y * _width; i < (y + 1) * _width; i++)
            {
                float d = luma[i] - soft[i];
                soft[i] = MathF.Sign(d) * Math.Max(0, Math.Abs(d) - noise);
            }
        });
        return soft;
    }
}
