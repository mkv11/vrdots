using System.Text.Json;
using System.Text.Json.Serialization;

namespace VRTochki;

public enum DotMode { Room, Head, CentreDot }

public enum HotkeyAction
{
    ToggleEnabled, NextMode,
    SizeSmaller, SizeBigger, CentreSmaller, CentreBigger, OpacityLower, OpacityHigher, ColorPrevious, ColorNext,
    CountLess, CountMore, LagShorter, LagLonger, OffsetLeft, OffsetRight, OffsetDown, OffsetUp,
}

/// <summary>A key with optional modifiers. <c>Key</c> is a Windows virtual-key code; 0 means "not assigned".</summary>
public readonly record struct Hotkey(int Key, bool Ctrl = false, bool Alt = false, bool Shift = false)
{
    public bool IsAssigned => Key != 0;
}

/// <summary>Allowed range and keyboard step of one numeric setting. Sliders and hotkeys both use it.</summary>
public readonly record struct Range(float Min, float Max, float Step)
{
    public float Clamp(float value) => Math.Clamp(value, Min, Max);
}

/// <summary>One numeric setting: its range and how to read and replace it. Sliders and step hotkeys share it.</summary>
public sealed record Adjustable(Range Range, Func<Settings, float> Get, Func<Settings, float, Settings> Set);

/// <summary>
/// Everything the user can change. Immutable: a change makes a new object, so the VR thread can read
/// the current one without locks.
/// </summary>
public sealed record Settings
{
    public const int CurrentVersion = 1;

    public static readonly Range SizeRange = new(0.2f, 3f, 0.1f);
    public static readonly Range CentreRange = new(0f, 45f, 5f);
    public static readonly Range OpacityRange = new(0.05f, 1f, 0.05f);
    public static readonly Range CountRange = new(10f, 100f, 10f);
    public static readonly Range OffsetRange = new(-30f, 30f, 5f);
    public static readonly Range LagRange = new(0f, 5f, 0.5f);
    public static readonly Range ColorRange = new(0f, 1f, 0.05f);

    public int Version { get; init; } = CurrentVersion;
    public Language Language { get; init; } = Texts.SystemLanguage;
    public bool Enabled { get; init; } = true;
    public DotMode Mode { get; init; } = DotMode.Room;
    public int Count { get; init; } = 90;                   // dots kept alive; about four fifths are on screen
    public float SizeDeg { get; init; } = 0.6f;             // dot diameter as seen from 2 m
    public float Opacity { get; init; } = 0.35f;
    public float ColorPosition { get; init; } = 0f;         // 0 = white, then the rainbow; see DotColor
    public float CentreDeg { get; init; } = 20f;            // radius of the clear zone; 0 = none
    public float CentreLagSeconds { get; init; } = 1.5f;    // how slowly the clear zone follows the gaze
    public float OffsetXDeg { get; init; } = 0f;            // clear zone shift, + is right
    public float OffsetYDeg { get; init; } = 0f;            // clear zone shift, + is up
    public float NearMeters { get; init; } = 1.5f;
    public float FarMeters { get; init; } = 3.0f;
    public Dictionary<HotkeyAction, Hotkey> Hotkeys { get; init; } = DefaultHotkeys();

    public static Dictionary<HotkeyAction, Hotkey> DefaultHotkeys() => new()
    {
        [HotkeyAction.CentreSmaller] = new Hotkey(0x72),   // F3
        [HotkeyAction.CentreBigger] = new Hotkey(0x73),    // F4
        [HotkeyAction.NextMode] = new Hotkey(0x74),        // F5
        [HotkeyAction.ToggleEnabled] = new Hotkey(0x75),   // F6
        [HotkeyAction.SizeSmaller] = new Hotkey(0x25),     // Left
        [HotkeyAction.SizeBigger] = new Hotkey(0x27),      // Right
        [HotkeyAction.OpacityLower] = new Hotkey(0x28),    // Down
        [HotkeyAction.OpacityHigher] = new Hotkey(0x26),   // Up
    };

