"""Checks a RewindTest dump for patches that cover a branch target of the original code.

A patch may start at the destination of a jump, but must not cover one: the game would jump
into the middle of the new instructions. This scans the reference executable for relative
branches (linear sweep of the code) and for 32-bit values that look like code addresses
(jump tables, function pointers), and reports every one that lands strictly inside a patched
byte range.

  out\\RewindTest.exe reference\\cmr4.exe --dump out\\rw [--ini ...]
  python tools/check_hooks.py out/rw
"""
import argparse, os, struct, sys

import capstone
import pefile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('dump', help='prefix given to RewindTest --dump')
    ap.add_argument('--ref', default=os.path.join(ROOT, 'reference', 'cmr4.exe'))
    a = ap.parse_args()
    pe = pefile.PE(a.ref)
    base = pe.OPTIONAL_HEADER.ImageBase
    ref = pe.get_memory_mapped_image()
    dump = open(a.dump + '.img', 'rb').read()[:len(ref)]
    code = [s for s in pe.sections if s.Characteristics & 0x20000000]

    # patched ranges in code sections (runs of changed bytes, small gaps merged)
    ranges = []
    for s in code:
        lo, hi = s.VirtualAddress, s.VirtualAddress + s.Misc_VirtualSize
        i = lo
        while i < hi:
            if dump[i] != ref[i]:
                j = last = i
                while j < hi and j - last <= 2:
                    if dump[j] != ref[j]:
                        last = j
                    j += 1
                ranges.append((base + i, base + last + 1))
                i = last + 1
            else:
                i += 1
    print(f'{len(ranges)} patched ranges in code')

    def inside(t):
        for lo, hi in ranges:
            if lo < t < hi:
                return lo, hi
        return None

    problems = []
    # relative branches of the original code
    md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
    md.skipdata = True
    for s in code:
        va = base + s.VirtualAddress
        data = ref[s.VirtualAddress:s.VirtualAddress + s.Misc_VirtualSize]
        for ins in md.disasm(data, va):
            if ins.mnemonic.startswith('j') or ins.mnemonic == 'call':
                if not ins.op_str.startswith('0x'):
                    continue
                t = int(ins.op_str, 16)
                r = inside(t)
                if r and not (r[0] <= ins.address < r[1]):
                    problems.append(f'{ins.address:#010x} {ins.mnemonic} {t:#x} lands inside patch {r[0]:#x}-{r[1]:#x}')
    # absolute code addresses stored anywhere in the image (jump tables, callbacks)
    for off in range(0, len(ref) - 3):
        v = struct.unpack_from('<I', ref, off)[0]
        if base <= v < base + len(ref):
            r = inside(v)
            if r and not (r[0] - base <= off < r[1] - base):
                problems.append(f'dword at {base + off:#010x} = {v:#x} points inside patch {r[0]:#x}-{r[1]:#x}')
    for p in problems:
        print('PROBLEM', p)
    print('OK: no patch covers a branch target' if not problems else f'{len(problems)} problems')
    return 1 if problems else 0


if __name__ == '__main__':
    sys.exit(main())
