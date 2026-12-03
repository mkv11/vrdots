using System.Numerics;

namespace VRTochki;

/// <summary>Head position and axes in tracking space (OpenVR convention: +Y up, forward is -Z).</summary>
public readonly record struct HeadPose(Vector3 Position, Vector3 Right, Vector3 Up, Vector3 Back)
{
    public Vector3 ToLocal(Vector3 worldVector) =>
        new(Vector3.Dot(worldVector, Right), Vector3.Dot(worldVector, Up), Vector3.Dot(worldVector, Back));
}

/// <summary>What the headset can show, as tangents of the angles from the view axis (both eyes together).</summary>
public readonly record struct ViewFrustum(float TanLeft, float TanRight, float TanDown, float TanUp)
{
    /// <summary>Is a head-local point inside the view widened by <paramref name="margin"/> (1 = the exact screen)?</summary>
    public bool Contains(Vector3 local, float margin)
    {
        float depth = -local.Z;
        if (depth <= 0f) return false;
        float x = local.X / depth, y = local.Y / depth;
        return x >= -TanLeft * margin && x <= TanRight * margin && y >= -TanDown * margin && y <= TanUp * margin;
    }

    public float SolidAngle(float margin)
    {
        float halfH = MathF.Atan((TanLeft + TanRight) / 2f * margin), halfV = MathF.Atan((TanDown + TanUp) / 2f * margin);
        return 4f * MathF.Asin(MathF.Sin(halfH) * MathF.Sin(halfV));
    }
}

/// <summary>
/// The clear zone in the middle of the view. It follows the gaze slowly, so while the head is turning
/// it is practically fixed in the room and dots keep their brightness; it catches up once the gaze rests.
/// </summary>
public struct ClearZone
{
    public Vector3 Origin, Direction;
    private bool _started;

    /// <summary>The zone as seen from the head itself: for dots glued to the headset, where nothing lags.</summary>
    public static ClearZone HeadLocal(Settings s) =>
        new() { Origin = Vector3.Zero, Direction = LocalDirection(s), _started = true };

