// Draw distances: grass radius, object LOD distance, high-detail range.
// The grass code keeps its per-zone structs, far list and per-frame arrays in fixed-size
// buffers (170 grass patches in total, 150 far); longer radii need more, so the buffers are
// moved to memory sized for the maximum radius and every reference is redirected.
#include "../engine/patch.h"
#include "../engine/scan.h"
#include "../live.h"
#include "features.h"

namespace rw {

namespace {

// Reference-build addresses of the anchors, to express sites as distances from them.
constexpr uint32_t kGrass = 0x4b3b40, kObjDist = 0x4799f0, kLod = 0x47a0e0;
constexpr uint32_t kTotal = 4020, kFar = 4000;  // grass patch caps (originally 170 / 150)
constexpr uint32_t kInstances = 4000;           // object instances per frame (originally 500)

}  // namespace

bool featureGrass(Context& ctx) {
    if (ctx.cfg.grass <= 60.0f && !ctx.live) {
        ctx.log.line("  %-22s off", "GrassDistance");
        return false;
    }
    Tx tx(ctx, "GrassDistance");
    uint32_t fn = tx.sym("fn_grass"), zones = tx.sym("g_grass_zones"), far = tx.sym("g_grass_far");
    uint32_t fade = tx.sym("g_grass_fade");
    auto site = [&](uint32_t ref) { return Tx::at(fn, kGrass, ref); };

    uint32_t radius = tx.allocData(4);
    uint32_t newZones = tx.allocData(0x80 * kTotal), newFar = tx.allocData(12 * kFar);
    uint32_t idx = tx.allocData(4 * kTotal), ptr = tx.allocData(4 * kTotal);
    uint32_t flag1 = tx.allocData(kTotal), flag2 = tx.allocData(kTotal);
    if (tx.failed()) return tx.commit();
    float r = ctx.cfg.grass;
    tx.mem().write(radius, &r, 4);

    // radius: four `push 60.0` and the fade distance read three times
    const uint32_t pushRefs[4] = {0x4b3cf5u, 0x4b3d9fu, 0x4b3dc9u, 0x4b3deau};
    for (uint32_t ref : pushRefs) {
        tx.expect(site(ref), "68 00 00 70 42");
        tx.write(site(ref) + 1, dfloat(r));
    }
    for (uint32_t ref : {0x4b3f5bu, 0x4b3f6cu, 0x4b3f82u}) tx.replaceDword(site(ref), 6, fade, radius);

    // per-zone structs (0x80 bytes each; five fields referenced)
    struct { uint32_t ref, field; } zoneRefs[] = {
        {0x4b3d2f, 0x20}, {0x4b3d39, 0x10}, {0x4b3d43, 0x40}, {0x4b3d49, 0x00}, {0x4b3d4f, 0x30}};
    for (auto& z : zoneRefs) tx.replaceDword(site(z.ref), 6, zones + z.field, newZones + z.field);
    // far list (12 bytes per patch)
    struct { uint32_t ref, len, field; } farRefs[] = {
        {0x4b401b, 6, 4}, {0x4b4021, 6, 8}, {0x4b4028, 6, 0}, {0x4b4153, 8, 4}, {0x4b41fc, 7, 0}, {0x4b424e, 7, 0}};
    for (auto& f : farRefs) tx.replaceDword(site(f.ref), f.len, far + f.field, newFar + f.field);
    // caps
    tx.replaceDword(site(0x4b3d70), 8, 0xaa, kTotal);
    tx.replaceDword(site(0x4b4009), 6, 0x96, kFar);

    // arrays the draw pass kept on the stack: index, pointer and two flag arrays
    struct { uint32_t ref; const char* old; const char* opcode; uint32_t* array; const char* tail; } stackRefs[] = {
        {0x4b40c9, "8d bc 24 38 06 00 00", "bf", &flag1, "90 90"},
        {0x4b40e0, "8d bc 24 e8 06 00 00", "bf", &flag2, "90 90"},
        {0x4b4102, "89 8c 9c 90 03 00 00", "89 0c 9d", &ptr, ""},
        {0x4b4109, "89 9c 9c e8 00 00 00", "89 1c 9d", &idx, ""},
        {0x4b412b, "8d bc 1c 38 06 00 00", "8d bb", &flag1, "90"},
        {0x4b4145, "8d bc 1c e8 06 00 00", "8d bb", &flag2, "90"},
        {0x4b4172, "89 94 9c e8 00 00 00", "89 14 9d", &idx, ""},
        {0x4b4179, "89 b4 9c 90 03 00 00", "89 34 9d", &ptr, ""},
        {0x4b41b0, "8a 84 3c 38 06 00 00", "8a 87", &flag1, "90"},
        {0x4b41bf, "8b b4 bc 90 03 00 00", "8b 34 bd", &ptr, ""},
        {0x4b41db, "8a 84 3c e8 06 00 00", "8a 87", &flag2, "90"},
        {0x4b41e4, "8b 84 bc e8 00 00 00", "8b 04 bd", &idx, ""},
        {0x4b41eb, "c6 84 3c 38 06 00 00 01", "c6 87", &flag1, "01 90"},
        {0x4b4224, "3b 8c b4 90 03 00 00", "3b 0c b5", &ptr, ""},
        {0x4b422d, "8a 84 34 e8 06 00 00", "8a 86", &flag2, "90"},
        {0x4b4236, "8b 84 b4 e8 00 00 00", "8b 04 b5", &idx, ""},
        {0x4b423d, "c6 84 34 38 06 00 00 01", "c6 86", &flag1, "01 90"},
    };
    for (auto& s : stackRefs) {
        std::vector<uint8_t> b, op, tail;
        parseHex(s.opcode, op);
        b = op;
        auto a = dword(*s.array);
        b.insert(b.end(), a.begin(), a.end());
        if (*s.tail && parseHex(s.tail, tail)) b.insert(b.end(), tail.begin(), tail.end());
        tx.write(site(s.ref), b, s.old);
    }
    if (tx.commit()) {
        ctx.log.line("  %-22s %.0f m (was 60), up to %u patches", "", r, kTotal);
        if (ctx.live) {
            for (int i = 0; i < 4; ++i) ctx.live->grassPush[i] = site(pushRefs[i]);
            ctx.live->grassRadius = radius;
        }
        return true;
    }
    return false;
}

bool featureObjects(Context& ctx) {
    if (ctx.cfg.objects <= 1.0f && !ctx.live) {
        ctx.log.line("  %-22s off", "ObjectDistance");
        return false;
    }
    Tx tx(ctx, "ObjectDistance");
    uint32_t fn = tx.sym("fn_obj_distance"), lod = tx.sym("fn_lod");
    uint32_t reader = tx.sym("site_inst_reader"), list = tx.sym("g_inst_list");
    uint32_t k = tx.allocData(4), newList = tx.allocData(8 * kInstances);
    if (tx.failed()) return tx.commit();
    float scale = 1.0f / ctx.cfg.objects;  // the LOD distance is multiplied: smaller = farther
    tx.mem().write(k, &scale, 4);

    // tail of the distance function: return |v| * k (drops a dead store and a redundant add esp)
    uint32_t tail = Tx::at(fn, kObjDist, 0x479a10);
    const char* old =
        "8d 0c 24 51 c7 44 24 10 00 00 00 00 d9 5c 24 04 d9 46 34 d8 64 24 18 d9 5c 24 08 d9 46 38 d8 64 24 1c "
        "d9 5c 24 0c ff 15 ?? ?? ?? ?? 83 c4 04 8b e5 5d c3";
    if (tx.expect(tail, old)) {
        uint32_t lengthFn = tx.mem().get<uint32_t>(tail + 0x28);  // call [vector length]
        Asm a(tail);
        a.hex("8d 0c 24 51 d9 5c 24 04 d9 46 34 d8 64 24 18 d9 5c 24 08 d9 46 38 d8 64 24 1c d9 5c 24 0c");
        a.hex("ff 15").dd(lengthFn).hex("d8 0d").dd(k).hex("8b e5 5d c3");
        std::vector<uint8_t> b = a.bytes();
        b.resize(51, 0x90);
        tx.write(tail, b);
    }
    // instance list: 500 -> kInstances entries
    tx.expect(Tx::at(lod, kLod, 0x47a2c0), "3d f4 01 00 00");
    tx.write(Tx::at(lod, kLod, 0x47a2c0) + 1, dword(kInstances));
    tx.replaceDword(Tx::at(lod, kLod, 0x47a2ca), 7, list, newList);
    tx.replaceDword(Tx::at(lod, kLod, 0x47a2d1), 7, list + 4, newList + 4);
    tx.expect(reader, "bb");
    tx.write(reader + 1, dword(newList));
    if (tx.commit()) {
        ctx.log.line("  %-22s x%.2f, up to %u objects per frame", "", ctx.cfg.objects, kInstances);
        if (ctx.live) ctx.live->objectsK = k;
        return true;
    }
    return false;
}

// With the in-game menu and the original value, only the sites are checked and recorded: the
// patched branch cannot reproduce the original one, so the menu switches the code back and forth.
bool featureDetail(Context& ctx) {
    bool on = ctx.cfg.detail > 1.0f;
    if (!on && !ctx.live) {
        ctx.log.line("  %-22s off", "DetailDistance");
        return false;
    }
    Tx tx(ctx, "DetailDistance");
    uint32_t lod = tx.sym("fn_lod");
    uint32_t m = tx.allocData(4);
    if (tx.failed()) return tx.commit();
    float v = ctx.cfg.detail;
    tx.mem().write(m, &v, 4);
    // the high->low detail threshold is scaled only in one branch: always scale it, by m
    uint32_t branch = Tx::at(lod, kLod, 0x47a1f4), mul = Tx::at(lod, kLod, 0x47a20b);
    tx.expect(branch, "75 1f");
    tx.expect(mul, "d8 0d");
    uint32_t original = tx.mem().get<uint32_t>(mul + 2);
    if (on) {
        tx.writeHex(branch, "90 90");
        tx.write(mul + 2, dword(m));
    }
    if (tx.commit()) {
        ctx.log.line(on ? "  %-22s x%.2f" : "  %-22s original (x%.2f), can be changed in the game", "", v);
        if (ctx.live) {
            ctx.live->detailBranch.va = branch;
            ctx.live->detailBranch.original = {0x75, 0x1f};
            ctx.live->detailBranch.patched = {0x90, 0x90};
            ctx.live->detailMul = mul;
            ctx.live->detailOriginal = original;
            ctx.live->detailM = m;
        }
        return true;
    }
    return false;
}

}  // namespace rw
