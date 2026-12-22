#include "links.h"

#include <cstring>

namespace rw {

namespace {
// datagram: "R4", type, sender, token of the lobby (8), then
//   ping, pong: time of the ping (8)      data: source port (2), destination port (2), bytes
enum : uint8_t { kPing = 1, kPong = 2, kData = 3 };
constexpr size_t kHeader = 12;
}  // namespace

void Links::start(int self, uint64_t token) {
    peers_.clear();
    self_ = self;
    token_ = token;
}

void Links::addPeer(int id, uint64_t now) {
    if (id == self_ || peers_.count(id)) return;
    Peer p;
    p.since = p.heard = now;
    peers_[id] = p;
}

void Links::removePeer(int id) { peers_.erase(id); }

void Links::setAddresses(int id, const std::vector<Addr>& list) {
    auto it = peers_.find(id);
    if (it == peers_.end()) return;
    for (const Addr& a : list) {
        if (!a.ip || !a.port || it->second.paths.size() >= kMaxPaths) continue;
        bool known = false;
        for (const Path& p : it->second.paths) known = known || p.addr == a;
        if (known) continue;
        Path p;
        p.addr = a;
        it->second.paths.push_back(p);
    }
    it->second.lastPing = 0;
}

size_t Links::header(uint8_t* out, uint8_t type) const {
    out[0] = 'R';
    out[1] = '4';
    out[2] = type;
    out[3] = uint8_t(self_);
    std::memcpy(out + 4, &token_, 8);
    return kHeader;
}

bool Links::direct(const Peer& p, uint64_t now) {
    return p.best >= 0 && p.paths[p.best].answered && now - p.paths[p.best].answered < kDirectTimeout;
}

bool Links::send(int id, uint16_t from, uint16_t to, const uint8_t* data, size_t n, uint64_t now) {
    auto it = peers_.find(id);
    if (it == peers_.end() || n > kMaxData) return false;
    uint8_t b[kHeader + 4 + kMaxData];
    size_t h = header(b, kData);
    std::memcpy(b + h, &from, 2);
    std::memcpy(b + h + 2, &to, 2);
    std::memcpy(b + h + 4, data, n);
    if (direct(it->second, now))
        sendUdp(it->second.paths[it->second.best].addr, b, h + 4 + n);
    else
        sendRelay(id, b + h, 4 + n);  // the service knows the sender
    return true;
}

void Links::ping(Peer& p, uint64_t now, bool all) {
    uint8_t b[kHeader + 8];
    size_t h = header(b, kPing);
    std::memcpy(b + h, &now, 8);
    for (size_t i = 0; i < p.paths.size(); ++i)
        if (all || int(i) == p.best) sendUdp(p.paths[i].addr, b, sizeof b);
    p.lastPing = now;
}

// The quickest address that still answers; the one in use is kept unless another is clearly better.
void Links::choose(Peer& p, uint64_t now) {
    int best = direct(p, now) ? p.best : -1;
    for (size_t i = 0; i < p.paths.size(); ++i) {
        const Path& c = p.paths[i];
        if (!c.answered || now - c.answered >= kDirectTimeout) continue;
        if (best < 0 || c.rtt + 5 < p.paths[best].rtt) best = int(i);
    }
    p.best = best;
}

void Links::onUdp(Addr from, const uint8_t* d, size_t n, uint64_t now) {
    if (n < kHeader || d[0] != 'R' || d[1] != '4' || std::memcmp(d + 4, &token_, 8) != 0) return;
    auto it = peers_.find(d[3]);
    if (it == peers_.end()) return;
    Peer& p = it->second;
    int path = -1;
    for (size_t i = 0; i < p.paths.size(); ++i)
        if (p.paths[i].addr == from) path = int(i);
    if (d[2] == kPing && n == kHeader + 8) {
        // a router may show another address than the one the peer was told: learn it from here
        if (path < 0 && p.paths.size() < kMaxPaths) {
            Path c;
            c.addr = from;
            p.paths.push_back(c);
            p.lastPing = 0;
        }
        uint8_t b[kHeader + 8];
        size_t h = header(b, kPong);
        std::memcpy(b + h, d + kHeader, 8);
        sendUdp(from, b, sizeof b);
        p.heard = now;
    } else if (d[2] == kPong && n == kHeader + 8 && path >= 0) {
        uint64_t sent;
        std::memcpy(&sent, d + kHeader, 8);
        if (sent > now || now - sent > 10000) return;
        Path& c = p.paths[path];
        int rtt = int(now - sent);
        c.rtt = c.rtt < 0 ? rtt : (c.rtt * 3 + rtt) / 4;
        c.answered = p.heard = now;
        choose(p, now);
    } else if (d[2] == kData && n > kHeader + 4 && n <= kHeader + 4 + kMaxData && path >= 0) {
        uint16_t src, dst;
        std::memcpy(&src, d + kHeader, 2);
        std::memcpy(&dst, d + kHeader + 2, 2);
        p.heard = now;
        deliver(it->first, src, dst, d + kHeader + 4, n - kHeader - 4);
    }
}

void Links::onRelay(int id, const uint8_t* d, size_t n, uint64_t now) {
    auto it = peers_.find(id);
    if (it == peers_.end() || n <= 4 || n > 4 + kMaxData) return;
    uint16_t src, dst;
    std::memcpy(&src, d, 2);
    std::memcpy(&dst, d + 2, 2);
    it->second.heard = now;
    deliver(id, src, dst, d + 4, n - 4);
}

void Links::tick(uint64_t now) {
    for (auto& e : peers_) {
        Peer& p = e.second;
        choose(p, now);
        const bool ok = p.best >= 0;
        // looking for a way: often at first, then now and then in case the network changes
        const uint64_t every = ok ? 1000 : now - p.since < 30000 ? 250 : 5000;
        if (!p.lastPing || now - p.lastPing >= every) ping(p, now, !ok || now - p.since < 5000);
    }
}

std::map<int, Links::Status> Links::status(uint64_t now) const {
    std::map<int, Status> r;
    for (const auto& e : peers_) {
        Status s;
        s.direct = direct(e.second, now);
        if (s.direct) s.rttMs = e.second.paths[e.second.best].rtt;
        s.heardMs = e.second.heard;
        r[e.first] = s;
    }
    return r;
}

}  // namespace rw
