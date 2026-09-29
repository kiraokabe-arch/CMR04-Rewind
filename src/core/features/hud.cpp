// Widescreen HUD. The HUD lives in a 640x480 space stretched over the screen, so on wide
// screens every element is stretched horizontally. With s = (4/3) / (W/H):
//  - the reference width 640 used when sprites and text are expanded to pixels becomes 640*s,
//    so they keep their proportions around their anchor points;
//  - in the single-player layout, sizes and offsets inside the speedometer shrink by s,
//    left-anchored boxes keep a margin scaled by s, right-anchored ones stay against the right
//    edge, and the progress bar (drawn in a space as wide as 480*W/H) spans the whole screen.
#include <cmath>
#include <cstdio>

#include "../engine/patch.h"
#include "../engine/scan.h"
#include "features.h"

namespace rw {

namespace {

enum class Rule { Size, Left, Right, BarEnd, Dial };
struct Field {
    uint32_t off;
    int32_t original;
    Rule rule;
    int32_t at21x9;  // Dial: value that looks right at s = 9/16 (64:27)
};

// Fields of the single-player layout that depend on the aspect ratio (others are heights,
// vertical positions or already anchored correctly). The speedometer items do not follow a
// simple rule (text and sprites are anchored differently inside the dial), so they use a
// placement tuned at 64:27, interpolated between 4:3 and that aspect: AuToMaNiAk005's
// widescreen fix values, except the gear digit, re-tuned for the original fonts (42).
const Field kMainLayout[] = {
    {0x20, 90, Rule::Dial, 46},  {0x2c, 62, Rule::Dial, 42}, {0x34, 65, Rule::Dial, 36}, {0x3c, 128, Rule::Size, 0},  // needle, gear, info box
    {0x44, 27, Rule::Dial, 15},  {0x4c, 16, Rule::Size, 0},  {0x54, 38, Rule::Dial, 22}, {0x5c, 16, Rule::Size, 0},   // LEDs
    {0x64, 60, Rule::Dial, 60},  {0x6c, -5, Rule::Dial, -8}, {0x74, -3, Rule::Dial, -7},                              // shift, speed, units
    {0x7c, 54, Rule::Left, 0},   {0x84, 82, Rule::Size, 0},                                                           // time box
    {0x8c, 503, Rule::Right, 0}, {0x94, 82, Rule::Size, 0},                                                           // split box
    {0xa4, 586, Rule::BarEnd, 0},                                                                                     // progress bar end
    {0xac, 54, Rule::Left, 0},   {0xb4, 82, Rule::Size, 0},                                                           // time caption
    {0xbc, 503, Rule::Right, 0}, {0xc4, 82, Rule::Size, 0},                                                           // split caption
    {0xdc, 514, Rule::Right, 0}, {0xe4, 514, Rule::Right, 0}, {0xec, 514, Rule::Right, 0},                            // right column
};

int32_t apply(const Field& f, double s, double aspect) {
    double v = f.original;
    switch (f.rule) {
    case Rule::Size:
    case Rule::Left: v = v * s; break;
    case Rule::Right: v = 640.0 - (640.0 - v) * s; break;
    case Rule::BarEnd: v = 480.0 * aspect - (640.0 - v); break;
    case Rule::Dial: v = v + (f.at21x9 - v) * (1.0 - s) / (1.0 - 9.0 / 16.0); break;
    }
    return int32_t(std::lround(v));
}

}  // namespace

// Progress bar end for a layout whose bar should span the full screen width.
int32_t fullWidthBarEnd(double aspect) { return int32_t(std::lround(480.0 * aspect - 54.0)); }

bool featureWidescreenHud(Context& ctx) {
    if (!ctx.cfg.widescreenHud) {
        ctx.log.line("  %-22s off", "WidescreenHud");
        return false;
    }
    Tx tx(ctx, "WidescreenHud");
    if (ctx.screenW <= 0 || ctx.screenH <= 0) {
        tx.fail("screen resolution unknown");
        return tx.commit();
    }
    double aspect = double(ctx.screenW) / ctx.screenH, s = (4.0 / 3.0) / aspect;
    if (s >= 0.999) {
        ctx.log.line("  %-22s not needed at %dx%d", "WidescreenHud", ctx.screenW, ctx.screenH);
        return false;
    }
    uint32_t width = tx.sym("g_hud_width"), layout = tx.sym("t_layout_main"), scaleX = tx.sym("g_pixel_scale_x");
    if (tx.failed()) return tx.commit();
    tx.writeFloat(width, float(640.0 * s));
    // The game also multiplies its pixels-per-unit by the same 640 to get the screen width for
    // full-screen rectangles (text clipping on the results screens, menu viewports, fades). Those
    // keep 640, or everything right of 640*s is cut off (e.g. the previous best times).
    uint32_t fullWidth = tx.allocData(4);
    float w640 = 640.0f;
    tx.mem().write(fullWidth, &w640, 4);
    int fullWidthSites = 0;
    for (const char* between : {"", "89 44 24 10", "0b c1"}) {  // instructions the compiler put in between
        char text[96];
        std::snprintf(text, sizeof text, "d9 05 %s %s d8 0d %s", toHex(reinterpret_cast<uint8_t*>(&scaleX), 4).c_str(),
                      between, toHex(reinterpret_cast<uint8_t*>(&width), 4).c_str());
        Pattern p;
        p.parse(text);
        for (uint32_t va : findAll(tx.mem(), p, 16)) {
            tx.replaceDword(va + uint32_t(p.size()) - 6, 6, width, fullWidth);
            ++fullWidthSites;
        }
    }
    int changed = 0;
    for (const Field& f : kMainLayout) {
        int32_t cur = layout ? tx.mem().get<int32_t>(layout + f.off) : 0;
        if (cur != f.original) ++changed;  // another widescreen patch was applied to this file
        tx.writeU32(layout + f.off, uint32_t(apply(f, s, aspect)));
    }
    if (tx.commit()) {
        ctx.log.line("  %-22s scale %.4f, full screen width at %d sites%s", "", s, fullWidthSites,
                     changed ? " (replaced values of an earlier widescreen patch)" : "");
        return true;
    }
    return false;
}

}  // namespace rw
