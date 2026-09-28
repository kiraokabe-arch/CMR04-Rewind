// Chase camera placement and HUD elements.
#include "../engine/patch.h"
#include "../engine/scan.h"
#include "../live.h"
#include "features.h"

namespace rw {

namespace {
constexpr int kChaseEntries = 12;  // (x, height, -distance) pairs the game blends by speed and player count
constexpr float kChaseHeight = 1.4f;
}  // namespace

// The chase camera sits at one of 12 offsets from the car (height 1.4 m, 4.6-6.5 m behind),
// blended by speed. Distance and height are scaled; the side offset stays 0.
bool featureChaseCamera(Context& ctx) {
    const Config& c = ctx.cfg;
    if (c.chaseDistance == 1.0f && c.chaseHeight == 1.0f && !ctx.live) {
        ctx.log.line("  %-22s off", "ChaseCamera");
        return false;
    }
    Tx tx(ctx, "ChaseCamera");
    uint32_t table = tx.sym("t_chase_offsets");
    if (tx.failed()) return tx.commit();
    float original[kChaseEntries] = {};
    for (int i = 0; i < kChaseEntries; ++i) {
        uint32_t e = table + 12 * uint32_t(i);
        float x = tx.mem().get<float>(e), y = tx.mem().get<float>(e + 4), z = tx.mem().get<float>(e + 8);
        if (x != 0.0f || y != kChaseHeight || z > -4.0f || z < -7.0f) {
            tx.fail("unexpected chase camera table");
            break;
        }
        original[i] = z;
        tx.writeFloat(e + 4, y * c.chaseHeight);
        tx.writeFloat(e + 8, z * c.chaseDistance);
    }
    if (tx.commit()) {
        ctx.log.line("  %-22s distance x%.2f, height x%.2f", "", c.chaseDistance, c.chaseHeight);
        if (ctx.live) {
            ctx.live->chaseTable = table;
            for (int i = 0; i < kChaseEntries; ++i) ctx.live->chaseZ[i] = original[i];
        }
        return true;
    }
    return false;
}

// HUD elements switched off return straight away from their draw function.
bool featureHudElements(Context& ctx) {
    const Config& c = ctx.cfg;
    if (c.hudSpeedo && c.hudTime && c.hudBar && c.hudNotes && !ctx.live) {
        ctx.log.line("  %-22s all shown", "HudElements");
        return false;
    }
    Tx tx(ctx, "HudElements");
    struct Part {
        bool shown;
        const char* sym;
        const char* ret;
        const char* start;
    } parts[] = {
        {c.hudSpeedo, "fn_hud_speedo", "c2 08 00", "55 8b ec"},
        {c.hudTime, "fn_hud_time", "c2 0c 00", "83 ec 44"},
        {c.hudBar, "fn_hud_bar", "c2 08 00", "8b 44 24"},
        {c.hudNotes, "fn_hud_notes", "c2 08 00", "55 8b ec"},
    };
    LiveSites::Code codes[4];
    for (int i = 0; i < 4; ++i) {
        const Part& p = parts[i];
        uint32_t fn = tx.sym(p.sym);
        if (!tx.expect(fn, p.start)) continue;
        codes[i].va = fn;
        parseHex(p.ret, codes[i].patched);
        codes[i].original.resize(codes[i].patched.size());
        tx.mem().read(fn, codes[i].original.data(), codes[i].original.size());
        if (!p.shown) tx.write(fn, codes[i].patched);
    }
    if (tx.commit()) {
        if (ctx.live)
            for (int i = 0; i < 4; ++i) ctx.live->hud[i] = codes[i];
        ctx.log.line("  %-22s hidden:%s%s%s%s", "", c.hudSpeedo ? "" : " speedometer", c.hudTime ? "" : " time",
                     c.hudBar ? "" : " progress bar", c.hudNotes ? "" : " pace notes");
        return true;
    }
    return false;
}

}  // namespace rw
