"""Builds HD track textures for CMR04 from the user's own DiRT Rally 2.0 installation.

  python tools/hd/build.py --dr2 "D:\\Games\\DiRT Rally 2.0" --game "D:\\Games\\CMR04" --map tools/hd/maps/spa.map
  options: --stage spa11 (only that stage)   --preview DIR (before/after sheets, nothing installed)
           --check DIR (small sheets of every rebuilt slot, to look over a whole country)
           --catalog ATLAS (with --preview: numbered sheet of the cut-outs of a DR2 foliage atlas)

Reads the stage's .TBF from the game, rebuilds the slots listed in the map file and writes the
result to <game>\\Rewind\\HD\\Data\\Tracks\\<country>\\<stage>.TBF, which CMR04 Rewind loads in
place of the original. The game's files are not modified and nothing from DR2 is copied as is.

Map file: one rule per line, the first matching rule wins.
  location <DR2 archive name>      stages <stage> ...      folder <Data\\Tracks subfolder>
  scale <n>                        (any rule may end with scale=<n> for its own)
  preset <name> <words>            (@<name> in a rule stands for those words)
  include <file>                   (rules of another file, e.g. the prefixes all countries share)
  as <folder> <stage> ...          (after including a country's map: use it for these stages
                                   instead, e.g. a test track that borrows that country's scenery)
  pool <name> <DR2 name pattern>..  (blend pool:<name> takes the texture of the pool closest in colour;
                                   a texture that does not repeat, or is a strip of several
                                   materials, is left out; !<pattern> leaves out the ones named)
  cutout <recipe ...>              (used in place of blend or canopy for cut-outs that are thin
                                   stalks standing on the bottom edge: grass cards)
  <slot pattern> keep
  <slot pattern> upscale
  <slot pattern> blend <DR2 colour map> [repeat=1] [crossover=0.4] [reach=<crossover>] [clean=1]
                       [strength=1] [relief=0.5]
  <slot pattern> blend carpet:<DR2 foliage atlas> [sprites=0,1,..] [leaf=10] + the blend options
  <slot pattern> impostor <DR2 lod sheet> [view=0] [rot=cw|ccw] [match=0.6]
  <slot pattern> canopy <DR2 foliage atlas> [sprites=0,1,..] [leaf=12] [density=1] [wood=0]
                        [pale=0] [crossover=1] [bark=<DR2 bark map>] [stalks=0]
                        (leaf: size of a cut-out in texels of the original, about 30-45 for a
                        whole DR2 branch; pale=0: white is snow or blossom, not boughs;
                        stalks=0: never the `cutout` recipe, whatever the picture looks like)
  <slot pattern> tufts <DR2 foliage atlas> [sprites=0,1,..] [size=0.25] [density=1] [match=1]
Requires: pip install pillow
"""
import argparse
import fnmatch
import hashlib
import io
import json
import os
import sys

from PIL import Image, ImageChops, ImageDraw, ImageFilter

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import plants
import recipes
from bigf import BigFile, dds_header, dds_info, write_bigfile
from dr2 import Location


