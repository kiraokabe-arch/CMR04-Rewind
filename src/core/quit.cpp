#include "quit.h"

#include <windows.h>

#include "regshim.h"

namespace rw {

namespace {

using RegisterClassA_t = ATOM(WINAPI*)(const WNDCLASSA*);
RegisterClassA_t g_register = nullptr;
WNDPROC g_gameProc = nullptr;
HWND g_window = nullptr;
volatile LONG* g_quit = nullptr;
volatile LONG* g_restart = nullptr;
volatile bool g_enabled = false;

LRESULT CALLBACK windowProc(HWND wnd, UINT msg, WPARAM wp, LPARAM lp) {
    if (!g_window) g_window = wnd;
    if (msg == WM_CLOSE && g_enabled) {
        // what the main menu's Quit does; WM_QUIT also wakes the loop when it waits in
        // GetMessage (window in the background) and sends it straight to the quit check
        *g_restart = 0;
        *g_quit = 1;
        PostQuitMessage(0);
        return 0;
    }
    return CallWindowProcA(g_gameProc, wnd, msg, wp, lp);
}

ATOM WINAPI registerClassHook(const WNDCLASSA* wc) {
    if (!wc || !wc->lpfnWndProc || g_gameProc) return g_register(wc);
    WNDCLASSA c = *wc;
    g_gameProc = c.lpfnWndProc;
    c.lpfnWndProc = &windowProc;
    return g_register(&c);
}

}  // namespace

bool installQuit(void* gameModule, uint32_t quitFlag, uint32_t restartFlag, bool enabled) {
    if (!quitFlag || !restartFlag) return false;
    g_quit = reinterpret_cast<volatile LONG*>(uintptr_t(quitFlag));
    g_restart = reinterpret_cast<volatile LONG*>(uintptr_t(restartFlag));
    g_enabled = enabled;
    void* old = patchImport(static_cast<HMODULE>(gameModule), "USER32.dll", "RegisterClassA",
                            reinterpret_cast<void*>(&registerClassHook));
    if (!old) return false;
    g_register = reinterpret_cast<RegisterClassA_t>(old);
    return true;
}

void setAltF4(bool enabled) { g_enabled = enabled; }
bool altF4Enabled() { return g_enabled && g_register; }

void requestQuit() {
    if (altF4Enabled() && g_window) PostMessageA(g_window, WM_CLOSE, 0, 0);
}

HWND__* gameWindow() { return g_window; }

}  // namespace rw
