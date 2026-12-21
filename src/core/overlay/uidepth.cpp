// The game draws its 2D elements (HUD, menus, text) as screen-space vertices with a depth of 0, but
// does not write it to the depth buffer. Writing it on the spot would hide the 3D models that the
// menus draw over a 2D background, so the elements are noted as they are drawn, with a copy of
// their few vertices, and written to the depth buffer, and only there, when the picture is
// finished. The colours of the picture are never touched.
#include "uidepth.h"

#include <windows.h>
#include <d3d9.h>
#include <intrin.h>
#include <psapi.h>
#include <smmintrin.h>

#include <algorithm>
#include <vector>

#include "perf.h"

namespace rw {

namespace {

using DrawPrimitive_t = HRESULT(STDMETHODCALLTYPE*)(IDirect3DDevice9*, D3DPRIMITIVETYPE, UINT, UINT);
using DrawIndexedPrimitive_t = HRESULT(STDMETHODCALLTYPE*)(IDirect3DDevice9*, D3DPRIMITIVETYPE, INT, UINT, UINT, UINT, UINT);
DrawPrimitive_t g_draw = nullptr;
DrawIndexedPrimitive_t g_drawIndexed = nullptr;
constexpr int kDrawPrimitive = 81, kDrawIndexedPrimitive = 82;  // IDirect3DDevice9 virtual table slots

constexpr DWORD kFlat = D3DFVF_XYZRHW | D3DFVF_DIFFUSE | D3DFVF_TEX1;  // the vertices of the 2D elements
constexpr UINT kMost = 4096;                                           // vertices of one element, elements of a frame

struct Element {
    IDirect3DBaseTexture9* texture;
    D3DPRIMITIVETYPE type;
    UINT primitives, first, vertices, firstIndex;  // places in g_vertices and g_indices
    bool indexed, whole;  // whole: as large as the screen
};
std::vector<Element> g_elements;
std::vector<OverlayVertex> g_vertices;
std::vector<WORD> g_indices;
bool g_on = false, g_models = false;  // ReShade is there; there is something 3D in this frame

UINT corners(D3DPRIMITIVETYPE type, UINT n) {
    switch (type) {
    case D3DPT_TRIANGLELIST: return n * 3;
    case D3DPT_TRIANGLESTRIP:
    case D3DPT_TRIANGLEFAN: return n + 2;
    default: return 0;  // lines and points stay as they are
    }
}

// The buffers of the game are in memory made for writing, often the card's own: reading it a few
// bytes at a time takes a trip over the bus each. Streaming loads fetch 64 bytes per trip.
void read(void* to, const void* from, UINT bytes) {
    static const bool streams = [] {
        int r[4];
        __cpuid(r, 1);
        return (r[2] & (1 << 19)) != 0;  // SSE 4.1
    }();
    if (!streams) {
        memcpy(to, from, bytes);
        return;
    }
    alignas(64) BYTE line[64];
    auto at = reinterpret_cast<uintptr_t>(from), end = at + bytes;
    auto* out = static_cast<BYTE*>(to);
    _mm_mfence();
    for (uintptr_t block = at & ~uintptr_t(63); block < end; block += 64) {
        for (int i = 0; i < 4; ++i)
            _mm_store_si128(reinterpret_cast<__m128i*>(line) + i, _mm_stream_load_si128(reinterpret_cast<__m128i*>(block) + i));
        uintptr_t a = std::max(at, block), b = std::min(end, block + 64);
        memcpy(out, line + (a - block), b - a);
        out += b - a;
    }
}

template <class Buffer, class Desc>
bool copy(Buffer* buffer, UINT from, UINT bytes, void* to) {
    Desc d;
    if (FAILED(buffer->GetDesc(&d)) || from + bytes > d.Size) return false;
    void* p = nullptr;
    // the part was just written by the game and the card only reads it: no need to wait for it
    if (FAILED(buffer->Lock(from, bytes, &p, d.Usage & D3DUSAGE_DYNAMIC ? D3DLOCK_NOOVERWRITE : D3DLOCK_READONLY)) || !p) return false;
    read(to, p, bytes);
    buffer->Unlock();
    return true;
}

// Reflections and shadows are drawn to small pictures of their own.
bool onScreen(IDirect3DDevice9* dev, D3DVIEWPORT9& vp) { return SUCCEEDED(dev->GetViewport(&vp)) && vp.Width > 256; }

void model(IDirect3DDevice9* dev) {
    D3DVIEWPORT9 vp;
    if (!g_models && onScreen(dev, vp)) g_models = true;
}

void note(IDirect3DDevice9* dev, D3DPRIMITIVETYPE type, UINT primitives, UINT firstVertex, UINT vertices, UINT firstIndex, bool indexed, UINT least = 0) {
    D3DVIEWPORT9 vp;
    if (!onScreen(dev, vp)) return;
    DWORD blend = FALSE, dest = D3DBLEND_ZERO;
    dev->GetRenderState(D3DRS_ALPHABLENDENABLE, &blend);
    dev->GetRenderState(D3DRS_DESTBLEND, &dest);
    if (blend && dest != D3DBLEND_INVSRCALPHA) return;  // light on the lens, not an element
    UINT indices = corners(type, primitives);
    if (!indices || !vertices || vertices > kMost || indices > kMost || g_elements.size() >= kMost) return;

    IDirect3DVertexBuffer9* vb = nullptr;
    UINT offset = 0, stride = 0;
    if (FAILED(dev->GetStreamSource(0, &vb, &offset, &stride)) || !vb) return;
    Element e = {nullptr, type, primitives, UINT(g_vertices.size()), vertices, UINT(g_indices.size()), indexed, false};
    g_vertices.resize(e.first + vertices);
    OverlayVertex* v = &g_vertices[e.first];
    bool ok = stride == sizeof(OverlayVertex) &&
              copy<IDirect3DVertexBuffer9, D3DVERTEXBUFFER_DESC>(vb, offset + firstVertex * stride, vertices * stride, v);
    vb->Release();
    if (ok && indexed) {
        IDirect3DIndexBuffer9* ib = nullptr;
        ok = SUCCEEDED(dev->GetIndices(&ib)) && ib;
        if (ok) {
            g_indices.resize(e.firstIndex + indices);
            D3DINDEXBUFFER_DESC d;
            ok = SUCCEEDED(ib->GetDesc(&d)) && d.Format == D3DFMT_INDEX16 &&
                 copy<IDirect3DIndexBuffer9, D3DINDEXBUFFER_DESC>(ib, firstIndex * 2, indices * 2, &g_indices[e.firstIndex]);
            ib->Release();
            for (UINT i = 0; ok && i < indices; ++i) g_indices[e.firstIndex + i] = WORD(g_indices[e.firstIndex + i] - least);
        }
    }
    float x0 = 1e9f, y0 = 1e9f, x1 = -1e9f, y1 = -1e9f;
    DWORD alpha = 255;
    for (UINT i = 0; ok && i < vertices; ++i) {
        x0 = std::min(x0, v[i].x), x1 = std::max(x1, v[i].x);
        y0 = std::min(y0, v[i].y), y1 = std::max(y1, v[i].y);
        alpha = std::min(alpha, DWORD(v[i].color >> 24));
    }
    e.whole = x1 - x0 > 0.6f * float(vp.Width) && y1 - y0 > 0.6f * float(vp.Height);
    if (!ok || (e.whole && alpha < 255)) {  // a veil over the picture (a fade, a flash) is not an element either
        g_vertices.resize(e.first);
        g_indices.resize(e.firstIndex);
        return;
    }
    dev->GetTexture(0, &e.texture);
    g_elements.push_back(e);
}

bool flat(IDirect3DDevice9* dev) {
    DWORD fvf = 0;
    return SUCCEEDED(dev->GetFVF(&fvf)) && fvf == kFlat;
}

HRESULT STDMETHODCALLTYPE drawHook(IDirect3DDevice9* dev, D3DPRIMITIVETYPE type, UINT start, UINT primitives) {
    HRESULT hr = g_draw(dev, type, start, primitives);
    if (!flat(dev))
        model(dev);
    else
        note(dev, type, primitives, start, corners(type, primitives), 0, false);
    return hr;
}

HRESULT STDMETHODCALLTYPE drawIndexedHook(IDirect3DDevice9* dev, D3DPRIMITIVETYPE type, INT base, UINT least, UINT vertices, UINT start,
                                          UINT primitives) {
    HRESULT hr = g_drawIndexed(dev, type, base, least, vertices, start, primitives);
    if (!flat(dev))
        model(dev);
    else
        note(dev, type, primitives, UINT(base) + least, vertices, start, true, least);  // indices count from the copy
    return hr;
}

template <class F>
void hook(IDirect3DDevice9* dev, int slot, F* replacement, F** original) {
    void** vt = *reinterpret_cast<void***>(dev);
    if (vt[slot] == reinterpret_cast<void*>(replacement)) return;
    DWORD old;
    if (!VirtualProtect(&vt[slot], sizeof(void*), PAGE_EXECUTE_READWRITE, &old)) return;
    if (!*original) *original = reinterpret_cast<F*>(vt[slot]);
    vt[slot] = reinterpret_cast<void*>(replacement);
    VirtualProtect(&vt[slot], sizeof(void*), old, &old);
}

// ReShade, whatever the name of its file: a d3d9.dll next to the game, or a Vulkan layer under DXVK.
bool reshadeLoaded() {
    HMODULE mods[512];
    DWORD bytes = 0;
    if (!K32EnumProcessModules(GetCurrentProcess(), mods, sizeof mods, &bytes)) return false;
    for (DWORD i = 0; i < std::min<DWORD>(bytes / sizeof mods[0], 512); ++i)
        if (GetProcAddress(mods[i], "ReShadeVersion")) return true;
    return false;
}

}  // namespace

bool uiDepthAttach(IDirect3DDevice9* device) {
    g_on = reshadeLoaded();
    if (!g_on) return false;
    hook(device, kDrawPrimitive, &drawHook, &g_draw);
    hook(device, kDrawIndexedPrimitive, &drawIndexedHook, &g_drawIndexed);
    return true;
}

IDirect3DSurface9* uiDepthSurface(IDirect3DDevice9* device, IDirect3DSurface9* back) {
    IDirect3DSurface9* depth = nullptr;
    if (!g_on || FAILED(device->GetDepthStencilSurface(&depth)) || !depth) return nullptr;
    D3DSURFACE_DESC d, b;
    depth->GetDesc(&d);
    back->GetDesc(&b);
    if (d.Width >= b.Width && d.Height >= b.Height && d.MultiSampleType == b.MultiSampleType) return depth;
    depth->Release();
    return nullptr;
}

void uiDepthWrite(IDirect3DDevice9* device, IDirect3DSurface9* depth) {
    if (depth) {
        device->SetRenderState(D3DRS_COLORWRITEENABLE, 0);
        for (const Element& e : g_elements) {
            if (e.whole && g_models) continue;  // the background of a 3D scene
            device->SetTexture(0, e.texture);
            device->SetTextureStageState(0, D3DTSS_ALPHAOP, e.texture ? D3DTOP_MODULATE : D3DTOP_SELECTARG2);
            if (e.indexed)
                device->DrawIndexedPrimitiveUP(e.type, 0, e.vertices, e.primitives, &g_indices[e.firstIndex], D3DFMT_INDEX16,
                                               &g_vertices[e.first], sizeof(OverlayVertex));
            else
                device->DrawPrimitiveUP(e.type, e.primitives, &g_vertices[e.first], sizeof(OverlayVertex));
        }
        device->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_MODULATE);
        device->SetRenderState(D3DRS_COLORWRITEENABLE, 0xf);
    }
    uiDepthForget();
}

void uiDepthForget() {
    for (const Element& e : g_elements)
        if (e.texture) e.texture->Release();
    g_elements.clear();
    g_vertices.clear();
    g_indices.clear();
    g_models = false;
}

}  // namespace rw
