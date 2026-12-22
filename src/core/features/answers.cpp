// The game trusts what a server says of itself: it uses the numbers as indices of its tables and
// prints the number of players in a buffer of a few characters, so a wrong answer closes it (known
// since 2004). Every value, whatever packet it came with, is read through one function of the
// GameSpy library, which here gives the game only what it can digest.
#include "answers.h"

#include <cstdint>
#include <cstring>

#include "../engine/asm.h"
#include "../engine/patch.h"
#include "features.h"

namespace rw {

namespace {

struct Limit {
    const char* key;
    int most;
};
// what the tables of cmr4.exe hold
constexpr Limit kLimits[] = {{"numplayers", 99}, {"maxplayers", 99}, {"gametype", 7}, {"cartype", 4}, {"damage", 3}, {"ranking", 1}, {"rally", 15}, {"password", 1}};

using GetValue = const char*(__stdcall*)(const void*, const char*, const char*);
GetValue g_getValue = nullptr;

const char* __stdcall getValue(const void* server, const char* key, const char* otherwise) {
    const char* v = g_getValue(server, key, otherwise);
    if (!v || v == otherwise) return v;
    // the game keeps a value while it asks for the next ones
    static char buffers[8][kLongestValue + 1];
    static unsigned next = 0;
    return cleanValue(key, v, buffers[next++ % 8]);
}

}  // namespace

const char* cleanValue(const char* key, const char* value, char (&buffer)[kLongestValue + 1]) {
    const size_t n = strnlen(value, kLongestValue + 1);
    for (const Limit& l : kLimits) {
        if (std::strcmp(key, l.key) != 0) continue;
        int number = 0;
        for (size_t i = 0; i < n; ++i) {
            if (n > 4 || value[i] < '0' || value[i] > '9') return "0";
            number = number * 10 + (value[i] - '0');
        }
        return number <= l.most ? value : "0";
    }
    if (std::strcmp(key, "stages") == 0) {  // up to six groups of three digits; the second is one of 8 countries
        if (n > 18 || n % 3) return "";
        for (size_t i = 0; i < n; ++i)
            if (value[i] < '0' || value[i] > (i % 3 == 1 ? '7' : '9')) return "";
        return value;
    }
    if (n <= kLongestValue) return value;
    std::memcpy(buffer, value, kLongestValue);
    buffer[kLongestValue] = 0;
    return buffer;
}

bool featureServerAnswers(Context& ctx) {
    if (!ctx.cfg.online.enabled) {
        ctx.log.line("  %-22s off", "ServerAnswers");
        return false;
    }
    Tx tx(ctx, "ServerAnswers");
    const uint32_t get = tx.sym("fn_server_value"), cave = tx.allocCode(16);
    if (tx.failed()) return tx.commit();
    Asm a(cave);  // the instructions replaced by the jump, then the rest of the function
    a.hex("55 8b ec 83 ec 0c").jmp(get + 6);
    if (!tx.emit(a, 16)) return tx.commit();
    g_getValue = reinterpret_cast<GetValue>(uintptr_t(cave));
    tx.hook(get, 6, 0xe9, uint32_t(uintptr_t(&getValue)), "55 8b ec 83 ec 0c");
    return tx.commit();
}

}  // namespace rw
