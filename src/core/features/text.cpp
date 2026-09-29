// Widescreen text. Text is laid out in the 640-wide HUD space with the font's pixel widths,
// then stretched with everything else, so on wide screens every character is too wide.
// Each character quad is compressed horizontally by s = (4/3)/(W/H) towards the start of its
// line (texture coordinates unchanged, so glyphs are squeezed, not cropped), and the measured
// string width is scaled the same way so centred and right-aligned text stays in place.
// Replaces the narrowed font files of earlier widescreen patches.
#include "../engine/patch.h"
#include "features.h"

namespace rw {

namespace {
constexpr uint32_t kDraw = 0x50af70, kWidth = 0x50ab50, kGlyph = 0x50adb0;
}

bool featureWidescreenText(Context& ctx) {
    if (!ctx.cfg.widescreenHud || !ctx.cfg.narrowText) {
        ctx.log.line("  %-22s off", "WidescreenText");
        return false;
    }
    Tx tx(ctx, "WidescreenText");
    if (ctx.screenW <= 0 || ctx.screenH <= 0) {
        tx.fail("screen resolution unknown");
        return tx.commit();
    }
    double s = (4.0 / 3.0) / (double(ctx.screenW) / ctx.screenH);
    if (s >= 0.999) {
        ctx.log.line("  %-22s not needed at %dx%d", "WidescreenText", ctx.screenW, ctx.screenH);
        return false;
    }
    uint32_t draw = tx.sym("fn_text_draw"), width = tx.sym("fn_text_width"), glyph = tx.sym("fn_glyph_add");
    uint32_t data = tx.allocData(8), cave = tx.allocCode(256);
    if (tx.failed()) return tx.commit();
    const uint32_t lineStart = data, scale = data + 4;  // pen x at the start of the line (16-bit), s
    float fs = float(s);
    tx.mem().write(scale, &fs, 4);

    // Hooks start at branch targets or cover none: the byte after "pen = x - width" (0x50b03f,
    // 0x50b2b9) is where unaligned text jumps, so the aligned hooks take the three instructions
    // before it (mov ecx, [esp+40h]; sub ecx, eax; mov [esp+14h], ecx).
    uint32_t init = Tx::at(draw, kDraw, 0x50aff1), aligned = Tx::at(draw, kDraw, 0x50b035);
    uint32_t newline = Tx::at(draw, kDraw, 0x50b28a), newlineAligned = Tx::at(draw, kDraw, 0x50b2af);
    uint32_t quadEnd = Tx::at(glyph, kGlyph, 0x50af2e), widthEnd = Tx::at(width, kWidth, 0x50acfb);
    tx.expect(init, "89 4c 24 14 89 74 24 1c");
    tx.expect(aligned, "8b 4c 24 40 2b c8 89 4c 24 14 f6 c3 10");
    tx.expect(newline, "8b 4c 24 40 89 4c 24 14");
    tx.expect(newlineAligned, "8b 4c 24 40 2b c8 89 4c 24 14 8b 07");
    tx.expect(quadEnd, "c7 80 ?? ?? ?? ?? 00 00 00 00");
    // Characters whose pen x reaches 640 are not queued. Right-aligned text now starts further
    // right, so that test must use the compressed position; without any test, text laid out off
    // screen fills the queue (2047 characters a frame) and the last text of a busy screen is
    // dropped (the previous best times on the stage results).
    uint32_t clip = Tx::at(draw, kDraw, 0x50b162);
    tx.expect(clip, "66 3d 80 02 7d");
    uint32_t skip = branchTarget(tx.mem(), clip + 4);
    tx.expect(widthEnd, "0f bf 44 24 14 5f 5e 5d");
    // quad fields: x1 (fst [eax+x1]), x2 (fstp [eax+x2]), the field cleared where we hook
    uint32_t x1Site = Tx::at(glyph, kGlyph, 0x50aeef), x2Site = Tx::at(glyph, kGlyph, 0x50af0d);
    tx.expect(x1Site, "d9 90");
    tx.expect(x2Site, "d9 98");
    if (tx.failed()) return tx.commit();
    uint32_t x1 = tx.mem().get<uint32_t>(x1Site + 2), x2 = tx.mem().get<uint32_t>(x2Site + 2);
    uint32_t cleared = tx.mem().get<uint32_t>(quadEnd + 2);

    Asm a(cave);
    // the four places where the pen gets the x of a new line (called: [esp] = return address)
    a.label("INIT").hex("89 4c 24 18 89 74 24 20 89 0d").dd(lineStart).hex("c3");
    a.label("ALIGNED").hex("8b 4c 24 44 2b c8 89 4c 24 18 89 0d").dd(lineStart).hex("c3");
    a.label("NEWLINE").hex("8b 4c 24 44 89 4c 24 18 89 0d").dd(lineStart).hex("c3");
    a.label("NEWLINE_ALIGNED").hex("8b 4c 24 44 2b c8 89 4c 24 18 89 0d").dd(lineStart).hex("c3");
    // after a character quad is written (eax = quad offset): x = start + (x - start) * s
    a.label("QUAD").hex("c7 80").dd(cleared).dd(0);
    for (uint32_t f : {x1, x2})  // fld [eax+f]; fisub word [start]; fmul [s]; fiadd word [start]; fstp [eax+f]
        a.hex("d9 80").dd(f).hex("de 25").dd(lineStart).hex("d8 0d").dd(scale).hex("de 05").dd(lineStart).hex("d9 98").dd(f);
    a.hex("c3");
    // string width: round(width * s)
    a.label("WIDTH").hex("0f bf 44 24 18 50 db 04 24 d8 0d").dd(scale).hex("db 1c 24 58 c3");
    // right edge (ax = pen x): skip the character if start + (x - start) * s >= 640
    a.label("CLIP").hex("50 0f bf c0 2b 05").dd(lineStart).hex("50 db 04 24 d8 0d").dd(scale);
    a.hex("db 1c 24 58 03 05").dd(lineStart).hex("3d 80 02 00 00 58").jshort(0x7c, "KEEP");
    a.hex("c7 04 24").dd(skip);  // return to the code after the queueing call
    a.label("KEEP").hex("c3");
    if (!tx.emit(a, 256)) return tx.commit();

    tx.hook(init, 8, 0xe8, a.addr("INIT"));
    tx.hook(aligned, 10, 0xe8, a.addr("ALIGNED"));
    tx.hook(newline, 8, 0xe8, a.addr("NEWLINE"));
    tx.hook(newlineAligned, 10, 0xe8, a.addr("NEWLINE_ALIGNED"));
    tx.hook(quadEnd, 10, 0xe8, a.addr("QUAD"));
    tx.hook(widthEnd, 5, 0xe8, a.addr("WIDTH"));
    tx.hook(clip, 6, 0xe8, a.addr("CLIP"));
    if (tx.commit()) {
        ctx.log.line("  %-22s scale %.4f", "", s);
        return true;
    }
    return false;
}

}  // namespace rw
