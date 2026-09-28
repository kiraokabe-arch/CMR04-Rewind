#include "memory.h"

#include <windows.h>

#include <cstring>
#include <fstream>

namespace rw {

bool Memory::read(uint32_t va, void* dst, size_t n) const {
    const uint8_t* p = view(va, n);
    if (!p) return false;
    std::memcpy(dst, p, n);
    return true;
}

const Section* Memory::sectionOf(uint32_t va) const {
    for (const Section& s : sections)
        if (va >= s.va && va - s.va < s.size) return &s;
    return nullptr;
}

bool Memory::parseHeaders(const uint8_t* img, size_t avail, std::string& err) {
    if (avail < sizeof(IMAGE_DOS_HEADER)) { err = "file too small"; return false; }
    auto dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(img);
    if (dos->e_magic != IMAGE_DOS_SIGNATURE) { err = "not an executable (MZ)"; return false; }
    if (dos->e_lfanew <= 0 || size_t(dos->e_lfanew) + sizeof(IMAGE_NT_HEADERS32) > avail) { err = "bad PE offset"; return false; }
    auto nt = reinterpret_cast<const IMAGE_NT_HEADERS32*>(img + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE || nt->FileHeader.Machine != IMAGE_FILE_MACHINE_I386 ||
        nt->OptionalHeader.Magic != IMAGE_NT_OPTIONAL_HDR32_MAGIC) {
        err = "not a 32-bit x86 executable";
        return false;
    }
    base = nt->OptionalHeader.ImageBase;
    imageSize = nt->OptionalHeader.SizeOfImage;
    auto sh = IMAGE_FIRST_SECTION(nt);
    size_t shEnd = size_t(reinterpret_cast<const uint8_t*>(sh + nt->FileHeader.NumberOfSections) - img);
    if (shEnd > avail) { err = "truncated section table"; return false; }
    sections.clear();
    for (int i = 0; i < nt->FileHeader.NumberOfSections; ++i) {
        Section s;
        s.name.assign(reinterpret_cast<const char*>(sh[i].Name), strnlen(reinterpret_cast<const char*>(sh[i].Name), 8));
        s.va = base + sh[i].VirtualAddress;
        s.size = sh[i].Misc.VirtualSize ? sh[i].Misc.VirtualSize : sh[i].SizeOfRawData;
        s.flags = sh[i].Characteristics;
        sections.push_back(s);
    }
    return true;
}

// ---- running process ----

ProcessMemory::ProcessMemory(void* module) {
    std::string err;
    ok_ = module && parseHeaders(static_cast<const uint8_t*>(module), 0x1000, err);
    if (ok_) {
        auto base8 = static_cast<const uint8_t*>(module);
        auto nt = reinterpret_cast<const IMAGE_NT_HEADERS32*>(base8 + reinterpret_cast<const IMAGE_DOS_HEADER*>(base8)->e_lfanew);
        managed_ = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_COM_DESCRIPTOR].VirtualAddress != 0;
    }
}

bool ProcessMemory::readable(uint32_t va, size_t n) const {
    if (!view(va, n)) return false;
    uintptr_t p = va, end = uintptr_t(va) + n;
    while (p < end) {
        MEMORY_BASIC_INFORMATION mbi;
        if (!VirtualQuery(reinterpret_cast<void*>(p), &mbi, sizeof mbi) || mbi.State != MEM_COMMIT ||
            (mbi.Protect & (PAGE_NOACCESS | PAGE_GUARD)) || mbi.Protect == 0)
            return false;
        p = uintptr_t(mbi.BaseAddress) + mbi.RegionSize;
    }
    return true;
}

const uint8_t* ProcessMemory::view(uint32_t va, size_t n) const {
    if (va >= base && size_t(va - base) + n <= imageSize) return reinterpret_cast<const uint8_t*>(uintptr_t(va));
    for (const Block& b : blocks_)
        if (va >= b.va && size_t(va - b.va) + n <= b.size) return reinterpret_cast<const uint8_t*>(uintptr_t(va));
    return nullptr;
}

