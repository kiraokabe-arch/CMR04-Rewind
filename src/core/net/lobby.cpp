#include "lobby.h"

#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
#include <winhttp.h>

#include <algorithm>
#include <cstdarg>
#include <cstdio>
#include <cstring>
#include <deque>
#include <map>
#include <memory>

#include "links.h"

namespace rw {

namespace {

constexpr wchar_t kStunHost[] = L"stun.cloudflare.com";
constexpr uint16_t kStunPort = 3478;
constexpr ULONGLONG kStunEvery = 20000;   // keeps the router's door open while waiting for players
constexpr size_t kMaxProxies = 48;        // select() takes 64 sockets
constexpr size_t kMaxQueued = 128 * 1024; // relay data waiting to leave: better lost than late

std::wstring g_service, g_logPath;

void logLine(const char* fmt, ...) {
    if (g_logPath.empty()) return;
    FILE* f = _wfopen(g_logPath.c_str(), L"a");
    if (!f) return;
    va_list a;
    va_start(a, fmt);
    SYSTEMTIME t;
    GetLocalTime(&t);
    fprintf(f, "  Online: %02u:%02u:%02u ", t.wHour, t.wMinute, t.wSecond);
    vfprintf(f, fmt, a);
    fputc('\n', f);
    va_end(a);
    fclose(f);
}

struct Lock {
    SRWLOCK& l;
    explicit Lock(SRWLOCK& s) : l(s) { AcquireSRWLockExclusive(&l); }
    ~Lock() { ReleaseSRWLockExclusive(&l); }
};

// For the launcher, which cannot see into the game: "state code players error" in a file of its choice.
void publish(const LobbyStatus& s) {
    static SRWLOCK lock = SRWLOCK_INIT;
    static std::string last;
    wchar_t path[MAX_PATH];
    const DWORD n = GetEnvironmentVariableW(L"CMR04REWIND_LOBBY", path, MAX_PATH);
    if (!n || n >= MAX_PATH) return;
    static const char* const states[] = {"off", "connecting", "open", "failed"};
    static const char* const errors[] = {"none", "notfound", "full", "busy", "noservice"};
    char b[96];
    snprintf(b, sizeof b, "%s %s %d %s %s", states[s.state], s.code.empty() ? "-" : s.code.c_str(), int(s.peers.size()) + 1, errors[s.error], s.host ? "host" : "guest");
    Lock l(lock);
    if (last == b) return;
    FILE* f = _wfopen(path, L"wb");
    if (!f) return;
    fputs(b, f);
    fclose(f);
    last = b;
}

struct Handle {  // WinHTTP
    HINTERNET h = nullptr;
    ~Handle() { if (h) WinHttpCloseHandle(h); }
};

// One lobby from the first request to the end. The three threads keep it alive between them.
class Session : public std::enable_shared_from_this<Session> {
public:
    Session(bool host, const std::string& code, uint16_t port) : host_(host), port_(port) {
        s_.state = LobbyStatus::Connecting;
        s_.host = host;
        s_.code = code;
        answered_ = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        toSend_ = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    }
    ~Session() {
        for (auto& p : proxies_) closesocket(p.s);
        if (public_ != INVALID_SOCKET) closesocket(public_);
        CloseHandle(answered_);
        CloseHandle(toSend_);
    }
    void run() {
        launch([](Session& s) { s.signal(); });
        launch([](Session& s) { s.sender(); });
        launch([](Session& s) { s.tunnel(); });
    }
    void close() {
        Lock l(lock_);
        closing_ = true;
        if (socket_) sendText("bye");
        SetEvent(toSend_);
        SetEvent(answered_);
    }
    HANDLE answered() const { return answered_; }
    LobbyStatus status() {
        Lock l(lock_);
        LobbyStatus r = s_;
        r.port = port_;
        const uint64_t now = GetTickCount64();
        for (const auto& e : links_.status(now)) {
            LobbyPeer p;
            p.id = e.first;
            p.direct = e.second.direct;
            p.rttMs = e.second.rttMs;
            p.silent = now - e.second.heardMs > 8000;
            r.peers.push_back(p);
        }
        return r;
    }

private:
    struct Proxy {
        SOCKET s;
        int peer;
        uint16_t port, remote;  // here, and at the peer
        uint64_t used;
    };
    struct Message { bool binary; std::vector<uint8_t> data; };

