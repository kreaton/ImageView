using System.IO;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace ImageView.Core;

/// <summary>One selected object as a raw 256x256 score map (score &gt; 0 means "inside").</summary>
public sealed record SubjectMask(float[] Logits);

/// <summary>
/// Click-to-select segmentation using MobileSAM. <see cref="SetImage"/> is the slow step and runs once
/// per image; each click afterwards only runs the small decoder. Not thread-safe: make one call at a time.
/// </summary>
public sealed class SubjectSegmenter : IDisposable
{
    private const int ModelSize = 1024;  // The encoder wants the longest side to be 1024.
    private const int MaskSize = 256;    // The decoder returns score maps on a 256x256 grid.

    private const float Foreground = 1, BoxTopLeft = 2, BoxBottomRight = 3, Padding = -1;

    private readonly InferenceSession _encoder;
    private readonly InferenceSession _decoder;

    private float[] _embedding = [];
    private byte[] _pixels = [];      // full-size BGRA
    private float[] _smallGray = [];  // 0..1 luminance at model resolution, guides edge refinement
    private int _width, _height, _smallWidth, _smallHeight;
    private float _scale;

    public SubjectSegmenter(string modelDirectory)
    {
        // Microsoft's Windows builds of ONNX Runtime report usage events to Windows unless told not to.
        OrtEnv.Instance().DisableTelemetryEvents();
        _encoder = new InferenceSession(Path.Combine(modelDirectory, "mobile_sam_image_encoder.onnx"));
        _decoder = new InferenceSession(Path.Combine(modelDirectory, "sam_mask_decoder_multi.onnx"));
    }

    public void SetImage(byte[] bgra, int width, int height)
    {
        _pixels = bgra;
        (_width, _height) = (width, height);
        _scale = (float)ModelSize / Math.Max(width, height);
        _smallWidth = Math.Max(1, (int)MathF.Round(width * _scale));
        _smallHeight = Math.Max(1, (int)MathF.Round(height * _scale));

        float[] rgb = ResizeToRgb(bgra, width, height, _smallWidth, _smallHeight);
        _smallGray = new float[_smallWidth * _smallHeight];
        for (int i = 0; i < _smallGray.Length; i++)
            _smallGray[i] = (0.299f * rgb[i * 3] + 0.587f * rgb[i * 3 + 1] + 0.114f * rgb[i * 3 + 2]) / 255f;

        // Normalisation and padding to 1024x1024 are built into the exported model.
        var input = new DenseTensor<float>(rgb, [_smallHeight, _smallWidth, 3]);
        using var results = _encoder.Run([NamedOnnxValue.CreateFromTensor("input_image", input)]);
        _embedding = results[0].AsTensor<float>().ToArray();
    }

    /// <summary>Selects the object at an image pixel.</summary>
    public SubjectMask SelectAt(double x, double y)
    {
        float[] coords = [(float)x * _scale, (float)y * _scale];
        float[] labels = [Foreground];
        var (masks, scores) = Decode(coords, labels);

        // For a lone click the model proposes part / larger part / whole object in masks 1-3.
        // Prefer the biggest one that it is nearly as sure about, so a click on a shirt selects the person.
        float best = scores.Skip(1).Max();
        int pick = Enumerable.Range(1, 3)
            .Where(i => scores[i] >= best - 0.08f)
            .MaxBy(i => CountInside(masks[i]));
        return new SubjectMask(Tidy(masks[pick]));
    }

    /// <summary>Selects the main object inside a box given in image pixels.</summary>
    public SubjectMask SelectBox(double left, double top, double right, double bottom)
    {
        float x0 = (float)left * _scale, y0 = (float)top * _scale, x1 = (float)right * _scale, y1 = (float)bottom * _scale;

        // People draw boxes around things, so the centre is almost always part of the subject.
        float[] coords = [(x0 + x1) / 2, (y0 + y1) / 2, x0, y0, x1, y1];
        float[] labels = [Foreground, BoxTopLeft, BoxBottomRight];
        var (masks, scores) = Decode(coords, labels);

        // Of the model's proposals, prefer one it is sure about and that fills the box.
        float[] best = masks.Select(m => Tidy(m))
            .Zip(scores, (mask, score) => (mask, score: score + 0.5f * BoxOverlap(mask, x0, y0, x1, y1)))
            .MaxBy(c => c.score).mask;
        return new SubjectMask(best);
    }

