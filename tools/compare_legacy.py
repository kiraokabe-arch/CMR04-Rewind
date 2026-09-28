"""Compares a RewindTest dump with an executable patched by the legacy prototype.

  out\\RewindTest.exe reference\\cmr4.exe --dump out\\rw
  python tools/compare_legacy.py out/rw reference/legacy/cmr4_fov_1610.exe

Every byte run that differs from the reference executable in either image is classified:
  same         both changed it identically
  equivalent   both changed it, differently (listed with disassembly: usually jumps to caves
               at different addresses)
  legacy only  only the legacy build changed it (not ported yet, or legacy caves in padding)
  rewind only  only Rewind changed it
"""
import argparse, os, struct, sys

import capstone
import pefile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def mapped(path):
    pe = pefile.PE(path)
    return pe, pe.get_memory_mapped_image()


def runs(a, b, c, lo, hi, gap=4):
    """Byte ranges in [lo, hi) where b != a or c != a, merging runs closer than gap."""
    out, i = [], lo
    while i < hi:
        if b[i] != a[i] or c[i] != a[i]:
            j, last = i, i
            while j < hi and j - last <= gap:
                if b[j] != a[j] or c[j] != a[j]:
                    last = j
                j += 1
            out.append((i, last + 1))
            i = last + 1
        else:
            i += 1
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('dump', help='prefix given to RewindTest --dump')
    ap.add_argument('legacy')
    ap.add_argument('--ref', default=os.path.join(ROOT, 'reference', 'cmr4.exe'))
    ap.add_argument('--brief', action='store_true', help='no disassembly')
    a = ap.parse_args()
    pe, ref = mapped(a.ref)
    _, leg = mapped(a.legacy)
    base = pe.OPTIONAL_HEADER.ImageBase
    rw = open(a.dump + '.img', 'rb').read()[:len(ref)]
    md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
    counts = {}
    for s in pe.sections:
        name = s.Name.rstrip(b'\0').decode()
        lo, hi = s.VirtualAddress, s.VirtualAddress + max(s.Misc_VirtualSize, 0)
        hi = min(hi, len(ref), len(leg), len(rw))
        for i, j in runs(ref, rw, leg, lo, hi):
            r, w, l = ref[i:j], rw[i:j], leg[i:j]
            if w == l:
                kind = 'same'
            elif w == r:
                kind = 'legacy only'
                if all(x in (0, 0x90, 0xcc) for x in r):
                    kind = 'legacy only (padding: legacy cave)'
            elif l == r:
                kind = 'rewind only'
            else:
                kind = 'equivalent?'
            counts[kind] = counts.get(kind, 0) + 1
            if kind == 'same' or kind.startswith('legacy only (padding'):
                continue
            va = base + i
            print(f'[{kind}] {name} {va:#010x} len {j - i}')
            if a.brief:
                continue
            if s.Characteristics & 0x20000000 and j - i <= 96:
                for label, img in (('ref', r), ('rewind', w), ('legacy', l)):
                    ins = '; '.join(f'{x.mnemonic} {x.op_str}' for x in md.disasm(img, va))
                    print(f'    {label:7} {ins[:200]}')
            else:
                print(f'    ref    {r[:32].hex(" ")}\n    rewind {w[:32].hex(" ")}\n    legacy {l[:32].hex(" ")}')
    print('\nSummary:', ', '.join(f'{k}: {v}' for k, v in sorted(counts.items())))


if __name__ == '__main__':
    sys.exit(main())
