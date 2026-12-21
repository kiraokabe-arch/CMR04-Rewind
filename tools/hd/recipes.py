"""How a CMR04 texture slot is rebuilt from DiRT Rally 2.0 material. Pillow only.

blend     surfaces (road, ground, rock, walls): the slot keeps its own layout and colours below
          a crossover frequency and takes everything finer from a DR2 tile, so painted lines,
          manholes and the transitions between ground types stay where the track mesh expects them.
impostor  whole plants: one view of a DR2 tree or bush impostor sheet, fitted to the outline
          of the original billboard.
upscale   plain enlargement (cut-outs get a cleaner edge).
"""
import math

from PIL import Image, ImageChops, ImageFilter, ImageMath, ImageStat

LANCZOS = Image.LANCZOS


def _math(fn, **bands):
    """fn(args) on float operands -> an 8-bit band, clipped."""
    def run(a):
        f = {k: a['float'](a[k]) for k in bands}
        return a['convert'](a['min'](a['max'](fn(f), 0), 255), 'L')
    return ImageMath.lambda_eval(run, **bands)


def _wrap_pad(im, m):
    w, h = im.size
    out = Image.new(im.mode, (w + 2 * m, h + 2 * m))
    for dx in (-w, 0, w):
        for dy in (-h, 0, h):
            out.paste(im, (m + dx, m + dy))
    return out


def _blur_wrap(im, sigma):
    m = min(int(math.ceil(sigma * 3)) + 1, min(im.size))
    return _wrap_pad(im, m).filter(ImageFilter.GaussianBlur(sigma)).crop((m, m, m + im.size[0], m + im.size[1]))


def _upscale_wrap(im, scale, m=6):
    """Enlarges a tiling texture so that its opposite edges still match."""
    w, h = im.size
    big = _wrap_pad(im, m).resize(((w + 2 * m) * scale, (h + 2 * m) * scale), LANCZOS)
    return big.crop((m * scale, m * scale, (m + w) * scale, (m + h) * scale))


def _tile(src, size, repeat):
    """The whole DR2 tile, repeated `repeat` times along the longer side of the slot, so every
    slot that uses it lines up with its neighbours."""
    w, h = size
    period = max(4, round(max(w, h) / repeat))
    cell = src.resize((period, max(4, round(period * src.size[1] / src.size[0]))), LANCZOS)
    out = Image.new(src.mode, size)
    for x in range(0, w, cell.size[0]):
        for y in range(0, h, cell.size[1]):
            out.paste(cell, (x, y))
    return out


def _relief(tile, normal, amount):
    """DR2 colour maps carry no lighting: darken the steep parts of the normal map (sun overhead)."""
    r, g = normal.split()[:2]
    shade = ImageMath.lambda_eval(
        lambda a: 1 - amount * a['min'](
            3 * (((a['float'](a['r']) - 127.5) / 127.5) ** 2 + ((a['float'](a['g']) - 127.5) / 127.5) ** 2), 1), r=r, g=g)
    return Image.merge('RGB', [_math(lambda f: f['c'] * f['s'], c=c, s=shade) for c in tile.split()])


def blend(orig, scale, tile_src, normal_src=None, repeat=1.0, crossover=0.4, strength=1.0, relief=0.5, reach=0.0,
          clean=False):
    """orig: RGB slot. crossover: in texels of the original; below it the slot, above it DR2.
    reach: how large the DR2 structures let through are, in texels (default: the crossover, so
    only what is finer than the original). With a larger reach the stones, cracks and tufts of
    the DR2 tile show at their own size, over the layout and the colours of the slot.
    clean: drop the single-texel noise of the original first (its edges stay), so the grain of
    the result is DR2's and not the two on top of each other."""
    size = (orig.size[0] * scale, orig.size[1] * scale)
    tile = _tile(tile_src.convert('RGB'), size, repeat)
    if normal_src is not None and relief > 0:
        tile = _relief(tile, _tile(normal_src.convert('RGB'), size, repeat), relief)
    if clean:
        plain = _wrap_pad(orig, 2).filter(ImageFilter.MedianFilter(3)).crop((2, 2, 2 + orig.size[0], 2 + orig.size[1]))
        before, after = ImageStat.Stat(orig).mean, ImageStat.Stat(plain).mean
        # where the single texels carry the light of the slot (glints on wet tarmac, frost)
        # they are no noise: taking them out would leave it dark and blotchy
        if abs(sum(after) - sum(before)) <= 0.08 * sum(before):
            orig = plain
    sigma = max(crossover * scale * 0.75, 0.5)
    base = _blur_wrap(_upscale_wrap(orig, scale), sigma)
    low = _blur_wrap(tile, max(reach * scale * 0.75, sigma))
    out = []
    for b, t, l in zip(base.split(), tile.split(), low.split()):
        out.append(ImageMath.lambda_eval(
            lambda a: a['convert'](a['min'](a['max'](_apply(a, strength), 0), 255), 'L'), b=b, t=t, l=l))
    return Image.merge('RGB', out)