class Map:
    def __init__(self, path):
        self.location, self.stages, self.folder, self.scale, self.rules = '', [], '', 4, []
        self.pools, self.cutout = {}, None
        self.presets = {}
        self.read(path)

    def read(self, path):
        presets = self.presets
        for n, line in enumerate(open(path, encoding='utf-8'), 1):
            words = line.split(';')[0].split()
            if not words:
                continue
            if words[0] == 'preset':
                presets[words[1]] = words[2:]
                continue
            if words[0] == 'include':
                self.read(os.path.join(os.path.dirname(path), words[1]))
                continue
            for w in words:
                if w.startswith('@') and w[1:] not in presets:
                    raise ValueError(f'{path}:{n}: preset {w[1:]} is not defined')
            words = [x for w in words for x in (presets[w[1:]] if w.startswith('@') else [w])]
            if words[0] in ('location', 'folder'):
                setattr(self, words[0], words[1])
            elif words[0] == 'pool':
                self.pools[words[1]] = [w.lower() for w in words[2:]]
            elif words[0] == 'cutout':
                self.cutout = (words[1], [w for w in words[2:] if '=' not in w],
                               dict(w.split('=', 1) for w in words[2:] if '=' in w), n)
            elif words[0] == 'stages':
                self.stages += words[1:]
            elif words[0] == 'as':  # the rules read so far, for other stages (a test track)
                self.folder, self.stages = words[1], words[2:]
            elif words[0] == 'scale':
                self.scale = int(words[1])
            elif len(words) >= 2 and words[1] in ('keep', 'upscale', 'blend', 'impostor', 'canopy', 'tufts'):
                args = [w for w in words[2:] if '=' not in w]
                opts = dict(w.split('=', 1) for w in words[2:] if '=' in w)
                self.rules.append((words[0].upper(), words[1], args, opts, len(self.rules) + 1))
            else:
                raise ValueError(f'{path}:{n}: unknown rule: {line.strip()}')

    def rule(self, slot):
        for pattern, recipe, args, opts, n in self.rules:
            if fnmatch.fnmatchcase(slot.upper(), pattern):
                return recipe, args, opts, n
        return 'keep', [], {}, 0


def _is_cutout(image):
    """Part of the picture is see-through. (A surface whose alpha only goes half-way down is not
    cut out: there the alpha says how wet or glossy it is.)"""
    if image.mode != 'RGBA':
        return False
    hist = image.getchannel('A').histogram()
    return sum(hist[:32]) > 0.25 * sum(hist) and sum(hist[240:]) > 0.02 * sum(hist)


def _gloss(alpha, size):
    """The alpha of a surface (wet patches, gloss), enlarged. CMR04 dithers it between two levels,
    texel by texel, for the blur of a CRT; enlarged as it is, a wet road would be covered in
    dots, so a dithered alpha is first turned into the smooth one it stands for."""
    jumps = ImageChops.difference(alpha, alpha.filter(ImageFilter.MedianFilter(3))).histogram()
    if sum(jumps[60:]) > 0.05 * sum(jumps):
        m = 3
        wide = Image.new('L', (alpha.size[0] + 2 * m, alpha.size[1] + 2 * m))
        for dx in (-alpha.size[0], 0, alpha.size[0]):
            for dy in (-alpha.size[1], 0, alpha.size[1]):
                wide.paste(alpha, (m + dx, m + dy))
        alpha = wide.filter(ImageFilter.GaussianBlur(1.0)).crop((m, m, m + alpha.size[0], m + alpha.size[1]))
    return alpha.resize(size, Image.BICUBIC)


