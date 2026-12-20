// Load and memory of the PC, from the kernel interfaces behind the Task Manager:
// NtQuerySystemInformation for the processors, the D3DKMT statistics for the graphics card.
#include "sensors.h"

#include <windows.h>
#include <winternl.h>

#include <d3dkmthk.h>

#include <algorithm>
#include <memory>

namespace rw {

namespace {

using EnumAdapters2_t = NTSTATUS(APIENTRY*)(const D3DKMT_ENUMADAPTERS2*);
using QueryAdapterInfo_t = NTSTATUS(APIENTRY*)(const D3DKMT_QUERYADAPTERINFO*);
using QueryStatistics_t = NTSTATUS(APIENTRY*)(const D3DKMT_QUERYSTATISTICS*);
using CloseAdapter_t = NTSTATUS(APIENTRY*)(const D3DKMT_CLOSEADAPTER*);
using OpenFromHdc_t = NTSTATUS(APIENTRY*)(D3DKMT_OPENADAPTERFROMHDC*);
using QuerySystem_t = NTSTATUS(NTAPI*)(ULONG, PVOID, ULONG, PULONG);

template <class F>
F proc(const wchar_t* dll, const char* name) {
    HMODULE m = GetModuleHandleW(dll);
    return m ? reinterpret_cast<F>(GetProcAddress(m, name)) : nullptr;
}

QueryAdapterInfo_t g_info = nullptr;
QueryStatistics_t g_stats = nullptr;
CloseAdapter_t g_close = nullptr;

template <class T>
bool info(UINT adapter, KMTQUERYADAPTERINFOTYPE type, T& data) {
    D3DKMT_QUERYADAPTERINFO q = {};
    q.hAdapter = adapter;
    q.Type = type;
    q.pPrivateDriverData = &data;
    q.PrivateDriverDataSize = sizeof data;
    return g_info && g_info(&q) >= 0;
}

uint64_t now100ns() {
    static LARGE_INTEGER f = [] { LARGE_INTEGER v; QueryPerformanceFrequency(&v); return v; }();
    LARGE_INTEGER t;
    QueryPerformanceCounter(&t);
    return uint64_t(double(t.QuadPart) * 1e7 / double(f.QuadPart));
}

}  // namespace

Sensors::~Sensors() {
    if (!adapter_ || !g_close) return;
    D3DKMT_CLOSEADAPTER c = {adapter_};
    g_close(&c);
}

void Sensors::open(uint32_t vendor, uint32_t device) {
    auto enumerate = proc<EnumAdapters2_t>(L"gdi32.dll", "D3DKMTEnumAdapters2");
    auto fromHdc = proc<OpenFromHdc_t>(L"gdi32.dll", "D3DKMTOpenAdapterFromHdc");
    g_info = proc<QueryAdapterInfo_t>(L"gdi32.dll", "D3DKMTQueryAdapterInfo");
    g_stats = proc<QueryStatistics_t>(L"gdi32.dll", "D3DKMTQueryStatistics");
    g_close = proc<CloseAdapter_t>(L"gdi32.dll", "D3DKMTCloseAdapter");
    if (!g_info || !g_stats || !g_close) return;

    if (enumerate && vendor) {
        D3DKMT_ADAPTERINFO list[16] = {};
        D3DKMT_ENUMADAPTERS2 e = {};
        e.NumAdapters = 16;
        e.pAdapters = list;
        if (enumerate(&e) >= 0)
            for (ULONG i = 0; i < e.NumAdapters && i < 16; ++i) {
                D3DKMT_QUERY_DEVICE_IDS ids = {};
                if (!adapter_ && info(list[i].hAdapter, KMTQAITYPE_PHYSICALADAPTERDEVICEIDS, ids) && ids.DeviceIds.VendorID == vendor &&
                    ids.DeviceIds.DeviceID == device) {
                    adapter_ = list[i].hAdapter;
                    luidLow_ = list[i].AdapterLuid.LowPart;
                    luidHigh_ = list[i].AdapterLuid.HighPart;
                } else {
                    D3DKMT_CLOSEADAPTER c = {list[i].hAdapter};
                    g_close(&c);
                }
            }
    }
    if (!adapter_ && fromHdc) {
        D3DKMT_OPENADAPTERFROMHDC o = {};
        o.hDc = GetDC(nullptr);
        if (fromHdc(&o) >= 0) {
            adapter_ = o.hAdapter;
            luidLow_ = o.AdapterLuid.LowPart;
            luidHigh_ = o.AdapterLuid.HighPart;
        }
        ReleaseDC(nullptr, o.hDc);
    }
    if (!adapter_) return;

    auto q = std::make_unique<D3DKMT_QUERYSTATISTICS>();
    q->Type = D3DKMT_QUERYSTATISTICS_ADAPTER;
    q->AdapterLuid = {luidLow_, luidHigh_};
    if (g_stats(q.get()) < 0) return;
    nodes_ = (std::min)(q->QueryResult.AdapterInformation.NodeCount, ULONG(32));
    segments_ = (std::min)(q->QueryResult.AdapterInformation.NbSegments, ULONG(32));
    bool any = false;
    for (uint32_t n = 0; n < nodes_; ++n) {
        D3DKMT_NODEMETADATA m = {};
        m.NodeOrdinalAndAdapterIndex = n;
        node3d_[n] = info(adapter_, KMTQAITYPE_NODEMETADATA, m) && m.NodeData.EngineType == DXGK_ENGINE_TYPE_3D;
        any = any || node3d_[n];
    }
    if (!any && nodes_) node3d_[0] = true;
}

void Sensors::sampleGpu() {
    if (!adapter_ || !nodes_) return;
    auto q = std::make_unique<D3DKMT_QUERYSTATISTICS>();
    uint64_t at = now100ns();
    double busy = 0;
    for (uint32_t n = 0; n < nodes_; ++n) {
        if (!node3d_[n]) continue;
        *q = {};
        q->Type = D3DKMT_QUERYSTATISTICS_NODE;
        q->AdapterLuid = {luidLow_, luidHigh_};
        q->QueryNode.NodeId = n;
        if (g_stats(q.get()) < 0) continue;
        uint64_t t = uint64_t(q->QueryResult.NodeInformation.GlobalInformation.RunningTime.QuadPart);
        if (gpuAt_ && at > gpuAt_ && t >= nodeTime_[n]) busy = (std::max)(busy, double(t - nodeTime_[n]) / double(at - gpuAt_));
        nodeTime_[n] = t;
    }
    if (gpuAt_) r_.gpu = float((std::min)(busy, 1.0) * 100);
    gpuAt_ = at;

    double used = 0, total = 0;
    for (uint32_t s = 0; s < segments_; ++s) {
        *q = {};
        q->Type = D3DKMT_QUERYSTATISTICS_SEGMENT;
        q->AdapterLuid = {luidLow_, luidHigh_};
        q->QuerySegment.SegmentId = s;
        if (g_stats(q.get()) < 0 || q->QueryResult.SegmentInformation.Aperture) continue;
        used += double(q->QueryResult.SegmentInformation.BytesResident);
        total += double(q->QueryResult.SegmentInformation.CommitLimit);
    }
    if (total > 0) {
        r_.vramUsed = used;
        r_.vramTotal = total;
    }
    D3DKMT_ADAPTER_PERFDATA p = {};
    if (info(adapter_, KMTQAITYPE_ADAPTERPERFDATA, p) && p.Temperature > 0 && p.Temperature < 1500) r_.gpuTemp = float(p.Temperature) / 10;
}

void Sensors::sampleCpu() {
    static auto query = proc<QuerySystem_t>(L"ntdll.dll", "NtQuerySystemInformation");
    if (!query) return;
    SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION p[64];
    ULONG size = 0;
    if (query(SystemProcessorPerformanceInformation, p, sizeof p, &size) < 0) return;
    int n = int(size / sizeof p[0]);
    double all = 0, top = 0;
    uint64_t sumIdle = 0, sumTotal = 0;
    for (int i = 0; i < n; ++i) {
        uint64_t idle = uint64_t(p[i].IdleTime.QuadPart), total = uint64_t(p[i].KernelTime.QuadPart + p[i].UserTime.QuadPart);
        uint64_t di = idle - idle_[i], dt = total - total_[i];  // the kernel time includes the idle time
        idle_[i] = idle;
        total_[i] = total;
        sumIdle += di;
        sumTotal += dt;
        if (dt && di <= dt) top = (std::max)(top, 1.0 - double(di) / double(dt));
    }
    if (sumTotal && sumIdle <= sumTotal) all = 1.0 - double(sumIdle) / double(sumTotal);
    if (cpuPrimed_) {
        r_.cpu = float(all * 100);
        r_.cpuTop = float(top * 100);
    }
    cpuPrimed_ = true;
}

const Readings& Sensors::sample() {
    sampleCpu();
    sampleGpu();
    MEMORYSTATUSEX m = {sizeof m};
    if (GlobalMemoryStatusEx(&m)) {
        r_.ramTotal = double(m.ullTotalPhys);
        r_.ramUsed = double(m.ullTotalPhys - m.ullAvailPhys);
    }
    return r_;
}

std::wstring shortName(std::wstring s) {
    for (const wchar_t* cut : {L"(R)", L"(TM)", L"(tm)", L"AMD ", L"ATI ", L"Intel ", L"NVIDIA ", L" Laptop GPU", L" Graphics"})
        for (size_t at; (at = s.find(cut)) != std::wstring::npos;) s.erase(at, wcslen(cut));
    while (!s.empty() && s.back() == L' ') s.pop_back();
    while (!s.empty() && s.front() == L' ') s.erase(0, 1);
    return s;
}

std::wstring Sensors::cardName() const {
    auto i = std::make_unique<D3DKMT_ADAPTERREGISTRYINFO>();
    if (!adapter_ || !info(adapter_, KMTQAITYPE_ADAPTERREGISTRYINFO, *i)) return L"";
    return shortName(i->AdapterString);
}

}  // namespace rw
