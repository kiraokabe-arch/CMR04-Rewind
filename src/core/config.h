#pragma once
#include <cstdint>
#include <string>

namespace rw {

// Quick Race car class: the game always passes 0 (4WD).
enum QuickRaceClass { kQrOriginal = -2, kQrRandom = -1, kQr4wd = 0, kQr2wd = 1, kQrGroupB = 2, kQrBonus = 3 };

// Xbox (XInput) controllers. The game only knows DirectInput, where Windows reports both
// triggers on one shared axis (pressing both cancels out) and no vibration. With this option
// the proxy hides those devices from the game and shows one virtual DirectInput gamepad per
// connected XInput controller instead:
//   left stick X/Y, right stick Rx/Ry, left trigger Z, right trigger Rz (separate axes),
//   buttons A B X Y LB RB Back Start LS RS, d-pad as POV; vibration from the game's force
//   feedback effects.
struct InputConfig {
    bool xinput = true;         // [Controller] XInput
    int deadzone = 8;           // [Controller] Deadzone, % of the left stick travel
    float steeringCurve = 1.0f; // [Controller] SteeringCurve, 1 = linear, up to 3 = finer near centre
    int triggerDeadzone = 4;    // [Controller] TriggerDeadzone, %
    // [Controller] TriggerRange: half = a released trigger sits at the centre of its axis and
    // pressing it moves to one end (left trigger up, right trigger down, like Windows' shared
    // trigger axis), which is what the game expects: it reads every axis as a deflection from the
    // centre, and for a gamepad takes the accelerator from the lower half and the brake from the
    // upper half. full = rest at the minimum (the controls menu then refuses the axes).
    bool triggersFromCentre = true;
    bool skipGameDeadzone = true;  // [Controller] SkipGameDeadzone: start past the game's own deadzones (axes 24%, pedals 25% more)
    int vibration = 50;         // [Controller] Vibration, % (0 = off)
    bool startPauses = true;    // [Controller] StartPauses: Start also acts as the Esc key
    int hudKey = 0x41;          // [HUD] HideKey: DirectInput code of the key that hides the HUD (F7), 0 = none
    uintptr_t hudFlag = 0;      // set at run time: the game's HUD switch
    // set at run time: the game's state machine and the states that draw a stage (a race); in
    // the other states (menus) the sticks need a firm push
    uintptr_t stateMachine = 0;
    uint8_t raceStates[32] = {};
    bool keyboardHooks = false; // set at run time: the in-game menu, the performance monitor or Alt+F4 read the keyboard
};

// Lobbies with a code and the community's list of matches (net/online.h).
struct OnlineConfig {
    bool enabled = true;    // [Online] Enabled
    bool community = true;  // [Online] Community: the game's Internet list shows the matches of cmr04.com
    std::wstring service = L"https://rewind-lobby.cmr04rewind.workers.dev";  // [Online] Service: address of the lobby service (online/worker.js)
};

// [Display] Window
enum class WindowMode { Fullscreen, Borderless, Windowed };

// Options from CMR04Rewind.ini. Defaults are the recommended setup; vanilla() turns everything off.
struct Config {
    int width = 0, height = 0;   // [Display] 0 = keep the resolution chosen in the game
    WindowMode window = WindowMode::Fullscreen;  // [Display] Window: fullscreen, borderless or windowed
    float fovAspect = 1.6f;      // [Camera] FieldOfView: aspect whose vertical view is kept, 0 = original
    bool widescreenHud = true;   // [Camera] WidescreenHud
    bool narrowText = true;      // [Camera] NarrowText: squeeze text too (off with pre-narrowed font files)
    float chaseDistance = 1.0f;  // [Camera] ChaseDistance: chase camera distance multiplier (0.6-2)
    float chaseHeight = 1.0f;    // [Camera] ChaseHeight: chase camera height multiplier (0.5-2.5)
    float fovChase = 0.0f, fovCockpit = 0.0f, fovBumper = 0.0f;  // [Camera] FovChase/FovCockpit/FovBumper: degrees added
    bool hudSpeedo = true, hudTime = true, hudBar = true, hudNotes = true;  // [HUD] Speedometer/TimeBox/ProgressBar/PaceNotes
    float grass = 240.0f;        // [Distance] Grass, metres (60 = original, max 240)
    float objects = 2.0f;        // [Distance] Objects, distance multiplier (1 = original, max 2)
    float detail = 1.5f;         // [Distance] Detail, high-detail distance multiplier (1 = original, max 1.5)
    bool splitVertical = true;   // [SplitScreen] Vertical
    bool splitThree = true;      // [SplitScreen] ThreeColumns (needs Vertical)
    bool arrowsTopRight = true;  // [SplitScreen] ArrowsTopRight
    bool unlockAll = false;      // [Gameplay] UnlockAll
    bool skipIntros = true;      // [Gameplay] SkipIntros: start at the title screen
    int quickRaceClass = kQrRandom;  // [Gameplay] QuickRaceClass
    bool fixFinishBox = true;    // [Fixes] FinishBoxPerPlayer
    bool altF4 = true;           // [Gameplay] AltF4: Alt+F4 (and closing the window) quits the game
    bool hdTextures = true;      // [Graphics] HdTextures: use the files of Rewind\HD in place of the game's own
    bool overlay = true;         // [Overlay] Enabled: in-game menu for the options that need no restart
    int overlayKey = 0x42;       // [Overlay] Key: DirectInput code of the key that opens it (F8)
    int monitor = 0;             // [Performance] Monitor: 0 off, 1 compact, 2 full (MonitorMode in overlay/perf.h)
    int monitorKey = 0x43;       // [Performance] Key: shows the next one (F9), 0 = none
    int monitorPosition = 0;     // [Performance] Position (MonitorPosition)
    uint32_t heapExtra = 0;      // set at run time: bytes the files of Rewind\HD need in the game's memory
    InputConfig input;           // [Controller]
    OnlineConfig online;         // [Online]
    bool log = true;             // [Debug] Log

    static Config load(const std::wstring& iniPath);
    static Config vanilla();
    std::string summary() const;
};

}  // namespace rw
