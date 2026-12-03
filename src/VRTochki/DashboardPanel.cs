using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Valve.VR;

namespace VRTochki;

/// <summary>
/// The panel as a tab in the SteamVR dashboard: shows the panel picture and turns the controller's
/// laser into pointer input. Lives on the VR thread; everything it tells the panel is posted to the
/// window thread, where the panel's logic runs.
/// </summary>
public sealed class DashboardPanel : IDisposable
{
    private const string OverlayKey = "vrtochki.dashboard";
    private const float WidthMeters = 2.5f;
    private const int IconSize = 128;
    private const double MinUploadSeconds = 1.0 / 15;   // a 4 MB upload is not free; 15 a second is smooth enough for a slider
    private const double RetryAfterFailureSeconds = 1.0;

    private readonly CVROverlay _overlay;
    private readonly Panel _panel;
    private readonly PanelPicture _picture;
    private readonly Action<Action> _post;
    private readonly byte[] _pixels = new byte[Panel.Width * Panel.Height * 4];
    private readonly uint _eventSize = (uint)Marshal.SizeOf<VREvent_t>();
    private GpuTexture? _texture;   // null: fall back to sending whole images, which works but blinks
    private ulong _main, _thumbnail;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private int _seenVersion;
    private double _nextUpload;

    /// <summary>False when SteamVR refused to create the tab; the dots still work without it.</summary>
    public bool IsAvailable => _main != 0;

    /// <param name="gpu">Null when Direct3D is unavailable: the panel then works, but blinks when it changes.</param>
    public DashboardPanel(CVROverlay overlay, Panel panel, PanelPicture picture, Action<Action> post, Gpu? gpu)
    {
        (_overlay, _panel, _picture, _post) = (overlay, panel, picture, post);
        if (_overlay.CreateDashboardOverlay(OverlayKey, "VR Tochki", ref _main, ref _thumbnail) != EVROverlayError.None)
        {
            _main = _thumbnail = 0;
            return;
        }
        _overlay.SetOverlayWidthInMeters(_main, WidthMeters);
        _overlay.SetOverlayInputMethod(_main, VROverlayInputMethod.Mouse);
        // Ask for laser positions in panel pixels.
        var scale = new HmdVector2_t { v0 = Panel.Width, v1 = Panel.Height };
        _overlay.SetOverlayMouseScale(_main, ref scale);
        Upload(_thumbnail, IconRgba(), IconSize, IconSize);
        if (gpu is not null) _texture = new GpuTexture(gpu, Panel.Width, Panel.Height);
    }

    /// <summary>One tick: read the laser, and send the picture if the tab is open and the picture changed.</summary>
    public void Update()
    {
        if (!IsAvailable) return;
        PumpEvents();

        // The thumbnail is on show whenever the dashboard is open, so the picture is ready before the
        // user switches to our tab instead of appearing a moment late.
        bool dashboardOpen = _overlay.IsOverlayVisible(_main) || _overlay.IsOverlayVisible(_thumbnail);
        _picture.PixelsWanted = dashboardOpen;
        double now = _clock.Elapsed.TotalSeconds;
        if (!dashboardOpen || now < _nextUpload || !_picture.TryCopyNewer(ref _seenVersion, _pixels)) return;

        if (ShowPicture())
        {
            _nextUpload = now + MinUploadSeconds;
        }
        else
        {
            // Forget that this picture was taken, so the same one is sent again after a pause.
            _seenVersion = -1;
            _nextUpload = now + RetryAfterFailureSeconds;
        }
    }

    public void Dispose()
    {
        if (!IsAvailable) return;
        _picture.PixelsWanted = false;
        _post(() =>
        {
            _panel.PointerCancel();
            _panel.PointerLeave();
        });
        _overlay.DestroyOverlay(_main);   // also removes the thumbnail
        _main = _thumbnail = 0;
        _texture?.Dispose();
        _texture = null;
    }

