#pragma once
#include <string>

namespace rw {

// File overrides. A file the game opens for reading under its own folder is taken from
// <game>\Rewind\HD\<same relative path> when that file exists, e.g.
// Rewind\HD\Data\Tracks\Spa\spa11.TBF instead of Data\Tracks\Spa\spa11.TBF. The game's own files
// are never touched; removing the Rewind\HD folder brings the originals back.
// Hooks CreateFileA in the game's import table. Each override is written once to logPath (may
// be empty). Returns false if the import was not found.
bool installFileOverrides(void* gameModule, const std::wstring& gameDir, const std::wstring& logPath);

// True if <game>\Rewind\HD exists (nothing to do otherwise).
bool hasFileOverrides(const std::wstring& gameDir);

// Bytes to add to the game's memory for the overrides: the game reads a stage file whole into
// its own fixed block. Twice the largest growth of a file over its original, plus a margin.
unsigned fileOverridesMemory(const std::wstring& gameDir);

}  // namespace rw
