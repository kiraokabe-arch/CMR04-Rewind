#pragma once
#include <windows.h>

#include <string>

#include "../config.h"

namespace rw {

// Controllers shown to the game: 4 XInput slots, then up to 4 DualSense.
constexpr DWORD kPadSlots = 8;

// Called once in the game process before DirectInput is created.
void setupInput(const InputConfig& cfg, const std::wstring& logPath);

// Replaces *object (an IDirectInput8A created by the system DLL) with the Rewind wrapper.
void wrapDirectInput(REFIID iid, void** object);

// Options the controller layer uses while the game runs (the in-game menu changes them).
InputConfig& liveInput();
// Whether a stage is on the screen; true also when the game's states are not known.
bool gameInRace();
// Buttons and left stick of a controller (XInput is loaded on first use).
bool readPad(DWORD slot, WORD& buttons, SHORT& lx, SHORT& ly);

}  // namespace rw
