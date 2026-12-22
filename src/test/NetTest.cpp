// Tests of the lobby links with simulated routers and simulated time: no network is used.
//   NetTest                       the tests
//   NetTest host PORT SECONDS     a lobby with a make-believe game that answers every datagram
//   NetTest join CODE SECONDS     enters it, sends 40 datagrams a second and counts the answers
// (host and join use the service in CMR04REWIND_SERVICE)
#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>

#include <cstdio>
#include <cstdlib>
#include <deque>
#include <cstring>
#include <memory>
#include <random>
#include <string>

#include "../core/net/links.h"
#include "../core/net/lobby.h"
#include "../core/features/answers.h"

using rw::Links;
using Addr = Links::Addr;

static int g_failed = 0;
static void check(bool ok, const std::string& what) {
    std::printf("%s  %s\n", ok ? "ok  " : "FAIL", what.c_str());
    if (!ok) ++g_failed;
}

enum class Nat { Open, FullCone, Restricted, PortRestricted, Symmetric, Blocked };

struct World;
struct Pc {
    World& w;
    Nat nat;
    Addr lan;
    uint32_t wan;
    uint16_t nextPort = 40000;
    struct Map { uint16_t out; Addr to; std::vector<Addr> allowed; };
    std::vector<Map> maps;
    Links links;
    int got = 0, bad = 0, relayed = 0;
    Pc(World& world, Nat n, uint32_t lanIp, uint32_t wanIp) : w(world), nat(n), lan{lanIp, 5000}, wan(wanIp) {}
};

struct World {
    struct Packet { uint64_t at; Pc* from; Addr src, dst; std::vector<uint8_t> d; bool relay; int peer; };
    std::vector<Pc*> pcs;
    std::deque<Packet> air;
    uint64_t now = 1000;
    double loss = 0;
    int delay = 20;
    bool cutDirect = false;
    std::mt19937 rnd{7};
    static bool isLan(uint32_t ip) { return ip >> 24 == 192; }

    Addr outside(Pc& p, Addr to) {  // what the router shows for a packet to that address
        if (p.nat == Nat::Open) return {p.wan, p.lan.port};
        for (auto& m : p.maps)
            if (p.nat != Nat::Symmetric || m.to == to) { m.allowed.push_back(to); return {p.wan, m.out}; }
        p.maps.push_back({p.nextPort++, to, {to}});
        return {p.wan, p.maps.back().out};
    }
    Pc* inside(Addr src, Addr dst) {
        for (Pc* p : pcs) {
            if (dst.ip != p->wan) continue;
            if (p->nat == Nat::Open) return dst.port == p->lan.port ? p : nullptr;
            if (p->nat == Nat::Blocked) return nullptr;
            for (auto& m : p->maps) {
                if (m.out != dst.port) continue;
                if (p->nat == Nat::FullCone) return p;
                for (Addr& a : m.allowed)
                    if (a.ip == src.ip && (p->nat == Nat::Restricted || a.port == src.port)) return p;
            }
        }
        return nullptr;
    }
    void add(Pc& p) {
        pcs.push_back(&p);
        p.links.sendUdp = [this, &p](Addr to, const uint8_t* d, size_t n) {
            if (std::uniform_real_distribution<>(0, 1)(rnd) < loss) return;
            air.push_back({now + delay, &p, isLan(to.ip) ? p.lan : outside(p, to), to, {d, d + n}, false, 0});
        };
        p.links.sendRelay = [this, &p](int peer, const uint8_t* d, size_t n) {
            ++p.relayed;
            air.push_back({now + delay * 2, &p, {}, {}, {d, d + n}, true, peer});
        };
        p.links.deliver = [&p](int, uint16_t s, uint16_t d, const uint8_t* b, size_t n) {
            if (s == 1111 && d == 30000 && n == 50 && b[0] == 0x5a && b[49] == 0xa5) ++p.got; else ++p.bad;
        };
    }
    void run(uint64_t ms) {
        for (uint64_t end = now + ms; now < end; now += 10) {
            for (size_t i = 0, n = air.size(); i < n; ++i) {
                Packet k = std::move(air.front());
                air.pop_front();
                if (k.at > now) { air.push_back(std::move(k)); continue; }
                if (k.relay) { pcs[k.peer]->links.onRelay(int(k.from == pcs[1]), k.d.data(), k.d.size(), now); continue; }
                if (cutDirect) continue;
                Pc* to = nullptr;
                if (isLan(k.dst.ip)) {  // reached only behind the same router
                    for (Pc* p : pcs) if (p->lan == k.dst && p->wan == k.from->wan) to = p;
                } else to = inside(k.src, k.dst);
                if (to) to->links.onUdp(k.src, k.d.data(), k.d.size(), now);
            }
            for (Pc* p : pcs) p->links.tick(now);
        }
    }
};

