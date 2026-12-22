// XInput controllers as DirectInput gamepads with separate trigger axes and vibration.
//
// The game creates IDirectInput8A once, enumerates game controllers with EnumDevices, then for
// each one: GetDeviceInfo, GetCapabilities, EnumObjects(axes) + SetProperty(range 0..255 by
// id), EnumEffects / EnumObjects(force feedback actuators), SetDataFormat(c_dfDIJoystick2),
// SetCooperativeLevel, then every frame Poll + GetDeviceState. Force feedback uses
// CreateEffect with constant / periodic / condition effects and DIPROP_AUTOCENTER / FFGAIN.
// The wrapper below implements exactly that surface for a virtual device fed by XInput, and
// hides the Windows DirectInput view of the same controllers (device path contains "IG_").
// DualSense controllers (read through HID, dualsense.cpp) are shown the same way, after the
// XInput slots.
#define DIRECTINPUT_VERSION 0x0800
#include "input.h"

#include <dinput.h>
#include <xinput.h>

#include <algorithm>
#include <cmath>
#include <cstdarg>
#include <cstdio>
#include <cstring>
#include <vector>

#include "../overlay/overlay.h"
#include "../quit.h"
#include "dualsense.h"

namespace rw {

namespace {

InputConfig g_cfg;
bool g_ready = false;
std::wstring g_logPath;

// True while the first player's state draws a stage (see findRaceStates). Unknown: true, so
// nothing changes from before.
bool inRace() {
    if (!g_cfg.stateMachine) return true;
    __try {
        const uint8_t* player = *reinterpret_cast<uint8_t* const*>(g_cfg.stateMachine + 4);
        if (!player) return true;
        uint8_t s = player[0];
        return (g_cfg.raceStates[s / 8] >> (s % 8)) & 1;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return true;
    }
}

void logLine(const char* fmt, ...) {
    if (g_logPath.empty()) return;
    FILE* f = _wfopen(g_logPath.c_str(), L"a");
    if (!f) return;
    va_list a;
    va_start(a, fmt);
    fputs("  Controller: ", f);
    vfprintf(f, fmt, a);
    fputc('\n', f);
    va_end(a);
    fclose(f);
}

// ---- XInput ----

using GetStateFn = DWORD(WINAPI*)(DWORD, XINPUT_STATE*);
using SetStateFn = DWORD(WINAPI*)(DWORD, XINPUT_VIBRATION*);
GetStateFn g_getState = nullptr;
SetStateFn g_setState = nullptr;

bool loadXInput() {
    static bool tried = false;
    if (g_getState) return true;
    if (tried) return false;
    tried = true;
    for (const wchar_t* name : {L"xinput1_4.dll", L"xinput1_3.dll", L"xinput9_1_0.dll"}) {
        HMODULE m = LoadLibraryW(name);
        if (!m) continue;
        g_getState = reinterpret_cast<GetStateFn>(GetProcAddress(m, "XInputGetState"));
        g_setState = reinterpret_cast<SetStateFn>(GetProcAddress(m, "XInputSetState"));
        if (g_getState && g_setState) return true;
        g_getState = nullptr;
        g_setState = nullptr;
    }
    return false;
}

// Slots 0-3 are XInput, the ones after them DualSense controllers.
bool padRead(DWORD slot, XINPUT_GAMEPAD& pad) {
    if (slot >= XUSER_MAX_COUNT) return dualSenseRead(slot - XUSER_MAX_COUNT, pad);
    XINPUT_STATE s;
    if (!g_getState || g_getState(slot, &s) != ERROR_SUCCESS) return false;
    pad = s.Gamepad;
    return true;
}

bool padConnected(DWORD slot) {
    XINPUT_GAMEPAD pad;
    return padRead(slot, pad);
}

// Slots shown to the game (decided when the game enumerates devices).
bool g_slotShown[kPadSlots] = {};

// Virtual device identity. The game stores controller settings by VID/PID, so this is a fixed
// product (the one Windows reports for Xbox 360 controllers) with one instance per slot.
constexpr WORD kVid = 0x045e, kPid = 0x028e;
GUID instanceGuid(DWORD slot) {
    GUID g = {0x52574e44, 0x5043, 0x0400, {0x80, 0x00, 'R', 'E', 'W', 'P', 'A', 'D'}};
    g.Data3 = WORD(0x0400 + slot);
    return g;
}
int slotOf(REFGUID g) {
    for (DWORD i = 0; i < kPadSlots; ++i)
        if (IsEqualGUID(g, instanceGuid(i))) return int(i);
    return -1;
}
GUID productGuid() {
    return {DWORD(kVid) | (DWORD(kPid) << 16), 0, 0, {0, 0, 'P', 'I', 'D', 'V', 'I', 'D'}};
}
void padName(DWORD slot, char* name, size_t size) {
    if (slot >= XUSER_MAX_COUNT)
        sprintf_s(name, size, "DualSense %u", slot - XUSER_MAX_COUNT + 1);
    else
        sprintf_s(name, size, "Xbox Controller %u", slot + 1);
}

// predefined DirectInput property ids (DIPROP_* are the GUID pointers 1, 2, ...)
constexpr UINT_PTR kPropBuffersize = 1;
constexpr UINT_PTR kPropAxismode = 2;
constexpr UINT_PTR kPropGranularity = 3;
constexpr UINT_PTR kPropRange = 4;
constexpr UINT_PTR kPropDeadzone = 5;
constexpr UINT_PTR kPropSaturation = 6;
constexpr UINT_PTR kPropFfgain = 7;
constexpr UINT_PTR kPropFfload = 8;
constexpr UINT_PTR kPropAutocenter = 9;
constexpr UINT_PTR kPropCalibrationmode = 10;
constexpr UINT_PTR kPropInstancename = 13;
constexpr UINT_PTR kPropProductname = 14;
constexpr UINT_PTR kPropJoystickid = 15;
constexpr UINT_PTR kPropVidpid = 24;

// ---- virtual device objects ----

enum Kind : uint8_t { kAxis, kButton, kPov };
struct Obj {
    const GUID* guid;
    Kind kind;
    uint8_t inst;
    DWORD nativeOfs;
    const char* name;
    bool ff;
    WORD usagePage, usage;
};
const Obj kObjs[] = {
    {&GUID_XAxis, kAxis, 0, DIJOFS_X, "Left stick X", true, 1, 0x30},
    {&GUID_YAxis, kAxis, 1, DIJOFS_Y, "Left stick Y", true, 1, 0x31},
    {&GUID_ZAxis, kAxis, 2, DIJOFS_Z, "Left trigger", false, 1, 0x32},
    {&GUID_RxAxis, kAxis, 3, DIJOFS_RX, "Right stick X", false, 1, 0x33},
    {&GUID_RyAxis, kAxis, 4, DIJOFS_RY, "Right stick Y", false, 1, 0x34},
    {&GUID_RzAxis, kAxis, 5, DIJOFS_RZ, "Right trigger", false, 1, 0x35},
    {&GUID_Button, kButton, 0, DIJOFS_BUTTON(0), "A", false, 9, 1},
    {&GUID_Button, kButton, 1, DIJOFS_BUTTON(1), "B", false, 9, 2},
    {&GUID_Button, kButton, 2, DIJOFS_BUTTON(2), "X", false, 9, 3},
    {&GUID_Button, kButton, 3, DIJOFS_BUTTON(3), "Y", false, 9, 4},
    {&GUID_Button, kButton, 4, DIJOFS_BUTTON(4), "LB", false, 9, 5},
    {&GUID_Button, kButton, 5, DIJOFS_BUTTON(5), "RB", false, 9, 6},
    {&GUID_Button, kButton, 6, DIJOFS_BUTTON(6), "Back", false, 9, 7},
    {&GUID_Button, kButton, 7, DIJOFS_BUTTON(7), "Start", false, 9, 8},
    {&GUID_Button, kButton, 8, DIJOFS_BUTTON(8), "Left stick", false, 9, 9},
    {&GUID_Button, kButton, 9, DIJOFS_BUTTON(9), "Right stick", false, 9, 10},
    {&GUID_POV, kPov, 0, DIJOFS_POV(0), "D-pad", false, 1, 0x39},
};
constexpr int kObjCount = int(sizeof kObjs / sizeof kObjs[0]);
constexpr int kAxes = 6, kButtons = 10, kPovs = 1;
constexpr double kGameDeadzone = 8000.0 / 32767.0 + 2.0 / 255.0;
constexpr double kMenuThreshold = 0.5;  // stick travel (after our deadzone) that moves a menu selection
constexpr double kPedalDeadzone = 65.0 / 255.0;
const WORD kButtonBits[kButtons] = {XINPUT_GAMEPAD_A, XINPUT_GAMEPAD_B, XINPUT_GAMEPAD_X, XINPUT_GAMEPAD_Y,
                                    XINPUT_GAMEPAD_LEFT_SHOULDER, XINPUT_GAMEPAD_RIGHT_SHOULDER, XINPUT_GAMEPAD_BACK,
                                    XINPUT_GAMEPAD_START, XINPUT_GAMEPAD_LEFT_THUMB, XINPUT_GAMEPAD_RIGHT_THUMB};

DWORD typeOf(const Obj& o) {
    switch (o.kind) {
    case kAxis: return DIDFT_ABSAXIS | DIDFT_MAKEINSTANCE(o.inst) | (o.ff ? DIDFT_FFACTUATOR : 0);
    case kButton: return DIDFT_PSHBUTTON | DIDFT_MAKEINSTANCE(o.inst);
    default: return DIDFT_POV | DIDFT_MAKEINSTANCE(o.inst);
    }
}

bool kindMatches(DWORD type, Kind k) {
    switch (k) {
    case kAxis: return (type & DIDFT_AXIS) != 0;
    case kButton: return (type & DIDFT_BUTTON) != 0;
    default: return (type & DIDFT_POV) != 0;
    }
}

// ---- force feedback effects ----

enum class Fx { Constant, Ramp, Periodic, Condition, Custom };
struct FxInfo {
    const GUID* guid;
    Fx fx;
    DWORD type;
    const char* name;
};
const FxInfo kEffects[] = {
    {&GUID_ConstantForce, Fx::Constant, DIEFT_CONSTANTFORCE | DIEFT_FFATTACK | DIEFT_FFFADE, "Constant"},
    {&GUID_RampForce, Fx::Ramp, DIEFT_RAMPFORCE | DIEFT_FFATTACK | DIEFT_FFFADE, "Ramp"},
    {&GUID_Square, Fx::Periodic, DIEFT_PERIODIC | DIEFT_FFATTACK | DIEFT_FFFADE, "Square"},
    {&GUID_Sine, Fx::Periodic, DIEFT_PERIODIC | DIEFT_FFATTACK | DIEFT_FFFADE, "Sine"},
    {&GUID_Triangle, Fx::Periodic, DIEFT_PERIODIC | DIEFT_FFATTACK | DIEFT_FFFADE, "Triangle"},
    {&GUID_SawtoothUp, Fx::Periodic, DIEFT_PERIODIC | DIEFT_FFATTACK | DIEFT_FFFADE, "Sawtooth up"},
    {&GUID_SawtoothDown, Fx::Periodic, DIEFT_PERIODIC | DIEFT_FFATTACK | DIEFT_FFFADE, "Sawtooth down"},
    {&GUID_Spring, Fx::Condition, DIEFT_CONDITION, "Spring"},
    {&GUID_Damper, Fx::Condition, DIEFT_CONDITION, "Damper"},
    {&GUID_Inertia, Fx::Condition, DIEFT_CONDITION, "Inertia"},
    {&GUID_Friction, Fx::Condition, DIEFT_CONDITION, "Friction"},
};

const FxInfo* effectInfo(REFGUID g) {
    for (const FxInfo& e : kEffects)
        if (IsEqualGUID(g, *e.guid)) return &e;
    return nullptr;
}

void fillEffectInfo(DIEFFECTINFOA* info, const FxInfo& e) {
    info->guid = *e.guid;
    info->dwEffType = e.type;
    info->dwStaticParams = DIEP_ALLPARAMS;
    info->dwDynamicParams = DIEP_ALLPARAMS;
    strcpy_s(info->tszName, e.name);
}

class Pad;

class Effect : public IDirectInputEffect {
public:
    Effect(Pad* pad, const FxInfo& info);
    ~Effect();

