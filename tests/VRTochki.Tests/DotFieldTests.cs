using System.Numerics;

namespace VRTochki.Tests;

public class DotFieldTests
{
    private static readonly Settings S = new();   // shell 1.5..3 m, clear zone 20 deg
    private static readonly ViewFrustum View = new(1.2f, 1.2f, 1.1f, 1.1f);   // about 50 deg sideways, 48 up and down
    // Head at eye height, looking along -Z.
    private static readonly HeadPose Head = new(new Vector3(0, 1.6f, 0), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);

    /// <summary>A room point at the given view angles (right, up) and distance from the head.</summary>
    private static Vector3 At(in HeadPose head, float rightDeg, float upDeg, float distance)
    {
        float yaw = rightDeg * MathF.PI / 180f, pitch = upDeg * MathF.PI / 180f;
        var local = new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));
        return head.Position + (head.Right * local.X + head.Up * local.Y + head.Back * local.Z) * distance;
    }

    private static HeadPose YawedLeft(float degrees)
    {
        float yaw = degrees * MathF.PI / 180f;
        return new HeadPose(Head.Position, new Vector3(MathF.Cos(yaw), 0, -MathF.Sin(yaw)), Vector3.UnitY,
            new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw)));
    }

    /// <summary>A group that is just one point: enough to test the screen and distance rules.</summary>
    private static DotField.Sample Evaluate(Vector3 point) => DotField.Evaluate(point, [point], Head, S, View);

    [Fact]
    public void Group_straight_ahead_is_on_screen_and_alive()
    {
        DotField.Sample s = Evaluate(At(Head, 0, 0, 2));
        Assert.True(s.OnScreen && s.MayBeBorn && s.MayLive);
    }

    [Fact]
    public void Group_exists_just_beyond_the_screen_edge_so_a_turning_head_finds_it_ready()
    {
        DotField.Sample s = Evaluate(At(Head, 54, 0, 2));
        Assert.False(s.OnScreen);
        Assert.True(s.MayBeBorn);
    }

    [Fact]
    public void Group_counts_as_on_screen_when_any_of_its_dots_is()
    {
        Vector3 offScreen = At(Head, 54, 0, 2), onScreen = At(Head, 40, 0, 2);
        Assert.True(DotField.Evaluate(offScreen, [offScreen, onScreen], Head, S, View).OnScreen);
    }

    [Theory]
    [InlineData(70f)]      // far beyond the edge
    [InlineData(180f)]     // behind the head
    public void No_group_far_outside_the_view(float rightDeg) => Assert.False(Evaluate(At(Head, rightDeg, 0, 2)).MayLive);

    [Theory]
    [InlineData(1.4f)]
    [InlineData(3.1f)]
    public void Group_is_not_born_outside_the_distance_shell(float distance) =>
        Assert.False(Evaluate(At(Head, 0, 0, distance)).MayBeBorn);

    [Fact]
    public void Head_sway_does_not_switch_off_a_group_at_the_shell_border()
    {
        Assert.True(Evaluate(At(Head, 0, 0, 3.15f)).MayLive);
        Assert.False(Evaluate(At(Head, 0, 0, 3.4f)).MayLive);
    }

    [Fact]
    public void Billboard_faces_the_viewer()
    {
        var (x, y, z) = DotField.Billboard(new Vector3(0, 1.6f, -2), Head.Position);
        Assert.True(Vector3.Distance(z, Vector3.UnitZ) < 1e-4f);
        Assert.True(Vector3.Distance(x, Vector3.UnitX) < 1e-4f);
        Assert.True(Vector3.Distance(y, Vector3.UnitY) < 1e-4f);
    }

    [Fact]
    public void Layouts_are_stable_keep_dots_apart_and_stay_inside_the_patch()
    {
        for (int layout = 0; layout < DotField.GroupLayouts; layout++)
        {
            Vector2[] offsets = DotField.LayoutOffsets(layout);
            Assert.Equal(DotField.DotsPerGroup, offsets.Length);
            Assert.Equal(offsets, DotField.LayoutOffsets(layout));
            for (int i = 0; i < offsets.Length; i++)
            {
                Assert.InRange(offsets[i].X, -0.5f, 0.5f);
                Assert.InRange(offsets[i].Y, -0.5f, 0.5f);
                for (int j = 0; j < i; j++) Assert.True(Vector2.Distance(offsets[i], offsets[j]) > 0.1f);
            }
        }
        Assert.NotEqual(DotField.LayoutOffsets(0), DotField.LayoutOffsets(1));
        Assert.InRange(DotField.LayoutOf(3, -2, 7), 0, DotField.GroupLayouts - 1);
        Assert.Equal(DotField.LayoutOf(3, -2, 7), DotField.LayoutOf(3, -2, 7));
    }

    [Fact]
    public void A_group_and_its_separate_dots_coincide()
    {
        // The dot's place in the room and its place in the group picture come from the same numbers.
        float patch = 1.1f, reach = DotField.GroupReach(patch);
        Vector2[] offsets = DotField.LayoutOffsets(3);
        Vector3 centre = new(0, 1.6f, -2);
        var dots = new Vector3[offsets.Length];
        DotField.GroupDots(dots, centre, Vector3.UnitX, Vector3.UnitY, offsets, reach);

        Span<Vector2> inPicture = stackalloc Vector2[offsets.Length];
        for (int i = 0; i < offsets.Length; i++) inPicture[i] = offsets[i] * (reach / patch);
        byte[] picture = DotPictures.Group(inPicture, 0.03f);

        for (int i = 0; i < dots.Length; i++)
        {
            // Where the room dot lands on the patch, as a pixel of the picture (x right, y down).
            float u = (dots[i].X - centre.X) / patch + 0.5f, v = 0.5f - (dots[i].Y - centre.Y) / patch;
            int px = (int)(u * DotPictures.GroupSize), py = (int)(v * DotPictures.GroupSize);
            Assert.True(picture[(py * DotPictures.GroupSize + px) * 4 + 3] > 200, $"dot {i} is not where the picture shows it");
        }
        Assert.True(reach < patch);   // no dot is cut by the picture's edge, even at the largest size
    }

    [Fact]
    public void Dot_size_does_not_move_the_dots()
    {
        Assert.Equal(DotField.GroupReach(1.1f), DotField.GroupReach(1.1f));
        Assert.True(DotField.GroupReach(1.1f) <= 1.1f - DotField.DotWidthMeters(new Settings { SizeDeg = Settings.SizeRange.Max }) + 1e-4f);
    }

    [Fact]
    public void Groups_near_the_clear_zone_are_shown_dot_by_dot_and_far_ones_as_one_picture()
    {
        var zone = new ClearZone();
        zone.Follow(Head, S, 0.011f);
        Vector3[] atBorder = [At(Head, 28, 0, 2), At(Head, 45, 0, 2)];
        Vector3[] farOut = [At(Head, 45, 0, 2), At(Head, 50, 10, 2)];
        Assert.True(DotField.WantsSingles(atBorder, zone, S, shownAsSingles: false));
        Assert.False(DotField.WantsSingles(farOut, zone, S, shownAsSingles: false));

        // Hysteresis: a group just outside the limit stays as it was.
        Vector3[] justOutside = [At(Head, S.CentreDeg + DotField.CentreFadeDeg + DotField.SinglesGuardDeg + 2f, 0, 2)];
        Assert.False(DotField.WantsSingles(justOutside, zone, S, shownAsSingles: false));
        Assert.True(DotField.WantsSingles(justOutside, zone, S, shownAsSingles: true));

        // No clear zone: nothing needs separate dots.
        Assert.False(DotField.WantsSingles(atBorder, zone, S with { CentreDeg = 0f }, shownAsSingles: false));
    }

    [Fact]
    public void A_separate_dot_inside_the_clear_zone_or_far_off_screen_takes_no_overlay()
    {
        var zone = new ClearZone();
        zone.Follow(Head, S, 0.011f);
        Assert.False(DotField.SingleIsShown(At(Head, 5, 0, 2), Head, zone, S, View));
        Assert.True(DotField.SingleIsShown(At(Head, 35, 0, 2), Head, zone, S, View));
        Assert.False(DotField.SingleIsShown(At(Head, 75, 0, 2), Head, zone, S, View));
    }

    /// <summary>
    /// The reason for groups: SteamVR allows 128 overlays for all programs together. This lays the dots
    /// out exactly as the program does and counts the overlays it would take.
    /// </summary>
    [Theory]
    [InlineData(90, 20f)]     // defaults
    [InlineData(100, 20f)]
    [InlineData(100, 0f)]     // no clear zone: pictures only
    [InlineData(100, 25f)]
    [InlineData(100, 30f)]
    [InlineData(100, 35f)]
    [InlineData(100, 40f)]
    [InlineData(100, 45f)]    // the largest clear zone
    [InlineData(50, 10f)]
    public void Overlays_needed_stay_well_under_the_SteamVR_limit(int count, float centreDeg)
    {
        Settings s = S with { Count = count, CentreDeg = centreDeg, CentreLagSeconds = 0f };
        float cell = DotField.CellSize(s, View), reach = DotField.GroupReach(cell);
        int worst = 0, dotsTotal = 0, samples = 0;
        for (float yawDeg = 0; yawDeg < 180; yawDeg += 11, samples++)
        {
            HeadPose head = YawedLeft(yawDeg) with { Position = new Vector3(yawDeg * 0.011f, 1.6f, yawDeg * 0.007f) };
            var zone = new ClearZone();
            zone.Follow(head, s, 0.011f);
            int overlays = 0;
            int span = (int)MathF.Ceiling(s.FarMeters / cell) + 2;
            for (int ix = -span; ix <= span; ix++)
            for (int iy = -span; iy <= span; iy++)
            for (int iz = -span; iz <= span; iz++)
            {
                Vector3 centre = DotField.CellCentre(ix, iy, iz, cell);
                var (x, y, _) = DotField.Billboard(centre, head.Position);
                var dots = new Vector3[DotField.DotsPerGroup];
                DotField.GroupDots(dots, centre, x, y, DotField.LayoutOffsets(DotField.LayoutOf(ix, iy, iz)), reach);
                // Steady state: what exists after the head has rested in this pose. Right after a quick
                // turn or a walk a few more groups linger (hysteresis); the pool then runs out for a
                // moment and the late groups fade in when overlays free up.
                if (!DotField.Evaluate(centre, dots, head, s, View).MayBeBorn) continue;
                dotsTotal += dots.Length;
                if (!DotField.WantsSingles(dots, zone, s, shownAsSingles: false)) overlays++;
                else foreach (Vector3 dot in dots) if (DotField.SingleIsShown(dot, head, zone, s, View)) overlays++;
            }
            worst = Math.Max(worst, overlays);
        }
        float alive = (float)dotsTotal / samples;
        Assert.InRange(alive, count * 0.8f, count * 1.25f);   // the dot count the user asked for, roughly
        Assert.True(worst <= 64, $"needs {worst} overlays for count {count}, clear zone {centreDeg} deg, dots alive {alive:F0}");
    }

    [Fact]
    public void Room_dot_moves_opposite_to_the_head_turn()
    {
        Vector3 dot = At(Head, 30, 0, 2);
        HeadPose turned = YawedLeft(20);
        Vector3 before = Head.ToLocal(dot - Head.Position), after = turned.ToLocal(dot - Head.Position);
        float delta = MathF.Atan2(after.X, -after.Z) - MathF.Atan2(before.X, -before.Z);
        Assert.Equal(20f * MathF.PI / 180f, delta, 3);   // head went left, the dot went right by the same angle
    }

    [Fact]
    public void Clear_zone_hides_the_centre_and_has_a_soft_border()
    {
        var zone = new ClearZone();
        zone.Follow(Head, S, 0.011f);
        Assert.Equal(0f, zone.Factor(At(Head, 0, 0, 2), S));
        Assert.Equal(1f, zone.Factor(At(Head, 35, 0, 2), S));
        Assert.InRange(zone.Factor(At(Head, 25, 0, 2), S), 0.01f, 0.99f);
        Assert.Equal(25f, zone.AngleDeg(At(Head, 25, 0, 2)), 1);
    }

    [Fact]
    public void Clear_zone_stays_put_during_a_turn_and_catches_up_later()
    {
        var zone = new ClearZone();
        zone.Follow(Head, S, 0.011f);
        HeadPose turned = YawedLeft(40);
        zone.Follow(turned, S, 0.011f);
        Assert.Equal(0f, zone.Factor(At(Head, 0, 0, 2), S));          // one frame later it has barely moved
        for (int i = 0; i < 900; i++) zone.Follow(turned, S, 0.011f);   // ten seconds
        Assert.Equal(0f, zone.Factor(At(turned, 0, 0, 2), S));
        Assert.Equal(1f, zone.Factor(At(Head, 0, 0, 2), S));
    }

    [Fact]
    public void Clear_zone_with_zero_lag_follows_at_once()
    {
        Settings instant = S with { CentreLagSeconds = 0f };
        var zone = new ClearZone();
        zone.Follow(Head, instant, 0.011f);
        HeadPose turned = YawedLeft(40);
        zone.Follow(turned, instant, 0.011f);
        Assert.Equal(0f, zone.Factor(At(turned, 0, 0, 2), instant));
    }

    [Fact]
    public void Offset_moves_the_clear_zone()
    {
        Settings shifted = S with { OffsetXDeg = 30f, CentreLagSeconds = 0f };
        var zone = new ClearZone();
        zone.Follow(Head, shifted, 0.011f);
        Assert.Equal(0f, zone.Factor(At(Head, 30, 0, 2), shifted));
        Assert.True(zone.Factor(At(Head, 0, 0, 2), shifted) > 0f);
    }

    [Fact]
    public void Head_local_zone_is_straight_ahead_of_the_headset_and_obeys_the_offset()
    {
        ClearZone zone = ClearZone.HeadLocal(S);
        Assert.Equal(0f, zone.Factor(new Vector3(0, 0, -2), S));                  // straight ahead, in head coordinates
        Assert.Equal(1f, zone.Factor(new Vector3(2, 0, -2), S));                  // 45 deg to the right
        Settings shifted = S with { OffsetXDeg = 30f };
        Assert.True(ClearZone.HeadLocal(shifted).Factor(new Vector3(0, 0, -2), shifted) > 0f);
    }

    [Fact]
    public void Zero_size_switches_the_clear_zone_off()
    {
        Settings none = S with { CentreDeg = 0f };
        var zone = new ClearZone();
        zone.Follow(Head, none, 0.011f);
        Assert.Equal(1f, zone.Factor(At(Head, 0, 0, 2), none));
    }

    [Fact]
    public void Single_dot_picture_is_a_soft_white_disc()
    {
        byte[] p = DotPictures.Single();
        int size = DotPictures.SingleSize, mid = (size / 2 * size + size / 2) * 4;
        Assert.Equal((255, 255, 255, 255), (p[mid], p[mid + 1], p[mid + 2], p[mid + 3]));
        Assert.Equal(0, p[3]);                                   // corner is transparent
        int edge = (size / 2 * size + size - 4) * 4;
        Assert.InRange(p[edge + 3], 1, 254);                     // soft edge
    }
}
