#pragma once
#include <string>

namespace rw {

// Quick Race car class: the game always passes 0 (4WD).
enum QuickRaceClass { kQrOriginal = -2, kQrRandom = -1, kQr4wd = 0, kQr2wd = 1, kQrGroupB = 2, kQrBonus = 3 };

// Options from CMR04Rewind.ini. Defaults are the recommended setup; vanilla() turns everything off.
struct Config {
    int width = 0, height = 0;   // [Display] 0 = keep the resolution chosen in the game
    float fovAspect = 1.6f;      // [Camera] FieldOfView: aspect whose vertical view is kept, 0 = original
    bool widescreenHud = true;   // [Camera] WidescreenHud
    bool narrowText = true;      // [Camera] NarrowText: squeeze text too (off with pre-narrowed font files)
    float grass = 240.0f;        // [Distance] Grass, metres (60 = original, max 240)
    float objects = 2.0f;        // [Distance] Objects, distance multiplier (1 = original, max 2)
    float detail = 1.5f;         // [Distance] Detail, high-detail distance multiplier (1 = original, max 1.5)
    bool splitVertical = true;   // [SplitScreen] Vertical
    bool splitThree = true;      // [SplitScreen] ThreeColumns (needs Vertical)
    bool arrowsTopRight = true;  // [SplitScreen] ArrowsTopRight
    bool unlockAll = false;      // [Gameplay] UnlockAll
    int quickRaceClass = kQrRandom;  // [Gameplay] QuickRaceClass
    bool fixFinishBox = true;    // [Fixes] FinishBoxPerPlayer
    bool log = true;             // [Debug] Log

    static Config load(const std::wstring& iniPath);
    static Config vanilla();
    std::string summary() const;
};

}  // namespace rw
