"""Addresses CMR04 Rewind needs, as found in the reference executable.

Each entry becomes a signature (tools/sigmaker.py -> src/core/signatures.inc):
  Code  : the address itself is code (patch site or function entry); `ref` must start an instruction
  Abs32 : a data address read from the instruction at `at` (operand = ref + addend)
  Rel32 : the destination of the call/jmp at `at`
Names: fn_ function entry, site_ patch site, g_ global data, t_ table.
"""


def S(name, kind, ref, at=None, addend=0, wild=None):
    """wild=(offset, length): bytes of a Code site that Rewind rewrites, left out of the pattern
    so an executable already modified there is still recognised."""
    return dict(name=name, kind=kind, ref=ref, at=at, addend=addend, wild=wild)


SYMBOLS = [
    # ---- camera / field of view ----
    S('site_fov_imm_a', 'Code', 0x41aa83, wild=(4, 4)),  # mov [esp+14h], 1.375 (aspect mode 0)
    S('site_fov_imm_b', 'Code', 0x41ab02, wild=(4, 4)),  # mov [esp+14h], 1.375 (default camera)
    S('g_fov_table', 'Abs32', 0x5804f0, at=0x41aacf),    # mov eax, [5804F0h] (1.375, aspect mode 0)
    S('g_fov_player', 'Abs32', 0x5804c0, at=0x41aa6a),   # fld [esi*4+5804C0h] (4 x 1.5)
    S('g_fov_alt', 'Abs32', 0x56c080, at=0x4753d9),      # mov eax, [56C080h] (1.375)
]
