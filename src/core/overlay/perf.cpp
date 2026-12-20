// Performance monitor. Three jobs, kept apart so that measuring does not disturb the game:
//  - the game's thread notes the time of every frame (perfFrame) and draws the graph from those
//    times with a few triangles, new at every frame;
//  - a thread of its own reads the load of the PC and paints the rest of the panel (numbers,
//    bars) in memory four times a second;
//  - the game's thread copies that picture to a texture when there is a new one, and never waits
//    for it.
// The thread sleeps while the monitor is off.
#include "perf.h"

#include <windows.h>

#include <d3d9.h>

#include <algorithm>
#include <atomic>
#include <cmath>
#include <functional>
#include <map>
#include <string>
#include <vector>

#include "sensors.h"

namespace rw {

namespace {

// ---- frame times ----

constexpr uint32_t kRing = 1 << 15;   // 32768 frames: 30 s at 1000 fps
constexpr float kPause = 500;         // ms: a longer one is a loading screen or a pause, not a slow frame
constexpr double kLowWindow = 30000;  // ms the 1% low looks at
std::atomic<float> g_ms[kRing];
std::atomic<uint32_t> g_count{0}, g_first{0};  // frames noted so far; the statistics start from g_first

struct Stats {
    double fps = -1, low = -1, ms = -1;
    float worst = 0;  // longest frame in the graph
};

// graph: frames the graph shows
Stats statistics(uint32_t graph) {
    static std::vector<float> all;
    all.clear();
    Stats s;
    uint32_t count = g_count.load(std::memory_order_acquire), first = g_first.load(std::memory_order_relaxed);
    uint32_t n = (std::min)(count - first, kRing - 2048);  // the game goes on writing meanwhile
    double time = 0;
    for (uint32_t i = 1; i <= n && time < kLowWindow; ++i) {
        float ms = g_ms[(count - i) % kRing].load(std::memory_order_relaxed);
        all.push_back(ms);
        time += ms;
        if (time <= 260 || i == 1) s.ms = time / i;       // what the last quarter of a second felt like
        if (time <= 1000 || i == 1) s.fps = 1000 * i / time;
        if (i <= graph) s.worst = (std::max)(s.worst, ms);
    }
    // 99 frames out of 100 are faster than this. Not the average of the slowest ones: two or three
    // frames of a loading screen would spoil that for the next 30 seconds.
    if (all.size() >= 100) {
        auto k = all.begin() + ptrdiff_t(all.size() / 100);
        std::nth_element(all.begin(), k, all.end(), std::greater<float>());
        s.low = 1000 / double(*k);
    }
    return s;
}

// ---- painting ----

struct Rgb {
    float r, g, b;
};
constexpr Rgb rgb(uint32_t c) { return {float(c >> 16 & 255), float(c >> 8 & 255), float(c & 255)}; }
constexpr Rgb kBack = rgb(0x101216), kInk = rgb(0xF4F5F7), kInk2 = rgb(0xB4BBC7), kAccent = rgb(0xF0562E), kAccentText = rgb(0xFF8A6B),
              kWarn = rgb(0xF5BD54), kWhite = rgb(0xFFFFFF);

// A picture with transparency: shapes with soft edges, and GDI text used as a stencil. The
// colours are premultiplied.
class Canvas {
public:
    ~Canvas() { release(); }

    void begin(int w, int h) {
        if (w != w_ || h != h_) {
            release();
            w_ = w;
            h_ = h;
            BITMAPINFO bi = {};
            bi.bmiHeader.biSize = sizeof bi.bmiHeader;
            bi.bmiHeader.biWidth = w;
            bi.bmiHeader.biHeight = -h;
            bi.bmiHeader.biPlanes = 1;
            bi.bmiHeader.biBitCount = 32;
            void* bits = nullptr;
            bmp_ = CreateDIBSection(dc(), &bi, DIB_RGB_COLORS, &bits, nullptr, 0);
            if (bmp_) old_ = SelectObject(dc(), bmp_);
            mask_ = static_cast<uint32_t*>(bits);
            if (mask_) memset(mask_, 0, size_t(w) * size_t(h) * 4);
        }
        px.assign(size_t(w) * size_t(h), 0);
    }