    STDMETHODIMP QueryInterface(REFIID iid, void** out) override {
        if (IsEqualIID(iid, IID_IUnknown) || IsEqualIID(iid, IID_IDirectInputEffect)) {
            AddRef();
            *out = this;
            return S_OK;
        }
        *out = nullptr;
        return E_NOINTERFACE;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return ULONG(InterlockedIncrement(&ref_)); }
    STDMETHODIMP_(ULONG) Release() override {
        LONG r = InterlockedDecrement(&ref_);
        if (r == 0) delete this;
        return ULONG(r);
    }
    STDMETHODIMP Initialize(HINSTANCE, DWORD, REFGUID) override { return DI_OK; }
    STDMETHODIMP GetEffectGuid(LPGUID g) override {
        if (!g) return E_POINTER;
        *g = *info_.guid;
        return DI_OK;
    }
    STDMETHODIMP GetParameters(LPDIEFFECT p, DWORD flags) override;
    STDMETHODIMP SetParameters(LPCDIEFFECT p, DWORD flags) override;
    STDMETHODIMP Start(DWORD iterations, DWORD flags) override;
    STDMETHODIMP Stop() override {
        playing_ = false;
        return DI_OK;
    }
    STDMETHODIMP GetEffectStatus(LPDWORD status) override {
        if (!status) return E_POINTER;
        *status = playing(GetTickCount64()) ? DIEGES_PLAYING : 0;
        return DI_OK;
    }
    STDMETHODIMP Download() override { return DI_OK; }
    STDMETHODIMP Unload() override {
        playing_ = false;
        return DI_OK;
    }
    STDMETHODIMP Escape(LPDIEFFESCAPE) override { return DIERR_UNSUPPORTED; }

    bool playing(ULONGLONG now) const {
        if (!playing_ || now < start_) return false;
        return end_ == 0 || now < end_;
    }
    // strength 0..10000 at time now (before the device and user gains)
    int strength(ULONGLONG now) const;
    void detach() { pad_ = nullptr; }
    Fx kind() const { return info_.fx; }

private:
    LONG ref_ = 1;
    Pad* pad_;
    FxInfo info_;
    DWORD duration_ = INFINITE, gain_ = DI_FFNOMINALMAX, startDelay_ = 0, triggerButton_ = DIEB_NOTRIGGER,
          triggerRepeat_ = 0, samplePeriod_ = 0;
    DWORD axes_ = 0, axis_[2] = {}, flags_ = DIEFF_CARTESIAN | DIEFF_OBJECTOFFSETS;
    LONG direction_[2] = {};
    DIENVELOPE envelope_ = {};
    bool hasEnvelope_ = false;
    BYTE params_[128] = {};
    DWORD paramsSize_ = 0;
    bool playing_ = false;
    ULONGLONG start_ = 0, end_ = 0;
};

// ---- the virtual gamepad ----

struct AxisProps {
    LONG min = 0, max = 65535;
    DWORD deadzone = 0, saturation = 10000;
};

class Pad : public IDirectInputDevice8A {
public:
    explicit Pad(DWORD slot) : slot_(slot) {}
    ~Pad() {
        for (Effect* e : effects_) e->detach();
        rumble(0, 0);
        if (slot_ >= XUSER_MAX_COUNT) dualSenseFlush(slot_ - XUSER_MAX_COUNT);
    }

    // IUnknown
    STDMETHODIMP QueryInterface(REFIID iid, void** out) override {
        if (IsEqualIID(iid, IID_IUnknown) || IsEqualIID(iid, IID_IDirectInputDevice8A)) {
            AddRef();
            *out = this;
            return S_OK;
        }
        *out = nullptr;
        return E_NOINTERFACE;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return ULONG(InterlockedIncrement(&ref_)); }
    STDMETHODIMP_(ULONG) Release() override {
        LONG r = InterlockedDecrement(&ref_);
        if (r == 0) delete this;
        return ULONG(r);
    }

