#pragma once
#include <cstdint>
#include <map>
#include <string>
#include <vector>

namespace rw {

// Tiny x86 code builder for code caves: raw bytes plus labels and relative branches.
// Instructions are written as hex, operands appended with dd()/df(); branch targets can be
// absolute addresses or labels (resolved by finish()).
class Asm {
public:
    explicit Asm(uint32_t origin) : origin_(origin) {}

    uint32_t origin() const { return origin_; }
    uint32_t here() const { return origin_ + uint32_t(code_.size()); }
    size_t size() const { return code_.size(); }
    const std::vector<uint8_t>& bytes() const { return code_; }

    Asm& hex(const char* text);
    Asm& db(uint8_t v);
    Asm& dd(uint32_t v);
    Asm& df(float v);
    Asm& label(const std::string& name);

    Asm& call(uint32_t target) { return rel32(0xe8, 0, target); }
    Asm& call(const std::string& lbl) { return rel32(0xe8, 0, lbl); }
    Asm& jmp(uint32_t target) { return rel32(0xe9, 0, target); }
    Asm& jmp(const std::string& lbl) { return rel32(0xe9, 0, lbl); }
    // Conditional near jump, cc = second opcode byte (0x84 je, 0x85 jne, 0x86 jbe, 0x87 ja, 0x8c jl ...).
    Asm& jcc(uint8_t cc, uint32_t target) { return rel32(0x0f, cc, target); }
    Asm& jcc(uint8_t cc, const std::string& lbl) { return rel32(0x0f, cc, lbl); }
    // Short jump to a label: opcode 0x70-0x7f or 0xeb.
    Asm& jshort(uint8_t opcode, const std::string& lbl);
    // 32-bit absolute address of a label (for data kept inside the cave).
    Asm& addrOf(const std::string& lbl);

    // Resolves label references; fails on unknown labels or short jumps out of range.
    bool finish(std::string& err);
    uint32_t addr(const std::string& lbl) const;

private:
    enum class Fix { Rel32, Rel8, Abs32 };
    struct Fixup { size_t pos; Fix kind; std::string label; };
    Asm& rel32(uint8_t op, uint8_t op2, uint32_t target);
    Asm& rel32(uint8_t op, uint8_t op2, const std::string& lbl);

    uint32_t origin_;
    std::vector<uint8_t> code_;
    std::map<std::string, uint32_t> labels_;
    std::vector<Fixup> fixups_;
    std::string error_;
};

// Encodings used when patching game code in place.
std::vector<uint8_t> relJump(uint8_t opcode, uint32_t from, uint32_t to);  // e8/e9 + rel32 (5 bytes)
std::vector<uint8_t> dword(uint32_t v);
std::vector<uint8_t> dfloat(float v);

}  // namespace rw