    void launch(void (*body)(Session&)) {
        struct Start { std::shared_ptr<Session> s; void (*body)(Session&); };
        auto* a = new Start{shared_from_this(), body};
        HANDLE t = CreateThread(nullptr, 0, [](void* p) -> DWORD {
            std::unique_ptr<Start> st(static_cast<Start*>(p));
            st->body(*st->s);
            return 0;
        }, a, 0, nullptr);
        if (t) CloseHandle(t); else delete a;
    }

    // ---- the service: a WebSocket ----

    void signal() {
        static const DWORD waits[] = {500, 1000, 2000, 5000};
        for (int failed = 0, missing = 0; !closing_;) {
            Handle session, connection, request, ws;
            const DWORD status = open(session, connection, request, ws);
            if (ws.h) {
                failed = missing = 0;
                {
                    Lock l(lock_);
                    socket_ = ws.h;
                    s_.online = true;
                    if (!addresses_.empty()) sendText("cand" + addresses_);
                }
                receive(ws.h);
                Lock l(lock_);
                socket_ = nullptr;
                s_.online = false;
                out_.clear();
            } else if (!token_ || status == 404 || status == 409) {
                // the first time an error is the answer; later the players may still be linked
                Lock l(lock_);
                s_.error = status == 404 ? LobbyStatus::NotFound : status == 409 ? LobbyStatus::Full
                         : status == 429 || status == 503 ? LobbyStatus::Busy : LobbyStatus::NoService;
                // when everybody dropped, who comes back first waits for the host; later only the links are left
                if (token_ && status == 404 && ++missing > 12) return;
                if (!token_ && (status || failed >= 2)) {
                    s_.state = LobbyStatus::Failed;
                    closing_ = true;
                    logLine("lobby not %s: %s", host_ ? "opened" : "entered", status ? std::to_string(status).c_str() : "the service does not answer");
                    SetEvent(answered_);
                    SetEvent(toSend_);
                    return;
                }
            }
            if (closing_) return;
            for (DWORD left = waits[failed < 3 ? failed : 3]; left && !closing_; left -= 100) Sleep(100);
            ++failed;
        }
    }

    // Returns the HTTP status (0: no answer); ws is set when the socket is open.
    DWORD open(Handle& session, Handle& connection, Handle& request, Handle& ws) {
        URL_COMPONENTS u = {sizeof u};
        wchar_t name[256] = {}, path[256] = {};
        u.lpszHostName = name;
        u.dwHostNameLength = 256;
        u.lpszUrlPath = path;
        u.dwUrlPathLength = 256;
        if (!WinHttpCrackUrl(g_service.c_str(), 0, 0, &u)) return 0;
        const bool secure = u.nScheme == INTERNET_SCHEME_HTTPS;
        if (!secure && wcscmp(name, L"127.0.0.1") != 0) return 0;  // plain only for the tests on this PC
        std::wstring p = path;
        while (!p.empty() && p.back() == L'/') p.pop_back();
        wchar_t query[160];
        std::wstring code(s_.code.begin(), s_.code.end());
        if (host_ && !token_) swprintf_s(query, L"/v1/host?port=%u", port_);
        else if (host_) swprintf_s(query, L"/v1/host?port=%u&code=%s&token=%016llx", port_, code.c_str(), token_);
        else if (!token_) swprintf_s(query, L"/v1/join/%s", code.c_str());
        else swprintf_s(query, L"/v1/join/%s?id=%d&token=%016llx", code.c_str(), self_, token_);
        p += query;
        session.h = WinHttpOpen(L"CMR04-Rewind", WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY, nullptr, nullptr, 0);
        if (!session.h) return 0;
        WinHttpSetTimeouts(session.h, 5000, 5000, 5000, 60000);
        connection.h = WinHttpConnect(session.h, name, u.nPort, 0);
        if (!connection.h) return 0;
        request.h = WinHttpOpenRequest(connection.h, L"GET", p.c_str(), nullptr, nullptr, nullptr, secure ? WINHTTP_FLAG_SECURE : 0);
        if (!request.h || !WinHttpSetOption(request.h, WINHTTP_OPTION_UPGRADE_TO_WEB_SOCKET, nullptr, 0)) return 0;
        if (!WinHttpSendRequest(request.h, nullptr, 0, nullptr, 0, 0, 0) || !WinHttpReceiveResponse(request.h, nullptr)) return 0;
        DWORD status = 0, size = sizeof status;
        WinHttpQueryHeaders(request.h, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER, nullptr, &status, &size, nullptr);
        if (status == 101) ws.h = WinHttpWebSocketCompleteUpgrade(request.h, 0);
        return status;
    }

