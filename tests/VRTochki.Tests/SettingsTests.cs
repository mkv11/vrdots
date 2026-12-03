namespace VRTochki.Tests;

public class SettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vrtochki-tests-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Out_of_range_values_are_pulled_into_range()
    {
        Settings s = (new Settings { SizeDeg = 99f, Opacity = -1f, Count = 100000, CentreDeg = 500f, NearMeters = 5f, FarMeters = 1f }).Sanitized();
        Assert.Equal(Settings.SizeRange.Max, s.SizeDeg);
        Assert.Equal(Settings.OpacityRange.Min, s.Opacity);
        Assert.Equal(100, s.Count);
        Assert.Equal(Settings.CentreRange.Max, s.CentreDeg);
        Assert.True(s.FarMeters >= s.NearMeters + 0.5f);
    }

    [Fact]
    public void Settings_survive_a_save_and_load()
    {
        var original = new Settings
        {
            Enabled = false, Mode = DotMode.CentreDot, SizeDeg = 1.3f, ColorPosition = 0.5f, CentreLagSeconds = 3f,
            Hotkeys = new() { [HotkeyAction.NextMode] = new Hotkey(0x78, Ctrl: true) },
        }.Sanitized();
        Settings? loaded = Settings.FromJson(original.ToJson());
        Assert.NotNull(loaded);
        Assert.Equal(original.ToJson(), loaded.ToJson());
        Assert.Equal(new Hotkey(0x78, Ctrl: true), loaded.Hotkeys[HotkeyAction.NextMode]);
    }

    [Fact]
    public void Store_writes_changes_to_disk_and_reads_them_back()
    {
        using (var store = new SettingsStore(FilePath))
        {
            store.Update(s => s with { SizeDeg = 1.7f, Mode = DotMode.Head });
        }   // Dispose flushes
        using var reopened = new SettingsStore(FilePath);
        Assert.Equal(1.7f, reopened.Current.SizeDeg, 3);
        Assert.Equal(DotMode.Head, reopened.Current.Mode);
    }

    [Fact]
    public void Store_saves_by_itself_shortly_after_a_change()
    {
        using var store = new SettingsStore(FilePath);
        store.Update(s => s with { Opacity = 0.8f });
        for (int i = 0; i < 40 && !File.Exists(FilePath); i++) Thread.Sleep(100);
        Assert.True(File.Exists(FilePath));
        Assert.Equal(0.8f, Settings.FromJson(File.ReadAllText(FilePath))!.Opacity, 3);
    }

    [Theory]
    [InlineData("{ this is not json")]
    [InlineData("")]
    [InlineData("null")]
    public void Broken_file_gives_defaults_instead_of_a_crash(string content)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, content);
        using var store = new SettingsStore(FilePath);
        Assert.Equal(new Settings().ToJson(), store.Current.ToJson());
    }

    [Fact]
    public void Broken_file_is_kept_aside_for_inspection()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ broken");
        using var store = new SettingsStore(FilePath);
        Assert.Equal("{ broken", File.ReadAllText(FilePath + ".bad"));
    }

    [Fact]
    public void Odd_hotkey_tables_are_repaired()
    {
        Settings defaults = new();
        Settings? missing = Settings.FromJson("""{ "hotkeys": null }""");
        Assert.Equal(defaults.Hotkeys[HotkeyAction.NextMode], missing!.Hotkeys[HotkeyAction.NextMode]);

        Settings? partial = Settings.FromJson("""{ "hotkeys": { "NextMode": { "key": 120 }, "SizeBigger": { "key": 9999 } } }""");
        Assert.Equal(new Hotkey(120), partial!.Hotkeys[HotkeyAction.NextMode]);
        Assert.False(partial.Hotkeys[HotkeyAction.SizeBigger].IsAssigned);                                     // impossible key code
        Assert.Equal(defaults.Hotkeys[HotkeyAction.ToggleEnabled], partial.Hotkeys[HotkeyAction.ToggleEnabled]); // not mentioned
    }

    [Fact]
    public void File_from_before_languages_existed_keeps_its_values()
    {
        Settings? loaded = Settings.FromJson("""{ "sizeDeg": 1.7, "mode": "Head" }""");
        Assert.Equal(1.7f, loaded!.SizeDeg, 3);
        Assert.Equal(DotMode.Head, loaded.Mode);
        Assert.Equal(Texts.SystemLanguage, loaded.Language);
    }

    [Fact]
    public void Unknown_language_or_mode_falls_back_without_losing_the_rest()
    {
        Settings? loaded = Settings.FromJson("""{ "language": "de", "mode": "Sideways", "sizeDeg": 1.7 }""");
        Assert.NotNull(loaded);
        Assert.Equal(1.7f, loaded.SizeDeg, 3);
        Assert.Equal(Texts.SystemLanguage, loaded.Language);
        Assert.Equal(DotMode.Room, loaded.Mode);
    }

    [Fact]
    public void Every_status_has_its_own_text_in_both_languages()
    {
        foreach (Texts texts in new[] { Texts.Ru, Texts.En })
        {
            var seen = Enum.GetValues<VrStatus>().Select(status => texts.Status(status, "x")).ToList();
            Assert.All(seen, text => Assert.False(string.IsNullOrWhiteSpace(text)));
            Assert.Equal(seen.Count, seen.Distinct().Count());
        }
        Assert.Same(Texts.Ru, Texts.For(Language.Ru));
        Assert.Same(Texts.En, Texts.For(Language.En));
    }

    [Fact]
    public void Store_reports_real_changes_only()
    {
        using var store = new SettingsStore(FilePath);
        int raised = 0;
        store.Changed += () => raised++;
        store.Update(s => s with { SizeDeg = s.SizeDeg });
        Assert.Equal(0, raised);
        store.Update(s => s with { SizeDeg = 2f });
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Hotkey_actions_change_settings_within_limits()
    {
        var s = new Settings { CentreDeg = 0f };
        Assert.Equal(0f, s.Apply(HotkeyAction.CentreSmaller).CentreDeg);
        Assert.Equal(5f, s.Apply(HotkeyAction.CentreBigger).CentreDeg);
        Assert.Equal(30f, (s with { CentreDeg = 28.1f }).Apply(HotkeyAction.CentreBigger).CentreDeg);   // snaps to the grid
        Assert.Equal(25f, (s with { CentreDeg = 28.1f }).Apply(HotkeyAction.CentreSmaller).CentreDeg);
        Assert.False(s.Apply(HotkeyAction.ToggleEnabled).Enabled);
        Assert.Equal(DotMode.Head, s.Apply(HotkeyAction.NextMode).Mode);
        Assert.Equal(DotMode.Room, s.Apply(HotkeyAction.NextMode).Apply(HotkeyAction.NextMode).Apply(HotkeyAction.NextMode).Mode);
    }

    [Fact]
    public void Hotkey_fires_once_per_press_and_respects_modifiers()
    {
        var settings = new Settings { Hotkeys = new() { [HotkeyAction.NextMode] = new Hotkey(0x74) } };
        var hotkeys = new Hotkeys();
        var down = new HashSet<int>();
        List<HotkeyAction> Poll() => hotkeys.Poll(settings, down.Contains).ToList();

        Assert.Empty(Poll());
        down.Add(0x74);
        Assert.Equal([HotkeyAction.NextMode], Poll());
        Assert.Empty(Poll());                 // still held: no repeat
        down.Clear();
        Assert.Empty(Poll());
        down.Add(0x11); down.Add(0x74);       // Ctrl+F5 is a different key
        Assert.Empty(Poll());
        down.Remove(0x11);                    // letting go of Ctrl while F5 is still held is not a new press
        Assert.Empty(Poll());
        down.Clear();
        Poll();

        hotkeys.Suspended = true;             // the panel is waiting for a key to assign
        down.Add(0x74);
        Assert.Empty(Poll());
        hotkeys.Suspended = false;            // the key is still held: it must not fire late
        Assert.Empty(Poll());
        down.Clear();
        Poll();

        // Assigning a new key while it is held (that is how assignment works) must not fire it at once.
        down.Add(0x4B);
        settings = settings with { Hotkeys = new() { [HotkeyAction.NextMode] = new Hotkey(0x4B) } };
        Assert.Empty(Poll());
        Assert.Empty(Poll());
        down.Clear();
        Poll();
        down.Add(0x4B);
        Assert.Equal([HotkeyAction.NextMode], Poll());
    }

    [Fact]
    public void Colour_slider_runs_from_white_through_colours_to_black()
    {
        Assert.Equal((1f, 1f, 1f), DotColor.FromPosition(0f));
        Assert.Equal((0f, 0f, 0f), DotColor.FromPosition(1f));
        var last = DotColor.FromPosition(DotColor.BlackZone - 0.001f);
        Assert.True(last.R > 0.5f && last.B > 0.5f);   // magenta right before black
        var (r, g, b) = DotColor.FromPosition(DotColor.WhiteZone + 0.001f);
        Assert.True(r > g && r > b);          // red first
        foreach (float t in new[] { 0f, 0.1f, 0.3f, 0.5f, 0.7f, 0.9f, 1f })
        {
            var c = DotColor.FromPosition(t);
            Assert.InRange(c.R, 0f, 1f);
            Assert.InRange(c.G, 0f, 1f);
            Assert.InRange(c.B, 0f, 1f);
        }
    }
}
