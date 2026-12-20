#pragma once
#include <cstdint>
#include <string>

namespace rw {

// What the performance monitor shows besides the frame times. Negative: not known on this PC.
struct Readings {
    float cpu = -1, cpuTop = -1;                 // %, all the processors together and the busiest one
    float gpu = -1, gpuTemp = -1;                // % of the 3D engine, degrees C
    double vramUsed = -1, vramTotal = -1;        // bytes, whole graphics card
    double ramUsed = -1, ramTotal = -1;          // bytes
};

// Reads the same sources as the Task Manager: no driver library, any graphics card. Every call
// takes some tenths of a millisecond, so it belongs on a thread of its own.
class Sensors {
public:
    ~Sensors();
    // vendor, device: PCI identifiers of the card Direct3D uses (0 = the one that drives the screen)
    void open(uint32_t vendor, uint32_t device);
    const Readings& sample();
    std::wstring cardName() const;

private:
    void sampleCpu();
    void sampleGpu();
    Readings r_;
    uint32_t adapter_ = 0, nodes_ = 0, segments_ = 0;
    uint32_t luidLow_ = 0;
    int32_t luidHigh_ = 0;
    bool node3d_[32] = {};
    uint64_t nodeTime_[32] = {}, gpuAt_ = 0;
    uint64_t idle_[64] = {}, total_[64] = {};
    bool cpuPrimed_ = false;
};

// "NVIDIA GeForce RTX 4070 Laptop GPU" -> "GeForce RTX 4070"
std::wstring shortName(std::wstring name);

}  // namespace rw
