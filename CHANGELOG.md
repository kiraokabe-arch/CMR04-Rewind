# Changelog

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
