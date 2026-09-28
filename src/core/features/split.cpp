// Split screen for wide monitors.
//
// Two players: the game already contains the Xbox 16:9 vertical split (left/right halves);
// on PC the "TV mode" stub always answers 4:3, so the viewport and HUD selectors pick the
// top/bottom halves. The selectors and the multiplayer-only TV-mode checks are switched to the
// vertical split, each half gets the vertical view of a 4:3 screen, and the multiplayer HUD
// layout is adjusted (full-width progress bar, co-driver arrows top right, centred countdown
// and finishing-position box).
//
// Three players: three columns instead of quadrants with an empty one. Three extra viewports
// and HUD rectangles are created with the others and destroyed with them.
#include <cmath>
#include <cstring>

#include "../engine/patch.h"
#include "../live.h"
#include "features.h"

namespace rw {

int32_t fullWidthBarEnd(double aspect);  // hud.cpp

namespace {

// Reference-build addresses of the anchors, to express sites as distances from them.
constexpr uint32_t kVpArgs = 0x477820, kVpShutdown = 0x477780, kVpForPlayer = 0x478040, kRectForPlayer = 0x478150,
                   kVpInit = 0x478200, kOsdInit = 0x48b0e0, kBar = 0x4743e0, kMpHud = 0x4886e1, kClock = 0x485d60,
                   kFinishDraw = 0x4d43a0;
constexpr uint32_t kMpLayoutSize = 0xa8, kVerticalLayout = 2;

void expectU32(Tx& tx, uint32_t va, uint32_t v) {
    if (tx.failed() || !va) return;
    if (tx.mem().get<uint32_t>(va) != v) {
        char b[80];
        snprintf(b, sizeof b, "unexpected value %d at %08x (expected %d)", int(tx.mem().get<uint32_t>(va)), va, int(v));
        tx.fail(b);
    }
}

// call TVMODE -> mov eax, 2 (the Xbox 16:9 answer that selects the vertical split variants)
void forceTvMode(Tx& tx, uint32_t site, uint32_t tvmode) {
    if (!tx.expect(site, "e8 ?? ?? ?? ??")) return;
    if (branchTarget(tx.mem(), site) != tvmode) {
        tx.fail("expected a TV-mode call");
        return;
    }
    tx.writeHex(site, "b8 02 00 00 00");
}

// Start countdown x ([esi] holds the full-screen x): 1 player unchanged, 2 and 4 players centred
// in a 320-wide pane, 3 players 42 in a 213-wide column when three columns are active.
void writeClock(Tx& tx, uint32_t site, uint32_t nplayers, bool three) {
    Asm a(site);
    a.call(nplayers).hex("8b c8 8b 06 83 f9 01").jshort(0x76, "end");
    if (three) a.hex("83 f9 03").jshort(0x75, "half").hex("b8 2a 00 00 00").jshort(0xeb, "end");
    a.label("half").hex("d1 e8 83 e8 22");
    while (a.size() < 35) a.hex("90");
    a.label("end");
    std::string err;
    if (!a.finish(err) || a.size() != 35) {
        tx.fail("countdown patch: " + err);
        return;
    }
    tx.write(site, a.bytes());
}

// Finishing-position box centre (esi = players): 320 alone, 160 in halves/quadrants,
// 107 in a third of the screen.
void writeFinishBox(Tx& tx, uint32_t site, bool three) {
    Asm a(site);
    a.hex("8b c6 be 40 01 00 00 83 f8 01").jshort(0x76, "end").hex("be a0 00 00 00");
    if (three) a.hex("83 f8 03").jshort(0x75, "end").hex("be 6b 00 00 00");
    a.label("end");
    std::string err;
    if (!a.finish(err) || a.size() > 43) {
        tx.fail("finish box patch: " + err);
        return;
    }
    std::vector<uint8_t> b = a.bytes();
    b.resize(43, 0x90);
    tx.write(site, b);
}

// Zoom factor that gives each pane the vertical view of a 4:3 screen.
double paneZoom(const Context& ctx) {
    double aspect = double(ctx.screenW) / ctx.screenH;
    double kept = ctx.fovAspect > 0.0 ? ctx.fovAspect : aspect;  // what the full-screen camera shows
    return (4.0 / 3.0) / kept;
}

}  // namespace

bool featureSplitVertical(Context& ctx) {
    if (!ctx.cfg.splitVertical) {
        ctx.log.line("  %-22s off", "SplitScreenVertical");
        return false;
    }
    Tx tx(ctx, "SplitScreenVertical");
    if (ctx.screenW <= 0 || ctx.screenH <= 0) {
        tx.fail("screen resolution unknown");
        return tx.commit();
    }
    uint32_t tv = tx.sym("fn_tvmode"), nplayers = tx.sym("fn_nplayers"), setargs = tx.sym("fn_vp_setargs");
    uint32_t vpArgs = tx.sym("fn_vp_args"), vpFor = tx.sym("fn_vp_for_player"), rectFor = tx.sym("fn_rect_for_player");
    uint32_t vpLeft = tx.sym("g_vp_left"), vpRight = tx.sym("g_vp_right"), osdInit = tx.sym("fn_osd_init");
    uint32_t bar = tx.sym("fn_bar"), mphud = tx.sym("site_mphud"), clock = tx.sym("fn_start_clock");
    uint32_t finishDraw = tx.sym("fn_finish_draw"), layouts = tx.sym("t_layout_mp");
    uint32_t hudCentre = tx.sym("site_tv_hud_centre"), timebox = tx.sym("site_tv_timebox");
    uint32_t splitbox = tx.sym("site_tv_splitbox");
    uint32_t zoom = tx.allocData(8), cave = tx.allocCode(64);
    if (tx.failed()) return tx.commit();

    // viewport and HUD rectangle selectors: left/right halves
    tx.writeHex(Tx::at(vpFor, kVpForPlayer, 0x478049), "bf 00 00 00 00", "bf 01 00 00 00");
    tx.writeHex(Tx::at(rectFor, kRectForPlayer, 0x478159), "be 00 00 00 00", "be 01 00 00 00");
    // TV-mode checks reached only with two or more players
    forceTvMode(tx, Tx::at(bar, kBar, 0x47442d), tv);         // divider bar vertical
    forceTvMode(tx, hudCentre, tv);                           // HUD elements centred in the pane
    forceTvMode(tx, mphud, tv);                               // multiplayer HUD offsets
    forceTvMode(tx, Tx::at(mphud, kMpHud, 0x488930), tv);     //   and spacing
    forceTvMode(tx, Tx::at(osdInit, kOsdInit, 0x48b10b), tv); // layout 2 = vertical split
    forceTvMode(tx, timebox, tv);                             // time box centred at the top
    forceTvMode(tx, splitbox, tv);                            // split boxes: player 1 left, player 2 right

    // each half sees what a 4:3 screen shows: args (2f, f*W/H) instead of (2, W/H)
    double f = paneZoom(ctx);
    float consts[2] = {float(f), float(2.0 * f)};
    tx.mem().write(zoom, consts, sizeof consts);
    uint32_t site = Tx::at(vpArgs, kVpArgs, 0x477932), back = Tx::at(vpArgs, kVpArgs, 0x47795c);
    if (tx.expect(site, "d9 44 24 10 8b 0d ?? ?? ?? ?? dc c0 57 d9 5c 24 14 8b 5c 24 14 53 51 e8 ?? ?? ?? ?? "
                        "8b 15 ?? ?? ?? ?? 57 53 52 e8 ?? ?? ?? ??")) {
        if (tx.mem().get<uint32_t>(site + 6) != vpLeft || tx.mem().get<uint32_t>(site + 30) != vpRight ||
            branchTarget(tx.mem(), site + 23) != setargs)
            tx.fail("unexpected split viewport code");
    }
    Asm a(cave);
    a.hex("57 d9 04 24 d8 0d").dd(zoom).hex("d9 1c 24 5f 8b 1d").dd(zoom + 4);  // edi = f*argY, ebx = 2f
    a.hex("57 53 ff 35").dd(vpLeft).call(setargs);
    a.hex("57 53 ff 35").dd(vpRight).call(setargs);
    a.jmp(back);
    tx.emit(a, 64);
    tx.hook(site, 42, 0xe9, cave);

    // multiplayer layout 2 (vertical split): progress bar across the whole screen
    uint32_t lay = layouts + kVerticalLayout * kMpLayoutSize;
    expectU32(tx, lay + 0x70, 586);
    tx.writeU32(lay + 0x70, uint32_t(fullWidthBarEnd(double(ctx.screenW) / ctx.screenH)));
    if (ctx.cfg.arrowsTopRight) {
        // co-driver arrows top right of the 320-wide pane, right margin like the speedometer (18)
        expectU32(tx, lay + 0x98, 128);
        expectU32(tx, lay + 0xa0, 54);
        for (uint32_t o : {0x98u, 0xa0u}) tx.writeU32(lay + o, 320 - 18 - 70);
        for (uint32_t o : {0x9cu, 0xa4u}) tx.writeU32(lay + o, 75);
    }
    // countdown and finishing-position box centred in each pane
    uint32_t clockSite = Tx::at(clock, kClock, 0x485e1e);
    if (tx.expect(clockSite, "e8 ?? ?? ?? ?? 83 f8 02 77 12 85 ff 74 0a e8 ?? ?? ?? ?? 83 f8 02 74 04 8b 06 eb 07 8b 06 "
                             "d1 e8 83 e8 22"))
        writeClock(tx, clockSite, nplayers, false);
    uint32_t boxSite = Tx::at(finishDraw, kFinishDraw, 0x4d43dc);
    if (tx.expect(boxSite, "e8 ?? ?? ?? ?? 83 f8 01 74 0c 83 fe 01 76 07 be a0 00 00 00 eb 15 b8 02 00 00 00 3b c6 "
                           "1b f6 81 e6 60 ff ff ff 81 c6 40 01 00 00"))
        writeFinishBox(tx, boxSite, false);

    if (tx.commit()) {
        ctx.splitVertical = true;
        if (ctx.live) ctx.live->splitZoom = zoom;
        ctx.log.line("  %-22s pane zoom %.4f", "", f);
        return true;
    }
    return false;
}

bool featureSplitThree(Context& ctx) {
    if (!ctx.cfg.splitThree) {
        ctx.log.line("  %-22s off", "SplitScreenThree");
        return false;
    }
    Tx tx(ctx, "SplitScreenThree");
    if (!ctx.splitVertical) {
        tx.fail("needs SplitScreenVertical");
        return tx.commit();
    }
    uint32_t nplayers = tx.sym("fn_nplayers"), scrW = tx.sym("fn_screen_w"), scrH = tx.sym("fn_screen_h");
    uint32_t create = tx.sym("fn_vp_create"), set = tx.sym("fn_vp_set"), setargs = tx.sym("fn_vp_setargs");
    uint32_t destroy = tx.sym("fn_vp_destroy"), vpArgs = tx.sym("fn_vp_args"), vpInit = tx.sym("fn_vp_init");
    uint32_t vpFor = tx.sym("fn_vp_for_player"), rectFor = tx.sym("fn_rect_for_player");
    uint32_t shutdown = tx.sym("fn_vp_shutdown"), osdInit = tx.sym("fn_osd_init"), mpLayoutPtr = tx.sym("g_osd_mp_layout");
    uint32_t layouts = tx.sym("t_layout_mp"), bar = tx.sym("fn_bar"), barWidth = tx.sym("g_bar_width");
    uint32_t half = tx.sym("g_half"), drawQuad = tx.sym("fn_draw_quad"), splitBoxes = tx.sym("site_split_boxes");
    uint32_t mapSite = tx.sym("site_map_enable"), mapEnabled = tx.sym("g_map_enabled"), mphud = tx.sym("site_mphud");
    uint32_t clock = tx.sym("fn_start_clock"), finishDraw = tx.sym("fn_finish_draw");
    // VP3[3] viewports, RECT3[3] HUD rectangles {x, y, w, h}, constants {f, 3f, 1/3, 2/3}, layout
    uint32_t vp3 = tx.allocData(12), rect3 = tx.allocData(48), k = tx.allocData(16), layout3 = tx.allocData(kMpLayoutSize);
    uint32_t cave = tx.allocCode(1024);
    if (tx.failed()) return tx.commit();
    double f = paneZoom(ctx);
    float consts[4] = {float(f), float(3.0 * f), float(1.0 / 3.0), float(2.0 / 3.0)};
    tx.mem().write(k, consts, sizeof consts);
    const uint32_t kF = k, k3F = k + 4, kT1 = k + 8, kT2 = k + 12;

    uint32_t initSite = Tx::at(vpInit, kVpInit, 0x478398);
    uint32_t selSite = Tx::at(vpFor, kVpForPlayer, 0x4780d0), rselSite = Tx::at(rectFor, kRectForPlayer, 0x4781ba);
    uint32_t laySite = Tx::at(osdInit, kOsdInit, 0x48b164), barSite = Tx::at(bar, kBar, 0x4744a8);
    uint32_t shutSite = Tx::at(shutdown, kVpShutdown, 0x477818);
    tx.expect(initSite, "e8 ?? ?? ?? ??");
    if (branchTarget(tx.mem(), initSite) != vpArgs) tx.fail("unexpected viewport init call");
    tx.expect(selSite, "8a 44 24 0c 84 c0");
    tx.expect(rselSite, "8a 44 24 0c 84 c0");
    tx.expect(laySite, "e8 ?? ?? ?? ??");
    uint32_t osdApply = branchTarget(tx.mem(), laySite);
    tx.expect(splitBoxes, "e8 ?? ?? ?? ?? 83 f8 02 76 ??");
    tx.expect(barSite, "e8 ?? ?? ?? ?? 83 f8 02 77 08");
    tx.expect(shutSite, "c3 cc cc cc cc");
    uint32_t boxesDone = branchTarget(tx.mem(), splitBoxes + 8);
    if (tx.failed()) return tx.commit();

    Asm a(cave);
    // INIT: after the original viewports, three columns W/3 wide (last one takes the remainder)
    a.label("INIT").call(vpArgs).hex("53 56 57 55");
    a.call(scrW).hex("33 d2 b9 03 00 00 00 f7 f1 8b f8");  // edi = W/3
    a.call(scrH).hex("8b e8 33 db");                       // ebp = H, ebx = column
    a.label("ILOOP").call(create).hex("89 04 9d").dd(vp3);
    a.hex("8b f7 83 fb 02").jshort(0x75, "IW").call(scrW).hex("2b c7 2b c7 8b f0");
    a.label("IW").hex("8b cf 0f af cb 8b d3 c1 e2 04");     // ecx = x, edx = column*16
    a.hex("89 8a").dd(rect3).hex("c7 82").dd(rect3 + 4).dd(0).hex("89 b2").dd(rect3 + 8).hex("89 aa").dd(rect3 + 12);
    a.hex("55 56 6a 00 51 ff 34 9d").dd(vp3).call(set);    // VP_SET(vp, x, 0, w, H)
    a.call(scrW).hex("50 55 db 44 24 04 da 34 24 d8 0d").dd(kF).hex("d9 5c 24 04 83 c4 04");  // [esp] = f*W/H
    a.hex("ff 35").dd(k3F).hex("ff 34 9d").dd(vp3).call(setargs);                             // args (3f, f*W/H)
    a.hex("43 83 fb 03").jcc(0x8c, "ILOOP").hex("5d 5f 5e 5b c3");
    // SEL / RSEL: viewport and HUD rectangle of player 0-2 when exactly three play
    a.label("SEL").hex("3c 03 8a 44 24 0c").jshort(0x75, "SELO").hex("3c 02").jshort(0x77, "SELO");
    a.hex("0f b6 c8 8b 0c 8d").dd(vp3).hex("5f 8b c1 5e c2 04 00");
    a.label("SELO").hex("84 c0").jmp(selSite + 6);
    a.label("RSEL").hex("80 f9 03 8a 44 24 0c").jshort(0x75, "RSELO").hex("3c 02").jshort(0x77, "RSELO");
    a.hex("0f b6 c0 c1 e0 04 05").dd(rect3).hex("5f 5e c2 04 00");
    a.label("RSELO").hex("84 c0").jmp(rselSite + 6);
    // LAY: column layout for three players
    a.label("LAY").call(nplayers).hex("83 f8 03").jshort(0x75, "LAYO").hex("c7 05").dd(mpLayoutPtr).dd(layout3);
    a.label("LAYO").jmp(osdApply);
    // SPL: split boxes at x = 54 + player*213
    a.label("SPL").call(nplayers).hex("83 f8 03").jshort(0x74, "SPLT").hex("83 f8 02").jcc(0x86, boxesDone);
    a.jmp(splitBoxes + 10);
    a.label("SPLT").hex("69 c5 d5 00 00 00 83 c0 36 2b fb 03 f8 89 44 24 18 89 7c 24 28").jmp(boxesDone);
    // BARS: dividers at W/3 and 2W/3
    a.label("BARS").call(nplayers).hex("83 f8 03").jshort(0x74, "BAR3").hex("83 f8 02").jcc(0x87, barSite + 0x12);
    a.jmp(barSite + 10);
    a.label("BAR3").hex("be").dd(kT1);
    a.label("BLOOP").call(scrW).hex("89 44 24 50 db 44 24 50 d8 0e d9 05").dd(barWidth).hex("d8 0d").dd(half);
    a.hex("d9 c1 d8 e1 d9 5c 24 38 de c1 d9 5c 24 3c c7 44 24 40 00 00 00 00");
    a.call(scrH).hex("89 44 24 50 db 44 24 50 d9 5c 24 44 6a 01 8d 54 24 2c 52").call(drawQuad);
    a.hex("83 c6 04 81 fe").dd(kT2 + 4).jshort(0x75, "BLOOP");
    a.jmp(Tx::at(bar, kBar, 0x4745e6));
    // MAP: no route map with three columns
    a.label("MAP").call(nplayers).hex("83 f8 03").jshort(0x74, "MAPZ").hex("a1").dd(mapEnabled).hex("c3");
    a.label("MAPZ").hex("33 c0 c3");
    // SHUT: destroy the column viewports with the others at the end of the stage
    a.label("SHUT").hex("56 be").dd(vp3);
    a.label("SL").hex("8b 06 85 c0").jshort(0x74, "SS").hex("50").call(destroy).hex("83 26 00");
    a.label("SS").hex("83 c6 04 81 fe").dd(vp3 + 12).jshort(0x72, "SL").hex("5e c3");
    if (!tx.emit(a, 1024)) return tx.commit();

    tx.hook(initSite, 5, 0xe8, a.addr("INIT"));
    tx.hook(selSite, 6, 0xe9, a.addr("SEL"));
    tx.hook(rselSite, 6, 0xe9, a.addr("RSEL"));
    tx.hook(laySite, 5, 0xe8, a.addr("LAY"));
    tx.hook(splitBoxes, 10, 0xe9, a.addr("SPL"));
    tx.hook(barSite, 10, 0xe9, a.addr("BARS"));
    tx.expect(mapSite, "a1");
    if (tx.mem().get<uint32_t>(mapSite + 1) != mapEnabled) tx.fail("unexpected route map code");
    tx.hook(mapSite, 5, 0xe8, a.addr("MAP"));
    tx.hook(shutSite, 5, 0xe9, a.addr("SHUT"));

    // "quadrant" values of the multiplayer HUD only with four players now
    tx.writeHex(Tx::at(mphud, kMpHud, 0x48846f), "83 f8 03", "83 f8 02");
    tx.writeHex(Tx::at(mphud, kMpHud, 0x4886f0), "83 f8 04", "83 f8 03");
    tx.writeHex(Tx::at(mphud, kMpHud, 0x48893f), "83 f8 04", "83 f8 03");

    // column layout: copy of the vertical-split layout, speedometer for 213-wide columns
    std::vector<uint8_t> lay(kMpLayoutSize);
    tx.mem().read(layouts + kVerticalLayout * kMpLayoutSize, lay.data(), lay.size());
    int32_t speedoX;
    std::memcpy(&speedoX, lay.data(), 4);
    speedoX -= 320 - 213;
    std::memcpy(lay.data(), &speedoX, 4);
    if (ctx.cfg.arrowsTopRight) {
        int32_t arrowX = 213 - 18 - 42;  // arrows are 42 wide with more than two players
        std::memcpy(lay.data() + 0x98, &arrowX, 4);
        std::memcpy(lay.data() + 0xa0, &arrowX, 4);
    }
    tx.mem().write(layout3, lay.data(), lay.size());

    // countdown and finishing box: third-of-screen positions for three players
    uint32_t clockSite = Tx::at(clock, kClock, 0x485e1e);
    tx.expect(clockSite, "e8 ?? ?? ?? ?? 8b c8 8b 06 83 f9 01 76 ?? d1 e8 83 e8 22");
    writeClock(tx, clockSite, nplayers, true);
    uint32_t boxSite = Tx::at(finishDraw, kFinishDraw, 0x4d43dc);
    tx.expect(boxSite, "8b c6 be 40 01 00 00 83 f8 01 76 ?? be a0 00 00 00");
    writeFinishBox(tx, boxSite, true);

    if (tx.commit()) {
        if (ctx.live) ctx.live->threeZoom = k;
        ctx.log.line("  %-22s pane zoom %.4f", "", f);
        return true;
    }
    return false;
}

}  // namespace rw
