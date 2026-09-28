// Gameplay options: unlock everything, Quick Race car class, and the per-player "finished"
// state fix.
#include "../engine/patch.h"
#include "features.h"

namespace rw {

namespace {
constexpr uint32_t kQrCars = 0x41f870;
}

// The three unlock checks answer "unlocked" immediately. The save game is not modified.
bool featureUnlockAll(Context& ctx) {
    if (!ctx.cfg.unlockAll) {
        ctx.log.line("  %-22s off", "UnlockAll");
        return false;
    }
    Tx tx(ctx, "UnlockAll");
    tx.writeHex(tx.sym("fn_is_car_unlocked"), "b8 01 00 00 00 c2 04 00", "6a 01 e8 ?? ?? ?? ?? 85");
    tx.writeHex(tx.sym("fn_is_stage_unlocked"), "b8 01 00 00 00 c2 08 00", "e8 ?? ?? ?? ?? 85 c0 75");
    tx.writeHex(tx.sym("fn_is_country_unlocked"), "b8 01 00 00 00 c2 04 00", "53 33 db e8 ?? ?? ?? ??");
    return tx.commit();
}

// Quick Race gives every player a random car of the class it is passed, and the game always
// passes 0 (4WD). The class is replaced at the start of the function: random 0-3 (one draw per
// race, the same class for everybody) or a fixed one.
bool featureQuickRaceClass(Context& ctx) {
    int mode = ctx.cfg.quickRaceClass;
    if (mode == kQrOriginal) {
        ctx.log.line("  %-22s off", "QuickRaceClass");
        return false;
    }
    Tx tx(ctx, "QuickRaceClass");
    uint32_t fn = tx.sym("fn_qr_cars"), rng = tx.sym("fn_rng");
    uint32_t cave = tx.allocCode(32);
    if (tx.failed()) return tx.commit();
    uint32_t site = Tx::at(fn, kQrCars, 0x41f87d);
    tx.expect(site, "8b 5c 24 0c 56 57");  // mov ebx, [esp+0Ch] (class); push esi; push edi
    if (branchTarget(tx.mem(), Tx::at(fn, kQrCars, 0x41f893)) != rng) tx.fail("unexpected random call");
    Asm a(cave);
    a.hex("59 56 57 51");  // keep the two pushes the call replaces
    if (mode == kQrRandom)
        a.hex("6a 00").call(rng).hex("83 e0 03 8b d8");
    else
        a.hex("bb").dd(uint32_t(mode));
    a.hex("c3");
    tx.emit(a, 32);
    tx.hook(site, 6, 0xe8, cave);
    static const char* names[] = {"4WD", "2WD", "Group B", "Bonus"};
    if (tx.commit()) {
        ctx.log.line("  %-22s %s", "", mode == kQrRandom ? "random class every race" : names[mode]);
        return true;
    }
    return false;
}

// The "finished" state keeps its timer, phase and fade in shared globals, so the first player
// who stops after the line hides everybody else's finishing-position box. Its update and draw
// callbacks are wrapped to swap those globals with a copy per player.
bool featureFinishBox(Context& ctx) {
    if (!ctx.cfg.fixFinishBox) {
        ctx.log.line("  %-22s off", "FinishBoxPerPlayer");
        return false;
    }
    Tx tx(ctx, "FinishBoxPerPlayer");
    uint32_t states = tx.sym("t_states"), upd = tx.sym("fn_finish_update"), drw = tx.sym("fn_finish_draw");
    uint32_t globals[5] = {tx.sym("g_fin_time"), tx.sym("g_fin_time_hi"), tx.sym("g_fin_phase"), tx.sym("g_fin_fade"),
                           tx.sym("g_fin_f0")};
    uint32_t blk = tx.allocData(4 * 5 * 4), cave = tx.allocCode(256);
    if (tx.failed()) return tx.commit();
    uint32_t entry = 0;
    for (uint32_t i = 0; i < 128 && !entry; ++i)
        if (tx.mem().get<uint32_t>(states + 8 * i) == upd && tx.mem().get<uint32_t>(states + 8 * i + 4) == drw)
            entry = states + 8 * i;
    if (!entry) {
        tx.fail("finished state not found in the state table");
        return tx.commit();
    }
    Asm a(cave);
    // SWAP: exchange the globals with BLK[eax] (eax = player)
    a.label("SWAP").hex("56 8d 34 80 8d 34 b5").dd(blk);
    for (uint32_t g : globals) a.hex("ad 87 05").dd(g).hex("89 46 fc");
    a.hex("5e c3");
    // wrappers: push the original callback, swap in, call it with the same arguments, swap out
    a.label("WUPD").hex("68").dd(upd).jshort(0xeb, "W");
    a.label("WDRW").hex("68").dd(drw);
    a.label("W").hex("0f b6 44 24 0c 50").call("SWAP");
    a.hex("ff 74 24 10 ff 74 24 10 ff 54 24 0c 87 04 24").call("SWAP").hex("58 59 c2 08 00");
    if (!tx.emit(a, 256)) return tx.commit();
    tx.writeU32(entry, a.addr("WUPD"));
    tx.writeU32(entry + 4, a.addr("WDRW"));
    return tx.commit();
}

}  // namespace rw
