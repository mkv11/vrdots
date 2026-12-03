namespace VRTochki.Tests;

public class LayoutFaderTests
{
    private const float Dt = 1f / 80f;

    /// <summary>Runs ticks until the dots are fully shown and returns the last step.</summary>
    private static LayoutFader.Step Settle(LayoutFader fader, Settings s)
    {
        LayoutFader.Step step = default;
        for (int i = 0; i < 200; i++) step = fader.Advance(s, tracked: true, Dt);
        return step;
    }

    [Fact]
    public void Dots_fade_in_after_start()
    {
        var fader = new LayoutFader();
        var s = new Settings();
        LayoutFader.Step step = Settle(fader, s);
        Assert.Equal(1f, fader.Master);
        Assert.Equal(DotMode.Room, step.Layout!.Mode);
    }

    [Theory]
    [InlineData(DotMode.Head)]
    [InlineData(DotMode.CentreDot)]
    public void Mode_change_takes_effect_and_only_while_the_dots_are_invisible(DotMode newMode)
    {
        var fader = new LayoutFader();
        var s = new Settings();
        Settle(fader, s);

        Settings changed = s with { Mode = newMode };   // one settings object from here on, as in the program
        int releases = 0;
        bool sawNewMode = false;
        for (int i = 0; i < 200; i++)
        {
            float before = fader.Master;
            LayoutFader.Step step = fader.Advance(changed, tracked: true, Dt);
            if (step.ReleaseAll)
            {
                releases++;
                Assert.Equal(0f, fader.Master);
            }
            if (step.Layout?.Mode == newMode) sawNewMode = true;
            // The old layout must stay until the release; the new one must not appear before it.
            if (releases == 0) Assert.Equal(DotMode.Room, step.Layout!.Mode);
            else Assert.Equal(newMode, step.Layout!.Mode);
            if (releases == 0) Assert.True(fader.Master <= before);
        }
        Assert.Equal(1, releases);
        Assert.True(sawNewMode);
        Assert.Equal(1f, fader.Master);
    }

    [Fact]
    public void Count_change_rebuilds_the_dots_but_size_change_does_not()
    {
        var fader = new LayoutFader();
        var s = new Settings();
        Settle(fader, s);

        Settings bigger = s with { SizeDeg = 2f };
        LayoutFader.Step step = fader.Advance(bigger, tracked: true, Dt);
        Assert.False(step.ReleaseAll);
        Assert.Equal(1f, fader.Master);
        Assert.Equal(2f, step.Layout!.SizeDeg);

        Settings fewer = bigger with { Count = 30 };
        int releases = 0;
        for (int i = 0; i < 200; i++) if (fader.Advance(fewer, tracked: true, Dt).ReleaseAll) releases++;
        Assert.Equal(1, releases);
        Assert.Equal(30, fader.Advance(fewer, tracked: true, Dt).Layout!.Count);
    }

    [Fact]
    public void Stopping_fades_out_then_holds_no_dots_and_starting_brings_them_back()
    {
        var fader = new LayoutFader();
        var s = new Settings();
        Settle(fader, s);

        Settings stopped = s with { Enabled = false };
        LayoutFader.Step first = fader.Advance(stopped, tracked: true, Dt);
        Assert.False(first.ReleaseAll);                 // still visible: fade first
        Assert.InRange(fader.Master, 0.01f, 0.99f);
        LayoutFader.Step last = Settle(fader, stopped);
        Assert.Equal(0f, fader.Master);
        Assert.True(last.ReleaseAll);
        Assert.Null(last.Layout);

        Settle(fader, s);
        Assert.Equal(1f, fader.Master);
    }

    [Fact]
    public void Lost_tracking_fades_the_dots_out_without_re_placing_them()
    {
        var fader = new LayoutFader();
        var s = new Settings();
        Settle(fader, s);
        LayoutFader.Step step = default;
        for (int i = 0; i < 200; i++) step = fader.Advance(s, tracked: false, Dt);
        Assert.Equal(0f, fader.Master);
        Assert.Null(step.Layout);
        Assert.False(step.ReleaseAll);
    }
}
