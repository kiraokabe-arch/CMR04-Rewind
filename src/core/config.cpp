#include "config.h"

#include <windows.h>

#include <cstdio>
#include <cstdlib>
#include <cwchar>

namespace rw {

namespace {

std::wstring readString(const std::wstring& ini, const wchar_t* sec, const wchar_t* key) {
    wchar_t buf[128] = {};
    GetPrivateProfileStringW(sec, key, L"", buf, 128, ini.c_str());
    std::wstring s(buf);
    size_t c = s.find(L';');  // allow trailing comments
    if (c != std::wstring::npos) s.erase(c);
    while (!s.empty() && (s.back() == L' ' || s.back() == L'\t')) s.pop_back();
    return s;
}

bool readBool(const std::wstring& ini, const wchar_t* sec, const wchar_t* key, bool def) {
    std::wstring s = readString(ini, sec, key);
    if (s.empty()) return def;
    return !(s == L"0" || _wcsicmp(s.c_str(), L"false") == 0 || _wcsicmp(s.c_str(), L"off") == 0 ||
             _wcsicmp(s.c_str(), L"no") == 0);
}

float readFloat(const std::wstring& ini, const wchar_t* sec, const wchar_t* key, float def, float lo, float hi) {
    std::wstring s = readString(ini, sec, key);
    if (s.empty()) return def;
    for (wchar_t& c : s)
        if (c == L',') c = L'.';  // Italian decimal comma
    wchar_t* end = nullptr;
    float v = wcstof(s.c_str(), &end);
    if (end == s.c_str()) return def;
    return v < lo ? lo : v > hi ? hi : v;
}

// "original", "16:9", "16:10", "4:3", "21:9" or a number such as 1.6
float parseAspect(const std::wstring& s, float def) {
    if (s.empty()) return def;
    if (_wcsicmp(s.c_str(), L"original") == 0) return 0.0f;
    size_t c = s.find(L':');
    if (c != std::wstring::npos) {
        float a = wcstof(s.substr(0, c).c_str(), nullptr), b = wcstof(s.substr(c + 1).c_str(), nullptr);
        return (a > 0 && b > 0) ? a / b : def;
    }
    std::wstring t = s;
    for (wchar_t& ch : t)
        if (ch == L',') ch = L'.';
    float v = wcstof(t.c_str(), nullptr);
    return v >= 1.0f && v <= 4.0f ? v : def;
}

// "F1".."F12" or "none"/"0"
int parseKey(const std::wstring& s, int def) {
    if (s.empty()) return def;
    if (_wcsicmp(s.c_str(), L"none") == 0 || s == L"0") return 0;
    if ((s[0] == L'F' || s[0] == L'f') && s.size() <= 3) {
        int n = _wtoi(s.c_str() + 1);
        if (n >= 1 && n <= 10) return 0x3a + n;  // DIK_F1 = 0x3B
        if (n == 11) return 0x57;
        if (n == 12) return 0x58;
    }
    return def;
}

// position of s in names, or def
template <size_t N>
int parseName(const std::wstring& s, const wchar_t* const (&names)[N], int def) {
    for (size_t i = 0; i < N; ++i)
        if (_wcsicmp(s.c_str(), names[i]) == 0) return int(i);
    return def;
}

int parseClass(const std::wstring& s, int def) {
    struct { const wchar_t* name; int v; } names[] = {
        {L"original", kQrOriginal}, {L"random", kQrRandom}, {L"4wd", kQr4wd},
        {L"2wd", kQr2wd}, {L"groupb", kQrGroupB}, {L"bonus", kQrBonus}};
    for (auto& n : names)
        if (_wcsicmp(s.c_str(), n.name) == 0) return n.v;
    return def;
}

}  // namespace

Config Config::load(const std::wstring& ini) {
    Config c;
    c.width = GetPrivateProfileIntW(L"Display", L"Width", 0, ini.c_str());
    c.height = GetPrivateProfileIntW(L"Display", L"Height", 0, ini.c_str());
    if (c.width < 320 || c.height < 200 || c.width > 16384 || c.height > 16384) c.width = c.height = 0;
    {
        std::wstring w = readString(ini, L"Display", L"Window");
        if (_wcsicmp(w.c_str(), L"borderless") == 0) c.window = WindowMode::Borderless;
        if (_wcsicmp(w.c_str(), L"windowed") == 0) c.window = WindowMode::Windowed;
    }
    c.fovAspect = parseAspect(readString(ini, L"Camera", L"FieldOfView"), c.fovAspect);
    c.widescreenHud = readBool(ini, L"Camera", L"WidescreenHud", c.widescreenHud);
    c.narrowText = readBool(ini, L"Camera", L"NarrowText", c.narrowText);
    c.chaseDistance = readFloat(ini, L"Camera", L"ChaseDistance", c.chaseDistance, 0.6f, 2.0f);
    c.chaseHeight = readFloat(ini, L"Camera", L"ChaseHeight", c.chaseHeight, 0.5f, 2.5f);
    c.fovChase = readFloat(ini, L"Camera", L"FovChase", c.fovChase, -20.0f, 30.0f);
    c.fovCockpit = readFloat(ini, L"Camera", L"FovCockpit", c.fovCockpit, -20.0f, 30.0f);
    c.fovBumper = readFloat(ini, L"Camera", L"FovBumper", c.fovBumper, -20.0f, 30.0f);
    c.hudSpeedo = readBool(ini, L"HUD", L"Speedometer", c.hudSpeedo);
    c.hudTime = readBool(ini, L"HUD", L"TimeBox", c.hudTime);
    c.hudBar = readBool(ini, L"HUD", L"ProgressBar", c.hudBar);
    c.hudNotes = readBool(ini, L"HUD", L"PaceNotes", c.hudNotes);
    c.input.hudKey = parseKey(readString(ini, L"HUD", L"HideKey"), c.input.hudKey);
    c.grass = readFloat(ini, L"Distance", L"Grass", c.grass, 60.0f, 240.0f);
    c.objects = readFloat(ini, L"Distance", L"Objects", c.objects, 1.0f, 2.0f);
    c.detail = readFloat(ini, L"Distance", L"Detail", c.detail, 1.0f, 1.5f);
    c.splitVertical = readBool(ini, L"SplitScreen", L"Vertical", c.splitVertical);
    c.splitThree = readBool(ini, L"SplitScreen", L"ThreeColumns", c.splitThree);
    c.arrowsTopRight = readBool(ini, L"SplitScreen", L"ArrowsTopRight", c.arrowsTopRight);
    c.unlockAll = readBool(ini, L"Gameplay", L"UnlockAll", c.unlockAll);
    c.skipIntros = readBool(ini, L"Gameplay", L"SkipIntros", c.skipIntros);
    c.quickRaceClass = parseClass(readString(ini, L"Gameplay", L"QuickRaceClass"), c.quickRaceClass);
    c.fixFinishBox = readBool(ini, L"Fixes", L"FinishBoxPerPlayer", c.fixFinishBox);
    c.altF4 = readBool(ini, L"Gameplay", L"AltF4", c.altF4);
    c.hdTextures = readBool(ini, L"Graphics", L"HdTextures", c.hdTextures);
    c.overlay = readBool(ini, L"Overlay", L"Enabled", c.overlay);
    c.overlayKey = parseKey(readString(ini, L"Overlay", L"Key"), c.overlayKey);
    if (!c.overlayKey) c.overlay = false;
    c.monitor = parseName(readString(ini, L"Performance", L"Monitor"), {L"off", L"compact", L"full"}, c.monitor);
    c.monitorKey = parseKey(readString(ini, L"Performance", L"Key"), c.monitorKey);
    c.monitorPosition = parseName(readString(ini, L"Performance", L"Position"), {L"auto", L"topleft", L"topright", L"bottomleft", L"bottomright"}, c.monitorPosition);
    InputConfig& in = c.input;
    in.xinput = readBool(ini, L"Controller", L"XInput", in.xinput);
    in.deadzone = int(readFloat(ini, L"Controller", L"Deadzone", float(in.deadzone), 0.0f, 40.0f) + 0.5f);
    in.steeringCurve = readFloat(ini, L"Controller", L"SteeringCurve", in.steeringCurve, 1.0f, 3.0f);
    in.triggerDeadzone = int(readFloat(ini, L"Controller", L"TriggerDeadzone", float(in.triggerDeadzone), 0.0f, 30.0f) + 0.5f);
    {
        std::wstring r = readString(ini, L"Controller", L"TriggerRange");
        if (_wcsicmp(r.c_str(), L"full") == 0) in.triggersFromCentre = false;
        if (_wcsicmp(r.c_str(), L"half") == 0) in.triggersFromCentre = true;
    }
    in.skipGameDeadzone = readBool(ini, L"Controller", L"SkipGameDeadzone", in.skipGameDeadzone);
    in.vibration = int(readFloat(ini, L"Controller", L"Vibration", float(in.vibration), 0.0f, 100.0f) + 0.5f);
    in.startPauses = readBool(ini, L"Controller", L"StartPauses", in.startPauses);
    c.online.enabled = readBool(ini, L"Online", L"Enabled", c.online.enabled);
    c.online.community = readBool(ini, L"Online", L"Community", c.online.community);
    {
        std::wstring s = readString(ini, L"Online", L"Service");
        if (!s.empty()) c.online.service = s;
    }
    c.log = readBool(ini, L"Debug", L"Log", c.log);
    return c;
}

Config Config::vanilla() {
    Config c;
    c.fovAspect = 0.0f;
    c.widescreenHud = false;
    c.narrowText = false;
    c.grass = 60.0f;
    c.objects = 1.0f;
    c.detail = 1.0f;
    c.splitVertical = c.splitThree = c.arrowsTopRight = false;
    c.unlockAll = false;
    c.skipIntros = false;
    c.quickRaceClass = kQrOriginal;
    c.fixFinishBox = false;
    c.input.xinput = false;
    c.input.startPauses = false;
    c.input.hudKey = 0;
    c.altF4 = false;
    c.hdTextures = false;
    c.overlay = false;
    c.online.enabled = false;
    c.monitorKey = 0;
    return c;
}

std::string Config::summary() const {
    char b[768];
    snprintf(b, sizeof b,
             "resolution %s%dx%d %s, skip intros %d, fov aspect %.4g, widescreen HUD %d, narrow text %d, grass %.0f m, objects x%.2f, detail x%.2f, "
             "split vertical %d, three columns %d, arrows top-right %d, unlock all %d, quick race class %d, "
             "finish box fix %d, alt+f4 %d, in-game menu %d, monitor %d, xinput %d (deadzone %d%%, curve %.2f, triggers %s, vibration %d%%, start pauses %d)",
             width ? "" : "(game) ", width, height,
             window == WindowMode::Borderless ? "borderless" : window == WindowMode::Windowed ? "windowed" : "fullscreen", skipIntros, fovAspect, widescreenHud, narrowText, grass, objects, detail, splitVertical,
             splitThree, arrowsTopRight, unlockAll, quickRaceClass, fixFinishBox, altF4, overlay, monitor, input.xinput, input.deadzone,
             double(input.steeringCurve), input.triggersFromCentre ? "half" : "full", input.vibration, input.startPauses);
    return b;
}

}  // namespace rw
