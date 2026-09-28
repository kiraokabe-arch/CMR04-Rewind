#pragma once
#include "config.h"

namespace rw {

const char* windowModeName(WindowMode m);

// Borderless / windowed: hooks the game's imports of Direct3DCreate9, CreateWindowExA,
// SetWindowLongA and SetWindowPos. width/height: the game resolution (0 if unknown).
// Returns false if the game does not import Direct3DCreate9.
bool installWindowMode(void* gameModule, WindowMode mode, int width, int height);

}  // namespace rw
