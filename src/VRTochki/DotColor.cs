namespace VRTochki;

/// <summary>Maps the colour slider to a colour: white at the left end, the rainbow in between, black at the right end.</summary>
public static class DotColor
{
    public const float WhiteZone = 0.08f;
    public const float BlackZone = 0.92f;
    private const float Saturation = 0.75f;   // fully saturated dots glare on the lenses

    public static (float R, float G, float B) FromPosition(float position)
    {
        position = Math.Clamp(position, 0f, 1f);
        if (position <= WhiteZone) return (1f, 1f, 1f);
        if (position >= BlackZone) return (0f, 0f, 0f);
        float hue = (position - WhiteZone) / (BlackZone - WhiteZone) * 300f;   // red .. magenta, without wrapping back to red
        float c = Saturation, x = c * (1f - MathF.Abs(hue / 60f % 2f - 1f)), m = 1f - c;
        (float r, float g, float b) = ((int)(hue / 60f)) switch
        {
            0 => (c, x, 0f),
            1 => (x, c, 0f),
            2 => (0f, c, x),
            3 => (0f, x, c),
            _ => (x, 0f, c),
        };
        return (r + m, g + m, b + m);
    }
}
