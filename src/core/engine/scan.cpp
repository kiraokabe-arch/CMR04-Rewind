#include "scan.h"

#include <cstring>

namespace rw {

static int hexDigit(char c) {
    if (c >= '0' && c <= '9') return c - '0';
    if (c >= 'a' && c <= 'f') return c - 'a' + 10;
    if (c >= 'A' && c <= 'F') return c - 'A' + 10;
    return -1;
}

bool Pattern::parse(const char* text) {
    bytes.clear();
    mask.clear();
    for (const char* s = text; *s;) {
        if (*s == ' ') { ++s; continue; }
        if (s[0] == '?' && s[1] == '?') {
            bytes.push_back(0);
            mask.push_back(0);
            s += 2;
            continue;
        }
        int hi = hexDigit(s[0]), lo = s[1] ? hexDigit(s[1]) : -1;
        if (hi < 0 || lo < 0) return false;
        bytes.push_back(uint8_t(hi << 4 | lo));
        mask.push_back(1);
        s += 2;
    }
    return !bytes.empty();
}

std::vector<uint32_t> findAll(const Memory& mem, const Pattern& p, size_t maxHits) {
    std::vector<uint32_t> hits;
    if (p.bytes.empty()) return hits;
    size_t k = 0;  // first fixed byte, used to skip ahead with memchr
    while (k < p.size() && !p.mask[k]) ++k;
    for (const Section& s : mem.sections) {
        if (!s.executable() || s.size < p.size() || !mem.readable(s.va, s.size)) continue;
        const uint8_t* data = mem.view(s.va, s.size);
        if (!data) continue;
        size_t last = s.size - p.size();
        for (size_t i = 0; i <= last;) {
            if (k < p.size()) {
                const void* f = std::memchr(data + i + k, p.bytes[k], last - i + 1);
                if (!f) break;
                i = size_t(static_cast<const uint8_t*>(f) - data) - k;
            }
            size_t j = 0;
            while (j < p.size() && (!p.mask[j] || data[i + j] == p.bytes[j])) ++j;
            if (j == p.size()) {
                hits.push_back(s.va + uint32_t(i));
                if (hits.size() >= maxHits) return hits;
            }
            ++i;
        }
    }
    return hits;
}

bool matches(const Memory& mem, uint32_t va, const char* patternText) {
    Pattern p;
    if (!p.parse(patternText)) return false;
    const uint8_t* d = mem.view(va, p.size());
    if (!d) return false;
    for (size_t j = 0; j < p.size(); ++j)
        if (p.mask[j] && d[j] != p.bytes[j]) return false;
    return true;
}

bool parseHex(const char* text, std::vector<uint8_t>& out) {
    Pattern p;
    if (!p.parse(text)) return false;
    for (uint8_t m : p.mask)
        if (!m) return false;
    out = p.bytes;
    return true;
}

std::string toHex(const uint8_t* p, size_t n) {
    static const char* d = "0123456789abcdef";
    std::string s;
    for (size_t i = 0; i < n; ++i) {
        if (i) s += ' ';
        s += d[p[i] >> 4];
        s += d[p[i] & 15];
    }
    return s;
}

}  // namespace rw