bool ProcessMemory::write(uint32_t va, const void* src, size_t n) {
    if (!view(va, n)) return false;
    void* p = reinterpret_cast<void*>(uintptr_t(va));
    DWORD old = 0;
    if (!VirtualProtect(p, n, PAGE_EXECUTE_READWRITE, &old)) return false;
    std::memcpy(p, src, n);
    VirtualProtect(p, n, old, &old);
    FlushInstructionCache(GetCurrentProcess(), p, n);
    return true;
}

uint32_t ProcessMemory::alloc(size_t n, bool exec) {
    void* p = VirtualAlloc(nullptr, n, MEM_COMMIT | MEM_RESERVE, exec ? PAGE_EXECUTE_READWRITE : PAGE_READWRITE);
    if (!p) return 0;
    blocks_.push_back({uint32_t(uintptr_t(p)), uint32_t(n)});
    return uint32_t(uintptr_t(p));
}

// ---- executable file mapped in a buffer ----

bool FileImage::load(const std::wstring& path, std::string& err) {
    std::ifstream f(path, std::ios::binary);
    if (!f) { err = "cannot open file"; return false; }
    std::vector<uint8_t> file((std::istreambuf_iterator<char>(f)), std::istreambuf_iterator<char>());
    if (!parseHeaders(file.data(), file.size(), err)) return false;
    auto dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(file.data());
    auto nt = reinterpret_cast<const IMAGE_NT_HEADERS32*>(file.data() + dos->e_lfanew);
    image_.assign(imageSize, 0);
    size_t hdr = nt->OptionalHeader.SizeOfHeaders;
    std::memcpy(image_.data(), file.data(), hdr < file.size() ? hdr : file.size());
    auto sh = IMAGE_FIRST_SECTION(nt);
    for (int i = 0; i < nt->FileHeader.NumberOfSections; ++i) {
        size_t raw = sh[i].SizeOfRawData, vsz = sh[i].Misc.VirtualSize ? sh[i].Misc.VirtualSize : raw;
        size_t n = raw < vsz ? raw : vsz;
        if (sh[i].PointerToRawData + n > file.size() || sh[i].VirtualAddress + n > image_.size()) { err = "section outside file"; return false; }
        std::memcpy(image_.data() + sh[i].VirtualAddress, file.data() + sh[i].PointerToRawData, n);
    }
    blocks_.clear();
    next_ = kArenaBase;
    return true;
}

const uint8_t* FileImage::view(uint32_t va, size_t n) const {
    if (va >= base && size_t(va - base) + n <= image_.size()) return image_.data() + (va - base);
    for (const Block& b : blocks_)
        if (va >= b.va && size_t(va - b.va) + n <= b.bytes.size()) return b.bytes.data() + (va - b.va);
    return nullptr;
}

bool FileImage::write(uint32_t va, const void* src, size_t n) {
    uint8_t* p = const_cast<uint8_t*>(view(va, n));
    if (!p) return false;
    std::memcpy(p, src, n);
    return true;
}

uint32_t FileImage::alloc(size_t n, bool) {
    uint32_t va = next_;
    blocks_.push_back({va, std::vector<uint8_t>(n, 0)});
    next_ = (va + uint32_t(n) + 0xfff) & ~0xfffu;
    return va;
}

bool FileImage::dump(const std::wstring& imagePath, const std::wstring& mapPath) const {
    std::ofstream img(imagePath, std::ios::binary), map(mapPath);
    if (!img || !map) return false;
    img.write(reinterpret_cast<const char*>(image_.data()), std::streamsize(image_.size()));
    size_t off = image_.size();
    char line[96];
    snprintf(line, sizeof line, "%08x %08x %08x image\n", base, unsigned(image_.size()), 0u);
    map << line;
    for (const Block& b : blocks_) {
        img.write(reinterpret_cast<const char*>(b.bytes.data()), std::streamsize(b.bytes.size()));
        snprintf(line, sizeof line, "%08x %08x %08x block\n", b.va, unsigned(b.bytes.size()), unsigned(off));
        map << line;
        off += b.bytes.size();
    }
    return bool(img) && bool(map);
}

}  // namespace rw
