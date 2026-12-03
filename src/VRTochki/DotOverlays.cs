using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Valve.VR;

namespace VRTochki;

/// <summary>
/// Owns the SteamVR overlays that show the dots. Dots live in groups of <see cref="DotField.DotsPerGroup"/>
/// on flat patches fixed in the room. A group far from the clear zone is one overlay showing a picture
/// of all its dots; a group near the zone is shown dot by dot, so the zone's border stays fine.
/// SteamVR allows 128 overlays for all programs together, so this class takes little more than half of that.
/// </summary>
public sealed class DotOverlays : IDisposable
{
    private const int MaxOverlays = 72;
    private const float FadeSeconds = 0.6f;          // only for dots that must appear or vanish on screen
    private const double PictureRefreshSeconds = 0.1;   // redrawing the group pictures is heavy; a slider drag need not do it every frame

    /// <summary>Poses are read and dots are placed in the same space, or the dots would drift from the room.</summary>
    public const ETrackingUniverseOrigin Universe = ETrackingUniverseOrigin.TrackingUniverseStanding;

    private static readonly HeadPose HeadSpace = new(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);

    private sealed class Slot
    {
        public ulong Handle;
        public bool Used;
        public bool IsSingle;
        public int Layout;             // which group picture it shows, when it is not a single dot
        public bool HasPicture;        // a picture was given to it at least once
        public float Base;             // brightness before opacity and the master fade: life gain times clear-zone factor
        public float SentAlpha = -1f;
    }

    private sealed class Group
    {
        public (int, int, int) Cell;
        public Vector3 Centre, X, Y, Z;    // the patch: its middle and its axes, fixed at birth
        public Vector3[] Dots = [];
        public int Layout;
        public float Gain;                 // 0..1 life brightness; changes only by time, never by head direction
        public bool AsSingles;
        public Slot? Whole;
        public readonly Slot?[] Singles = new Slot?[DotField.DotsPerGroup];
    }

    private readonly CVROverlay _overlay;
    private readonly ViewFrustum _view;
    private readonly GpuTexture? _singlePicture;
    private readonly GpuTexture[] _groupPictures = [];
    private readonly Vector2[][] _layouts = new Vector2[DotField.GroupLayouts][];
    private readonly List<Slot> _slots = [];
    private readonly Dictionary<(int, int, int), Group> _groups = [];
    private readonly List<Group> _scratch = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private ClearZone _zone;
    private bool _gluedToHead;         // the current groups are laid out in head space, not room space
    private Slot? _centreDot;
    private float _centreDotGain;
    private float _colorPosition = -1f, _dotWidth = -1f, _patchWidth = -1f, _drawnFraction = -1f;
    private double _nextPictureRefresh;
    private float _drawnPatchWidth = -1f;
    private readonly byte[] _groupPixels = [];   // one reused buffer for drawing the group pictures

    /// <summary>How many overlays SteamVR let us create; 0 means the dots cannot be shown at all.</summary>
    public int Capacity => _slots.Count;

    /// <param name="gpu">Null when Direct3D is unavailable: then every dot gets its own overlay, as a fallback.</param>
    public DotOverlays(CVROverlay overlay, ViewFrustum view, Gpu? gpu)
    {
        (_overlay, _view) = (overlay, view);
        for (int i = 0; i < _layouts.Length; i++) _layouts[i] = DotField.LayoutOffsets(i);

        byte[] single = DotPictures.Single();
        if (gpu is not null)
        {
            var pictures = new List<GpuTexture>();
            try
            {
                _singlePicture = new GpuTexture(gpu, DotPictures.SingleSize, DotPictures.SingleSize);
                _singlePicture.Update(single);
                for (int i = 0; i < DotField.GroupLayouts; i++)
                    pictures.Add(new GpuTexture(gpu, DotPictures.GroupSize, DotPictures.GroupSize));
                _groupPictures = pictures.ToArray();
                _groupPixels = new byte[DotPictures.GroupSize * DotPictures.GroupSize * 4];
            }
            catch (Exception)
            {
                // Not enough video memory or a lost device: do without, one overlay per dot.
                foreach (GpuTexture picture in pictures) picture.Dispose();
                _singlePicture?.Dispose();
                _singlePicture = null;
                gpu = null;
            }
        }

        GCHandle pin = GCHandle.Alloc(single, GCHandleType.Pinned);
        try
        {
            int pid = Environment.ProcessId;
            for (int i = 0; i < MaxOverlays; i++)
            {
                ulong handle = 0;
                if (_overlay.CreateOverlay($"vrtochki.dot.{pid}.{i}", $"VR Tochki dot {i}", ref handle) != EVROverlayError.None) break;
                // Without a graphics device every overlay is a single dot for good and gets its picture now.
                if (gpu is null && _overlay.SetOverlayRaw(handle, pin.AddrOfPinnedObject(), DotPictures.SingleSize, DotPictures.SingleSize, 4) != EVROverlayError.None)
                {
                    _overlay.DestroyOverlay(handle);
                    break;
                }
                _slots.Add(new Slot { Handle = handle });
            }
        }
        finally
        {
            pin.Free();
        }
    }