    // Each numeric setting with the action that steps it down and the one that steps it up.
    private static readonly (HotkeyAction Down, HotkeyAction Up, Adjustable Setting)[] Steppers =
    [
        (HotkeyAction.SizeSmaller, HotkeyAction.SizeBigger, new(SizeRange, s => s.SizeDeg, (s, v) => s with { SizeDeg = v })),
        (HotkeyAction.CentreSmaller, HotkeyAction.CentreBigger, new(CentreRange, s => s.CentreDeg, (s, v) => s with { CentreDeg = v })),
        (HotkeyAction.OpacityLower, HotkeyAction.OpacityHigher, new(OpacityRange, s => s.Opacity, (s, v) => s with { Opacity = v })),
        (HotkeyAction.ColorPrevious, HotkeyAction.ColorNext, new(ColorRange, s => s.ColorPosition, (s, v) => s with { ColorPosition = v })),
        (HotkeyAction.CountLess, HotkeyAction.CountMore, new(CountRange, s => s.Count, (s, v) => s with { Count = (int)MathF.Round(v) })),
        (HotkeyAction.LagShorter, HotkeyAction.LagLonger, new(LagRange, s => s.CentreLagSeconds, (s, v) => s with { CentreLagSeconds = v })),
        (HotkeyAction.OffsetLeft, HotkeyAction.OffsetRight, new(OffsetRange, s => s.OffsetXDeg, (s, v) => s with { OffsetXDeg = v })),
        (HotkeyAction.OffsetDown, HotkeyAction.OffsetUp, new(OffsetRange, s => s.OffsetYDeg, (s, v) => s with { OffsetYDeg = v })),
    ];

    /// <summary>The numeric setting that <paramref name="action"/> steps, or null for on/off and mode actions.</summary>
    public static Adjustable? AdjustableFor(HotkeyAction action)
    {
        foreach (var (down, up, setting) in Steppers)
            if (action == down || action == up) return setting;
        return null;
    }

    /// <summary>What a hotkey (or the matching panel button) does to the settings.</summary>
    public Settings Apply(HotkeyAction action)
    {
        if (action == HotkeyAction.ToggleEnabled) return this with { Enabled = !Enabled };
        if (action == HotkeyAction.NextMode) return this with { Mode = (DotMode)(((int)Mode + 1) % Enum.GetValues<DotMode>().Length) };
        foreach (var (down, up, setting) in Steppers)
        {
            if (action != down && action != up) continue;
            // Step to the next grid value, so 28.1 goes to 30 and not to 33.1 after a free drag.
            Range range = setting.Range;
            float steps = (setting.Get(this) - range.Min) / range.Step;
            float next = action == up ? MathF.Floor(steps + 1.001f) : MathF.Ceiling(steps - 1.001f);
            return setting.Set(this, range.Clamp(range.Min + next * range.Step));
        }
        return this;
    }

    /// <summary>Forces every value into its allowed range; a hand-edited file cannot break the program.</summary>
    public Settings Sanitized()
    {
        float near = Math.Clamp(NearMeters, 0.3f, 10f);
        var hotkeys = DefaultHotkeys();
        foreach (var (action, key) in Hotkeys ?? [])
            if (Enum.IsDefined(action)) hotkeys[action] = key.Key is > 0 and < 256 ? key : default;
        return this with
        {
            Version = CurrentVersion,
            Language = Enum.IsDefined(Language) ? Language : Texts.SystemLanguage,
            Mode = Enum.IsDefined(Mode) ? Mode : DotMode.Room,
            Count = (int)CountRange.Clamp(Count),
            SizeDeg = SizeRange.Clamp(SizeDeg),
            Opacity = OpacityRange.Clamp(Opacity),
            ColorPosition = ColorRange.Clamp(ColorPosition),
            CentreDeg = CentreRange.Clamp(CentreDeg),
            CentreLagSeconds = LagRange.Clamp(CentreLagSeconds),
            OffsetXDeg = OffsetRange.Clamp(OffsetXDeg),
            OffsetYDeg = OffsetRange.Clamp(OffsetYDeg),
            NearMeters = near,
            FarMeters = Math.Clamp(FarMeters, near + 0.5f, 12f),
            Hotkeys = hotkeys,
        };
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // The tolerant converters must come first: they win for the types they handle.
        Converters = { new TolerantEnum<Language>(), new TolerantEnum<DotMode>(), new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Null when the text is not valid settings JSON.</summary>
    public static Settings? FromJson(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<Settings>(text, Json)?.Sanitized();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// Reads an enum by name; a name this version does not know becomes an undefined value, which
/// <see cref="Settings.Sanitized"/> then replaces with the default. Without this, one unknown word
/// (say, a language added by a newer version) would make the whole settings file unreadable.
/// </summary>
internal sealed class TolerantEnum<T> : JsonConverter<T> where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String && Enum.TryParse(reader.GetString(), ignoreCase: true, out T known)) return known;
        if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) reader.Skip();
        return (T)Enum.ToObject(typeof(T), -1);
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}
