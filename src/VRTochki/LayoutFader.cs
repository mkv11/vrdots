namespace VRTochki;

/// <summary>
/// Decides, tick by tick, how bright all dots are and which settings they are laid out by.
/// A change that moves or replaces dots (mode, count, distances) is applied only while the dots are
/// fully faded out, so nothing ever jumps or flashes on screen.
/// </summary>
public sealed class LayoutFader
{
    private const float FadeSeconds = 0.3f;

    private Settings? _applied;                 // mode, count and distances the dots on screen were built from
    private Settings? _layout, _layoutSource;   // cached result for the current settings object

    /// <summary>Overall brightness of the dots, 0..1.</summary>
    public float Master { get; private set; }

    /// <param name="Layout">Settings to lay the dots out by, or null when they must not be re-placed this tick.</param>
    /// <param name="ReleaseAll">True when every dot must be removed now (it is invisible at this moment).</param>
    public readonly record struct Step(Settings? Layout, bool ReleaseAll);

    public Step Advance(Settings s, bool tracked, float dt)
    {
        bool rebuild = _applied is null || _applied.Mode != s.Mode || _applied.Count != s.Count
            || _applied.NearMeters != s.NearMeters || _applied.FarMeters != s.FarMeters;

        // Without a valid pose the dots cannot be placed, so they fade out rather than hang in the view.
        float target = s.Enabled && tracked && !rebuild ? 1f : 0f;
        Master = target > Master
            ? MathF.Min(target, Master + dt / FadeSeconds)
            : MathF.Max(target, Master - dt / FadeSeconds);

        bool release = false;
        if (rebuild && Master <= 0f)
        {
            release = true;
            _applied = s;
            _layout = null;   // the cached layout still carries the old mode
        }
        if (!s.Enabled && Master <= 0f) return new Step(null, true);   // stopped: hold no dots at all
        if (!tracked || _applied is null) return new Step(null, release);

        // Size, colour, brightness and the clear zone apply live; mode, count and distances wait for a fade-out.
        if (_layout is null || !ReferenceEquals(_layoutSource, s))
        {
            _layoutSource = s;
            _layout = s with { Mode = _applied.Mode, Count = _applied.Count, NearMeters = _applied.NearMeters, FarMeters = _applied.FarMeters };
        }
        return new Step(_layout, release);
    }
}
