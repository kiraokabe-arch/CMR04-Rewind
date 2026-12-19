"""CMR04 BIGF containers (.TBF textures, .BGX geometry, .PFX, .big) and the DDS files inside.

Layout: 'BIGF', u32 count, u32 header size (rounded up to the alignment), u32 alignment (0x40),
20 bytes of tool signature, then count entries of 24 bytes: name[16], u32 size, u32 offset
(relative to the end of the header). Data is padded to the alignment with '?'.
"""
import struct

ENTRY = 24
HEAD = 0x24


class BigFile:
    def __init__(self, path):
        self.data = open(path, 'rb').read()
        d = self.data
        if d[:4] != b'BIGF':
            raise ValueError(f'{path}: not a BIGF file')
        self.count, self.header_size, self.align = struct.unpack_from('<III', d, 4)
        self.signature = d[0x10:HEAD]
        self.entries = []  # (name, bytes)
        for i in range(self.count):
            o = HEAD + i * ENTRY
            name = d[o:o + 16].split(b'\0')[0].decode('latin1')
            size, off = struct.unpack_from('<II', d, o + 16)
            self.entries.append((name, d[self.header_size + off:self.header_size + off + size]))


def write_bigfile(path, entries, signature, align=0x40):
    """entries: list of (name, bytes), written in the given order."""
    pad = lambda n: (n + align - 1) // align * align
    header_size = pad(HEAD + len(entries) * ENTRY)
    table, body, off = bytearray(), bytearray(), 0
    for name, blob in entries:
        raw = name.encode('latin1')
        if len(raw) > 15:
            raise ValueError(f'{name}: name longer than 15 characters')
        table += raw.ljust(16, b'\0') + struct.pack('<II', len(blob), off)
        body += blob + b'?' * (pad(len(blob)) - len(blob))
        off += pad(len(blob))
    head = b'BIGF' + struct.pack('<III', len(entries), header_size, align) + signature + table
    with open(path, 'wb') as f:
        f.write(head.ljust(header_size, b'\0'))
        f.write(body)


def dds_info(blob):
    """-> (width, height, mip levels, fourcc) of a DDS file with a legacy header."""
    if blob[:4] != b'DDS ':
        raise ValueError('not a DDS file')
    h, w = struct.unpack_from('<II', blob, 12)
    mips = max(struct.unpack_from('<I', blob, 28)[0], 1)
    return w, h, mips, blob[84:88].decode('latin1')


def dds_header(template, width, height, mips, fourcc):
    """The 128-byte header of an original texture, with new size, mip count and format."""
    h = bytearray(template[:128])
    block = 8 if fourcc == 'DXT1' else 16
    struct.pack_into('<II', h, 12, height, width)
    struct.pack_into('<I', h, 20, max(1, (width + 3) // 4) * max(1, (height + 3) // 4) * block)
    struct.pack_into('<I', h, 28, mips)
    flags = struct.unpack_from('<I', h, 8)[0] | 0x1 | 0x2 | 0x4 | 0x1000 | 0x80000 | (0x20000 if mips > 1 else 0)
    struct.pack_into('<I', h, 8, flags)
    h[84:88] = fourcc.encode('latin1')
    if mips > 1:
        struct.pack_into('<I', h, 108, struct.unpack_from('<I', h, 108)[0] | 0x400008)
    return bytes(h)