    /// <summary>Removes the item at an image pixel from every selected object that covers it.</summary>
    public IReadOnlyList<SubjectMask> Exclude(IReadOnlyList<SubjectMask> subjects, double x, double y)
    {
        float px = (float)x * _scale, py = (float)y * _scale;
        if (!subjects.Any(s => Sample(s.Logits, px, py) > 0)) return subjects;

        float[] item = Decode([px, py], [Foreground]).Masks.Skip(1).MinBy(CountInside)!;
        var result = new List<SubjectMask>();
        foreach (var subject in subjects)
        {
            if (Sample(subject.Logits, px, py) <= 0)
            {
                result.Add(subject);
                continue;
            }
            float[] rest = subject.Logits.Zip(item, (keep, drop) => Math.Min(keep, -drop)).ToArray();

            // If little would be left, the click meant the whole object.
            if (CountInside(rest) >= CountInside(subject.Logits) * 0.3)
                result.Add(new SubjectMask(Tidy(rest, fillHoles: false)));
        }
        return result;
    }

    /// <summary>Merges the selected objects into one full-size alpha mask with edges snapped to the photo.</summary>
    public byte[] BuildAlpha(IReadOnlyList<SubjectMask> subjects)
    {
        var alpha = new byte[_width * _height];
        if (subjects.Count == 0) return alpha;

        float[] merged = (float[])subjects[0].Logits.Clone();
        foreach (var subject in subjects.Skip(1))
            for (int i = 0; i < merged.Length; i++) merged[i] = Math.Max(merged[i], subject.Logits[i]);

        int w = _smallWidth, h = _smallHeight;
        var hard = new float[w * h];
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
                hard[y * w + x] = Math.Clamp(Sample(merged, x + 0.5f, y + 0.5f) * 2 + 0.5f, 0, 1);
        });

        // Only a narrow band around the outline may be half-transparent; elsewhere the mask is solid or empty.
        float[] band = GuidedFilter.BoxBlur(hard, w, h, 3);
        var (a, b) = GuidedFilter.Fit(_smallGray, hard, w, h, radius: 5, epsilon: 2e-4f);

        Parallel.For(0, _height, y =>
        {
            float sy = (y + 0.5f) * h / _height - 0.5f;
            for (int x = 0; x < _width; x++)
            {
                float sx = (x + 0.5f) * w / _width - 0.5f;
                float coarse = Bilinear(band, w, h, sx, sy);
                float value;
                if (coarse < 0.02f) value = 0;
                else if (coarse > 0.98f) value = 1;
                else
                {
                    int p = (y * _width + x) * 4;
                    float gray = (0.114f * _pixels[p] + 0.587f * _pixels[p + 1] + 0.299f * _pixels[p + 2]) / 255f;
                    value = Bilinear(a, w, h, sx, sy) * gray + Bilinear(b, w, h, sx, sy);
                    // Steepen the transition so the edge looks clean rather than foggy.
                    value = Math.Clamp((value - 0.25f) / 0.5f, 0, 1);
                    value = value * value * (3 - 2 * value);
                }
                alpha[y * _width + x] = (byte)(value * 255 + 0.5f);
            }
        });
        return alpha;
    }

    private (float[][] Masks, float[] Scores) Decode(float[] coords, float[] labels)
    {
        // Prompts without a box need one padding point.
        if (!labels.Contains(BoxTopLeft))
        {
            coords = [.. coords, 0, 0];
            labels = [.. labels, Padding];
        }

        NamedOnnxValue Input(string name, float[] data, params int[] shape) =>
            NamedOnnxValue.CreateFromTensor(name, new DenseTensor<float>(data, shape));

        using var results = _decoder.Run(
        [
            Input("image_embeddings", _embedding, 1, 256, 64, 64),
            Input("point_coords", coords, 1, labels.Length, 2),
            Input("point_labels", labels, 1, labels.Length),
            Input("mask_input", new float[MaskSize * MaskSize], 1, 1, MaskSize, MaskSize),
            Input("has_mask_input", [0], 1),
            Input("orig_im_size", [_smallHeight, _smallWidth], 2),
        ], ["low_res_masks", "iou_predictions"]);

        float[] all = results[0].AsTensor<float>().ToArray();
        return (all.Chunk(MaskSize * MaskSize).ToArray(), results[1].AsTensor<float>().ToArray());
    }

    /// <summary>Drops stray islands and fills small holes that the model leaves in areas it was unsure about.</summary>
    private float[] Tidy(float[] logits, bool fillHoles = true)
    {
        int w = (_smallWidth + 3) / 4, h = (_smallHeight + 3) / 4;
        var seen = new bool[w * h];
        var islands = new List<List<int>>();
        var holes = new List<List<int>>();
        var stack = new Stack<int>();

        for (int start = 0; start < seen.Length; start++)
        {
            if (seen[start]) continue;
            bool inside = Inside(start), touchesBorder = false;
            var region = new List<int>();
            seen[start] = true;
            stack.Push(start);
            while (stack.TryPop(out int i))
            {
                region.Add(i);
                int x = i % w, y = i / w;
                touchesBorder |= x == 0 || y == 0 || x == w - 1 || y == h - 1;
                if (x > 0) Visit(i - 1);
                if (x < w - 1) Visit(i + 1);
                if (y > 0) Visit(i - w);
                if (y < h - 1) Visit(i + w);
            }
            if (inside) islands.Add(region);
            else if (fillHoles && !touchesBorder) holes.Add(region);

            void Visit(int i)
            {
                if (seen[i] || Inside(i) != inside) return;
                seen[i] = true;
                stack.Push(i);
            }
        }
        if (islands.Count == 0) return logits;

        int largest = islands.Max(r => r.Count);
        var result = (float[])logits.Clone();
        foreach (int i in islands.Where(r => r.Count < largest * 0.06).SelectMany(r => r)) Flip(i);
        foreach (int i in holes.Where(r => r.Count < largest * 0.02).SelectMany(r => r)) Flip(i);
        return result;

        int Index(int i) => i / w * MaskSize + i % w;
        bool Inside(int i) => logits[Index(i)] > 0;
        void Flip(int i) => result[Index(i)] = Inside(i) ? -2 : 2;
    }

    // Only the top-left part of the 256x256 map covers the image; the rest is padding.
    private int CountInside(float[] logits)
    {
        int count = 0, w = (_smallWidth + 3) / 4, h = (_smallHeight + 3) / 4;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (logits[y * MaskSize + x] > 0) count++;
        return count;
    }

    /// <summary>How well the extent of a mask matches a box: 1 = identical, 0 = no overlap.</summary>
    private float BoxOverlap(float[] logits, float x0, float y0, float x1, float y1)
    {
        int w = (_smallWidth + 3) / 4, h = (_smallHeight + 3) / 4;
        int left = w, top = h, right = -1, bottom = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (logits[y * MaskSize + x] > 0)
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
        if (right < 0) return 0;

        float l = left * 4, t = top * 4, r = (right + 1) * 4, b = (bottom + 1) * 4;
        float shared = Math.Max(0, Math.Min(r, x1) - Math.Max(l, x0)) * Math.Max(0, Math.Min(b, y1) - Math.Max(t, y0));
        return shared / ((r - l) * (b - t) + (x1 - x0) * (y1 - y0) - shared);
    }

    private static float Sample(float[] logits, float modelX, float modelY) =>
        Bilinear(logits, MaskSize, MaskSize, modelX / 4 - 0.5f, modelY / 4 - 0.5f);

    private static float Bilinear(float[] data, int w, int h, float x, float y)
    {
        x = Math.Clamp(x, 0, w - 1);
        y = Math.Clamp(y, 0, h - 1);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, w - 1), y1 = Math.Min(y0 + 1, h - 1);
        float fx = x - x0, fy = y - y0;
        float top = data[y0 * w + x0] * (1 - fx) + data[y0 * w + x1] * fx;
        float bottom = data[y1 * w + x0] * (1 - fx) + data[y1 * w + x1] * fx;
        return top * (1 - fy) + bottom * fy;
    }

    /// <summary>Averages when shrinking, interpolates when enlarging. Transparent pixels are shown to the model as white.</summary>
    private static float[] ResizeToRgb(byte[] src, int sw, int sh, int dw, int dh)
    {
        var dst = new float[dw * dh * 3];
        float stepX = (float)sw / dw, stepY = (float)sh / dh;
        int samplesX = Math.Max(1, (int)MathF.Ceiling(stepX)), samplesY = Math.Max(1, (int)MathF.Ceiling(stepY));

        Parallel.For(0, dh, y =>
        {
            for (int x = 0; x < dw; x++)
            {
                float r = 0, g = 0, b = 0;
                for (int j = 0; j < samplesY; j++)
                for (int i = 0; i < samplesX; i++)
                {
                    float fx = Math.Clamp((x + (i + 0.5f) / samplesX) * stepX - 0.5f, 0, sw - 1);
                    float fy = Math.Clamp((y + (j + 0.5f) / samplesY) * stepY - 0.5f, 0, sh - 1);
                    int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(x0 + 1, sw - 1), y1 = Math.Min(y0 + 1, sh - 1);
                    fx -= x0;
                    fy -= y0;
                    Add(x0, y0, (1 - fx) * (1 - fy));
                    Add(x1, y0, fx * (1 - fy));
                    Add(x0, y1, (1 - fx) * fy);
                    Add(x1, y1, fx * fy);
                }
                float n = samplesX * samplesY;
                int d = (y * dw + x) * 3;
                dst[d] = r / n;
                dst[d + 1] = g / n;
                dst[d + 2] = b / n;

                void Add(int px, int py, float weight)
                {
                    int p = (py * sw + px) * 4;
                    float a = src[p + 3] / 255f, white = 255 * (1 - a);
                    b += weight * (src[p] * a + white);
                    g += weight * (src[p + 1] * a + white);
                    r += weight * (src[p + 2] * a + white);
                }
            }
        });
        return dst;
    }

    public void Dispose()
    {
        _encoder.Dispose();
        _decoder.Dispose();
    }
}