struct Pair {
    World w;
    Pc a, b;
    Pair(Nat na, Nat nb, bool sameHouse = false)
        : a(w, na, 0xC0A80102, 0x50000001), b(w, nb, 0xC0A80103, sameHouse ? 0x50000001 : 0x50000002) {
        if (!sameHouse) b.lan.ip = 0xC0A80503;
        w.add(a);
        w.add(b);
        const Addr stun{0x01010101, 3478};
        a.links.start(0, 0x1122334455667788);
        b.links.start(1, 0x1122334455667788);
        a.links.addPeer(1, w.now);
        b.links.addPeer(0, w.now);
        std::vector<Addr> la{a.lan, w.outside(a, stun)}, lb{b.lan, w.outside(b, stun)};
        a.links.setAddresses(1, lb);
        b.links.setAddresses(0, la);
    }
    bool say(Pc& from, int to) {
        uint8_t d[50] = {0x5a};
        d[49] = 0xa5;
        return from.links.send(to, 1111, 30000, d, sizeof d, w.now);
    }
    bool direct() { return a.links.status(w.now)[1].direct && b.links.status(w.now)[0].direct; }
};

static void say(const char* what) {
    rw::LobbyStatus s = rw::lobbyStatus();
    std::printf("%s state %d error %d online %d code %s", what, s.state, s.error, s.online, s.code.c_str());
    for (auto& p : s.peers) std::printf(" | player %d %s %d ms%s", p.id, p.direct ? "direct" : "relay", p.rttMs, p.silent ? " silent" : "");
    std::printf("\n");
    std::fflush(stdout);
}

static int live(int argc, char** argv) {
    const bool host = std::strcmp(argv[1], "host") == 0;
    const int seconds = argc > 3 ? std::atoi(argv[3]) : 5;
    wchar_t url[256] = {};
    GetEnvironmentVariableW(L"CMR04REWIND_SERVICE", url, 256);
    const wchar_t* log = _wgetenv(L"NETTEST_LOG");
    rw::lobbySetup(url, log ? log : L"");
    WSADATA wsa;
    WSAStartup(MAKEWORD(2, 2), &wsa);
    SOCKET s = socket(AF_INET, SOCK_DGRAM, 0);
    sockaddr_in a = {}, from;
    a.sin_family = AF_INET;
    a.sin_port = htons(host ? uint16_t(std::atoi(argv[2])) : 0);
    if (bind(s, reinterpret_cast<sockaddr*>(&a), sizeof a) != 0) return 2;
    DWORD wait = 5;
    setsockopt(s, SOL_SOCKET, SO_RCVTIMEO, reinterpret_cast<char*>(&wait), sizeof wait);
    if (host) {
        rw::lobbyHost(uint16_t(std::atoi(argv[2])));
    } else {
        std::string code;
        if (!rw::lobbyCode(argv[2], code)) return 3;
        a.sin_addr.s_addr = htonl(rw::lobbyJoin(code, 8000));
        a.sin_port = htons(rw::lobbyStatus().port);
        say("joined:");
        if (!a.sin_addr.s_addr) return 4;
    }
    int sent = 0, back = 0, wrong = 0, reports = 0;
    long long total = 0;
    const ULONGLONG start = GetTickCount64();
    ULONGLONG next = start;
    char b[2048];
    for (ULONGLONG now = start; now - start < ULONGLONG(seconds) * 1000; now = GetTickCount64()) {
        if (now - start > ULONGLONG(reports) * 1000) { say(host ? "host:" : "join:"); ++reports; }
        if (!host && now >= next && now - start < ULONGLONG(seconds) * 1000 - 700) {
            const int n = 40 + (sent * 37) % 1200;
            std::memset(b, sent & 0x7f, sizeof b);
            std::memcpy(b, &now, 8);
            sendto(s, b, n, 0, reinterpret_cast<sockaddr*>(&a), sizeof a);
            ++sent;
            next += 25;
        }
        int size = sizeof from;
        const int n = recvfrom(s, b, sizeof b, 0, reinterpret_cast<sockaddr*>(&from), &size);
        if (n <= 0) continue;
        if (host) { sendto(s, b, n, 0, reinterpret_cast<sockaddr*>(&from), size); ++back; continue; }
        ULONGLONG at;
        std::memcpy(&at, b, 8);
        if (n < 40 || from.sin_addr.s_addr != a.sin_addr.s_addr || from.sin_port != a.sin_port) { ++wrong; continue; }
        ++back;
        total += GetTickCount64() - at;
    }
    say("end:");
    if (host) std::printf("RESULT answered %d\n", back);
    else std::printf("RESULT sent %d back %d wrong %d average %lld ms\n", sent, back, wrong, back ? total / back : -1);
    rw::lobbyClose();
    Sleep(400);
    return 0;
}

