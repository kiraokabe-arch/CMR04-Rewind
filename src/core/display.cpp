// Borderless and windowed modes. The game always asks Direct3D for exclusive fullscreen and
// creates a topmost popup window over the whole screen. In the other modes the proxy:
//  - gives the game window the right style and size when it is created (CreateWindowExA) and
//    keeps it when the game restyles it (SetWindowLongA / SetWindowPos);
//  - turns the device into a windowed one (IDirect3D9::CreateDevice and
//    IDirect3DDevice9::Reset, hooked in their virtual tables, so it works with any d3d9.dll).
#include "display.h"

#include <windows.h>
#include <d3d9.h>

#include "regshim.h"

namespace rw {

namespace {

WindowMode g_mode = WindowMode::Fullscreen;
int g_w = 0, g_h = 0;  // back buffer size (the game resolution)
HWND g_window = nullptr;

using CreateWindowExA_t = HWND(WINAPI*)(DWORD, LPCSTR, LPCSTR, DWORD, int, int, int, int, HWND, HMENU, HINSTANCE, LPVOID);
using SetWindowLongA_t = LONG(WINAPI*)(HWND, int, LONG);
using SetWindowPos_t = BOOL(WINAPI*)(HWND, HWND, int, int, int, int, UINT);
using Direct3DCreate9_t = IDirect3D9*(WINAPI*)(UINT);
using CreateDevice_t = HRESULT(STDMETHODCALLTYPE*)(IDirect3D9*, UINT, D3DDEVTYPE, HWND, DWORD, D3DPRESENT_PARAMETERS*,
                                                   IDirect3DDevice9**);
using Reset_t = HRESULT(STDMETHODCALLTYPE*)(IDirect3DDevice9*, D3DPRESENT_PARAMETERS*);

CreateWindowExA_t g_createWindow = nullptr;
SetWindowLongA_t g_setWindowLong = nullptr;
SetWindowPos_t g_setWindowPos = nullptr;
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

void placeWindow(HWND wnd) {
    RECT r = windowRect(wnd);
    g_setWindowLong(wnd, GWL_STYLE, LONG(windowStyle()));
    g_setWindowLong(wnd, GWL_EXSTYLE, GetWindowLongA(wnd, GWL_EXSTYLE) & ~WS_EX_TOPMOST);
    g_setWindowPos(wnd, HWND_NOTOPMOST, r.left, r.top, r.right - r.left, r.bottom - r.top, SWP_FRAMECHANGED | SWP_SHOWWINDOW);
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
    if (main && wnd) g_window = wnd;
    return wnd;
}

LONG WINAPI setWindowLongHook(HWND wnd, int index, LONG value) {
    if (wnd && wnd == g_window) {
        if (index == GWL_STYLE) value = LONG(windowStyle());
        if (index == GWL_EXSTYLE) value &= ~WS_EX_TOPMOST;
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

void makeWindowed(D3DPRESENT_PARAMETERS* pp, HWND wnd) {
    if (!pp) return;
    pp->Windowed = TRUE;
    pp->FullScreen_RefreshRateInHz = 0;
    if (pp->BackBufferWidth) g_w = int(pp->BackBufferWidth);
    if (pp->BackBufferHeight) g_h = int(pp->BackBufferHeight);
    HWND w = pp->hDeviceWindow ? pp->hDeviceWindow : wnd;
    if (w && w == g_window) placeWindow(w);
}

HRESULT STDMETHODCALLTYPE resetHook(IDirect3DDevice9* dev, D3DPRESENT_PARAMETERS* pp) {
    makeWindowed(pp, g_window);
    return g_reset(dev, pp);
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
    makeWindowed(pp, focus);
    HRESULT hr = g_createDevice(d3d, adapter, type, focus, flags, pp, out);
    if (SUCCEEDED(hr) && out && *out) hookVtable(*out, kReset, reinterpret_cast<void*>(&resetHook), reinterpret_cast<void**>(&g_reset));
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

bool installWindowMode(void* gameModule, WindowMode mode, int width, int height) {
    if (mode == WindowMode::Fullscreen) return true;
    g_mode = mode;
    g_w = width;
    g_h = height;
    auto game = static_cast<HMODULE>(gameModule);
    void* d3d = patchImport(game, "d3d9.dll", "Direct3DCreate9", reinterpret_cast<void*>(&create9Hook));
    if (!d3d) return false;
    g_create9 = reinterpret_cast<Direct3DCreate9_t>(d3d);
    g_createWindow = reinterpret_cast<CreateWindowExA_t>(
        patchImport(game, "USER32.dll", "CreateWindowExA", reinterpret_cast<void*>(&createWindowHook)));
    g_setWindowLong = reinterpret_cast<SetWindowLongA_t>(
        patchImport(game, "USER32.dll", "SetWindowLongA", reinterpret_cast<void*>(&setWindowLongHook)));
    g_setWindowPos = reinterpret_cast<SetWindowPos_t>(
        patchImport(game, "USER32.dll", "SetWindowPos", reinterpret_cast<void*>(&setWindowPosHook)));
    // without these the device is still windowed, just inside the game's fullscreen popup
    if (!g_setWindowLong) g_setWindowLong = &SetWindowLongA;
    if (!g_setWindowPos) g_setWindowPos = &SetWindowPos;
    return true;
}

}  // namespace rw
