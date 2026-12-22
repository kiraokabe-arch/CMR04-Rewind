// CMR04 Rewind core: a dinput8.dll proxy. Windows loads it from the game folder because
// cmr4.exe imports DINPUT8.dll; it forwards DirectInput to the system DLL and, inside the game,
// applies the options of CMR04Rewind.ini before the game code starts.
#include <windows.h>

#include <cstdio>
#include <cstring>
#include <ctime>
#include <string>

#include "config.h"
#include "display.h"
#include "files.h"
#include "engine/memory.h"
#include "engine/symbols.h"
#include "input/input.h"
#include "live.h"
#include "log.h"
#include "net/online.h"
#include "overlay/overlay.h"
#include "quit.h"
#include "regshim.h"
#include "rewind.h"

namespace {

HMODULE g_real = nullptr;

FARPROC realExport(const char* name) {
    if (!g_real) {
        wchar_t path[MAX_PATH];
        UINT n = GetSystemDirectoryW(path, MAX_PATH);
        if (n == 0 || n > MAX_PATH - 16) return nullptr;
        wcscat_s(path, L"\\dinput8.dll");
        g_real = LoadLibraryW(path);
    }
    return g_real ? GetProcAddress(g_real, name) : nullptr;
}

std::wstring folderOf(HMODULE module) {
    wchar_t path[MAX_PATH] = {};
    GetModuleFileNameW(module, path, MAX_PATH);
    std::wstring s(path);
    size_t slash = s.find_last_of(L"\\/");
    return slash == std::wstring::npos ? L"" : s.substr(0, slash + 1);
}

// Resolution saved by the game (the 32-bit, virtualised view the game itself sees).
void gameResolution(int& w, int& h) {
    HKEY key;
    if (RegOpenKeyExA(HKEY_LOCAL_MACHINE, "SOFTWARE\\Codemasters\\Colin McRae Rally 04", 0, KEY_READ, &key) != ERROR_SUCCESS)
        return;
    DWORD v, size = sizeof v;
    if (RegQueryValueExA(key, "WIDTH", nullptr, nullptr, reinterpret_cast<BYTE*>(&v), &size) == ERROR_SUCCESS) w = int(v);
    size = sizeof v;
    if (RegQueryValueExA(key, "HEIGHT", nullptr, nullptr, reinterpret_cast<BYTE*>(&v), &size) == ERROR_SUCCESS) h = int(v);
    RegCloseKey(key);
}

// The in-game menu writes through the same memory object the features allocated from, for the
// whole life of the game.
rw::ProcessMemory* g_mem = nullptr;
rw::LiveSites g_live;

// True if the code at fn calls target within its first bytes. A push of a code address (the
// wrappers of FeatureBox push the original callback) is followed one level down.
bool callsWithin(const rw::Memory& mem, uint32_t fn, uint32_t target, int depth = 1) {
    uint8_t code[0x100];
    if (!fn || !mem.readable(fn, sizeof code) || !mem.read(fn, code, sizeof code)) return false;
    for (size_t i = 0; i + 5 <= sizeof code; ++i) {
        uint32_t imm;
        memcpy(&imm, code + i + 1, 4);
        if (code[i] == 0xe8 && fn + uint32_t(i) + 5 + imm == target) return true;
        if (code[i] == 0x68 && depth > 0 && imm != fn && callsWithin(mem, imm, target, depth - 1)) return true;
    }
    return false;
}

// The game's states whose draw callback draws a stage: the race, from the start to the results.
// Every other state is a menu or a loading screen.
void findRaceStates(const rw::Memory& mem, rw::InputConfig& input) {
    rw::Symbols syms(mem);
    uint32_t machine = syms.get("g_state_machine"), states = syms.get("t_states"), world = syms.get("fn_world_draw");
    if (!machine || !states || !world) return;
    int found = 0;
    for (uint32_t i = 0; i < 128 && mem.readable(states + 8 * i, 8); ++i)
        if (callsWithin(mem, mem.get<uint32_t>(states + 8 * i + 4), world)) {
            input.raceStates[i / 8] |= uint8_t(1 << (i % 8));
            ++found;
        }
    if (found) input.stateMachine = machine;
}

// The game is built with Intel's OpenMP runtime of 2003, which starts one worker thread per
// logical processor and keeps them spinning (Sleep(0) in a loop) between parallel sections.
// With 16 logical processors that is 15 threads at full load doing nothing, and the game's own
// threads, the renderer and Windows are left to fight for what is left. Before the runtime
// starts (it reads these at its first parallel section), the workers are told to sleep as soon
// as they have nothing to do, and there are no more of them than the game ever had in mind.
// Values the user has set in the environment are left alone.
const char* tameOpenMp() {
    static char line[96];
    char value[32];
    bool block = GetEnvironmentVariableA("KMP_BLOCKTIME", value, sizeof value) == 0;
    bool count = GetEnvironmentVariableA("OMP_NUM_THREADS", value, sizeof value) == 0;
    SYSTEM_INFO si;
    GetSystemInfo(&si);
    int threads = int(si.dwNumberOfProcessors) < 4 ? int(si.dwNumberOfProcessors) : 4;
    if (block) SetEnvironmentVariableA("KMP_BLOCKTIME", "0");
    if (count) SetEnvironmentVariableA("OMP_NUM_THREADS", std::to_string(threads).c_str());
    char kept[32] = "", sleep[32] = "";
    GetEnvironmentVariableA("OMP_NUM_THREADS", kept, sizeof kept);
    GetEnvironmentVariableA("KMP_BLOCKTIME", sleep, sizeof sleep);
    snprintf(line, sizeof line, "%s worker threads of %lu processors, idle after %s ms%s", kept, si.dwNumberOfProcessors, sleep,
             block && count ? "" : " (partly set by the user)");
    return line;
}

void startInGame() {
    HMODULE game = GetModuleHandleW(nullptr);
    auto* memory = new rw::ProcessMemory(game);
    rw::ProcessMemory& mem = *memory;
    if (!mem.valid() || mem.managed()) {
        delete memory;
        return;
    }
    {
        // Only act inside Colin McRae Rally 04 (the launcher also loads this DLL to scan files).
        rw::Symbols probe(mem);
        if (!probe.get("site_fov_imm_a") || !probe.get("g_fov_table")) {
            delete memory;
            return;
        }
    }
    g_mem = memory;
    std::wstring dir = folderOf(game);
    std::wstring iniPath = dir + L"CMR04Rewind.ini";
    rw::Config cfg = rw::Config::load(iniPath);
    bool altF4 = false, overlay = false;
    {
        rw::Log log;
        if (cfg.log) log.openFile(dir + L"CMR04Rewind.log");
        char when[32];
        time_t now = time(nullptr);
        tm t;
        localtime_s(&t, &now);
        strftime(when, sizeof when, "%Y-%m-%d %H:%M:%S", &t);
        log.line("CMR04 Rewind %s, %s", rw::kVersion, when);
        int w = cfg.width, h = cfg.height;
        if (!w) gameResolution(w, h);
        rw::LiveSites* live = cfg.overlay ? &g_live : nullptr;
        if (live) {
            g_live.screenW = w;
            g_live.screenH = h;
        }
        bool hd = cfg.hdTextures && rw::hasFileOverrides(dir);
        if (hd) cfg.heapExtra = rw::fileOverridesMemory(dir);
        rw::RunResult r = rw::run(mem, cfg, log, w, h, live);
        log.line("  %-22s OK (%s)", "GameThreads", tameOpenMp());
        // When no message reaches the game for 5 seconds (menus with no mouse or keyboard input,
        // a race on a controller), Windows takes the window for hung although the game asks for
        // messages every frame, and puts a "ghost" copy in its place for a moment: the window is
        // hidden and shown again, and the screen goes black, every 5-6 seconds.
        DisableProcessWindowsGhosting();
        log.line("  %-22s OK", "NoGhostWindow");
        if (r.compatible && cfg.width) {
            bool ok = rw::installResolutionShim(game, cfg.width, cfg.height);
            log.line("  %-22s %s (%dx%d)", "Resolution", ok ? "OK" : "SKIPPED: import not found", cfg.width, cfg.height);
        }
        if (r.compatible && hd) {
            bool ok = rw::installFileOverrides(game, dir, cfg.log ? dir + L"CMR04Rewind.log" : L"");
            log.line("  %-22s %s", "HdTextures", ok ? "OK (files of Rewind\\HD replace the game's own)" : "SKIPPED: import not found");
        }
        if (r.compatible && (cfg.altF4 || cfg.overlay)) {
            // with the menu the hook is always there, so Alt+F4 can be turned on in the game
            rw::Symbols syms(mem);
            altF4 = rw::installQuit(game, syms.get("g_quit"), syms.get("g_restart"), cfg.altF4);
            log.line("  %-22s %s", "AltF4", !altF4 ? "SKIPPED: quit flag or import not found" : cfg.altF4 ? "OK" : "off (can be turned on in the game)");
        }
        if (r.compatible && cfg.online.enabled) {
            wchar_t service[256];  // for the tests
            if (GetEnvironmentVariableW(L"CMR04REWIND_SERVICE", service, 256)) cfg.online.service = service;
            rw::Symbols syms(mem);
            cfg.online.enabled = rw::installOnline(game, cfg.online, syms.get("g_net_mode"), syms.get("g_address_letters"), cfg.log ? dir + L"CMR04Rewind.log" : L"");
            log.line("  %-22s %s", "Online", cfg.online.enabled ? "OK (lobbies with a code)" : "SKIPPED: import or network mode not found");
        }
        if (r.compatible && (cfg.overlay || cfg.monitor || cfg.monitorKey || cfg.online.enabled)) {
            rw::setupOverlay(g_mem, &g_live, cfg, iniPath, altF4);
            overlay = rw::overlayEnabled();
        }
        if (r.compatible) {
            bool ok = rw::installDisplay(game, cfg.window, w, h, cfg.log ? dir + L"CMR04Rewind.log" : L"");
            if (cfg.window != rw::WindowMode::Fullscreen)
                log.line("  %-22s %s (%s)", "Window", ok ? "OK" : "SKIPPED: import not found", rw::windowModeName(cfg.window));
            overlay = overlay && ok;
        }
        if (cfg.overlay)
            log.line("  %-22s %s", "InGameMenu", overlay && rw::menuEnabled() ? "OK (menu key, or Back + Start on a controller)" : "SKIPPED");
        if (cfg.monitor || cfg.monitorKey) log.line("  %-22s %s", "PerformanceMonitor", overlay ? "OK" : "SKIPPED");
        log.line("  %-22s %s", "Controller", cfg.input.xinput ? "Xbox and DualSense controllers as DirectInput gamepads" : "off");
        log.line("Done: %d features applied, %d not applied.", r.applied, r.skipped);
    }
    // after the log above is closed: the input layer appends to the same file
    rw::InputConfig input = cfg.input;
    input.keyboardHooks = overlay || altF4;
    if (input.hudKey) {
        rw::Symbols syms(mem);
        input.hudFlag = syms.get("g_draw_osd");
    }
    if (input.xinput || cfg.online.enabled) findRaceStates(mem, input);
    rw::setupInput(input, cfg.log ? dir + L"CMR04Rewind.log" : L"");
}

}  // namespace

