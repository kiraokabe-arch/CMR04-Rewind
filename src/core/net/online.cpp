#include "online.h"

#include <winsock2.h>
#include <windows.h>

#include <cstdio>
#include <cstring>

#include "../regshim.h"
#include "lobby.h"

namespace rw {

namespace {

constexpr char kList[] = "cmr4pc.ms9.gamespy.com", kRegister[] = "cmr4pc.master.gamespy.com";
constexpr char kCommunity[] = "cmr04.com";
constexpr uint32_t kNowhere = kLobbyNet + 250;
constexpr uint16_t kRegisterPort = 27900;

using GetHostByName = hostent*(WSAAPI*)(const char*);
using InetAddr = unsigned long(WSAAPI*)(const char*);
using Bind = int(WSAAPI*)(SOCKET, const sockaddr*, int);
using CloseSocket = int(WSAAPI*)(SOCKET);
GetHostByName g_getHostByName;
InetAddr g_inetAddr;
Bind g_bind;
CloseSocket g_closeSocket;
bool g_community = true;
const volatile uint32_t* g_mode = nullptr;
SOCKET g_hosting = INVALID_SOCKET, g_sink = INVALID_SOCKET;

hostent* found(const char* name, uint32_t ip) {
    static char text[64];
    static in_addr address;
    static char* addresses[2] = {reinterpret_cast<char*>(&address), nullptr};
    static char* aliases[1] = {nullptr};
    static hostent h;
    strncpy_s(text, name, _TRUNCATE);
    address.s_addr = htonl(ip);
    h.h_name = text;
    h.h_aliases = aliases;
    h.h_addrtype = AF_INET;
    h.h_length = 4;
    h.h_addr_list = addresses;
    return &h;
}

hostent* WSAAPI getHostByNameHook(const char* name) {
    std::string code;
    if (!name) return g_getHostByName(name);
    if (lobbyCode(name, code)) {
        const uint32_t ip = lobbyJoin(code, 6000);
        if (ip) return found(name, ip);
        WSASetLastError(WSAHOST_NOT_FOUND);
        return nullptr;
    }
    if (_stricmp(name, kRegister) == 0) {
        if (g_sink == INVALID_SOCKET) {  // someone listens, so that the game is not told of a closed port
            sockaddr_in a = {};
            a.sin_family = AF_INET;
            a.sin_addr.s_addr = htonl(kNowhere);
            a.sin_port = htons(kRegisterPort);
            g_sink = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
            if (g_sink != INVALID_SOCKET) g_bind(g_sink, reinterpret_cast<sockaddr*>(&a), sizeof a);
        }
        return found(name, kNowhere);
    }
    if (g_community && _stricmp(name, kList) == 0) return g_getHostByName(kCommunity);
    return g_getHostByName(name);
}

// The "fixed server" address is only ever read as numbers.
unsigned long WSAAPI inetAddrHook(const char* text) {
    std::string code;
    if (!text || !lobbyCode(text, code)) return g_inetAddr(text);
    const uint32_t ip = lobbyJoin(code, 6000);
    return ip ? htonl(ip) : INADDR_NONE;
}

// A host binds the port of the match; who joins lets Windows choose.
int WSAAPI bindHook(SOCKET s, const sockaddr* a, int size) {
    const int r = g_bind(s, a, size);
    if (r == 0 && size >= int(sizeof(sockaddr_in)) && *g_mode == 1) {
        const uint16_t port = ntohs(reinterpret_cast<const sockaddr_in*>(a)->sin_port);
        int type = 0, n = sizeof type;
        getsockopt(s, SOL_SOCKET, SO_TYPE, reinterpret_cast<char*>(&type), &n);
        if (port && type == SOCK_DGRAM) {
            g_hosting = s;
            lobbyHost(port);
        }
    }
    return r;
}

int WSAAPI closeSocketHook(SOCKET s) {
    if (s == g_hosting && s != INVALID_SOCKET) {
        g_hosting = INVALID_SOCKET;
        lobbyClose();
    }
    return g_closeSocket(s);
}

template <class F>
bool hook(HMODULE game, const char* name, F replacement, F& original) {
    original = reinterpret_cast<F>(patchImport(game, "WSOCK32.dll", name, reinterpret_cast<void*>(replacement)));
    return original != nullptr;
}

}  // namespace

bool installOnline(HMODULE game, const OnlineConfig& cfg, uint32_t netMode, uint32_t addressLetters, const std::wstring& logPath) {
    if (!netMode) return false;
    g_mode = reinterpret_cast<const volatile uint32_t*>(uintptr_t(netMode));
    g_community = cfg.community;
    lobbySetup(cfg.service, logPath);
    // the address field only takes what is in this list
    static const char letters[] = "0123456789.ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
    if (addressLetters) {
        auto list = reinterpret_cast<const char**>(uintptr_t(addressLetters));
        if (std::strcmp(*list, "0123456789.") == 0) *list = letters;
    }
    return hook(game, "closesocket", closeSocketHook, g_closeSocket) && hook(game, "bind", bindHook, g_bind) &&
           hook(game, "gethostbyname", getHostByNameHook, g_getHostByName) && hook(game, "inet_addr", inetAddrHook, g_inetAddr);
}

}  // namespace rw
