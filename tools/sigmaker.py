"""Generates src/core/signatures.inc from tools/symbols.py using the reference executable.

For every symbol it grows a window of whole instructions around the anchor until the byte
pattern is unique in the executable sections. Branch displacements (rel32) and 32-bit values
that look like addresses inside the image are wildcarded, so the pattern survives code that
moved to other addresses; opcodes, registers and small constants stay fixed.

  python tools/sigmaker.py                  generate (reference/cmr4.exe)
  python tools/sigmaker.py --check EXE      resolve every signature in another executable
"""
import argparse, os, re, struct, sys

import capstone
import pefile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, HERE)
from symbols import SYMBOLS  # noqa: E402

MAX_FWD = 32     # bytes after the anchor
MAX_TOTAL = 64   # whole window


class Image:
    def __init__(self, path):
        pe = pefile.PE(path)
        self.base = pe.OPTIONAL_HEADER.ImageBase
        self.size = pe.OPTIONAL_HEADER.SizeOfImage
        data = pe.__data__
        self.execs = []   # (va, bytes)
        self.mem = {}
        for s in pe.sections:
            va = self.base + s.VirtualAddress
            raw = bytes(data[s.PointerToRawData:s.PointerToRawData + min(s.SizeOfRawData, s.Misc_VirtualSize or s.SizeOfRawData)])
            self.mem[va] = raw
            if s.Characteristics & 0x20000000:
                self.execs.append((va, raw))
        self.md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
        self.md.detail = True

    def read(self, va, n):
        for sva, raw in self.mem.items():
            if sva <= va and va + n <= sva + len(raw):
                return raw[va - sva:va - sva + n]
        raise ValueError(f'{va:#x} not mapped')

    def insn(self, va):
        ins = next(self.md.disasm(self.read(va, 16), va), None)
        if ins is None:
            raise ValueError(f'cannot decode at {va:#x}')
        return ins

    def is_addr(self, v):
        return self.base <= v < self.base + self.size

    def count(self, regex, limit=2):
        n, first = 0, None
        for va, raw in self.execs:
            for m in regex.finditer(raw):
                n += 1
                first = first if first is not None else va + m.start()
                if n >= limit:
                    return n, first
        return n, first


def insn_mask(img, ins, extract):
    """(bytes, mask) for one instruction; extract = (start, length) of a field to wildcard."""
    b = bytearray(ins.bytes)
    mask = [1] * len(b)
    def wild(off, n):
        for k in range(off, off + n):
            mask[k] = 0
    # relative branches
    if len(b) >= 5 and (b[0] in (0xe8, 0xe9)):
        wild(1, 4)
    elif len(b) >= 6 and b[0] == 0x0f and (b[1] & 0xf0) == 0x80:
        wild(2, 4)
    # absolute addresses in displacements / immediates
    for off, size in ((ins.disp_offset, ins.disp_size), (ins.imm_offset, ins.imm_size)):
        if off and size == 4 and img.is_addr(struct.unpack_from('<I', b, off)[0]):
            wild(off, 4)
    if extract:
        s, n = extract
        if s < len(b):
            wild(s, min(n, len(b) - s))
    return bytes(b), mask


def pattern_text(bs, mask):
    return ' '.join(f'{x:02x}' if m else '??' for x, m in zip(bs, mask))


def to_regex(bs, mask):
    return re.compile(b''.join(re.escape(bytes([x])) if m else b'.' for x, m in zip(bs, mask)), re.DOTALL)


def prev_boundary(img, va):
    """Start of the instruction that ends exactly at va (decoding forward from a few bytes back)."""
    for k in range(1, 16):
        try:
            ins = img.insn(va - k)
        except ValueError:
            continue
        if ins.size == k:
            return va - k
    return None


