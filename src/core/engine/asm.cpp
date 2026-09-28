#include "asm.h"

#include <cstring>

#include "scan.h"

namespace rw {

Asm& Asm::hex(const char* text) {
    std::vector<uint8_t> b;
    if (!parseHex(text, b)) {
        if (error_.empty()) error_ = std::string("bad hex: ") + text;
        return *this;
    }
    code_.insert(code_.end(), b.begin(), b.end());
    return *this;
}

Asm& Asm::db(uint8_t v) {
    code_.push_back(v);
    return *this;
}

Asm& Asm::dd(uint32_t v) {
    for (int i = 0; i < 4; ++i) code_.push_back(uint8_t(v >> (8 * i)));
    return *this;
}

Asm& Asm::df(float v) {
    uint32_t u;
    std::memcpy(&u, &v, 4);
    return dd(u);
}

Asm& Asm::label(const std::string& name) {
    labels_[name] = here();
    return *this;
}

Asm& Asm::rel32(uint8_t op, uint8_t op2, uint32_t target) {
    code_.push_back(op);
    if (op == 0x0f) code_.push_back(op2);
    return dd(target - (here() + 4));
}

Asm& Asm::rel32(uint8_t op, uint8_t op2, const std::string& lbl) {
    code_.push_back(op);
    if (op == 0x0f) code_.push_back(op2);
    fixups_.push_back({code_.size(), Fix::Rel32, lbl});
    return dd(0);
}

Asm& Asm::jshort(uint8_t opcode, const std::string& lbl) {
    code_.push_back(opcode);
    fixups_.push_back({code_.size(), Fix::Rel8, lbl});
    code_.push_back(0);
    return *this;
}

Asm& Asm::addrOf(const std::string& lbl) {
    fixups_.push_back({code_.size(), Fix::Abs32, lbl});
    return dd(0);
}

bool Asm::finish(std::string& err) {
    if (!error_.empty()) {
        err = error_;
        return false;
    }
    for (const Fixup& f : fixups_) {
        auto it = labels_.find(f.label);
        if (it == labels_.end()) {
            err = "unknown label " + f.label;
            return false;
        }
        uint32_t target = it->second, next;
        switch (f.kind) {
        case Fix::Rel32:
            next = origin_ + uint32_t(f.pos) + 4;
            {
                uint32_t v = target - next;
                std::memcpy(&code_[f.pos], &v, 4);
            }
            break;
        case Fix::Rel8: {
            next = origin_ + uint32_t(f.pos) + 1;
            int32_t d = int32_t(target - next);
            if (d < -128 || d > 127) {
                err = "short jump out of range to " + f.label;
                return false;
            }
            code_[f.pos] = uint8_t(int8_t(d));
            break;
        }
        case Fix::Abs32:
            std::memcpy(&code_[f.pos], &target, 4);
            break;
        }
    }
    return true;
}

uint32_t Asm::addr(const std::string& lbl) const {
    auto it = labels_.find(lbl);
    return it == labels_.end() ? 0 : it->second;
}

std::vector<uint8_t> relJump(uint8_t opcode, uint32_t from, uint32_t to) {
    std::vector<uint8_t> b{opcode};
    uint32_t r = to - (from + 5);
    for (int i = 0; i < 4; ++i) b.push_back(uint8_t(r >> (8 * i)));
    return b;
}

std::vector<uint8_t> dword(uint32_t v) {
    return {uint8_t(v), uint8_t(v >> 8), uint8_t(v >> 16), uint8_t(v >> 24)};
}

std::vector<uint8_t> dfloat(float v) {
    uint32_t u;
    std::memcpy(&u, &v, 4);
    return dword(u);
}

}  // namespace rw
