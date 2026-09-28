#pragma once
#include <cstdint>
#include <vector>

#include "config.h"
#include "engine/memory.h"

namespace rw {

// Where the features wrote the values the in-game menu can change while the game runs. Filled
// only when the menu is enabled: the features that support it are then installed even at their
// original values (where the patched code behaves exactly like the original).
struct LiveSites {
    // bytes switched between the original code and Rewind's version
    struct Code {
        uint32_t va = 0;
        std::vector<uint8_t> original, patched;
    };
    int screenW = 0, screenH = 0;
    // field of view: immediates of the chase and bumper views, cockpit table value, the other
    // 1.375 constant and the four per-player initial values
    uint32_t fovChase = 0, fovBumper = 0, fovCockpit = 0, fovAlt = 0, fovPlayer = 0;
    uint32_t splitZoom = 0, threeZoom = 0;  // {f, 2f} and {f, 3f}: split-screen pane zoom
    uint32_t chaseTable = 0;
    float chaseZ[12] = {};                  // original chase camera distances
    Code hud[4];                            // speedometer, time boxes, progress bar, pace notes
    uint32_t grassPush[4] = {}, grassRadius = 0;
    uint32_t objectsK = 0;
    Code detailBranch;                      // jne that skips the high-detail scale
    uint32_t detailMul = 0, detailOriginal = 0, detailM = 0;
    uint32_t quickRaceMode = 0;             // int: QuickRaceClass value read by the cave
    Code unlock[3];                         // car, stage, country checks
};

// Field of view helpers shared with the FieldOfView feature.
float widenFov(float fov, double factor);
float fovPlus(float fov, float degrees);  // extra horizontal degrees for one view, kept sane
double fovFactor(int screenW, int screenH, float aspect);
double paneZoom(int screenW, int screenH, float aspect);  // split-screen panes see a 4:3 view

// Writes the values of c to every recorded site.
void applyLive(Memory& mem, const LiveSites& s, const Config& c);

}  // namespace rw