BOOL WINAPI DllMain(HINSTANCE self, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(self);
        startInGame();
    }
    return TRUE;
}

// ---- DirectInput forwarders ----

extern "C" HRESULT WINAPI Proxy_DirectInput8Create(HINSTANCE inst, DWORD version, REFIID iid, LPVOID* out, void* outer) {
    using Fn = HRESULT(WINAPI*)(HINSTANCE, DWORD, REFIID, LPVOID*, void*);
    auto f = reinterpret_cast<Fn>(realExport("DirectInput8Create"));
    if (!f) return E_FAIL;
    HRESULT hr = f(inst, version, iid, out, outer);
    if (SUCCEEDED(hr) && !outer) rw::wrapDirectInput(iid, out);
    return hr;
}

extern "C" HRESULT WINAPI Proxy_DllCanUnloadNow() {
    using Fn = HRESULT(WINAPI*)();
    auto f = reinterpret_cast<Fn>(realExport("DllCanUnloadNow"));
    return f ? f() : S_FALSE;
}

extern "C" HRESULT WINAPI Proxy_DllGetClassObject(REFCLSID clsid, REFIID iid, LPVOID* out) {
    using Fn = HRESULT(WINAPI*)(REFCLSID, REFIID, LPVOID*);
    auto f = reinterpret_cast<Fn>(realExport("DllGetClassObject"));
    return f ? f(clsid, iid, out) : CLASS_E_CLASSNOTAVAILABLE;
}

