#pragma once
#include <cstdint>
#include <string>
#include <vector>

#include "../config.h"
#include "../log.h"
#include "asm.h"
#include "memory.h"
#include "symbols.h"

namespace rw {

struct LiveSites;

// Everything a feature needs: the image, symbol lookup, options and the screen size.
struct Context {
    Memory& mem;
    Symbols& syms;
    const Config& cfg;
    Log& log;
    int screenW = 0, screenH = 0;  // resolution the game will use (0 if unknown)
    // In-game menu enabled: features it can change are installed even at their original values
    // and record where their values live.
    LiveSites* live = nullptr;
    // Set by features for the ones that depend on them.
    double fovAspect = 0.0;        // aspect whose vertical view the camera keeps (0 = unchanged)
    bool splitVertical = false;    // 2-player vertical split applied
};

// All-or-nothing set of changes for one feature. Lookups and byte checks happen while the
// feature builds its patches; commit() writes everything only if none of them failed.
class Tx {
public:
    Tx(Context& ctx, const char* feature) : ctx_(ctx), name_(feature) {}

    Context& ctx() { return ctx_; }
    Memory& mem() { return ctx_.mem; }

    // Address of a symbol; on failure the transaction is marked failed and 0 is returned.
    uint32_t sym(const char* name);
    // Checks the bytes at va against a pattern ("??" = any byte); fails the transaction if different.
    bool expect(uint32_t va, const char* pattern);
    // Queues a write; if expectPattern is given the current bytes must match it.
    void write(uint32_t va, const std::vector<uint8_t>& bytes, const char* expectPattern = nullptr);
    void writeHex(uint32_t va, const char* hex, const char* expectPattern = nullptr);
    void writeU32(uint32_t va, uint32_t v, const char* expectPattern = nullptr);
    void writeFloat(uint32_t va, float v, const char* expectPattern = nullptr);
    // Replaces n bytes at va with a jmp/call to target, padding with NOPs.
    void hook(uint32_t va, size_t n, uint8_t opcode, uint32_t target, const char* expectPattern = nullptr);
    // Replaces the 32-bit field equal to oldValue inside the instruction at va (first len bytes).
    void replaceDword(uint32_t va, size_t len, uint32_t oldValue, uint32_t newValue);
    // Site at the same distance from anchor as refSite from refAnchor in the reference build.
    static uint32_t at(uint32_t anchor, uint32_t refAnchor, uint32_t refSite) {
        return anchor ? anchor + (refSite - refAnchor) : 0;
    }

    // Memory owned by Rewind (zero-filled); written immediately, harmless if the feature fails.
    uint32_t allocData(size_t n);
    uint32_t allocCode(size_t n);
    // Assembles a cave into memory from allocCode(); fails the transaction on assembler errors.
    bool emit(Asm& a, size_t capacity);

    void fail(const std::string& why);
    bool failed() const { return failed_; }
    bool commit();

private:
    struct Write { uint32_t va; std::vector<uint8_t> bytes; };
    Context& ctx_;
    std::string name_;
    bool failed_ = false;
    std::string why_;
    std::vector<Write> writes_;
};

// Reads the destination of a branch instruction (e8/e9 rel32, 0f 8x rel32, 7x/eb rel8).
uint32_t branchTarget(const Memory& mem, uint32_t va);

}  // namespace rw
