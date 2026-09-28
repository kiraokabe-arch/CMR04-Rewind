#include "live.h"

#include <cmath>

namespace rw {

namespace {
constexpr float kFovMain = 1.375f, kFovPlayer = 1.5f, kChaseHeight = 1.4f;

void putFloat(Memory& mem, uint32_t va, float v) {
    if (va) mem.write(va, &v, 4);
}

void putCode(Memory& mem, const LiveSites::Code& c, bool patched) {
    const std::vector<uint8_t>& b = patched ? c.patched : c.original;
    if (c.va && !b.empty()) mem.write(c.va, b.data(), b.size());
}
}  // namespace

float widenFov(float fov, double factor) { return float(2.0 * std::atan(std::tan(double(fov) / 2.0) * factor)); }

float fovPlus(float fov, float degrees) {
    double f = double(fov) + double(degrees) * 3.14159265358979 / 180.0;
    return float(f < 0.3 ? 0.3 : f > 2.9 ? 2.9 : f);
}

double fovFactor(int w, int h, float aspect) {
    if (aspect <= 0.0f || w <= 0 || h <= 0) return 1.0;
    double f = double(w) / double(h) / double(aspect);
    return f < 1.0 ? 1.0 : f;
}

double paneZoom(int w, int h, float aspect) {
    double screen = h > 0 ? double(w) / h : 4.0 / 3.0;
    double kept = fovFactor(w, h, aspect) > 1.0 ? double(aspect) : screen;  // what the full-screen camera shows
    return (4.0 / 3.0) / kept;
}

void applyLive(Memory& mem, const LiveSites& s, const Config& c) {
    if (s.fovChase) {
        double factor = fovFactor(s.screenW, s.screenH, c.fovAspect);
        float mainFov = widenFov(kFovMain, factor), playerFov = widenFov(kFovPlayer, factor);
        putFloat(mem, s.fovChase, fovPlus(mainFov, c.fovChase));
        putFloat(mem, s.fovBumper, fovPlus(mainFov, c.fovBumper));
        putFloat(mem, s.fovCockpit, fovPlus(mainFov, c.fovCockpit));
        putFloat(mem, s.fovAlt, mainFov);
        for (uint32_t i = 0; i < 4 && s.fovPlayer; ++i) putFloat(mem, s.fovPlayer + 4 * i, playerFov);
        double f = paneZoom(s.screenW, s.screenH, c.fovAspect);
        if (s.splitZoom) {
            float z[2] = {float(f), float(2.0 * f)};
            mem.write(s.splitZoom, z, sizeof z);
        }
        if (s.threeZoom) {
            float z[2] = {float(f), float(3.0 * f)};
            mem.write(s.threeZoom, z, sizeof z);
        }
    }
    if (s.chaseTable) {
        for (uint32_t i = 0; i < 12; ++i) {
            putFloat(mem, s.chaseTable + 12 * i + 4, kChaseHeight * c.chaseHeight);
            putFloat(mem, s.chaseTable + 12 * i + 8, s.chaseZ[i] * c.chaseDistance);
        }
    }
    const bool hudShown[4] = {c.hudSpeedo, c.hudTime, c.hudBar, c.hudNotes};
    for (int i = 0; i < 4; ++i) putCode(mem, s.hud[i], !hudShown[i]);
    if (s.grassRadius) {
        float r = c.grass;
        for (uint32_t push : s.grassPush)
            if (push) mem.write(push + 1, &r, 4);
        putFloat(mem, s.grassRadius, r);
    }
    if (s.objectsK) putFloat(mem, s.objectsK, 1.0f / (c.objects > 0.0f ? c.objects : 1.0f));
    if (s.detailMul) {
        bool on = c.detail > 1.0f;
        putFloat(mem, s.detailM, c.detail);
        uint32_t operand = on ? s.detailM : s.detailOriginal;
        putCode(mem, s.detailBranch, on);
        mem.write(s.detailMul + 2, &operand, 4);
    }
    if (s.quickRaceMode) {
        int32_t mode = c.quickRaceClass;
        mem.write(s.quickRaceMode, &mode, 4);
    }
    for (const LiveSites::Code& u : s.unlock) putCode(mem, u, c.unlockAll);
}

}  // namespace rw
