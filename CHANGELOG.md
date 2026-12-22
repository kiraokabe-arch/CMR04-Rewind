# Changelog

## 0.4.0-rc2 (2026-12-22)

- Controllers: the triggers can be given to the accelerator and the brake. The game reads the pedals of a
  new gamepad from buttons, and on its controls page it turned the triggers down (L2 and R2 of the
  DualSense, LT and RT of the Xbox ones) until another option was changed. Now pressing a trigger there is enough, and
  a controller never set up starts with the right one as accelerator and the left one as brake.
- First race between two homes: the PCs linked directly, at 32 ms.

## 0.4.0-rc1 (2026-12-22)

A release candidate. Races between two PCs went well on one network, with the direct link and through
the relay. Still to be tried: PCs on different networks, and lobbies of three players or more.

- Online lobbies with a code. One player creates a lobby, from the launcher's new Online page or from
  the game's own Internet menu, and sends the six-character code to the others, who type it in the
  launcher or in the game under Fixed server. Up to 8 players, nothing to open on the router.
- The PCs link directly whenever their routers allow it. When they do not, the race goes through a
  relay, with a little more delay. The game's own network code is the original one.
- The lobbies are private: they are in no list, and only who has the code gets in. The service that
  introduces the players (`online/worker.js`) runs on Cloudflare and stores nothing. Anyone can run
  their own and write its address in `CMR04Rewind.ini`.
- With a direct link the players of a lobby can see each other's IP address, as with any direct
  connection. The launcher says so.
- The public matches of the community server cmr04.com, in the launcher and in the game's Internet
  list, without editing the `hosts` file.
- A panel in the network menus shows the code and how each player is linked; during a race it only
  appears when someone stops answering. `CMR04Rewind.log` tells the same story after a match, without
  addresses: attach it when you report a problem.
- Impossible values in a server's answer (such as a huge number of players, a fault known since 2004)
  no longer close the game.
- The game starts on screens with no 4:3 display mode, where it closed with "Adapter has no modes !".
- A copy of the game that was never installed (a folder moved from another PC) finds its own files
  instead of crashing at start.
- The launcher no longer closes when the antivirus blocks the `d3d9.dll` in the game folder.

## 0.3.0 (2026-12-21)

- Sharp text and HUD: the first time it installs Rewind, the launcher redraws the game's fonts with
  smooth outlines at the size of the screen (up to four times), with the same shapes, spacing and
  weight, and enlarges the HUD pictures (speedometer and its words, needle, time and split boxes,
  progress arrows, pace note lines, the big numbers). The game draws them at full detail, in the same
  place and at the same size. It needs nothing but the game and takes a few seconds, once.

  ![Menu text, 2004 and Rewind 0.3.0](docs/images/menu-text.png)
  ![HUD, 2004 and Rewind 0.3.0](docs/images/hud-text.png)

- Controller: in the menus a light touch of a stick no longer moves the selection; it takes half the
  stick travel. In the race the sticks work as before.
- With ReShade, the HUD, the menus and Rewind's own monitor are no longer blurred by depth effects
  (depth of field, haze) where the sky is behind them. The preset is not touched.
- Guided setup at the first start: one question at a time (game folder, screen, look, controller,
  extras), every answer already chosen, so pressing Next all the way gives a game that is ready. It
  can be opened again from Home and Info.

  ![Two steps of the guided setup](docs/images/setup.png)

- HD textures: textures with see-through parts in the DXT1 format (railings, spectators, signs,
  invisible walls) no longer come out solid black. Countries built with 0.2.0 or earlier get this
  when they are built again.
- HD textures, Australia: the burnt trees of the 2004 game (stages 1, 3, 4 and 6) had black trunks
  under green crowns, which looked like a mistake; their wood is now pale like the gum trees around
  them. Three lines in `tools/hd/maps/aus.map` bring the original back.

## 0.2.0 (2026-12-20)

- New launcher interface: dark, with a page for each subject, previews of the field of view, the HUD,
  the split screen and the steering curve, and one Play button that installs or updates Rewind by itself.
- Options are saved as they change, without a Save button. Only what changed is written, so what was
  set in the in-game menu stays. Presets and profiles can be undone, and presets no longer touch the
  resolution, the window mode, the keys and the controller tuning.
- Downloads page: DXVK is downloaded from its official GitHub release, checked against a SHA-256
  written in the launcher and installed with one click; it can be updated and removed the same way.
  The version depends on the graphics driver: 3.2.1 with Vulkan 1.4, 2.6.2 with Vulkan 1.3. The page
  also checks the graphics driver, the Windows video components and DiRT Rally 2.0.
- Performance monitor over the game (F9, the in-game menu or the new Performance page), compact or
  full: frame rate, 1% low, a frame time graph that moves with every frame, use of the processor and
  of its busiest core, use, memory and temperature of the graphics card, RAM and resolution. It works
  with any graphics card, with or without DXVK, and costs about 0.1 ms per frame.
- The launcher updates itself: when a new release is out, a bar tells what is new and, after a click,
  downloads it, checks its SHA-256 against the one GitHub publishes, replaces the program and opens it
  again. The copy of Rewind in the game folder follows. If anything goes wrong the old version stays.
  Version 0.1.0 cannot do this: download 0.2.0 by hand.
- Two launcher windows opened together for the first time no longer get in each other's way.
- A file an antivirus is busy reading no longer makes an installation or an update fail: the launcher
  tries again for a few seconds.
- The launcher is sharp on high-DPI monitors, works with the keyboard and screen readers, and shows
  why an option is not available.

## 0.1.0 (2026-12-19)

First release.

- In-memory patch engine, launcher and documentation of the game internals: field of view, widescreen
  HUD and text, draw distances, vertical split screen for 2 and 3 players, Quick Race class, unlocks,
  and fixes for the crash and the finish box of long split-screen rallies.
- HD textures: the launcher rebuilds track textures at up to 4x from the user's own copy of DiRT Rally 2.0.
- Xbox controllers: virtual DirectInput gamepad with separate trigger axes (accelerator and brake
  can be pressed together), analog steering past the game's own deadzones, vibration from the
  game's force feedback, Start pauses the game.
- DualSense (USB or Bluetooth): same virtual gamepad as the Xbox controllers, read directly
  through HID, with vibration. Create = Back, Options = Start.
- Skip intros: start at the title screen.
- Borderless and windowed display modes.
- Chase camera distance and height, extra field of view per view (chase, cockpit, bumper).
- HUD: speedometer, times, progress bar and pace notes can be hidden; a key (F7) hides the whole HUD.
- Launcher: controller tab, window mode, profiles, notice when a new release is out.
- Alt+F4 (and the window's close button) quits the game the same way as the menu's Quit.
- In-game menu (F8, or Back + Start on a controller): field of view, cameras, HUD elements, draw
  distances, Quick Race class, unlocks, Alt+F4 and controller settings change while playing and are
  saved to CMR04Rewind.ini. While it is open the game gets no keyboard or controller input.
- Borderless and windowed modes: no more black screen and display reset every few seconds (the game
  set the display mode again at every WM_SIZE, also when the window had not changed).
- No more black screen every 5-6 seconds when the game gets no mouse or keyboard input (menus,
  races on a controller): Windows took the window for hung and swapped in a "ghost" copy of it.
- The game's OpenMP runtime starts at most 4 worker threads and lets them sleep when idle: on
  modern processors it kept one spinning thread per logical core, a large drop in frame rate.
