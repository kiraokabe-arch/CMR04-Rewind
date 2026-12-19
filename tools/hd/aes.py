"""AES decryption of whole blocks (ECB), enough for NeFS headers. No dependencies."""

SBOX = [0] * 256
_p = _q = 1
while True:
    _p = _p ^ ((_p << 1) & 0xff) ^ (0x1b if _p & 0x80 else 0)
    _q ^= _q << 1
    _q ^= _q << 2
    _q ^= _q << 4
    _q &= 0xff
    if _q & 0x80:
        _q ^= 0x09
    _x = _q ^ ((_q << 1 | _q >> 7) & 0xff) ^ ((_q << 2 | _q >> 6) & 0xff) ^ ((_q << 3 | _q >> 5) & 0xff) ^ ((_q << 4 | _q >> 4) & 0xff)
    SBOX[_p] = _x ^ 0x63
    if _p == 1:
        break
SBOX[0] = 0x63
INV = [0] * 256
for _i, _v in enumerate(SBOX):
    INV[_v] = _i


def _mul(a, b):
    r = 0
    while b:
        if b & 1:
            r ^= a
        a = ((a << 1) ^ 0x1b) & 0xff if a & 0x80 else a << 1
        b >>= 1
    return r


_M9, _M11, _M13, _M14 = ([_mul(i, k) for i in range(256)] for k in (9, 11, 13, 14))


def _round_keys(key):
    nk = len(key) // 4
    words = [list(key[4 * i:4 * i + 4]) for i in range(nk)]
    rcon = 1
    for i in range(nk, 4 * (nk + 7)):
        t = list(words[i - 1])
        if i % nk == 0:
            t = [SBOX[t[1]] ^ rcon, SBOX[t[2]], SBOX[t[3]], SBOX[t[0]]]
            rcon = _mul(rcon, 2)
        elif nk > 6 and i % nk == 4:
            t = [SBOX[b] for b in t]
        words.append([a ^ b for a, b in zip(words[i - nk], t)])
    return [sum(words[4 * r:4 * r + 4], []) for r in range(nk + 7)]


def decrypt_ecb(key, data):
    keys = _round_keys(key)
    out = bytearray()
    for off in range(0, len(data) - len(data) % 16, 16):
        s = [a ^ b for a, b in zip(data[off:off + 16], keys[-1])]
        for rk in reversed(keys[:-1]):
            s = [INV[s[(i - 4 * (i % 4)) % 16]] for i in range(16)]  # inverse ShiftRows and SubBytes
            s = [a ^ b for a, b in zip(s, rk)]
            if rk is not keys[0]:
                t = []
                for c in range(0, 16, 4):
                    a, b, cc, d = s[c:c + 4]
                    t += [_M14[a] ^ _M11[b] ^ _M13[cc] ^ _M9[d], _M9[a] ^ _M14[b] ^ _M11[cc] ^ _M13[d],
                          _M13[a] ^ _M9[b] ^ _M14[cc] ^ _M11[d], _M11[a] ^ _M13[b] ^ _M9[cc] ^ _M14[d]]
                s = t
        out += bytes(s)
    return bytes(out)


class Decryptor:
    """AES ECB decryption with a fixed key: Windows' own implementation when it is there
    (bcrypt.dll, hundreds of MB per second), the code above otherwise."""

    def __init__(self, key):
        self.key, self.handle = key, None
        try:
            import ctypes
            self.ct = ctypes
            lib = self.lib = ctypes.WinDLL('bcrypt')
            lib.BCryptDecrypt.argtypes = [ctypes.c_void_p, ctypes.c_char_p, ctypes.c_ulong, ctypes.c_void_p, ctypes.c_void_p,
                                          ctypes.c_ulong, ctypes.c_char_p, ctypes.c_ulong, ctypes.POINTER(ctypes.c_ulong), ctypes.c_ulong]
            alg, handle = ctypes.c_void_p(), ctypes.c_void_p()
            mode = 'ChainingModeECB'.encode('utf-16-le') + b'\0\0'
            if lib.BCryptOpenAlgorithmProvider(ctypes.byref(alg), ctypes.c_wchar_p('AES'), None, 0) == 0 and \
               lib.BCryptSetProperty(alg, ctypes.c_wchar_p('ChainingMode'), mode, len(mode), 0) == 0 and \
               lib.BCryptGenerateSymmetricKey(alg, ctypes.byref(handle), None, 0, key, len(key), 0) == 0:
                self.handle = handle
        except (OSError, AttributeError, ImportError):
            pass

    def __call__(self, data):
        """Whole 16-byte blocks of data, decrypted; a shorter tail is returned as it is."""
        n = len(data) - len(data) % 16
        if not n:
            return bytes(data)
        if self.handle is None:
            return decrypt_ecb(self.key, data[:n]) + bytes(data[n:])
        out, done = self.ct.create_string_buffer(n), self.ct.c_ulong()
        if self.lib.BCryptDecrypt(self.handle, bytes(data[:n]), n, None, None, 0, out, n, self.ct.byref(done), 0) != 0:
            raise OSError('BCryptDecrypt failed')
        return out.raw[:done.value] + bytes(data[n:])