def make(img, sym):
    kind, ref, addend = sym['kind'], sym['ref'], sym.get('addend', 0)
    anchor = sym.get('at') or ref
    a = img.insn(anchor)
    # field of the anchor instruction that is read at run time
    if kind == 'Abs32':
        k = a.bytes.find(struct.pack('<I', (ref + addend) & 0xffffffff))
        if k < 0:
            raise ValueError(f"{sym['name']}: {ref + addend:#x} not in instruction at {anchor:#x}")
        field = (k, 4)
    elif kind == 'Rel32':
        k = 2 if a.bytes[0] == 0x0f else 1
        tgt = (anchor + a.size + struct.unpack_from('<i', a.bytes, k)[0]) & 0xffffffff
        if tgt != ref:
            raise ValueError(f"{sym['name']}: branch at {anchor:#x} goes to {tgt:#x}, not {ref:#x}")
        field = (k, 4)
    else:
        field = sym.get('wild')  # bytes Rewind rewrites at the site (e.g. an immediate): not part of the pattern
    insns = [(anchor, a, field)]
    start, end = anchor, anchor + a.size
    while True:
        bs, mask = b'', []
        for va, ins, fld in insns:
            ib, im = insn_mask(img, ins, fld)
            bs += ib
            mask += im
        n, first = img.count(to_regex(bs, mask))
        if n == 1 and first == start:
            break
        if end - start >= MAX_TOTAL:
            raise ValueError(f"{sym['name']}: no unique pattern within {MAX_TOTAL} bytes")
        if end - anchor < MAX_FWD:
            ins = img.insn(end)
            insns.append((end, ins, None))
            end += ins.size
        else:
            pb = prev_boundary(img, start)
            if pb is None:
                raise ValueError(f"{sym['name']}: cannot extend before {start:#x}")
            insns.insert(0, (pb, img.insn(pb), None))
            start = pb
    if kind == 'Code':
        offset = ref - start
    else:
        offset = (anchor - start) + field[0]
    return pattern_text(bs, mask), offset


def resolve(img, pat, offset, kind, addend):
    bs = bytes(0 if t == '??' else int(t, 16) for t in pat.split())
    mask = [0 if t == '??' else 1 for t in pat.split()]
    n, first = img.count(to_regex(bs, mask))
    if n != 1:
        return None, n
    at = first + offset
    if kind == 'Code':
        return at, 1
    v = struct.unpack('<I', img.read(at, 4))[0]
    if kind == 'Abs32':
        return (v - addend) & 0xffffffff, 1
    return (at + 4 + v) & 0xffffffff, 1


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--exe', default=os.path.join(ROOT, 'reference', 'cmr4.exe'))
    ap.add_argument('--out', default=os.path.join(ROOT, 'src', 'core', 'signatures.inc'))
    ap.add_argument('--check', metavar='EXE', help='resolve the generated signatures in another executable')
    a = ap.parse_args()
    names = [s['name'] for s in SYMBOLS]
    dup = {n for n in names if names.count(n) > 1}
    if dup:
        sys.exit(f'duplicate symbols: {sorted(dup)}')

    if a.check:
        img = Image(a.check)
        rx = re.compile(r'\{"(\w+)", "([0-9a-f? ]+)", (-?\d+), SigKind::(\w+), (-?\d+), 0x([0-9a-f]+)\}')
        bad = 0
        for line in open(a.out):
            m = rx.search(line)
            if not m:
                continue
            name, pat, off, kind, addend, ref = m.group(1), m.group(2), int(m.group(3)), m.group(4), int(m.group(5)), int(m.group(6), 16)
            va, n = resolve(img, pat, off, kind, addend)
            status = 'ok' if va == ref else ('MOVED' if va else ('MISSING' if n == 0 else 'AMBIGUOUS'))
            bad += status in ('MISSING', 'AMBIGUOUS')
            print(f'{name:28} {status:9} {va or 0:#010x} (ref {ref:#010x})')
        sys.exit(1 if bad else 0)

    img = Image(a.exe)
    lines = ['// Generated by tools/sigmaker.py from tools/symbols.py; do not edit.',
             '// {name, pattern, offset, kind, addend, address in the reference executable}']
    errors = []
    for s in SYMBOLS:
        try:
            pat, off = make(img, s)
        except ValueError as e:
            errors.append(str(e))
            continue
        va, _ = resolve(img, pat, off, s['kind'], s.get('addend', 0))
        assert va == s['ref'], (s['name'], hex(va or 0), hex(s['ref']))
        lines.append(f'{{"{s["name"]}", "{pat}", {off}, SigKind::{s["kind"]}, {s.get("addend", 0)}, 0x{s["ref"]:08x}}},')
    with open(a.out, 'w', newline='\n') as f:
        f.write('\n'.join(lines) + '\n')
    print(f'{len(SYMBOLS)} signatures written to {os.path.relpath(a.out, ROOT)}')


if __name__ == '__main__':
    main()
