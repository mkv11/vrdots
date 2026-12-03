namespace VRTochki;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var single = new Mutex(initiallyOwned: true, "VRTochki.SingleInstance", out bool first);
        if (!first) return;   // a second copy would draw a second set of dots

        ApplicationConfiguration.Initialize();

        bool startedBySteamVr = args.Contains(AutoLaunch.StartedBySteamVrArgument);

        using var store = new SettingsStore(SettingsStore.DefaultPath);
        var panel = new Panel(store);
        using var picture = new PanelPicture(panel);
        using var form = new MainForm(panel, picture) { Text = Texts.For(store.Current.Language).Title };
        // The window shows the same icon as the program file.
        if (Environment.ProcessPath is { } exe && Icon.ExtractAssociatedIcon(exe) is { } icon) form.Icon = icon;
        var hotkeys = new Hotkeys();
        panel.CapturingChanged += waiting => hotkeys.Suspended = waiting;
        var session = new VrSession(store, hotkeys, panel, picture, form.Post, exitWithSteamVr: startedBySteamVr);

        session.StatusChanged += (status, detail) => form.Post(() => panel.SetStatus(status, detail));
        session.AutoLaunchChanged += (state, failed) => form.Post(() => panel.SetAutoLaunch(state, failed));
        session.ExitRequested += () => form.Post(form.Close);
        panel.AutoLaunchRequested += session.RequestAutoLaunch;
        panel.LinkRequested += OpenInBrowser;
        store.Changed += () => form.Post(() => form.Text = Texts.For(store.Current.Language).Title);
        // The VR thread starts only once the window can receive its messages. Load is used rather than
        // Shown because it also happens for a window that starts minimised.
        form.Load += (_, _) => session.Start();
        form.FormClosed += (_, _) => session.Stop();
        // Started by SteamVR, the user is in the headset: keep the desktop window out of the way.
        if (startedBySteamVr) form.WindowState = FormWindowState.Minimized;

        Application.Run(form);
    }

    private static DateTime _lastLinkOpened;

    private static void OpenInBrowser(string url)
    {
        // A double-click must not open two tabs.
        if (DateTime.UtcNow - _lastLinkOpened < TimeSpan.FromSeconds(1.5)) return;
        _lastLinkOpened = DateTime.UtcNow;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // No browser is registered; there is nothing useful to do about it.
        }
    }
}
