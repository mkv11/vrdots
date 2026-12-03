using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace VRTochki;

/// <summary>
/// The settings panel. It draws itself into any Graphics and takes pointer input in its own pixel
/// coordinates, so the desktop window and the SteamVR dashboard can show exactly the same thing.
/// All members must be called from one thread (the window thread).
/// </summary>
public sealed class Panel
{
    public const int Width = 1200;
    public const int Height = 940;

    /// <summary>Where everything sits. Drawing, hit-testing and the tests all read the same numbers.</summary>
    internal static class Layout
    {
        private const int Margin = 28, Gap = 12, StartWidth = 180;
        private const int ModeWidth = (Width - 2 * Margin - StartWidth - 3 * Gap) / 3;
        private const int FirstRow = 244, RowStep = 68, BoxSize = 56, KeyWidth = 140, LabelWidth = 230, ValueWidth = 90;
        private const int BottomY = Height - Margin - 52;

        public static readonly Rectangle Title = new(Margin, 26, 300, 44);
        public static readonly Rectangle LanguageButton = new(Width - Margin - 116, 26, 116, 44);
        public static readonly Rectangle Status = Rectangle.FromLTRB(340, 26, LanguageButton.X - 16, 70);
        public static readonly Rectangle StartButton = new(Margin, 92, StartWidth, 64);
        public static readonly Rectangle StartKey = new(Margin, 162, StartWidth, 40);
        public static readonly Rectangle ModeKey = new(Margin + StartWidth + Gap, 162, 3 * ModeWidth + 2 * Gap, 40);
        public static readonly Rectangle AutoLaunchBox = new(Margin, BottomY - 60, 640, 48);
        public static readonly Rectangle DefaultKeysButton = new(Margin, BottomY, 276, 52);
        public static readonly Rectangle ResetButton = new(DefaultKeysButton.Right + Gap, BottomY, 240, 52);
        // Links sit at the bottom right: Telegram, Boosty, Ko-fi.
        private static readonly int[] LinkWidths = [224, 130, 130];
        public static Rectangle Link(int index)
        {
            int x = Width - Margin;
            for (int i = LinkWidths.Length - 1; i >= index; i--) x -= LinkWidths[i] + (i < LinkWidths.Length - 1 ? 8 : 0);
            return new Rectangle(x, BottomY, LinkWidths[index], 52);
        }
        public const int KeyHeaderY = 212;

        public static Rectangle ModeButton(int index) => new(Margin + StartWidth + Gap + index * (ModeWidth + Gap), 92, ModeWidth, 64);

        private static int Top(int row) => FirstRow + row * RowStep;
        public static Rectangle Row(int row) => new(Margin, Top(row), Width - 2 * Margin, BoxSize + 4);
        public static Rectangle Label(int row) => new(Margin, Top(row), LabelWidth, BoxSize + 4);
        public static Rectangle KeyMinus(int row) => new(Margin + LabelWidth, Top(row) + 2, KeyWidth, BoxSize);
        public static Rectangle Minus(int row) => new(KeyMinus(row).Right + 8, Top(row) + 2, BoxSize, BoxSize);
        public static Rectangle KeyPlus(int row) => new(Width - Margin - ValueWidth - KeyWidth, Top(row) + 2, KeyWidth, BoxSize);
        public static Rectangle Plus(int row) => new(KeyPlus(row).X - 8 - BoxSize, Top(row) + 2, BoxSize, BoxSize);
        public static Rectangle Track(int row) => Rectangle.FromLTRB(Minus(row).Right + 22, Top(row), Plus(row).X - 22, Top(row) + BoxSize + 4);
        public static Rectangle Value(int row) => new(Width - Margin - ValueWidth, Top(row), ValueWidth, BoxSize + 4);
    }

    private static readonly Color Background = Color.FromArgb(24, 26, 32);
    private static readonly Color Surface = Color.FromArgb(44, 48, 58);
    private static readonly Color SurfaceHover = Color.FromArgb(62, 68, 82);
    private static readonly Color Accent = Color.FromArgb(70, 140, 235);
    private static readonly Color TextColor = Color.FromArgb(235, 238, 245);
    private static readonly Color Muted = Color.FromArgb(150, 156, 170);