    private bool GroupsAvailable => _groupPictures.Length > 0;

    /// <summary>One tick of whichever mode <paramref name="s"/> asks for.</summary>
    public void Update(in HeadPose head, Settings s, float master, float dt)
    {
        ApplyLook(s);
        if (s.Mode == DotMode.CentreDot)
        {
            UpdateCentreDot(s, master, dt);
            return;
        }

        bool glued = s.Mode == DotMode.Head;
        if (glued != _gluedToHead)
        {
            ReleaseAll();
            _gluedToHead = glued;
        }
        if (glued)
        {
            // Dots glued to the headset are simply laid out in head space, where the head never moves.
            UpdateGroups(HeadSpace, ClearZone.HeadLocal(s), s, master, dt);
        }
        else
        {
            _zone.Follow(head, s, dt);
            UpdateGroups(head, _zone, s, master, dt);
        }
    }

    /// <summary>Per-tick work when dots must not be re-placed (no valid pose): only the overall brightness changes.</summary>
    public void UpdateAlphaOnly(Settings s, float master, float dt)
    {
        foreach (Slot slot in _slots)
            if (slot.Used) SendAlpha(slot, slot.Base * s.Opacity * master);
    }

    public void ReleaseAll()
    {
        foreach (Group g in _groups.Values) FreeSlots(g);
        _groups.Clear();
        if (_centreDot is not null) Free(_centreDot);
        _centreDot = null;
        _zone = default;   // the next room dots start with the clear zone where the user is looking now
    }

    public void Dispose()
    {
        foreach (Slot slot in _slots) _overlay.DestroyOverlay(slot.Handle);
        _slots.Clear();
        _groups.Clear();
        _singlePicture?.Dispose();
        foreach (GpuTexture picture in _groupPictures) picture.Dispose();
    }

    // ---- look ----

    private void ApplyLook(Settings s)
    {
        if (_colorPosition != s.ColorPosition)
        {
            _colorPosition = s.ColorPosition;
            var (r, g, b) = DotColor.FromPosition(s.ColorPosition);
            foreach (Slot slot in _slots) _overlay.SetOverlayColor(slot.Handle, r, g, b);
        }

        float dotWidth = DotField.DotWidthMeters(s);
        _patchWidth = DotField.CellSize(s, _view);
        if (_dotWidth != dotWidth)
        {
            _dotWidth = dotWidth;
            foreach (Slot slot in _slots)
                if (slot.Used && slot.IsSingle) _overlay.SetOverlayWidthInMeters(slot.Handle, dotWidth);
        }

        // The group pictures hold dots of the current size, so a new size means new pictures. They are
        // updated in place: every overlay showing them changes at once.
        float fraction = dotWidth / _patchWidth;
        // The pause between redraws is for slider drags; a new patch size (new dot count) must not wait,
        // or freshly built groups would show pictures made for the old size.
        bool due = _patchWidth != _drawnPatchWidth || _clock.Elapsed.TotalSeconds >= _nextPictureRefresh;
        if (GroupsAvailable && due && (fraction != _drawnFraction || _patchWidth != _drawnPatchWidth))
        {
            _drawnFraction = fraction;
            _drawnPatchWidth = _patchWidth;
            _nextPictureRefresh = _clock.Elapsed.TotalSeconds + PictureRefreshSeconds;
            float spread = DotField.GroupReach(_patchWidth) / _patchWidth;
            Span<Vector2> scaled = stackalloc Vector2[DotField.DotsPerGroup];
            for (int i = 0; i < _groupPictures.Length; i++)
            {
                for (int d = 0; d < scaled.Length; d++) scaled[d] = _layouts[i][d] * spread;
                DotPictures.Group(_groupPixels, scaled, fraction);
                _groupPictures[i].Update(_groupPixels);
            }
            // SteamVR copies a picture when it is handed over, so overlays already showing one need it again.
            foreach (Slot slot in _slots)
                if (slot.Used && !slot.IsSingle) GivePicture(slot, _groupPictures[slot.Layout]);
        }
    }

    // ---- groups ----