    void receive(HINTERNET ws) {
        std::vector<uint8_t> all, part(16384);
        while (!closing_) {
            DWORD n = 0;
            WINHTTP_WEB_SOCKET_BUFFER_TYPE type;
            if (WinHttpWebSocketReceive(ws, part.data(), DWORD(part.size()), &n, &type) != NO_ERROR) return;
            if (type == WINHTTP_WEB_SOCKET_CLOSE_BUFFER_TYPE) return;
            if (all.size() + n > 65536) return;
            all.insert(all.end(), part.begin(), part.begin() + n);
            if (type == WINHTTP_WEB_SOCKET_BINARY_FRAGMENT_BUFFER_TYPE || type == WINHTTP_WEB_SOCKET_UTF8_FRAGMENT_BUFFER_TYPE) continue;
            Lock l(lock_);
            if (type == WINHTTP_WEB_SOCKET_BINARY_MESSAGE_BUFFER_TYPE) relayed(all);
            else told(std::string(all.begin(), all.end()));
            all.clear();
        }
    }

    // records of sender (1), length (2), data
    void relayed(const std::vector<uint8_t>& m) {
        const uint64_t now = GetTickCount64();
        for (size_t i = 0; i + 3 <= m.size();) {
            const size_t n = m[i + 1] | m[i + 2] << 8;
            if (i + 3 + n > m.size()) return;
            links_.onRelay(m[i], &m[i + 3], n, now);
            i += 3 + n;
        }
    }

    void told(const std::string& m) {
        const uint64_t now = GetTickCount64();
        char code[8];
        unsigned id, port;
        unsigned long long token;
        if (sscanf_s(m.c_str(), "lobby %7s %u %llx %u", code, unsigned(sizeof code), &id, &token, &port) == 4) {
            if (!token || id > 200 || !port || port > 65535) return;
            if (!token_) {
                self_ = int(id);
                token_ = token;
                port_ = uint16_t(port);
                links_.start(self_, token_);
                s_.code = code;
                s_.state = LobbyStatus::Open;
                logLine("lobby %s %s, player %u", code, host_ ? "opened" : "entered", id);
                if (!host_) {
                    links_.addPeer(0, now);
                    openProxy(0, port_, port_);
                    if (port_ != 30000) openProxy(0, 30000, port_);  // the game's usual port works too
                }
            }
            s_.error = LobbyStatus::None;
            SetEvent(answered_);
        } else if (!token_) {
            return;
        } else if (sscanf_s(m.c_str(), "cand %u", &id) == 1) {
            if (host_ != (id != 0)) return;
            links_.addPeer(int(id), now);
            gone_.erase(int(id));
            std::vector<Links::Addr> list;
            for (size_t at = m.find(' ', 5); at != std::string::npos; at = m.find(' ', at + 1)) {
                unsigned a, b, c, d, p;
                if (sscanf_s(m.c_str() + at, " %u.%u.%u.%u:%u", &a, &b, &c, &d, &p) != 5 || (a | b | c | d) > 255 || p > 65535) continue;
                if (a == 0 || a == 127 || a >= 224) continue;  // only addresses of a PC
                Links::Addr r;
                r.ip = a << 24 | b << 16 | c << 8 | d;
                r.port = uint16_t(p);
                list.push_back(r);
            }
            links_.setAddresses(int(id), list);
        } else if (sscanf_s(m.c_str(), "left %u", &id) == 1) {
            remove(int(id));
        } else if (sscanf_s(m.c_str(), "gone %u", &id) == 1) {
            gone_[int(id)] = now;  // off the service, perhaps still linked
        }
    }

