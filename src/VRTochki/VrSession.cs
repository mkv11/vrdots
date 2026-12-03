using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Valve.VR;

namespace VRTochki;

/// <summary>
/// The VR thread: waits for SteamVR, connects, runs the dots at the headset's frame rate and
/// polls hotkeys. SteamVR being absent is a normal state, not an error.
/// </summary>
public sealed class VrSession
{
    private const double ProcessCheckSeconds = 2.0;
    private const double RetryAfterErrorSeconds = 10.0;

    private readonly SettingsStore _store;
    private readonly Hotkeys _hotkeys;
    private readonly Panel _panel;
    private readonly PanelPicture _picture;
    private readonly Action<Action> _postToWindow;
    private readonly Thread _thread;
    private readonly bool _exitWithSteamVr;
    private volatile bool _stop;
    private int _autoLaunchRequest = NoRequest;   // set from the window thread, consumed on the VR thread

    private const int NoRequest = -1;

    /// <summary>State for the panel, with error text where there is one. Raised on the VR thread.</summary>
    public event Action<VrStatus, string?>? StatusChanged;

    /// <summary>
    /// Whether SteamVR starts the program by itself; null while SteamVR is not connected and the
    /// answer cannot be known or changed. The second value is true when the last request to change
    /// it did not work. Raised on the VR thread.
    /// </summary>
    public event Action<bool?, bool>? AutoLaunchChanged;

    /// <summary>SteamVR closed and this instance was started by SteamVR, so the program should close too.</summary>
    public event Action? ExitRequested;

    /// <param name="postToWindow">Runs an action on the window thread without blocking the caller.</param>
    /// <param name="exitWithSteamVr">True when SteamVR started the program (auto-launch).</param>
    public VrSession(SettingsStore store, Hotkeys hotkeys, Panel panel, PanelPicture picture, Action<Action> postToWindow, bool exitWithSteamVr)
    {
        (_store, _hotkeys, _panel, _picture, _postToWindow, _exitWithSteamVr) = (store, hotkeys, panel, picture, postToWindow, exitWithSteamVr);
        _thread = new Thread(Run) { IsBackground = true, Name = "VR" };
    }

    public void Start() => _thread.Start();

    /// <summary>Asks the VR thread to turn auto-launch on or off; it happens on the next tick while connected.</summary>
    public void RequestAutoLaunch(bool enabled) => Interlocked.Exchange(ref _autoLaunchRequest, enabled ? 1 : 0);

    public void Stop()
    {
        _stop = true;
        // The VR thread never blocks on the window thread, so this cannot deadlock; the timeout is a safety net.
        _thread.Join(3000);
    }

    private void Run()
    {
        bool waitForServerExit = false;
        Report(VrStatus.Waiting);

        while (!_stop)
        {
            try
            {
                bool serverRunning = IsServerRunning();
                if (waitForServerExit)
                {
                    // After SteamVR told us to quit, its server lingers for a while. Connecting to it now
                    // would keep it alive or start SteamVR again, so wait until it is really gone.
                    waitForServerExit = serverRunning;
                    if (!serverRunning) Report(VrStatus.Waiting);
                }
                // VRApplication_Overlay would start SteamVR by itself, so only connect to a running one.
                else if (serverRunning)
                {
                    try
                    {
                        waitForServerExit = Connect();
                    }
                    finally
                    {
                        // Disconnected, however it ended: the box goes grey and a click made in the
                        // last moment must not come true at the next connection.
                        Interlocked.Exchange(ref _autoLaunchRequest, NoRequest);
                        AutoLaunchChanged?.Invoke(null, false);
                    }
                    if (waitForServerExit && _exitWithSteamVr && !_stop)
                    {
                        ExitRequested?.Invoke();
                        return;
                    }
                    if (waitForServerExit) Report(VrStatus.Waiting);
                }
                else
                {
                    Report(VrStatus.Waiting);
                }
            }
            catch (Exception e)
            {
                // The game matters more than the dots: on any error drop the dots, say so, and try again later.
                Report(VrStatus.Error, e.Message);
                Pause(RetryAfterErrorSeconds);
                continue;
            }
            Pause(ProcessCheckSeconds);
        }
    }

    /// <summary>One connection to SteamVR, from Init to Shutdown. Returns true when SteamVR is closing.</summary>
    private bool Connect()
    {
        var error = EVRInitError.None;
        CVRSystem system = OpenVR.Init(ref error, EVRApplicationType.VRApplication_Overlay);
        if (error != EVRInitError.None)
        {
            Report(VrStatus.ConnectFailed);
            return false;
        }
        try
        {
            if (OpenVR.Overlay is null)
            {
                Report(VrStatus.Unsupported);
                return false;
            }
            return RunConnected(system);
        }
        finally
        {
            OpenVR.Shutdown();
        }
    }

    private static bool IsServerRunning()
    {
        Process[] found = Process.GetProcessesByName("vrserver");
        foreach (Process p in found) p.Dispose();
        return found.Length > 0;
    }

