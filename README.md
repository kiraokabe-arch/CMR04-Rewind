<p align="center">
  <img src="docs/images/banner.svg" alt="CMR04 Rewind" width="100%">
</p>

<p align="center">
  <a href="https://github.com/kiraokabe-arch/CMR04-Rewind/releases/latest"><img src="https://img.shields.io/github/v/release/kiraokabe-arch/CMR04-Rewind?color=d93a1e&label=download" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-2c2622" alt="Windows 10 and 11">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-2c2622" alt="MIT license"></a>
  <a href="https://github.com/kiraokabe-arch/CMR04-Rewind/stargazers"><img src="https://img.shields.io/github/stars/kiraokabe-arch/CMR04-Rewind?style=flat&color=d93a1e" alt="Stars"></a>
</p>

<p align="center">
  <b>Ultrawide. Couch split-screen for three. Modern controllers. 4× textures.</b><br>
  A modernization kit for <b>Colin McRae Rally 04</b> (PC, 2004) that never modifies a game file.
</p>

<p align="center">
  <a href="#quick-start">Quick start</a> ·
  <a href="#what-you-get">Features</a> ·
  <a href="#hd-textures-from-your-own-dirt-rally-20">HD textures</a> ·
  <a href="#troubleshooting">Troubleshooting</a> ·
  <a href="README.it.md">Italiano</a>
</p>

![Rewind at 3440×1440, Australia](docs/images/hero.jpg)

## Before and after

The original game cuts the top and bottom of the picture on a wide screen, and stretches the HUD.
Same start line, same car, 3440×1440:

| Original game | With Rewind |
|:---:|:---:|
| ![Original: cropped view, stretched HUD](docs/images/fov-before.jpg) | ![Rewind: full view, correct HUD](docs/images/fov-after.jpg) |

## What you get

**🖥️ Picture**
- Correct field of view at any aspect ratio: choose how much vertical view to keep (original, like 16:9, 16:10 or 4:3)
- Widescreen HUD and text in their right proportions
- Grass up to 240 m away (60 in the original), trees and objects up to 2× farther
- Any resolution, in fullscreen, borderless or windowed mode
- Adjustable chase camera, and a field of view for each view

**🛋️ Split screen**
- 2 players side by side, or 3 players in 3 columns, with the HUD arranged for each one
- No more crash at the end of long split-screen rallies, and every player sees their finishing position

**🎮 Controllers**
- Xbox and DualSense (USB or Bluetooth), with separate triggers, analog steering and vibration
- Adjustable deadzone and steering curve

