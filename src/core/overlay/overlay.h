#pragma once
#include <windows.h>

#include <string>

#include "../config.h"

struct IDirect3DDevice9;

namespace rw {

class Memory;
struct LiveSites;

// What Rewind draws over the game: the in-game menu for the options that need no restart and the
// performance monitor. mem/sites: where applyLive() writes (null without the menu);
// cfg: the options the game started with; altF4: the Alt+F4 hook is installed.
void setupOverlay(Memory* mem, LiveSites* sites, const Config& cfg, const std::wstring& iniPath, bool altF4);
bool overlayEnabled();  // there is something to draw or a key to wait for
bool menuEnabled();

// Direct3D device created by the game: everything is drawn at each Present.
// Returns whether ReShade was found: the interface is then kept out of its depth effects.
bool overlayAttach(IDirect3DDevice9* device);

// Called from the game's keyboard poll (once per frame) with the key states: opens and drives
// the menu (keyboard and Xbox controllers) and clears the keys the game must not see.
void overlayInput(BYTE* keys);
bool overlayOpen();
// Controller buttons still held from the menu are hidden from the game until released.
WORD overlayPadButtons(DWORD slot, WORD buttons);

}  // namespace rw
