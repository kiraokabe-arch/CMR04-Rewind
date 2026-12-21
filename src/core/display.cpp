// Borderless and windowed modes. The game always asks Direct3D for exclusive fullscreen and
// creates a topmost popup window over the whole screen. In the other modes the proxy:
//  - gives the game window the right style and size when it is created (CreateWindowExA) and
//    keeps it when the game restyles it (SetWindowLongA / SetWindowPos);
//  - turns the device into a windowed one (IDirect3D9::CreateDevice and
//    IDirect3DDevice9::Reset, hooked in their virtual tables, so it works with any d3d9.dll);
//  - lets through to the game only the WM_SIZE messages that change something (windowProc).
// The same device hooks hand the device to what Rewind draws over the game, in every mode.
#include "display.h"

#include <windows.h>
#include <d3d9.h>

#include <cstdio>

#include "overlay/overlay.h"
#include "overlay/uidepth.h"
#include "regshim.h"

namespace rw {

namespace {

WindowMode g_mode = WindowMode::Fullscreen;
int g_w = 0, g_h = 0;  // back buffer size (the game resolution)
HWND g_window = nullptr;
std::wstring g_log;     // CMR04Rewind.log, empty without a log
WNDPROC g_gameProc = nullptr;           // the game's own window procedure, under windowProc
WPARAM g_sizeType = WPARAM(-1);         // the last WM_SIZE the game was given
LPARAM g_size = -1;

using CreateWindowExA_t = HWND(WINAPI*)(DWORD, LPCSTR, LPCSTR, DWORD, int, int, int, int, HWND, HMENU, HINSTANCE, LPVOID);
using SetWindowLongA_t = LONG(WINAPI*)(HWND, int, LONG);
using SetWindowPos_t = BOOL(WINAPI*)(HWND, HWND, int, int, int, int, UINT);
using ShowWindow_t = BOOL(WINAPI*)(HWND, int);
using Direct3DCreate9_t = IDirect3D9*(WINAPI*)(UINT);
using CreateDevice_t = HRESULT(STDMETHODCALLTYPE*)(IDirect3D9*, UINT, D3DDEVTYPE, HWND, DWORD, D3DPRESENT_PARAMETERS*,
                                                   IDirect3DDevice9**);
using Reset_t = HRESULT(STDMETHODCALLTYPE*)(IDirect3DDevice9*, D3DPRESENT_PARAMETERS*);

CreateWindowExA_t g_createWindow = nullptr;
SetWindowLongA_t g_setWindowLong = nullptr;
SetWindowPos_t g_setWindowPos = nullptr;
ShowWindow_t g_showWindow = nullptr;
Direct3DCreate9_t g_create9 = nullptr;
CreateDevice_t g_createDevice = nullptr;
Reset_t g_reset = nullptr;

constexpr int kCreateDevice = 16, kReset = 16;  // virtual table slots

DWORD windowStyle() {
    return g_mode == WindowMode::Windowed ? WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX | WS_VISIBLE
                                          : WS_POPUP | WS_VISIBLE;
}

// Window rectangle: the whole monitor (borderless) or a centred window whose client area is
// the game resolution (windowed).
RECT windowRect(HWND near_) {
    HMONITOR mon = near_ ? MonitorFromWindow(near_, MONITOR_DEFAULTTOPRIMARY) : MonitorFromPoint({0, 0}, MONITOR_DEFAULTTOPRIMARY);
    MONITORINFO mi = {sizeof mi};
    GetMonitorInfoW(mon, &mi);
    if (g_mode == WindowMode::Borderless) return mi.rcMonitor;
    RECT r = {0, 0, g_w > 0 ? g_w : 1280, g_h > 0 ? g_h : 720};
    AdjustWindowRectEx(&r, windowStyle() & ~WS_VISIBLE, FALSE, 0);
    int w = r.right - r.left, h = r.bottom - r.top;
    const RECT& work = mi.rcWork;
    int x = work.left + ((work.right - work.left) - w) / 2, y = work.top + ((work.bottom - work.top) - h) / 2;
    if (x < work.left) x = work.left;
    if (y < work.top) y = work.top;
    return {x, y, x + w, y + h};
}

// Windows redraws the frame of the game window with SetWindowPos(SWP_NOSIZE | SWP_NOMOVE |
// SWP_FRAMECHANGED) when it puts a ghost window in its place and back (dllmain.cpp turns that
// off), and so does Direct3D after a reset. Windows sends a WM_SIZE of the same size each time, and the game answers
// every WM_SIZE by setting the display mode again: a Direct3D reset, the screen black for a
// moment, every six seconds. In exclusive fullscreen, which the game was written for, no such
// WM_SIZE came. Here a WM_SIZE reaches the game only when it changes something: a new size, or
// the window minimized or restored.
LRESULT CALLBACK windowProc(HWND wnd, UINT msg, WPARAM w, LPARAM l) {
    if (msg == WM_SIZE) {
        if (w == g_sizeType && l == g_size) return 0;
        g_sizeType = w;
        g_size = l;
    }
    return CallWindowProcA(g_gameProc, wnd, msg, w, l);
}

HWND WINAPI createWindowHook(DWORD ex, LPCSTR cls, LPCSTR title, DWORD style, int x, int y, int w, int h, HWND parent,
                             HMENU menu, HINSTANCE inst, LPVOID param) {
    bool main = !parent && !g_window && (style & WS_POPUP);
    if (main) {
        RECT r = windowRect(nullptr);
        style = windowStyle();
        ex &= ~DWORD(WS_EX_TOPMOST);
        x = r.left;
        y = r.top;
        w = r.right - r.left;
        h = r.bottom - r.top;
    }
    HWND wnd = g_createWindow(ex, cls, title, style, x, y, w, h, parent, menu, inst, param);
    if (main && wnd) {
        g_window = wnd;
        // SetWindowLongA of this module: the game's own import of it is the hook below
        g_gameProc = reinterpret_cast<WNDPROC>(GetWindowLongA(wnd, GWL_WNDPROC));
        if (g_gameProc) SetWindowLongA(wnd, GWL_WNDPROC, reinterpret_cast<LONG>(&windowProc));
    }
    return wnd;
}

LONG WINAPI setWindowLongHook(HWND wnd, int index, LONG value) {
    if (wnd && wnd == g_window) {
        if (index == GWL_STYLE) value = LONG(windowStyle());
        if (index == GWL_EXSTYLE) value &= ~WS_EX_TOPMOST;
        if (index == GWL_WNDPROC && g_gameProc) {  // the game replaces its own procedure: windowProc stays in front
            LONG old = reinterpret_cast<LONG>(g_gameProc);
            g_gameProc = reinterpret_cast<WNDPROC>(value);
            return old;
        }
    }
    return g_setWindowLong(wnd, index, value);
}

BOOL WINAPI setWindowPosHook(HWND wnd, HWND after, int x, int y, int w, int h, UINT flags) {
    if (wnd && wnd == g_window) {
        RECT r = windowRect(wnd);
        return g_setWindowPos(wnd, HWND_NOTOPMOST, r.left, r.top, r.right - r.left, r.bottom - r.top,
                              (flags & ~(SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER)) | SWP_FRAMECHANGED);
    }
    return g_setWindowPos(wnd, after, x, y, w, h, flags);
}

// The game shows its window maximized, which would make a window as large as the screen.
BOOL WINAPI showWindowHook(HWND wnd, int cmd) {
    if (wnd && wnd == g_window && cmd == SW_MAXIMIZE) cmd = SW_SHOWNORMAL;
    return g_showWindow(wnd, cmd);
}

// Direct3D gets a windowed copy of the presentation parameters; the game keeps its own (it reads
// them back later and must go on seeing the fullscreen setup it asked for). The window already
// has its style and size from CreateWindowExA: moving it here would send the game a WM_SIZE in
// the middle of a reset, and the game answers WM_SIZE by setting the display mode again.
D3DPRESENT_PARAMETERS windowed(const D3DPRESENT_PARAMETERS& pp) {
    D3DPRESENT_PARAMETERS w = pp;
    w.Windowed = TRUE;
    w.FullScreen_RefreshRateInHz = 0;
    return w;
}

// Sizes Direct3D chose for zero width/height go back to the game, as they would without Rewind.
void copyBack(const D3DPRESENT_PARAMETERS& w, D3DPRESENT_PARAMETERS* pp) {
    pp->BackBufferWidth = w.BackBufferWidth;
    pp->BackBufferHeight = w.BackBufferHeight;
    if (pp->BackBufferFormat == D3DFMT_UNKNOWN) pp->BackBufferFormat = w.BackBufferFormat;
    pp->BackBufferCount = w.BackBufferCount;
}

HRESULT STDMETHODCALLTYPE resetHook(IDirect3DDevice9* dev, D3DPRESENT_PARAMETERS* pp) {
    uiDepthForget();
    if (!pp || g_mode == WindowMode::Fullscreen) return g_reset(dev, pp);
    D3DPRESENT_PARAMETERS w = windowed(*pp);
    HRESULT hr = g_reset(dev, &w);
    copyBack(w, pp);
    return hr;
}

void hookVtable(void* object, int slot, void* hook, void** original) {
    void** vt = *static_cast<void***>(object);
    if (vt[slot] == hook) return;
    if (!*original) *original = vt[slot];
    DWORD old;
    if (!VirtualProtect(&vt[slot], sizeof(void*), PAGE_EXECUTE_READWRITE, &old)) return;
    vt[slot] = hook;
    VirtualProtect(&vt[slot], sizeof(void*), old, &old);
}

HRESULT STDMETHODCALLTYPE createDeviceHook(IDirect3D9* d3d, UINT adapter, D3DDEVTYPE type, HWND focus, DWORD flags,
                                           D3DPRESENT_PARAMETERS* pp, IDirect3DDevice9** out) {
    if (!g_window && focus) g_window = focus;
    HRESULT hr;
    if (pp && g_mode != WindowMode::Fullscreen) {
        D3DPRESENT_PARAMETERS w = windowed(*pp);
        hr = g_createDevice(d3d, adapter, type, focus, flags, &w, out);
        copyBack(w, pp);
    } else {
        hr = g_createDevice(d3d, adapter, type, focus, flags, pp, out);
    }
    if (SUCCEEDED(hr) && out && *out) {
        hookVtable(*out, kReset, reinterpret_cast<void*>(&resetHook), reinterpret_cast<void**>(&g_reset));
        FILE* f = overlayAttach(*out) && !g_log.empty() ? _wfopen(g_log.c_str(), L"a") : nullptr;
        if (f) {
            fputs("  ReShade: found, the HUD and the menus are kept out of its depth effects\n", f);
            fclose(f);
        }
    }
    return hr;
}

IDirect3D9* WINAPI create9Hook(UINT sdk) {
    IDirect3D9* d3d = g_create9(sdk);
    if (d3d) hookVtable(d3d, kCreateDevice, reinterpret_cast<void*>(&createDeviceHook), reinterpret_cast<void**>(&g_createDevice));
    return d3d;
}

}  // namespace

const char* windowModeName(WindowMode m) {
    switch (m) {
    case WindowMode::Borderless: return "borderless";
    case WindowMode::Windowed: return "windowed";
    default: return "fullscreen";
    }
}

bool installDisplay(void* gameModule, WindowMode mode, int width, int height, const std::wstring& logPath) {
    g_log = logPath;
    auto game = static_cast<HMODULE>(gameModule);
    if (mode == WindowMode::Fullscreen) {
        void* d3d = patchImport(game, "d3d9.dll", "Direct3DCreate9", reinterpret_cast<void*>(&create9Hook));
        if (!d3d) return false;
        g_create9 = reinterpret_cast<Direct3DCreate9_t>(d3d);
        return true;
    }
    // Work in real pixels: the renderer (DXVK) makes the process DPI aware later on, so sizes
    // measured before that would be scaled down (80% of the screen at 125% scaling).
    using SetContext_t = BOOL(WINAPI*)(HANDLE);
    auto setContext = reinterpret_cast<SetContext_t>(GetProcAddress(GetModuleHandleW(L"user32.dll"), "SetProcessDpiAwarenessContext"));
    if (!setContext || !setContext(reinterpret_cast<HANDLE>(-4) /* per monitor v2 */)) SetProcessDPIAware();
    g_mode = mode;
    g_w = width;
    g_h = height;
    void* d3d = patchImport(game, "d3d9.dll", "Direct3DCreate9", reinterpret_cast<void*>(&create9Hook));
    if (!d3d) return false;
    g_create9 = reinterpret_cast<Direct3DCreate9_t>(d3d);
    g_createWindow = reinterpret_cast<CreateWindowExA_t>(
        patchImport(game, "USER32.dll", "CreateWindowExA", reinterpret_cast<void*>(&createWindowHook)));
    g_setWindowLong = reinterpret_cast<SetWindowLongA_t>(
        patchImport(game, "USER32.dll", "SetWindowLongA", reinterpret_cast<void*>(&setWindowLongHook)));
    g_setWindowPos = reinterpret_cast<SetWindowPos_t>(
        patchImport(game, "USER32.dll", "SetWindowPos", reinterpret_cast<void*>(&setWindowPosHook)));
    g_showWindow = reinterpret_cast<ShowWindow_t>(
        patchImport(game, "USER32.dll", "ShowWindow", reinterpret_cast<void*>(&showWindowHook)));
    if (!g_showWindow) g_showWindow = &ShowWindow;
    // without these the device is still windowed, just inside the game's fullscreen popup
    if (!g_setWindowLong) g_setWindowLong = &SetWindowLongA;
    if (!g_setWindowPos) g_setWindowPos = &SetWindowPos;
    return true;
}

}  // namespace rw
