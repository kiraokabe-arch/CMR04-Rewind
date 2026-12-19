"""PSSG containers of the EGO engine (big-endian), read through any object with read(pos, n).

'PSSG', u32 size, u32 attribute name count, u32 node name count, then per node name: u32 id,
u32 length, name, u32 attribute count and that many (u32 id, u32 length, name).
A node: u32 name id, u32 size of what follows, u32 size of the attributes, the attributes
(u32 id, u32 size, value), then either child nodes or raw data.
Textures: TEXTURE (id, width, height, texelFormat, numberMipMapLevels) > TEXTUREIMAGEBLOCK >
TEXTUREIMAGEBLOCKDATA, the mip chain from the largest level.
"""
import struct

# nodes whose payload is data, not child nodes
LEAVES = {'TEXTUREIMAGEBLOCKDATA', 'DATABLOCKDATA', 'INDEXSOURCEDATA', 'SHADERINPUT', 'TRANSFORM', 'BOUNDINGBOX',
          'INVERSEBINDMATRIX', 'SHADERPROGRAMCODEBLOCK', 'USERDATA', 'WEIGHTS', 'KEYS', 'CONSTANTCHANNEL',
          'MODIFIERNETWORKINSTANCEUNIQUEMODIFIERINPUT'}


class Pssg:
    def __init__(self, src):
        self.src = src
        if src.read(0, 4) != b'PSSG':
            raise ValueError('not a PSSG file')
        _, nattr, nnode = struct.unpack('>III', src.read(4, 12))
        o, self.nodes, self.attrs = 16, {}, {}
        for _ in range(nnode):
            nid, ln = struct.unpack('>II', src.read(o, 8))
            self.nodes[nid] = src.read(o + 8, ln).decode()
            o += 8 + ln
            (na,) = struct.unpack('>I', src.read(o, 4))
            o += 4
            for _ in range(na):
                aid, ln = struct.unpack('>II', src.read(o, 8))
                self.attrs[aid] = src.read(o + 8, ln).decode()
                o += 8 + ln
        self.root = o

    def _node(self, o):
        nid, size, asize = struct.unpack('>III', self.src.read(o, 12))
        return self.nodes.get(nid), o + 12, o + 12 + asize, o + 8 + size

    def _attrs(self, start, end):
        raw, p, out = self.src.read(start, end - start), 0, {}
        while p < len(raw):
            aid, ln = struct.unpack_from('>II', raw, p)
            v = raw[p + 8:p + 8 + ln]
            if ln > 4 and struct.unpack_from('>I', v)[0] == ln - 4:
                v = v[4:].decode('latin1')
            elif ln == 4:
                v = struct.unpack('>I', v)[0]
            out[self.attrs.get(aid, aid)] = v
            p += 8 + ln
        return out

    def textures(self):
        """-> list of dicts: id, width, height, texelFormat, mips, offset, size (of the image data)."""
        out, stack, cur = [], [self.root], None
        while stack:
            o = stack.pop()
            name, astart, aend, end = self._node(o)
            if name in ('TEXTURE', 'CUBEMAPTEXTURE'):
                a = self._attrs(astart, aend)
                cur = dict(id=a.get('id', ''), width=a.get('width', 0), height=a.get('height', 0),
                           format=a.get('texelFormat', ''), mips=a.get('numberMipMapLevels', 0) + 1, offset=0, size=0)
                out.append(cur)
            elif name == 'TEXTUREIMAGEBLOCKDATA':
                if cur is not None and not cur['size']:
                    cur['offset'], cur['size'] = aend, end - aend
                continue
            if name is None or name in LEAVES:
                continue
            kids, p = [], aend
            while p + 12 <= end:
                nid, size, asize = struct.unpack('>III', self.src.read(p, 12))
                if nid not in self.nodes or p + 8 + size > end or asize > size:
                    break
                kids.append(p)
                p += 8 + size
            stack.extend(reversed(kids))
        return out