    STDMETHODIMP GetCapabilities(LPDIDEVCAPS caps) override {
        if (!caps || (caps->dwSize != sizeof(DIDEVCAPS) && caps->dwSize != sizeof(DIDEVCAPS_DX3))) return DIERR_INVALIDPARAM;
        DWORD size = caps->dwSize;
        memset(caps, 0, size);
        caps->dwSize = size;
        caps->dwFlags = (padConnected(slot_) ? DIDC_ATTACHED : 0) |
                        (ffEnabled() ? DIDC_FORCEFEEDBACK | DIDC_FFATTACK | DIDC_FFFADE : 0);
        caps->dwDevType = devType();
        caps->dwAxes = kAxes;
        caps->dwButtons = kButtons;
        caps->dwPOVs = kPovs;
        if (size == sizeof(DIDEVCAPS)) {
            caps->dwFFSamplePeriod = 1000;
            caps->dwFFMinTimeResolution = 1000;
        }
        return DI_OK;
    }

    STDMETHODIMP EnumObjects(LPDIENUMDEVICEOBJECTSCALLBACKA cb, LPVOID ref, DWORD flags) override {
        if (!cb) return DIERR_INVALIDPARAM;
        DWORD kinds = flags & (DIDFT_AXIS | DIDFT_BUTTON | DIDFT_POV), attrs = flags & 0xff000000u /* attribute bits: FF actuator, output... */;
        for (int i = 0; i < kObjCount; ++i) {
            const Obj& o = kObjs[i];
            DWORD t = typeOf(o);
            if (kinds && !kindMatches(kinds, o.kind)) continue;
            if ((attrs & t) != attrs) continue;
            DIDEVICEOBJECTINSTANCEA inst;
            objectInstance(i, &inst);
            if (cb(&inst, ref) == DIENUM_STOP) break;
        }
        return DI_OK;
    }

    STDMETHODIMP GetProperty(REFGUID prop, LPDIPROPHEADER h) override {
        if (!h) return DIERR_INVALIDPARAM;
        switch (propId(prop)) {
        case kPropRange: {
            int a = axisOf(h);
            if (a < 0 || h->dwSize < sizeof(DIPROPRANGE)) return DIERR_INVALIDPARAM;
            auto* r = reinterpret_cast<DIPROPRANGE*>(h);
            r->lMin = axes_[a].min;
            r->lMax = axes_[a].max;
            return DI_OK;
        }
        case kPropDeadzone:
        case kPropSaturation: {
            int a = axisOf(h);
            if (a < 0 || h->dwSize < sizeof(DIPROPDWORD)) return DIERR_INVALIDPARAM;
            reinterpret_cast<DIPROPDWORD*>(h)->dwData =
                propId(prop) == kPropDeadzone ? axes_[a].deadzone : axes_[a].saturation;
            return DI_OK;
        }
        case kPropFfgain: return dword(h, ffGain_);
        case kPropAutocenter: return dword(h, autoCenter_);
        case kPropBuffersize: return dword(h, bufferSize_);
        case kPropAxismode: return dword(h, DIPROPAXISMODE_ABS);
        case kPropFfload: return dword(h, 0);
        case kPropJoystickid: return dword(h, slot_);
        case kPropVidpid: return dword(h, DWORD(kVid) | (DWORD(kPid) << 16));
        case kPropGranularity: return dword(h, 1);
        case kPropProductname:
        case kPropInstancename: {
            if (h->dwSize < sizeof(DIPROPSTRING)) return DIERR_INVALIDPARAM;
            char name[32];
            padName(slot_, name, sizeof name);
            MultiByteToWideChar(CP_ACP, 0, name, -1, reinterpret_cast<DIPROPSTRING*>(h)->wsz, MAX_PATH);
            return DI_OK;
        }
        default: return DIERR_UNSUPPORTED;
        }
    }

    STDMETHODIMP SetProperty(REFGUID prop, LPCDIPROPHEADER h) override {
        if (!h) return DIERR_INVALIDPARAM;
        switch (propId(prop)) {
        case kPropRange: {
            if (h->dwSize < sizeof(DIPROPRANGE)) return DIERR_INVALIDPARAM;
            auto* r = reinterpret_cast<const DIPROPRANGE*>(h);
            if (r->lMin >= r->lMax) return DIERR_INVALIDPARAM;
            return forAxes(h, [&](AxisProps& a) { a.min = r->lMin, a.max = r->lMax; });
        }
        case kPropDeadzone:
        case kPropSaturation: {
            if (h->dwSize < sizeof(DIPROPDWORD)) return DIERR_INVALIDPARAM;
            DWORD v = reinterpret_cast<const DIPROPDWORD*>(h)->dwData;
            if (v > 10000) return DIERR_INVALIDPARAM;
            bool dz = propId(prop) == kPropDeadzone;
            return forAxes(h, [&](AxisProps& a) { (dz ? a.deadzone : a.saturation) = v; });
        }
        case kPropFfgain:
            if (h->dwSize < sizeof(DIPROPDWORD)) return DIERR_INVALIDPARAM;
            ffGain_ = reinterpret_cast<const DIPROPDWORD*>(h)->dwData;
            if (ffGain_ > 10000) ffGain_ = 10000;
            return DI_OK;
        case kPropAutocenter:
            if (h->dwSize < sizeof(DIPROPDWORD)) return DIERR_INVALIDPARAM;
            autoCenter_ = reinterpret_cast<const DIPROPDWORD*>(h)->dwData;
            return DI_OK;
        case kPropBuffersize:
            if (h->dwSize < sizeof(DIPROPDWORD)) return DIERR_INVALIDPARAM;
            bufferSize_ = reinterpret_cast<const DIPROPDWORD*>(h)->dwData;
            return DI_OK;
        case kPropAxismode:
        case kPropCalibrationmode: return DI_OK;
        default: return DIERR_UNSUPPORTED;
        }
    }

    STDMETHODIMP Acquire() override {
        if (!format_.valid) return DIERR_INVALIDPARAM;
        if (acquired_) return S_FALSE;
        acquired_ = true;
        return DI_OK;
    }
    STDMETHODIMP Unacquire() override {
        if (!acquired_) return DI_NOEFFECT;
        acquired_ = false;
        for (Effect* e : effects_) e->Stop();
        rumble(0, 0);
        return DI_OK;
    }

    STDMETHODIMP GetDeviceState(DWORD size, LPVOID data) override {
        if (!data || !format_.valid || size != format_.size) return DIERR_INVALIDPARAM;
        if (!acquired_) return DIERR_NOTACQUIRED;
        BYTE* out = static_cast<BYTE*>(data);
        memset(out, 0, size);
        for (DWORD ofs : format_.freePovs)
            if (ofs + 4 <= size) *reinterpret_cast<DWORD*>(out + ofs) = DWORD(-1);
        XINPUT_GAMEPAD gp = {};
        // while the in-game menu is open the game sees the controller at rest
        bool ok = !overlayOpen() && padRead(slot_, gp);
        if (ok) gp.wButtons = overlayPadButtons(slot_, gp.wButtons);
        double lx = 0, ly = 0, rx = 0, ry = 0, lt = 0, rt = 0;
        if (ok) {
            stick(gp.sThumbLX, gp.sThumbLY, lx, ly);
            stick(gp.sThumbRX, gp.sThumbRY, rx, ry);
            if (g_cfg.steeringCurve > 1.0f) lx = std::copysign(std::pow(std::fabs(lx), double(g_cfg.steeringCurve)), lx);
            lt = trigger(gp.bLeftTrigger);
            rt = trigger(gp.bRightTrigger);
        }
        // Centred triggers follow the direction Windows uses on its shared trigger axis: left
        // towards the maximum, right towards the minimum. For a gamepad the game reads the
        // accelerator on the lower half of its axis and the brake on the upper half.
        if (g_cfg.triggersFromCentre) rt = -rt;
        // In the menus the full travel is not needed and a light touch must not move the
        // selection: a stick counts from half its travel, and the game's own deadzone stays.
        const bool menu = !inRace();
        if (menu) {
            for (double* v : {&lx, &ly, &rx, &ry})
                if (std::fabs(*v) < kMenuThreshold) *v = 0;
        }
        const double axisValue[kAxes] = {lx, -ly, lt, rx, -ry, rt};
        const bool isTrigger[kAxes] = {false, false, true, false, false, true};
        // Past the game's deadzone only along the main direction of each stick: the small
        // sideways part of a push stays inside it, so menus do not take a push right for a push up.
        auto main = [](double a, double b) { return std::fabs(a) >= 0.4 * std::sqrt(a * a + b * b); };
        const bool skipDz[kAxes] = {main(lx, ly), main(ly, lx), true, main(rx, ry), main(ry, rx), true};
        for (int i = 0; i < kObjCount; ++i) {
            int ofs = format_.ofs[i];
            if (ofs < 0) continue;
            const Obj& o = kObjs[i];
            if (o.kind == kAxis) {
                if (DWORD(ofs) + 4 > size) continue;
                *reinterpret_cast<LONG*>(out + ofs) = scale(axes_[o.inst], axisValue[o.inst], isTrigger[o.inst], skipDz[o.inst] && !menu);
            } else if (o.kind == kButton) {
                if (DWORD(ofs) >= size) continue;
                out[ofs] = ok && (gp.wButtons & kButtonBits[o.inst]) ? 0x80 : 0;
            } else {
                if (DWORD(ofs) + 4 > size) continue;
                *reinterpret_cast<DWORD*>(out + ofs) = ok ? pov(gp.wButtons) : DWORD(-1);
            }
        }
        updateRumble();
        return DI_OK;
    }

