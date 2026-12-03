using System.Numerics;

namespace VRTochki;

/// <summary>Draws the white-on-transparent pictures the dot overlays show. Colour and opacity are applied by SteamVR.</summary>
public static class DotPictures
{
    public const int SingleSize = 64;
    public const int GroupSize = 1024;

    /// <summary>One soft-edged disc filling the picture.</summary>
    public static byte[] Single()
    {
        var pixels = new byte[SingleSize * SingleSize * 4];
        Clear(pixels);
        Stamp(pixels, SingleSize, SingleSize / 2f, SingleSize / 2f, SingleSize / 2f);
        return pixels;
    }

    /// <summary>
    /// Several dots on one picture. <paramref name="offsets"/> are dot centres in -0.5..0.5 of the
    /// picture (x right, y up); <paramref name="dotFraction"/> is a dot's diameter as a share of the picture's width.
    /// </summary>
    public static byte[] Group(ReadOnlySpan<Vector2> offsets, float dotFraction)
    {
        var pixels = new byte[GroupSize * GroupSize * 4];
        Group(pixels, offsets, dotFraction);
        return pixels;
    }

    /// <summary>The same, drawn into a buffer the caller reuses: these pictures are 4 MB each.</summary>
    public static void Group(byte[] pixels, ReadOnlySpan<Vector2> offsets, float dotFraction)
    {
        Clear(pixels);
        float radius = MathF.Max(1.5f, dotFraction * GroupSize / 2f);
        foreach (Vector2 o in offsets)
            Stamp(pixels, GroupSize, (0.5f + o.X) * GroupSize, (0.5f - o.Y) * GroupSize, radius);
    }

    /// <summary>
    /// Transparent, but white underneath: when SteamVR smooths the picture, a dot's edge then blends
    /// towards transparent white instead of transparent black, which would give it a dark rim.
    /// </summary>
    private static void Clear(byte[] pixels)
    {
        Array.Fill(pixels, (byte)255);
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 0;
    }

    private static void Stamp(byte[] pixels, int size, float cx, float cy, float radius)
    {
        int x0 = Math.Max(0, (int)(cx - radius)), x1 = Math.Min(size - 1, (int)MathF.Ceiling(cx + radius));
        int y0 = Math.Max(0, (int)(cy - radius)), y1 = Math.Min(size - 1, (int)MathF.Ceiling(cy + radius));
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            float d = MathF.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy)) / radius;
            float a = Math.Clamp((1f - d) / 0.35f, 0f, 1f);
            byte alpha = (byte)(a * a * (3f - 2f * a) * 255f);
            int i = (y * size + x) * 4;
            if (alpha > pixels[i + 3]) pixels[i + 3] = alpha;   // overlapping dots: keep the stronger one
        }
    }
}