    private readonly SettingsStore _store;
    private readonly List<Widget> _widgets = [];
    private readonly Font _small = new("Segoe UI", 17f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font _font = new("Segoe UI", 20f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font _bold = new("Segoe UI", 22f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _title = new("Segoe UI", 30f, FontStyle.Bold, GraphicsUnit.Pixel);
    private Widget? _hover, _pressed;
    private Point _pointer;   // last known pointer position, for deciding where a press was released
    private HotkeyAction? _capturing;   // the action waiting for its new key, if any
    private bool? _autoLaunch;   // null: SteamVR is not connected, so this can be neither known nor changed
    private bool _autoLaunchFailed;
    private VrStatus _status;
    private string? _statusDetail;

    /// <summary>Raised whenever the picture is out of date.</summary>
    public event Action? Invalidated;

    /// <summary>Raised when the user ticks or unticks starting together with SteamVR.</summary>
    public event Action<bool>? AutoLaunchRequested;

    /// <summary>Raised when the user presses a link; the argument is the address to open.</summary>
    public event Action<string>? LinkRequested;

    /// <summary>Raised when the panel starts or stops waiting for a key to assign.</summary>
    public event Action<bool>? CapturingChanged;

    public bool IsCapturing => _capturing is not null;

    public Panel(SettingsStore store)
    {
        _store = store;
        _store.Changed += () => Invalidated?.Invoke();
        Build();
    }

    public void SetStatus(VrStatus status, string? detail)
    {
        if (_status == status && _statusDetail == detail) return;
        (_status, _statusDetail) = (status, detail);
        Invalidated?.Invoke();
    }

    /// <summary>What SteamVR says about starting the program by itself; null when it is not connected.</summary>
    public void SetAutoLaunch(bool? state, bool failed = false)
    {
        if (_autoLaunch == state && _autoLaunchFailed == failed) return;
        (_autoLaunch, _autoLaunchFailed) = (state, failed);
        Invalidated?.Invoke();
    }

    private Settings S => _store.Current;
    private Texts T => Texts.For(S.Language);

    /// <summary>Formats a number the way the chosen language writes it (1,5 or 1.5).</summary>
    private string F(FormattableString text) => text.ToString(T.Culture);


    private void Build()
    {
        _widgets.Add(new LanguageButton(Layout.LanguageButton));
        _widgets.Add(new Button(Layout.StartButton, () => S.Enabled ? T.Stop : T.Start, () => S.Enabled,
            () => _store.Update(s => s.Apply(HotkeyAction.ToggleEnabled)), _bold));
        _widgets.Add(new KeyBox(Layout.StartKey, HotkeyAction.ToggleEnabled, () => ""));

        (Func<string> Text, DotMode Mode)[] modes =
            [(() => T.ModeRoom, DotMode.Room), (() => T.ModeHead, DotMode.Head), (() => T.ModeSingleDot, DotMode.CentreDot)];
        for (int i = 0; i < modes.Length; i++)
        {
            (Func<string> text, DotMode mode) = modes[i];
            _widgets.Add(new Button(Layout.ModeButton(i), text, () => S.Mode == mode,
                () => _store.Update(s => s with { Mode = mode }), _font));
        }
        _widgets.Add(new KeyBox(Layout.ModeKey, HotkeyAction.NextMode, () => T.NextModeKey));

        int row = 0;
        AddSlider(row++, () => T.DotSize, HotkeyAction.SizeSmaller, HotkeyAction.SizeBigger, v => F($"{v:0.0}°"));
        AddSlider(row++, () => T.ClearRadius, HotkeyAction.CentreSmaller, HotkeyAction.CentreBigger, v => v <= 0 ? T.NoClearZone : F($"{v:0}°"));
        AddSlider(row++, () => T.Brightness, HotkeyAction.OpacityLower, HotkeyAction.OpacityHigher, v => F($"{v * 100:0}%"));
        AddSlider(row++, () => T.DotColor, HotkeyAction.ColorPrevious, HotkeyAction.ColorNext, _ => "", rainbow: true);
        AddSlider(row++, () => T.DotCount, HotkeyAction.CountLess, HotkeyAction.CountMore, v => F($"{v:0}"));
        AddSlider(row++, () => T.ClearDelay, HotkeyAction.LagShorter, HotkeyAction.LagLonger, v => F($"{v:0.0}{T.SecondsSuffix}"));
        AddSlider(row++, () => T.ClearShiftX, HotkeyAction.OffsetLeft, HotkeyAction.OffsetRight, v => F($"{v:+0;-0;0}°"));
        AddSlider(row, () => T.ClearShiftY, HotkeyAction.OffsetDown, HotkeyAction.OffsetUp, v => F($"{v:+0;-0;0}°"));

        _widgets.Add(new AutoLaunchBox(Layout.AutoLaunchBox));
        _widgets.Add(new Button(Layout.DefaultKeysButton, () => T.DefaultHotkeys, () => false,
            () => _store.Update(s => s with { Hotkeys = Settings.DefaultHotkeys() }), _font));
        // Reset what the sliders show; keep what they do not (language, on/off, hotkeys, file-only distances).
        _widgets.Add(new Button(Layout.ResetButton, () => T.ResetSliders, () => false,
            () => _store.Update(s => new Settings { Language = s.Language, Enabled = s.Enabled, Hotkeys = s.Hotkeys, NearMeters = s.NearMeters, FarMeters = s.FarMeters }), _font));

        _widgets.Add(new Link(Layout.Link(0), LinkIcon.Telegram, () => T.TelegramLink, "https://t.me/vilknz"));
        _widgets.Add(new Link(Layout.Link(1), LinkIcon.Boosty, () => T.BoostyLink, "https://boosty.to/vilknz"));
        _widgets.Add(new Link(Layout.Link(2), LinkIcon.Kofi, () => T.KofiLink, "https://ko-fi.com/vilknz"));
    }

    private void AddSlider(int row, Func<string> label, HotkeyAction minus, HotkeyAction plus, Func<float, string> format, bool rainbow = false)
    {
        Adjustable setting = Settings.AdjustableFor(minus)!;
        // The key boxes come first so that they, not the row behind them, receive the pointer.
        _widgets.Add(new KeyBox(Layout.KeyMinus(row), minus, () => ""));
        _widgets.Add(new KeyBox(Layout.KeyPlus(row), plus, () => ""));
        _widgets.Add(new Slider(row, label, setting.Range, () => setting.Get(S), v => _store.Update(s => setting.Set(s, v)),
            () => _store.Update(s => s.Apply(minus)), () => _store.Update(s => s.Apply(plus)), format, rainbow));
    }

    /// <summary>Stops waiting for a key, e.g. when the window loses focus and could never receive it.</summary>
    public void CancelCapture() => SetCapturing(null);

    private void SetCapturing(HotkeyAction? action)
    {
        if (_capturing == action) return;
        bool was = IsCapturing;
        _capturing = action;
        if (was != IsCapturing) CapturingChanged?.Invoke(IsCapturing);
        Invalidated?.Invoke();
    }

    // ---- input ----

    /// <summary>
    /// A key went down while the panel was waiting for one. Esc cancels, Delete or Backspace clears
    /// the hotkey, anything else is assigned. A key already used by another action moves to this one.
    /// </summary>
    public void KeyPressed(int key, bool ctrl, bool alt, bool shift)
    {
        if (_capturing is not { } action) return;
        const int Esc = 0x1B, Delete = 0x2E, Backspace = 0x08;
        // Modifiers and Windows keys only make sense together with another key; wait for that one.
        if (key is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5) or <= 0 or >= 256) return;

        if (key != Esc)
        {
            Hotkey chosen = key is Delete or Backspace ? default : new Hotkey(key, ctrl, alt, shift);
            _store.Update(s =>
            {
                var table = new Dictionary<HotkeyAction, Hotkey>(s.Hotkeys);
                if (chosen.IsAssigned)
                    foreach (HotkeyAction other in table.Keys.ToList())
                        if (table[other] == chosen) table[other] = default;
                table[action] = chosen;
                return s with { Hotkeys = table };
            });
        }
        SetCapturing(null);
    }

    public void PointerMove(int x, int y)
    {
        _pointer = new Point(x, y);
        if (_pressed is not null)
        {
            _pressed.Drag(x, y);
            return;
        }
        Widget? hit = _widgets.Find(w => w.Bounds.Contains(x, y));
        bool partChanged = hit?.Hover(x, y) ?? false;
        if (hit == _hover && !partChanged) return;
        _hover = hit;
        Invalidated?.Invoke();
    }

    public void PointerDown(int x, int y)
    {
        _pointer = new Point(x, y);
        _pressed = _widgets.Find(w => w.Bounds.Contains(x, y));
        _hover = _pressed;
        // A click anywhere except on a key box cancels the key assignment.
        if (_pressed is not KeyBox) SetCapturing(null);
        _pressed?.Down(x, y, this);
        Invalidated?.Invoke();
    }

    /// <summary>The button or trigger was released: completes a click on widgets that act on release.</summary>
    public void PointerUp()
    {
        Widget? released = _pressed;
        PointerCancel();
        if (released is not null && released.Bounds.Contains(_pointer)) released.Click(this);
    }

    /// <summary>The press ended without a proper release (focus lost, laser left the panel): nothing is clicked.</summary>
    public void PointerCancel()
    {
        if (_pressed is null) return;
        _pressed = null;
        Invalidated?.Invoke();
    }

    public void PointerLeave()
    {
        if (_pressed is not null || _hover is null) return;
        _hover = null;
        Invalidated?.Invoke();
    }

    // ---- drawing ----

    public void Render(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Background);

        using var text = new SolidBrush(TextColor);
        using var muted = new SolidBrush(Muted);
        using var accent = new SolidBrush(Accent);
        using var left = new StringFormat { LineAlignment = StringAlignment.Center };
        using var right = new StringFormat
        {
            Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter,
        };
        using var centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        g.DrawString(T.Title, _title, text, Layout.Title, left);
        if (IsCapturing)
            g.DrawString(T.CaptureHint, _font, accent, Layout.Status, right);
        else
            g.DrawString(T.Status(_status, _statusDetail), _font, muted, Layout.Status, right);

        foreach (Rectangle column in new[] { Layout.KeyMinus(0), Layout.KeyPlus(0) })
            g.DrawString(T.HotkeysHeader, _small, muted,
                new RectangleF(column.X - 20, Layout.KeyHeaderY, column.Width + 40, 26), centre);

        foreach (Widget w in _widgets)
            w.Draw(g, this, w == _hover, w == _pressed);
    }

    private static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        int d = Math.Max(2, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void FillBox(Graphics g, Rectangle r, Color color, string? caption = null, Font? font = null, Color? captionColor = null)
    {
        using GraphicsPath path = Rounded(r, 10);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
        if (caption is null || font is null) return;
        using var text = new SolidBrush(captionColor ?? TextColor);
        using var centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        // Long key names such as Ctrl+Alt+Shift+PageDown are shrunk to fit rather than cut off.
        float needed = g.MeasureString(caption, font).Width, room = r.Width - 12;
        if (needed <= room)
        {
            g.DrawString(caption, font, text, r, centre);
            return;
        }
        using var smaller = new Font(font.FontFamily, font.Size * room / needed, font.Style, GraphicsUnit.Pixel);
        g.DrawString(caption, smaller, text, r, centre);
    }

    // ---- widgets ----

    private abstract class Widget(Rectangle bounds)
    {
        public Rectangle Bounds { get; } = bounds;
        public abstract void Draw(Graphics g, Panel p, bool hover, bool pressed);
        public abstract void Down(int x, int y, Panel p);
        public virtual void Drag(int x, int y) { }

        /// <summary>Pressed and released on the same widget.</summary>
        public virtual void Click(Panel p) { }

        /// <summary>Returns true when the highlighted part of the widget changed.</summary>
        public virtual bool Hover(int x, int y) => false;
    }

    private sealed class Button(Rectangle bounds, Func<string> text, Func<bool> selected, Action click, Font font) : Widget(bounds)
    {
        public override void Draw(Graphics g, Panel p, bool hover, bool pressed) =>
            FillBox(g, Bounds, selected() ? Accent : hover ? SurfaceHover : Surface, text(), font);

        public override void Down(int x, int y, Panel p) => click();
    }

    /// <summary>Shows the current language with its flag; pressing it switches to the other language.</summary>
    private sealed class LanguageButton(Rectangle bounds) : Widget(bounds)
    {
        public override void Draw(Graphics g, Panel p, bool hover, bool pressed)
        {
            FillBox(g, Bounds, hover ? SurfaceHover : Surface);
            var flag = new Rectangle(Bounds.X + 12, Bounds.Y + 10, 36, 24);
            if (p.S.Language == Language.Ru) DrawRussianFlag(g, flag);
            else DrawBritishFlag(g, flag);
            using var text = new SolidBrush(TextColor);
            using var middle = new StringFormat { LineAlignment = StringAlignment.Center };
            g.DrawString(p.T.LanguageCode, p._bold, text, new RectangleF(flag.Right + 10, Bounds.Y, Bounds.Right - flag.Right - 10, Bounds.Height), middle);
        }

        public override void Down(int x, int y, Panel p) =>
            p._store.Update(s => s with { Language = s.Language == Language.Ru ? Language.En : Language.Ru });

        private static void DrawRussianFlag(Graphics g, Rectangle r)
        {
            Color[] stripes = [Color.White, Color.FromArgb(0, 57, 166), Color.FromArgb(213, 43, 30)];
            for (int i = 0; i < 3; i++)
            {
                using var brush = new SolidBrush(stripes[i]);
                g.FillRectangle(brush, r.X, r.Y + i * r.Height / 3, r.Width, r.Height / 3);
            }
        }

        private static void DrawBritishFlag(Graphics g, Rectangle r)
        {
            GraphicsState saved = g.Save();
            g.SetClip(r, CombineMode.Intersect);
            using var blue = new SolidBrush(Color.FromArgb(1, 33, 105));
            using var white = new Pen(Color.White, 5f);
            using var redThin = new Pen(Color.FromArgb(200, 16, 46), 2f);
            using var whiteWide = new Pen(Color.White, 8f);
            using var red = new Pen(Color.FromArgb(200, 16, 46), 4f);
            g.FillRectangle(blue, r);
            g.DrawLine(white, r.Left, r.Top, r.Right, r.Bottom);
            g.DrawLine(white, r.Left, r.Bottom, r.Right, r.Top);
            g.DrawLine(redThin, r.Left, r.Top, r.Right, r.Bottom);
            g.DrawLine(redThin, r.Left, r.Bottom, r.Right, r.Top);
            int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            g.DrawLine(whiteWide, cx, r.Top, cx, r.Bottom);
            g.DrawLine(whiteWide, r.Left, cy, r.Right, cy);
            g.DrawLine(red, cx, r.Top, cx, r.Bottom);
            g.DrawLine(red, r.Left, cy, r.Right, cy);
            g.Restore(saved);
        }
    }

    /// <summary>A tick box for starting with SteamVR. It shows what SteamVR reports, not what was last clicked.</summary>
    private sealed class AutoLaunchBox(Rectangle bounds) : Widget(bounds)
    {
        public override void Draw(Graphics g, Panel p, bool hover, bool pressed)
        {
            bool available = p._autoLaunch is not null;
            var box = new Rectangle(Bounds.X, Bounds.Y + Bounds.Height / 2 - 16, 32, 32);
            FillBox(g, box, p._autoLaunch == true ? Accent : hover && available ? SurfaceHover : Surface);
            if (p._autoLaunch == true)
            {
                using var tick = new Pen(Color.White, 4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(tick, [new Point(box.X + 7, box.Y + 17), new Point(box.X + 13, box.Y + 23), new Point(box.X + 25, box.Y + 9)]);
            }
            using var text = new SolidBrush(available ? TextColor : Muted);
            using var middle = new StringFormat { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
            string label = p.T.AutoLaunch + (!available ? p.T.AutoLaunchNeedsSteamVr : p._autoLaunchFailed ? p.T.AutoLaunchFailed : "");
            g.DrawString(label, p._font, text, new RectangleF(box.Right + 12, Bounds.Y, Bounds.Right - box.Right - 12, Bounds.Height), middle);
        }

        public override void Down(int x, int y, Panel p) { }

        // On release, like the links: it changes SteamVR's configuration, so a stray laser press must not do it.
        public override void Click(Panel p)
        {
            if (p._autoLaunch is { } current) p.AutoLaunchRequested?.Invoke(!current);
        }
    }

    private enum LinkIcon { Telegram, Boosty, Kofi }

    /// <summary>A small drawn icon with underlined text; pressing it asks the window to open the address.</summary>
    private sealed class Link(Rectangle bounds, LinkIcon icon, Func<string> text, string url) : Widget(bounds)
    {
        public override void Draw(Graphics g, Panel p, bool hover, bool pressed)
        {
            if (hover) FillBox(g, Bounds, Surface);
            var circle = new Rectangle(Bounds.X + 8, Bounds.Y + Bounds.Height / 2 - 16, 32, 32);
            DrawIcon(g, circle);
            using var underlined = new Font(p._font, FontStyle.Underline);
            using var brush = new SolidBrush(hover ? TextColor : Color.FromArgb(120, 175, 245));
            using var middle = new StringFormat { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString(text(), underlined, brush, new RectangleF(circle.Right + 8, Bounds.Y, Bounds.Right - circle.Right - 8, Bounds.Height), middle);
        }

        public override void Down(int x, int y, Panel p) { }

        // On release, not on press: a stray press while sweeping a VR laser must not throw the user into a browser.
        public override void Click(Panel p) => p.LinkRequested?.Invoke(url);

        // Simple drawn symbols in each service's colour; they are not the services' logos.
        private void DrawIcon(Graphics g, Rectangle c)
        {
            using var white = new SolidBrush(Color.White);
            float x = c.X, y = c.Y, u = c.Width / 32f;
            PointF P(float px, float py) => new(x + px * u, y + py * u);
            switch (icon)
            {
                case LinkIcon.Telegram:
                    using (var blue = new SolidBrush(Color.FromArgb(42, 171, 238))) g.FillEllipse(blue, c);
                    g.FillPolygon(white, [P(7, 16), P(25, 8), P(21, 25), P(15, 20), P(12, 24), P(12, 18)]);   // paper plane
                    break;
                case LinkIcon.Boosty:
                    using (var orange = new SolidBrush(Color.FromArgb(241, 95, 44))) g.FillEllipse(orange, c);
                    g.FillPolygon(white, [P(18, 5), P(9, 18), P(15, 18), P(13, 27), P(23, 13), P(17, 13)]);    // lightning bolt
                    break;
                default:
                    using (var sky = new SolidBrush(Color.FromArgb(41, 171, 224))) g.FillEllipse(sky, c);
                    g.FillRectangle(white, x + 7 * u, y + 11 * u, 14 * u, 11 * u);                              // cup
                    using (var handle = new Pen(Color.White, 2.5f * u)) g.DrawArc(handle, x + 18 * u, y + 12 * u, 7 * u, 7 * u, -90, 180);
                    using (var heart = new SolidBrush(Color.FromArgb(255, 94, 91)))
                    {
                        g.FillEllipse(heart, x + 10 * u, y + 13 * u, 4.5f * u, 4.5f * u);
                        g.FillEllipse(heart, x + 13.5f * u, y + 13 * u, 4.5f * u, 4.5f * u);
                        g.FillPolygon(heart, [P(10.3f, 16), P(17.7f, 16), P(14, 20.5f)]);
                    }
                    break;
            }
        }
    }

    /// <summary>Shows the key assigned to an action; pressing it starts waiting for a new key.</summary>
    private sealed class KeyBox(Rectangle bounds, HotkeyAction action, Func<string> prefix) : Widget(bounds)
    {
        public override void Draw(Graphics g, Panel p, bool hover, bool pressed)
        {
            Hotkey key = p.S.Hotkeys.GetValueOrDefault(action);
            bool waiting = p._capturing == action;
            FillBox(g, Bounds, waiting ? Accent : hover ? SurfaceHover : Background,
                waiting ? "…" : prefix() + HotkeyNames.Of(key, p.T), p._small, key.IsAssigned || waiting ? TextColor : Muted);
            if (waiting) return;
            using GraphicsPath path = Rounded(Bounds, 10);
            using var outline = new Pen(Surface, 2f);
            g.DrawPath(outline, path);
        }

        public override void Down(int x, int y, Panel p) => p.SetCapturing(p._capturing == action ? null : action);
    }

    /// <summary>Label, [-], track, [+], value. The step buttons exist because a VR laser shakes too much for fine drags.</summary>
    private sealed class Slider(int row, Func<string> label, Range range, Func<float> get, Action<float> set,
        Action stepDown, Action stepUp, Func<float, string> format, bool rainbow) : Widget(Layout.Row(row))
    {
        private enum Part { None, Minus, Track, Plus }

        private readonly Rectangle _minus = Layout.Minus(row), _plus = Layout.Plus(row), _track = Layout.Track(row);
        private Part _active, _hoverPart;

        private static Color ToColor(float position)
        {
            var (r, g, b) = DotColor.FromPosition(position);
            return Color.FromArgb((int)(r * 255), (int)(g * 255), (int)(b * 255));
        }

        private Part PartAt(int x) => _minus.Left <= x && x < _minus.Right ? Part.Minus
            : _plus.Left <= x && x < _plus.Right ? Part.Plus
            : _minus.Right <= x && x < _plus.Left ? Part.Track : Part.None;

        public override bool Hover(int x, int y)
        {
            Part part = PartAt(x);
            if (part == _hoverPart) return false;
            _hoverPart = part;
            return true;
        }

        public override void Down(int x, int y, Panel p)
        {
            _active = PartAt(x);
            if (_active == Part.Minus) stepDown();
            if (_active == Part.Plus) stepUp();
            if (_active == Part.Track) Drag(x, y);
        }

        public override void Drag(int x, int y)
        {
            if (_active != Part.Track) return;
            float t = Math.Clamp((x - _track.X) / (float)_track.Width, 0f, 1f);
            set(range.Min + t * (range.Max - range.Min));
        }

        public override void Draw(Graphics g, Panel p, bool hover, bool pressed)
        {
            using var text = new SolidBrush(TextColor);
            using var middle = new StringFormat { LineAlignment = StringAlignment.Center };
            using var middleRight = new StringFormat { LineAlignment = StringAlignment.Center, Alignment = StringAlignment.Far };
            g.DrawString(label(), p._font, text, Layout.Label(row), middle);
            g.DrawString(format(get()), p._bold, text, Layout.Value(row), middleRight);

            FillBox(g, _minus, hover && _hoverPart == Part.Minus ? SurfaceHover : Surface, "−", p._title);
            FillBox(g, _plus, hover && _hoverPart == Part.Plus ? SurfaceHover : Surface, "+", p._title);

            var bar = new Rectangle(_track.X, _track.Y + _track.Height / 2 - 7, _track.Width, 14);
            float t = (get() - range.Min) / (range.Max - range.Min);
            int knobX = _track.X + (int)(t * _track.Width);
            if (rainbow)
            {
                for (int x = 0; x < bar.Width; x += 4)
                {
                    using var slice = new SolidBrush(ToColor(x / (float)bar.Width));
                    g.FillRectangle(slice, bar.X + x, bar.Y, Math.Min(4, bar.Width - x), bar.Height);
                }
                // Without an outline the black end disappears into the dark panel.
                using var outline = new Pen(Muted, 1f);
                g.DrawRectangle(outline, bar.X, bar.Y, bar.Width, bar.Height);
            }
            else
            {
                FillBox(g, bar, Surface);
                if (knobX > bar.X + 8) FillBox(g, new Rectangle(bar.X, bar.Y, knobX - bar.X, bar.Height), Accent);
            }

            int size = hover && (_hoverPart == Part.Track || pressed) ? 34 : 28;
            using var knobBrush = new SolidBrush(rainbow ? ToColor(get()) : TextColor);
            using var rim = new Pen(Background, 3f);
            g.FillEllipse(knobBrush, knobX - size / 2, _track.Y + _track.Height / 2 - size / 2, size, size);
            g.DrawEllipse(rim, knobX - size / 2, _track.Y + _track.Height / 2 - size / 2, size, size);
        }
    }
}
