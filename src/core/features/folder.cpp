// The game takes its files from the folder its installer wrote in the registry (INSTALL_PATH). In a
// copy that was never installed there is none: the game falls back on the folder of its developers,
// "D:\cmr4_pc_data", records it, finds no file and crashes on the first picture. Here it uses the
// folder cmr4.exe is in, whenever that has the game's Data folder.
#include <windows.h>

#include <cstring>

#include "features.h"
#include "../engine/patch.h"

namespace rw {

namespace {

using ReadText = void(__stdcall*)(const char*, const char*, char*, const char*);
ReadText g_read = nullptr;
char g_folder[MAX_PATH] = "";  // without the last backslash, empty: as the registry says

// The game formats this path as text of its own and adds file names to it in 260-byte buffers.
bool findFolder() {
    char path[MAX_PATH];
    wchar_t wide[MAX_PATH];
    const DWORD n = GetModuleFileNameW(nullptr, wide, MAX_PATH);
    BOOL lost = FALSE;
    if (!n || n >= MAX_PATH || !WideCharToMultiByte(CP_ACP, WC_NO_BEST_FIT_CHARS, wide, -1, path, MAX_PATH, nullptr, &lost) || lost) return false;
    char* slash = std::strrchr(path, '\\');
    if (!slash || slash - path > 160 || std::strchr(path, '%')) return false;
    std::strcpy(slash, "\\Data");
    const DWORD a = GetFileAttributesA(path);
    if (a == INVALID_FILE_ATTRIBUTES || !(a & FILE_ATTRIBUTE_DIRECTORY)) return false;
    *slash = 0;
    std::strcpy(g_folder, path);
    return true;
}

void __stdcall readFolder(const char* key, const char* name, char* out, const char* otherwise) {
    if (*g_folder)
        std::strcpy(out, g_folder);
    else
        g_read(key, name, out, otherwise);
}

}  // namespace

bool featureOwnFolder(Context& ctx) {
    Tx tx(ctx, "OwnFolder");
    const uint32_t site = tx.sym("site_install_path");
    if (tx.failed() || !tx.expect(site, "e8 ?? ?? ?? ??")) return tx.commit();
    g_read = reinterpret_cast<ReadText>(uintptr_t(branchTarget(ctx.mem, site)));
    tx.hook(site, 5, 0xe8, uint32_t(uintptr_t(&readFolder)));
    if (!tx.commit()) return false;
    if (!findFolder()) ctx.log.line("%25sno Data folder next to the game, or a path it cannot read: the registry decides", "");
    return true;
}

}  // namespace rw