    void box(float x, float y, float w, float h, float radius, Rgb c, float alpha) {
        radius = (std::min)(radius, (std::min)(w, h) / 2);
        float cx = x + w / 2, cy = y + h / 2, hx = w / 2 - radius, hy = h / 2 - radius;
        for (int j = (std::max)(0, int(y - 1)); j < (std::min)(h_, int(y + h + 2)); ++j)
            for (int i = (std::max)(0, int(x - 1)); i < (std::min)(w_, int(x + w + 2)); ++i) {
                float dx = std::fabs(float(i) + 0.5f - cx) - hx, dy = std::fabs(float(j) + 0.5f - cy) - hy;
                float out = std::sqrt((std::max)(dx, 0.0f) * (std::max)(dx, 0.0f) + (std::max)(dy, 0.0f) * (std::max)(dy, 0.0f));
                float d = out + (std::min)((std::max)(dx, dy), 0.0f) - radius;
                over(i, j, c, alpha * (std::min)((std::max)(0.5f - d, 0.0f), 1.0f));
            }
    }

    float width(float size, int weight, const std::wstring& s) {
        SelectObject(dc(), font(size, weight));
        SIZE z = {};
        GetTextExtentPoint32W(dc(), s.c_str(), int(s.size()), &z);
        return float(z.cx);
    }

    // y: baseline. align: 0 = x is the left edge, 1 = the right edge. Returns the width.
    float text(float size, int weight, const std::wstring& s, float x, float y, Rgb c, float alpha = 1, int align = 0) {
        float w = width(size, weight, s);
        if (!mask_ || s.empty()) return w;
        int left = int((align ? x - w : x) + 0.5f), base = int(y + 0.5f);
        SetTextAlign(dc(), TA_LEFT | TA_BASELINE);
        SetBkMode(dc(), TRANSPARENT);
        SetTextColor(dc(), RGB(255, 255, 255));
        TextOutW(dc(), left, base, s.c_str(), int(s.size()));
        GdiFlush();
        int x0 = (std::max)(0, left - 4), x1 = (std::min)(w_, left + int(w) + 4), y0 = (std::max)(0, base - int(size * 1.3f)),
            y1 = (std::min)(h_, base + int(size * 0.5f) + 1);
        for (int j = y0; j < y1; ++j)
            for (int i = x0; i < x1; ++i) {
                uint32_t& m = mask_[size_t(j) * size_t(w_) + size_t(i)];
                if (m & 255) over(i, j, c, alpha * float(m & 255) / 255);
                m = 0;
            }
        return w;
    }

    std::vector<uint32_t> px;

private:
    HDC dc() {
        if (!dc_) dc_ = CreateCompatibleDC(nullptr);
        return dc_;
    }

    HFONT font(float size, int weight) {
        HFONT& f = fonts_[{int(size + 0.5f), weight}];
        if (!f) {
            // DIN letterforms, part of Windows 10 and 11; FF_SWISS picks a similar one elsewhere
            f = CreateFontW(-int(size + 0.5f), 0, 0, 0, weight, 0, 0, 0, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS,
                            ANTIALIASED_QUALITY, DEFAULT_PITCH | FF_SWISS, L"Bahnschrift");
        }
        return f;
    }

    void release() {
        if (bmp_) {
            SelectObject(dc_, old_);
            DeleteObject(bmp_);
            bmp_ = nullptr;
            mask_ = nullptr;
        }
        SelectObject(dc(), GetStockObject(SYSTEM_FONT));
        for (auto& f : fonts_) DeleteObject(f.second);
        fonts_.clear();
    }

    void over(int x, int y, Rgb c, float a) {
        if (a <= 0.002f) return;
        uint32_t& p = px[size_t(y) * size_t(w_) + size_t(x)];
        float k = 1 - a;
        auto mix = [&](float v, int shift) { return uint32_t(v * a + float(p >> shift & 255) * k + 0.5f) << shift; };
        p = mix(c.r, 16) | mix(c.g, 8) | mix(c.b, 0) | mix(255, 24);
    }

