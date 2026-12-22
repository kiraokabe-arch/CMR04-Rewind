// What Rewind draws over the game at every Present: the performance monitor (perf.cpp) and the
// in-game menu for the options that take effect without restarting the game. The menu opens with F8
// (configurable) or Back + Start on an Xbox controller, and is drawn with Direct3D 9 over the
// game at every Present: the panel is painted with GDI into a texture only when it changes, so
// no extra library is needed. While it is open the game sees neither the keyboard nor the
// controllers. Every change is applied at once (applyLive) and saved to CMR04Rewind.ini.
#define DIRECTINPUT_VERSION 0x0800
#include "overlay.h"

#include <d3d9.h>
#include <dinput.h>
#include <xinput.h>

#include <cmath>
#include <cstdio>
#include <cwctype>
#include <functional>
#include <vector>

#include "../engine/memory.h"
#include "../input/input.h"
#include "../live.h"
#include "../quit.h"
#include "lobbyview.h"
#include "perf.h"
#include "uidepth.h"

namespace rw {

namespace {

// ---- options and menu ----

Memory* g_mem = nullptr;
LiveSites* g_sites = nullptr;
Config g_cfg;
std::wstring g_ini;
bool g_enabled = false, g_menu = false, g_italian = false;  // g_enabled: something to draw; g_menu: the menu can open
bool g_marks = false;                                       // the interface is marked for ReShade (uidepth.cpp)
int g_key = 0x42;
SRWLOCK g_lock = SRWLOCK_INIT;

bool g_open = false, g_dirty = true;
int g_sel = 0, g_top = 0, g_rows = 12;  // selected item, first visible row, rows that fit

const wchar_t* tr(const wchar_t* it, const wchar_t* en) { return g_italian ? it : en; }

struct Item {
    bool header = false;
    std::wstring label;
    std::function<std::wstring()> value;
    std::function<void(int)> change;  // -1 / +1 (left / right), 0 = Enter / A
};
std::vector<Item> g_items;

void save(const wchar_t* section, const wchar_t* key, const std::wstring& value) {
    if (!g_ini.empty()) WritePrivateProfileStringW(section, key, value.c_str(), g_ini.c_str());
}

std::wstring format(const wchar_t* fmt, double v) {
    wchar_t b[64];
    swprintf_s(b, fmt, v);
    return b;
}

// Pushes the options to the game and to the controller layer.
void apply() {
    if (g_mem && g_sites) applyLive(*g_mem, *g_sites, g_cfg);
    setAltF4(g_cfg.altF4);
    InputConfig& in = liveInput();
    const InputConfig& c = g_cfg.input;
    in.deadzone = c.deadzone;
    in.steeringCurve = c.steeringCurve;
    in.triggerDeadzone = c.triggerDeadzone;
    in.vibration = c.vibration;
    in.startPauses = c.startPauses;
    perfSet(g_cfg.monitor, g_cfg.monitorPosition, g_italian);
}

void header(const wchar_t* it, const wchar_t* en) {
    Item i;
    i.header = true;
    i.label = tr(it, en);
    g_items.push_back(i);
}

void toggle(const wchar_t* it, const wchar_t* en, bool& v, const wchar_t* section, const wchar_t* key) {
    Item i;
    i.label = tr(it, en);
    i.value = [&v] { return std::wstring(v ? tr(L"Sì", L"On") : tr(L"No", L"Off")); };
    i.change = [&v, section, key](int) {
        v = !v;
        save(section, key, v ? L"1" : L"0");
    };
    g_items.push_back(i);
}

// fmt: how the value is shown; ini: how it is saved
void number(const wchar_t* it, const wchar_t* en, float& v, float lo, float hi, float step, const wchar_t* fmt,
            const wchar_t* ini, const wchar_t* section, const wchar_t* key) {
    Item i;
    i.label = tr(it, en);
    i.value = [&v, fmt] { return format(fmt, v); };
    i.change = [&v, lo, hi, step, ini, section, key](int dir) {
        if (!dir) return;
        double n = std::round((double(v) - lo) / step) + dir;
        double x = lo + n * step;
        v = float(x < lo ? lo : x > hi ? hi : x);
        save(section, key, format(ini, v));
    };
    g_items.push_back(i);
}

void integer(const wchar_t* it, const wchar_t* en, int& v, int lo, int hi, int step, const wchar_t* fmt,
             const wchar_t* section, const wchar_t* key) {
    Item i;
    i.label = tr(it, en);
    i.value = [&v, fmt] { return format(fmt, v); };
    i.change = [&v, lo, hi, step, section, key](int dir) {
        if (!dir) return;
        int x = (v / step + dir) * step;
        v = x < lo ? lo : x > hi ? hi : x;
        save(section, key, format(L"%.0f", v));
    };
    g_items.push_back(i);
}

struct Choice {
    double value;
    std::wstring shown, saved;
};

template <class T>
void choice(const wchar_t* it, const wchar_t* en, T& v, std::vector<Choice> options, const wchar_t* section,
            const wchar_t* key) {
    Item i;
    i.label = tr(it, en);
    auto index = [&v, options] {
        for (size_t k = 0; k < options.size(); ++k)
            if (std::fabs(options[k].value - double(v)) < 0.001) return int(k);
        return 0;
    };
    i.value = [options, index] { return options[size_t(index())].shown; };
    i.change = [&v, options, index, section, key](int dir) {
        int n = int(options.size()), k = (index() + (dir ? dir : 1) + n) % n;
        v = T(options[size_t(k)].value);
        save(section, key, options[size_t(k)].saved);
    };
    g_items.push_back(i);
}

std::wstring keyName(int dik) {
    if (dik >= 0x3b && dik <= 0x44) return L"F" + std::to_wstring(dik - 0x3a);
    if (dik == 0x57) return L"F11";
    if (dik == 0x58) return L"F12";
    return L"?";
}

void buildMenu(bool altF4) {
    const LiveSites& s = *g_sites;
    Config& c = g_cfg;
    if (s.fovChase || s.chaseTable) header(L"Visuale", L"View");
    if (s.fovChase) {
        std::vector<Choice> fov = {{0.0, tr(L"Originale", L"Original"), L"original"},
                                   {16.0 / 9.0, tr(L"Vista verticale del 16:9", L"Vertical view of 16:9"), L"16:9"},
                                   {1.6, tr(L"Vista verticale del 16:10", L"Vertical view of 16:10"), L"16:10"},
                                   {4.0 / 3.0, tr(L"Vista verticale del 4:3", L"Vertical view of 4:3"), L"4:3"}};
        bool known = false;
        for (const Choice& o : fov) known = known || std::fabs(o.value - c.fovAspect) < 0.001;
        if (!known) fov.push_back({c.fovAspect, format(L"%.2f:1", c.fovAspect), format(L"%.4f", c.fovAspect)});
        choice(L"Campo visivo", L"Field of view", c.fovAspect, fov, L"Camera", L"FieldOfView");
        number(L"Esterna: gradi in più", L"Chase: extra degrees", c.fovChase, -20, 30, 1, L"%+.0f°", L"%.0f", L"Camera", L"FovChase");
        number(L"Abitacolo: gradi in più", L"Cockpit: extra degrees", c.fovCockpit, -20, 30, 1, L"%+.0f°", L"%.0f", L"Camera", L"FovCockpit");
        number(L"Paraurti: gradi in più", L"Bumper: extra degrees", c.fovBumper, -20, 30, 1, L"%+.0f°", L"%.0f", L"Camera", L"FovBumper");
    }
    if (s.chaseTable) {
        number(L"Telecamera esterna: distanza", L"Chase camera: distance", c.chaseDistance, 0.6f, 2.0f, 0.1f, L"%.1f×", L"%.1f",
               L"Camera", L"ChaseDistance");
        number(L"Telecamera esterna: altezza", L"Chase camera: height", c.chaseHeight, 0.5f, 2.5f, 0.1f, L"%.1f×", L"%.1f",
               L"Camera", L"ChaseHeight");
    }
    if (s.hud[0].va) {
        header(L"HUD", L"HUD");
        toggle(L"Tachimetro", L"Speedometer", c.hudSpeedo, L"HUD", L"Speedometer");
        toggle(L"Tempi", L"Times", c.hudTime, L"HUD", L"TimeBox");
        toggle(L"Barra di avanzamento", L"Progress bar", c.hudBar, L"HUD", L"ProgressBar");
        toggle(L"Note del copilota", L"Pace notes", c.hudNotes, L"HUD", L"PaceNotes");
    }
    if (s.grassRadius || s.objectsK || s.detailMul) header(L"Distanze di disegno", L"Draw distance");
    if (s.grassRadius) number(L"Erba", L"Grass", c.grass, 60, 240, 10, L"%.0f m", L"%.0f", L"Distance", L"Grass");
    if (s.objectsK)
        number(L"Alberi e oggetti", L"Trees and objects", c.objects, 1.0f, 2.0f, 0.1f, L"%.1f×", L"%.1f", L"Distance", L"Objects");
    if (s.detailMul)
        number(L"Dettaglio alto", L"High detail", c.detail, 1.0f, 1.5f, 0.1f, L"%.1f×", L"%.1f", L"Distance", L"Detail");
    if (s.quickRaceMode || s.unlock[0].va || altF4) header(L"Gioco", L"Game");
    if (s.quickRaceMode) {
        std::vector<Choice> cls = {{kQrOriginal, tr(L"Originale (4WD)", L"Original (4WD)"), L"original"},
                                   {kQrRandom, tr(L"Casuale a ogni gara", L"Random every race"), L"random"},
                                   {kQr4wd, L"4WD", L"4wd"},
                                   {kQr2wd, L"2WD", L"2wd"},
                                   {kQrGroupB, tr(L"Gruppo B", L"Group B"), L"groupb"},
                                   {kQrBonus, L"Bonus", L"bonus"}};
        choice(L"Classe nella Partita rapida", L"Quick Race car class", c.quickRaceClass, cls, L"Gameplay", L"QuickRaceClass");
    }
    if (s.unlock[0].va) toggle(L"Sblocca tutto", L"Unlock everything", c.unlockAll, L"Gameplay", L"UnlockAll");
    if (altF4) toggle(L"Alt+F4 chiude il gioco", L"Alt+F4 quits the game", c.altF4, L"Gameplay", L"AltF4");
    header(L"Prestazioni", L"Performance");
    choice(L"Misuratore", L"Monitor", c.monitor,
           {{kMonitorOff, tr(L"No", L"Off"), L"off"}, {kMonitorCompact, tr(L"Compatto", L"Compact"), L"compact"}, {kMonitorFull, tr(L"Completo", L"Full"), L"full"}},
           L"Performance", L"Monitor");
    choice(L"Posizione", L"Position", c.monitorPosition,
           {{kPosAuto, tr(L"Automatica", L"Automatic"), L"auto"},
            {kPosTopLeft, tr(L"In alto a sinistra", L"Top left"), L"topleft"},
            {kPosTopRight, tr(L"In alto a destra", L"Top right"), L"topright"},
            {kPosBottomLeft, tr(L"In basso a sinistra", L"Bottom left"), L"bottomleft"},
            {kPosBottomRight, tr(L"In basso a destra", L"Bottom right"), L"bottomright"}},
           L"Performance", L"Position");
    if (c.input.xinput) {
        InputConfig& in = c.input;
        header(L"Controller Xbox", L"Xbox controller");
        integer(L"Zona morta dello stick", L"Stick deadzone", in.deadzone, 0, 40, 1, L"%.0f%%", L"Controller", L"Deadzone");
        number(L"Curva dello sterzo", L"Steering curve", in.steeringCurve, 1.0f, 3.0f, 0.1f, L"%.1f", L"%.1f", L"Controller",
               L"SteeringCurve");
        integer(L"Zona morta dei grilletti", L"Trigger deadzone", in.triggerDeadzone, 0, 30, 1, L"%.0f%%", L"Controller",
                L"TriggerDeadzone");
        integer(L"Vibrazione", L"Vibration", in.vibration, 0, 100, 5, L"%.0f%%", L"Controller", L"Vibration");
        toggle(L"Start mette in pausa", L"Start pauses the game", in.startPauses, L"Controller", L"StartPauses");
    }
    for (g_sel = 0; g_sel < int(g_items.size()) && g_items[size_t(g_sel)].header; ++g_sel) {
    }
}

// ---- input ----

bool g_prevOpenKey = false, g_prevChord = false, g_prevMonitorKey = false;
BYTE g_keyMask[256] = {};
WORD g_padMask[kPadSlots] = {};

enum Action { kUp, kDown, kLeft, kRight, kActivate, kClose, kActions };
bool g_held[kActions] = {};
ULONGLONG g_repeatAt[kActions] = {};

void setOpen(bool open, const BYTE* keys, const WORD* pads) {
    g_open = open;
    g_dirty = true;
    for (bool& h : g_held) h = true;  // the key that opened or closed the menu does not act in it
    if (!open) {
        // keys and buttons still held when the menu closes stay hidden from the game until released
        for (int k = 0; k < 256; ++k) g_keyMask[k] = (keys[k] & 0x80) ? 1 : 0;
        for (DWORD i = 0; i < kPadSlots; ++i) g_padMask[i] = pads[i];
    }
}

void move(int dir) {
    int n = int(g_items.size()), i = g_sel;
    do {
        i += dir;
    } while (i >= 0 && i < n && g_items[size_t(i)].header);
    if (i < 0 || i >= n) return;
    g_sel = i;
    g_dirty = true;
}

// edge, then repeat while held (arrows and d-pad)
bool pressed(Action a, bool down, ULONGLONG now, bool repeats) {
    bool fire = false;
    if (down && !g_held[a]) {
        fire = true;
        g_repeatAt[a] = now + 380;
    } else if (down && repeats && now >= g_repeatAt[a]) {
        fire = true;
        g_repeatAt[a] = now + 70;
    }
    g_held[a] = down;
    return fire;
}

void navigate(const BYTE* keys, WORD pad, const WORD* pads, ULONGLONG now) {
    auto key = [keys](int k) { return (keys[k] & 0x80) != 0; };
    bool down[kActions] = {
        key(DIK_UP) || key(DIK_NUMPAD8) || (pad & XINPUT_GAMEPAD_DPAD_UP),
        key(DIK_DOWN) || key(DIK_NUMPAD2) || (pad & XINPUT_GAMEPAD_DPAD_DOWN),
        key(DIK_LEFT) || key(DIK_NUMPAD4) || (pad & XINPUT_GAMEPAD_DPAD_LEFT),
        key(DIK_RIGHT) || key(DIK_NUMPAD6) || (pad & XINPUT_GAMEPAD_DPAD_RIGHT),
        key(DIK_RETURN) || key(DIK_NUMPADENTER) || key(DIK_SPACE) || (pad & XINPUT_GAMEPAD_A),
        key(DIK_ESCAPE) || key(DIK_BACK) || (pad & XINPUT_GAMEPAD_B),
    };
    if (pressed(kUp, down[kUp], now, true)) move(-1);
    if (pressed(kDown, down[kDown], now, true)) move(1);
    int change = 0;
    if (pressed(kLeft, down[kLeft], now, true)) change = -1;
    if (pressed(kRight, down[kRight], now, true)) change = 1;
    bool activate = pressed(kActivate, down[kActivate], now, false);
    if ((change || activate) && g_sel < int(g_items.size())) {
        Item& it = g_items[size_t(g_sel)];
        if (it.change) {
            it.change(change);
            apply();
            g_dirty = true;
        }
    }
    if (pressed(kClose, down[kClose], now, false)) setOpen(false, keys, pads);
}

// ---- drawing ----

using Present_t = HRESULT(STDMETHODCALLTYPE*)(IDirect3DDevice9*, const RECT*, const RECT*, HWND, const RGNDATA*);
Present_t g_present = nullptr;
constexpr int kPresent = 17;  // IDirect3DDevice9 virtual table slot

IDirect3DDevice9* g_texDevice = nullptr;
IDirect3DTexture9* g_tex = nullptr;
int g_texW = 0, g_texH = 0, g_panelW = 0, g_panelH = 0, g_screenH = 0;

const COLORREF kBack = RGB(16, 18, 22), kRow = RGB(38, 42, 51), kAccent = RGB(240, 86, 46), kAccentText = RGB(255, 138, 107),
               kText = RGB(244, 245, 247), kDim = RGB(169, 177, 190), kOn = RGB(86, 204, 147);

HFONT font(int px, int weight) {
    return CreateFontW(-px, 0, 0, 0, weight, 0, 0, 0, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS,
                       ANTIALIASED_QUALITY, DEFAULT_PITCH, L"Segoe UI");
}

void fill(HDC dc, int x, int y, int w, int h, COLORREF c) {
    RECT r = {x, y, x + w, y + h};
    HBRUSH b = CreateSolidBrush(c);
    FillRect(dc, &r, b);
    DeleteObject(b);
}

void text(HDC dc, HFONT f, const std::wstring& s, int x, int y, int w, int h, COLORREF c, UINT align) {
    SelectObject(dc, f);
    SetTextColor(dc, c);
    RECT r = {x, y, x + w, y + h};
    DrawTextW(dc, s.c_str(), int(s.size()), &r, align | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS | DT_NOPREFIX);
}

int nextPow2(int v) {
    int p = 64;
    while (p < v) p <<= 1;
    return p;
}

// Paints the panel for a screen of height h and uploads it to the texture.
void paint(IDirect3DDevice9* dev, int screenH) {
    double s = screenH / 1080.0;
    int fontPx = int(20 * s + 0.5), smallPx = int(15 * s + 0.5), pad = int(18 * s + 0.5);
    int rowH = int(fontPx * 1.6 + 0.5), titleH = int(fontPx * 2.4 + 0.5), footH = int(smallPx * 1.5 + 0.5) * 2 + pad;
    int w = int(600 * s + 0.5);
    int n = int(g_items.size());
    g_rows = (int(screenH * 0.86) - titleH - footH - pad) / rowH;
    if (g_rows > n) g_rows = n;
    if (g_rows < 3) g_rows = 3;
    if (g_sel < g_top) g_top = g_sel;
    if (g_sel > 0 && g_items[size_t(g_sel - 1)].header && g_sel - 1 < g_top) g_top = g_sel - 1;  // keep the section title in view
    if (g_sel >= g_top + g_rows) g_top = g_sel - g_rows + 1;
    if (g_top > n - g_rows) g_top = n - g_rows > 0 ? n - g_rows : 0;
    int h = titleH + pad / 2 + g_rows * rowH + pad / 2 + footH;

    BITMAPINFO bi = {};
    bi.bmiHeader.biSize = sizeof bi.bmiHeader;
    bi.bmiHeader.biWidth = w;
    bi.bmiHeader.biHeight = -h;
    bi.bmiHeader.biPlanes = 1;
    bi.bmiHeader.biBitCount = 32;
    void* bits = nullptr;
    HDC dc = CreateCompatibleDC(nullptr);
    HBITMAP bmp = CreateDIBSection(dc, &bi, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (!dc || !bmp || !bits) {
        if (bmp) DeleteObject(bmp);
        if (dc) DeleteDC(dc);
        return;
    }
    HGDIOBJ oldBmp = SelectObject(dc, bmp);
    HFONT fTitle = font(int(fontPx * 1.15), FW_BOLD), fRow = font(fontPx, FW_NORMAL), fHead = font(smallPx, FW_BOLD),
          fSmall = font(smallPx, FW_NORMAL);
    HGDIOBJ oldFont = SelectObject(dc, fRow);
    SetBkMode(dc, TRANSPARENT);

    fill(dc, 0, 0, w, h, kBack);
    text(dc, fTitle, L"CMR04 Rewind", pad, 0, w - 2 * pad, titleH, kText, DT_LEFT);
    text(dc, fSmall, keyName(g_key) + tr(L"  ·  Back + Start", L"  ·  Back + Start"), pad, 0, w - 2 * pad, titleH, kDim, DT_RIGHT);
    fill(dc, 0, titleH - int(2 * s + 0.5), w, int(2 * s + 0.5), kAccent);

    int y = titleH + pad / 2;
    for (int i = g_top; i < g_top + g_rows && i < n; ++i, y += rowH) {
        const Item& it = g_items[size_t(i)];
        if (it.header) {
            std::wstring up = it.label;
            for (wchar_t& ch : up) ch = wchar_t(towupper(ch));
            text(dc, fHead, up, pad, y + rowH / 3, w - 2 * pad, rowH - rowH / 3, kAccentText, DT_LEFT);
            continue;
        }
        bool sel = i == g_sel;
        if (sel) {
            fill(dc, 0, y, w, rowH, kRow);
            fill(dc, 0, y, int(4 * s + 0.5), rowH, kAccent);
        }
        text(dc, fRow, it.label, pad + int(8 * s), y, w * 3 / 5, rowH, sel ? kText : RGB(205, 208, 215), DT_LEFT);
        std::wstring v = it.value ? it.value() : L"";
        COLORREF vc = v == tr(L"Sì", L"On") ? kOn : v == tr(L"No", L"Off") ? kDim : kText;
        if (sel) v = L"‹  " + v + L"  ›";
        text(dc, fRow, v, w * 2 / 5, y, w * 3 / 5 - pad, rowH, vc, DT_RIGHT);
    }
    // scroll position
    if (n > g_rows) {
        int top = titleH + pad / 2, track = g_rows * rowH;
        int bar = track * g_rows / n, pos = top + (track - bar) * g_top / (n - g_rows);
        fill(dc, w - int(4 * s + 0.5), pos, int(3 * s + 0.5), bar, kDim);
    }
    int fy = h - footH + pad / 2, line = int(smallPx * 1.5 + 0.5);
    fill(dc, pad, fy - pad / 4, w - 2 * pad, 1, RGB(60, 66, 78));
    text(dc, fSmall, tr(L"↑↓ scegli    ←→ cambia    Invio / A attiva    Esc / B chiude", L"↑↓ select    ←→ change    Enter / A toggle    Esc / B close"),
         pad, fy, w - 2 * pad, line, kDim, DT_LEFT);
    text(dc, fSmall, tr(L"Salvato in CMR04Rewind.ini. Le altre opzioni sono nel launcher.", L"Saved to CMR04Rewind.ini. The other options are in the launcher."),
         pad, fy + line, w - 2 * pad, line, kDim, DT_LEFT);

    GdiFlush();
    // GDI leaves alpha at 0. The panel is opaque: sharpening effects (ReShade) would bring back
    // any detail of the game showing through it.
    auto* px = static_cast<DWORD*>(bits);
    for (int i = 0; i < w * h; ++i) px[i] |= 0xff000000;

    int tw = nextPow2(w), th = nextPow2(h);
    if (g_tex && (g_texDevice != dev || g_texW != tw || g_texH != th)) {
        g_tex->Release();
        g_tex = nullptr;
    }
    if (!g_tex && SUCCEEDED(dev->CreateTexture(UINT(tw), UINT(th), 1, 0, D3DFMT_A8R8G8B8, D3DPOOL_MANAGED, &g_tex, nullptr))) {
        g_texDevice = dev;
        g_texW = tw;
        g_texH = th;
    }
    D3DLOCKED_RECT lr;
    if (g_tex && SUCCEEDED(g_tex->LockRect(0, &lr, nullptr, 0))) {
        for (int row = 0; row < th; ++row) {
            auto* dst = reinterpret_cast<BYTE*>(lr.pBits) + size_t(row) * size_t(lr.Pitch);
            if (row < h) {
                memcpy(dst, px + size_t(row) * size_t(w), size_t(w) * 4);
                memset(dst + size_t(w) * 4, 0, size_t(tw - w) * 4);
            } else {
                memset(dst, 0, size_t(tw) * 4);
            }
        }
        g_tex->UnlockRect(0);
        g_panelW = w;
        g_panelH = h;
        g_screenH = screenH;
        g_dirty = false;
    }

    SelectObject(dc, oldFont);
    SelectObject(dc, oldBmp);
    for (HFONT f : {fTitle, fRow, fHead, fSmall}) DeleteObject(f);
    DeleteObject(bmp);
    DeleteDC(dc);
}

// The menu panel: on the left, or on the right when the performance monitor is there.
void drawMenu(IDirect3DDevice9* dev, const D3DSURFACE_DESC& bd) {
    if (g_dirty || g_texDevice != dev || g_screenH != int(bd.Height)) paint(dev, int(bd.Height));
    if (!g_tex) return;
    int margin = int(40.0 * bd.Height / 1080.0);
    float x0 = float(perfOnLeft() ? int(bd.Width) - margin - g_panelW : margin) - 0.5f, y0 = float((int(bd.Height) - g_panelH) / 2) - 0.5f;
    float x1 = x0 + float(g_panelW), y1 = y0 + float(g_panelH);
    float u = float(g_panelW) / float(g_texW), v = float(g_panelH) / float(g_texH);
    OverlayVertex quad[4] = {{x0, y0, 0, 1, 0xffffffff, 0, 0},
                             {x1, y0, 0, 1, 0xffffffff, u, 0},
                             {x0, y1, 0, 1, 0xffffffff, 0, v},
                             {x1, y1, 0, 1, 0xffffffff, u, v}};
    dev->SetTexture(0, g_tex);
    dev->DrawPrimitiveUP(D3DPT_TRIANGLESTRIP, 2, quad, sizeof(OverlayVertex));
}

// Draws the monitor and the menu over the finished frame and leaves the device as it was.
void draw(IDirect3DDevice9* dev) {
    if (dev->TestCooperativeLevel() != D3D_OK) return;
    IDirect3DSurface9* back = nullptr;
    if (FAILED(dev->GetBackBuffer(0, 0, D3DBACKBUFFER_TYPE_MONO, &back)) || !back) return;
    D3DSURFACE_DESC bd;
    back->GetDesc(&bd);
    IDirect3DStateBlock9* state = nullptr;
    if (FAILED(dev->CreateStateBlock(D3DSBT_ALL, &state)) || !state) {
        back->Release();
        return;
    }
    IDirect3DSurface9 *oldTarget = nullptr, *oldDepth = nullptr;
    dev->GetRenderTarget(0, &oldTarget);
    dev->GetDepthStencilSurface(&oldDepth);
    IDirect3DSurface9* depth = uiDepthSurface(dev, back);  // null without ReShade
    dev->SetRenderTarget(0, back);
    dev->SetDepthStencilSurface(depth);
    D3DVIEWPORT9 vp = {0, 0, bd.Width, bd.Height, 0.0f, 1.0f};
    dev->SetViewport(&vp);

    dev->SetPixelShader(nullptr);
    dev->SetVertexShader(nullptr);
    dev->SetFVF(D3DFVF_XYZRHW | D3DFVF_DIFFUSE | D3DFVF_TEX1);
    // premultiplied colours
    const DWORD mark = depth != nullptr;  // what is drawn here leaves its depth, 0
    const DWORD rs[][2] = {{D3DRS_ZENABLE, mark},           {D3DRS_ZWRITEENABLE, mark},     {D3DRS_ALPHATESTENABLE, mark},
                           {D3DRS_ZFUNC, D3DCMP_ALWAYS},    {D3DRS_ALPHAFUNC, D3DCMP_GREATER}, {D3DRS_ALPHAREF, 8},
                           {D3DRS_CULLMODE, D3DCULL_NONE},  {D3DRS_LIGHTING, FALSE},        {D3DRS_FOGENABLE, FALSE},
                           {D3DRS_ALPHABLENDENABLE, TRUE},  {D3DRS_BLENDOP, D3DBLENDOP_ADD}, {D3DRS_SRCBLEND, D3DBLEND_ONE},
                           {D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA}, {D3DRS_SEPARATEALPHABLENDENABLE, FALSE},
                           {D3DRS_SCISSORTESTENABLE, FALSE}, {D3DRS_STENCILENABLE, FALSE}, {D3DRS_COLORWRITEENABLE, 0xf},
                           {D3DRS_SRGBWRITEENABLE, FALSE},  {D3DRS_FILLMODE, D3DFILL_SOLID}, {D3DRS_CLIPPLANEENABLE, 0},
                           {D3DRS_SHADEMODE, D3DSHADE_GOURAUD}, {D3DRS_SPECULARENABLE, FALSE}};
    for (const auto& r : rs) dev->SetRenderState(D3DRENDERSTATETYPE(r[0]), r[1]);
    for (DWORD st = 1; st < 8; ++st) dev->SetTexture(st, nullptr);
    dev->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_MODULATE);
    dev->SetTextureStageState(0, D3DTSS_COLORARG1, D3DTA_TEXTURE);
    dev->SetTextureStageState(0, D3DTSS_COLORARG2, D3DTA_DIFFUSE);
    dev->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_MODULATE);
    dev->SetTextureStageState(0, D3DTSS_ALPHAARG1, D3DTA_TEXTURE);
    dev->SetTextureStageState(0, D3DTSS_ALPHAARG2, D3DTA_DIFFUSE);
    dev->SetTextureStageState(0, D3DTSS_RESULTARG, D3DTA_CURRENT);
    dev->SetTextureStageState(0, D3DTSS_TEXCOORDINDEX, 0);
    dev->SetTextureStageState(0, D3DTSS_TEXTURETRANSFORMFLAGS, D3DTTFF_DISABLE);
    dev->SetTextureStageState(1, D3DTSS_COLOROP, D3DTOP_DISABLE);
    dev->SetTextureStageState(1, D3DTSS_ALPHAOP, D3DTOP_DISABLE);
    dev->SetSamplerState(0, D3DSAMP_MINFILTER, D3DTEXF_POINT);
    dev->SetSamplerState(0, D3DSAMP_MAGFILTER, D3DTEXF_POINT);
    dev->SetSamplerState(0, D3DSAMP_MIPFILTER, D3DTEXF_NONE);
    dev->SetSamplerState(0, D3DSAMP_ADDRESSU, D3DTADDRESS_CLAMP);
    dev->SetSamplerState(0, D3DSAMP_ADDRESSV, D3DTADDRESS_CLAMP);
    dev->SetSamplerState(0, D3DSAMP_SRGBTEXTURE, FALSE);