**🌐 Online with friends** (0.4.0 release candidate)
- Create a lobby, send its six-character code, race: up to 8 players and nothing to open on the router
- Direct link between the PCs, with a relay for the routers that do not allow one
- The public matches of [cmr04.com](http://cmr04.com), in the launcher and in the game's Internet list

**📈 Performance monitor**
- <kbd>F9</kbd> shows it over the game, compact or full: FPS, 1% low and a frame time graph that moves with every frame
- Use of the processor, its busiest core and the graphics card, temperature, video memory, RAM and resolution

**⚙️ Comfort**
- In-game menu: <kbd>F8</kbd>, or Back + Start on a controller. Most options change while you play
- Straight to the title screen, <kbd>Alt</kbd>+<kbd>F4</kbd> that works, <kbd>F7</kbd> to hide the HUD for photos
- Random car class in Quick Race, and an optional unlock of every car and stage that leaves your save alone
- Runs well on many-core processors: the game's 2003 threading library no longer keeps every core busy for nothing

### Split screen that fits your monitor

![Three players in three columns](docs/images/split-3.jpg)

![Two players side by side](docs/images/split-2.jpg)

### See how it runs

![The full performance monitor during a race](docs/images/monitor-full.jpg)

![The compact performance monitor](docs/images/monitor-compact.jpg)

### Change it while you play

| In-game menu | Launcher |
|:---:|:---:|
| ![The in-game menu over a race](docs/images/ingame-menu.jpg) | ![The launcher](docs/images/launcher.png) |

| See the field of view before you play | Get DXVK with one click |
|:---:|:---:|
| ![The launcher's view page](docs/images/launcher-view.png) | ![The launcher's downloads page](docs/images/launcher-downloads.png) |

## Quick start

You need your own copy of Colin McRae Rally 04 for PC, already working, and Windows 10 or 11.

1. Download `CMR04Rewind.exe` from the [latest release](https://github.com/kiraokabe-arch/CMR04-Rewind/releases/latest) and open it.
2. Choose the folder that contains `cmr4.exe`. The launcher tells you which features your copy supports.
3. Pick a preset and press **Install and play**. From then on every change is saved as you make it.

To go back to the original game, press **Remove** on the first page.

When a new version comes out the launcher tells you at the next start, and installs it with one click.

> [!NOTE]
> The launcher is not code-signed, so Windows SmartScreen may warn you the first time. The release
> page lists its SHA-256, and you can [build it yourself](#building) with one command.

> [!TIP]
> [DXVK](https://github.com/doitsujin/dxvk) is optional but recommended: it adds 16× anisotropic filtering and a frame
> rate limit. The **Downloads** page gets the right version for your graphics card from its official release and installs it
> with one click. Nothing else is needed: no DirectX, .NET or Visual C++ packages.

## HD textures, from your own DiRT Rally 2.0

| Original texture | Rebuilt by Rewind |
|:---:|:---:|
| ![Original textures](docs/images/hd-before.jpg) | ![HD textures](docs/images/hd-after.jpg) |

If you also own **DiRT Rally 2.0**, the launcher can rebuild the roads, ground, rocks and plants of
every country at up to 4× resolution. Surfaces keep the layout and colours of CMR04 and take the fine
grain of the closest DR2 material, so the game still looks like itself.

- It all happens **on your PC**, from **your** installed copy: about 2–3 minutes per country and 6 GB in total.
- The result goes in `Rewind\HD`. The game's own files stay as they are.
- **No texture of either game, original or derived, is in this repository or in the releases**: only
  code, and the [list](tools/hd/maps) of which material suits which texture.

## Playing online

1. In the launcher open **Online**, type your name and press **Create lobby**. The game opens in the lobby and the code
   is already on your clipboard.
2. Send the code to your friends. They type it in **Online**, or in the game under Network, Fixed server.
3. Choose the stage and start.

The PCs link directly when their routers allow it, so the players of a lobby can see each other's IP address: give the
code only to people you know. If Windows Firewall asks about `cmr4.exe`, allow it.

Everybody needs Rewind 0.4.0-rc1 or later, from the [releases page](https://github.com/kiraokabe-arch/CMR04-Rewind/releases): the latest stable version, 0.3.0, has no
**Online** page yet. Matches on the local network and typed IP addresses work as they always did.
The service that introduces the players is a [small open-source function](online/worker.js) that stores nothing.

## How it works

The game loads `dinput8.dll` from its own folder. Rewind's copy forwards DirectInput to Windows and
patches the game **in memory** at every start, with the options of `CMR04Rewind.ini`.

Each patch finds its code by **signature**, not by fixed address, and applies completely or not at all.
If something does not match your executable, that feature is skipped and `CMR04Rewind.log` says why.

Curious about the engine? The [reverse-engineering notes](docs/reverse-engineering.md) cover the camera,
the HUD, split screen, track files and memory.

## Troubleshooting

| Problem | What to do |
|---|---|
| "Executable not recognised" | Use the original `cmr4.exe`, not one changed by another patch |
| A feature does nothing | Look for `SKIPPED` in `CMR04Rewind.log`, next to `cmr4.exe` |
| The controller is not detected | Turn it on before starting the game, then choose it in Options → Controls |
| HD textures do not show | They must be in the folder the game was installed in: a copy of the game elsewhere still reads its files from there |

Still stuck? [Open an issue](https://github.com/kiraokabe-arch/CMR04-Rewind/issues) and attach `CMR04Rewind.log`.

## Building

Install Visual Studio Build Tools (MSVC x86 and the Windows SDK) and the .NET Framework 4.8 targeting
pack, then run `build.cmd`. The launcher ends up in `out\`.

`tools/hd/build.py` (Python with Pillow) is the reference version of the texture converter, with
previews for writing the map files. The launcher's version is in `src/launcher/hd`.

## Contributing

Reports from other versions of the game, languages, monitors and controllers help the most. If Rewind
got you back on the stages, a ⭐ helps other fans find it.

## Credits

- **AuToMaNiAk005** for the original
  [Colin McRae Rally 04 Widescreen Fix](https://community.pcgamingwiki.com/files/file/2536-colin-mcrae-rally-04-widescreen-fix/),
  the first widescreen HUD work for this game. Rewind reimplements HUD scaling independently.
- The authors of [DXVK](https://github.com/doitsujin/dxvk).

## License

[MIT](LICENSE). CMR04 Rewind is a fan project, not affiliated with or endorsed by Codemasters or
Electronic Arts. "Colin McRae Rally", "DiRT Rally" and all related names are trademarks of their
owners. The screenshots show the games running with Rewind and belong to their respective owners.
