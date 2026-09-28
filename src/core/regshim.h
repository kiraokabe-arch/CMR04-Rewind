#pragma once

namespace rw {

// Makes the game read WIDTH/HEIGHT from CMR04Rewind.ini instead of the registry, so the chosen
// resolution survives the game's hardware re-detection. Hooks RegQueryValueExA in the game's
// import table. Returns false if the import was not found.
bool installResolutionShim(void* gameModule, int width, int height);

// Replaces one entry of a module's import address table (matched by name); returns the
// previous function, or null if the module does not import it.
void* patchImport(struct HINSTANCE__* module, const char* dll, const char* func, void* replacement);

}  // namespace rw
