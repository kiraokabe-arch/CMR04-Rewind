#pragma once
#include <string>

#include "config.h"

namespace rw {

const char* windowModeName(WindowMode m);

// Borderless / windowed: hooks the game's imports of Direct3DCreate9, CreateWindowExA,
// SetWindowLongA and SetWindowPos. width/height: the game resolution (0 if unknown).
// In any mode the Direct3D device is handed to what Rewind draws over the game (overlay.h).
// Returns false if the game does not import Direct3DCreate9.
bool installDisplay(void* gameModule, WindowMode mode, int width, int height, const std::wstring& logPath);

}  // namespace rw