    private void UpdateGroups(in HeadPose pose, in ClearZone zone, Settings s, float master, float dt)
    {
        _scratch.Clear();
        _scratch.AddRange(_groups.Values);
        foreach (Group g in _scratch)
        {
            DotField.Sample at = DotField.Evaluate(g.Centre, g.Dots, pose, s, _view);
            if (at.MayLive)
            {
                g.Gain = MathF.Min(1f, g.Gain + dt / FadeSeconds);
            }
            else
            {
                // Out of view it goes at once; in view (the user walked away from it) it fades out first.
                g.Gain -= dt / FadeSeconds;
                if (!at.OnScreen || g.Gain <= 0f)
                {
                    FreeSlots(g);
                    _groups.Remove(g.Cell);
                    continue;
                }
            }
            Present(g, pose, zone, s, master);
        }

        float cell = _patchWidth;
        float groupReach = DotField.GroupReach(cell);
        Span<Vector3> candidate = stackalloc Vector3[DotField.DotsPerGroup];
        int reach = (int)MathF.Ceiling(s.FarMeters / cell) + 1;
        int cx = (int)MathF.Floor(pose.Position.X / cell);
        int cy = (int)MathF.Floor(pose.Position.Y / cell);
        int cz = (int)MathF.Floor(pose.Position.Z / cell);

        for (int ix = cx - reach; ix <= cx + reach; ix++)
        for (int iy = cy - reach; iy <= cy + reach; iy++)
        for (int iz = cz - reach; iz <= cz + reach; iz++)
        {
            if (_groups.ContainsKey((ix, iy, iz))) continue;
            Vector3 centre = DotField.CellCentre(ix, iy, iz, cell);
            float distance = Vector3.Distance(centre, pose.Position);
            if (distance < s.NearMeters || distance > s.FarMeters) continue;

            var (x, y, z) = DotField.Billboard(centre, pose.Position);
            int layout = DotField.LayoutOf(ix, iy, iz);
            DotField.GroupDots(candidate, centre, x, y, _layouts[layout], groupReach);

            DotField.Sample at = DotField.Evaluate(centre, candidate, pose, s, _view);
            if (!at.MayBeBorn) continue;

            // Beyond the screen edge a group starts at full brightness: it must already be there when it comes into view.
            var g = new Group { Cell = (ix, iy, iz), Centre = centre, X = x, Y = y, Z = z, Dots = candidate.ToArray(), Layout = layout, Gain = at.OnScreen ? 0f : 1f };
            _groups[g.Cell] = g;
            Present(g, pose, zone, s, master);
        }
    }

    /// <summary>Shows a group the right way for where it is: as one picture, or dot by dot near the clear zone.</summary>
    private void Present(Group g, in HeadPose pose, in ClearZone zone, Settings s, float master)
    {
        bool singles = !GroupsAvailable || DotField.WantsSingles(g.Dots, zone, s, g.AsSingles);

        if (!singles)
        {
            g.Whole ??= Take(g.Centre, g, isSingle: false, g.Gain * s.Opacity * master);
            if (g.Whole is not null)
            {
                g.Whole.Base = g.Gain;
                SendAlpha(g.Whole, g.Gain * s.Opacity * master);
                // The picture is up; only now let go of the separate dots, so nothing blinks out in between.
                for (int d = 0; d < g.Singles.Length; d++)
                {
                    if (g.Singles[d] is { } single) Free(single);
                    g.Singles[d] = null;
                }
                g.AsSingles = false;
                return;
            }
            // No overlay left for the picture: keep showing whatever separate dots there are.
        }

        bool allShown = true;
        for (int d = 0; d < g.Dots.Length; d++)
        {
            float clear = zone.Factor(g.Dots[d], s);
            if (!DotField.SingleIsShown(g.Dots[d], pose, zone, s, _view))
            {
                if (g.Singles[d] is { } unused) Free(unused);
                g.Singles[d] = null;
                continue;
            }
            g.Singles[d] ??= Take(g.Dots[d], g, isSingle: true, g.Gain * clear * s.Opacity * master);
            if (g.Singles[d] is { } slot)
            {
                slot.Base = g.Gain * clear;
                SendAlpha(slot, slot.Base * s.Opacity * master);
            }
            else
            {
                allShown = false;
            }
        }
        // The picture goes only once every dot it showed has its own overlay; otherwise dots would vanish.
        if (g.Whole is not null && allShown)
        {
            Free(g.Whole);
            g.Whole = null;
        }
        if (g.Whole is not null)
        {
            g.Whole.Base = g.Gain;
            SendAlpha(g.Whole, g.Gain * s.Opacity * master);
        }
        g.AsSingles = g.Whole is null;
        // A group still waiting for a free overlay stays dark, so that it fades in when one turns up
        // instead of appearing on screen at full brightness.
        if (!allShown && g.Whole is null && !AnySingle(g)) g.Gain = 0f;
    }

