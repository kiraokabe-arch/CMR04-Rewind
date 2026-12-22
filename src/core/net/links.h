#pragma once
#include <cstddef>
#include <cstdint>
#include <functional>
#include <map>
#include <vector>

namespace rw {

// The links between the PCs of a lobby, without sockets and clocks of their own: datagrams, the
// time and the peers' addresses go in, datagrams come out (so the tests can put any router in
// between). Every PC tries all the addresses the other one may have, from both sides at once,
// which opens the way through most routers. Until an address answers, and whenever it stops
// answering, data takes the relay.
class Links {
public:
    struct Addr {
        uint32_t ip = 0;  // host byte order
        uint16_t port = 0;
        bool operator==(const Addr& o) const { return ip == o.ip && port == o.port; }
    };
    struct Status {
        bool direct = false;
        int rttMs = -1;
        uint64_t heardMs = 0;  // last sign of life, on either way
    };
    std::function<void(Addr, const uint8_t*, size_t)> sendUdp;
    std::function<void(int, const uint8_t*, size_t)> sendRelay;                       // to a peer
    std::function<void(int, uint16_t, uint16_t, const uint8_t*, size_t)> deliver;    // from, source port, destination port

    void start(int self, uint64_t token);  // forgets every peer
    void addPeer(int id, uint64_t now);
    void removePeer(int id);
    void setAddresses(int id, const std::vector<Addr>& list);
    bool send(int id, uint16_t from, uint16_t to, const uint8_t* data, size_t n, uint64_t now);
    void onUdp(Addr from, const uint8_t* data, size_t n, uint64_t now);
    void onRelay(int id, const uint8_t* data, size_t n, uint64_t now);
    void tick(uint64_t now);
    std::map<int, Status> status(uint64_t now) const;

    static constexpr size_t kMaxData = 1400;
    static constexpr uint64_t kDirectTimeout = 3000;  // ms without an answer before the relay takes over

private:
    struct Path {
        Addr addr;
        uint64_t answered = 0;
        int rtt = -1;
    };
    struct Peer {
        std::vector<Path> paths;
        int best = -1;
        uint64_t since = 0, lastPing = 0, heard = 0;
    };
    static constexpr size_t kMaxPaths = 12;
    void ping(Peer& p, uint64_t now, bool all);
    void choose(Peer& p, uint64_t now);
    size_t header(uint8_t* out, uint8_t type) const;
    static bool direct(const Peer& p, uint64_t now);

    std::map<int, Peer> peers_;
    int self_ = 0;
    uint64_t token_ = 0;
};

}  // namespace rw