    void remove(int id) {
        links_.removePeer(id);
        gone_.erase(id);
        for (size_t i = proxies_.size(); i-- > 0;)
            if (proxies_[i].peer == id) dropProxy(i);
        if (host_) return;
        logLine("the host closed the lobby");
        s_.state = LobbyStatus::Off;
        closing_ = true;
        SetEvent(toSend_);
    }

    // under the lock
    void sendText(const std::string& t) { queue(false, std::vector<uint8_t>(t.begin(), t.end())); }
    void queue(bool binary, std::vector<uint8_t> d) {
        size_t waiting = d.size();
        for (const Message& m : out_) waiting += m.data.size();
        if (binary && waiting > kMaxQueued) return;
        out_.push_back({binary, std::move(d)});
        SetEvent(toSend_);
    }

    void sender() {
        ULONGLONG last = GetTickCount64();
        for (bool more = true; more;) {
            WaitForSingleObject(toSend_, 1000);
            more = !closing_;
            for (;;) {
                Message m;
                HINTERNET ws;
                {
                    Lock l(lock_);
                    ws = socket_;
                    if (!ws) break;
                    if (!out_.empty()) {
                        m = std::move(out_.front());
                        out_.pop_front();
                    } else if (GetTickCount64() - last > 25000) {
                        m.data = {'p', 'i', 'n', 'g'};
                        m.binary = false;
                    } else {
                        break;
                    }
                }
                last = GetTickCount64();
                if (WinHttpWebSocketSend(ws, m.binary ? WINHTTP_WEB_SOCKET_BINARY_MESSAGE_BUFFER_TYPE : WINHTTP_WEB_SOCKET_UTF8_MESSAGE_BUFFER_TYPE,
                                         m.data.data(), DWORD(m.data.size())) != NO_ERROR) break;
            }
        }
        // the lobby is over: this ends the wait of receive()
        HINTERNET ws;
        {
            Lock l(lock_);
            ws = socket_;
        }
        if (ws) WinHttpWebSocketShutdown(ws, WINHTTP_WEB_SOCKET_SUCCESS_CLOSE_STATUS, nullptr, 0);
    }

    // ---- the datagrams ----

    static SOCKET udp(uint32_t ip, uint16_t port) {
        SOCKET s = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
        if (s == INVALID_SOCKET) return s;
        sockaddr_in a = address(ip, port);
        u_long on = 1;
        BOOL off = FALSE;
        DWORD n;
        WSAIoctl(s, _WSAIOW(IOC_VENDOR, 12), &off, sizeof off, nullptr, 0, &n, nullptr, nullptr);  // SIO_UDP_CONNRESET
        if (bind(s, reinterpret_cast<sockaddr*>(&a), sizeof a) != 0 || ioctlsocket(s, FIONBIO, &on) != 0) {
            closesocket(s);
            return INVALID_SOCKET;
        }
        return s;
    }
    static sockaddr_in address(uint32_t ip, uint16_t port) {
        sockaddr_in a = {};
        a.sin_family = AF_INET;
        a.sin_addr.s_addr = htonl(ip);
        a.sin_port = htons(port);
        return a;
    }

    Proxy* openProxy(int peer, uint16_t port, uint16_t remote) {
        for (Proxy& p : proxies_)
            if (p.peer == peer && p.port == port) return &p;
        if (proxies_.size() >= kMaxProxies) {
            size_t oldest = 0;
            for (size_t i = 1; i < proxies_.size(); ++i)
                if (proxies_[i].used < proxies_[oldest].used) oldest = i;
            dropProxy(oldest);
        }
        SOCKET s = udp(kLobbyNet + uint32_t(peer) + 1, port);
        if (s == INVALID_SOCKET) {
            logLine("port %u of player %d not available (%d)", port, peer, WSAGetLastError());
            return nullptr;
        }
        proxies_.push_back({s, peer, port, remote, GetTickCount64()});
        return &proxies_.back();
    }
    void dropProxy(size_t i) {
        closesocket(proxies_[i].s);
        proxies_.erase(proxies_.begin() + i);
    }

