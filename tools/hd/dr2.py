"""Textures of a DiRT Rally 2.0 location, read straight from the user's installation.

Nothing is extracted to disk except a small index (texture name -> place in the archive) kept in
the cache folder, so later runs do not walk the containers again.
"""
import io
import json
import os
import struct

from PIL import Image

from nefs import Nefs
from pssg import Pssg

# containers of a location that hold textures: terrain and road, objects, vegetation, grass
PACKS = ('tracksplit.pssg', 'patchup_ot.pssg', 'treestextures.pssg', 'ground_cover.pssg')
DXGI = {'dxt1': 71, 'dxt3': 74, 'dxt5': 77, 'bc7': 98}


def _dds(width, height, dxgi, data):
    pixel_format = struct.pack('<II4s20x', 32, 4, b'DX10')
    head = struct.pack('<4sIIIIIII44x', b'DDS ', 124, 0x1007, height, width, 0, 0, 1) + pixel_format
    return head + struct.pack('<I16x', 0x1000) + struct.pack('<IIIII', dxgi, 3, 0, 1, 0) + data


class Location:
    def __init__(self, dr2_dir, location, cache_dir):
        path = os.path.join(dr2_dir, 'locations', location + '.nefs')
        if not os.path.isfile(path):
            raise FileNotFoundError(f'{path}: location archive not found in the DiRT Rally 2.0 folder')
        self.archive = Nefs(path, os.path.join(dr2_dir, 'dirtrally2.exe'), os.path.join(cache_dir, 'dirtrally2.key'))
        self.files = {}
        stamp = f'{os.path.getsize(path)}:{int(os.path.getmtime(path))}'
        index_path = os.path.join(cache_dir, location + '.index.json')
        index = None
        if os.path.isfile(index_path):
            with open(index_path) as f:
                index = json.load(f)
            if index.get('stamp') != stamp:
                index = None
        if index is None:
            index = {'stamp': stamp, 'textures': {}}
            for pack in PACKS:
                for inner in sorted(self.archive.find('/' + pack), key=len)[:1]:
                    for t in Pssg(self.archive.open(inner)).textures():
                        if t['size'] and t['width'] > 4:
                            index['textures'].setdefault(t['id'].lower(), dict(t, pack=inner))
            os.makedirs(cache_dir, exist_ok=True)
            with open(index_path, 'w') as f:
                json.dump(index, f)
        self.textures = index['textures']

    def has(self, name):
        return name.lower() in self.textures

    def image(self, name):
        """The largest mip level as a PIL image (RGBA for block formats, L for 8-bit masks)."""
        t = self.textures[name.lower()]
        if t['pack'] not in self.files:
            self.files[t['pack']] = self.archive.open(t['pack'])
        w, h, fmt = t['width'], t['height'], t['format'].lower().replace('_srgb', '')
        if fmt == 'u8':
            return Image.frombytes('L', (w, h), self.files[t['pack']].read(t['offset'], w * h))
        if fmt == 'u8x4':
            return Image.frombytes('RGBA', (w, h), self.files[t['pack']].read(t['offset'], w * h * 4))
        if fmt not in DXGI:
            raise ValueError(f'{name}: texel format {t["format"]} is not supported')
        blocks = ((w + 3) // 4) * ((h + 3) // 4) * (8 if fmt == 'dxt1' else 16)
        im = Image.open(io.BytesIO(_dds(w, h, DXGI[fmt], self.files[t['pack']].read(t['offset'], blocks))))
        im.load()
        return im