def _apply(a, strength):
    """The slot times how much lighter or darker the DR2 tile is than its surroundings. What the
    tile adds to a pale surface (snow, limestone, concrete, painted lines) is fitted into the
    room left below white, so highlights do not burn out and the slot keeps its own brightness."""
    # a stone or a crack is at most this much lighter or darker than the surface around it:
    # without the limit, pale pebbles on a dark wet road turn into white specks
    ratio = a['min'](a['max'](1 + strength * (a['float'](a['t']) / (a['float'](a['l']) + 1) - 1), 0.4), 1.8)
    base = a['float'](a['b'])
    more, room = a['max'](base * (ratio - 1), 0), 256 - base
    return base * a['min'](ratio, 1) + more * room / (room + more)


def _bleed(rgb, alpha, sigma=6):
    """Fills the colour under transparent texels with the colour next to them (no dark fringes)."""
    mean = tuple(int(v) for v in ImageStat.Stat(rgb, alpha).mean) if alpha.getextrema()[1] else (0, 0, 0)
    a3 = Image.merge('RGB', (alpha,) * 3)
    pm = ImageChops.multiply(rgb, a3).filter(ImageFilter.GaussianBlur(sigma))
    ab = alpha.filter(ImageFilter.GaussianBlur(sigma))
    fill = Image.merge('RGB', [_math(lambda f: f['p'] * 255 / (f['a'] + 0.5), p=p, a=ab) for p in pm.split()])
    fill = Image.composite(fill, Image.new('RGB', rgb.size, mean), ab.point(lambda v: 255 if v > 2 else 0))
    return Image.composite(rgb, fill, alpha.point(lambda v: 255 if v > 8 else 0))


def _bbox(alpha, threshold=40):
    return alpha.point(lambda v: 255 if v >= threshold else 0).getbbox()


def _lit(plant, normals):
    """DR2 impostors are unlit colour: light them from above and slightly in front, as CMR04's
    photographed billboards are. normals: the *_lod_tn view (x, y down, z, occlusion)."""
    r, g, b, occ = normals.split()
    shade = ImageMath.lambda_eval(
        lambda a: (0.55 + 0.75 * a['max'](
            (-0.35 * (a['float'](a['r']) - 127.5) - 0.75 * (a['float'](a['g']) - 127.5) + 0.55 * (a['float'](a['b']) - 127.5)) / 127.5,
            0)) * (0.5 + a['float'](a['o']) / 510), r=r, g=g, b=b, o=occ)
    rgb = Image.merge('RGB', [_math(lambda f: f['c'] * f['s'], c=c, s=shade) for c in plant.split()[:3]])
    rgb.putalpha(plant.getchannel('A'))
    return rgb


def impostor(orig, scale, sheet, normal_sheet=None, view=0, rot='', match=0.6):
    """orig: RGBA billboard. sheet: DR2 *_lod_d strip of square views. rot: '', 'cw' or 'ccw'
    (some CMR04 billboards are stored lying on their side)."""
    size = (orig.size[0] * scale, orig.size[1] * scale)
    cell = sheet.size[1]
    plant = sheet.convert('RGBA').crop((view * cell, 0, (view + 1) * cell, cell))
    if normal_sheet is not None and normal_sheet.size == sheet.size:
        plant = _lit(plant, normal_sheet.convert('RGBA').crop((view * cell, 0, (view + 1) * cell, cell)))
    if rot:
        plant = plant.transpose(Image.ROTATE_270 if rot == 'cw' else Image.ROTATE_90)
    src_box, dst_box = _bbox(plant.getchannel('A')), _bbox(orig.getchannel('A'))
    if not src_box or not dst_box:
        return None
    dst = tuple(v * scale for v in dst_box)
    plant = plant.crop(src_box).resize((dst[2] - dst[0], dst[3] - dst[1]), LANCZOS)
    rgb, alpha = plant.convert('RGB'), plant.getchannel('A')
    if match > 0:  # pull the foliage towards the colour of the original
        want = ImageStat.Stat(orig.convert('RGB'), orig.getchannel('A').point(lambda v: 255 if v > 127 else 0)).mean
        have = ImageStat.Stat(rgb, alpha.point(lambda v: 255 if v > 127 else 0)).mean
        gains = [min(2.0, max(0.5, 1 + match * (w / max(h, 1) - 1))) for w, h in zip(want, have)]
        rgb = Image.merge('RGB', [c.point(lambda v, g=g: min(255, int(v * g))) for c, g in zip(rgb.split(), gains)])
    out_a = Image.new('L', size, 0)
    out_a.paste(alpha, dst[:2])
    out_rgb = Image.new('RGB', size, 0)
    out_rgb.paste(rgb, dst[:2])
    out = _bleed(out_rgb, out_a).convert('RGBA')
    out.putalpha(out_a)
    return out