    // Data of a player for the game. Only the ports the game uses for the lobby can be reached:
    // the host's own, or those the game has written from.
    void toGame(int peer, uint16_t from, uint16_t to, const uint8_t* d, size_t n) {
        const uint64_t now = GetTickCount64();
        if (host_ ? to != port_ : !gamePorts_.count(to)) return;
        Proxy* p = nullptr;
        if (host_) p = openProxy(peer, from, from);
        else
            for (Proxy& q : proxies_)
                if (q.peer == peer && q.remote == from && (!p || q.port == gamePorts_[to])) p = &q;
        if (!p) return;
        p->used = now;
        sockaddr_in a = address(INADDR_LOOPBACK, to);
        sendto(p->s, reinterpret_cast<const char*>(d), int(n), 0, reinterpret_cast<sockaddr*>(&a), sizeof a);
    }

    void tunnel() {
        const char* mode = std::getenv("CMR04REWIND_NET");  // for the tests: "relay" never goes straight
        const bool relayOnly = mode && std::strcmp(mode, "relay") == 0;
        std::map<int, std::vector<uint8_t>> pending;  // of this turn, for the relay
        {
            Lock l(lock_);
            public_ = udp(INADDR_ANY, 0);
            links_.sendUdp = [this, relayOnly](Links::Addr to, const uint8_t* d, size_t n) {
                if (relayOnly) return;
                sockaddr_in a = address(to.ip, to.port);
                sendto(public_, reinterpret_cast<const char*>(d), int(n), 0, reinterpret_cast<sockaddr*>(&a), sizeof a);
            };
            links_.sendRelay = [&pending](int peer, const uint8_t* d, size_t n) {
                auto& b = pending[0];
                b.push_back(uint8_t(peer));
                b.push_back(uint8_t(n));
                b.push_back(uint8_t(n >> 8));
                b.insert(b.end(), d, d + n);
            };
            links_.deliver = [this](int peer, uint16_t from, uint16_t to, const uint8_t* d, size_t n) { toGame(peer, from, to, d, n); };
        }
        sockaddr_in stun = {};
        ULONGLONG lastStun = 0, lastFlush = 0;
        uint8_t stunId[12] = {};
        std::vector<uint8_t> b(65536);
        ULONGLONG lastPublish = 0;
        while (!closing_) {
            ULONGLONG now = GetTickCount64();
            if (now - lastPublish >= 500) {
                const LobbyStatus s = status();
                publish(s);
                logPeers(s, now);
                lastPublish = now;
            }
            if (!stun.sin_family) stun = resolveStun(lastStun, now);
            fd_set set;
            FD_ZERO(&set);
            bool busy;
            {
                Lock l(lock_);
                if (stun.sin_family && (!lastStun || now - lastStun >= (reflexive_.port ? kStunEvery : 1000))) {
                    uint8_t q[20] = {0, 1, 0, 0, 0x21, 0x12, 0xa4, 0x42};
                    LARGE_INTEGER c;
                    QueryPerformanceCounter(&c);
                    std::memcpy(stunId, &c, 8);
                    std::memcpy(q + 8, stunId, 12);
                    sendto(public_, reinterpret_cast<char*>(q), sizeof q, 0, reinterpret_cast<sockaddr*>(&stun), sizeof stun);
                    lastStun = now;
                    tellAddresses();
                }
                if (token_) links_.tick(now);
                for (const auto& e : links_.status(now))
                    if (gone_.count(e.first) && now - gone_[e.first] > 30000 && now - e.second.heardMs > 30000) {
                        remove(e.first);
                        break;
                    }
                if (public_ != INVALID_SOCKET) FD_SET(public_, &set);
                for (const Proxy& p : proxies_) FD_SET(p.s, &set);
                busy = !links_.status(now).empty();
            }
            timeval t = {0, busy ? 5000 : 50000};
            const int ready = set.fd_count ? select(0, &set, nullptr, nullptr, &t) : (Sleep(20), 0);
            Lock l(lock_);
            now = GetTickCount64();
            if (ready > 0) {
                sockaddr_in from;
                int n, size;
                for (int k = 0; k < 256 && public_ != INVALID_SOCKET; ++k) {
                    size = sizeof from;
                    n = recvfrom(public_, reinterpret_cast<char*>(b.data()), int(b.size()), 0, reinterpret_cast<sockaddr*>(&from), &size);
                    if (n < 0) break;
                    if (n >= 20 && from.sin_addr.s_addr == stun.sin_addr.s_addr && std::memcmp(&b[8], stunId, 12) == 0) readStun(b.data(), size_t(n));
                    else if (token_ && !relayOnly) {
                        Links::Addr a;
                        a.ip = ntohl(from.sin_addr.s_addr);
                        a.port = ntohs(from.sin_port);
                        links_.onUdp(a, b.data(), size_t(n), now);
                    }
                }
                for (size_t i = 0; i < proxies_.size(); ++i) {
                    for (int k = 0; k < 256; ++k) {
                        size = sizeof from;
                        n = recvfrom(proxies_[i].s, reinterpret_cast<char*>(b.data()), int(b.size()), 0, reinterpret_cast<sockaddr*>(&from), &size);
                        if (n < 0) break;
                        if (ntohl(from.sin_addr.s_addr) >> 24 != 127) continue;
                        proxies_[i].used = now;
                        const uint16_t game = ntohs(from.sin_port);
                        if (!host_) gamePorts_[game] = proxies_[i].port;
                        links_.send(proxies_[i].peer, game, proxies_[i].remote, b.data(), size_t(n), now);
                    }
                }
            }
            // what goes through the relay leaves in one message every few milliseconds
            auto& r = pending[0];
            if (!r.empty() && (now - lastFlush >= 15 || r.size() > 8000)) {
                if (socket_) queue(true, r);
                r.clear();
                lastFlush = now;
            }
        }
        LobbyStatus end = status();
        if (end.state != LobbyStatus::Failed) end.state = LobbyStatus::Off;
        end.peers.clear();
        publish(end);
    }