    STDMETHODIMP GetDeviceData(DWORD size, LPDIDEVICEOBJECTDATA, LPDWORD count, DWORD) override {
        if (!count || size != sizeof(DIDEVICEOBJECTDATA)) return DIERR_INVALIDPARAM;
        if (!acquired_) return DIERR_NOTACQUIRED;
        *count = 0;  // no buffered input: the game polls the state
        return DI_OK;
    }

    STDMETHODIMP SetDataFormat(LPCDIDATAFORMAT df) override {
        if (!df || !df->rgodf || df->dwObjSize != sizeof(DIOBJECTDATAFORMAT)) return DIERR_INVALIDPARAM;
        if (acquired_) return DIERR_ACQUIRED;
        Format f;
        f.size = df->dwDataSize;
        bool used[kObjCount] = {};
        for (DWORD n = 0; n < df->dwNumObjs; ++n) {
            const DIOBJECTDATAFORMAT& e = df->rgodf[n];
            DWORD aspect = e.dwFlags & DIDOI_ASPECTMASK;
            bool isPov = (e.dwType & DIDFT_POV) != 0;
            int found = -1;
            if (!aspect || aspect == DIDOI_ASPECTPOSITION) {
                for (int i = 0; i < kObjCount && found < 0; ++i) {
                    const Obj& o = kObjs[i];
                    if (used[i] || !kindMatches(e.dwType, o.kind)) continue;
                    if (e.pguid && !IsEqualGUID(*e.pguid, *o.guid)) continue;
                    if ((e.dwType & DIDFT_ANYINSTANCE) != DIDFT_ANYINSTANCE && DIDFT_GETINSTANCE(e.dwType) != o.inst) continue;
                    if ((e.dwType & DIDFT_FFACTUATOR) && !o.ff) continue;
                    found = i;
                }
            }
            if (found >= 0) {
                used[found] = true;
                f.ofs[found] = int(e.dwOfs);
            } else if (isPov) {
                f.freePovs.push_back(e.dwOfs);
            }
        }
        f.valid = true;
        format_ = f;
        return DI_OK;
    }

    STDMETHODIMP SetEventNotification(HANDLE) override { return DI_OK; }
    STDMETHODIMP SetCooperativeLevel(HWND, DWORD) override { return DI_OK; }

    STDMETHODIMP GetObjectInfo(LPDIDEVICEOBJECTINSTANCEA inst, DWORD obj, DWORD how) override {
        if (!inst) return DIERR_INVALIDPARAM;
        int i = find(obj, how);
        if (i < 0) return DIERR_OBJECTNOTFOUND;
        objectInstance(i, inst);
        return DI_OK;
    }

    STDMETHODIMP GetDeviceInfo(LPDIDEVICEINSTANCEA di) override {
        if (!di || (di->dwSize != sizeof(DIDEVICEINSTANCEA) && di->dwSize != sizeof(DIDEVICEINSTANCE_DX3A)))
            return DIERR_INVALIDPARAM;
        deviceInstance(slot_, di);
        return DI_OK;
    }

    STDMETHODIMP RunControlPanel(HWND, DWORD) override { return DIERR_UNSUPPORTED; }
    STDMETHODIMP Initialize(HINSTANCE, DWORD, REFGUID) override { return DI_OK; }

    STDMETHODIMP CreateEffect(REFGUID g, LPCDIEFFECT params, LPDIRECTINPUTEFFECT* out, LPUNKNOWN) override {
        if (!out) return DIERR_INVALIDPARAM;
        *out = nullptr;
        if (!ffEnabled()) return DIERR_UNSUPPORTED;
        const FxInfo* info = effectInfo(g);
        if (!info) return DIERR_DEVICENOTREG;
        auto* e = new Effect(this, *info);
        if (params) {
            HRESULT hr = e->SetParameters(params, DIEP_ALLPARAMS_DX5 | (params->dwSize >= sizeof(DIEFFECT) ? DIEP_STARTDELAY : 0));
            if (FAILED(hr)) {
                e->Release();
                return hr;
            }
        }
        if (!loggedEffects_[info - kEffects]) {
            loggedEffects_[info - kEffects] = true;
            logLine("pad %u uses the %s effect", slot_ + 1, info->name);
        }
        *out = e;
        return DI_OK;
    }

    STDMETHODIMP EnumEffects(LPDIENUMEFFECTSCALLBACKA cb, LPVOID ref, DWORD type) override {
        if (!cb) return DIERR_INVALIDPARAM;
        if (!ffEnabled()) return DI_OK;
        for (const FxInfo& e : kEffects) {
            if (type != DIEFT_ALL && DIEFT_GETTYPE(type) != DIEFT_GETTYPE(e.type)) continue;
            DIEFFECTINFOA info = {};
            info.dwSize = sizeof info;
            fillEffectInfo(&info, e);
            if (cb(&info, ref) == DIENUM_STOP) break;
        }
        return DI_OK;
    }

    STDMETHODIMP GetEffectInfo(LPDIEFFECTINFOA info, REFGUID g) override {
        if (!info) return DIERR_INVALIDPARAM;
        const FxInfo* e = ffEnabled() ? effectInfo(g) : nullptr;
        if (!e) return DIERR_DEVICENOTREG;
        fillEffectInfo(info, *e);
        return DI_OK;
    }

    STDMETHODIMP GetForceFeedbackState(LPDWORD state) override {
        if (!state) return DIERR_INVALIDPARAM;
        if (!ffEnabled()) return DIERR_UNSUPPORTED;
        *state = (effects_.empty() ? DIGFFS_EMPTY : 0) | (paused_ ? DIGFFS_PAUSED : DIGFFS_STOPPED) |
                 (actuatorsOn_ ? DIGFFS_ACTUATORSON : DIGFFS_ACTUATORSOFF) | DIGFFS_POWERON;
        return DI_OK;
    }

    STDMETHODIMP SendForceFeedbackCommand(DWORD cmd) override {
        if (!ffEnabled()) return DIERR_UNSUPPORTED;
        switch (cmd) {
        case DISFFC_RESET:
        case DISFFC_STOPALL:
            for (Effect* e : effects_) e->Stop();
            paused_ = false;
            break;
        case DISFFC_PAUSE: paused_ = true; break;
        case DISFFC_CONTINUE: paused_ = false; break;
        case DISFFC_SETACTUATORSON: actuatorsOn_ = true; break;
        case DISFFC_SETACTUATORSOFF: actuatorsOn_ = false; break;
        default: return DIERR_INVALIDPARAM;
        }
        updateRumble();
        return DI_OK;
    }

    STDMETHODIMP EnumCreatedEffectObjects(LPDIENUMCREATEDEFFECTOBJECTSCALLBACK cb, LPVOID ref, DWORD) override {
        if (!cb) return DIERR_INVALIDPARAM;
        std::vector<Effect*> copy = effects_;
        for (Effect* e : copy)
            if (cb(e, ref) == DIENUM_STOP) break;
        return DI_OK;
    }

