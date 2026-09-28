#pragma once
#include "config.h"
#include "engine/memory.h"
#include "log.h"

namespace rw {

constexpr const char* kVersion = "0.1.0-dev";

struct RunResult {
    bool compatible = false;  // enough signatures matched to call this a CMR04 executable
    size_t signatures = 0, missing = 0;
    int applied = 0, skipped = 0;
};

// Resolves all signatures on the untouched image, then applies the features selected in cfg.
// screenW/H is the resolution the game will run at (0 if unknown: resolution-dependent
// features are then skipped). live: set when the in-game menu is enabled (see LiveSites).
RunResult run(Memory& mem, const Config& cfg, Log& log, int screenW, int screenH, struct LiveSites* live = nullptr);

}  // namespace rw
