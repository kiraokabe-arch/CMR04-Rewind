#pragma once

namespace rw {

struct Context;

// Each feature reads its options from ctx.cfg, applies itself in one transaction and logs the
// outcome. Returns true if applied, false if skipped (turned off or not compatible).
bool featureFov(Context& ctx);

}  // namespace rw
