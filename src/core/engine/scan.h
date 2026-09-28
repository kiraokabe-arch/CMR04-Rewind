#pragma once
#include <cstdint>
#include <string>
#include <vector>

#include "memory.h"

namespace rw {

// Byte pattern such as "8b 44 24 ?? 84 c0" ("??" matches any byte).
struct Pattern {
    std::vector<uint8_t> bytes;
    std::vector<uint8_t> mask;  // 1 = must match
    bool parse(const char* text);
    size_t size() const { return bytes.size(); }
};

// Every match in the executable sections, up to maxHits.
std::vector<uint32_t> findAll(const Memory& mem, const Pattern& p, size_t maxHits = 4);

// True if the bytes at va match the pattern text.
bool matches(const Memory& mem, uint32_t va, const char* patternText);

// "8b 44 24 0c" -> bytes; returns false on malformed text or wildcards.
bool parseHex(const char* text, std::vector<uint8_t>& out);
std::string toHex(const uint8_t* p, size_t n);

}  // namespace rw
