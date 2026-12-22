#include "lobbyview.h"

#include <windows.h>
#include <d3d9.h>

#include <cstring>
#include <string>
#include <vector>

#include "../input/input.h"
#include "../net/lobby.h"
#include "perf.h"

namespace rw {

namespace {

struct Line {
    std::wstring text;
    int size;  // at 1080 lines
    COLORREF color;
    bool bold;
};

constexpr COLORREF kBack = RGB(17, 19, 24), kAccent = RGB(255, 94, 58), kText = RGB(244, 245, 247), kDim = RGB(169, 177, 190),
                   kOn = RGB(86, 204, 147), kWarn = RGB(255, 196, 84);

bool g_italian = false, g_ready = false;
ULONGLONG g_asked = 0;
std::vector<Line> g_lines;
std::wstring g_shown;  // what the texture holds
IDirect3DTexture9* g_tex = nullptr;
IDirect3DDevice9* g_device = nullptr;
int g_w = 0, g_h = 0, g_texW = 0, g_texH = 0;

const wchar_t* tr(const wchar_t* it, const wchar_t* en) { return g_italian ? it : en; }

std::wstring spaced(const std::string& code) {
    std::wstring r;
    for (size_t i = 0; i < code.size(); ++i) {
        if (i == 3) r += L' ';
        r += wchar_t(code[i]);
    }
    return r;
}

std::vector<Line> compose() {
    std::vector<Line> r;
    const LobbyStatus s = lobbyStatus();
    if (s.state == LobbyStatus::Off) return r;
    const bool race = gameInRace();
    if (race) {  // only bad news
        for (const LobbyPeer& p : s.peers)
            if (p.silent) return {{s.host ? tr(L"Un giocatore non risponde", L"A player is not answering") : tr(L"L'host non risponde", L"The host is not answering"), 18, kWarn, true}};
        return r;
    }
    if (s.state == LobbyStatus::Connecting) {
        r.push_back({s.host ? tr(L"Apro la lobby…", L"Opening the lobby…") : tr(L"Entro nella lobby…", L"Entering the lobby…"), 20, kText, true});
        return r;
    }
    if (s.state == LobbyStatus::Failed) {
        const wchar_t* why = s.error == LobbyStatus::NotFound ? tr(L"Nessuna lobby con questo codice", L"There is no lobby with this code")
                           : s.error == LobbyStatus::Full ? tr(L"La lobby è piena", L"The lobby is full")
                           : s.error == LobbyStatus::Busy ? tr(L"Servizio delle lobby al limite, riprova più tardi", L"The lobby service has reached its limit, try again later")
                                                          : tr(L"Il servizio delle lobby non risponde", L"The lobby service does not answer");
        r.push_back({why, 20, kWarn, true});
        if (s.host) r.push_back({tr(L"Si entra ancora dalla rete locale o con il tuo indirizzo IP", L"Players can still join on the local network or with your IP address"), 15, kDim, false});
        return r;
    }
    r.push_back({L"LOBBY   " + spaced(s.code), 44, kText, true});
    if (s.host && s.peers.empty()) {
        r.push_back({tr(L"Manda il codice agli amici. Si scrive nel", L"Send the code to your friends. It goes in"), 17, kDim, false});
        r.push_back({tr(L"launcher di Rewind o in Rete, Server fisso", L"Rewind's launcher or in Network, Fixed server"), 17, kDim, false});
    }
    int n = 0;
    for (const LobbyPeer& p : s.peers) {
        std::wstring t = s.host ? tr(L"Giocatore ", L"Player ") + std::to_wstring(++n + 1) : std::wstring(L"Host");
        COLORREF c = kOn;
        if (p.silent) t += tr(L": non risponde", L": not answering"), c = kWarn;
        else if (p.direct) t += tr(L": collegamento diretto, ", L": direct link, ") + std::to_wstring(p.rttMs) + L" ms";
        else t += tr(L": tramite ponte", L": through the relay"), c = kDim;
        r.push_back({t, 16, c, false});
    }
    if (!s.online) r.push_back({tr(L"Servizio non raggiungibile: chi è già dentro resta, gli altri non entrano", L"Service out of reach: who is in stays, nobody else can enter"), 15, kWarn, false});
    return r;
}

void paint(IDirect3DDevice9* dev, int screenH, int minW, int minH) {
    const float s = (screenH < 720 ? 720 : screenH) / 1080.0f;
    const int pad = int(16 * s + 0.5f), bar = int(4 * s + 0.5f);
    HDC dc = CreateCompatibleDC(nullptr);
    if (!dc) return;
    SetBkMode(dc, TRANSPARENT);
    std::vector<HFONT> fonts;
    std::vector<int> heights;
    HGDIOBJ oldFont = GetCurrentObject(dc, OBJ_FONT);
    int w = 0, h = pad + bar;
    for (const Line& l : g_lines) {
        fonts.push_back(CreateFontW(-int(l.size * s + 0.5f), 0, 0, 0, l.bold ? 700 : 400, 0, 0, 0, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS,
                                    CLIP_DEFAULT_PRECIS, ANTIALIASED_QUALITY, DEFAULT_PITCH, L"Segoe UI"));
        SelectObject(dc, fonts.back());
        SIZE z = {};
        GetTextExtentPoint32W(dc, l.text.c_str(), int(l.text.size()), &z);
        if (z.cx > w) w = z.cx;
        heights.push_back(z.cy);
        h += z.cy;
    }
    w += 2 * pad;
    h += pad;
    if (w < minW) w = minW;
    const int spare = h < minH ? minH - h : 0;
    h += spare;
    BITMAPINFO bi = {};
    bi.bmiHeader = {sizeof(BITMAPINFOHEADER), w, -h, 1, 32, BI_RGB, 0, 0, 0, 0, 0};
    void* bits = nullptr;
    HBITMAP bmp = CreateDIBSection(dc, &bi, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (bmp && bits) {
        HGDIOBJ oldBmp = SelectObject(dc, bmp);
        RECT all = {0, 0, w, h}, top = {0, 0, w, bar};
        HBRUSH back = CreateSolidBrush(kBack), accent = CreateSolidBrush(kAccent);
        FillRect(dc, &all, back);
        FillRect(dc, &top, accent);
        DeleteObject(back);
        DeleteObject(accent);
        int y = pad + bar + spare / 2;
        for (size_t i = 0; i < g_lines.size(); ++i) {
            SelectObject(dc, fonts[i]);
            SetTextColor(dc, g_lines[i].color);
            RECT r = {0, y, w, y + heights[i]};
            DrawTextW(dc, g_lines[i].text.c_str(), -1, &r, DT_CENTER | DT_TOP | DT_SINGLELINE | DT_NOPREFIX);
            y += heights[i];
        }
        GdiFlush();
        int tw = 64, th = 64;
        while (tw < w) tw <<= 1;
        while (th < h) th <<= 1;
        if (g_tex && (g_device != dev || g_texW != tw || g_texH != th)) {
            g_tex->Release();
            g_tex = nullptr;
        }
        if (!g_tex && SUCCEEDED(dev->CreateTexture(UINT(tw), UINT(th), 1, 0, D3DFMT_A8R8G8B8, D3DPOOL_MANAGED, &g_tex, nullptr))) {
            g_device = dev;
            g_texW = tw;
            g_texH = th;
        }
        D3DLOCKED_RECT lr;
        if (g_tex && SUCCEEDED(g_tex->LockRect(0, &lr, nullptr, 0))) {
            const DWORD* px = static_cast<const DWORD*>(bits);
            for (int row = 0; row < h; ++row) {
                DWORD* d = reinterpret_cast<DWORD*>(static_cast<BYTE*>(lr.pBits) + size_t(row) * size_t(lr.Pitch));
                for (int x = 0; x < w; ++x) d[x] = px[size_t(row) * size_t(w) + size_t(x)] | 0xff000000;
            }
            g_tex->UnlockRect(0);
            g_w = w;
            g_h = h;
        }
        SelectObject(dc, oldBmp);
    }
    if (bmp) DeleteObject(bmp);
    SelectObject(dc, oldFont);
    for (HFONT f : fonts) DeleteObject(f);
    DeleteDC(dc);
}

}  // namespace

void lobbyViewSetup(bool italian) {
    g_italian = italian;
    g_ready = true;
}

bool lobbyViewWanted() {
    if (!g_ready) return false;
    const ULONGLONG now = GetTickCount64();
    if (now - g_asked >= 500) {
        g_asked = now;
        g_lines = compose();
    }
    return !g_lines.empty();
}

void lobbyViewDraw(IDirect3DDevice9* dev, int width, int height) {
    if (g_lines.empty()) return;
    // in the menus in place of the big "04", the only part of the network screens that says nothing;
    // in a race, where there is a line at most, at the top
    const bool race = gameInRace();
    std::wstring key = std::to_wstring(width) + L'x' + std::to_wstring(height) + (race ? L"r" : L"m");
    for (const Line& l : g_lines) key += L'\n' + l.text;
    if (key != g_shown || g_device != dev) {
        paint(dev, height, race ? 0 : int(float(width) * 0.226f), race ? 0 : int(float(height) * 0.21f));
        g_shown = key;
    }
    if (!g_tex || g_device != dev) return;
    const float centre = race ? 0.5f : 0.827f, margin = float(height) * 0.02f;
    float left = float(width) * centre - float(g_w) / 2;
    if (left + float(g_w) > float(width) - margin) left = float(width) - margin - float(g_w);
    const float x0 = float(int(left)) - 0.5f, y0 = float(int(race ? margin : float(height) * 0.575f)) - 0.5f, x1 = x0 + float(g_w), y1 = y0 + float(g_h);
    const float u = float(g_w) / float(g_texW), v = float(g_h) / float(g_texH);
    OverlayVertex quad[4] = {{x0, y0, 0, 1, 0xffffffff, 0, 0}, {x1, y0, 0, 1, 0xffffffff, u, 0}, {x0, y1, 0, 1, 0xffffffff, 0, v}, {x1, y1, 0, 1, 0xffffffff, u, v}};
    dev->SetTexture(0, g_tex);
    dev->DrawPrimitiveUP(D3DPT_TRIANGLESTRIP, 2, quad, sizeof(OverlayVertex));
}

}  // namespace rw
