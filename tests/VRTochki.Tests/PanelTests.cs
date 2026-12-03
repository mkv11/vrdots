using System.Drawing;
using L = VRTochki.Panel.Layout;

namespace VRTochki.Tests;

public class PanelTests : IDisposable
{
    // Slider rows, top to bottom.
    private const int Size = 0, Centre = 1, Opacity = 2;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vrtochki-tests-" + Guid.NewGuid().ToString("N"));
    private readonly SettingsStore _store;
    private readonly Panel _panel;

    public PanelTests()
    {
        _store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        _panel = new Panel(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private void Click(Rectangle target)
    {
        int x = target.X + target.Width / 2, y = target.Y + target.Height / 2;
        _panel.PointerMove(x, y);
        _panel.PointerDown(x, y);
        _panel.PointerUp();
    }

    private Hotkey KeyOf(HotkeyAction action) => _store.Current.Hotkeys.GetValueOrDefault(action);

    [Fact]
    public void Start_stop_button_toggles_the_dots()
    {
        Assert.True(_store.Current.Enabled);
        Click(L.StartButton);
        Assert.False(_store.Current.Enabled);
        Click(L.StartButton);
        Assert.True(_store.Current.Enabled);
    }

    [Fact]
    public void Mode_buttons_select_the_mode()
    {
        Click(L.ModeButton(2));
        Assert.Equal(DotMode.CentreDot, _store.Current.Mode);
        Click(L.ModeButton(1));
        Assert.Equal(DotMode.Head, _store.Current.Mode);
        Click(L.ModeButton(0));
        Assert.Equal(DotMode.Room, _store.Current.Mode);
    }

    [Fact]
    public void Dragging_a_slider_changes_its_setting_and_only_that_one()
    {
        Settings before = _store.Current;
        Rectangle track = L.Track(Size);
        _panel.PointerDown(track.X + 20, track.Y + 10);
        _panel.PointerMove(track.Right - 20, track.Y - 300);   // the pointer may wander off the row while dragging
        _panel.PointerUp();
        Assert.True(_store.Current.SizeDeg > before.SizeDeg + 0.5f);
        Assert.Equal((before with { SizeDeg = _store.Current.SizeDeg }).ToJson(), _store.Current.ToJson());
    }

    [Fact]
    public void Step_buttons_move_a_slider_by_one_step()
    {
        float before = _store.Current.CentreDeg;
        Click(L.Minus(Centre));
        Assert.Equal(before - Settings.CentreRange.Step, _store.Current.CentreDeg, 3);
        Click(L.Plus(Centre));
        Assert.Equal(before, _store.Current.CentreDeg, 3);
    }

    [Fact]
    public void Dragging_to_the_ends_gives_the_range_limits()
    {
        Rectangle track = L.Track(Opacity);
        _panel.PointerDown(track.X + 50, track.Y + 10);
        _panel.PointerMove(-500, track.Y);
        Assert.Equal(Settings.OpacityRange.Min, _store.Current.Opacity, 3);
        _panel.PointerMove(5000, track.Y);
        Assert.Equal(Settings.OpacityRange.Max, _store.Current.Opacity, 3);
        _panel.PointerUp();
    }

    [Fact]
    public void Reset_restores_slider_defaults_but_keeps_hotkeys_and_on_off()
    {
        _store.Update(s => s with { SizeDeg = 2.5f, Enabled = false, Hotkeys = new(s.Hotkeys) { [HotkeyAction.NextMode] = new Hotkey(0x7B) } });
        Click(L.ResetButton);
        Assert.Equal(new Settings().SizeDeg, _store.Current.SizeDeg);
        Assert.False(_store.Current.Enabled);   // a reset must not switch the dots back on
        Assert.Equal(new Hotkey(0x7B), KeyOf(HotkeyAction.NextMode));
    }

    [Fact]
    public void Clicking_a_key_box_and_pressing_a_key_assigns_it()
    {
        var waiting = new List<bool>();
        _panel.CapturingChanged += waiting.Add;

        Click(L.KeyMinus(Size));
        Assert.True(_panel.IsCapturing);
        _panel.KeyPressed(0x11, ctrl: true, alt: false, shift: false);   // Ctrl alone: keep waiting
        Assert.True(_panel.IsCapturing);
        _panel.KeyPressed(0x4B, ctrl: true, alt: false, shift: false);   // Ctrl+K

        Assert.False(_panel.IsCapturing);
        Assert.Equal(new Hotkey(0x4B, Ctrl: true), KeyOf(HotkeyAction.SizeSmaller));
        Assert.Equal([true, false], waiting);
    }

    [Fact]
    public void A_key_taken_from_another_action_leaves_that_action_without_a_key()
    {
        Hotkey f5 = KeyOf(HotkeyAction.NextMode);
        Click(L.KeyPlus(Opacity));
        _panel.KeyPressed(f5.Key, false, false, false);
        Assert.Equal(f5, KeyOf(HotkeyAction.OpacityHigher));
        Assert.False(KeyOf(HotkeyAction.NextMode).IsAssigned);
    }

    [Fact]
    public void Escape_cancels_and_Delete_clears()
    {
        Hotkey before = KeyOf(HotkeyAction.ToggleEnabled);
        Click(L.StartKey);
        _panel.KeyPressed(0x1B, false, false, false);
        Assert.False(_panel.IsCapturing);
        Assert.Equal(before, KeyOf(HotkeyAction.ToggleEnabled));

        Click(L.StartKey);
        _panel.KeyPressed(0x2E, false, false, false);
        Assert.False(KeyOf(HotkeyAction.ToggleEnabled).IsAssigned);
    }

    [Fact]
    public void Clicking_elsewhere_cancels_the_assignment_and_ignores_later_keys()
    {
        Hotkey before = KeyOf(HotkeyAction.NextMode);
        Click(L.ModeKey);
        Assert.True(_panel.IsCapturing);
        Click(L.Plus(Size));
        Assert.False(_panel.IsCapturing);
        _panel.KeyPressed(0x4B, false, false, false);
        Assert.Equal(before, KeyOf(HotkeyAction.NextMode));
    }

    [Fact]
    public void Default_keys_button_restores_the_default_table()
    {
        Click(L.KeyMinus(Size));
        _panel.KeyPressed(0x4B, false, false, false);
        Click(L.DefaultKeysButton);
        Assert.Equal(Settings.DefaultHotkeys(), _store.Current.Hotkeys);
    }

    [Fact]
    public void Every_slider_has_a_step_action_on_each_side_that_moves_it_the_right_way()
    {
        foreach (HotkeyAction action in Enum.GetValues<HotkeyAction>())
        {
            if (Settings.AdjustableFor(action) is not { } setting) continue;
            // Start on a grid value away from the ends, so both directions have room.
            Settings middle = setting.Set(new Settings(), setting.Range.Min + 2 * setting.Range.Step);
            float delta = setting.Get(middle.Apply(action)) - setting.Get(middle);
            Assert.Equal(setting.Range.Step, MathF.Abs(delta), 3);
        }
        var s = new Settings();
        Assert.True(s.Apply(HotkeyAction.SizeBigger).SizeDeg > s.SizeDeg);
        Assert.True(s.Apply(HotkeyAction.OffsetLeft).OffsetXDeg < s.OffsetXDeg);
        Assert.True(s.Apply(HotkeyAction.OffsetUp).OffsetYDeg > s.OffsetYDeg);
    }

    [Fact]
    public void Panel_asks_for_a_redraw_when_settings_or_status_change()
    {
        int redraws = 0;
        _panel.Invalidated += () => redraws++;
        _store.Update(s => s with { Opacity = 0.9f });
        Assert.Equal(1, redraws);
        _panel.SetStatus(VrStatus.Shown, null);
        _panel.SetStatus(VrStatus.Shown, null);
        Assert.Equal(2, redraws);
    }

    [Fact]
    public void Language_button_switches_between_Russian_and_English_and_is_saved()
    {
        _store.Update(s => s with { Language = Language.Ru });
        Click(L.LanguageButton);
        Assert.Equal(Language.En, _store.Current.Language);
        Assert.Equal(Language.En, Settings.FromJson(_store.Current.ToJson())!.Language);
        Click(L.LanguageButton);
        Assert.Equal(Language.Ru, _store.Current.Language);
    }

    [Fact]
    public void Reset_keeps_the_language()
    {
        Language other = Texts.SystemLanguage == Language.Ru ? Language.En : Language.Ru;
        _store.Update(s => s with { Language = other });
        Click(L.ResetButton);
        Assert.Equal(other, _store.Current.Language);
    }

    [Fact]
    public void Auto_launch_box_is_inert_without_SteamVR_and_asks_for_the_opposite_state_with_it()
    {
        var requests = new List<bool>();
        _panel.AutoLaunchRequested += requests.Add;

        Click(L.AutoLaunchBox);                 // SteamVR not connected: nothing to change
        Assert.Empty(requests);

        _panel.SetAutoLaunch(false);
        Click(L.AutoLaunchBox);
        Assert.Equal([true], requests);

        _panel.SetAutoLaunch(true);             // SteamVR confirmed it
        Click(L.AutoLaunchBox);
        Assert.Equal([true, false], requests);

        _panel.SetAutoLaunch(null);             // SteamVR went away
        Click(L.AutoLaunchBox);
        Assert.Equal(2, requests.Count);
    }

    [Fact]
    public void Manifest_describes_a_dashboard_overlay_started_with_the_marker_argument()
    {
        using var doc = System.Text.Json.JsonDocument.Parse(AutoLaunch.ManifestJson("VRTochki.exe"));
        var app = doc.RootElement.GetProperty("applications")[0];
        Assert.Equal(AutoLaunch.AppKey, app.GetProperty("app_key").GetString());
        Assert.Equal("binary", app.GetProperty("launch_type").GetString());
        Assert.Equal("VRTochki.exe", app.GetProperty("binary_path_windows").GetString());
        Assert.Equal("--steamvr", app.GetProperty("arguments").GetString());
        Assert.True(app.GetProperty("is_dashboard_overlay").GetBoolean());
        Assert.False(string.IsNullOrEmpty(app.GetProperty("strings").GetProperty("en_us").GetProperty("name").GetString()));
    }

    [Fact]
    public void Links_ask_to_open_the_right_addresses()
    {
        var opened = new List<string>();
        _panel.LinkRequested += opened.Add;
        Click(L.Link(0));
        Click(L.Link(1));
        Click(L.Link(2));
        Assert.Equal(["https://t.me/vilknz", "https://boosty.to/vilknz", "https://ko-fi.com/vilknz"], opened);

        // A press that slides off the link, or is cancelled, opens nothing.
        Rectangle link = L.Link(0);
        _panel.PointerDown(link.X + 5, link.Y + 5);
        _panel.PointerMove(link.X + 5, link.Y - 200);
        _panel.PointerUp();
        _panel.PointerDown(link.X + 5, link.Y + 5);
        _panel.PointerCancel();
        Assert.Equal(3, opened.Count);
    }

    [Fact]
    public void Every_text_exists_in_both_languages()
    {
        foreach (var property in typeof(Texts).GetProperties().Where(p => p.PropertyType == typeof(string) && !p.GetMethod!.IsStatic))
        {
            string ru = (string)property.GetValue(Texts.Ru)!, en = (string)property.GetValue(Texts.En)!;
            Assert.False(string.IsNullOrWhiteSpace(ru), property.Name);
            Assert.False(string.IsNullOrWhiteSpace(en), property.Name);
            Assert.DoesNotContain(en, c => c is >= 'а' and <= 'я' or >= 'А' and <= 'Я');   // no Russian left in English
        }
        Assert.Equal("Бутси", Texts.Ru.BoostyLink);   // the spelling the author asked for
        Assert.Equal("1,5", 1.5f.ToString("0.0", Texts.Ru.Culture));
        Assert.Equal("1.5", 1.5f.ToString("0.0", Texts.En.Culture));
    }

    [Fact]
    public void Bottom_row_items_do_not_overlap_and_stay_inside_the_panel()
    {
        Rectangle[] items = [L.AutoLaunchBox, L.DefaultKeysButton, L.ResetButton, L.Link(0), L.Link(1), L.Link(2), L.Row(7)];
        for (int i = 0; i < items.Length; i++)
        {
            Assert.True(items[i].Left >= 0 && items[i].Right <= Panel.Width && items[i].Bottom <= Panel.Height);
            for (int j = i + 1; j < items.Length; j++) Assert.False(items[i].IntersectsWith(items[j]), $"{i} overlaps {j}");
        }
        Assert.False(L.Status.IntersectsWith(L.LanguageButton));
    }

    /// <summary>Not an assertion of looks: it writes the pictures (both languages) so a person can check them.</summary>
    [Fact]
    public void Panel_renders_to_a_picture()
    {
        _panel.SetStatus(VrStatus.Shown, null);
        _panel.SetAutoLaunch(true);
        _store.Update(s => s with { ColorPosition = 0.55f, Hotkeys = new(s.Hotkeys) { [HotkeyAction.CountMore] = new Hotkey(0x74, Ctrl: true, Shift: true) } });
        Rectangle plus = L.Plus(Size);
        _panel.PointerMove(plus.X + 5, plus.Y + 5);
        string output = Environment.GetEnvironmentVariable("VRTOCHKI_PANEL_PNG") ?? Path.Combine(_dir, "panel.png");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        foreach (Language language in Enum.GetValues<Language>())
        {
            _store.Update(s => s with { Language = language });
            using var bitmap = new Bitmap(Panel.Width, Panel.Height);
            using (Graphics g = Graphics.FromImage(bitmap)) _panel.Render(g);
            bitmap.Save(language == Language.Ru ? output : Path.ChangeExtension(output, null) + "-en.png");
            Assert.NotEqual(bitmap.GetPixel(L.StartButton.X + 20, L.StartButton.Y + 10).ToArgb(), bitmap.GetPixel(5, 5).ToArgb());
        }
    }
}
