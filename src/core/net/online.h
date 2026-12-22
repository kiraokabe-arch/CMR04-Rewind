#pragma once
#include <cstdint>
#include <string>

#include "../config.h"

struct HINSTANCE__;

namespace rw {

// Puts the lobbies (lobby.h) and the community's list of matches behind the game's own network
// menus, by answering the names it looks up:
//   a lobby code, in "fixed server" or after -JOIN    enters that lobby
//   GameSpy's list of servers, closed in 2014         the one kept by cmr04.com
//   GameSpy's register of servers                     nowhere: a match opened with "Internet"
//                                                     becomes a lobby, entered only with its code
// Matches on the local network and typed addresses work as they always did.
// netMode: address of the game's 0 = LAN, 1 = Internet, 2 = fixed server; addressLetters: address of
// the pointer to the characters the "fixed server" field takes.
bool installOnline(HINSTANCE__* game, const OnlineConfig& cfg, uint32_t netMode, uint32_t addressLetters, const std::wstring& logPath);

}  // namespace rw
