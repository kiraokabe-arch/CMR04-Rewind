// RewindTest: runs the CMR04 Rewind engine on an executable file instead of the running game.
//
//   RewindTest <cmr4.exe> [--ini FILE | --vanilla] [--size WxH] [--sigs] [--live] [--dump PREFIX]
//
//   --sigs     list every signature: address found, reference address, status
//   --live     as with the in-game menu: record the live sites, list them and apply the options again
//   --dump     write the patched image and the allocated blocks (PREFIX.img, PREFIX.map)
// Without --ini the recommended defaults are used; without --size the INI resolution or 3440x1440.
#include <windows.h>

#include <cstdio>
#include <cwchar>
#include <string>

#include "../core/config.h"
#include "../core/engine/memory.h"
#include "../core/engine/symbols.h"
#include "../core/live.h"
#include "../core/log.h"
#include "../core/rewind.h"

int wmain(int argc, wchar_t** argv) {
    if (argc < 2) {
        fwprintf(stderr, L"usage: RewindTest <cmr4.exe> [--ini FILE | --vanilla] [--size WxH] [--sigs] [--live] [--dump PREFIX]\n");
        return 2;
    }
    std::wstring exe = argv[1], ini, dump;
    bool vanilla = false, sigs = false, live = false;
    int w = 0, h = 0;
    for (int i = 2; i < argc; ++i) {
        std::wstring a = argv[i];
        if (a == L"--ini" && i + 1 < argc) ini = argv[++i];
        else if (a == L"--vanilla") vanilla = true;
        else if (a == L"--sigs") sigs = true;
        else if (a == L"--live") live = true;
        else if (a == L"--dump" && i + 1 < argc) dump = argv[++i];
        else if (a == L"--size" && i + 1 < argc) swscanf_s(argv[++i], L"%dx%d", &w, &h);
        else {
            fwprintf(stderr, L"unknown option %s\n", a.c_str());
            return 2;
        }
    }
    rw::FileImage img;
    std::string err;
    if (!img.load(exe, err)) {
        fprintf(stderr, "cannot load: %s\n", err.c_str());
        return 1;
    }
    int failures = 0;
    if (sigs) {
        rw::Symbols syms(img);
        for (size_t i = 0; i < rw::kSignatureCount; ++i) {
            const rw::SigDef& d = rw::kSignatures[i];
            rw::Resolved r = syms.resolve(d);
            const char* status = !r.va ? "FAIL" : r.va == d.ref ? "ok" : "moved";
            if (!r.va) ++failures;
            printf("%-28s %-5s %08x ref %08x %s\n", d.name, status, r.va, d.ref, r.error.c_str());
        }
        printf("%u signatures, %d failed\n\n", unsigned(rw::kSignatureCount), failures);
    }
    rw::Config cfg = vanilla ? rw::Config::vanilla() : ini.empty() ? rw::Config() : rw::Config::load(ini);
    if (!w) {
        w = cfg.width ? cfg.width : 3440;
        h = cfg.height ? cfg.height : 1440;
    }
    rw::Log log;
    log.toStdout();
    log.line("CMR04 Rewind %s test run, screen %dx%d", rw::kVersion, w, h);
    rw::LiveSites sites;
    sites.screenW = w;
    sites.screenH = h;
    rw::RunResult r = rw::run(img, cfg, log, w, h, live ? &sites : nullptr);
    log.line("Done: %d features applied, %d not applied.", r.applied, r.skipped);
    if (live) {
        log.line("Live sites: fov %08x/%08x/%08x, split zoom %08x/%08x, chase %08x, hud %08x %08x %08x %08x",
                 sites.fovChase, sites.fovBumper, sites.fovCockpit, sites.splitZoom, sites.threeZoom, sites.chaseTable,
                 sites.hud[0].va, sites.hud[1].va, sites.hud[2].va, sites.hud[3].va);
        log.line("            grass %08x, objects %08x, detail %08x (%08x), quick race %08x, unlock %08x %08x %08x",
                 sites.grassRadius, sites.objectsK, sites.detailMul, sites.detailOriginal, sites.quickRaceMode,
                 sites.unlock[0].va, sites.unlock[1].va, sites.unlock[2].va);
        rw::applyLive(img, sites, cfg);
    }
    if (!dump.empty() && !img.dump(dump + L".img", dump + L".map")) {
        fprintf(stderr, "cannot write dump\n");
        return 1;
    }
    return (failures || !r.compatible) ? 1 : 0;
}
