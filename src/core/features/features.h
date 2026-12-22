#pragma once

namespace rw {

struct Context;

// Each feature reads its options from ctx.cfg, applies itself in one transaction and logs the
// outcome. Returns true if applied, false if off or not compatible. Order matters: split-screen
// features use the field of view actually applied, three columns build on the vertical split.
bool featureFov(Context& ctx);
bool featureWidescreenHud(Context& ctx);
bool featureWidescreenText(Context& ctx);
bool featureGrass(Context& ctx);
bool featureObjects(Context& ctx);
bool featureDetail(Context& ctx);
bool featureSplitVertical(Context& ctx);
bool featureSplitThree(Context& ctx);
bool featureUnlockAll(Context& ctx);
bool featureQuickRaceClass(Context& ctx);
bool featureFinishBox(Context& ctx);
bool featureSkipIntros(Context& ctx);
bool featureSeparatePedals(Context& ctx);
bool featureTriggerPedals(Context& ctx);
bool featureChaseCamera(Context& ctx);
bool featureHudElements(Context& ctx);
bool featureGameMemory(Context& ctx);
bool featureSharpInterface(Context& ctx);
bool featureServerAnswers(Context& ctx);
bool featureDisplayModes(Context& ctx);
bool featureOwnFolder(Context& ctx);

}  // namespace rw
