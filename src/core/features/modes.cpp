// The game lists the display modes of the graphics card at start and keeps only the 4:3 ones.
// On a screen whose driver offers none (many laptops) the list is empty and the game closes with
// "Adapter has no modes !". Here the list is made again with every shape, only when it is empty:
// where 4:3 modes exist nothing changes.
#include "features.h"
#include "../engine/patch.h"

namespace rw {

bool featureDisplayModes(Context& ctx) {
    Tx tx(ctx, "DisplayModes");
    const uint32_t list = tx.sym("fn_mode_list");
    const uint32_t shape = Tx::at(list, 0x406680, 0x40671a);
    const uint32_t cave = tx.allocCode(128), any = tx.allocData(4);
    if (tx.failed() || !tx.expect(shape, "3b c8 74 23 a1 ?? ?? ?? ?? f6 c4 10")) return tx.commit();

    Asm a(cave);
    // list(adapter): the original, and once more with any shape if it found nothing
    a.hex("c7 05").dd(any).dd(0);                      // mov [any], 0
    a.hex("ff 74 24 04").call("original");             // push adapter; call
    a.hex("85 c0").jshort(0x75, "done");               // test eax, eax; jne
    a.hex("c7 05").dd(any).dd(1);                      // mov [any], 1
    a.hex("ff 74 24 04").call("original");
    a.label("done").hex("c2 04 00");                   // ret 4
    a.label("original").hex("81 ec 80 00 00 00").jmp(list + 6);
    // the shape test: ecx = 3 x width, eax = 4 x height, ebx = modes listed so far
    a.label("shape").hex("3b c8").jcc(0x84, Tx::at(list, 0x406680, 0x406741));
    a.hex("83 3d").dd(any).hex("00").jshort(0x74, "strict");  // cmp [any], 0; je
    a.hex("83 fb 7e").jcc(0x82, Tx::at(list, 0x406680, 0x406741));  // cmp ebx, 126 (the table holds 127); jb
    a.jmp(Tx::at(list, 0x406680, 0x4067b4));
    a.label("strict").hex("a1").dd(ctx.mem.get<uint32_t>(shape + 5)).jmp(shape + 9);
    if (!tx.emit(a, 128)) return tx.commit();

    tx.hook(list, 6, 0xe9, cave, "81 ec 80 00 00 00");
    tx.hook(shape, 9, 0xe9, a.addr("shape"));
    return tx.commit();
}

}  // namespace rw