    private static bool AnySingle(Group g)
    {
        foreach (Slot? single in g.Singles)
            if (single is not null) return true;
        return false;
    }

    private void FreeSlots(Group g)
    {
        if (g.Whole is not null) Free(g.Whole);
        g.Whole = null;
        for (int d = 0; d < g.Singles.Length; d++)
        {
            if (g.Singles[d] is { } single) Free(single);
            g.Singles[d] = null;
        }
    }

    // ---- centre dot ----

    private void UpdateCentreDot(Settings s, float master, float dt)
    {
        if (_groups.Count > 0) ReleaseAll();
        if (_centreDot is null)
        {
            _centreDotGain = 0f;
            _centreDot = Take(isSingle: true, 0f, Matrix(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(0f, 0f, -DotField.ReferenceDistance)), headRelative: true);
            if (_centreDot is null) return;
        }
        _centreDotGain = MathF.Min(1f, _centreDotGain + dt / FadeSeconds);
        _centreDot.Base = _centreDotGain;
        SendAlpha(_centreDot, _centreDotGain * s.Opacity * master);
    }

    // ---- overlays ----

    private Slot? Take(Vector3 position, Group g, bool isSingle, float alpha) =>
        Take(isSingle, alpha, Matrix(g.X, g.Y, g.Z, position), _gluedToHead, g.Layout);

    /// <summary>Takes a free overlay, gives it the right picture, size and place, and shows it. Null when none is free.</summary>
    private Slot? Take(bool isSingle, float alpha, HmdMatrix34_t transform, bool headRelative, int layout = 0)
    {
        // Prefer an overlay that showed the same kind of picture before: SteamVR keeps a copy per overlay
        // and has to allocate a new one whenever the picture size changes (64 px dot vs 1024 px group).
        Slot? slot = _slots.Find(x => !x.Used && x.HasPicture && x.IsSingle == isSingle)
                  ?? _slots.Find(x => !x.Used && !x.HasPicture)
                  ?? _slots.Find(x => !x.Used);
        if (slot is null) return null;

        GpuTexture? picture = isSingle ? _singlePicture : _groupPictures[layout];
        // A single dot's picture never changes, so an overlay that already has it needs nothing.
        bool keepsPicture = isSingle && slot.HasPicture && slot.IsSingle;
        if (picture is not null && !keepsPicture && !GivePicture(slot, picture)) return null;
        slot.Layout = layout;
        _overlay.SetOverlayWidthInMeters(slot.Handle, isSingle ? _dotWidth : _patchWidth);
        if (headRelative) _overlay.SetOverlayTransformTrackedDeviceRelative(slot.Handle, OpenVR.k_unTrackedDeviceIndex_Hmd, ref transform);
        else _overlay.SetOverlayTransformAbsolute(slot.Handle, Universe, ref transform);
        _overlay.SetOverlayAlpha(slot.Handle, alpha);
        _overlay.ShowOverlay(slot.Handle);
        (slot.Used, slot.IsSingle, slot.SentAlpha) = (true, isSingle, alpha);
        return slot;
    }

    private bool GivePicture(Slot slot, GpuTexture picture)
    {
        var texture = new Texture_t { handle = picture.Handle, eType = ETextureType.DirectX, eColorSpace = EColorSpace.Auto };
        // A refusal here means the graphics device or SteamVR's side of it is gone. Raising it ends this
        // connection; the session reports the error, drops the dots and connects afresh.
        EVROverlayError error = _overlay.SetOverlayTexture(slot.Handle, ref texture);
        if (error != EVROverlayError.None) throw new InvalidOperationException("SetOverlayTexture: " + error);
        slot.HasPicture = true;
        return true;
    }

    private void Free(Slot slot)
    {
        _overlay.HideOverlay(slot.Handle);
        slot.Used = false;
    }

    private void SendAlpha(Slot slot, float alpha)
    {
        // Skip tiny steps to save calls, but always let a dot reach exactly zero.
        if (alpha == slot.SentAlpha || (alpha > 0f && MathF.Abs(alpha - slot.SentAlpha) < 0.002f)) return;
        _overlay.SetOverlayAlpha(slot.Handle, alpha);
        slot.SentAlpha = alpha;
    }

    // HmdMatrix34_t is row-major 3x4: the columns are the X, Y, Z axes and the position.
    private static HmdMatrix34_t Matrix(Vector3 x, Vector3 y, Vector3 z, Vector3 p) => new()
    {
        m0 = x.X, m1 = y.X, m2 = z.X, m3 = p.X,
        m4 = x.Y, m5 = y.Y, m6 = z.Y, m7 = p.Y,
        m8 = x.Z, m9 = y.Z, m10 = z.Z, m11 = p.Z,
    };
}
