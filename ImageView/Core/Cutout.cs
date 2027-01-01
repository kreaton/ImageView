namespace ImageView.Core;

public static class Cutout
{
    /// <summary>
    /// Returns a copy of the image with the mask as transparency. Half-transparent edge pixels still contain
    /// some of the old background colour, so they are recoloured from nearby solid foreground pixels.
    /// </summary>
    public static byte[] Apply(byte[] bgra, byte[] alpha, int width, int height)
    {
        var result = new byte[bgra.Length];
        int radius = Math.Clamp(Math.Max(width, height) / 400, 2, 8);

        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x, p = i * 4;
                byte a = alpha[i];
                if (a == 0) continue;

                byte b = bgra[p], g = bgra[p + 1], r = bgra[p + 2];
                if (a < 250)
                {
                    int sumB = 0, sumG = 0, sumR = 0, count = 0;
                    for (int yy = Math.Max(0, y - radius); yy <= Math.Min(height - 1, y + radius); yy++)
                    for (int xx = Math.Max(0, x - radius); xx <= Math.Min(width - 1, x + radius); xx++)
                    {
                        int q = yy * width + xx;
                        if (alpha[q] < 250) continue;
                        sumB += bgra[q * 4];
                        sumG += bgra[q * 4 + 1];
                        sumR += bgra[q * 4 + 2];
                        count++;
                    }
                    if (count > 0)
                    {
                        b = Mix(b, sumB / count, a);
                        g = Mix(g, sumG / count, a);
                        r = Mix(r, sumR / count, a);
                    }
                }
                result[p] = b;
                result[p + 1] = g;
                result[p + 2] = r;
                result[p + 3] = (byte)(a * bgra[p + 3] / 255);
            }
        });
        return result;
    }

    private static byte Mix(int own, int nearby, int alpha) => (byte)((own * alpha + nearby * (255 - alpha)) / 255);
}
