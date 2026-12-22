// The triggers as pedals, on the controllers Rewind shows to the game. The game reads the pedals of a
// gamepad either from buttons or from axes, a choice made on another page, and starts from buttons:
// its page of the controls then turns down every axis, triggers included, with no more than a sound.
// Here a trigger pressed for the accelerator or the brake makes that choice by itself, and a
// controller never set up starts with the right trigger as accelerator and the left one as brake.
#include <cstring>

#include "features.h"
#include "../engine/patch.h"

namespace rw {

namespace {

// Actions of the game's saved controls: the pedals on buttons and on axes.
enum { kGasButton = 12, kBrakeButton = 13, kGasAxis = 22, kBrakeAxis = 23 };
constexpr uint8_t kPedalsOnButtons = 2;  // flag in the second byte of the saved controls
// Kinds of axis in the game's record of a device.
enum { kAxisZ = 3, kAxisRz = 6 };  // left trigger, right trigger

using Record = uint8_t*(__stdcall*)(int player, int device);
using Device = const uint8_t*(__stdcall*)(int device);
using Assign = int(__stdcall*)(int player, int action, int element);
using Defaults = void(__stdcall*)(int player, int device);
Record g_record = nullptr;
Device g_device = nullptr;
Assign g_assign = nullptr;
Defaults g_defaults = nullptr;
const int* g_deviceOf = nullptr;

// The triggers of one of Rewind's own controllers; false for any other device.
bool triggers(int device, int& left, int& right) {
    const uint8_t* d = device >= 0 ? g_device(device) : nullptr;
    if (!d) return false;
    const char* name = reinterpret_cast<const char*>(d + 0x4048);
    if (std::strncmp(name, "DualSense ", 10) != 0 && std::strncmp(name, "Xbox Controller ", 16) != 0) return false;
    uint32_t n;
    std::memcpy(&n, d + 0x4034, 4);
    left = right = -1;
    for (uint32_t i = 0; i < n && i < 32; ++i) {
        uint32_t kind;
        std::memcpy(&kind, d + 0x48 + i * 0x40, 4);
        if (kind == kAxisZ) left = int(i);
        if (kind == kAxisRz) right = int(i);
    }
    return left >= 0 && right >= 0;
}

void set(uint8_t* record, int action, int element) { std::memcpy(record + 4 + action * 4, &element, 4); }

int __stdcall assign(int player, int action, int element) {
    int left, right;
    const int device = g_deviceOf[player];
    if ((action == kGasButton || action == kBrakeButton) && triggers(device, left, right) && (element == left || element == right)) {
        uint8_t* r = g_record(player, device);
        r[1] &= uint8_t(~kPedalsOnButtons);
        // the other pedal goes to the other trigger, until told otherwise
        set(r, action == kGasButton ? kBrakeAxis : kGasAxis, element == left ? right : left);
        action += kGasAxis - kGasButton;
    }
    return g_assign(player, action, element);
}

void __stdcall defaults(int player, int device) {
    g_defaults(player, device);
    int left, right;
    if (!triggers(device, left, right)) return;
    uint8_t* r = g_record(player, device);
    r[1] &= uint8_t(~kPedalsOnButtons);
    set(r, kGasAxis, right);
    set(r, kBrakeAxis, left);
}

}  // namespace

bool featureTriggerPedals(Context& ctx) {
    if (!ctx.cfg.input.xinput) {
        ctx.log.line("  %-22s off", "TriggerPedals");
        return false;
    }
    Tx tx(ctx, "TriggerPedals");
    const uint32_t press = tx.sym("site_ctl_assign"), start = tx.sym("site_ctl_default"), record = tx.sym("fn_ctl_record"),
                   device = tx.sym("fn_input_device"), of = tx.sym("g_ctl_device");
    if (tx.failed() || !tx.expect(press, "e8") || !tx.expect(start, "e8")) return tx.commit();
    g_record = reinterpret_cast<Record>(uintptr_t(record));
    g_device = reinterpret_cast<Device>(uintptr_t(device));
    g_deviceOf = reinterpret_cast<const int*>(uintptr_t(of));
    g_assign = reinterpret_cast<Assign>(uintptr_t(branchTarget(ctx.mem, press)));
    g_defaults = reinterpret_cast<Defaults>(uintptr_t(branchTarget(ctx.mem, start)));
    tx.hook(press, 5, 0xe8, uint32_t(uintptr_t(&assign)));
    tx.hook(start, 5, 0xe8, uint32_t(uintptr_t(&defaults)));
    return tx.commit();
}

}  // namespace rw
