#pragma once
#include <cstdint>

struct IDirect3DDevice9;

namespace rw {

// [Performance] Monitor and Position
enum MonitorMode { kMonitorOff = 0, kMonitorCompact = 1, kMonitorFull = 2 };
enum MonitorPosition { kPosAuto = 0, kPosTopLeft = 1, kPosTopRight = 2, kPosBottomLeft = 3, kPosBottomRight = 4 };

// Performance monitor drawn over the game: frame rate, 1% low, frame time graph, load of the PC.
void perfSet(int mode, int position, bool italian);
int perfMode();
// The panel takes the left side of the screen, where the in-game menu would go.
bool perfOnLeft();

// Once per frame, at the same point of Present: measures the time since the last call.
void perfFrame();
// Draws the panel. The caller has set the render states: no depth, no shader, XYZRHW vertices
// with colour and one texture, blending of premultiplied colours (ONE, INVSRCALPHA).
void perfDraw(IDirect3DDevice9* device, int width, int height);

// For the test tool: adds a frame time (ms) by hand.
void perfRecord(float ms);

// Vertex of everything the overlay draws.
struct OverlayVertex {
    float x, y, z, rhw;
    uint32_t color;
    float u, v;
};

}  // namespace rw
