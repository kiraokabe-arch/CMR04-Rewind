#pragma once

struct IDirect3DDevice9;
struct IDirect3DSurface9;

namespace rw {

// Depth effects of ReShade (depth of field, haze) work on the finished picture: what the game
// writes over the sky is as far away as the sky for them, and comes out blurred. When ReShade is
// there, the HUD, the menus and what Rewind draws get a depth of 0 at the end of each frame, the
// mark of an interface that these effects leave sharp. Nothing changes without ReShade.

// At the creation of the device, when ReShade is already loaded. Returns whether it is there.
bool uiDepthAttach(IDirect3DDevice9* device);
// At Present: marks the 2D elements the game has drawn in this frame, and forgets them.
void uiDepthWrite(IDirect3DDevice9* device, IDirect3DSurface9* depth);
// The depth buffer of the picture, if it has to be marked; the caller releases it.
IDirect3DSurface9* uiDepthSurface(IDirect3DDevice9* device, IDirect3DSurface9* back);
// Before a Reset, which fails while textures of the game are held.
void uiDepthForget();

}  // namespace rw