    /// <summary>Zone axis in head coordinates (right, up, back): straight ahead, turned by the offsets.</summary>
    private static Vector3 LocalDirection(Settings s)
    {
        const float Deg = MathF.PI / 180f;
        float yaw = s.OffsetXDeg * Deg, pitch = s.OffsetYDeg * Deg;
        return new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));
    }

    public void Follow(in HeadPose head, Settings s, float dt)
    {
        Vector3 local = LocalDirection(s);
        Vector3 target = head.Right * local.X + head.Up * local.Y + head.Back * local.Z;
        float k = !_started || s.CentreLagSeconds <= 0f ? 1f : 1f - MathF.Exp(-dt / s.CentreLagSeconds);
        _started = true;
        Origin = Vector3.Lerp(Origin, head.Position, k);
        Vector3 blended = Vector3.Lerp(Direction, target, k);
        // Looking exactly backwards from the old direction gives a zero blend; jump in that rare case.
        Direction = blended.LengthSquared() < 1e-6f ? target : Vector3.Normalize(blended);
    }

    /// <summary>0 inside the clear zone, 1 outside it, soft in between.</summary>
    /// <summary>Angle between the zone's axis and the direction to a point, in degrees.</summary>
    public readonly float AngleDeg(Vector3 point)
    {
        Vector3 to = point - Origin;
        float length = to.Length();
        return length < 1e-3f ? 0f : MathF.Acos(Math.Clamp(Vector3.Dot(to / length, Direction), -1f, 1f)) * 180f / MathF.PI;
    }

    public readonly float Factor(Vector3 point, Settings s)
    {
        if (s.CentreDeg <= 0f) return 1f;
        if ((point - Origin).LengthSquared() < 1e-6f) return 0f;
        float t = Math.Clamp((AngleDeg(point) - s.CentreDeg) / DotField.CentreFadeDeg, 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}

/// <summary>
/// Dots are fixed places in the room: a 3D lattice of cells, each holding a small group of dots on a
/// flat patch. This class only does geometry; it knows nothing about SteamVR.
///
/// A dot's brightness never follows quick head movement: in the headset that made dots flicker and
/// stopped them reading as parts of the room. A dot is created and removed beyond the screen edge
/// whenever possible, and the only gaze-dependent dimming (the clear zone) is deliberately slow.
/// </summary>
public static class DotField
{
    /// <summary>Dots are kept alive this far beyond the screen edge, so a turning head finds them already there.</summary>
    public const float OffScreenMargin = 1.3f;

    /// <summary>A dot born inside the distance shell dies only this far outside it, so head sway cannot toggle it.</summary>
    public const float DistanceHysteresisMeters = 0.3f;

    public const float CentreFadeDeg = 10f;      // soft border of the clear zone
    public const float ReferenceDistance = 2f;   // SizeDeg is measured at this distance

    private const float Deg = MathF.PI / 180f;

    /// <summary>
    /// Dots come in groups of this many: one lattice cell holds one group, laid out on a flat patch.
    /// Far from the clear zone a whole group is shown by a single SteamVR overlay; near it each dot gets
    /// its own, so the zone's border stays fine. This keeps the program well inside SteamVR's shared
    /// limit of 128 overlays, which one overlay per dot did not.
    /// </summary>
    public const int DotsPerGroup = 5;

    /// <summary>How many different group layouts exist; a cell always uses the same one.</summary>
    public const int GroupLayouts = 8;

    public readonly record struct Sample(bool OnScreen, bool MayBeBorn, bool MayLive);

    /// <summary>
    /// Fate of a group whose patch centre is <paramref name="centre"/> and whose dots are <paramref name="dots"/>.
    /// The distance shell is judged by the centre, the screen by the dots themselves.
    /// </summary>
    public static Sample Evaluate(Vector3 centre, ReadOnlySpan<Vector3> dots, in HeadPose head, Settings s, in ViewFrustum view)
    {
        bool anyNearScreen = false, anyOnScreen = false;
        foreach (Vector3 dot in dots)
        {
            Vector3 local = head.ToLocal(dot - head.Position);
            anyNearScreen |= view.Contains(local, OffScreenMargin);
            anyOnScreen |= view.Contains(local, 1f);
        }
        if (!anyNearScreen) return default;

        float distance = Vector3.Distance(centre, head.Position);
        bool inShell = distance >= s.NearMeters && distance <= s.FarMeters;
        bool nearShell = distance >= s.NearMeters - DistanceHysteresisMeters
                      && distance <= s.FarMeters + DistanceHysteresisMeters;
        return new Sample(anyOnScreen, inShell, nearShell);
    }

    /// <summary>Lattice step that keeps about <c>Count</c> dots alive; each cell holds one group.</summary>
    public static float CellSize(Settings s, in ViewFrustum view)
    {
        float volume = view.SolidAngle(OffScreenMargin) * (MathF.Pow(s.FarMeters, 3) - MathF.Pow(s.NearMeters, 3)) / 3f;
        // The lower bounds keep the per-frame cell scan small whatever is typed into the settings file.
        // A group is alive as soon as one of its dots is near the screen, so groups reach further out than
        // single points would. Measured on the default view this keeps about 1.28 times too many alive.
        const float GroupOverreach = 1.28f;
        return MathF.Max(MathF.Max(0.5f, s.FarMeters / 6f), MathF.Cbrt(volume * GroupOverreach * DotsPerGroup / s.Count));
    }

    public static Vector3 CellCentre(int ix, int iy, int iz, float cell) => new Vector3(ix + 0.5f, iy + 0.5f, iz + 0.5f) * cell;

    public static int LayoutOf(int ix, int iy, int iz) => (int)(Hash(ix, iy, iz) % GroupLayouts);

    /// <summary>
    /// Dot centres of a layout, in -0.5..0.5 of the patch (x right, y up). The same numbers place the
    /// dots in the group picture and in the room, so a group and its separate dots coincide exactly.
    /// </summary>
    public static Vector2[] LayoutOffsets(int layout)
    {
        const float MinGap = 0.22f;
        var offsets = new Vector2[DotsPerGroup];
        uint state = (uint)layout * 2654435761u + 12345u;
        float Next()
        {
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            return (state & 0xFFFFFF) / (float)0x1000000 - 0.5f;
        }
        for (int i = 0; i < offsets.Length; i++)
        {
            Vector2 candidate = default;
            for (int attempt = 0; attempt < 50; attempt++)
            {
                candidate = new Vector2(Next(), Next());
                bool clear = true;
                for (int j = 0; j < i; j++) clear &= Vector2.Distance(candidate, offsets[j]) >= MinGap;
                if (clear) break;
            }
            offsets[i] = candidate;
        }
        return offsets;
    }

    /// <summary>Where a group's dots are: on the patch through <paramref name="centre"/> with axes x and y.</summary>
    public static void GroupDots(Span<Vector3> dots, Vector3 centre, Vector3 x, Vector3 y, ReadOnlySpan<Vector2> offsets, float reach)
    {
        for (int d = 0; d < dots.Length; d++) dots[d] = centre + (x * offsets[d].X + y * offsets[d].Y) * reach;
    }

    public const float SinglesGuardDeg = 3f;        // go dot-by-dot a little before the zone's soft border is reached
    public const float SinglesHysteresisDeg = 4f;   // ...and back to one picture a little later, to avoid flip-flopping

    /// <summary>
    /// Should this group be shown dot by dot? Yes when any of its dots is in or near the clear zone's
    /// soft border, where each dot needs its own brightness. Elsewhere one picture of the whole group does.
    /// </summary>
    public static bool WantsSingles(ReadOnlySpan<Vector3> dots, in ClearZone zone, Settings s, bool shownAsSingles)
    {
        if (s.CentreDeg <= 0f) return false;
        float nearest = float.MaxValue;
        foreach (Vector3 dot in dots) nearest = MathF.Min(nearest, zone.AngleDeg(dot));
        return nearest < s.CentreDeg + CentreFadeDeg + SinglesGuardDeg + (shownAsSingles ? SinglesHysteresisDeg : 0f);
    }

    /// <summary>Does a dot shown on its own need an overlay right now? Not if the clear zone hides it or it is far off screen.</summary>
    public static bool SingleIsShown(Vector3 dot, in HeadPose head, in ClearZone zone, Settings s, in ViewFrustum view) =>
        zone.Factor(dot, s) > 0f && view.Contains(head.ToLocal(dot - head.Position), OffScreenMargin);

    /// <summary>
    /// Dot centres spread over the patch minus the largest possible dot, whatever the current size:
    /// the dots must not move in the room when the size slider is dragged.
    /// </summary>
    public static float GroupReach(float patchWidth) => patchWidth * LayoutSpread(patchWidth, LargestDotWidth);

    private static readonly float LargestDotWidth = 2f * ReferenceDistance * MathF.Tan(Settings.SizeRange.Max * Deg / 2f);

    /// <summary>
    /// How far, as a share of the patch width, the dot centres may spread: the patch minus one dot, so
    /// that no dot is cut by the picture's edge.
    /// </summary>
    public static float LayoutSpread(float patchWidth, float dotWidth) => MathF.Max(0f, 1f - dotWidth / patchWidth);

    public static float DotWidthMeters(Settings s) =>
        2f * ReferenceDistance * MathF.Tan(s.SizeDeg * Deg / 2f);

    /// <summary>Columns of a transform for a quad at <paramref name="point"/> facing <paramref name="viewer"/>.</summary>
    public static (Vector3 X, Vector3 Y, Vector3 Z) Billboard(Vector3 point, Vector3 viewer)
    {
        Vector3 z = Vector3.Normalize(viewer - point);
        Vector3 upHint = MathF.Abs(z.Y) > 0.99f ? Vector3.UnitX : Vector3.UnitY;
        Vector3 x = Vector3.Normalize(Vector3.Cross(upHint, z));
        return (x, Vector3.Cross(z, x), z);
    }

    private static uint Hash(int x, int y, int z)
    {
        unchecked
        {
            uint h = (uint)x * 73856093u ^ (uint)y * 19349663u ^ (uint)z * 83492791u;
            h ^= h >> 16; h *= 0x7feb352du;
            h ^= h >> 15; h *= 0x846ca68bu;
            h ^= h >> 16;
            return h;
        }
    }
}
