#pragma once
#include <cstdint>

struct HWND__;

namespace rw {

// Alt+F4. The game's window procedure swallows WM_CLOSE: it only quits from its own menu, which
// sets a flag the main loop checks every frame. The window class is registered with a wrapper
// that answers WM_CLOSE the way the menu does, so the game shuts down normally.
// quitFlag/restartFlag: addresses of the game's flags. Returns false if the import is missing.
bool installQuit(void* gameModule, uint32_t quitFlag, uint32_t restartFlag, bool enabled);
void setAltF4(bool enabled);
bool altF4Enabled();
// Asks the game window to close (Alt+F4 seen on the DirectInput keyboard, which in exclusive
// mode keeps the key from Windows).
void requestQuit();
HWND__* gameWindow();

}  // namespace rw
