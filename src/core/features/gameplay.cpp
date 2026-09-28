// Gameplay options: unlock everything, Quick Race car class, and the per-player "finished"
// state fix.
#include "../engine/patch.h"
#include "../engine/scan.h"
#include "../live.h"
#include "features.h"

namespace rw {

namespace {
constexpr uint32_t kQrCars = 0x41f870, kCtlBuilder = 0x4fb730;
}

// The three unlock checks answer "unlocked" immediately. The save game is not modified.
bool featureUnlockAll(Context& ctx) {
    if (!ctx.cfg.unlockAll && !ctx.live) {
        ctx.log.line("  %-22s off", "UnlockAll");
        return false;
    }
    Tx tx(ctx, "UnlockAll");
    struct { const char* sym; const char* code; const char* start; } checks[] = {
        {"fn_is_car_unlocked", "b8 01 00 00 00 c2 04 00", "6a 01 e8 ?? ?? ?? ?? 85"},
        {"fn_is_stage_unlocked", "b8 01 00 00 00 c2 08 00", "e8 ?? ?? ?? ?? 85 c0 75"},
        {"fn_is_country_unlocked", "b8 01 00 00 00 c2 04 00", "53 33 db e8 ?? ?? ?? ??"},
    };
    LiveSites::Code codes[3];
    for (int i = 0; i < 3; ++i) {
        uint32_t fn = tx.sym(checks[i].sym);
        if (!tx.expect(fn, checks[i].start)) continue;
        codes[i].va = fn;
        parseHex(checks[i].code, codes[i].patched);
        codes[i].original.resize(codes[i].patched.size());
        tx.mem().read(fn, codes[i].original.data(), codes[i].original.size());
        if (ctx.cfg.unlockAll) tx.write(fn, codes[i].patched);
    }
    if (!tx.commit()) return false;
    if (ctx.live)
        for (int i = 0; i < 3; ++i) ctx.live->unlock[i] = codes[i];
    return true;
}

// Quick Race gives every player a random car of the class it is passed, and the game always
// passes 0 (4WD). The class is replaced at the start of the function: random 0-3 (one draw per
// race, the same class for everybody) or a fixed one. With the in-game menu the cave reads the
// option from memory, original included.
bool featureQuickRaceClass(Context& ctx) {
    int mode = ctx.cfg.quickRaceClass;
    if (mode == kQrOriginal && !ctx.live) {
        ctx.log.line("  %-22s off", "QuickRaceClass");
        return false;
    }
    Tx tx(ctx, "QuickRaceClass");
    uint32_t fn = tx.sym("fn_qr_cars"), rng = tx.sym("fn_rng");
    uint32_t cave = tx.allocCode(64), modeVar = ctx.live ? tx.allocData(4) : 0;
    if (tx.failed()) return tx.commit();
    uint32_t site = Tx::at(fn, kQrCars, 0x41f87d);
    tx.expect(site, "8b 5c 24 0c 56 57");  // mov ebx, [esp+0Ch] (class); push esi; push edi
    if (branchTarget(tx.mem(), Tx::at(fn, kQrCars, 0x41f893)) != rng) tx.fail("unexpected random call");
    Asm a(cave);
    a.hex("59 56 57 51");  // keep the two pushes the call replaces
    if (modeVar) {
        int32_t m = mode;
        tx.mem().write(modeVar, &m, 4);
        a.hex("50 a1").dd(modeVar);                                 // push eax; eax = option
        a.hex("83 f8 fe").jshort(0x75, "NOTORIG").hex("8b 5c 24 1c 58 c3");  // original: ebx = argument
        a.label("NOTORIG").hex("83 f8 ff").jshort(0x75, "FIXED");
        a.hex("6a 00").call(rng).hex("83 e0 03 8b d8 58 c3");       // random class
        a.label("FIXED").hex("8b d8 58 c3");
    } else if (mode == kQrRandom) {
        a.hex("6a 00").call(rng).hex("83 e0 03 8b d8 c3");
    } else {
        a.hex("bb").dd(uint32_t(mode)).hex("c3");
    }
    tx.emit(a, 64);
    tx.hook(site, 6, 0xe8, cave);
    static const char* names[] = {"4WD", "2WD", "Group B", "Bonus"};
    if (tx.commit()) {
        ctx.log.line("  %-22s %s", "", mode == kQrRandom ? "random class every race" : mode == kQrOriginal ? "original" : names[mode]);
        if (ctx.live) ctx.live->quickRaceMode = modeVar;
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

// The boot sequence is a state machine: 1 loads the splash screens and goes to 6 (Codemasters
// video), then 5 (NVIDIA video), 3 and 4 (GameSpy screens), 7 (legal text), 8 (title screen).
// Starting at 8 skips everything before the title screen.
bool featureSkipIntros(Context& ctx) {
    if (!ctx.cfg.skipIntros) {
        ctx.log.line("  %-22s off", "SkipIntros");
        return false;
    }
    Tx tx(ctx, "SkipIntros");
    uint32_t states = tx.sym("t_states");
    if (tx.failed()) return tx.commit();
    uint32_t boot = tx.mem().get<uint32_t>(states + 8);  // state 1 update
    tx.writeHex(boot + 0x80, "6a 08", "6a 06 50 e8");      // push 6 -> push 8 (next state)
    return tx.commit();
}

// Separate accelerator and brake axes on a gamepad. For a gamepad the game assumes both pedals
// share one axis (Windows' shared trigger axis): it reads the accelerator from the lower half and
// the brake from the upper half of "virtual control" 6, and binds both assigned elements to it,
// so the brake element overwrites the accelerator. When the two are different elements, the
// accelerator gets virtual control 4 instead: an analog control that is only used for steering
// with buttons, so this is skipped when steering is set to buttons.
bool featureSeparatePedals(Context& ctx) {
    if (!ctx.cfg.input.xinput) {
        ctx.log.line("  %-22s off", "SeparatePedals");
        return false;
    }
    Tx tx(ctx, "SeparatePedals");
    uint32_t builder = tx.sym("fn_ctl_builder"), record = tx.sym("fn_ctl_record");
    uint32_t cave = tx.allocCode(64);
    if (tx.failed()) return tx.commit();
    // gamepad accelerator: cmp [esp+1Ch], ebx (element type); mov [esi+20h], 6 (virtual control)
    uint32_t site = Tx::at(builder, kCtlBuilder, 0x4fb884);
    tx.expect(Tx::at(builder, kCtlBuilder, 0x4fb880), "39 5c 24 1c c7 46 20 06 00 00 00 89 5e 08 75");
    Asm a(cave);
    a.hex("9c c7 46 20 06 00 00 00 50");        // pushfd (the caller tests flags next); original write; push eax
    a.hex("66 8b 06 66 3b 46 2e").jshort(0x74, "KEEP");  // accelerator element == brake element
    a.hex("66 83 f8 ff").jshort(0x74, "KEEP");         // no accelerator
    a.hex("51 52 57 55").call(record).hex("5a 59");    // saved controls of (player ebp, device edi)
    a.hex("f6 40 01 01").jshort(0x75, "KEEP");         // steering on buttons uses control 4
    a.hex("c7 46 20 04 00 00 00");
    a.label("KEEP").hex("58 9d c3");
    if (!tx.emit(a, 64)) return tx.commit();
    tx.hook(site, 7, 0xe8, cave);
    return tx.commit();
}

}  // namespace rw
