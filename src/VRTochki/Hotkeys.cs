using System.Runtime.InteropServices;

namespace VRTochki;

/// <summary>
/// Global hotkeys by polling the keyboard. Polling (rather than RegisterHotKey) does not take the key
/// away from the game, which also means the game still receives it.
/// </summary>
public sealed class Hotkeys
{
    private const int Ctrl = 0x11, Alt = 0x12, Shift = 0x10;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private readonly Dictionary<HotkeyAction, bool> _wasDown = [];
    private readonly Dictionary<HotkeyAction, Hotkey> _lastBinding = [];

    /// <summary>
    /// Set while the panel is waiting for a key to assign: the key being pressed for that must not
    /// also trigger whatever it is currently bound to.
    /// </summary>
    public volatile bool Suspended;

    /// <summary>Actions whose key went down since the previous call.</summary>
    public List<HotkeyAction> Poll(Settings settings) => Poll(settings, key => (GetAsyncKeyState(key) & 0x8000) != 0);

    internal List<HotkeyAction> Poll(Settings settings, Func<int, bool> isDown)
    {
        var fired = new List<HotkeyAction>();
        bool ctrl = isDown(Ctrl), alt = isDown(Alt), shift = isDown(Shift);
        foreach (var (action, key) in settings.Hotkeys)
        {
            bool down = key.IsAssigned && isDown(key.Key);
            bool was = _wasDown.GetValueOrDefault(action);
            _wasDown[action] = down;
            // A key that was just assigned is usually still held; it must be released once before it can fire.
            bool rebound = _lastBinding.TryGetValue(action, out Hotkey last) && last != key;
            _lastBinding[action] = key;
            if (rebound) continue;
            // Fire on the key's own press only, and only if the modifiers match exactly at that moment:
            // plain F5 must not fire on Ctrl+F5, and letting go of Shift must not count as a new press.
            if (down && !was && !Suspended && key.Ctrl == ctrl && key.Alt == alt && key.Shift == shift) fired.Add(action);
        }
        return fired;
    }
}
