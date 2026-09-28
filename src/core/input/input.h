#pragma once
#include <windows.h>

#include <string>

#include "../config.h"

namespace rw {

// Called once in the game process before DirectInput is created.
void setupInput(const InputConfig& cfg, const std::wstring& logPath);

// Replaces *object (an IDirectInput8A created by the system DLL) with the Rewind wrapper.
void wrapDirectInput(REFIID iid, void** object);

}  // namespace rw
