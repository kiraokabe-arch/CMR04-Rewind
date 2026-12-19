// Sony DualSense read directly through HID (Windows has no XInput for it).
//
// Input reports: USB id 0x01; Bluetooth id 0x31 once the controller has received an output
// report, the short id 0x01 before that. Output reports: USB id 0x02; Bluetooth id 0x31 with a
// CRC-32 at the end. Layouts as in Linux's hid-playstation driver.
#include "dualsense.h"

#include <hidsdi.h>
#include <setupapi.h>

#include <algorithm>
#include <cstring>
#include <cwctype>
#include <iterator>
#include <string>
#include <vector>

namespace rw {

namespace {

constexpr WORD kVid = 0x054c;
constexpr WORD kPids[] = {0x0ce6 /* DualSense */, 0x0df2 /* DualSense Edge */};
constexpr DWORD kRumbleMs = 20;  // at most 50 reports per second, Bluetooth is slow
constexpr DWORD kScanMs = 3000;

struct Device {
    bool connected = false, threadRuns = false, bluetooth = false;
    std::wstring path;
    HANDLE file = INVALID_HANDLE_VALUE;
    size_t inputSize = 0, outputSize = 0;
    XINPUT_GAMEPAD pad = {};
    BYTE heavy = 0, light = 0;
    bool dirty = false;
};

SRWLOCK g_lock = SRWLOCK_INIT;  // ready from the start: the in-game menu asks for the pads even when dualSenseStart never ran
Device g_devices[kDualSenseMax];
void (*g_log)(const char*, ...) = nullptr;

struct Lock {
    Lock() { AcquireSRWLockExclusive(&g_lock); }
    ~Lock() { ReleaseSRWLockExclusive(&g_lock); }
};

DWORD crc32(DWORD crc, const BYTE* data, size_t size) {
    for (size_t i = 0; i < size; ++i) {
        crc ^= data[i];
        for (int b = 0; b < 8; ++b) crc = (crc >> 1) ^ (0xedb88320u & (0u - (crc & 1)));
    }
    return crc;
}

SHORT stickAxis(BYTE v) { return SHORT(std::clamp((int(v) - 128) * 258, -32768, 32767)); }
SHORT stickAxisUp(BYTE v) { return SHORT(-1 - stickAxis(v)); }  // reports grow downwards

void parseButtons(BYTE b0, BYTE b1, XINPUT_GAMEPAD& p) {
    static const WORD hat[8] = {
        XINPUT_GAMEPAD_DPAD_UP,
        XINPUT_GAMEPAD_DPAD_UP | XINPUT_GAMEPAD_DPAD_RIGHT,
        XINPUT_GAMEPAD_DPAD_RIGHT,
        XINPUT_GAMEPAD_DPAD_DOWN | XINPUT_GAMEPAD_DPAD_RIGHT,
        XINPUT_GAMEPAD_DPAD_DOWN,
        XINPUT_GAMEPAD_DPAD_DOWN | XINPUT_GAMEPAD_DPAD_LEFT,
        XINPUT_GAMEPAD_DPAD_LEFT,
        XINPUT_GAMEPAD_DPAD_UP | XINPUT_GAMEPAD_DPAD_LEFT,
    };
    WORD w = (b0 & 15) < 8 ? hat[b0 & 15] : 0;
    if (b0 & 0x10) w |= XINPUT_GAMEPAD_X;
    if (b0 & 0x20) w |= XINPUT_GAMEPAD_A;
    if (b0 & 0x40) w |= XINPUT_GAMEPAD_B;
    if (b0 & 0x80) w |= XINPUT_GAMEPAD_Y;
    if (b1 & 0x01) w |= XINPUT_GAMEPAD_LEFT_SHOULDER;
    if (b1 & 0x02) w |= XINPUT_GAMEPAD_RIGHT_SHOULDER;
    if (b1 & 0x10) w |= XINPUT_GAMEPAD_BACK;
    if (b1 & 0x20) w |= XINPUT_GAMEPAD_START;
    if (b1 & 0x40) w |= XINPUT_GAMEPAD_LEFT_THUMB;
    if (b1 & 0x80) w |= XINPUT_GAMEPAD_RIGHT_THUMB;
    p.wButtons = w;
}

bool parseReport(const BYTE* r, size_t size, bool bluetooth, XINPUT_GAMEPAD& p) {
    const BYTE* d;
    if (r[0] == 0x31 && size >= 12) {
        d = r + 2;
    } else if (r[0] == 0x01 && !bluetooth && size >= 11) {
        d = r + 1;
    } else if (r[0] == 0x01 && size >= 10) {  // short Bluetooth report
        p.sThumbLX = stickAxis(r[1]);
        p.sThumbLY = stickAxisUp(r[2]);
        p.sThumbRX = stickAxis(r[3]);
        p.sThumbRY = stickAxisUp(r[4]);
        parseButtons(r[5], r[6], p);
        p.bLeftTrigger = r[8];
        p.bRightTrigger = r[9];
        return true;
    } else {
        return false;
    }
    p.sThumbLX = stickAxis(d[0]);
    p.sThumbLY = stickAxisUp(d[1]);
    p.sThumbRX = stickAxis(d[2]);
    p.sThumbRY = stickAxisUp(d[3]);
    p.bLeftTrigger = d[4];
    p.bRightTrigger = d[5];
    parseButtons(d[7], d[8], p);
    return true;
}

// Rumble through the DualShock 4 compatible motors, the sound-driven haptics stay off.
void sendRumble(Device& dev, HANDLE event, BYTE heavy, BYTE light) {
    std::vector<BYTE> out(std::max<size_t>(dev.outputSize, 78));
    BYTE* common;
    if (dev.bluetooth) {
        static BYTE sequence = 0;
        out[0] = 0x31;
        out[1] = BYTE(sequence << 4);
        out[2] = 0x10;
        sequence = (sequence + 1) & 15;
        common = out.data() + 3;
    } else {
        out[0] = 0x02;
        common = out.data() + 1;
    }
    common[0] = 0x03;  // vibration, no audio haptics
    common[2] = light;
    common[3] = heavy;
    common[39] = 0x04;  // the same on newer firmware
    if (dev.bluetooth) {
        const BYTE seed = 0xa2;
        DWORD crc = ~crc32(crc32(~0u, &seed, 1), out.data(), 74);
        memcpy(out.data() + 74, &crc, 4);
    }
    OVERLAPPED o = {};
    o.hEvent = event;
    ResetEvent(event);
    DWORD done;
    if (WriteFile(dev.file, out.data(), DWORD(dev.outputSize), &done, &o) || GetLastError() != ERROR_IO_PENDING) return;
    if (WaitForSingleObject(event, 100) != WAIT_OBJECT_0) CancelIoEx(dev.file, &o);
    GetOverlappedResult(dev.file, &o, &done, TRUE);  // keeps out alive until the system lets go
}

DWORD WINAPI worker(void* param) {
    Device& dev = *static_cast<Device*>(param);
    std::vector<BYTE> report(dev.inputSize);
    HANDLE readEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr), writeEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    ULONGLONG lastRumble = 0;
    bool alive = true;
    while (alive) {
        OVERLAPPED o = {};
        o.hEvent = readEvent;
        ResetEvent(readEvent);
        DWORD size = 0;
        bool pending = false;
        if (!ReadFile(dev.file, report.data(), DWORD(report.size()), &size, &o)) {
            pending = GetLastError() == ERROR_IO_PENDING;
            alive = pending;
        }
        while (pending) {  // an idle controller may send nothing: rumble goes out anyway
            DWORD wait = WaitForSingleObject(readEvent, kRumbleMs);
            ULONGLONG now = GetTickCount64();
            BYTE heavy = 0, light = 0;
            bool send = false;
            if (now - lastRumble >= kRumbleMs) {
                Lock lock;
                send = dev.dirty;
                heavy = dev.heavy;
                light = dev.light;
            }
            if (send) {
                lastRumble = now;
                sendRumble(dev, writeEvent, heavy, light);
                Lock lock;
                dev.dirty = dev.heavy != heavy || dev.light != light;
            }
            if (wait == WAIT_OBJECT_0) {
                pending = false;
                alive = GetOverlappedResult(dev.file, &o, &size, FALSE) != FALSE;
            }
        }
        if (!alive) break;
        XINPUT_GAMEPAD pad = {};
        if (parseReport(report.data(), size, dev.bluetooth, pad)) {
            Lock lock;
            dev.pad = pad;
        }
    }
    CancelIoEx(dev.file, nullptr);
    CloseHandle(readEvent);
    CloseHandle(writeEvent);
    Lock lock;
    if (g_log) g_log("DualSense %d disconnected", int(&dev - g_devices) + 1);
    CloseHandle(dev.file);
    dev.file = INVALID_HANDLE_VALUE;
    dev.pad = {};
    dev.dirty = false;
    dev.connected = false;
    dev.threadRuns = false;
    return 0;
}

std::wstring lowerCase(std::wstring s) {
    for (wchar_t& c : s) c = wchar_t(towlower(c));
    return s;
}

bool isDualSensePath(const std::wstring& original) {
    std::wstring path = lowerCase(original);
    if (path.find(L"054c") == std::wstring::npos) return false;
    for (const wchar_t* id : {L"pid_0ce6", L"pid&0ce6", L"pid_0df2", L"pid&0df2"})
        if (path.find(id) != std::wstring::npos) return true;
    return false;
}

void open(const std::wstring& path) {
    Device* dev = nullptr;
    {
        Lock lock;
        for (Device& d : g_devices)
            if (d.threadRuns && d.path == path) return;
        // a controller coming back takes its old place
        for (Device& d : g_devices)
            if (d.path == path) dev = &d;
        for (Device& d : g_devices)
            if (!dev && !d.threadRuns && d.path.empty()) dev = &d;
        if (!dev) return;
    }
    HANDLE file = CreateFileW(path.c_str(), GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr,
                              OPEN_EXISTING, FILE_FLAG_OVERLAPPED, nullptr);
    if (file == INVALID_HANDLE_VALUE) {
        static DWORD logged = 0;
        DWORD error = GetLastError();
        if (g_log && error != logged) g_log("could not open a DualSense (error %lu): another program may hold it", error);
        logged = error;
        return;
    }
    PHIDP_PREPARSED_DATA data = nullptr;
    HIDP_CAPS caps = {};
    bool ok = HidD_GetPreparsedData(file, &data) && HidP_GetCaps(data, &caps) == HIDP_STATUS_SUCCESS;
    if (data) HidD_FreePreparsedData(data);
    if (!ok || caps.InputReportByteLength < 10 || !caps.OutputReportByteLength) {
        CloseHandle(file);
        return;
    }
    Lock lock;
    dev->path = path;
    dev->file = file;
    dev->inputSize = caps.InputReportByteLength;
    dev->outputSize = caps.OutputReportByteLength;
    dev->bluetooth = lowerCase(path).find(L"00001124") != std::wstring::npos;
    dev->dirty = true;  // the first output report turns on the full Bluetooth reports
    dev->heavy = dev->light = 0;
    dev->threadRuns = dev->connected = true;
    HANDLE thread = CreateThread(nullptr, 0, &worker, dev, 0, nullptr);
    if (!thread) {
        CloseHandle(file);
        dev->file = INVALID_HANDLE_VALUE;
        dev->threadRuns = dev->connected = false;
        return;
    }
    CloseHandle(thread);
    if (g_log) g_log("DualSense %d ready (%s, vibration)", int(dev - g_devices) + 1, dev->bluetooth ? "Bluetooth" : "USB");
}

void scan() {
    GUID hid;
    HidD_GetHidGuid(&hid);
    HDEVINFO set = SetupDiGetClassDevsW(&hid, nullptr, nullptr, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
    if (set == INVALID_HANDLE_VALUE) return;
    SP_DEVICE_INTERFACE_DATA item = {};
    item.cbSize = sizeof item;
    for (DWORD i = 0; SetupDiEnumDeviceInterfaces(set, nullptr, &hid, i, &item); ++i) {
        DWORD size = 0;
        SetupDiGetDeviceInterfaceDetailW(set, &item, nullptr, 0, &size, nullptr);
        if (size < sizeof(SP_DEVICE_INTERFACE_DETAIL_DATA_W)) continue;
        std::vector<BYTE> buffer(size);
        auto* detail = reinterpret_cast<SP_DEVICE_INTERFACE_DETAIL_DATA_W*>(buffer.data());
        detail->cbSize = sizeof *detail;
        if (SetupDiGetDeviceInterfaceDetailW(set, &item, detail, size, nullptr, nullptr) && isDualSensePath(detail->DevicePath))
            open(detail->DevicePath);
    }
    SetupDiDestroyDeviceInfoList(set);
}

DWORD WINAPI monitor(void*) {
    for (;;) {
        Sleep(kScanMs);
        scan();
    }
}

}  // namespace

void dualSenseStart(void (*log)(const char* fmt, ...)) {
    static bool started = false;
    if (started) return;
    started = true;
    g_log = log;
    scan();
    HANDLE thread = CreateThread(nullptr, 0, &monitor, nullptr, 0, nullptr);
    if (thread) CloseHandle(thread);
}

bool dualSenseConnected(DWORD index) {
    if (index >= kDualSenseMax) return false;
    Lock lock;
    return g_devices[index].connected;
}

bool dualSenseRead(DWORD index, XINPUT_GAMEPAD& pad) {
    if (index >= kDualSenseMax) return false;
    Lock lock;
    if (!g_devices[index].connected) return false;
    pad = g_devices[index].pad;
    return true;
}

void dualSenseRumble(DWORD index, WORD heavy, WORD light) {
    if (index >= kDualSenseMax) return;
    Lock lock;
    Device& d = g_devices[index];
    d.heavy = BYTE(heavy >> 8);
    d.light = BYTE(light >> 8);
    d.dirty = d.connected;
}

void dualSenseFlush(DWORD index) {
    if (index >= kDualSenseMax) return;
    for (int i = 0; i < 10; ++i) {
        {
            Lock lock;
            if (!g_devices[index].dirty) return;
        }
        Sleep(5);
    }
}

bool dualSenseOwnsProduct(DWORD productData1) {
    if (LOWORD(productData1) != kVid) return false;
    if (std::find(std::begin(kPids), std::end(kPids), HIWORD(productData1)) == std::end(kPids)) return false;
    Lock lock;
    for (const Device& d : g_devices)
        if (d.connected) return true;
    return false;
}

}  // namespace rw