    STDMETHODIMP Escape(LPDIEFFESCAPE) override { return DIERR_UNSUPPORTED; }
    STDMETHODIMP Poll() override {
        if (!acquired_) return DIERR_NOTACQUIRED;
        updateRumble();
        return DI_OK;
    }
    STDMETHODIMP SendDeviceData(DWORD, LPCDIDEVICEOBJECTDATA, LPDWORD, DWORD) override { return DIERR_UNSUPPORTED; }
    STDMETHODIMP EnumEffectsInFile(LPCSTR, LPDIENUMEFFECTSINFILECALLBACK, LPVOID, DWORD) override { return DIERR_UNSUPPORTED; }
    STDMETHODIMP WriteEffectToFile(LPCSTR, DWORD, LPDIFILEEFFECT, DWORD) override { return DIERR_UNSUPPORTED; }
    STDMETHODIMP BuildActionMap(LPDIACTIONFORMATA, LPCSTR, DWORD) override { return DIERR_UNSUPPORTED; }
    STDMETHODIMP SetActionMap(LPDIACTIONFORMATA, LPCSTR, DWORD) override { return DIERR_UNSUPPORTED; }
    STDMETHODIMP GetImageInfo(LPDIDEVICEIMAGEINFOHEADERA) override { return DIERR_UNSUPPORTED; }

    static DWORD devType() {
        return DI8DEVTYPE_GAMEPAD | (DI8DEVTYPEGAMEPAD_STANDARD << 8) | DIDEVTYPE_HID;
    }
    static void deviceInstance(DWORD slot, DIDEVICEINSTANCEA* di) {
        DWORD size = di->dwSize;
        memset(di, 0, size);
        di->dwSize = size;
        di->guidInstance = instanceGuid(slot);
        di->guidProduct = productGuid();
        di->dwDevType = devType();
        padName(slot, di->tszInstanceName, sizeof di->tszInstanceName);
        padName(slot, di->tszProductName, sizeof di->tszProductName);
        if (size == sizeof(DIDEVICEINSTANCEA)) {
            if (ffEnabled()) di->guidFFDriver = instanceGuid(slot);
            di->wUsagePage = 1;
            di->wUsage = 5;
        }
    }

    void addEffect(Effect* e) { effects_.push_back(e); }
    void removeEffect(Effect* e) {
        for (size_t i = 0; i < effects_.size(); ++i)
            if (effects_[i] == e) {
                effects_.erase(effects_.begin() + long(i));
                break;
            }
        updateRumble();
    }
    void updateRumble() {
        if (!ffEnabled()) return;
        ULONGLONG now = GetTickCount64();
        int sum = 0;
        if (acquired_ && !paused_ && actuatorsOn_)
            for (Effect* e : effects_)
                if (e->playing(now)) sum += e->strength(now);
        // The game drives a steering wheel: a constant force pulls the rim all the time, springs
        // and dampers centre it, sine waves carry the road surface. On a gamepad only the road
        // (periodic effects) and sudden changes of the steering force (bumps, landings, crashes)
        // become vibration; a steady pull would just rumble without pause.
        double road = 0, pull = 0;
        if (acquired_ && !paused_ && actuatorsOn_)
            for (Effect* e : effects_) {
                if (!e->playing(now)) continue;
                if (e->kind() == Fx::Periodic) road += e->strength(now);
                if (e->kind() == Fx::Constant || e->kind() == Fx::Ramp) pull += e->strength(now);
            }
        double dt = lastTick_ ? double(now - lastTick_) : 0.0;
        lastTick_ = now;
        impulse_ = std::max(impulse_ * std::exp(-dt / 120.0), std::fabs(pull - lastPull_));
        lastPull_ = pull;
        double gain = ffGain_ / 10000.0 * g_cfg.vibration / 100.0;
        double heavy = (impulse_ + road * 0.5) / 10000.0 * gain, light = (road * 0.8 + impulse_ * 0.3) / 10000.0 * gain;
        rumble(WORD(std::min(heavy, 1.0) * 65535.0 + 0.5), WORD(std::min(light, 1.0) * 65535.0 + 0.5));
    }

private:
    struct Format {
        bool valid = false;
        DWORD size = 0;
        int ofs[kObjCount];
        std::vector<DWORD> freePovs;
        Format() {
            for (int& o : ofs) o = -1;
        }
    };

    static bool ffEnabled() { return g_cfg.vibration > 0; }

    static UINT_PTR propId(REFGUID prop) { return reinterpret_cast<UINT_PTR>(&prop); }

    static HRESULT dword(LPDIPROPHEADER h, DWORD v) {
        if (h->dwSize < sizeof(DIPROPDWORD)) return DIERR_INVALIDPARAM;
        reinterpret_cast<DIPROPDWORD*>(h)->dwData = v;
        return DI_OK;
    }

    // object index for (obj, how) as used by GetObjectInfo and property headers
    int find(DWORD obj, DWORD how) const {
        for (int i = 0; i < kObjCount; ++i) {
            if (how == DIPH_BYOFFSET) {
                if (format_.valid ? format_.ofs[i] == int(obj) : kObjs[i].nativeOfs == obj) return i;
            } else if (how == DIPH_BYID) {
                DWORD t = typeOf(kObjs[i]);
                if (DIDFT_GETINSTANCE(obj) == DIDFT_GETINSTANCE(t) && (DIDFT_GETTYPE(obj) & DIDFT_GETTYPE(t))) return i;
            } else if (how == DIPH_BYUSAGE) {
                if (LOWORD(obj) == kObjs[i].usagePage && HIWORD(obj) == kObjs[i].usage) return i;
            }
        }
        return -1;
    }
    int axisOf(LPCDIPROPHEADER h) const {
        int i = find(h->dwObj, h->dwHow);
        return i >= 0 && kObjs[i].kind == kAxis ? kObjs[i].inst : -1;
    }
    template <class F>
    HRESULT forAxes(LPCDIPROPHEADER h, F f) {
        if (h->dwHow == DIPH_DEVICE) {
            for (AxisProps& a : axes_) f(a);
            return DI_OK;
        }
        int a = axisOf(h);
        if (a < 0) return DIERR_OBJECTNOTFOUND;
        f(axes_[a]);
        return DI_OK;
    }

    void objectInstance(int i, DIDEVICEOBJECTINSTANCEA* inst) const {
        const Obj& o = kObjs[i];
        DWORD size = inst->dwSize == sizeof(DIDEVICEOBJECTINSTANCE_DX3A) ? inst->dwSize : sizeof(DIDEVICEOBJECTINSTANCEA);
        memset(inst, 0, size);
        inst->dwSize = size;
        inst->guidType = *o.guid;
        inst->dwOfs = format_.valid && format_.ofs[i] >= 0 ? DWORD(format_.ofs[i]) : o.nativeOfs;
        inst->dwType = typeOf(o);
        inst->dwFlags = o.kind == kAxis ? DIDOI_ASPECTPOSITION | (o.ff ? DIDOI_FFACTUATOR : 0) : 0;
        strcpy_s(inst->tszName, o.name);
        if (size == sizeof(DIDEVICEOBJECTINSTANCEA)) {
            inst->dwFFMaxForce = o.ff ? 10000 : 0;
            inst->dwFFForceResolution = o.ff ? 1 : 0;
            inst->wUsagePage = o.usagePage;
            inst->wUsage = o.usage;
        }
    }

