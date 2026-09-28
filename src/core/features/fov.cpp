// Hor+ field of view. The game keeps the horizontal FOV (1.375 rad) and derives the vertical
// one from the screen aspect, so wide screens lose vertical view. Every camera FOV constant is
// widened so the vertical view matches what an `A`-aspect screen would show:
//   new = 2 * atan(tan(old / 2) * (W / H) / A)
// Never narrower than the original (screens narrower than A keep the original FOV).
#include <cmath>

#include "../engine/patch.h"
#include "features.h"

namespace rw {

namespace {
constexpr float kFovMain = 1.375f;    // chase and most cameras
constexpr float kFovPlayer = 1.5f;    // per-player initial value (4 entries)

float widen(float fov, double factor) { return float(2.0 * std::atan(std::tan(double(fov) / 2.0) * factor)); }

// extra horizontal degrees chosen for one view, kept within a sane range
float plus(float fov, float degrees) {
    double f = double(fov) + double(degrees) * 3.14159265358979 / 180.0;
    return float(f < 0.3 ? 0.3 : f > 2.9 ? 2.9 : f);
}
}  // namespace

bool featureFov(Context& ctx) {
    Tx tx(ctx, "FieldOfView");
    const Config& c = ctx.cfg;
    bool perView = c.fovChase != 0.0f || c.fovCockpit != 0.0f || c.fovBumper != 0.0f;
    if (c.fovAspect <= 0.0f && !perView) {
        ctx.log.line("  %-22s off", "FieldOfView");
        return false;
    }
    if (ctx.screenW <= 0 || ctx.screenH <= 0) {
        tx.fail("screen resolution unknown");
        return tx.commit();
    }
    double factor = c.fovAspect > 0.0f ? double(ctx.screenW) / double(ctx.screenH) / double(c.fovAspect) : 1.0;
    if (factor < 1.0) factor = 1.0;
    float mainFov = widen(kFovMain, factor), playerFov = widen(kFovPlayer, factor);

    uint32_t a = tx.sym("site_fov_imm_a"), b = tx.sym("site_fov_imm_b");
    uint32_t table = tx.sym("g_fov_table"), alt = tx.sym("g_fov_alt"), player = tx.sym("g_fov_player");
    // camera types: 0 chase (immediate a), 1 cockpit (table), 2 bumper (immediate b)
    tx.writeFloat(a + 4, plus(mainFov, c.fovChase));
    tx.writeFloat(b + 4, plus(mainFov, c.fovBumper));
    tx.expect(a, "c7 44 24 14");
    tx.expect(b, "c7 44 24 14");
    tx.writeFloat(table, plus(mainFov, c.fovCockpit));
    tx.writeFloat(alt, mainFov);
    for (int i = 0; i < 4; ++i) tx.writeFloat(player + 4 * i, playerFov);
    if (tx.commit()) {
        if (factor > 1.0) ctx.fovAspect = ctx.cfg.fovAspect;
        ctx.log.line("  %-22s %.1f deg horizontal (was 78.8), %dx%d, keeps the vertical view of %.3f:1", "", mainFov * 57.29578f,
                     ctx.screenW, ctx.screenH, c.fovAspect);
        if (perView)
            ctx.log.line("  %-22s chase %+.0f, cockpit %+.0f, bumper %+.0f deg", "", c.fovChase, c.fovCockpit, c.fovBumper);
        return true;
    }
    return false;
}

}  // namespace rw
