# CMR04 Rewind

*[Leggi in italiano](README.it.md)*

A modernization kit for **Colin McRae Rally 04** (PC, 2004): correct field of view on
widescreen and ultrawide monitors, a widescreen HUD, longer draw distances, vertical
split-screen for 2 and 3 players, and fixes for bugs that show up in long multiplayer rallies.

Everything is applied **in memory when the game starts**: your game files are never modified,
and removing one DLL restores the original game.

> **Status:** early development, no release yet.

## Features (planned for v0.1)

| Area | What it does |
|---|---|
| Field of view | Hor+ camera for any aspect ratio: pick how much vertical view you keep (original, like 16:9, like 16:10, full 4:3) |
| Widescreen HUD | Speedometer, timers and co-driver arrows keep their proportions at any aspect ratio |
| Draw distance | Grass up to 240 m, trees and objects up to 2× farther, higher detail farther away |
| Split-screen | 2 players side by side instead of stacked, 3 players in 3 columns, HUD placed for each column |
| Quick Race | Random car class every race (4WD, 2WD, Group B, Bonus), random car for each player |
| Unlocks | Optional: every car, rally and stage available |
| Fixes | No crash at the end of long split-screen rallies; every player sees their finishing position |
| Launcher | Choose your game folder, set resolution and options, install or remove the mod with one click |

## Requirements

- Your own copy of Colin McRae Rally 04 for PC that already starts on your system.
  CMR04 Rewind contains no game files and does not help you obtain the game.
- Windows 10 or 11 (the launcher uses .NET Framework 4.8, which is part of Windows).

## How it works

- `dinput8.dll` goes next to `cmr4.exe`. The game loads it automatically, it forwards DirectInput
  to Windows, and it applies the options from `CMR04Rewind.ini` to the game in memory.
- Every patch finds its code by **signature**, not by fixed address, and each feature is applied
  all-or-nothing: if a feature does not match your executable it is skipped and the reason is
  written to `CMR04Rewind.log`, instead of risking a crash.
- `CMR04Rewind.exe` is the launcher: it edits the INI, checks compatibility and starts the game.

## Building

Requires Visual Studio Build Tools (MSVC x86 and the Windows SDK) and the .NET Framework 4.8
targeting pack. Run `build.cmd`. See [docs/](docs/) for the reverse-engineering notes.

## Credits

- **AuToMaNiAk005** for the original
  [Colin McRae Rally 04 Widescreen Fix](https://community.pcgamingwiki.com/files/file/2536-colin-mcrae-rally-04-widescreen-fix/),
  the first widescreen HUD work for this game. Rewind reimplements HUD scaling independently.
- [DXVK](https://github.com/doitsujin/dxvk) (zlib license), optionally bundled in releases.

## License

[MIT](LICENSE). CMR04 Rewind is a fan project, not affiliated with or endorsed by Codemasters or
Electronic Arts. "Colin McRae Rally" and all related names are trademarks of their owners.