    /// <summary>Sleeps in short steps so that closing the program never waits long.</summary>
    private void Pause(double seconds)
    {
        var clock = Stopwatch.StartNew();
        while (!_stop && clock.Elapsed.TotalSeconds < seconds) Thread.Sleep(50);
    }

    /// <summary>Returns true when SteamVR asked the program to quit or went away.</summary>
    private bool RunConnected(CVRSystem system)
    {
        // The dashboard tab is created first: SteamVR's overlay limit is shared, and the dots take most of it.
        // Declared first, so it is disposed last: the textures below live on this device.
        using Gpu? gpu = Gpu.TryCreate();
        using var dashboard = new DashboardPanel(OpenVR.Overlay, _panel, _picture, _postToWindow, gpu);
        using var dots = new DotOverlays(OpenVR.Overlay, ReadFrustum(system), gpu);
        var poses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
        var vrEvent = new VREvent_t();
        uint eventSize = (uint)Marshal.SizeOf<VREvent_t>();
        var clock = Stopwatch.StartNew();
        double last = 0, nextStatus = 0, nextServerCheck = ProcessCheckSeconds;
        CVRApplications? apps = OpenVR.Applications;   // null on a SteamVR too old for this interface
        bool? autoLaunch = null;
        bool autoLaunchFailed = false;
        var fader = new LayoutFader();

        while (!_stop)
        {
            if (OpenVR.Overlay.WaitFrameSync(20) != EVROverlayError.None) Thread.Sleep(11);
            double now = clock.Elapsed.TotalSeconds;
            float dt = (float)Math.Min(now - last, 0.1);
            last = now;

            while (system.PollNextEvent(ref vrEvent, eventSize))
            {
                if ((EVREventType)vrEvent.eventType != EVREventType.VREvent_Quit) continue;
                system.AcknowledgeQuit_Exiting();
                return true;
            }

            // A crashed SteamVR sends no quit event; without this check the loop would spin on a dead connection.
            if (now >= nextServerCheck)
            {
                nextServerCheck = now + ProcessCheckSeconds;
                if (!IsServerRunning()) return true;
            }

            dashboard.Update();

            int request = Interlocked.Exchange(ref _autoLaunchRequest, NoRequest);
            if (request != NoRequest && apps is not null)
            {
                autoLaunchFailed = !AutoLaunch.Set(apps, request == 1);
                autoLaunch = null;   // report the outcome at once, even if the state did not change
                nextStatus = now;
            }

            // Hotkeys work only while connected: with no dots on screen, stray key presses in other
            // programs must not quietly change the saved settings.
            foreach (HotkeyAction action in _hotkeys.Poll(_store.Current))
                _store.Update(x => x.Apply(action));
            Settings s = _store.Current;

            system.GetDeviceToAbsoluteTrackingPose(DotOverlays.Universe, 0f, poses);
            ref TrackedDevicePose_t hmd = ref poses[OpenVR.k_unTrackedDeviceIndex_Hmd];
            bool tracked = hmd.bPoseIsValid;

            LayoutFader.Step step = fader.Advance(s, tracked, dt);
            if (step.ReleaseAll) dots.ReleaseAll();
            if (step.Layout is null) dots.UpdateAlphaOnly(s, fader.Master, dt);
            else dots.Update(ToHeadPose(hmd.mDeviceToAbsoluteTracking), step.Layout, fader.Master, dt);

            if (now >= nextStatus)
            {
                nextStatus = now + 1;
                // Asked again every second: the user can also change this in SteamVR's own settings.
                if (apps is not null)
                {
                    bool enabled = AutoLaunch.IsEnabled(apps);
                    if (autoLaunch != enabled) AutoLaunchChanged?.Invoke(autoLaunch = enabled, autoLaunchFailed);
                }
                Report(dots.Capacity == 0 ? VrStatus.NoOverlays
                    : !s.Enabled ? VrStatus.Stopped
                    : !tracked ? VrStatus.NotTracked
                    : VrStatus.Shown);
            }
        }
        return false;
    }

    private void Report(VrStatus status, string? detail = null) => StatusChanged?.Invoke(status, detail);

    private static HeadPose ToHeadPose(in HmdMatrix34_t m) => new(
        Position: new Vector3(m.m3, m.m7, m.m11),
        Right: new Vector3(m.m0, m.m4, m.m8),
        Up: new Vector3(m.m1, m.m5, m.m9),
        Back: new Vector3(m.m2, m.m6, m.m10));

    /// <summary>The area both eyes cover together. OpenVR's top/bottom sign convention is ambiguous, so take magnitudes.</summary>
    private static ViewFrustum ReadFrustum(CVRSystem system)
    {
        float left = 0, right = 0, up = 0, down = 0;
        foreach (EVREye eye in new[] { EVREye.Eye_Left, EVREye.Eye_Right })
        {
            float l = 0, r = 0, t = 0, b = 0;
            system.GetProjectionRaw(eye, ref l, ref r, ref t, ref b);
            left = MathF.Max(left, -l);
            right = MathF.Max(right, r);
            up = MathF.Max(up, MathF.Max(-t, -b));
            down = MathF.Max(down, MathF.Max(t, b));
        }
        return new ViewFrustum(left, right, down, up);
    }
}
