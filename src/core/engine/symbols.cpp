#include "symbols.h"

#include "scan.h"

namespace rw {

const SigDef kSignatures[] = {
#include "../signatures.inc"
};
const size_t kSignatureCount = sizeof(kSignatures) / sizeof(kSignatures[0]);

const SigDef* Symbols::find(const std::string& name) {
    for (size_t i = 0; i < kSignatureCount; ++i)
        if (name == kSignatures[i].name) return &kSignatures[i];
    return nullptr;
}

Resolved Symbols::resolve(const SigDef& d) const {
    Resolved r;
    Pattern p;
    if (!p.parse(d.pattern)) {
        r.error = "malformed pattern";
        return r;
    }
    auto hits = findAll(mem_, p, 2);
    r.hits = hits.size();
    if (hits.empty()) {
        r.error = "signature not found";
        return r;
    }
    if (hits.size() > 1) {
        r.error = "signature ambiguous";
        return r;
    }
    uint32_t at = hits[0] + uint32_t(d.offset);
    switch (d.kind) {
    case SigKind::Code:
        r.va = at;
        break;
    case SigKind::Abs32:
        r.va = mem_.get<uint32_t>(at) - uint32_t(d.addend);
        if (!mem_.view(r.va, 1)) {
            r.error = "reference outside the image";
            r.va = 0;
        }
        break;
    case SigKind::Rel32:
        r.va = at + 4 + mem_.get<uint32_t>(at);
        if (!mem_.sectionOf(r.va) || !mem_.sectionOf(r.va)->executable()) {
            r.error = "call target outside code";
            r.va = 0;
        }
        break;
    }
    return r;
}

size_t Symbols::resolveAll() {
    size_t bad = 0;
    for (size_t i = 0; i < kSignatureCount; ++i)
        if (!get(kSignatures[i].name)) ++bad;
    return bad;
}

const Resolved* Symbols::cached(const std::string& name) const {
    auto it = cache_.find(name);
    return it == cache_.end() ? nullptr : &it->second;
}

uint32_t Symbols::get(const std::string& name, std::string* err) {
    auto it = cache_.find(name);
    if (it == cache_.end()) {
        const SigDef* d = find(name);
        Resolved r;
        if (d)
            r = resolve(*d);
        else
            r.error = "no signature defined";
        it = cache_.emplace(name, r).first;
    }
    if (!it->second.va && err) *err = name + ": " + it->second.error;
    return it->second.va;
}

}  // namespace rw
