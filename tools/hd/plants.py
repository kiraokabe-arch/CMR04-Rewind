"""Plants rebuilt from DiRT Rally 2.0 foliage.

CMR04 plant textures are 1-bit cut-outs drawn for the blur of a CRT: enlarging them only makes
bigger steps. Here a plant keeps what ties it to its meshes and to the look of the game, its
shape down to a couple of texels and where it is light or dark, and everything finer, the edge
and the leaves inside, comes from DR2 cut-outs (leaf clusters, fronds, tufts).

canopy  leafy plants: DR2 leaf clusters drawn whole wherever the original has leaves
tufts   grass cards: DR2 tufts standing on the bottom edge, as many as the original covers
carpet  foliage seen from above (ground tiles of scrub): a material for recipes.blend
"""
from PIL import Image, ImageChops, ImageFilter, ImageMath

from recipes import LANCZOS, _bbox, _bleed, blend


def find_sprites(atlas, grid=8):
    """Boxes of the separate cut-outs of a DR2 foliage atlas, largest first."""
    alpha = atlas.getchannel('A')
    small = alpha.resize((max(1, alpha.size[0] // grid), max(1, alpha.size[1] // grid)), Image.BOX)
    w, h = small.size
    solid = [v > 12 for v in small.getdata()]
    found = []
    for start in range(w * h):
        if not solid[start]:
            continue
        solid[start] = False
        stack, count, box = [start], 0, [w, h, 0, 0]
        while stack:
            p = stack.pop()
            x, y = p % w, p // w
            count += 1
            box = [min(box[0], x), min(box[1], y), max(box[2], x), max(box[3], y)]
            for nx in (x - 1, x, x + 1):
                for ny in (y - 1, y, y + 1):
                    if 0 <= nx < w and 0 <= ny < h and solid[ny * w + nx]:
                        solid[ny * w + nx] = False
                        stack.append(ny * w + nx)
        found.append((count, (box[0] * grid, box[1] * grid, (box[2] + 1) * grid, (box[3] + 1) * grid)))
    found.sort(key=lambda f: -f[0])
    return [box for count, box in found if count >= 6]


def _strip(alpha):
    """Width of the bark strip some branch cards keep along their left edge."""
    w, h = alpha.size
    px, x = alpha.load(), 0
    while x < w * 0.6 and all(px[x, y] > 200 for y in range(h)):
        x += 1
    return x if 0 < x < w * 0.6 and any(px[x, y] < 128 for y in range(h)) else 0


def _rng(seed):
    state = [(seed * 2654435761) % 2 ** 32 or 1]

    def rand():
        s = state[0]
        s ^= (s << 13) & 0xffffffff
        s ^= s >> 17
        s ^= (s << 5) & 0xffffffff
        state[0] = s
        return s / 2 ** 32
    return rand


def _over(layer, sprite, x, y):
    box = (max(0, x), max(0, y), min(layer.size[0], x + sprite.size[0]), min(layer.size[1], y + sprite.size[1]))
    if box[0] < box[2] and box[1] < box[3]:
        layer.alpha_composite(sprite.crop((box[0] - x, box[1] - y, box[2] - x, box[3] - y)), (box[0], box[1]))


def _shaded(sprite, factor):
    r, g, b, a = sprite.split()
    return Image.merge('RGBA', [c.point(lambda v: int(v * factor)) for c in (r, g, b)] + [a])


def _covered(alpha):
    hist = alpha.histogram()
    return sum(hist[128:]) / max(1, sum(hist))


def canopy(orig, scale, sprites, leaf_px, bark=None, density=1.0, wood=True, crossover=1.0, seed=1, pale=True):
    """orig: RGBA plant card or billboard. sprites: RGBA cut-outs of DR2 foliage, drawn about
    leaf_px large wherever the original has leaves; a cut-out is drawn whole or not at all, so
    the outline is made of leaves. Light and shade follow the original down to `crossover`
    texels. wood: nearly black parts (trunk, stems) are kept, smoothed, under the leaves.
    pale: so are white and pale grey ones (the trunk and boughs of a birch or a gum tree)."""
    w0, h0 = orig.size
    W, H = w0 * scale, h0 * scale
    rgb0, a0 = orig.convert('RGB'), orig.getchannel('A')
    strip = _strip(a0)
    leaf0, dark0, pale0 = Image.new('L', (w0, h0), 0), Image.new('L', (w0, h0), 0), Image.new('L', (w0, h0), 0)
    lp, dp, pp = leaf0.load(), dark0.load(), pale0.load()
    for i, ((r, g, b), a) in enumerate(zip(rgb0.getdata(), a0.getdata())):
        x, y = i % w0, i // w0
        if a < 128 or x < strip:
            continue
        if wood and r + g + b < 150 and g < max(r, b) * 1.15:
            dp[x, y] = 255
        elif pale and r + g + b > 330 and max(r, g, b) - min(r, g, b) < 0.22 * max(r, g, b) and g <= max(r, b) * 1.04:
            pp[x, y] = 255
        else:
            lp[x, y] = 255
    # a pale texel or two on their own are light on a leaf; three together are a bough
    bough0 = ImageChops.multiply(pale0, pale0.filter(ImageFilter.BoxBlur(1)).point(lambda v: 255 if v > 80 else 0))
    leaf0 = ImageChops.lighter(leaf0, ImageChops.subtract(pale0, bough0))
    # nearly black texels (trunk, stems, deep shade) are drawn as they are, smoothed, under the
    # leaves; those next to leaves get leaves over them as well, so only bare wood stays visible
    wood0 = ImageChops.lighter(dark0, bough0)
    leaf0 = ImageChops.lighter(leaf0, ImageChops.multiply(dark0, leaf0.filter(ImageFilter.MaxFilter(5))))
    up = _bleed(rgb0, a0.point(lambda v: 255 if v >= 128 else 0), 2).resize((W, H), LANCZOS)
    shape = leaf0.resize((W, H), Image.BICUBIC).filter(ImageFilter.GaussianBlur(scale * 0.7))
    stems = wood0.resize((W, H), Image.BICUBIC).filter(ImageFilter.GaussianBlur(scale * 0.45))
    stems = stems.point(lambda v: max(0, min(255, int((v - 127.5) * 4 + 127.5))))

    layer = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    trunk = up.convert('RGBA')
    trunk.putalpha(stems)
    layer.alpha_composite(trunk)

    rand = _rng(seed)
    ready = []
    for s in sprites:
        k = leaf_px / max(s.size)
        ready.append(s.resize((max(2, round(s.size[0] * k)), max(2, round(s.size[1] * k))), LANCZOS))
    # two layers of clusters: a dense dark one well inside the outline (the shaded inside of the
    # plant, so no sky shows where the original was solid), then the lit ones up to the outline
    deep_px = shape.filter(ImageFilter.GaussianBlur(leaf_px * 0.15)).load()
    shape_px = shape.load()
    for inside, level, dark, lit, step in ((deep_px, 215, 0.42, 0.6, leaf_px * 0.26), (shape_px, 140, 0.62, 1.0, leaf_px * 0.36)):
        step, spots = max(3.0, step / max(density, 0.05)), []
        y = step / 2
        while y < H:
            x = step / 2
            while x < W:
                px, py = x + (rand() - 0.5) * step, y + (rand() - 0.5) * step
                if strip * scale <= px < W and 0 <= py < H and inside[int(px), int(py)] > level:
                    spots.append((px, py))
                x += step
            y += step
        keys = [rand() for _ in spots]
        for n, i in enumerate(sorted(range(len(spots)), key=keys.__getitem__)):
            s = ready[int(rand() * len(ready)) % len(ready)]
            if rand() < 0.5:
                s = s.transpose(Image.FLIP_LEFT_RIGHT)
            k = 0.8 + 0.4 * rand()
            s = s.resize((max(2, round(s.size[0] * k)), max(2, round(s.size[1] * k))), LANCZOS)
            s = _shaded(s.rotate(rand() * 360, Image.BICUBIC, expand=True), dark + (lit - dark) * (n + 1) / len(spots))
            _over(layer, s, round(spots[i][0] - s.size[0] / 2), round(spots[i][1] - s.size[1] / 2))
    # thin foliage (a few leaves along a bough): where the clusters have left leaves bare, small
    # clusters are added until the plant covers what it covered, or it would come out thinner
    step, target = max(3.0, leaf_px * 0.2), _covered(a0)
    for lap in range(2):
        if _covered(layer.getchannel('A')) >= target:
            break
        have, spots = layer.getchannel('A').filter(ImageFilter.GaussianBlur(scale * 0.5)).load(), []
        y = step / 2
        while y < H:
            x = step / 2
            while x < W:
                px, py = int(x + (rand() - 0.5) * step), int(y + (rand() - 0.5) * step)
                if strip * scale <= px < W and 0 <= py < H and shape_px[px, py] > 100 and have[px, py] < 90:
                    spots.append((px, py))
                x += step
            y += step
        keys = [rand() for _ in spots]
        for n, i in enumerate(sorted(range(len(spots)), key=keys.__getitem__)):
            if n % 24 == 0 and _covered(layer.getchannel('A')) >= target:
                break
            small = ready[int(rand() * len(ready)) % len(ready)]
            k = 0.45 + 0.2 * rand()
            small = small.resize((max(2, round(small.size[0] * k)), max(2, round(small.size[1] * k))), LANCZOS)
            small = _shaded(small.rotate(rand() * 360, Image.BICUBIC, expand=True), 0.8 + 0.2 * rand())
            _over(layer, small, round(spots[i][0] - small.size[0] / 2), round(spots[i][1] - small.size[1] / 2))

    alpha = layer.getchannel('A')
    leaves = _bleed(layer.convert('RGB'), alpha, 3)
    sigma = max(crossover * scale * 0.75, 0.5)
    low_orig = _bleed(up, ImageChops.lighter(shape, stems), max(2.0, leaf_px * 0.3)).filter(ImageFilter.GaussianBlur(sigma))
    low_leaf = leaves.filter(ImageFilter.GaussianBlur(sigma * 1.5))
    bands = []
    for b, t, l in zip(low_orig.split(), leaves.split(), low_leaf.split()):
        bands.append(ImageMath.lambda_eval(
            lambda a: a['convert'](a['min'](a['max'](a['float'](a['b']) * a['min'](a['max'](
                a['float'](a['t']) / (a['float'](a['l']) + 1), 0.5), 2.0), 0), 255), 'L'), b=b, t=t, l=l))
    rgb = Image.composite(up, Image.merge('RGB', bands), stems)
    if strip:
        column = rgb0.crop((0, 0, strip, h0))
        column = blend(column, scale, bark, None, 1.0) if bark is not None else column.resize((strip * scale, H), LANCZOS)
        rgb.paste(column, (0, 0))
        alpha.paste(255, (0, 0, strip * scale, H))
    out = _bleed(rgb, alpha).convert('RGBA')
    out.putalpha(alpha)
    return out


def carpet(sprites, leaf_px, side, seed=7):
    """Foliage seen from above, as a repeating square tile for recipes.blend: DR2 leaf clusters
    about leaf_px large over each other until nothing shows through, the lower ones darker."""
    rand = _rng(seed)
    ready = []
    for s in sprites:
        k = leaf_px / max(s.size)
        ready.append(s.resize((max(2, round(s.size[0] * k)), max(2, round(s.size[1] * k))), LANCZOS))
    r, g, b, a = ready[0].split()
    floor = tuple(int(v * 0.35) for v in Image.merge('RGB', (r, g, b)).resize((1, 1), Image.BOX).getpixel((0, 0)))
    tile = Image.new('RGBA', (side, side), floor + (255,))
    count = int(14 * (side / leaf_px) ** 2) + 4
    for n in range(count):
        s = ready[int(rand() * len(ready)) % len(ready)]
        if rand() < 0.5:
            s = s.transpose(Image.FLIP_LEFT_RIGHT)
        k = 0.8 + 0.4 * rand()
        s = s.resize((max(2, round(s.size[0] * k)), max(2, round(s.size[1] * k))), LANCZOS)
        s = _shaded(s.rotate(rand() * 360, Image.BICUBIC, expand=True), 0.45 + 0.55 * (n + 1) / count)
        x, y = int(rand() * side), int(rand() * side)
        for dx in (-side, 0):
            for dy in (-side, 0):
                _over(tile, s, x + dx, y + dy)
    return tile.convert('RGB')


def tufts(orig, scale, sprites, size=0.25, density=1.0, match=1.0, seed=1):
    """Grass cards: DR2 tufts standing on the bottom edge, evenly spread, repeating across the
    side edges, until they cover what the original covers. size: spacing, share of the width.
    A tuft is as tall as the plants of the original card, whatever its width."""
    w0, h0 = orig.size
    W, H = w0 * scale, h0 * scale
    a0 = orig.getchannel('A')
    box = _bbox(a0) or (0, 0, w0, h0)
    base, tall = box[3] * scale, (box[3] - box[1]) * scale
    target = min(0.95, density * 1.15 * _covered(a0))
    rand = _rng(seed)
    layer = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    step = max(8.0, size * W)
    columns = max(2, round(W / step))
    step = W / columns
    for lap in range(12):  # whole rows of evenly spaced tufts until the cover is reached
        if _covered(layer.getchannel('A')) >= target:
            break
        for i in sorted(range(columns), key=lambda i: rand()):
            s = sprites[int(rand() * len(sprites)) % len(sprites)]
            if rand() < 0.5:
                s = s.transpose(Image.FLIP_LEFT_RIGHT)
            k = min(tall * (0.65 + 0.35 * rand()) / s.size[1], 0.4 * scale)  # not enlarged past its own detail
            s = _shaded(s.resize((max(2, round(s.size[0] * k)), max(2, round(s.size[1] * k))), LANCZOS), 0.8 + 0.2 * rand())
            x = round((i + rand()) * step - s.size[0] / 2)
            for dx in (-W, 0, W):
                _over(layer, s, x + dx, round(base - s.size[1]))
    alpha = layer.getchannel('A')
    rgb = layer.convert('RGB')
    if match > 0 and alpha.getextrema()[1]:  # the colour of the original stalks
        solid = a0.point(lambda v: 255 if v >= 128 else 0)
        want = Image.composite(orig.convert('RGB'), Image.new('RGB', (w0, h0), 0), solid).resize((1, 1), Image.BOX).getpixel((0, 0))
        have = Image.composite(rgb, Image.new('RGB', (W, H), 0), alpha).resize((1, 1), Image.BOX).getpixel((0, 0))
        cw, ch = max(1e-3, _covered(a0)), max(1e-3, sum(alpha.histogram()[i] * i for i in range(256)) / 255 / (W * H))
        gains = [min(2.5, max(0.4, 1 + match * ((w / cw) / max(1.0, h / ch) - 1))) for w, h in zip(want, have)]
        rgb = Image.merge('RGB', [c.point(lambda v, g=g: min(255, int(v * g))) for c, g in zip(rgb.split(), gains)])
    out = _bleed(rgb, alpha).convert('RGBA')
    out.putalpha(alpha)
    return out
