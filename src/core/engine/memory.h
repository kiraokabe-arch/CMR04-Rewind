#pragma once
#include <cstddef>
#include <cstdint>
#include <string>
#include <vector>

namespace rw {

struct Section {
    std::string name;
    uint32_t va = 0;     // absolute virtual address
    uint32_t size = 0;   // virtual size
    uint32_t flags = 0;  // IMAGE_SCN_* characteristics
    bool executable() const { return (flags & 0x20000000) != 0; }  // IMAGE_SCN_MEM_EXECUTE
};

// The game image seen through virtual addresses: either the running process (the DLL)
// or an executable file mapped into a buffer (tests, compatibility scan).
class Memory {
public:
    virtual ~Memory() = default;

    uint32_t base = 0;
    uint32_t imageSize = 0;
    std::vector<Section> sections;

    // Pointer to [va, va+n) inside the image or a block returned by alloc(), else nullptr.
    virtual const uint8_t* view(uint32_t va, size_t n) const = 0;
    // Writes bytes, taking care of page protection. Returns false if the range is not mapped.
    virtual bool write(uint32_t va, const void* src, size_t n) = 0;
    // Zero-filled memory for code caves and relocated data; returns its virtual address or 0.
    virtual uint32_t alloc(size_t n, bool exec) = 0;
    // True if the whole range can be read (checked before scanning a section).
    virtual bool readable(uint32_t va, size_t n) const { return view(va, n) != nullptr; }

    bool read(uint32_t va, void* dst, size_t n) const;
    template <class T> T get(uint32_t va) const {
        T v{};
        read(va, &v, sizeof v);
        return v;
    }
    const Section* sectionOf(uint32_t va) const;

protected:
    // Fills base, imageSize and sections from the PE headers at img (mapped layout or file).
    bool parseHeaders(const uint8_t* img, size_t avail, std::string& err);
};

// The executable of the current process.
class ProcessMemory : public Memory {
public:
    explicit ProcessMemory(void* module);
    bool valid() const { return ok_; }
    // Managed (.NET) executables are never the game; the launcher loads this DLL too.
    bool managed() const { return managed_; }
    const uint8_t* view(uint32_t va, size_t n) const override;
    bool write(uint32_t va, const void* src, size_t n) override;
    uint32_t alloc(size_t n, bool exec) override;
    bool readable(uint32_t va, size_t n) const override;

private:
    struct Block { uint32_t va, size; };
    std::vector<Block> blocks_;
    bool ok_ = false;
    bool managed_ = false;
};

// An executable file laid out as the loader would map it; alloc() hands out addresses from a
// fake arena above the image so patched code can be inspected and dumped.
class FileImage : public Memory {
public:
    bool load(const std::wstring& path, std::string& err);
    const uint8_t* view(uint32_t va, size_t n) const override;
    bool write(uint32_t va, const void* src, size_t n) override;
    uint32_t alloc(size_t n, bool exec) override;
    // Writes the image followed by each allocated block, with a text map "va size offset".
    bool dump(const std::wstring& imagePath, const std::wstring& mapPath) const;

    static constexpr uint32_t kArenaBase = 0x20000000;

private:
    std::vector<uint8_t> image_;
    struct Block { uint32_t va; std::vector<uint8_t> bytes; };
    std::vector<Block> blocks_;
    uint32_t next_ = kArenaBase;
};

}  // namespace rw
