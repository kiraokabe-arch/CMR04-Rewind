#include "patch.h"

#include <cstring>

#include "scan.h"

namespace rw {

uint32_t Tx::sym(const char* name) {
    std::string err;
    uint32_t va = ctx_.syms.get(name, &err);
    if (!va) fail(err);
    return va;
}

bool Tx::expect(uint32_t va, const char* pattern) {
    if (!va) return false;  // an earlier lookup already failed
    if (matches(ctx_.mem, va, pattern)) return true;
    Pattern p;
    p.parse(pattern);
    const uint8_t* d = ctx_.mem.view(va, p.size());
    char where[32];
    snprintf(where, sizeof where, "%08x", va);
    fail(std::string("unexpected bytes at ") + where + ": " + (d ? toHex(d, p.size()) : "unmapped") +
         " (expected " + pattern + ")");
    return false;
}

void Tx::write(uint32_t va, const std::vector<uint8_t>& bytes, const char* expectPattern) {
    if (failed_ || !va) {
        if (!va) fail("write to a missing address");
        return;
    }
    if (expectPattern && !expect(va, expectPattern)) return;
    if (!ctx_.mem.view(va, bytes.size())) {
        fail("write outside mapped memory");
        return;
    }
    writes_.push_back({va, bytes});
}

void Tx::writeHex(uint32_t va, const char* hex, const char* expectPattern) {
    std::vector<uint8_t> b;
    if (!parseHex(hex, b)) {
        fail(std::string("bad hex ") + hex);
        return;
    }
    write(va, b, expectPattern);
}

void Tx::writeU32(uint32_t va, uint32_t v, const char* expectPattern) { write(va, dword(v), expectPattern); }

void Tx::writeFloat(uint32_t va, float v, const char* expectPattern) { write(va, dfloat(v), expectPattern); }

void Tx::hook(uint32_t va, size_t n, uint8_t opcode, uint32_t target, const char* expectPattern) {
    if (n < 5) {
        fail("hook needs 5 bytes");
        return;
    }
    std::vector<uint8_t> b = relJump(opcode, va, target);
    b.resize(n, 0x90);
    write(va, b, expectPattern);
}

void Tx::replaceDword(uint32_t va, size_t len, uint32_t oldValue, uint32_t newValue) {
    const uint8_t* p = va ? ctx_.mem.view(va, len) : nullptr;
    if (!p) {
        fail("instruction not mapped");
        return;
    }
    for (size_t k = 1; k + 4 <= len; ++k) {
        uint32_t v;
        std::memcpy(&v, p + k, 4);
        if (v == oldValue) {
            write(va + uint32_t(k), dword(newValue));
            return;
        }
    }
    char where[64];
    snprintf(where, sizeof where, "value %08x not found at %08x", oldValue, va);
    fail(where);
}

uint32_t Tx::allocData(size_t n) {
    uint32_t va = ctx_.mem.alloc(n, false);
    if (!va) fail("out of memory");
    return va;
}

uint32_t Tx::allocCode(size_t n) {
    uint32_t va = ctx_.mem.alloc(n, true);
    if (!va) fail("out of memory");
    return va;
}

bool Tx::emit(Asm& a, size_t capacity) {
    std::string err;
    if (!a.finish(err)) {
        fail("assembler: " + err);
        return false;
    }
    if (a.size() > capacity) {
        fail("code cave too large");
        return false;
    }
    if (!failed_ && !ctx_.mem.write(a.origin(), a.bytes().data(), a.size())) {
        fail("cannot write code cave");
        return false;
    }
    return !failed_;
}

void Tx::fail(const std::string& why) {
    if (!failed_) why_ = why;
    failed_ = true;
}

bool Tx::commit() {
    if (failed_) {
        ctx_.log.line("  %-22s SKIPPED: %s", name_.c_str(), why_.c_str());
        return false;
    }
    for (const Write& w : writes_) {
        if (!ctx_.mem.write(w.va, w.bytes.data(), w.bytes.size())) {
            ctx_.log.line("  %-22s ERROR: write failed at %08x after %u changes", name_.c_str(), w.va,
                          unsigned(&w - writes_.data()));
            return false;
        }
    }
    ctx_.log.line("  %-22s OK (%u changes)", name_.c_str(), unsigned(writes_.size()));
    return true;
}

uint32_t branchTarget(const Memory& mem, uint32_t va) {
    const uint8_t* p = mem.view(va, 6);
    if (!p) return 0;
    if (p[0] == 0xe8 || p[0] == 0xe9) return va + 5 + mem.get<uint32_t>(va + 1);
    if (p[0] == 0x0f && (p[1] & 0xf0) == 0x80) return va + 6 + mem.get<uint32_t>(va + 2);
    if ((p[0] & 0xf0) == 0x70 || p[0] == 0xeb) return va + 2 + uint32_t(int32_t(int8_t(p[1])));
    return 0;
}

}  // namespace rw
