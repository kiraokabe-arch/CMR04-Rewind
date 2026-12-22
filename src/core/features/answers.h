#pragma once
#include <cstddef>

namespace rw {

// A value a server gave of itself, as the game can take it: the value, or something harmless.
// Long texts are copied, cut, into the buffer.
constexpr size_t kLongestValue = 63;
const char* cleanValue(const char* key, const char* value, char (&buffer)[kLongestValue + 1]);

}  // namespace rw
