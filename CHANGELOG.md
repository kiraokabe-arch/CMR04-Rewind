# Changelog

## Unreleased

- Project started: in-memory patch engine, launcher and documentation of the game internals.
- Xbox controllers: virtual DirectInput gamepad with separate trigger axes (accelerator and brake
  can be pressed together), analog steering past the game's own deadzones, vibration from the
  game's force feedback, Start pauses the game.
- Skip intros: start at the title screen.
- Borderless and windowed display modes.
- Chase camera distance and height, extra field of view per view (chase, cockpit, bumper).
- HUD: speedometer, times, progress bar and pace notes can be hidden; a key (F7) hides the whole HUD.
- Launcher: controller tab, window mode, profiles, notice when a new release is out.
- Alt+F4 (and the window's close button) quits the game the same way as the menu's Quit.
- In-game menu (F8, or Back + Start on a controller): field of view, cameras, HUD elements, draw
  distances, Quick Race class, unlocks, Alt+F4 and controller settings change while playing and are
  saved to CMR04Rewind.ini. While it is open the game gets no keyboard or controller input.
