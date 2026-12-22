#pragma once
struct IDirect3DDevice9;

namespace rw {

// The code of the open lobby and who is in it, at the top of the screen while no stage is being
// driven; during a race only when a player's link is in trouble.
void lobbyViewSetup(bool italian);
bool lobbyViewWanted();
void lobbyViewDraw(IDirect3DDevice9* device, int width, int height);  // states already set by draw()

}  // namespace rw