    /// <summary>SteamVR counts laser positions from the bottom left; the panel counts from the top left.</summary>
    internal static Point ToPanel(float x, float y) => new(
        Math.Clamp((int)x, 0, Panel.Width - 1),
        Math.Clamp(Panel.Height - 1 - (int)y, 0, Panel.Height - 1));

    private void PumpEvents()
    {
        var e = new VREvent_t();
        Point? moved = null;   // only the last position of a burst matters
        while (_overlay.PollNextOverlayEvent(_main, ref e, _eventSize))
        {
            switch ((EVREventType)e.eventType)
            {
                case EVREventType.VREvent_MouseMove:
                    moved = ToPanel(e.data.mouse.x, e.data.mouse.y);
                    break;
                case EVREventType.VREvent_MouseButtonDown when e.data.mouse.button == (uint)EVRMouseButton.Left:
                    Point down = ToPanel(e.data.mouse.x, e.data.mouse.y);
                    moved = null;
                    _post(() =>
                    {
                        _panel.PointerMove(down.X, down.Y);
                        _panel.PointerDown(down.X, down.Y);
                        // A hotkey cannot be typed in the headset, so the key boxes do nothing from here.
                        _panel.CancelCapture();
                    });
                    break;
                case EVREventType.VREvent_MouseButtonUp when e.data.mouse.button == (uint)EVRMouseButton.Left:
                    Point up = ToPanel(e.data.mouse.x, e.data.mouse.y);
                    moved = null;
                    _post(() =>
                    {
                        _panel.PointerMove(up.X, up.Y);
                        _panel.PointerUp();
                    });
                    break;
                case EVREventType.VREvent_FocusLeave:
                case EVREventType.VREvent_OverlayHidden:
                    moved = null;
                    _post(() =>
                    {
                        _panel.PointerCancel();   // a slider must not stay grabbed after the laser has left
                        _panel.PointerLeave();
                    });
                    break;
            }
        }
        if (moved is { } last) _post(() => _panel.PointerMove(last.X, last.Y));
    }

    /// <summary>Puts <c>_pixels</c> on the tab: through the in-place texture if possible, otherwise as a whole image.</summary>
    private bool ShowPicture()
    {
        if (_texture is not null)
        {
            try
            {
                _texture.Update(_pixels);
                var texture = new Texture_t { handle = _texture.Handle, eType = ETextureType.DirectX, eColorSpace = EColorSpace.Auto };
                if (_overlay.SetOverlayTexture(_main, ref texture) == EVROverlayError.None) return true;
            }
            catch (Exception)
            {
                // A lost graphics device ends up here; drop the texture and use the other path.
            }
            _texture.Dispose();
            _texture = null;
        }
        return Upload(_main, _pixels, Panel.Width, Panel.Height);
    }

    private bool Upload(ulong handle, byte[] rgba, int width, int height)
    {
        GCHandle pin = GCHandle.Alloc(rgba, GCHandleType.Pinned);
        try
        {
            return _overlay.SetOverlayRaw(handle, pin.AddrOfPinnedObject(), (uint)width, (uint)height, 4) == EVROverlayError.None;
        }
        finally
        {
            pin.Free();
        }
    }

    /// <summary>The tab's icon: a few dots around a clear centre.</summary>
    private static byte[] IconRgba()
    {
        using var bitmap = new Bitmap(IconSize, IconSize, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(24, 26, 32));
            using var dot = new SolidBrush(Color.FromArgb(235, 238, 245));
            for (int i = 0; i < 8; i++)
            {
                double angle = i * Math.PI / 4;
                float x = IconSize / 2f + (float)Math.Cos(angle) * 40f, y = IconSize / 2f + (float)Math.Sin(angle) * 40f;
                g.FillEllipse(dot, x - 9, y - 9, 18, 18);
            }
        }
        var rgba = new byte[IconSize * IconSize * 4];
        BitmapData data = bitmap.LockBits(new Rectangle(0, 0, IconSize, IconSize), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < IconSize; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, rgba, y * IconSize * 4, IconSize * 4);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        for (int i = 0; i < rgba.Length; i += 4) (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
        return rgba;
    }
}