extern "C" HRESULT WINAPI Proxy_DllRegisterServer() {
    using Fn = HRESULT(WINAPI*)();
    auto f = reinterpret_cast<Fn>(realExport("DllRegisterServer"));
    return f ? f() : E_FAIL;
}

extern "C" HRESULT WINAPI Proxy_DllUnregisterServer() {
    using Fn = HRESULT(WINAPI*)();
    auto f = reinterpret_cast<Fn>(realExport("DllUnregisterServer"));
    return f ? f() : E_FAIL;
}

extern "C" const void* WINAPI Proxy_GetdfDIJoystick() {
    using Fn = const void*(WINAPI*)();
    auto f = reinterpret_cast<Fn>(realExport("GetdfDIJoystick"));
    return f ? f() : nullptr;
}

// ---- used by the launcher: dry run on an executable file ----

// Applies the options of iniPath (or the defaults if null) to a copy of exePath in memory and
// writes the log to out. Returns the number of features that would be applied, or -1 if the
// file is not a compatible executable.
extern "C" int WINAPI RewindScanFile(const wchar_t* exePath, const wchar_t* iniPath, int width, int height, char* out,
                                     int outSize) {
    std::string text;
    rw::Log log;
    log.toString(&text);
    rw::FileImage img;
    std::string err;
    int result = -1;
    if (!img.load(exePath, err)) {
        log.line("Cannot read the executable: %s", err.c_str());
    } else {
        rw::Config cfg = iniPath && *iniPath ? rw::Config::load(iniPath) : rw::Config();
        rw::RunResult r = rw::run(img, cfg, log, width, height);
        result = r.compatible ? r.applied : -1;
    }
    if (out && outSize > 0) {
        strncpy_s(out, size_t(outSize), text.c_str(), _TRUNCATE);
    }
    return result;
}
