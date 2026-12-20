# Changelog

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
