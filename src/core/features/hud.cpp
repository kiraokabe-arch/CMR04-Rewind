// Widescreen HUD. The HUD lives in a 640x480 space stretched over the screen, so on wide
// screens every element is stretched horizontally. With s = (4/3) / (W/H):
//  - the reference width 640 used when sprites and text are expanded to pixels becomes 640*s,
//    so they keep their proportions around their anchor points;
//  - in the single-player layout, sizes and offsets inside the speedometer shrink by s,
//    left-anchored boxes keep a margin scaled by s, right-anchored ones stay against the right
//    edge, and the progress bar (drawn in a space as wide as 480*W/H) spans the whole screen.
#include <cmath>

#include "../engine/patch.h"
#include "features.h"

namespace rw {

namespace {

enum class Rule { Size, Offset, Left, Right, BarEnd };
struct Field {
    uint32_t off;
    int32_t original;
    Rule rule;
};

// Fields of the single-player layout that depend on the aspect ratio (others are heights,
// vertical positions or already anchored correctly).
const Field kMainLayout[] = {
    {0x20, 90, Rule::Offset},  {0x2c, 62, Rule::Offset}, {0x34, 65, Rule::Offset}, {0x3c, 128, Rule::Size},  // needle, gear, info box
    {0x44, 27, Rule::Offset},  {0x4c, 16, Rule::Size},   {0x54, 38, Rule::Offset}, {0x5c, 16, Rule::Size},   // LEDs
    {0x64, 60, Rule::Offset},  {0x6c, -5, Rule::Offset}, {0x74, -3, Rule::Offset},                          // shift, speed, units
    {0x7c, 54, Rule::Left},    {0x84, 82, Rule::Size},                                                      // time box
    {0x8c, 503, Rule::Right},  {0x94, 82, Rule::Size},                                                      // split box
    {0xa4, 586, Rule::BarEnd},                                                                              // progress bar end
    {0xac, 54, Rule::Left},    {0xb4, 82, Rule::Size},                                                      // time caption
    {0xbc, 503, Rule::Right},  {0xc4, 82, Rule::Size},                                                      // split caption
    {0xdc, 514, Rule::Right},  {0xe4, 514, Rule::Right}, {0xec, 514, Rule::Right},                          // right column
};

int32_t apply(const Field& f, double s, double aspect) {
    double v = f.original;
    switch (f.rule) {
    case Rule::Size:
    case Rule::Offset:
    case Rule::Left: v = v * s; break;
    case Rule::Right: v = 640.0 - (640.0 - v) * s; break;
    case Rule::BarEnd: v = 480.0 * aspect - (640.0 - v); break;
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
    uint32_t width = tx.sym("g_hud_width"), layout = tx.sym("t_layout_main");
    tx.writeFloat(width, float(640.0 * s));
    int changed = 0;
    for (const Field& f : kMainLayout) {
        int32_t cur = layout ? tx.mem().get<int32_t>(layout + f.off) : 0;
        if (cur != f.original) ++changed;  // another widescreen patch was applied to this file
        tx.writeU32(layout + f.off, uint32_t(apply(f, s, aspect)));
    }
    if (tx.commit()) {
        ctx.log.line("  %-22s scale %.4f%s", "", s, changed ? " (replaced values of an earlier widescreen patch)" : "");
        return true;
    }
    return false;
}

}  // namespace rw