int main(int argc, char** argv) {
    if (argc > 2) return live(argc, argv);
    {
        std::string c;
        check(rw::lobbyCode("k7qm2p", c) && c == "K7QM2P" && rw::lobbyCode("K7Q-M2P", c), "codes");
        {
            const auto clean = [](const char* key, const std::string& value) { char b[rw::kLongestValue + 1]; return std::string(rw::cleanValue(key, value.c_str(), b)); };
            const char* good[][2] = {{"hostname", "DS1"}, {"gametype", "0"}, {"gamemode", "openwaiting"}, {"numplayers", "0"}, {"maxplayers", "8"}, {"rally", "14"}, {"stages", "120"},
                                     {"stages", "000171120"}, {"stages", ""}, {"damage", "2"}, {"ranking", "1"}, {"cartype", "4"}, {"password", "1"}, {"gamever", "1.0"}};
            bool same = true;
            for (const auto& g : good) same = same && clean(g[0], g[1]) == g[1];
            check(same, "good values stay as they are");
            const char* bad[][2] = {{"numplayers", "2147483647"}, {"numplayers", "100"}, {"maxplayers", "-5"}, {"cartype", "5"}, {"gametype", "8"}, {"damage", "9"}, {"ranking", "2"}, {"rally", "16"}, {"rally", "1x"}, {"password", "99999999999"}};
            bool zero = true;
            for (const auto& g : bad) zero = zero && clean(g[0], g[1]) == "0";
            check(zero, "impossible numbers become 0");
            check(clean("stages", "180").empty() && clean("stages", "12").empty() && clean("stages", "1z0").empty() && clean("stages", std::string(21, '0')).empty(), "impossible stages are dropped");
            check(clean("hostname", std::string(400, 'A')) == std::string(63, 'A'), "long names are cut");
        }
        check(!rw::lobbyCode("SERVER", c) && !rw::lobbyCode("K7QM2", c) && !rw::lobbyCode("192.168.1.2", c) && !rw::lobbyCode("K7QM2PP", c) && !rw::lobbyCode("", c), "not codes");
    }
    const char* names[] = {"open", "full cone", "restricted", "port restricted", "symmetric", "blocked"};
    for (int i = 0; i < 6; ++i)
        for (int j = i; j < 6; ++j) {
            Pair p{Nat(i), Nat(j)};
            p.w.run(3000);
            // two symmetric routers, or one against a port restricted one, cannot be crossed
            bool want = !(j == 4 && i >= 3);
            for (int k = 0; k < 20; ++k) { p.say(p.a, 1); p.say(p.b, 0); p.w.run(40); }
            p.w.run(300);
            std::string n = std::string(names[i]) + " / " + names[j];
            if (j != 5) check(p.direct() == want, n + (want ? ": direct" : ": relay"));
            else std::printf("      %s: %s\n", n.c_str(), p.direct() ? "direct" : "relay");
            check(p.a.got == 20 && p.b.got == 20 && !p.a.bad && !p.b.bad, n + ": everything arrives");
            check(p.direct() == (p.a.relayed == 0), n + ": the relay is used only when needed");
        }
    {
        Pair p{Nat::PortRestricted, Nat::PortRestricted, true};
        p.w.run(2000);
        check(p.direct(), "same house: direct");
    }
    {
        Pair p{Nat::PortRestricted, Nat::Restricted};
        p.say(p.a, 1);
        p.w.run(200);
        check(p.b.got == 1 && p.a.relayed == 1, "data before the way is open takes the relay");
        p.w.loss = 0.2;
        p.w.run(8000);
        check(p.direct(), "20% loss: direct");
        p.w.loss = 0;
        p.w.cutDirect = true;
        p.w.run(3500);
        int before = p.b.got;
        p.say(p.a, 1);
        p.w.run(200);
        check(!p.direct() && p.b.got == before + 1, "direct way cut: the relay takes over");
        p.w.cutDirect = false;
        p.w.run(6000);
        check(p.direct(), "way open again: direct again");
    }
    {
        Pair p{Nat::Open, Nat::Open};
        p.w.run(1000);
        uint8_t d[100] = {'R', '4', 3, 1};
        int got = p.a.got, bad = p.a.bad;
        p.a.links.onUdp({0x50000002, 5000}, d, sizeof d, p.w.now);
        check(p.a.got == got && p.a.bad == bad, "wrong token refused");
        std::mt19937 r(3);
        const uint64_t token = 0x1122334455667788;
        for (int i = 0; i < 200000; ++i) {
            std::vector<uint8_t> f(r() % 80);
            for (auto& c : f) c = uint8_t(r());
            if (f.size() > 12 && i % 2) { f[0] = 'R'; f[1] = '4'; f[2] = uint8_t(r() % 5); f[3] = uint8_t(r() % 3); std::memcpy(&f[4], &token, 8); }
            if (i % 3 == 0) p.a.links.onRelay(int(r() % 3), f.data(), f.size(), p.w.now);
            else p.a.links.onUdp({r(), uint16_t(r())}, f.data(), f.size(), p.w.now);
        }
        p.w.run(500);
        check(p.direct(), "garbage does no harm");
        check(!p.say(p.a, 9), "unknown peer refused");
        std::vector<uint8_t> big(1401);
        check(!p.a.links.send(1, 1, 2, big.data(), big.size(), p.w.now), "oversized data refused");
    }
    std::printf("%s\n", g_failed ? "FAILED" : "All passed");
    return g_failed ? 1 : 0;
}
