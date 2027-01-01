namespace ImageView.Core;

/// <summary>Edge-aware smoothing: fits mask = a * guide + b in every small window, so mask edges follow photo edges.</summary>
internal static class GuidedFilter
{
    public static (float[] A, float[] B) Fit(float[] guide, float[] mask, int w, int h, int radius, float epsilon)
    {
        int n = w * h;
        float[] guideSquared = new float[n], product = new float[n];
        for (int i = 0; i < n; i++)
        {
            guideSquared[i] = guide[i] * guide[i];
            product[i] = guide[i] * mask[i];
        }

        float[] meanGuide = BoxBlur(guide, w, h, radius), meanMask = BoxBlur(mask, w, h, radius);
        float[] meanSquared = BoxBlur(guideSquared, w, h, radius), meanProduct = BoxBlur(product, w, h, radius);

        float[] a = new float[n], b = new float[n];
        for (int i = 0; i < n; i++)
        {
            float variance = meanSquared[i] - meanGuide[i] * meanGuide[i];
            float covariance = meanProduct[i] - meanGuide[i] * meanMask[i];
            a[i] = covariance / (variance + epsilon);
            b[i] = meanMask[i] - a[i] * meanGuide[i];
        }
        return (BoxBlur(a, w, h, radius), BoxBlur(b, w, h, radius));
    }

    public static float[] BoxBlur(float[] src, int w, int h, int r)
    {
        float[] rows = new float[src.Length], result = new float[src.Length];
        Parallel.For(0, h, y => BlurLine(src, rows, y * w, 1, w, r));
        Parallel.For(0, w, x => BlurLine(rows, result, x, w, h, r));
        return result;
    }

    private static void BlurLine(float[] src, float[] dst, int start, int step, int length, int r)
    {
        double sum = 0;
        int count = 0;
        for (int i = 0; i < Math.Min(r, length); i++, count++) sum += src[start + i * step];
        for (int i = 0; i < length; i++)
        {
            if (i + r < length) { sum += src[start + (i + r) * step]; count++; }
            if (i - r - 1 >= 0) { sum -= src[start + (i - r - 1) * step]; count--; }
            dst[start + i * step] = (float)(sum / count);
        }
    }
}