def _is_stalks(image):
    """Thin strokes standing on the bottom edge: grass, reeds, dry stalks."""
    solid = image.getchannel('A').point(lambda v: 255 if v >= 128 else 0)
    w, h = solid.size
    cover = solid.histogram()[255]
    core = solid.filter(ImageFilter.MinFilter(5)).histogram()[255]
    band = max(1, h // 6)
    top, bottom = solid.crop((0, 0, w, band)).histogram()[255], solid.crop((0, h - band, w, h)).histogram()[255]
    if not (core < 0.2 * cover and bottom > 0.04 * w * band and bottom > 1.5 * top):
        return False
    # and the strokes are upright: a texel has one above it more often than one beside it
    # (the twigs and leaves of a bush go every way)
    above = ImageChops.multiply(solid, ImageChops.offset(solid, 0, 1)).histogram()[255]
    beside = ImageChops.multiply(solid, ImageChops.offset(solid, 1, 0)).histogram()[255]
    return above > 1.105 * beside


def _is_lines(image):
    """Line art (bare twigs, a net, single stalks): hardly any texel is part of a solid 2x2 block.
    A recipe that draws leaves has nothing to hold on to there."""
    solid = image.getchannel('A').point(lambda v: 255 if v >= 128 else 0)
    strip = plants._strip(image.getchannel('A'))
    if strip:
        solid.paste(0, (0, 0, strip, solid.size[1]))
    o, both, either = ImageChops.offset, ImageChops.multiply, ImageChops.lighter
    corner = both(both(solid, o(solid, -1, 0)), both(o(solid, 0, -1), o(solid, -1, -1)))
    block = either(either(corner, o(corner, 1, 0)), either(o(corner, 0, 1), o(corner, 1, 1)))
    return block.histogram()[255] < 0.5 * solid.histogram()[255]


def _coverage(alpha):
    h = alpha.histogram()
    return sum(h[128:]) / max(1, sum(h))


def _mips(image):
    """Mip chain with box filtering; cut-outs keep their coverage so plants do not thin out far away."""
    levels, cutout = [image], False
    if image.mode == 'RGBA':
        lo, hi = image.getchannel('A').getextrema()
        cutout = lo < 16 and hi > 240
    want = _coverage(image.getchannel('A')) if cutout else 0
    w, h = image.size
    while w > 1 or h > 1:
        w, h = max(1, w // 2), max(1, h // 2)
        level = image.resize((w, h), Image.BOX)
        if cutout:
            alpha, lo_s, hi_s = level.getchannel('A'), 1.0, 4.0
            for _ in range(8):
                mid = (lo_s + hi_s) / 2
                if _coverage(alpha.point(lambda v, s=mid: min(255, int(v * s)))) < want:
                    lo_s = mid
                else:
                    hi_s = mid
            level.putalpha(alpha.point(lambda v, s=hi_s: min(255, int(v * s))))
        levels.append(level)
    return levels


def encode_dds(image, template, holes=False):
    """DXT1 for opaque images, DXT5 with alpha, in a copy of the original texture's header.
    holes: DXT1 all the same, each texel there or not, black where it is not. That is what the
    original has in these slots, and the game also uses them on surfaces it draws without holes."""
    fourcc = 'DXT5' if image.mode == 'RGBA' and not holes else 'DXT1'
    levels, body = _mips(image), bytearray()
    for level in levels:
        w, h = level.size
        if w < 4 or h < 4:  # block formats store at least one 4x4 block
            level = level.resize((max(w, 4), max(h, 4)), Image.NEAREST)
        if holes:
            level.putalpha(level.getchannel('A').point(lambda v: 255 if v >= 128 else 0))
        buf = io.BytesIO()
        level.save(buf, 'DDS', pixel_format=fourcc)
        body += buf.getvalue()[128:]
    return dds_header(template, image.size[0], image.size[1], len(levels), fourcc) + bytes(body)


def decode_dds(blob):
    im = Image.open(io.BytesIO(blob))
    im.load()
    return im


def _material(image):
    """-> [r, g, b, seam, bands] of a DR2 texture. seam: how much more its opposite edges differ
    than neighbouring texels do (about 1 when it repeats, more for the atlas of an object).
    bands: how far the colour of a strip across it is from the whole (a road with its verges)."""
    rgb = image.convert('RGB')
    mean = rgb.resize((1, 1), Image.BOX).getpixel((0, 0))
    grey = rgb.convert('L').resize((256, 256), Image.BOX)
    seam = 0.0
    for dx, dy, size in ((1, 0, (256, 1)), (0, 1, (1, 256))):
        steps = ImageChops.difference(grey, ImageChops.offset(grey, dx, dy)).convert('F').resize(size, Image.BOX)
        steps = [steps.getpixel((i * dx, i * dy)) for i in range(256)]  # [0]: across the edge
        seam = max(seam, steps[0] / (sorted(steps[1:])[127] + 0.5))
    small, bands = rgb.resize((8, 8), Image.BOX), 0
    for strips in (small.resize((8, 1), Image.BOX), small.resize((1, 8), Image.BOX)):
        for i in range(8):
            px = strips.getpixel((i, 0) if strips.size[0] == 8 else (0, i))
            bands = max(bands, max(abs(a - b) for a, b in zip(px, mean)))
    return [*mean, round(seam, 2), bands]


class Builder:
    def __init__(self, map_file, dr2_dir, cache_dir):
        self.map = map_file
        self.location = Location(dr2_dir, map_file.location, cache_dir)
        self.done = {}     # (slot, hash of the original) -> new DDS or None
        self.sources = {}  # DR2 images used more than once
        self.stats = {}
        self.only = ''
        self.picks = {}    # pool -> {DR2 texture: slots it was chosen for}
        self.pools = {}    # pool -> its DR2 textures
        self.thumbs = None  # slot -> (recipe, small picture) when a check sheet is wanted
        self.means_path = os.path.join(cache_dir, map_file.location + '.materials.json')
        self.means = {}
        if os.path.isfile(self.means_path):
            with open(self.means_path) as f:
                self.means = json.load(f)

    def source(self, name, line):
        for candidate in (name, name + '.tga', name + '.TGA'):
            if self.location.has(candidate):
                if candidate not in self.sources:
                    self.sources[candidate] = self.location.image(candidate)
                return self.sources[candidate]
        raise KeyError(f'map line {line}: DR2 texture "{name}" not found in {self.map.location}')

    def pick(self, pool, orig, line):
        """The DR2 texture of a pool whose overall colour is closest to the slot's: grey for grey,
        tan for tan, green for green, so a slot gets the material it shows."""
        if pool not in self.map.pools:
            raise KeyError(f'map line {line}: pool "{pool}" is not defined')
        if pool not in self.pools:
            wanted = [g for g in self.map.pools[pool] if not g.startswith('!')]
            unwanted = [g[1:] for g in self.map.pools[pool] if g.startswith('!')]
            names = sorted(n for n in self.location.textures
                           if any(fnmatch.fnmatchcase(n.rsplit('.', 1)[0], g) for g in wanted)
                           and not any(fnmatch.fnmatchcase(n.rsplit('.', 1)[0], g) for g in unwanted))
            fresh = False
            for n in names:
                if n not in self.means:
                    self.means[n] = _material(self.location.image(n))
                    fresh = True
            if fresh:
                with open(self.means_path, 'w') as f:
                    json.dump(self.means, f)
            # what covers a surface: it repeats and it is one material from edge to edge
            self.pools[pool] = [n for n in names if self.means[n][3] <= 2.5 and self.means[n][4] <= 12]
            if not self.pools[pool]:
                raise KeyError(f'map line {line}: pool "{pool}" has no repeating DR2 texture in {self.map.location}')
        names = self.pools[pool]

        def signature(rgb):
            total = sum(rgb) + 1e-6
            return [c / total for c in rgb] + [total / 765]
        want = signature(orig.convert('RGB').resize((1, 1), Image.BOX).getpixel((0, 0)))

        def distance(n):
            have = signature(self.means[n][:3])
            return 3 * sum(abs(a - b) for a, b in zip(want[:3], have[:3])) + 0.35 * abs(want[3] - have[3])
        return min(names, key=distance)

    def sprites(self, name, line):
        """The cut-outs of a DR2 foliage atlas, largest first (the numbers --catalog shows)."""
        if ('sprites', name) not in self.sources:
            atlas = self.source(name, line).convert('RGBA')
            self.sources[('sprites', name)] = [atlas.crop(box) for box in plants.find_sprites(atlas)]
        return self.sources[('sprites', name)]

    def catalog(self, name, out_dir):
        cuts = self.sprites(name, 0)
        side, cols = 200, 8
        sheet = Image.new('RGB', (cols * side, ((len(cuts) + cols - 1) // cols) * (side + 14)), (28, 28, 28))
        draw = ImageDraw.Draw(sheet)
        for i, cut in enumerate(cuts):
            x, y = (i % cols) * side, (i // cols) * (side + 14)
            thumb = cut.copy()
            thumb.thumbnail((side - 4, side - 4), Image.LANCZOS)
            sheet.paste(_flat(thumb, max(thumb.size)), (x, y + 13))
            draw.text((x + 2, y + 1), f'{i}  {cut.size[0]}x{cut.size[1]}', fill=(255, 255, 0))
        os.makedirs(out_dir, exist_ok=True)
        sheet.save(os.path.join(out_dir, f'catalog_{name}.png'))
        return len(cuts)

    def convert(self, slot, blob):
        """-> (new DDS or None to keep the original, recipe name, new image or None)"""
        recipe, args, opts, line = self.map.rule(slot)
        whiten = opts.get('whiten')  # kept when the recipe is changed below
        if self.only and not any(fnmatch.fnmatchcase(slot.upper(), o) for o in self.only.split(',')):
            recipe = 'keep'
        key = (slot, hashlib.sha1(blob).hexdigest())
        if key in self.done:
            return self.done[key]
        result = (None, 'keep', None)
        if recipe != 'keep':
            orig = decode_dds(blob)
            has_alpha, holes = dds_info(blob)[3] != 'DXT1', False
            if not has_alpha and orig.convert('RGBA').getchannel('A').getextrema()[0] < 128:
                # a DXT1 texture can have holes as well: railings, people, the stays of a lamp
                orig, holes = orig.convert('RGBA'), True
                if orig.getchannel('A').getextrema()[1] < 128:  # nothing but a hole: a wall nobody is to see
                    self.done[key] = result
                    return result
            if recipe in ('blend', 'canopy') and (has_alpha or holes and recipe == 'blend') and _is_cutout(orig):
                if self.map.cutout and opts.get('stalks', '1') != '0' and _is_stalks(orig):
                    recipe, args, opts, line = self.map.cutout  # a card of stalks, whatever its name says
                elif recipe == 'blend' or _is_lines(orig):
                    recipe, args, opts = 'upscale', [], {'scale': '2'}  # an object cut out of a surface, or twigs
            scale = int(opts.get('scale', self.map.scale))
            if recipe == 'blend' and args[0].startswith('pool:'):
                pool = args[0][5:]
                args = [self.pick(pool, orig, line).rsplit('.', 1)[0]]
                self.picks.setdefault(pool, {}).setdefault(args[0], []).append(slot)
            if recipe == 'blend' and args[0].startswith('carpet:'):
                # foliage seen from above: a carpet of DR2 leaf clusters as the material
                cuts = self.sprites(args[0][7:], line)
                picked = [cuts[int(i)] for i in opts['sprites'].split(',')] if 'sprites' in opts else cuts[:6]
                side, leaf = max(orig.size) * scale, float(opts.get('leaf', 10)) * scale
                tile_key = ('carpet', args[0], opts.get('sprites', ''), side, leaf)
                if tile_key not in self.sources:
                    self.sources[tile_key] = plants.carpet(picked, leaf, side)
                colour, normal = self.sources[tile_key], None
            elif recipe == 'blend':
                colour = self.source(args[0], line)
                normal = args[0][:-2] + '_n' if args[0].endswith('_d') else ''
                normal = self.source(normal, line) if normal and (self.location.has(normal + '.tga')) else None
            if holes and recipe in ('blend', 'upscale'):  # black, under the holes, would darken their edges
                solid = orig.getchannel('A')
                orig = recipes._bleed(orig.convert('RGB'), solid, 2).convert('RGBA')
                orig.putalpha(solid)
            if recipe == 'blend':
                new = recipes.blend(orig.convert('RGB'), scale, colour, normal, float(opts.get('repeat', 1)),
                                    float(opts.get('crossover', 0.4)), float(opts.get('strength', 1)),
                                    float(opts.get('relief', 0.5)), float(opts.get('reach', 0)), opts.get('clean', '0') == '1')
                if has_alpha:  # the slot's own alpha (gloss or cut-out) is kept
                    new = new.convert('RGBA')
                    new.putalpha(_gloss(orig.convert('RGBA').getchannel('A'), new.size))
                elif holes:
                    new = new.convert('RGBA')
                    new.putalpha(orig.getchannel('A').resize(new.size, Image.LANCZOS))
            elif recipe in ('canopy', 'tufts'):
                cuts = self.sprites(args[0], line)
                picked = [cuts[int(i)] for i in opts['sprites'].split(',')] if 'sprites' in opts else cuts[:6]
                if recipe == 'tufts':
                    new = plants.tufts(orig.convert('RGBA'), scale, picked, float(opts.get('size', 0.25)),
                                       float(opts.get('density', 1)), float(opts.get('match', 1)),
                                       int(hashlib.sha1(slot.encode()).hexdigest()[:6], 16))
                else:
                    new = plants.canopy(orig.convert('RGBA'), scale, picked, float(opts.get('leaf', 12)) * scale,
                                        self.source(opts['bark'], line) if 'bark' in opts else None,
                                        float(opts.get('density', 1)), opts.get('wood', '1') == '1',
                                        float(opts.get('crossover', 1)), int(hashlib.sha1(slot.encode()).hexdigest()[:6], 16),
                                        opts.get('pale', '1') == '1')
            elif recipe == 'impostor':
                lit = args[0][:-2] + '_tn' if args[0].endswith('_d') else ''
                lit = self.source(lit, line) if lit and self.location.has(lit + '.tga') else None
                new = recipes.impostor(orig.convert('RGBA'), scale, self.source(args[0], line), lit, int(opts.get('view', 0)),
                                       opts.get('rot', ''), float(opts.get('match', 0.6)))
            else:
                new = recipes.upscale(orig.convert('RGBA') if has_alpha or holes else orig.convert('RGB'), scale)
            if new is not None and recipe in ('canopy', 'tufts', 'impostor') and \
                    _coverage(new.getchannel('A')) < 0.4 * _coverage(orig.convert('RGBA').getchannel('A')):
                # the plant recipe lost most of the picture (not a plant after all): enlarge it instead
                recipe, scale = 'upscale', 2
                new = recipes.upscale(orig.convert('RGBA'), scale)
            if new is not None and whiten in ('v', 'h'):
                new = recipes.whiten(new, max(1, new.size[0] // orig.size[0]), whiten)
            if new is not None:
                result = (encode_dds(new, blob, holes and recipe in ('blend', 'upscale')), recipe, new)
                if self.thumbs is not None and recipe != 'upscale':
                    self.thumbs[slot] = (recipe, _flat(new, 92))
        self.done[key] = result
        return result

    def stage(self, game_dir, stage, preview=None):
        rel = os.path.join('Data', 'Tracks', self.map.folder, stage + '.TBF')
        src = BigFile(os.path.join(game_dir, rel))
        entries, changed, shots = [], 0, []
        for name, blob in src.entries:
            slot = name.rsplit('.', 1)[0]
            new, recipe, image = self.convert(slot, blob)
            self.stats[recipe] = self.stats.get(recipe, 0) + 1
            entries.append((name, new if new else blob))
            if new:
                changed += 1
                shots.append((slot, recipe, decode_dds(blob), image))
        if preview:
            _preview(shots, os.path.join(preview, stage))
            return changed, len(entries), None
        out = os.path.join(game_dir, 'Rewind', 'HD', rel)
        os.makedirs(os.path.dirname(out), exist_ok=True)
        write_bigfile(out, entries, src.signature, src.align)
        return changed, len(entries), out


def _flat(im, side):
    if im.mode == 'RGBA':
        back = Image.new('RGB', im.size, (255, 0, 255))
        back.paste(im, mask=im.getchannel('A').point(lambda v: 255 if v > 127 else 0))
        im = back
    im = im.convert('RGB')
    return im.resize((max(1, side * im.size[0] // max(im.size)), max(1, side * im.size[1] // max(im.size))), Image.LANCZOS)


def _preview(shots, prefix, side=320, cols=3, per_sheet=12):
    """Before/after pairs; each texture is shown at the same on-screen size."""
    os.makedirs(os.path.dirname(prefix), exist_ok=True)
    for page in range(0, len(shots), per_sheet):
        part = shots[page:page + per_sheet]
        rows = (len(part) + cols - 1) // cols
        sheet = Image.new('RGB', (cols * (2 * side + 12), rows * (side + 16)), (28, 28, 28))
        draw = ImageDraw.Draw(sheet)
        for i, (slot, recipe, before, after) in enumerate(part):
            x, y = (i % cols) * (2 * side + 12), (i // cols) * (side + 16)
            # the original as the game shows it: enlarged with bilinear filtering
            sheet.paste(_flat(before, side) if max(before.size) >= side else
                        _flat(before.resize((before.size[0] * 4, before.size[1] * 4), Image.BILINEAR), side), (x, y + 14))
            sheet.paste(_flat(after, side), (x + side + 2, y + 14))
            draw.text((x + 2, y + 1), f'{slot}  {before.size[0]}x{before.size[1]} -> {after.size[0]}x{after.size[1]}  {recipe}',
                      fill=(255, 255, 0))
        sheet.save(f'{prefix}_{page // per_sheet + 1}.png')


def _check_sheets(thumbs, prefix, cell=95):
    """Every rebuilt slot of a country, small, to spot a wrong material or a broken plant."""
    os.makedirs(os.path.dirname(prefix) or '.', exist_ok=True)
    names, cols = sorted(thumbs), 1900 // cell
    per = cols * (1400 // (cell + 11))
    colours = {'blend': (255, 255, 0), 'canopy': (120, 255, 120), 'tufts': (120, 220, 255)}
    for page in range(0, len(names), per):
        part = names[page:page + per]
        sheet = Image.new('RGB', (cols * cell, ((len(part) + cols - 1) // cols) * (cell + 11)), (28, 28, 28))
        draw = ImageDraw.Draw(sheet)
        for i, n in enumerate(part):
            x, y = (i % cols) * cell, (i // cols) * (cell + 11)
            sheet.paste(thumbs[n][1], (x, y + 10))
            draw.text((x + 1, y - 1), n[:cell // 6], fill=colours.get(thumbs[n][0], (255, 255, 255)))
        sheet.save(f'{prefix}_{page // per}.png')
    return (len(names) + per - 1) // per


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--dr2', required=True, help='DiRT Rally 2.0 folder (where dirtrally2.exe is)')
    ap.add_argument('--game', required=True, help='Colin McRae Rally 04 folder')
    ap.add_argument('--map', required=True)
    ap.add_argument('--stage')
    ap.add_argument('--preview')
    ap.add_argument('--check', help='folder for small sheets of every rebuilt slot')
    ap.add_argument('--catalog', action='append')
    ap.add_argument('--only', help='slot patterns separated by commas: rebuild only these (for previews)')
    ap.add_argument('--cache', default=os.path.join(os.environ.get('LOCALAPPDATA', '.'), 'CMR04Rewind', 'cache'))
    a = ap.parse_args()
    builder = Builder(Map(a.map), a.dr2, a.cache)
    if a.catalog:
        for name in a.catalog:
            print(f'{name}: {builder.catalog(name, a.preview or ".")} cut-outs')
        return
    builder.only = (a.only or '').upper()
    if a.check:
        builder.thumbs = {}
    for stage in ([a.stage] if a.stage else builder.map.stages):
        changed, total, out = builder.stage(a.game, stage, a.preview)
        size = f', {os.path.getsize(out) / 1e6:.0f} MB -> {out}' if out else ''
        print(f'{stage}: {changed} of {total} textures rebuilt{size}')
    print('recipes used:', ', '.join(f'{k} {v}' for k, v in sorted(builder.stats.items())))
    if a.check:
        name = os.path.splitext(os.path.basename(a.map))[0]
        print(_check_sheets(builder.thumbs, os.path.join(a.check, name)), 'check sheets in', a.check)
    for pool, chosen in sorted(builder.picks.items()):
        print(f'pool {pool}:', ', '.join(f'{name} x{len(slots)}' for name, slots in sorted(chosen.items(), key=lambda c: -len(c[1]))))


if __name__ == '__main__':
    main()
