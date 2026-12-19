#include "files.h"

#include <windows.h>

#include <cstdint>
#include <cstdio>
#include <cstring>
#include <set>
#include <string>

#include "regshim.h"

namespace rw {

namespace {

using CreateFileA_t = HANDLE(WINAPI*)(LPCSTR, DWORD, DWORD, LPSECURITY_ATTRIBUTES, DWORD, DWORD, HANDLE);
CreateFileA_t g_createFile = nullptr;
std::string g_gameDir;   // with trailing backslash
std::string g_overrides; // <game>\Rewind\HD\ with trailing backslash
std::wstring g_logPath;
std::set<std::string>* g_logged = nullptr;
CRITICAL_SECTION g_lock;

const char kFolder[] = "Rewind\\HD\\";

std::string narrow(const std::wstring& w) {
    int n = WideCharToMultiByte(CP_ACP, 0, w.c_str(), int(w.size()), nullptr, 0, nullptr, nullptr);
    std::string s(size_t(n), '\0');
    WideCharToMultiByte(CP_ACP, 0, w.c_str(), int(w.size()), &s[0], n, nullptr, nullptr);
    return s;
}

void logOnce(const std::string& relative) {
    if (g_logPath.empty()) return;
    EnterCriticalSection(&g_lock);
    bool first = g_logged->insert(relative).second;
    LeaveCriticalSection(&g_lock);
    if (!first) return;
    FILE* f = _wfopen(g_logPath.c_str(), L"a");
    if (!f) return;
    fprintf(f, "  Files: %s from Rewind\\HD\n", relative.c_str());
    fclose(f);
}

HANDLE WINAPI createFileHook(LPCSTR name, DWORD access, DWORD share, LPSECURITY_ATTRIBUTES sa, DWORD creation, DWORD flags,
                             HANDLE tmpl) {
    if (name && creation == OPEN_EXISTING && !(access & GENERIC_WRITE)) {
        char full[MAX_PATH];
        DWORD n = GetFullPathNameA(name, MAX_PATH, full, nullptr);
        size_t dir = g_gameDir.size();
        if (n > dir && n < MAX_PATH && _strnicmp(full, g_gameDir.c_str(), dir) == 0 &&
            _strnicmp(full + dir, kFolder, sizeof kFolder - 1) != 0) {
            std::string other = g_overrides + (full + dir);
            DWORD attr = GetFileAttributesA(other.c_str());
            if (attr != INVALID_FILE_ATTRIBUTES && !(attr & FILE_ATTRIBUTE_DIRECTORY)) {
                HANDLE h = g_createFile(other.c_str(), access, share, sa, creation, flags, tmpl);
                if (h != INVALID_HANDLE_VALUE) {
                    logOnce(full + dir);
                    return h;
                }
            }
        }
    }
    return g_createFile(name, access, share, sa, creation, flags, tmpl);
}

}  // namespace

bool hasFileOverrides(const std::wstring& gameDir) {
    DWORD attr = GetFileAttributesW((gameDir + L"Rewind\\HD").c_str());
    return attr != INVALID_FILE_ATTRIBUTES && (attr & FILE_ATTRIBUTE_DIRECTORY);
}

namespace {

// Largest growth of an override over the original file, in bytes.
uint64_t largestGrowth(const std::wstring& overrides, const std::wstring& originals) {
    uint64_t most = 0;
    WIN32_FIND_DATAW fd;
    HANDLE find = FindFirstFileW((overrides + L"*").c_str(), &fd);
    if (find == INVALID_HANDLE_VALUE) return 0;
    do {
        std::wstring name = fd.cFileName;
        if (name == L"." || name == L"..") continue;
        if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) {
            uint64_t sub = largestGrowth(overrides + name + L"\\", originals + name + L"\\");
            if (sub > most) most = sub;
            continue;
        }
        uint64_t size = (uint64_t(fd.nFileSizeHigh) << 32) | fd.nFileSizeLow, original = 0;
        WIN32_FILE_ATTRIBUTE_DATA info;
        if (GetFileAttributesExW((originals + name).c_str(), GetFileExInfoStandard, &info))
            original = (uint64_t(info.nFileSizeHigh) << 32) | info.nFileSizeLow;
        if (size > original && size - original > most) most = size - original;
    } while (FindNextFileW(find, &fd));
    FindClose(find);
    return most;
}

}  // namespace

unsigned fileOverridesMemory(const std::wstring& gameDir) {
    const uint64_t mb = 1 << 20, cap = 768 * mb;  // a 32-bit game: leave room for Direct3D
    uint64_t growth = largestGrowth(gameDir + L"Rewind\\HD\\", gameDir);
    if (!growth) return 0;
    uint64_t extra = (2 * growth + 16 * mb + mb - 1) / mb * mb;
    return unsigned(extra > cap ? cap : extra);
}

bool installFileOverrides(void* gameModule, const std::wstring& gameDir, const std::wstring& logPath) {
    if (g_createFile) return true;
    g_gameDir = narrow(gameDir);
    g_overrides = g_gameDir + kFolder;
    g_logPath = logPath;
    g_logged = new std::set<std::string>();
    InitializeCriticalSection(&g_lock);
    void* old = patchImport(static_cast<HMODULE>(gameModule), "KERNEL32.dll", "CreateFileA",
                            reinterpret_cast<void*>(&createFileHook));
    if (!old) return false;
    g_createFile = reinterpret_cast<CreateFileA_t>(old);
    return true;
}

}  // namespace rw
