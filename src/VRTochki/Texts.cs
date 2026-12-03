using System.Globalization;

namespace VRTochki;

public enum Language { Ru, En }

/// <summary>What the VR thread is doing, shown on the panel in the user's language.</summary>
public enum VrStatus { Waiting, ConnectFailed, Unsupported, Error, NoOverlays, Stopped, NotTracked, Shown }

/// <summary>Every piece of text the program shows, in one language.</summary>
public sealed record Texts
{
    /// <summary>Decides the decimal separator in numbers on the panel.</summary>
    public required CultureInfo Culture { get; init; }
    public required string Title { get; init; }
    public required string LanguageCode { get; init; }
    public required string Start { get; init; }
    public required string Stop { get; init; }
    public required string ModeRoom { get; init; }
    public required string ModeHead { get; init; }
    public required string ModeSingleDot { get; init; }
    public required string NextModeKey { get; init; }
    public required string HotkeysHeader { get; init; }
    public required string DotSize { get; init; }
    public required string ClearRadius { get; init; }
    public required string Brightness { get; init; }
    public required string DotColor { get; init; }
    public required string DotCount { get; init; }
    public required string ClearDelay { get; init; }
    public required string ClearShiftX { get; init; }
    public required string ClearShiftY { get; init; }
    public required string NoClearZone { get; init; }
    public required string SecondsSuffix { get; init; }
    public required string DefaultHotkeys { get; init; }
    public required string ResetSliders { get; init; }
    public required string CaptureHint { get; init; }
    public required string SpaceKey { get; init; }
    public required string AutoLaunch { get; init; }
    public required string AutoLaunchNeedsSteamVr { get; init; }
    public required string AutoLaunchFailed { get; init; }
    public required string TelegramLink { get; init; }
    public required string BoostyLink { get; init; }
    public required string KofiLink { get; init; }
    public required string StatusWaiting { get; init; }
    public required string StatusConnectFailed { get; init; }
    public required string StatusUnsupported { get; init; }
    public required string StatusError { get; init; }
    public required string StatusNoOverlays { get; init; }
    public required string StatusStopped { get; init; }
    public required string StatusNotTracked { get; init; }
    public required string StatusShown { get; init; }

    public static Language SystemLanguage =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? Language.Ru : Language.En;

    public static Texts For(Language language) => language == Language.En ? En : Ru;

    public string Status(VrStatus status, string? detail) => status switch
    {
        VrStatus.Waiting => StatusWaiting,
        VrStatus.ConnectFailed => StatusConnectFailed,
        VrStatus.Unsupported => StatusUnsupported,
        VrStatus.Error => StatusError + detail,
        VrStatus.NoOverlays => StatusNoOverlays,
        VrStatus.Stopped => StatusStopped,
        VrStatus.NotTracked => StatusNotTracked,
        VrStatus.Shown => StatusShown,
        _ => "",
    };

    public static readonly Texts Ru = new()
    {
        Culture = CultureInfo.GetCultureInfo("ru-RU"),
        Title = "VR Точки",
        LanguageCode = "RU",
        Start = "Запустить",
        Stop = "Остановить",
        ModeRoom = "Закреплены в комнате",
        ModeHead = "Закреплены на шлеме",
        ModeSingleDot = "Одна точка",
        NextModeKey = "следующий режим: ",
        HotkeysHeader = "Горячие клавиши",
        DotSize = "Размер точек",
        ClearRadius = "Чистая зона: радиус",
        Brightness = "Яркость точек",
        DotColor = "Цвет точек",
        DotCount = "Количество точек",
        ClearDelay = "Чистая зона: задержка",
        ClearShiftX = "Чистая зона: сдвиг ←→",
        ClearShiftY = "Чистая зона: сдвиг ↑↓",
        NoClearZone = "нет",
        SecondsSuffix = " с",
        DefaultHotkeys = "Клавиши по умолчанию",
        ResetSliders = "Сбросить ползунки",
        CaptureHint = "Нажмите новую клавишу · Esc — отмена · Delete — убрать",
        SpaceKey = "Пробел",
        AutoLaunch = "Запускать вместе со SteamVR",
        AutoLaunchNeedsSteamVr = " (нужен запущенный SteamVR)",
        AutoLaunchFailed = " — не получилось изменить",
        TelegramLink = "Группа телеграм",
        BoostyLink = "Бутси",
        KofiLink = "Ко-фи",
        StatusWaiting = "SteamVR не запущен — жду",
        StatusConnectFailed = "Не удалось подключиться к SteamVR",
        StatusUnsupported = "Эта версия SteamVR не поддерживается",
        StatusError = "Ошибка, точки убраны: ",
        StatusNoOverlays = "SteamVR не дал создать точки (занят лимит оверлеев)",
        StatusStopped = "Подключено, точки остановлены",
        StatusNotTracked = "Подключено, шлем не отслеживается",
        StatusShown = "Подключено, точки показаны",
    };

    public static readonly Texts En = new()
    {
        Culture = CultureInfo.InvariantCulture,
        Title = "VR Dots",
        LanguageCode = "EN",
        Start = "Start",
        Stop = "Stop",
        ModeRoom = "Locked to room",
        ModeHead = "Locked to headset",
        ModeSingleDot = "Single dot",
        NextModeKey = "next mode: ",
        HotkeysHeader = "Hotkeys",
        DotSize = "Dot size",
        ClearRadius = "Clear zone: radius",
        Brightness = "Dot brightness",
        DotColor = "Dot colour",
        DotCount = "Dot count",
        ClearDelay = "Clear zone: delay",
        ClearShiftX = "Clear zone: shift ←→",
        ClearShiftY = "Clear zone: shift ↑↓",
        NoClearZone = "off",
        SecondsSuffix = " s",
        DefaultHotkeys = "Reset hotkeys",
        ResetSliders = "Reset sliders",
        CaptureHint = "Press a new key · Esc — cancel · Delete — clear",
        SpaceKey = "Space",
        AutoLaunch = "Start together with SteamVR",
        AutoLaunchNeedsSteamVr = " (SteamVR must be running)",
        AutoLaunchFailed = " — could not change it",
        TelegramLink = "Telegram group",
        BoostyLink = "Boosty",
        KofiLink = "Ko-fi",
        StatusWaiting = "SteamVR is not running — waiting",
        StatusConnectFailed = "Could not connect to SteamVR",
        StatusUnsupported = "This SteamVR version is not supported",
        StatusError = "Error, dots hidden: ",
        StatusNoOverlays = "SteamVR refused to create dots (overlay limit reached)",
        StatusStopped = "Connected, dots off",
        StatusNotTracked = "Connected, headset not tracked",
        StatusShown = "Connected, dots shown",
    };
}
