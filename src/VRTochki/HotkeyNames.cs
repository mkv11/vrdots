namespace VRTochki;

/// <summary>Key names as shown on the panel.</summary>
public static class HotkeyNames
{
    public static string Of(Hotkey key, Texts texts)
    {
        if (!key.IsAssigned) return "—";
        string name = key.Key switch
        {
            0x25 => "←",
            0x26 => "↑",
            0x27 => "→",
            0x28 => "↓",
            0x20 => texts.SpaceKey,
            0x0D => "Enter",
            0x09 => "Tab",
            0x21 => "PageUp",
            0x22 => "PageDown",
            0x14 => "CapsLock",
            0xC0 => "~",
            >= 0x30 and <= 0x39 => ((char)key.Key).ToString(),          // digits
            >= 0x60 and <= 0x69 => "Num " + (key.Key - 0x60),
            _ => ((Keys)key.Key).ToString(),                             // F5, A, Home, ...
        };
        return (key.Ctrl ? "Ctrl+" : "") + (key.Alt ? "Alt+" : "") + (key.Shift ? "Shift+" : "") + name;
    }
}
