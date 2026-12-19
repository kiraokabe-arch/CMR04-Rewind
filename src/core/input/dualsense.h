#pragma once
#include <windows.h>

#include <xinput.h>

namespace rw {

constexpr DWORD kDualSenseMax = 4;

// Looks for DualSense controllers (USB or Bluetooth) now and then every few seconds in the
// background, so one that was turned off comes back. Call outside the loader lock.
void dualSenseStart(void (*log)(const char* fmt, ...));
bool dualSenseConnected(DWORD index);
// The state in XInput terms: Cross = A, Circle = B, Square = X, Triangle = Y, Create = Back,
// Options = Start.
bool dualSenseRead(DWORD index, XINPUT_GAMEPAD& pad);
void dualSenseRumble(DWORD index, WORD heavy, WORD light);
// Waits a moment for the last rumble values to reach the controller.
void dualSenseFlush(DWORD index);
// True for the DirectInput product GUID (first field) of a controller opened here.
bool dualSenseOwnsProduct(DWORD productData1);

}  // namespace rw
