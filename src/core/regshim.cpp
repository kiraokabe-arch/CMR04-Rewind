#include "regshim.h"

#include <windows.h>

#include <cstring>

namespace rw {

namespace {

using RegQueryValueExA_t = LONG(WINAPI*)(HKEY, LPCSTR, LPDWORD, LPDWORD, LPBYTE, LPDWORD);
RegQueryValueExA_t g_original = nullptr;
DWORD g_width = 0, g_height = 0;

LONG WINAPI queryValueHook(HKEY key, LPCSTR name, LPDWORD reserved, LPDWORD type, LPBYTE data, LPDWORD size) {
    DWORD value = 0;
    if (name && _stricmp(name, "WIDTH") == 0) value = g_width;
    if (name && _stricmp(name, "HEIGHT") == 0) value = g_height;
    if (!value) return g_original(key, name, reserved, type, data, size);
    if (type) *type = REG_DWORD;
    if (!data) {
        if (size) *size = sizeof value;
        return ERROR_SUCCESS;
    }
    if (!size || *size < sizeof value) {
        if (size) *size = sizeof value;
        return ERROR_MORE_DATA;
    }
    std::memcpy(data, &value, sizeof value);
    *size = sizeof value;
    return ERROR_SUCCESS;
}

// Replaces one entry of a module's import address table; returns the previous function.
void* patchImport(HMODULE module, const char* dll, const char* func, void* replacement) {
    auto base = reinterpret_cast<BYTE*>(module);
    auto dos = reinterpret_cast<IMAGE_DOS_HEADER*>(base);
    auto nt = reinterpret_cast<IMAGE_NT_HEADERS*>(base + dos->e_lfanew);
    const IMAGE_DATA_DIRECTORY& dir = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT];
    if (!dir.VirtualAddress) return nullptr;
    FARPROC target = GetProcAddress(GetModuleHandleA(dll), func);
    for (auto imp = reinterpret_cast<IMAGE_IMPORT_DESCRIPTOR*>(base + dir.VirtualAddress); imp->Name; ++imp) {
        if (_stricmp(reinterpret_cast<char*>(base + imp->Name), dll) != 0) continue;
        auto iat = reinterpret_cast<IMAGE_THUNK_DATA*>(base + imp->FirstThunk);
        auto names = imp->OriginalFirstThunk ? reinterpret_cast<IMAGE_THUNK_DATA*>(base + imp->OriginalFirstThunk) : nullptr;
        for (size_t i = 0; iat[i].u1.Function; ++i) {
            bool hit = false;
            if (names && !IMAGE_SNAP_BY_ORDINAL(names[i].u1.Ordinal)) {
                auto byName = reinterpret_cast<IMAGE_IMPORT_BY_NAME*>(base + names[i].u1.AddressOfData);
                hit = std::strcmp(reinterpret_cast<char*>(byName->Name), func) == 0;
            } else {
                hit = target && reinterpret_cast<FARPROC>(iat[i].u1.Function) == target;
            }
            if (!hit) continue;
            void* previous = reinterpret_cast<void*>(iat[i].u1.Function);
            DWORD old;
            VirtualProtect(&iat[i].u1.Function, sizeof(void*), PAGE_READWRITE, &old);
            iat[i].u1.Function = reinterpret_cast<ULONG_PTR>(replacement);
            VirtualProtect(&iat[i].u1.Function, sizeof(void*), old, &old);
            return previous;
        }
    }
    return nullptr;
}

}  // namespace

bool installResolutionShim(void* gameModule, int width, int height) {
    if (width <= 0 || height <= 0) return false;
    g_width = DWORD(width);
    g_height = DWORD(height);
    void* prev = patchImport(static_cast<HMODULE>(gameModule), "ADVAPI32.dll", "RegQueryValueExA",
                             reinterpret_cast<void*>(&queryValueHook));
    if (!prev) return false;
    g_original = reinterpret_cast<RegQueryValueExA_t>(prev);
    return true;
}

}  // namespace rw
