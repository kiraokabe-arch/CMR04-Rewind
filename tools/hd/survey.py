"""What a CMR04 country is made of: its texture slots grouped by name prefix, to write a map file.

  python tools/hd/survey.py --game "D:\\Games\\CMR04" --folder Uk [--out DIR] [--map tools/hd/maps/uk.map]

Prints one line per prefix (count, C cut-out / A other alpha / O opaque, mean colour, largest
size, a few names) and, with --out, saves contact sheets of every slot. With --map only the
slots that fall to the map's last rule (the catch-all) are listed: what the map does not cover.
"""
import argparse
import collections
import glob
import io
import os
import sys

from PIL import Image, ImageDraw

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from bigf import BigFile


def slots(game_dir, folder):
    out = {}
    for path in sorted(glob.glob(os.path.join(game_dir, 'Data', 'Tracks', folder, '*.TBF'))):
        for name, blob in BigFile(path).entries:
            out.setdefault(name.rsplit('.', 1)[0], blob)
    return out


def prefix(name):
    return name.split('_')[0] if '_' in name else name.rstrip('0123456789')[:4]


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--game', required=True)
    ap.add_argument('--folder', required=True)
    ap.add_argument('--out')
    ap.add_argument('--map')
    ap.add_argument('--cell', type=int, default=100)
    a = ap.parse_args()
    all_slots = slots(a.game, a.folder)
    names = sorted(all_slots)
    if a.map:
        import build
        m = build.Map(a.map)
        last = m.rules[-1][4]
        names = [n for n in names if m.rule(n)[3] == last]
    groups = collections.defaultdict(list)
    images = {}
    for n in names:
        im = Image.open(io.BytesIO(all_slots[n]))
        im.load()
        images[n] = im.convert('RGBA')
        groups[prefix(n)].append(n)
    print(f'{a.folder}: {len(names)} slots, {len(groups)} prefixes')
    for p, members in sorted(groups.items(), key=lambda g: -len(g[1])):
        kinds, colour, largest = collections.Counter(), [0, 0, 0], 0
        for n in members:
            im = images[n]
            hist = im.getchannel('A').histogram()
            total = sum(hist)
            kinds['C' if sum(hist[:128]) > 0.25 * total else 'A' if sum(hist[:250]) > 0.05 * total else 'O'] += 1
            r, g, b = im.convert('RGB').resize((1, 1), Image.BOX).getpixel((0, 0))
            colour = [colour[0] + r, colour[1] + g, colour[2] + b]
            largest = max(largest, max(im.size))
        k = len(members)
        kind = ''.join(f'{c}{v}' for c, v in sorted(kinds.items()))
        print(f'  {p:8s} {k:3d}  {kind:12s} #{colour[0] // k:02x}{colour[1] // k:02x}{colour[2] // k:02x}  '
              f'{largest}px  {" ".join(members[:5])}')
    if a.out:
        os.makedirs(a.out, exist_ok=True)
        cell, cols = a.cell, 1900 // a.cell
        per = cols * (1400 // (cell + 11))
        for page in range(0, len(names), per):
            part = names[page:page + per]
            sheet = Image.new('RGB', (cols * cell, ((len(part) + cols - 1) // cols) * (cell + 11)), (28, 28, 28))
            draw = ImageDraw.Draw(sheet)
            for i, n in enumerate(part):
                im = images[n]
                alpha = im.getchannel('A')
                view = im.convert('RGB')
                if alpha.getextrema()[0] < 16:
                    view = Image.new('RGB', im.size, (255, 0, 255))
                    view.paste(im, mask=alpha.point(lambda v: 255 if v > 127 else 0))
                k = (cell - 3) / max(view.size)
                view = view.resize((max(1, int(view.size[0] * k)), max(1, int(view.size[1] * k))), Image.BILINEAR)
                x, y = (i % cols) * cell, (i // cols) * (cell + 11)
                sheet.paste(view, (x, y + 10))
                draw.text((x + 1, y - 1), n[:cell // 6], fill=(255, 255, 0))
            sheet.save(os.path.join(a.out, f'{a.folder.lower()}_{page // per}.png'))
        print(f'{(len(names) + per - 1) // per} sheets in {a.out}')


if __name__ == '__main__':
    main()
