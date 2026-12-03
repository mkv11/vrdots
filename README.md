# <img src="images/icon.png" width="40" align="top" alt=""> VR Tochki (VR Dots)

Dots around the edge of your view that stay fixed in your real room while you play in VR. A SteamVR overlay for Windows that works on top of any game running through SteamVR.

Русская версия: [README.ru.md](README.ru.md)

![Settings panel](images/panel-en.png)

## What it is for

VR motion sickness comes from a mismatch: your eyes see movement (your character glides forward on the thumbstick) while your body feels none. VR Tochki adds a faint field of dots that does not move with the game. The dots hang in your real room like dust in the air: turn your head right and they drift left, take a step and they pass by. That gives your eyes a reference that agrees with what your body feels.

The idea comes from Apple's Vehicle Motion Cues on the iPhone, turned around for VR, and from research on "rest frames" in virtual reality (see [Background](#background)).

**This is not a medical device and nothing here is proven to help you.** Whether it reduces sickness for you is something only you can tell. The author finds it comfortable; that is one person.

## Features

- Dots fixed in the real room, standing or seated, with full room-scale movement.
- A clear zone in the middle of the view, so the game itself is not covered. It follows your gaze with an adjustable delay.
- Three modes: locked to the room, locked to the headset, or a single dot in the centre.
- Adjustable dot size, brightness, colour (white, any hue, black) and count; clear zone radius, delay and shift.
- The same settings panel on the desktop and as a tab in the SteamVR dashboard, usable with the controller laser.
- Global hotkeys for every action, assignable in the panel.
- Optional start together with SteamVR.
- English and Russian interface.
- Settings are saved automatically.

## Requirements

- Windows 10 or 11, 64-bit.
- SteamVR. Any headset that runs through it should work; tested on Quest 3 through Virtual Desktop with SteamVR 2.18.
- The game must run **through SteamVR**. See [Limitations](#limitations).

Nothing else needs to be installed: the release includes everything it needs.

## Install

1. Download `VRTochki-0.1.0-win-x64.zip` from the [Releases](../../releases) page.
2. Unpack it anywhere you can write to, for example `C:\Tools\VRTochki`.
3. Run `VRTochki.exe`.

You can start it before or after SteamVR; it waits and connects by itself. The top right corner of the window shows what it is doing.

## Use

- **Start / Stop** shows or hides the dots.
- **Locked to room / Locked to headset / Single dot** picks the mode. "Locked to room" is the one the whole idea is about; the other two are there for comparison and taste.
- Drag the sliders, or use the **−** and **+** buttons next to them (easier with a VR laser).
- In the headset, open the SteamVR dashboard and pick the VR Tochki tab (a dark square with a ring of dots).

### Hotkeys

Hotkeys work in any window, while SteamVR is connected. Defaults:

| Key | Action |
|---|---|
| F6 | Start / stop the dots |
| F5 | Next mode |
| F3 / F4 | Clear zone smaller / bigger |
| ← / → | Dots smaller / bigger |
| ↓ / ↑ | Dots dimmer / brighter |

To change one, click the key box next to the **−** or **+** button on the desktop window and press the new key, with Ctrl, Alt or Shift if you like. Esc cancels, Delete clears the key. "Reset hotkeys" restores the defaults.

Hotkeys are not taken away from other programs: the game receives the key too. The default arrow keys also fire while you type elsewhere, so reassign them if that bothers you.

### Start together with SteamVR

Tick **Start together with SteamVR** while SteamVR is running. The program registers itself in SteamVR's list of startup overlays; unticking removes it again. Started this way, the program opens minimised and closes when SteamVR closes.

## Uninstall

1. If "Start together with SteamVR" is ticked, untick it first (with SteamVR running).
2. Delete the program folder.
3. Settings are in `%LOCALAPPDATA%\VRTochki`; delete that folder too if you want no trace.

## Troubleshooting

- **No dots in the game.** The game is probably not running through SteamVR (see Limitations). Check the status text in the window: it should say "Connected, dots shown".
- **Another overlay program stopped appearing in the dashboard.** SteamVR allows 128 overlays in total for all programs. VR Tochki uses about 50. If you run many overlay tools, lower "Dot count".
- **The window says it could not change auto-start.** The program folder is probably read-only (for example under Program Files). Move it somewhere writable.
- **You moved the program folder with auto-start on.** Untick and tick the box again from the new place.
- **Logs.** SteamVR writes this program's log to `Steam\logs\vrclient_VRTochki.txt`.

## Limitations

- **SteamVR only.** Games that talk to another OpenXR runtime directly (Virtual Desktop's VDXR, the Meta/Oculus runtime) or use the Oculus SDK do not show SteamVR overlays, so they will not show the dots. Running the game through SteamVR fixes that where the game allows it.
- No standalone (Quest without a PC) version.
- The dots are drawn on top of everything, with no regard to the game's depth: a dot "behind" a near wall is still drawn over it.
- On a PC with two graphics cards the dashboard panel and the dots may fall back to a slower path.
- The dot count shown by the slider is approximate.

## How it works

The program is a separate process that talks only to SteamVR; it does not inject anything into games. Each dot is a point of a lattice fixed in SteamVR's tracking space. Dots are handed to SteamVR as overlays placed in that space, so SteamVR itself keeps them steady in the room every frame. Far from the clear zone five dots share one overlay; near it each dot has its own, so the zone's edge can fade dot by dot. A dot's brightness never depends on fast head movement, and dots are created and removed beyond the edge of the screen: both turned out to matter a lot for the dots to read as part of the room rather than as flicker.

## Build from source

Needs the .NET 9 SDK on Windows.

```
dotnet test tests\VRTochki.Tests
build.cmd      rem framework-dependent build into dist\VRTochki
release.cmd    rem self-contained zip into release\
```

Two of the tests use the graphics card (Direct3D 11).

## Background

- Apple, Vehicle Motion Cues: <https://www.apple.com/newsroom/2024/05/apple-announces-new-accessibility-features-including-eye-tracking/>
- Cao, Jerald, Kopper (2018), visually induced motion sickness reduction via static and dynamic rest frames: <https://interactive-realities.netlify.app/publication/cao-2018-aa>
- Hemmerich et al. (2020), an earth-fixed visual reference in the periphery reduced sickness; head-fixed ones did not: <https://www.frontiersin.org/articles/10.3389/frvir.2020.582095/full>

These studies used their own setups, not this program.

## Credits

- [OpenVR SDK](https://github.com/ValveSoftware/openvr) by Valve (BSD-3-Clause).
- [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows) by Amer Koleci and contributors (MIT), with [SharpGenTools](https://github.com/SharpGenTools/SharpGenTools) (MIT).
- [OpenVR Advanced Settings](https://github.com/OpenVR-Advanced-Settings/OpenVR-AdvancedSettings), studied as a reference for how a dashboard overlay registers with SteamVR. No code was taken from it.

Full licence texts are in `THIRD-PARTY-NOTICES.txt`.

**AI disclosure.** The idea, the design decisions and all testing in the headset are the author's. The code, tests and this text were written by Claude (Anthropic's Claude Fable 5.2, in Claude Code), working with the author step by step.

## Support the author

- Telegram group: <https://t.me/vilknz>
- Boosty: <https://boosty.to/vilknz>
- Ko-fi: <https://ko-fi.com/vilknz>

## License

MIT, see [LICENSE](LICENSE).