    static void stick(SHORT x, SHORT y, double& ox, double& oy) {
        double fx = x / 32767.0, fy = y / 32767.0;
        if (fx < -1) fx = -1;
        if (fy < -1) fy = -1;
        double m = std::sqrt(fx * fx + fy * fy), dz = g_cfg.deadzone / 100.0;
        if (m <= dz || m == 0) {
            ox = oy = 0;
            return;
        }
        double k = ((m >= 1 ? 1 : m) - dz) / (1 - dz) / m;
        ox = fx * k;
        oy = fy * k;
        if (ox > 1) ox = 1;
        if (ox < -1) ox = -1;
        if (oy > 1) oy = 1;
        if (oy < -1) oy = -1;
    }
    static double trigger(BYTE v) {
        double t = v / 255.0, dz = g_cfg.triggerDeadzone / 100.0;
        return t <= dz ? 0 : (t - dz) / (1 - dz);
    }
    // n in -1..1 (sticks) or 0..1 (triggers) to the axis range, with DirectInput deadzone/saturation
    static LONG scale(const AxisProps& a, double n, bool isTrigger, bool skipDz) {
        double dz = a.deadzone / 10000.0, sat = a.saturation / 10000.0, m = std::fabs(n);
        if (sat <= dz) sat = dz + 0.0001;
        m = m <= dz ? 0 : m >= sat ? 1 : (m - dz) / (sat - dz);
        // The game ignores the first 8000/32767 of every analog axis on each side of the centre
        // (plus one step of its 0-255 reading): start past that, so our own small deadzone is the
        // only one and the whole stick or trigger travel is usable.
        // Gamepad pedals then drop another 64/255 of that value, (v - 64) * 255/191: triggers
        // start past that too.
        if (g_cfg.skipGameDeadzone && skipDz && m > 0) {
            if (isTrigger) m = kPedalDeadzone + m * (1.0 - kPedalDeadzone);
            m = kGameDeadzone + m * (1.0 - kGameDeadzone);
        }
        n = std::copysign(m, n);
        double lo = a.min, hi = a.max, v;
        if (!isTrigger)
            v = lo + (n + 1) / 2 * (hi - lo);
        else if (g_cfg.triggersFromCentre)
            v = (lo + hi) / 2 + n * (hi - lo) / 2;
        else
            v = lo + std::fabs(n) * (hi - lo);
        return LONG(std::lround(v));
    }
    static DWORD pov(WORD b) {
        int x = ((b & XINPUT_GAMEPAD_DPAD_RIGHT) ? 1 : 0) - ((b & XINPUT_GAMEPAD_DPAD_LEFT) ? 1 : 0);
        int y = ((b & XINPUT_GAMEPAD_DPAD_UP) ? 1 : 0) - ((b & XINPUT_GAMEPAD_DPAD_DOWN) ? 1 : 0);
        if (!x && !y) return DWORD(-1);
        static const DWORD table[3][3] = {{22500, 18000, 13500}, {27000, 0, 9000}, {31500, 0, 4500}};
        return table[y + 1][x + 1];
    }
    void rumble(WORD heavy, WORD light) {
        if (heavy == lastHeavy_ && light == lastLight_) return;
        lastHeavy_ = heavy;
        lastLight_ = light;
        if (slot_ >= XUSER_MAX_COUNT) {
            dualSenseRumble(slot_ - XUSER_MAX_COUNT, heavy, light);
            return;
        }
        if (!g_setState) return;
        XINPUT_VIBRATION v = {heavy, light};
        g_setState(slot_, &v);
    }

    LONG ref_ = 1;
    DWORD slot_;
    Format format_;
    AxisProps axes_[kAxes];
    bool acquired_ = false, paused_ = false, actuatorsOn_ = true;
    DWORD ffGain_ = 10000, autoCenter_ = DIPROPAUTOCENTER_OFF, bufferSize_ = 0;
    std::vector<Effect*> effects_;
    bool loggedEffects_[sizeof kEffects / sizeof kEffects[0]] = {};
    WORD lastHeavy_ = 0xffff, lastLight_ = 0xffff;
    ULONGLONG lastTick_ = 0;
    double lastPull_ = 0, impulse_ = 0;
};

Effect::Effect(Pad* pad, const FxInfo& info) : pad_(pad), info_(info) {
    pad_->AddRef();
    pad_->addEffect(this);
}

Effect::~Effect() {
    if (pad_) {
        pad_->removeEffect(this);
        pad_->Release();
    }
}

HRESULT Effect::SetParameters(LPCDIEFFECT p, DWORD flags) {
    if (!p || (p->dwSize != sizeof(DIEFFECT) && p->dwSize != sizeof(DIEFFECT_DX5))) return DIERR_INVALIDPARAM;
    if (flags & DIEP_DURATION) duration_ = p->dwDuration;
    if (flags & DIEP_SAMPLEPERIOD) samplePeriod_ = p->dwSamplePeriod;
    if (flags & DIEP_GAIN) gain_ = p->dwGain > 10000 ? 10000 : p->dwGain;
    if (flags & DIEP_TRIGGERBUTTON) triggerButton_ = p->dwTriggerButton;
    if (flags & DIEP_TRIGGERREPEATINTERVAL) triggerRepeat_ = p->dwTriggerRepeatInterval;
    if (flags & (DIEP_AXES | DIEP_DIRECTION)) {
        if (p->cAxes > 2) return DIERR_INVALIDPARAM;
        if (flags & DIEP_AXES) {
            axes_ = p->cAxes;
            for (DWORD i = 0; i < p->cAxes; ++i) axis_[i] = p->rgdwAxes ? p->rgdwAxes[i] : 0;
        }
        if (flags & DIEP_DIRECTION) {
            flags_ = p->dwFlags;
            for (DWORD i = 0; i < p->cAxes; ++i) direction_[i] = p->rglDirection ? p->rglDirection[i] : 0;
        }
    }
    if (flags & DIEP_ENVELOPE) {
        hasEnvelope_ = p->lpEnvelope != nullptr;
        if (hasEnvelope_) envelope_ = *p->lpEnvelope;
    }
    if (flags & DIEP_TYPESPECIFICPARAMS) {
        if (p->cbTypeSpecificParams > sizeof params_ || (p->cbTypeSpecificParams && !p->lpvTypeSpecificParams))
            return DIERR_INVALIDPARAM;
        paramsSize_ = p->cbTypeSpecificParams;
        memcpy(params_, p->lpvTypeSpecificParams, paramsSize_);
    }
    if ((flags & DIEP_STARTDELAY) && p->dwSize == sizeof(DIEFFECT)) startDelay_ = p->dwStartDelay;
    if (flags & DIEP_START) Start(1, 0);
    return DI_OK;
}

HRESULT Effect::GetParameters(LPDIEFFECT p, DWORD flags) {
    if (!p || (p->dwSize != sizeof(DIEFFECT) && p->dwSize != sizeof(DIEFFECT_DX5))) return DIERR_INVALIDPARAM;
    if (flags & DIEP_DURATION) p->dwDuration = duration_;
    if (flags & DIEP_SAMPLEPERIOD) p->dwSamplePeriod = samplePeriod_;
    if (flags & DIEP_GAIN) p->dwGain = gain_;
    if (flags & DIEP_TRIGGERBUTTON) p->dwTriggerButton = triggerButton_;
    if (flags & DIEP_TRIGGERREPEATINTERVAL) p->dwTriggerRepeatInterval = triggerRepeat_;
    if (flags & (DIEP_AXES | DIEP_DIRECTION)) {
        if (p->cAxes < axes_) {
            p->cAxes = axes_;
            return DIERR_MOREDATA;
        }
        p->cAxes = axes_;
        for (DWORD i = 0; i < axes_; ++i) {
            if ((flags & DIEP_AXES) && p->rgdwAxes) p->rgdwAxes[i] = axis_[i];
            if ((flags & DIEP_DIRECTION) && p->rglDirection) p->rglDirection[i] = direction_[i];
        }
        if (flags & DIEP_DIRECTION) p->dwFlags = flags_;
    }
    if ((flags & DIEP_ENVELOPE) && p->lpEnvelope) {
        if (hasEnvelope_)
            *p->lpEnvelope = envelope_;
        else
            p->lpEnvelope = nullptr;
    }
    if (flags & DIEP_TYPESPECIFICPARAMS) {
        if (p->cbTypeSpecificParams < paramsSize_) {
            p->cbTypeSpecificParams = paramsSize_;
            return DIERR_MOREDATA;
        }
        p->cbTypeSpecificParams = paramsSize_;
        if (p->lpvTypeSpecificParams) memcpy(p->lpvTypeSpecificParams, params_, paramsSize_);
    }
    if ((flags & DIEP_STARTDELAY) && p->dwSize == sizeof(DIEFFECT)) p->dwStartDelay = startDelay_;
    return DI_OK;
}

HRESULT Effect::Start(DWORD iterations, DWORD) {
    ULONGLONG now = GetTickCount64();
    start_ = now + startDelay_ / 1000;
    if (duration_ == INFINITE || iterations == INFINITE)
        end_ = 0;
    else
        end_ = start_ + ULONGLONG(duration_) / 1000 * (iterations ? iterations : 1) + 1;
    playing_ = true;
    if (pad_) pad_->updateRumble();
    return DI_OK;
}

int Effect::strength(ULONGLONG now) const {
    double m = 0;
    switch (info_.fx) {
    case Fx::Constant:
        if (paramsSize_ >= sizeof(DICONSTANTFORCE)) m = std::fabs(double(reinterpret_cast<const DICONSTANTFORCE*>(params_)->lMagnitude));
        break;
    case Fx::Ramp:
        if (paramsSize_ >= sizeof(DIRAMPFORCE)) {
            auto* r = reinterpret_cast<const DIRAMPFORCE*>(params_);
            double f = end_ > start_ ? double(now - start_) / double(end_ - start_) : 0;
            m = std::fabs(r->lStart + (r->lEnd - r->lStart) * f);
        }
        break;
    case Fx::Periodic:
        if (paramsSize_ >= sizeof(DIPERIODIC)) {
            auto* p = reinterpret_cast<const DIPERIODIC*>(params_);
            m = double(p->dwMagnitude) + std::fabs(double(p->lOffset));
        }
        break;
    default: break;
    }
    if (hasEnvelope_ && m > 0) {  // attack and fade ramps
        double t = double(now - start_) * 1000.0;
        if (envelope_.dwAttackTime && t < envelope_.dwAttackTime)
            m = envelope_.dwAttackLevel + (m - envelope_.dwAttackLevel) * t / envelope_.dwAttackTime;
        if (end_ && envelope_.dwFadeTime) {
            double left = double(end_ - now) * 1000.0;
            if (left < envelope_.dwFadeTime) m = envelope_.dwFadeLevel + (m - envelope_.dwFadeLevel) * left / envelope_.dwFadeTime;
        }
    }
    m = m * gain_ / 10000.0;
    return int(m > 10000 ? 10000 : m);
}

// ---- keyboard wrapper: Start on a pad also presses Esc (the game has no pad button for pause) ----

class Keyboard : public IDirectInputDevice8A {
public:
    explicit Keyboard(IDirectInputDevice8A* real) : real_(real) {}
    ~Keyboard() { real_->Release(); }