def upscale(orig, scale):
    size = (orig.size[0] * scale, orig.size[1] * scale)
    crisp = ImageFilter.UnsharpMask(radius=scale * 0.7, percent=70, threshold=2)  # what the enlargement softened
    if orig.mode != 'RGBA':
        return orig.resize(size, LANCZOS).filter(crisp)
    alpha = orig.getchannel('A').resize(size, LANCZOS)
    lo, hi = orig.getchannel('A').getextrema()
    if lo < 16 and hi > 240:  # cut-out: steepen the edge the enlargement has blurred
        alpha = alpha.point(lambda v: max(0, min(255, int((v - 127.5) * 2.5 + 127.5))))
    out = _bleed(orig.convert('RGB').resize(size, LANCZOS).filter(crisp), alpha).convert('RGBA')
    out.putalpha(alpha)
    return out


PALE_BARK = (206, 201, 190)  # the trunk of a gum tree in CMR04's Australia


def _shifted(mask, dx, dy):
    out = Image.new('L', mask.size, 0)
    out.paste(mask, (dx, dy))
    return out


def _open_line(mask, rx, ry):
    """Keeps the parts of a mask at least 2r+1 texels long along x (rx) or y (ry)."""
    steps = [(d, 0) for d in range(-rx, rx + 1)] if rx else [(0, d) for d in range(-ry, ry + 1)]
    core = mask
    for dx, dy in steps:
        core = ImageChops.darker(core, _shifted(mask, dx, dy))
    grown = core
    for dx, dy in steps:
        grown = ImageChops.lighter(grown, _shifted(core, dx, dy))
    return grown


def whiten(image, scale, along='v'):
    """Nearly black wood (the burnt trees of the 2004 game) made pale like the gum trees around
    it. The grain and the light and shade of the trunk stay; leaves and embers are left alone.
    along: which way the trunks run in the picture, 'v' or 'h' (a far tree drawn on its side)."""
    rgb, alpha = image.convert('RGB'), image.getchannel('A')
    r, g, b = rgb.split()
    green = ImageMath.lambda_eval(lambda a: a['convert']((a['g'] * 100 > a['max'](a['r'], a['b']) * 108) * 255, 'L'), r=r, g=g, b=b)
    wood = ImageMath.lambda_eval(
        lambda a: a['convert'](((a['r'] + a['g'] + a['b'] < 165) & (a['gr'] == 0) & (a['al'] > 127)
                                & ((a['max'](a['r'], a['b']) - a['min'](a['g'], a['b'])) * 100 < a['max'](a['r'], a['b']) * 40 + 1200)) * 255, 'L'),
        r=r, g=g, b=b, gr=green, al=alpha)  # charcoal is grey; earth and dead leaves are brown
    brown = ImageMath.lambda_eval(lambda a: a['convert'](((a['r'] - a['b']) * 100 > a['r'] * 30 + 800) * 255, 'L'), r=r, b=b)
    # charcoal has light flecks: close them, so the trunk is one piece
    k = 2 * (scale // 2) + 1
    wood = wood.filter(ImageFilter.MaxFilter(k)).filter(ImageFilter.MinFilter(k)).filter(ImageFilter.MedianFilter(k))
    # a trunk is long; dark gaps between the leaves and dark ground are not, along the trunks
    reach = 3 * scale
    wood = _open_line(wood, reach, 0) if along == 'h' else _open_line(wood, 0, reach)
    wood = ImageChops.multiply(wood, ImageChops.invert(ImageChops.lighter(green, brown)))
    wood = ImageChops.multiply(wood, alpha.point(lambda v: 255 if v > 127 else 0))
    lum = rgb.convert('L')
    grain = ImageChops.subtract(lum, lum.filter(ImageFilter.GaussianBlur(scale * 1.5 + 0.5)), 1, 128)
    # the light on the trunk: how much lighter or darker the wood is here than on average
    mean = ImageStat.Stat(lum, wood).mean[0] if wood.getextrema()[1] else 1
    shade = lum.filter(ImageFilter.GaussianBlur(scale * 4 + 1))
    pale = [ImageMath.lambda_eval(lambda a, c=c: a['convert'](
        a['min'](a['max'](c * a['min'](a['max'](0.72 + 0.28 * a['float'](a['s']) / max(mean, 1.0), 0.72), 1.12)
                          + (a['float'](a['gr']) - 128) * 0.9, 0), 255), 'L'), s=shade, gr=grain) for c in PALE_BARK]
    out = Image.composite(Image.merge('RGB', pale), rgb, wood.filter(ImageFilter.GaussianBlur(max(0.6, scale * 0.35)))).convert('RGBA')
    out.putalpha(alpha)
    return out
