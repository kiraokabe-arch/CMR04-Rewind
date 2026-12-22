#include "rewind.h"

#include "engine/patch.h"
#include "engine/symbols.h"
#include "features/features.h"

namespace rw {

RunResult run(Memory& mem, const Config& cfg, Log& log, int screenW, int screenH, LiveSites* live) {
    RunResult r;
    Symbols syms(mem);
    r.signatures = kSignatureCount;
    r.missing = syms.resolveAll();
    log.line("Signatures: %u of %u found", unsigned(r.signatures - r.missing), unsigned(r.signatures));
    for (size_t i = 0; i < kSignatureCount; ++i) {
        const Resolved* s = syms.cached(kSignatures[i].name);
        if (s && !s->va) log.line("  missing %-26s %s", kSignatures[i].name, s->error.c_str());
    }
    r.compatible = r.missing * 2 < r.signatures;
    if (!r.compatible) {
        log.line("This does not look like a compatible Colin McRae Rally 04 executable: nothing changed.");
        return r;
    }
    log.line("Options: %s", cfg.summary().c_str());
    log.line("Features:");
    Context ctx{mem, syms, cfg, log, screenW, screenH, live};
    bool (*features[])(Context&) = {featureFov,           featureWidescreenHud,  featureWidescreenText, featureGrass,
                                    featureObjects,       featureDetail,         featureSplitVertical,
                                    featureSplitThree,    featureUnlockAll,      featureQuickRaceClass,
                                    featureFinishBox,     featureSkipIntros,
                                    featureSeparatePedals, featureTriggerPedals, featureChaseCamera,   featureHudElements,
                                    featureGameMemory,    featureSharpInterface,
                                    featureServerAnswers, featureDisplayModes, featureOwnFolder};
    for (auto f : features) {
        if (f(ctx))
            ++r.applied;
        else
            ++r.skipped;
    }
    return r;
}

}  // namespace rw
