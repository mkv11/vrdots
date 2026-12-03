using System.Drawing;
using L = VRTochki.Panel.Layout;

namespace VRTochki.Tests;

public class PanelPictureTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vrtochki-tests-" + Guid.NewGuid().ToString("N"));
    private readonly SettingsStore _store;
    private readonly Panel _panel;
    private readonly PanelPicture _picture;
    private readonly byte[] _pixels = new byte[Panel.Width * Panel.Height * 4];

    public PanelPictureTests()
    {
        _store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        _panel = new Panel(_store);
        _picture = new PanelPicture(_panel);
    }

    public void Dispose()
    {
        _picture.Dispose();
        _store.Dispose();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private (byte R, byte G, byte B, byte A) PixelAt(int x, int y)
    {
        int i = (y * Panel.Width + x) * 4;
        return (_pixels[i], _pixels[i + 1], _pixels[i + 2], _pixels[i + 3]);
    }

    [Fact]
    public void Redraws_only_when_the_panel_changed()
    {
        Assert.True(_picture.Refresh());
        Assert.False(_picture.Refresh());
        _store.Update(s => s with { Opacity = 0.9f });
        Assert.True(_picture.Refresh());
        Assert.False(_picture.Refresh());
    }

    [Fact]
    public void Pixels_are_published_only_while_the_dashboard_wants_them()
    {
        int seen = 0;
        _picture.Refresh();
        Assert.False(_picture.TryCopyNewer(ref seen, _pixels));   // nobody asked yet

        _picture.PixelsWanted = true;                              // the dashboard opened
        Assert.True(_picture.Refresh());                           // ...which forces a fresh picture
        Assert.True(_picture.TryCopyNewer(ref seen, _pixels));
        Assert.False(_picture.TryCopyNewer(ref seen, _pixels));    // same picture: nothing to upload

        _store.Update(s => s with { Opacity = 0.9f });
        _picture.Refresh();
        Assert.True(_picture.TryCopyNewer(ref seen, _pixels));
    }

    [Fact]
    public void Pixels_are_in_red_green_blue_order_and_opaque()
    {
        _store.Update(s => s with { Enabled = true });
        _picture.PixelsWanted = true;
        _picture.Refresh();
        int seen = 0;
        _picture.TryCopyNewer(ref seen, _pixels);

        Assert.Equal((24, 26, 32, 255), PixelAt(4, 4));                                    // panel background
        for (int i = 3; i < _pixels.Length; i += 4) Assert.Equal(255, _pixels[i]);         // opaque everywhere, smoothed edges included
        Assert.Equal((70, 140, 235, 255), PixelAt(L.StartButton.X + 14, L.StartButton.Y + 30));   // blue button, not orange
    }

    [Theory]
    [InlineData(0f, 0f, 0, Panel.Height - 1)]                       // SteamVR's origin is the bottom left corner
    [InlineData(0f, Panel.Height - 1f, 0, 0)]
    [InlineData(600f, 440f, 600, Panel.Height - 1 - 440)]
    [InlineData(-50f, 5000f, 0, 0)]                                 // out-of-range values are clamped
    [InlineData(5000f, -50f, Panel.Width - 1, Panel.Height - 1)]
    public void Laser_position_is_flipped_into_panel_coordinates(float x, float y, int panelX, int panelY) =>
        Assert.Equal(new Point(panelX, panelY), DashboardPanel.ToPanel(x, y));
}
