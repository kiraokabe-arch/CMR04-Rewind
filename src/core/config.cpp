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
    c.fovAspect = parseAspect(readString(ini, L"Camera", L"FieldOfView"), c.fovAspect);
    c.widescreenHud = readBool(ini, L"Camera", L"WidescreenHud", c.widescreenHud);
    c.narrowText = readBool(ini, L"Camera", L"NarrowText", c.narrowText);
    c.grass = readFloat(ini, L"Distance", L"Grass", c.grass, 60.0f, 240.0f);
    c.objects = readFloat(ini, L"Distance", L"Objects", c.objects, 1.0f, 2.0f);
    c.detail = readFloat(ini, L"Distance", L"Detail", c.detail, 1.0f, 1.5f);
    c.splitVertical = readBool(ini, L"SplitScreen", L"Vertical", c.splitVertical);
    c.splitThree = readBool(ini, L"SplitScreen", L"ThreeColumns", c.splitThree);
    c.arrowsTopRight = readBool(ini, L"SplitScreen", L"ArrowsTopRight", c.arrowsTopRight);
    c.unlockAll = readBool(ini, L"Gameplay", L"UnlockAll", c.unlockAll);
    c.quickRaceClass = parseClass(readString(ini, L"Gameplay", L"QuickRaceClass"), c.quickRaceClass);
    c.fixFinishBox = readBool(ini, L"Fixes", L"FinishBoxPerPlayer", c.fixFinishBox);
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
    c.quickRaceClass = kQrOriginal;
    c.fixFinishBox = false;
    return c;
}

std::string Config::summary() const {
    char b[512];
    snprintf(b, sizeof b,
             "resolution %s%dx%d, fov aspect %.4g, widescreen HUD %d, narrow text %d, grass %.0f m, objects x%.2f, detail x%.2f, "
             "split vertical %d, three columns %d, arrows top-right %d, unlock all %d, quick race class %d, "
             "finish box fix %d",
             width ? "" : "(game) ", width, height, fovAspect, widescreenHud, narrowText, grass, objects, detail, splitVertical,
             splitThree, arrowsTopRight, unlockAll, quickRaceClass, fixFinishBox);
    return b;
}

}  // namespace rw