    HDC dc_ = nullptr;
    HBITMAP bmp_ = nullptr;
    HGDIOBJ old_ = nullptr;
    uint32_t* mask_ = nullptr;
    int w_ = 0, h_ = 0;
    std::map<std::pair<int, int>, HFONT> fonts_;
};

// ---- the panel ----

struct Panel {
    std::vector<uint32_t> px;
    int w = 0, h = 0, mode = 0, screenH = 0;
    float gx = 0, gy = 0, gw = 0, gh = 0;  // graph
    float step = 2, line = 1, top = 25;    // px per frame, half thickness, ms at the top of the graph
};

std::atomic<int> g_mode{0}, g_position{0}, g_screenW{0}, g_screenH{0};
std::atomic<uint32_t> g_vendor{0}, g_device{0};
wchar_t g_cardName[128] = {};  // set before g_vendor
std::atomic<bool> g_italian{false};
HANDLE g_wake = nullptr;
SRWLOCK g_lock = SRWLOCK_INIT;  // g_ready
Panel g_ready;
uint32_t g_version = 0;

const wchar_t* tr(const wchar_t* it, const wchar_t* en) { return g_italian ? it : en; }

std::wstring decimal(double v, int digits) {
    if (v < 0) return L"–";
    wchar_t b[32];
    swprintf_s(b, L"%.*f", digits, v);
    if (g_italian)
        for (wchar_t& c : b)
            if (c == L'.') c = L',';
    return b;
}

std::wstring percent(double v) { return v < 0 ? L"–" : decimal(v, 0) + L"%"; }
double gb(double bytes) { return bytes / 1073741824.0; }

// The graph always has the same two guides, at 2/3 and 1/3 of its height: 60 and 120 fps when
// its top is 25 ms. The range follows the longest frame in sight: up at once, down after 3 s.
float graphTop(float worst) {
    static float top = 25;
    static ULONGLONG since = 0;
    float want = 12.5f;
    while (want * 0.94f < worst && want < 400) want *= 2;
    ULONGLONG now = GetTickCount64();
    if (want >= top) {
        top = want;
        since = now;
    } else if (now - since > 3000) {
        top = want;
        since = now;
    }
    return top;
}

// labels: the two guides and their times, in the gutter on the left
void graphBox(Canvas& c, const Panel& p, float s, float gutter) {
    c.box(p.gx - gutter, p.gy, p.gw + gutter, p.gh, (gutter > 0 ? 6 : 4) * s, kWhite, 0.06f);
    if (gutter <= 0) return;
    for (int i = 1; i <= 2; ++i) {
        float y = std::floor(p.gy + p.gh * float(i) / 3), ms = p.top * float(3 - i) / 3;
        c.box(p.gx, y, p.gw, 1, 0, kWhite, 0.16f);
        c.text(12 * s, FW_NORMAL, decimal(ms, 1), p.gx - 7 * s, y + 4.5f * s, kInk2, 1, 1);
    }
}

void paintFull(Canvas& c, Panel& p, float s, const Stats& st, const Readings& r, const std::wstring& card) {
    float w = float(p.w), pad = 18 * s, right = w - pad;
    c.box(0, 0, w, float(p.h), 12 * s, kBack, 0.92f);

    float x = pad + c.text(52 * s, FW_SEMIBOLD, st.fps < 0 ? L"–" : decimal(st.fps, 0), pad - 2 * s, 58 * s, kInk);
    c.text(17 * s, FW_SEMIBOLD, L"FPS", x + 5 * s, 58 * s, kAccentText);
    auto figure = [&](const wchar_t* name, const std::wstring& value, const wchar_t* unit, float edge) {
        c.text(13 * s, FW_NORMAL, name, edge, 29 * s, kInk2, 1, 1);
        if (*unit) edge -= c.text(14 * s, FW_NORMAL, unit, edge, 58 * s, kInk2, 1, 1) + 4 * s;
        c.text(26 * s, FW_NORMAL, value, edge, 58 * s, kInk, 1, 1);
    };
    figure(L"1% low", st.low < 0 ? L"–" : decimal(st.low, 0), L"", right - 100 * s);
    figure(L"Frame time", decimal(st.ms, 1), L"ms", right);
    graphBox(c, p, s, p.gx - pad);

    float y = p.gy + p.gh + 28 * s, row = 25 * s, barX = pad + 50 * s, barW = 96 * s, first = right - 104 * s;
    auto load = [&](const wchar_t* name, double part, const std::wstring& value, const std::wstring& more, bool scarce) {
        c.text(14 * s, FW_NORMAL, name, pad, y, kInk2);
        float by = y - 7.5f * s, bh = 6 * s;
        c.box(barX, by, barW, bh, 3 * s, kWhite, 0.12f);
        if (part > 0) c.box(barX, by, (std::max)(bh, barW * float((std::min)(part, 1.0))), bh, 3 * s, scarce && part > 0.92 ? kWarn : kAccent, 1);
        c.text(16 * s, FW_NORMAL, value, first, y, kInk, 1, 1);
        c.text(14 * s, FW_NORMAL, more, right, y, kInk2, 1, 1);
        y += row;
    };
    auto share = [](double used, double total) { return used < 0 || total <= 0 ? -1 : used / total; };
    load(L"CPU", r.cpu / 100, percent(r.cpu), r.cpuTop < 0 ? L"" : std::wstring(tr(L"core max ", L"top core ")) + percent(r.cpuTop), false);
    load(L"GPU", r.gpu / 100, percent(r.gpu), r.gpuTemp < 0 ? L"" : decimal(r.gpuTemp, 0) + L" °C", false);
    std::wstring of = tr(L"di ", L"of ");
    load(L"VRAM", share(r.vramUsed, r.vramTotal), r.vramUsed < 0 ? L"–" : decimal(gb(r.vramUsed), 1) + L" GB",
         r.vramTotal < 0 ? L"" : of + decimal(gb(r.vramTotal), 0) + L" GB", true);
    load(L"RAM", share(r.ramUsed, r.ramTotal), r.ramUsed < 0 ? L"–" : decimal(gb(r.ramUsed), 1) + L" GB",
         r.ramTotal < 0 ? L"" : of + decimal(gb(r.ramTotal), 0) + L" GB", true);

    float line = y - 11 * s;
    c.box(pad, std::floor(line), w - 2 * pad, 1, 0, kWhite, 0.13f);
    y = line + 23 * s;
    float used = c.text(16 * s, FW_NORMAL, std::to_wstring(g_screenW) + L" × " + std::to_wstring(g_screenH), pad, y, kInk);
    std::wstring name = card;
    while (name.size() > 4 && c.width(14 * s, FW_NORMAL, name) > w - 2 * pad - used - 14 * s) name = name.substr(0, name.size() - 2) + L"…";
    c.text(14 * s, FW_NORMAL, name, right, y, kInk2, 1, 1);
}

// Lays the strip out; paints it too when c has a picture of the right size (p.w set).
float paintCompact(Canvas& c, Panel& p, float s, const Stats& st, const Readings& r, bool paint) {
    float x = 14 * s, base = 25.5f * s;
    if (paint) c.box(0, 0, float(p.w), float(p.h), 9 * s, kBack, 0.92f);
    // each figure keeps the room of its widest value, so nothing moves while it changes
    auto put = [&](float size, int weight, const std::wstring& t, const wchar_t* widest, Rgb color, bool end) {
        float w = (std::max)(c.width(size * s, weight, t), widest ? c.width(size * s, weight, widest) : 0.0f);
        if (paint) c.text(size * s, weight, t, end ? x + w : x, base, color, 1, end ? 1 : 0);
        x += w;
    };
    auto label = [&](const wchar_t* t) {
        put(13, FW_NORMAL, t, nullptr, kInk2, false);
        x += 6 * s;
    };
    auto next = [&] {
        x += 12 * s;
        if (paint) c.box(std::floor(x), 11 * s, 1, float(p.h) - 22 * s, 0, kWhite, 0.2f);
        x += 12 * s;
    };
    put(24, FW_SEMIBOLD, st.fps < 0 ? L"–" : decimal(st.fps, 0), L"000", kInk, true);
    x += 5 * s;
    put(13, FW_SEMIBOLD, L"FPS", nullptr, kAccentText, false);
    next();
    label(L"1% low");
    put(17, FW_NORMAL, st.low < 0 ? L"–" : decimal(st.low, 0), L"000", kInk, true);
    next();
    p.gx = std::floor(x);
    p.gy = std::floor(7 * s);
    p.gw = 120 * s;
    p.gh = float(p.h) - 2 * p.gy;
    if (paint) graphBox(c, p, s, 0);
    x += p.gw + 8 * s;
    put(17, FW_NORMAL, decimal(st.ms, 1), L"00,0", kInk, true);
    x += 4 * s;
    put(13, FW_NORMAL, L"ms", nullptr, kInk2, false);
    next();
    label(L"CPU");
    put(17, FW_NORMAL, percent(r.cpu), L"100%", kInk, true);
    next();
    label(L"GPU");
    put(17, FW_NORMAL, percent(r.gpu), L"100%", kInk, true);
    next();
    label(L"RAM");
    put(17, FW_NORMAL, decimal(r.ramUsed < 0 ? -1 : gb(r.ramUsed), 1), L"00,0", kInk, true);
    x += 4 * s;
    put(13, FW_NORMAL, L"GB", nullptr, kInk2, false);
    next();
    put(16, FW_NORMAL, std::to_wstring(g_screenW) + L" × " + std::to_wstring(g_screenH), nullptr, kInk, false);
    return x + 14 * s;
}

DWORD WINAPI painter(void*) {
    Canvas canvas;
    Sensors sensors;
    Readings readings;
    std::wstring card;
    bool opened = false;
    ULONGLONG readAt = 0;
    for (;;) {
        int mode = g_mode, h = g_screenH;
        WaitForSingleObject(g_wake, mode == kMonitorOff || !h ? INFINITE : 250);
        mode = g_mode;
        h = g_screenH;
        if (mode == kMonitorOff || !h) continue;
        if (!opened) {
            sensors.open(g_vendor, g_device);
            card = sensors.cardName();
            if (card.empty()) card = shortName(g_cardName);
            opened = true;
        }
        ULONGLONG now = GetTickCount64();
        if (now - readAt >= 480) {  // the processor times move in steps of 16 ms: a shorter time would jump about
            readings = sensors.sample();
            readAt = now;
        }
        Panel p;
        float s = (std::max)(0.75f, float(h) / 1080);
        p.mode = mode;
        p.screenH = h;
        p.step = (std::max)(1.0f, std::floor(2 * s + 0.25f));
        p.line = 0.8f * s;
        if (mode == kMonitorFull) {
            p.w = int(376 * s);
            p.h = int(320 * s);
            p.gx = std::floor(56 * s);
            p.gy = std::floor(76 * s);
            p.gw = float(p.w) - p.gx - std::floor(18 * s);
            p.gh = std::floor(90 * s);
        } else {
            p.h = int(38 * s);
            canvas.begin(8, 8);
            p.w = int(paintCompact(canvas, p, s, Stats(), readings, false) + 0.5f);
        }
        Stats stats = statistics(uint32_t(p.gw / p.step));
        p.top = graphTop(stats.worst);
        canvas.begin(p.w, p.h);
        if (mode == kMonitorFull)
            paintFull(canvas, p, s, stats, readings, card);
        else
            paintCompact(canvas, p, s, stats, readings, true);
        p.px = canvas.px;
        AcquireSRWLockExclusive(&g_lock);
        std::swap(g_ready, p);
        ++g_version;
        ReleaseSRWLockExclusive(&g_lock);
    }
}

// ---- drawing ----

IDirect3DDevice9* g_texDevice = nullptr;
IDirect3DTexture9* g_tex = nullptr;
int g_texW = 0, g_texH = 0;
uint32_t g_texVersion = 0;
Panel g_shown;  // the panel in the texture (without its pixels)

void upload(IDirect3DDevice9* dev) {
    if (!TryAcquireSRWLockShared(&g_lock)) return;  // a new picture is arriving: at the next frame
    const Panel& p = g_ready;
    if (g_version != g_texVersion && p.w > 0) {
        int tw = 64, th = 32;
        while (tw < p.w) tw <<= 1;
        while (th < p.h) th <<= 1;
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
        RECT part = {0, 0, p.w, p.h};
        if (g_tex && SUCCEEDED(g_tex->LockRect(0, &lr, &part, 0))) {
            for (int y = 0; y < p.h; ++y)
                memcpy(static_cast<BYTE*>(lr.pBits) + y * lr.Pitch, p.px.data() + size_t(y) * size_t(p.w), size_t(p.w) * 4);
            g_tex->UnlockRect(0);
            g_texVersion = g_version;
            g_shown.w = p.w; g_shown.h = p.h; g_shown.mode = p.mode; g_shown.screenH = p.screenH;
            g_shown.gx = p.gx; g_shown.gy = p.gy; g_shown.gw = p.gw; g_shown.gh = p.gh;
            g_shown.step = p.step; g_shown.line = p.line; g_shown.top = p.top;
        }
    }
    ReleaseSRWLockShared(&g_lock);
}

uint32_t shade(Rgb c, float a) {
    auto v = [a](float x) { return uint32_t(x * a + 0.5f); };
    return v(255) << 24 | v(c.r) << 16 | v(c.g) << 8 | v(c.b);
}

// One point per frame, the latest at the right edge; x0, y0: corner of the panel on the screen.
void drawGraph(IDirect3DDevice9* dev, float x0, float y0) {
    const Panel& p = g_shown;
    struct Point {
        float x, y;
    };
    static std::vector<Point> pts;
    static std::vector<OverlayVertex> v;
    uint32_t count = g_count.load(std::memory_order_relaxed);
    uint32_t n = (std::min)((std::min)(count, kRing), uint32_t(p.gw / p.step));
    if (n < 2) return;
    float left = x0 + p.gx, bottom = y0 + p.gy + p.gh, right = left + p.gw;
    pts.resize(n);
    for (uint32_t i = 0; i < n; ++i) {
        float ms = g_ms[(count - n + i) % kRing].load(std::memory_order_relaxed);
        pts[i] = {right - p.step * float(n - 1 - i) - p.line - 1, bottom - (p.gh - p.line - 1) * (std::min)(ms / p.top, 1.0f)};
    }
    auto add = [&](float x, float y, uint32_t c) { v.push_back({x, y, 0, 1, c, 0, 0}); };
    v.clear();
    for (const auto& q : pts) {
        float part = (bottom - q.y) / p.gh;
        add(q.x, q.y, shade(kAccent, 0.16f + 0.4f * part));
        add(q.x, bottom, shade(kAccent, 0.05f));
    }
    dev->DrawPrimitiveUP(D3DPT_TRIANGLESTRIP, UINT(v.size() - 2), v.data(), sizeof(OverlayVertex));
    // the line, a piece per frame: a core with an edge that fades over one pixel on each side
    static std::vector<uint16_t> index;
    const float side[4] = {p.line + 1, p.line, -p.line, -p.line - 1};
    const uint32_t core = shade(kAccentText, 1), tint[4] = {0, core, core, 0};
    v.clear();
    index.clear();
    for (uint32_t i = 0; i + 1 < n; ++i) {
        float dx = pts[i + 1].x - pts[i].x, dy = pts[i + 1].y - pts[i].y, len = std::sqrt(dx * dx + dy * dy);
        uint16_t first = uint16_t(v.size());
        for (int end = 0; end < 2; ++end)
            for (int k = 0; k < 4; ++k) add(pts[i + end].x + dy / len * side[k], pts[i + end].y - dx / len * side[k], tint[k]);
        for (uint16_t k = 0; k < 3; ++k)
            for (int q : {0, 1, 4, 4, 1, 5}) index.push_back(uint16_t(first + k + q));
    }
    dev->DrawIndexedPrimitiveUP(D3DPT_TRIANGLELIST, 0, UINT(v.size()), UINT(index.size() / 3), index.data(), D3DFMT_INDEX16, v.data(), sizeof(OverlayVertex));
}

void identify(IDirect3DDevice9* dev) {
    if (g_vendor) return;
    D3DDEVICE_CREATION_PARAMETERS cp = {};
    IDirect3D9* d3d = nullptr;
    D3DADAPTER_IDENTIFIER9 id = {};
    if (SUCCEEDED(dev->GetCreationParameters(&cp)) && SUCCEEDED(dev->GetDirect3D(&d3d)) && d3d) {
        d3d->GetAdapterIdentifier(cp.AdapterOrdinal, 0, &id);
        d3d->Release();
    }
    MultiByteToWideChar(CP_ACP, 0, id.Description, -1, g_cardName, 127);
    g_device = id.DeviceId;
    g_vendor = id.VendorId ? id.VendorId : 1;
}

// On its own the strip goes above the progress bar of the game, and the full panel on the right
// between the times and the speedometer, away from the pace notes.
int corner() {
    int p = g_position;
    return p != kPosAuto ? p : g_mode == kMonitorFull ? kPosTopRight : kPosTopLeft;
}

}  // namespace

void perfSet(int mode, int position, bool italian) {
    g_italian = italian;
    g_position = position;
    if (g_mode.exchange(mode) == mode) return;
    if (mode != kMonitorOff && !g_wake) {
        g_wake = CreateEventW(nullptr, FALSE, FALSE, nullptr);
        HANDLE t = g_wake ? CreateThread(nullptr, 0, painter, nullptr, 0, nullptr) : nullptr;
        if (t) CloseHandle(t);
    }
    if (g_wake) SetEvent(g_wake);
}

int perfMode() { return g_mode; }

bool perfOnLeft() { return g_mode == kMonitorFull && (corner() == kPosTopLeft || corner() == kPosBottomLeft); }

void perfRecord(float ms) {
    uint32_t i = g_count.load(std::memory_order_relaxed);
    g_ms[i % kRing].store(ms, std::memory_order_relaxed);
    g_count.store(i + 1, std::memory_order_release);
}

void perfFrame() {
    static LARGE_INTEGER last = {}, f = [] { LARGE_INTEGER v; QueryPerformanceFrequency(&v); return v; }();
    LARGE_INTEGER now;
    QueryPerformanceCounter(&now);
    float ms = last.QuadPart ? float(double(now.QuadPart - last.QuadPart) * 1000 / double(f.QuadPart)) : kPause;
    last = now;
    if (ms < kPause)
        perfRecord(ms);
    else
        g_first.store(g_count.load(std::memory_order_relaxed), std::memory_order_relaxed);
}

void perfDraw(IDirect3DDevice9* dev, int width, int height) {
    if (g_mode == kMonitorOff) return;
    identify(dev);
    if (g_screenW != width || g_screenH != height) {
        g_screenW = width;
        g_screenH = height;
        if (g_wake) SetEvent(g_wake);
    }
    upload(dev);
    const Panel& p = g_shown;
    if (!g_tex || g_texDevice != dev || p.mode != g_mode || p.screenH != height) return;

    int at = corner(), margin = int(16 * (std::max)(0.75f, float(height) / 1080) + 0.5f);
    bool isRight = at == kPosTopRight || at == kPosBottomRight, isBottom = at == kPosBottomLeft || at == kPosBottomRight;
    int top = p.mode == kMonitorFull && isRight ? int(float(height) * 0.235f) : margin;  // clear of the progress bar and the times
    // D3D9 pixel centres are at whole numbers
    float x0 = float(isRight ? width - margin - p.w : margin) - 0.5f, y0 = float(isBottom ? height - margin - p.h : top) - 0.5f;
    float x1 = x0 + float(p.w), y1 = y0 + float(p.h), u = float(p.w) / float(g_texW), v = float(p.h) / float(g_texH);
    OverlayVertex quad[4] = {{x0, y0, 0, 1, 0xffffffff, 0, 0}, {x1, y0, 0, 1, 0xffffffff, u, 0}, {x0, y1, 0, 1, 0xffffffff, 0, v}, {x1, y1, 0, 1, 0xffffffff, u, v}};
    dev->SetTexture(0, g_tex);
    dev->DrawPrimitiveUP(D3DPT_TRIANGLESTRIP, 2, quad, sizeof(OverlayVertex));
    dev->SetTexture(0, nullptr);
    dev->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_SELECTARG2);
    dev->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_SELECTARG2);
    drawGraph(dev, x0, y0);
    dev->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_MODULATE);
    dev->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_MODULATE);
}

}  // namespace rw