    // Who comes, how each one is linked and every change of it, for who reads the log after a match.
    // No addresses. Only the tunnel's thread comes here.
    void logPeers(const LobbyStatus& s, ULONGLONG now) {
        for (auto it = told_.begin(); it != told_.end();) {
            const int id = it->first;
            if (std::none_of(s.peers.begin(), s.peers.end(), [id](const LobbyPeer& p) { return p.id == id; })) {
                logLine("player %d left", id);
                it = told_.erase(it);
            } else {
                ++it;
            }
        }
        for (const LobbyPeer& p : s.peers) {
            Told& t = told_.emplace(p.id, Told{now, -1}).first->second;
            const int way = p.silent ? 2 : p.direct ? 1 : 0;
            if (way == t.way || linesLeft_ <= 0) continue;
            if (!way && now - t.since < 5000) continue;  // still trying the straight way
            t.way = way;
            --linesLeft_;
            if (way == 1) logLine("player %d linked directly, %d ms", p.id, p.rttMs);
            else logLine(way ? "player %d does not answer" : "player %d linked through the relay", p.id);
        }
    }

    static sockaddr_in resolveStun(ULONGLONG& last, ULONGLONG now) {
        sockaddr_in a = {};
        if (last && now - last < 5000) return a;
        last = now;
        ADDRINFOW hint = {}, *r = nullptr;
        hint.ai_family = AF_INET;
        hint.ai_socktype = SOCK_DGRAM;
        if (GetAddrInfoW(kStunHost, nullptr, &hint, &r) == 0 && r) {
            a = *reinterpret_cast<sockaddr_in*>(r->ai_addr);
            a.sin_port = htons(kStunPort);
            last = 0;
        }
        if (r) FreeAddrInfoW(r);
        return a;
    }

    // the address our router shows: XOR-MAPPED-ADDRESS
    void readStun(const uint8_t* d, size_t n) {
        if (d[0] != 1 || d[1] != 1) return;
        for (size_t i = 20; i + 4 <= n;) {
            const size_t type = d[i] << 8 | d[i + 1], len = d[i + 2] << 8 | d[i + 3];
            if (i + 4 + len > n) return;
            if (type == 0x20 && len >= 8 && d[i + 5] == 1) {
                Links::Addr a;
                a.port = uint16_t((d[i + 6] << 8 | d[i + 7]) ^ 0x2112);
                a.ip = (uint32_t(d[i + 8]) << 24 | d[i + 9] << 16 | d[i + 10] << 8 | d[i + 11]) ^ 0x2112a442;
                if (a == reflexive_) return;
                reflexive_ = a;
                tellAddresses();
                return;
            }
            i += 4 + ((len + 3) & ~size_t(3));
        }
    }

