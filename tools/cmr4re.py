"""Small reverse-engineering helper for cmr4.exe (32-bit, image base 0x400000).

Usage (default executable: reference/cmr4.exe, override with --exe):
  python tools/cmr4re.py dis 0x478200:200 [0x4d43a0:64 ...]   disassemble VA:bytes
  python tools/cmr4re.py xref 0x7aff40 [...]                   absolute references and rel32 calls/jumps
  python tools/cmr4re.py imm 0x4d4 [...]                       instructions using an immediate/displacement
  python tools/cmr4re.py str REGEX                             ASCII strings matching REGEX
  python tools/cmr4re.py dump 0x597120:0xf4 [i32|f32|hex]      dump data

Requires: pip install pefile capstone
"""
import argparse, os, re, struct, sys

import capstone
import pefile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEFAULT_EXE = os.path.join(ROOT, 'reference', 'cmr4.exe')


class Image:
    def __init__(self, path):
        self.pe = pefile.PE(path, fast_load=False)
        self.base = self.pe.OPTIONAL_HEADER.ImageBase
        self.data = bytes(self.pe.__data__)
        self.md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
        text = self.pe.sections[0]
        self.text_va = self.base + text.VirtualAddress
        self.text = self.data[text.PointerToRawData:text.PointerToRawData + text.SizeOfRawData]

    def off(self, va):
        return self.pe.get_offset_from_rva(va - self.base)

    def read(self, va, n):
        o = self.off(va)
        return self.data[o:o + n]

    def dis(self, va, n):
        return list(self.md.disasm(self.read(va, n), va))

    def calls_to(self, target):
        """rel32 call/jmp sites whose destination is target."""
        tb, tva, out = self.text, self.text_va, []
        for j in range(len(tb) - 5):
            if tb[j] in (0xe8, 0xe9) and struct.unpack_from('<i', tb, j + 1)[0] == target - (tva + j + 5):
                out.append(tva + j)
        return out

    def abs_refs(self, value):
        """Instructions in .text whose encoding contains value as a 32-bit little-endian field."""
        pat, tb, tva, out = struct.pack('<I', value), self.text, self.text_va, []
        i = tb.find(pat)
        while i >= 0:
            for k in range(1, 8):
                ins = list(self.md.disasm(tb[i - k:i - k + 15], tva + i - k))
                if ins and pat in ins[0].bytes and ins[0].size > k:
                    out.append(ins[0]); break
            i = tb.find(pat, i + 1)
        return out


def parse_range(s):
    va, _, n = s.partition(':')
    return int(va, 16), int(n, 0) if n else 64


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--exe', default=DEFAULT_EXE)
    ap.add_argument('cmd', choices=['dis', 'xref', 'imm', 'str', 'dump'])
    ap.add_argument('args', nargs='+')
    a = ap.parse_args()
    img = Image(a.exe)
    if a.cmd == 'dis':
        for r in a.args:
            va, n = parse_range(r)
            for i in img.dis(va, n):
                print(f'{i.address:08x}: {i.bytes.hex():<22} {i.mnemonic} {i.op_str}')
            print('---')
    elif a.cmd == 'xref':
        for r in a.args:
            v = int(r, 16)
            print(f'{v:#x} referenced by:')
            for i in img.abs_refs(v):
                print(f'  {i.address:08x}: {i.mnemonic} {i.op_str}')
            for c in img.calls_to(v):
                print(f'  {c:08x}: call/jmp')
    elif a.cmd == 'imm':
        for r in a.args:
            v = int(r, 16)
            for i in img.abs_refs(v):
                print(f'{v:#x}  {i.address:08x}: {i.mnemonic} {i.op_str}')
    elif a.cmd == 'str':
        rx = re.compile(a.args[0].encode())
        for m in re.finditer(rb'[\x20-\x7e]{4,}', img.data):
            if rx.search(m.group()):
                try:
                    va = img.base + img.pe.get_rva_from_offset(m.start())
                except Exception:
                    va = 0
                print(f'{va:08x}: {m.group()[:120].decode()}')
    elif a.cmd == 'dump':
        va, n = parse_range(a.args[0])
        fmt = a.args[1] if len(a.args) > 1 else 'i32'
        b = img.read(va, n)
        for k in range(0, n, 4 if fmt != 'hex' else 16):
            if fmt == 'hex':
                print(f'{va + k:08x}: {b[k:k + 16].hex(" ")}')
            else:
                v = struct.unpack_from('<i' if fmt == 'i32' else '<f', b, k)[0]
                print(f'{va + k:08x} (+{k:#05x}): {v}')


if __name__ == '__main__':
    sys.exit(main())
