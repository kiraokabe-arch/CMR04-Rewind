// Sharp text and HUD. The launcher writes the game's fonts and HUD pictures again at several
// times their size into Rewind\HD, each marked in its DDS header with the size of the original.
// The game works in texels of a picture: a glyph at x, y, w, h of a font sheet is drawn with
// u = x / width, and HUD sprites the same way. For the marked pictures it is told their original
// size, so every coordinate falls on the same place of the larger picture, which the graphics
// card then samples at its full detail. Unmarked pictures (the stages, the cars) are not touched.
#include <windows.h>

#include <cstdint>
#include <cstring>

#include "../engine/patch.h"
#include "features.h"

namespace rw {

namespace {

// In the DDS header, at the first of the reserved dwords: "RWUI", then the original width and
// height (tools/hd/build.py and the launcher write it).
constexpr size_t kMarkAt = 0x20;
constexpr char kMark[4] = {'R', 'W', 'U', 'I'};
// The game's texture: width at +4, height at +8, its name (16 characters) at +0x4c.
constexpr size_t kWidthAt = 4, kHeightAt = 8, kNameAt = 0x4c, kNameLen = 16;

struct Entry {
    const uint8_t* tex;
    int32_t w, h;           // as loaded
    int32_t shownW, shownH; // the original's
    char name[kNameLen];
};

constexpr int kEntries = 512;
Entry g_entries[kEntries];
int g_count = 0;
SRWLOCK g_lock = SRWLOCK_INIT;

using ReadDds = void*(__stdcall*)(const uint8_t*, uint32_t, uint32_t, uint32_t, uint32_t);
ReadDds g_readDds = nullptr;

int32_t field(const uint8_t* t, size_t at) {
    int32_t v;
    memcpy(&v, t + at, sizeof v);
    return v;
}

// The texture the entry was made for is still the one at that address.
bool current(const Entry& e) {
    return field(e.tex, kWidthAt) == e.w && field(e.tex, kHeightAt) == e.h && memcmp(e.tex + kNameAt, e.name, kNameLen) == 0;
}

void* __stdcall readDds(const uint8_t* data, uint32_t a, uint32_t b, uint32_t c, uint32_t d) {
    void* made = g_readDds(data, a, b, c, d);
    if (!made || !data || memcmp(data + kMarkAt, kMark, sizeof kMark) != 0) return made;
    Entry e;
    e.tex = static_cast<const uint8_t*>(made);
    e.w = field(e.tex, kWidthAt);
    e.h = field(e.tex, kHeightAt);
    memcpy(&e.shownW, data + kMarkAt + 4, 4);
    memcpy(&e.shownH, data + kMarkAt + 8, 4);
    memcpy(e.name, e.tex + kNameAt, kNameLen);
    if (e.shownW <= 0 || e.shownH <= 0 || e.shownW > e.w || e.shownH > e.h) return made;
    AcquireSRWLockExclusive(&g_lock);
    // the same texture loaded again, or one that is gone, gives its place
    int slot = -1;
    for (int i = 0; i < g_count && slot < 0; i++)
        if (g_entries[i].tex == e.tex || !current(g_entries[i])) slot = i;
    if (slot < 0) slot = g_count < kEntries ? g_count++ : 0;
    g_entries[slot] = e;
    ReleaseSRWLockExclusive(&g_lock);
    return made;
}

int32_t shown(const uint8_t* t, size_t at) {
    int32_t v = field(t, at);
    if (!g_count) return v;
    AcquireSRWLockShared(&g_lock);
    for (int i = 0; i < g_count; i++) {
        const Entry& e = g_entries[i];
        if (e.tex == t && current(e)) {
            v = at == kWidthAt ? e.shownW : e.shownH;
            break;
        }
    }
    ReleaseSRWLockShared(&g_lock);
    return v;
}

int32_t __stdcall textureWidth(const uint8_t* t) { return shown(t, kWidthAt); }
int32_t __stdcall textureHeight(const uint8_t* t) { return shown(t, kHeightAt); }

}  // namespace

bool featureSharpInterface(Context& ctx) {
    if (!ctx.cfg.hdTextures) {
        ctx.log.line("  %-22s off", "SharpInterface");
        return false;
    }
    Tx tx(ctx, "SharpInterface");
    uint32_t width = tx.sym("fn_tex_width"), height = tx.sym("fn_tex_height"), reader = tx.sym("site_dds_reader");
    if (tx.failed()) return tx.commit();
    tx.expect(width, "8b 44 24 04 8b 40 04 c2 04 00");
    tx.expect(height, "8b 44 24 04 8b 40 08 c2 04 00");
    tx.expect(reader, "68 44 44 53 20 68 ?? ?? ?? ??");
    uint32_t original = 0;
    if (!tx.failed() && !tx.mem().read(reader + 6, &original, sizeof original)) tx.fail("DDS reader not readable");
    if (tx.failed()) return tx.commit();
    g_readDds = reinterpret_cast<ReadDds>(uintptr_t(original));
    tx.hook(width, 10, 0xe9, uint32_t(uintptr_t(&textureWidth)));
    tx.hook(height, 10, 0xe9, uint32_t(uintptr_t(&textureHeight)));
    tx.writeU32(reader + 6, uint32_t(uintptr_t(&readDds)));
    if (!tx.commit()) return false;
    ctx.log.line("  %-22s OK (fonts and HUD pictures of Rewind\\HD shown at their full detail)", "");
    return true;
}

}  // namespace rw
