// Room for the files of Rewind\HD in the game's memory.
#include "../engine/patch.h"
#include "features.h"

namespace rw {

namespace {
constexpr uint32_t kArena = 0x5500000;  // 85 MiB
}

// The game takes one block of 85 MiB at start and allocates everything from it, stage files
// included: a .TBF is read whole into that block, and a failed allocation is not checked (the
// game crashes on the null pointer). The block is made larger by what the files of Rewind\HD
// need on top of the originals.
bool featureGameMemory(Context& ctx) {
    uint32_t extra = ctx.cfg.heapExtra;
    if (!extra) {
        ctx.log.line("  %-22s off", "GameMemory");
        return false;
    }
    Tx tx(ctx, "GameMemory");
    uint32_t site = tx.sym("site_heap_size");
    if (tx.expect(site, "c7 84 24 ?? ?? ?? ?? 00 00 50 05 e8")) tx.replaceDword(site, 11, kArena, kArena + extra);
    if (!tx.commit()) return false;
    ctx.log.line("  %-22s %u MB for the game (was %u), for the files of Rewind\\HD", "", (kArena + extra) >> 20, kArena >> 20);
    return true;
}

}  // namespace rw
