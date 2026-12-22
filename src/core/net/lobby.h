#pragma once
#include <cstdint>
#include <string>
#include <vector>

namespace rw {

// A lobby opened with a code. The game keeps its own network code and believes the other players
// are on this PC: each of them is an address of 127.77.0.x, behind which Rewind carries the
// datagrams to the other PC, straight or through the relay (links.h). A small web service (see
// online/) hands out the codes and introduces the players to each other.
struct LobbyPeer {
    int id = 0;
    bool direct = false;  // otherwise through the relay
    int rttMs = -1;
    bool silent = false;  // nothing heard for a while
};
struct LobbyStatus {
    enum State { Off, Connecting, Open, Failed };
    enum Error { None, NotFound, Full, Busy, NoService };
    State state = Off;
    Error error = None;
    bool host = false, online = false;  // online: the service answers (the straight links do without)
    std::string code;
    uint16_t port = 0;    // of the host's game
    std::vector<LobbyPeer> peers;
};

constexpr uint32_t kLobbyNet = 0x7f4d0000;  // 127.77.0.0; player n is .n+1

void lobbySetup(const std::wstring& service, const std::wstring& logPath);
void lobbyHost(uint16_t gamePort);
// Enters the lobby and waits, at most waitMs, for the answer. Returns the address (host byte
// order) where the game finds the host, or 0.
uint32_t lobbyJoin(const std::string& code, unsigned waitMs);
void lobbyClose();
LobbyStatus lobbyStatus();
// Six letters and digits, one digit at least, without those easily mistaken; made upper case.
bool lobbyCode(const char* text, std::string& code);

}  // namespace rw
