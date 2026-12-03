namespace VRTochki;

/// <summary>The desktop window: a frame that shows the panel picture and passes the mouse to it.</summary>
public sealed class MainForm : Form
{
    // About 30 redraws a second is plenty for a settings panel and caps the work during a slider drag.
    private const int RefreshMs = 33;

    private readonly Panel _panel;
    private readonly PanelPicture _picture;
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = RefreshMs };
    private float _scale = 1f;

    public MainForm(Panel panel, PanelPicture picture)
    {
        _panel = panel;
        _picture = picture;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;
        // The timer also runs while the window is minimised, which keeps the dashboard picture fresh.
        _refresh.Tick += (_, _) =>
        {
            if (_picture.Refresh()) Invalidate();
        };
        _refresh.Start();
    }

    /// <summary>Runs an action on the window thread without ever blocking the caller.</summary>
    public void Post(Action action)
    {
        try
        {
            if (IsHandleCreated && !IsDisposed) BeginInvoke(action);
        }
        catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException)
        {
            // The window closed between the check and the call; nothing left to update.
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        FitToScreen();
        // Centre only now: before this the window still had its small default size.
        if (StartPosition == FormStartPosition.CenterScreen) CenterToScreen();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        FitToScreen();
    }

    /// <summary>Scale with the monitor's DPI, but never beyond what fits on the screen.</summary>
    private void FitToScreen()
    {
        Rectangle area = Screen.FromControl(this).WorkingArea;
        float fit = Math.Min((area.Width - 40f) / Panel.Width, (area.Height - 80f) / Panel.Height);
        _scale = Math.Min(DeviceDpi / 96f, fit);
        ClientSize = new Size((int)(Panel.Width * _scale), (int)(Panel.Height * _scale));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        _picture.Refresh();
        e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        e.Graphics.DrawImage(_picture.Bitmap, ClientRectangle);
    }

    /// <summary>
    /// While the panel waits for a new hotkey, every key press goes to it. ProcessCmdKey sees keys that
    /// KeyDown would not (arrows, Tab, Alt combinations).
    /// </summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!_panel.IsCapturing) return base.ProcessCmdKey(ref msg, keyData);
        _panel.KeyPressed((int)(keyData & Keys.KeyCode), keyData.HasFlag(Keys.Control), keyData.HasFlag(Keys.Alt), keyData.HasFlag(Keys.Shift));
        return true;
    }

    /// <summary>A window without focus gets no keys, so waiting for one would block the hotkeys for good.</summary>
    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        _panel.CancelCapture();
    }

    protected override void OnMouseMove(MouseEventArgs e) => _panel.PointerMove((int)(e.X / _scale), (int)(e.Y / _scale));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) _panel.PointerDown((int)(e.X / _scale), (int)(e.Y / _scale));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) _panel.PointerUp();
    }

    protected override void OnMouseLeave(EventArgs e) => _panel.PointerLeave();

    /// <summary>Alt+Tab in the middle of a drag gives no mouse-up; without this the slider would stay grabbed.</summary>
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) _panel.PointerCancel();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _refresh.Dispose();
        base.Dispose(disposing);
    }
}