    STDMETHODIMP QueryInterface(REFIID iid, void** out) override {
        if (IsEqualIID(iid, IID_IUnknown) || IsEqualIID(iid, IID_IDirectInputDevice8A)) {
            AddRef();
            *out = this;
            return S_OK;
        }
        return real_->QueryInterface(iid, out);
    }
    STDMETHODIMP_(ULONG) AddRef() override { return ULONG(InterlockedIncrement(&ref_)); }
    STDMETHODIMP_(ULONG) Release() override {
        LONG r = InterlockedDecrement(&ref_);
        if (r == 0) delete this;
        return ULONG(r);
    }
    STDMETHODIMP GetDeviceState(DWORD size, LPVOID data) override {
        HRESULT hr = real_->GetDeviceState(size, data);
        if (SUCCEEDED(hr) && size >= 256 && data) {
            BYTE* keys = static_cast<BYTE*>(data);
            // Alt+F4: in exclusive mode DirectInput keeps the keys from Windows
            bool altF4 = (keys[DIK_F4] & 0x80) && ((keys[DIK_LMENU] | keys[DIK_RMENU]) & 0x80);
            if (altF4 && !altF4Down_) requestQuit();
            altF4Down_ = altF4;
            overlayInput(keys);
            // Start = Esc, except with Back held (Back + Start opens the in-game menu)
            if (g_cfg.xinput && g_cfg.startPauses && g_getState && !overlayOpen())
                for (DWORD i = 0; i < kPadSlots; ++i) {
                    XINPUT_GAMEPAD pad;
                    if (!g_slotShown[i] || !padRead(i, pad)) continue;
                    WORD b = overlayPadButtons(i, pad.wButtons);
                    if ((b & XINPUT_GAMEPAD_START) && !(b & XINPUT_GAMEPAD_BACK)) keys[DIK_ESCAPE] = 0x80;
                }
            // HUD key: flips the game's HUD switch on each press
            if (g_cfg.hudKey > 0 && g_cfg.hudKey < 256 && g_cfg.hudFlag) {
                bool down = (keys[g_cfg.hudKey] & 0x80) != 0;
                if (down && !hudKeyDown_) {
                    auto* flag = reinterpret_cast<volatile DWORD*>(g_cfg.hudFlag);
                    *flag = *flag ? 0 : 1;
                }
                hudKeyDown_ = down;
            }
        }
        return hr;
    }
    // everything else goes to the real keyboard
    STDMETHODIMP GetCapabilities(LPDIDEVCAPS a) override { return real_->GetCapabilities(a); }
    STDMETHODIMP EnumObjects(LPDIENUMDEVICEOBJECTSCALLBACKA a, LPVOID b, DWORD c) override { return real_->EnumObjects(a, b, c); }
    STDMETHODIMP GetProperty(REFGUID a, LPDIPROPHEADER b) override { return real_->GetProperty(a, b); }
    STDMETHODIMP SetProperty(REFGUID a, LPCDIPROPHEADER b) override { return real_->SetProperty(a, b); }
    STDMETHODIMP Acquire() override { return real_->Acquire(); }
    STDMETHODIMP Unacquire() override { return real_->Unacquire(); }
    STDMETHODIMP GetDeviceData(DWORD a, LPDIDEVICEOBJECTDATA b, LPDWORD c, DWORD d) override {
        HRESULT hr = real_->GetDeviceData(a, b, c, d);
        if (SUCCEEDED(hr) && c && overlayOpen()) *c = 0;  // typed keys go to the menu only
        return hr;
    }
    STDMETHODIMP SetDataFormat(LPCDIDATAFORMAT a) override { return real_->SetDataFormat(a); }
    STDMETHODIMP SetEventNotification(HANDLE a) override { return real_->SetEventNotification(a); }
    STDMETHODIMP SetCooperativeLevel(HWND a, DWORD b) override { return real_->SetCooperativeLevel(a, b); }
    STDMETHODIMP GetObjectInfo(LPDIDEVICEOBJECTINSTANCEA a, DWORD b, DWORD c) override { return real_->GetObjectInfo(a, b, c); }
    STDMETHODIMP GetDeviceInfo(LPDIDEVICEINSTANCEA a) override { return real_->GetDeviceInfo(a); }
    STDMETHODIMP RunControlPanel(HWND a, DWORD b) override { return real_->RunControlPanel(a, b); }
    STDMETHODIMP Initialize(HINSTANCE a, DWORD b, REFGUID c) override { return real_->Initialize(a, b, c); }
    STDMETHODIMP CreateEffect(REFGUID a, LPCDIEFFECT b, LPDIRECTINPUTEFFECT* c, LPUNKNOWN d) override { return real_->CreateEffect(a, b, c, d); }
    STDMETHODIMP EnumEffects(LPDIENUMEFFECTSCALLBACKA a, LPVOID b, DWORD c) override { return real_->EnumEffects(a, b, c); }
    STDMETHODIMP GetEffectInfo(LPDIEFFECTINFOA a, REFGUID b) override { return real_->GetEffectInfo(a, b); }
    STDMETHODIMP GetForceFeedbackState(LPDWORD a) override { return real_->GetForceFeedbackState(a); }
    STDMETHODIMP SendForceFeedbackCommand(DWORD a) override { return real_->SendForceFeedbackCommand(a); }
    STDMETHODIMP EnumCreatedEffectObjects(LPDIENUMCREATEDEFFECTOBJECTSCALLBACK a, LPVOID b, DWORD c) override { return real_->EnumCreatedEffectObjects(a, b, c); }
    STDMETHODIMP Escape(LPDIEFFESCAPE a) override { return real_->Escape(a); }
    STDMETHODIMP Poll() override { return real_->Poll(); }
    STDMETHODIMP SendDeviceData(DWORD a, LPCDIDEVICEOBJECTDATA b, LPDWORD c, DWORD d) override { return real_->SendDeviceData(a, b, c, d); }
    STDMETHODIMP EnumEffectsInFile(LPCSTR a, LPDIENUMEFFECTSINFILECALLBACK b, LPVOID c, DWORD d) override { return real_->EnumEffectsInFile(a, b, c, d); }
    STDMETHODIMP WriteEffectToFile(LPCSTR a, DWORD b, LPDIFILEEFFECT c, DWORD d) override { return real_->WriteEffectToFile(a, b, c, d); }
    STDMETHODIMP BuildActionMap(LPDIACTIONFORMATA a, LPCSTR b, DWORD c) override { return real_->BuildActionMap(a, b, c); }
    STDMETHODIMP SetActionMap(LPDIACTIONFORMATA a, LPCSTR b, DWORD c) override { return real_->SetActionMap(a, b, c); }
    STDMETHODIMP GetImageInfo(LPDIDEVICEIMAGEINFOHEADERA a) override { return real_->GetImageInfo(a); }

private:
    LONG ref_ = 1;
    IDirectInputDevice8A* real_;
    bool hudKeyDown_ = false, altF4Down_ = false;
};

// ---- IDirectInput8A wrapper ----

bool classMatches(DWORD filter) {
    if (filter == DI8DEVCLASS_ALL || filter == DI8DEVCLASS_GAMECTRL) return true;
    return filter == DI8DEVTYPE_GAMEPAD;
}

class DirectInput : public IDirectInput8A {
public:
    explicit DirectInput(IDirectInput8A* real) : real_(real) {}
    ~DirectInput() { real_->Release(); }

