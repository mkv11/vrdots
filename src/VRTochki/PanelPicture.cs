using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace VRTochki;

/// <summary>
/// The current picture of the panel. The window thread redraws it when the panel changed; the desktop
/// window shows the bitmap, and the VR thread fetches the same picture as raw pixels for the dashboard.
/// </summary>
public sealed class PanelPicture : IDisposable
{
    private readonly Panel _panel;
    private readonly object _gate = new();
    private readonly byte[] _pixels = new byte[Panel.Width * Panel.Height * 4];   // RGBA, as SteamVR wants
    private int _version;
    private volatile bool _stale = true;
    private volatile bool _pixelsWanted;

    /// <summary>For drawing in the desktop window. Window thread only.</summary>
    public Bitmap Bitmap { get; } = new(Panel.Width, Panel.Height, PixelFormat.Format32bppArgb);

    public PanelPicture(Panel panel)
    {
        _panel = panel;
        _panel.Invalidated += () => _stale = true;   // may arrive from the VR thread (hotkeys)
    }

    /// <summary>
    /// Set by the VR thread while the dashboard panel is on show. Converting 4 MB of pixels on every
    /// redraw is wasted work when nobody looks at them.
    /// </summary>
    public bool PixelsWanted
    {
        get => _pixelsWanted;
        set
        {
            bool opened = value && !_pixelsWanted;
            // Order matters: the window thread may redraw between these two lines, and it must then
            // already know that the pixels are wanted.
            _pixelsWanted = value;
            if (opened) _stale = true;   // the dashboard just opened: it needs a fresh picture
        }
    }

    /// <summary>Redraws if the panel changed. Window thread only. Returns true when the bitmap is new.</summary>
    public bool Refresh()
    {
        if (!_stale) return false;
        _stale = false;
        using (Graphics g = Graphics.FromImage(Bitmap)) _panel.Render(g);
        if (_pixelsWanted) PublishPixels();
        return true;
    }

    /// <summary>For the VR thread: copies the pixels into <paramref name="target"/> if they are newer than <paramref name="seen"/>.</summary>
    public bool TryCopyNewer(ref int seen, byte[] target)
    {
        // Never wait here: the window thread holds the lock for a few milliseconds while it converts
        // a new picture, and the VR thread must not miss a frame of dots over it. Next tick will do.
        if (!Monitor.TryEnter(_gate)) return false;
        try
        {
            if (_version == seen) return false;
            Buffer.BlockCopy(_pixels, 0, target, 0, _pixels.Length);
            seen = _version;
            return true;
        }
        finally
        {
            Monitor.Exit(_gate);
        }
    }

    public void Dispose() => Bitmap.Dispose();

    private void PublishPixels()
    {
        BitmapData data = Bitmap.LockBits(new Rectangle(0, 0, Panel.Width, Panel.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            lock (_gate)
            {
                for (int y = 0; y < Panel.Height; y++)
                    Marshal.Copy(data.Scan0 + y * data.Stride, _pixels, y * Panel.Width * 4, Panel.Width * 4);
                // GDI+ keeps pixels as blue, green, red, alpha; SteamVR reads red, green, blue, alpha.
                for (int i = 0; i < _pixels.Length; i += 4)
                    (_pixels[i], _pixels[i + 2]) = (_pixels[i + 2], _pixels[i]);
                _version++;
            }
        }
        finally
        {
            Bitmap.UnlockBits(data);
        }
    }
}