    if (SUCCEEDED(dev->BeginScene())) {
        if (g_marks) uiDepthWrite(dev, depth);
        perfDraw(dev, int(bd.Width), int(bd.Height));
        if (lobbyViewWanted()) lobbyViewDraw(dev, int(bd.Width), int(bd.Height));
        if (g_open) drawMenu(dev, bd);
        dev->EndScene();
    }

    dev->SetRenderTarget(0, oldTarget);
    dev->SetDepthStencilSurface(oldDepth);
    state->Apply();
    state->Release();
    if (oldTarget) oldTarget->Release();
    if (oldDepth) oldDepth->Release();
    if (depth) depth->Release();
    back->Release();
}

HRESULT STDMETHODCALLTYPE presentHook(IDirect3DDevice9* dev, const RECT* src, const RECT* dst, HWND wnd, const RGNDATA* dirty) {
    perfFrame();
    AcquireSRWLockExclusive(&g_lock);
    if (g_open || g_marks || perfMode() != kMonitorOff || lobbyViewWanted()) draw(dev);
    uiDepthForget();  // also when nothing could be drawn
    ReleaseSRWLockExclusive(&g_lock);
    return g_present(dev, src, dst, wnd, dirty);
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

}  // namespace

void setupOverlay(Memory* mem, LiveSites* sites, const Config& cfg, const std::wstring& iniPath, bool altF4) {
    g_mem = mem;
    g_sites = sites;
    g_cfg = cfg;
    g_ini = iniPath;
    g_key = cfg.overlayKey;
    g_italian = PRIMARYLANGID(GetUserDefaultUILanguage()) == LANG_ITALIAN;
    if (cfg.overlay && mem && sites) buildMenu(altF4);
    g_menu = !g_items.empty();
    g_enabled = g_menu || cfg.monitor != kMonitorOff || cfg.monitorKey || cfg.online.enabled;
    if (cfg.online.enabled) lobbyViewSetup(g_italian);
    perfSet(cfg.monitor, cfg.monitorPosition, g_italian);
}

bool overlayEnabled() { return g_enabled; }
bool menuEnabled() { return g_menu; }

bool overlayAttach(IDirect3DDevice9* device) {
    if (!device) return false;
    g_marks = uiDepthAttach(device);
    if (g_enabled || g_marks) hookVtable(device, kPresent, reinterpret_cast<void*>(&presentHook), reinterpret_cast<void**>(&g_present));
    return g_marks;
}

void overlayInput(BYTE* keys) {
    if (!g_enabled || !keys) return;
    AcquireSRWLockExclusive(&g_lock);
    ULONGLONG now = GetTickCount64();
    WORD pads[kPadSlots] = {}, any = 0;
    for (DWORD i = 0; i < kPadSlots; ++i) {
        SHORT lx = 0, ly = 0;
        if (!readPad(i, pads[i], lx, ly)) continue;
        WORD b = pads[i];
        // left stick works like the d-pad in the menu
        if (lx < -16000) b |= XINPUT_GAMEPAD_DPAD_LEFT;
        if (lx > 16000) b |= XINPUT_GAMEPAD_DPAD_RIGHT;
        if (ly > 16000) b |= XINPUT_GAMEPAD_DPAD_UP;
        if (ly < -16000) b |= XINPUT_GAMEPAD_DPAD_DOWN;
        any |= b;
    }
    bool openKey = g_key > 0 && g_key < 256 && (keys[g_key] & 0x80);
    bool chord = (any & XINPUT_GAMEPAD_BACK) && (any & XINPUT_GAMEPAD_START);
    bool monitorKey = g_cfg.monitorKey > 0 && g_cfg.monitorKey < 256 && (keys[g_cfg.monitorKey] & 0x80);
    if (monitorKey && !g_prevMonitorKey) {  // off, compact, full
        const wchar_t* names[] = {L"off", L"compact", L"full"};
        g_cfg.monitor = (g_cfg.monitor + 1) % 3;
        perfSet(g_cfg.monitor, g_cfg.monitorPosition, g_italian);
        save(L"Performance", L"Monitor", names[g_cfg.monitor]);
        g_dirty = true;
    }
    g_prevMonitorKey = monitorKey;
    if (g_menu && ((openKey && !g_prevOpenKey) || (chord && !g_prevChord)))
        setOpen(!g_open, keys, pads);
    else if (g_open)
        navigate(keys, any, pads, now);
    g_prevOpenKey = openKey;
    g_prevChord = chord;
    if (g_open) {
        memset(keys, 0, 256);
    } else {
        for (int k = 0; k < 256; ++k) {
            if (!(keys[k] & 0x80)) g_keyMask[k] = 0;
            if (g_keyMask[k]) keys[k] = 0;
        }
    }
    ReleaseSRWLockExclusive(&g_lock);
}

bool overlayOpen() { return g_open; }

WORD overlayPadButtons(DWORD slot, WORD buttons) {
    if (slot >= kPadSlots) return buttons;
    g_padMask[slot] &= buttons;
    return WORD(buttons & ~g_padMask[slot]);
}

}  // namespace rw