    STDMETHODIMP QueryInterface(REFIID iid, void** out) override {
        if (IsEqualIID(iid, IID_IUnknown) || IsEqualIID(iid, IID_IDirectInput8A)) {
            AddRef();
            *out = this;
            return S_OK;
        }
        return real_->QueryInterface(iid, out);
    }
    STDMETHODIMP_(ULONG) AddRef() override { return ULONG(InterlockedIncrement(&ref_)); }
    STDMETHODIMP_(ULONG) Release() override {
        LONG r = InterlockedDecrement(&ref_);
        if (r == 0) delete this;
        return ULONG(r);
    }

    STDMETHODIMP CreateDevice(REFGUID g, LPDIRECTINPUTDEVICE8A* out, LPUNKNOWN outer) override {
        if (!out) return DIERR_INVALIDPARAM;
        int slot = slotOf(g);
        if (slot >= 0) {
            *out = new Pad(DWORD(slot));
            if (slot < int(XUSER_MAX_COUNT)) logLine("Xbox controller %d ready (separate triggers%s)", slot + 1, g_cfg.vibration > 0 ? ", vibration" : "");
            return DI_OK;
        }
        HRESULT hr = real_->CreateDevice(g, out, outer);
        bool wantKeys = (g_cfg.xinput && g_cfg.startPauses) || (g_cfg.hudKey && g_cfg.hudFlag) || g_cfg.keyboardHooks;
        if (SUCCEEDED(hr) && *out && wantKeys && IsEqualGUID(g, GUID_SysKeyboard)) *out = new Keyboard(*out);
        return hr;
    }

    STDMETHODIMP EnumDevices(DWORD type, LPDIENUMDEVICESCALLBACKA cb, LPVOID ref, DWORD flags) override {
        if (!cb) return DIERR_INVALIDPARAM;
        if (!g_cfg.xinput) return real_->EnumDevices(type, cb, ref, flags);
        if (classMatches(type) && !(flags & DIEDFL_INCLUDEHIDDEN) &&
            (!(flags & DIEDFL_FORCEFEEDBACK) || g_cfg.vibration > 0)) {
            for (DWORD i = 0; i < kPadSlots; ++i) {
                if (!padConnected(i)) continue;
                if (!g_slotShown[i] && i < XUSER_MAX_COUNT) logLine("found Xbox controller %u", i + 1);
                g_slotShown[i] = true;
                DIDEVICEINSTANCEA di = {};
                di.dwSize = sizeof di;
                Pad::deviceInstance(i, &di);
                if (cb(&di, ref) == DIENUM_STOP) return DI_OK;
            }
        }
        Filter f{this, cb, ref};
        return real_->EnumDevices(type, &DirectInput::filter, &f, flags);
    }

    STDMETHODIMP GetDeviceStatus(REFGUID g) override {
        int slot = slotOf(g);
        if (slot >= 0) return padConnected(DWORD(slot)) ? DI_OK : DI_NOTATTACHED;
        return real_->GetDeviceStatus(g);
    }
    STDMETHODIMP RunControlPanel(HWND a, DWORD b) override { return real_->RunControlPanel(a, b); }
    STDMETHODIMP Initialize(HINSTANCE a, DWORD b) override { return real_->Initialize(a, b); }
    STDMETHODIMP FindDevice(REFGUID a, LPCSTR b, LPGUID c) override { return real_->FindDevice(a, b, c); }
    STDMETHODIMP EnumDevicesBySemantics(LPCSTR a, LPDIACTIONFORMATA b, LPDIENUMDEVICESBYSEMANTICSCBA c, LPVOID d, DWORD e) override {
        return real_->EnumDevicesBySemantics(a, b, c, d, e);
    }
    STDMETHODIMP ConfigureDevices(LPDICONFIGUREDEVICESCALLBACK a, LPDICONFIGUREDEVICESPARAMSA b, DWORD c, LPVOID d) override {
        return real_->ConfigureDevices(a, b, c, d);
    }

private:
    struct Filter {
        DirectInput* self;
        LPDIENUMDEVICESCALLBACKA cb;
        LPVOID ref;
    };

    // Windows' DirectInput view of an XInput controller has "IG_" in its device path.
    bool isXInput(REFGUID instance) {
        IDirectInputDevice8A* dev = nullptr;
        if (FAILED(real_->CreateDevice(instance, &dev, nullptr)) || !dev) return false;
        DIPROPGUIDANDPATH p = {};
        p.diph.dwSize = sizeof p;
        p.diph.dwHeaderSize = sizeof p.diph;
        p.diph.dwHow = DIPH_DEVICE;
        bool x = SUCCEEDED(dev->GetProperty(DIPROP_GUIDANDPATH, &p.diph)) && (wcsstr(p.wszPath, L"IG_") || wcsstr(p.wszPath, L"ig_"));
        dev->Release();
        return x;
    }

    static BOOL CALLBACK filter(LPCDIDEVICEINSTANCEA di, LPVOID ref) {
        auto* f = static_cast<Filter*>(ref);
        if (dualSenseOwnsProduct(di->guidProduct.Data1)) return DIENUM_CONTINUE;
        if (GET_DIDEVICE_TYPE(di->dwDevType) >= DI8DEVTYPE_JOYSTICK && f->self->isXInput(di->guidInstance)) {
            f->self->logHidden(di->tszProductName);
            return DIENUM_CONTINUE;
        }
        return f->cb(di, f->ref);
    }
    void logHidden(const char* name) {
        if (loggedHidden_) return;
        loggedHidden_ = true;
        logLine("hid the DirectInput view of \"%s\" (shared trigger axis)", name);
    }

    LONG ref_ = 1;
    IDirectInput8A* real_;
    bool loggedHidden_ = false;
};

}  // namespace

void setupInput(const InputConfig& cfg, const std::wstring& logPath) {
    g_cfg = cfg;
    g_logPath = logPath;
    g_ready = cfg.xinput || (cfg.hudKey && cfg.hudFlag) || cfg.keyboardHooks;  // XInput is loaded later: no LoadLibrary under the loader lock
    if (cfg.xinput) {
        int n = 0;
        for (uint8_t b : cfg.raceStates)
            for (; b; b &= b - 1) ++n;
        if (cfg.stateMachine)
            logLine("menus need half the stick travel (%d race states found)", n);
        else
            logLine("race states not found: menus read the sticks as in a race");
    }
}

void wrapDirectInput(REFIID iid, void** object) {
    if (!g_ready || !object || !*object || !IsEqualIID(iid, IID_IDirectInput8A)) return;
    if (g_cfg.xinput && !loadXInput()) {
        g_cfg.xinput = false;
        logLine("XInput not available, Xbox controllers left as they are");
        if (!(g_cfg.hudKey && g_cfg.hudFlag) && !g_cfg.keyboardHooks) return;
    }
    if (g_cfg.xinput) dualSenseStart(&logLine);
    *object = static_cast<IDirectInput8A*>(new DirectInput(static_cast<IDirectInput8A*>(*object)));
}

InputConfig& liveInput() { return g_cfg; }
bool gameInRace() { return inRace(); }

bool readPad(DWORD slot, WORD& buttons, SHORT& lx, SHORT& ly) {
    if (slot >= XUSER_MAX_COUNT) {
        XINPUT_GAMEPAD pad;
        if (!padRead(slot, pad)) return false;
        buttons = pad.wButtons;
        lx = pad.sThumbLX;
        ly = pad.sThumbLY;
        return true;
    }
    // asking XInput about an empty slot is slow: those are checked again once a second
    static ULONGLONG retry[XUSER_MAX_COUNT] = {};
    if (!loadXInput()) return false;
    ULONGLONG now = GetTickCount64();
    if (now < retry[slot]) return false;
    XINPUT_STATE s;
    if (g_getState(slot, &s) != ERROR_SUCCESS) {
        retry[slot] = now + 1000;
        return false;
    }
    buttons = s.Gamepad.wButtons;
    lx = s.Gamepad.sThumbLX;
    ly = s.Gamepad.sThumbLY;
    return true;
}

}  // namespace rw
