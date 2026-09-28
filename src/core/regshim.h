#pragma once

namespace rw {

// Makes the game read WIDTH/HEIGHT from CMR04Rewind.ini instead of the registry, so the chosen
// resolution survives the game's hardware re-detection. Hooks RegQueryValueExA in the game's
// import table. Returns false if the import was not found.
bool installResolutionShim(void* gameModule, int width, int height);

}  // namespace rw
