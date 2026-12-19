"""NeFS 2.0 archives of DiRT Rally 2.0 (locations\\*.nefs: the header is stored in the file).

Header: 'NeFS', SHA-256, AES key as hex text, u32 header size, u32 version (0x20000), u32 item
count; at 0x80 u16 volumes, u16 hash block size, then the offsets of parts 1, 6, 2, 7, 3, 4, 5, 8.
  part 1  per item: u64 data offset, u32 index into part 2, u32 first block in part 4, u32 id
  part 2  per item: u32 parent id, u32 first child, u32 name offset in part 3, u32 size, u32 id
  part 3  names
  part 4  u32 per 64 KiB block: compressed size of the item up to and including that block
  part 6  per item: u8, u8, u16 flags (1 = file, deflate blocks)
A block whose compressed size equals its plain size is stored as is; the others are raw deflate.

Half of the archives (the locations added after release) have a protected header: its first
0x80 bytes are an RSA block that the game opens with a 1024-bit modulus stored in
dirtrally2.exe (exponent 65537), and the rest of the header and every data block are AES-256
(ECB, blocks padded to 16 bytes) with the key written in those 0x80 bytes. The modulus is looked up in the user's own executable; none is kept in this code.
"""
import os
import struct
import zlib

import aes

BLOCK = 0x10000


def find_modulus(exe_path, sample):
    """The 128-byte little-endian modulus in the executable that turns `sample` (the first 0x80
    bytes of a protected archive) into a header starting with 'NeFS'. -> offset, or None."""
    with open(exe_path, 'rb') as f:
        exe = f.read()
    c = int.from_bytes(sample, 'little')
    for off in range(0, len(exe) - 128, 8):
        if exe[off + 127] < 0x80 or not exe[off] & 1:
            continue
        n = int.from_bytes(exe[off:off + 128], 'little')
        if c < n and pow(c, 65537, n).to_bytes(128, 'little')[:4] == b'NeFS':
            return off
    return None


class Nefs:
    def __init__(self, path, exe_path=None, key_cache=None):
        """exe_path: dirtrally2.exe, needed for archives with a protected header.
        key_cache: a file that remembers where the modulus is in that executable."""
        self.path = path
        self.f = open(path, 'rb')
        intro = self.f.read(0x80)
        protected = intro[:4] != b'NeFS'
        if protected:
            intro = self._open_intro(intro, exe_path, key_cache)
        size, self.version, count = struct.unpack_from('<III', intro, 0x64)
        if self.version != 0x20000:
            raise ValueError(f'{path}: NeFS version {self.version:#x} is not supported')
        self.f.seek(0)
        h = self.f.read(size)
        self.decrypt = None  # set for protected archives: their data blocks are AES too
        if protected:
            self.decrypt = aes.Decryptor(bytes.fromhex(intro[0x24:0x64].decode('ascii')))
            h = intro + self.decrypt(h[0x80:])
        p1, p6, p2, p7, p3, p4, p5, p8 = struct.unpack_from('<8I', h, 0x84)
        self._blocks = (h, p4)
        rows = {}
        for i in range(count):
            off, i2, i4, iid = struct.unpack_from('<QIII', h, p1 + i * 0x14)
            parent, _, name_off, fsize, _ = struct.unpack_from('<5I', h, p2 + i2 * 0x14)
            flags = struct.unpack_from('<BBH', h, p6 + i * 4)[2]
            name = h[p3 + name_off:h.index(b'\0', p3 + name_off)].decode('latin1')
            rows[iid] = (parent, name, fsize, off, i4, flags)
        self.files = {}  # lower-case path -> (size, offset, first block)
        for iid, (parent, name, fsize, off, i4, flags) in rows.items():
            if not flags & 1:
                continue
            parts, cur = [name], parent
            while cur in rows and rows[cur][0] != cur:
                parts.append(rows[cur][1])
                cur = rows[cur][0]
            if cur in rows and cur != iid:
                parts.append(rows[cur][1])
            self.files['/'.join(reversed(parts)).lower()] = (fsize, off, i4)

    def _open_intro(self, sample, exe_path, key_cache):
        if not exe_path or not os.path.isfile(exe_path):
            raise ValueError(f'{self.path}: protected header, dirtrally2.exe is needed to open it')
        stamp = f'{os.path.getsize(exe_path)}:{int(os.path.getmtime(exe_path))}'
        off = None
        if key_cache and os.path.isfile(key_cache):
            saved = open(key_cache).read().split()
            if len(saved) == 2 and saved[0] == stamp:
                off = int(saved[1])
        if off is None:
            off = find_modulus(exe_path, sample)
            if off is None:
                raise ValueError(f'{self.path}: not a NeFS archive this DiRT Rally 2.0 executable can open')
            if key_cache:
                os.makedirs(os.path.dirname(key_cache), exist_ok=True)
                with open(key_cache, 'w') as f:
                    f.write(f'{stamp} {off}')
        with open(exe_path, 'rb') as f:
            f.seek(off)
            n = int.from_bytes(f.read(128), 'little')
        intro = pow(int.from_bytes(sample, 'little'), 65537, n).to_bytes(128, 'little')
        if intro[:4] != b'NeFS':
            raise ValueError(f'{self.path}: not a NeFS archive')
        return intro

    def find(self, suffix):
        """Paths ending with suffix (lower case, forward slashes)."""
        return [p for p in self.files if p.endswith(suffix.lower())]

    def open(self, path):
        return NefsFile(self, *self.files[path.lower()])


class NefsFile:
    """Random access to one file of the archive: only the blocks that are read get inflated."""

    def __init__(self, archive, size, offset, first_block, cache=96):
        self.a, self.size, self.offset, self.first = archive, size, offset, first_block
        self.cache, self.cache_max = {}, cache

    def __len__(self):
        return self.size

    def _block(self, k):
        hit = self.cache.get(k)
        if hit is not None:
            return hit
        want = min(BLOCK, self.size - k * BLOCK)
        if self.first == 0xFFFFFFFF:
            self.a.f.seek(self.offset + k * BLOCK)
            out = self.a.f.read(want)
            if self.a.decrypt:
                out = self.a.decrypt(out)
        else:
            h, p4 = self.a._blocks
            end = struct.unpack_from('<I', h, p4 + (self.first + k) * 4)[0]
            start = struct.unpack_from('<I', h, p4 + (self.first + k - 1) * 4)[0] if k else 0
            self.a.f.seek(self.offset + start)
            raw = self.a.f.read(end - start)
            if self.a.decrypt:  # padded to whole AES blocks, so the inflater stops before the padding
                raw = self.a.decrypt(raw)
                out = raw if end - start == want else zlib.decompressobj(-15).decompress(raw)
            else:
                out = raw if end - start == want else zlib.decompress(raw, -15)
        if len(self.cache) >= self.cache_max:
            self.cache.pop(next(iter(self.cache)))
        self.cache[k] = out
        return out

    def read(self, pos, n):
        n = max(0, min(n, self.size - pos))
        out = bytearray()
        while len(out) < n:
            p = pos + len(out)
            blk = self._block(p // BLOCK)
            out += blk[p % BLOCK:p % BLOCK + n - len(out)]
        return bytes(out)