    // where the others may find this PC: its own addresses and the router's
    void tellAddresses() {
        sockaddr_in me;
        int size = sizeof me;
        if (getsockname(public_, reinterpret_cast<sockaddr*>(&me), &size) != 0) return;
        std::string t;
        char b[40];
        auto add = [&](uint32_t ip, uint16_t port) {
            snprintf(b, sizeof b, " %u.%u.%u.%u:%u", ip >> 24, ip >> 16 & 255, ip >> 8 & 255, ip & 255, port);
            if (t.find(b) == std::string::npos) t += b;
        };
        if (reflexive_.port) add(reflexive_.ip, reflexive_.port);
        char name[256];
        addrinfo hint = {}, *r = nullptr;
        hint.ai_family = AF_INET;
        int count = 0;
        if (gethostname(name, sizeof name) == 0 && getaddrinfo(name, nullptr, &hint, &r) == 0)
            for (addrinfo* i = r; i && count < 6; i = i->ai_next, ++count)
                add(ntohl(reinterpret_cast<sockaddr_in*>(i->ai_addr)->sin_addr.s_addr), ntohs(me.sin_port));
        if (r) freeaddrinfo(r);
        if (t == addresses_) return;
        addresses_ = t;
        if (socket_) sendText("cand" + t);
    }

    SRWLOCK lock_ = SRWLOCK_INIT;
    LobbyStatus s_;
    const bool host_;
    uint16_t port_;  // of the host's game
    int self_ = 0;
    uint64_t token_ = 0;
    volatile bool closing_ = false;
    HANDLE answered_, toSend_;
    HINTERNET socket_ = nullptr;
    std::deque<Message> out_;
    Links links_;
    std::vector<Proxy> proxies_;
    std::map<int, uint64_t> gone_;
    struct Told { ULONGLONG since; int way; };
    std::map<int, Told> told_;  // what the log says of each player
    int linesLeft_ = 200;
    std::map<uint16_t, uint16_t> gamePorts_;  // of the game on this PC, and the proxy each one uses
    SOCKET public_ = INVALID_SOCKET;
    Links::Addr reflexive_;
    std::string addresses_;
};

SRWLOCK g_lock = SRWLOCK_INIT;
std::shared_ptr<Session> g_session;

std::shared_ptr<Session> begin(bool host, const std::string& code, uint16_t port) {
    static WSADATA wsa;
    static bool started = WSAStartup(MAKEWORD(2, 2), &wsa) == 0;
    if (!started || g_service.empty()) return nullptr;
    auto s = std::make_shared<Session>(host, code, port);
    Lock l(g_lock);
    if (g_session) g_session->close();
    g_session = s;
    s->run();
    return s;
}

}  // namespace

void lobbySetup(const std::wstring& service, const std::wstring& logPath) {
    g_service = service;
    g_logPath = logPath;
}

void lobbyHost(uint16_t gamePort) { begin(true, "", gamePort); }

uint32_t lobbyJoin(const std::string& code, unsigned waitMs) {
    std::shared_ptr<Session> s;
    {
        Lock l(g_lock);
        s = g_session;
    }
    LobbyStatus now = s ? s->status() : LobbyStatus();
    if (!s || now.host || now.code != code || now.state == LobbyStatus::Failed) s = begin(false, code, 0);
    if (!s) return 0;
    WaitForSingleObject(s->answered(), waitMs);
    return s->status().state == LobbyStatus::Open ? kLobbyNet + 1 : 0;
}

void lobbyClose() {
    Lock l(g_lock);
    if (g_session) g_session->close();
    g_session = nullptr;
}

LobbyStatus lobbyStatus() {
    std::shared_ptr<Session> s;
    {
        Lock l(g_lock);
        s = g_session;
    }
    return s ? s->status() : LobbyStatus();
}

bool lobbyCode(const char* t, std::string& code) {
    static const char kLetters[] = "23456789ABCDEFGHJKMNPQRSTVWXYZ";
    std::string r;
    bool digit = false;
    for (; *t; ++t) {
        if (*t == ' ' || *t == '-') continue;
        const char c = char(*t >= 'a' && *t <= 'z' ? *t - 32 : *t);
        if (!std::strchr(kLetters, c) || r.size() == 6) return false;
        digit = digit || c <= '9';
        r += c;
    }
    if (r.size() != 6 || !digit) return false;
    code = r;
    return true;
}

}  // namespace rw
