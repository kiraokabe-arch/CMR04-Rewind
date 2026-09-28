#pragma once
#include "config.h"

namespace rw {

const char* windowModeName(WindowMode m);

// Borderless / windowed: hooks the game's imports of Direct3DCreate9, CreateWindowExA,
// SetWindowLongA and SetWindowPos. width/height: the game resolution (0 if unknown).
// overlay: hands the Direct3D device to the in-game menu (in any mode).
// Returns false if the game does not import Direct3DCreate9.
bool installDisplay(void* gameModule, WindowMode mode, int width, int height, bool overlay);

}  // namespace rw
