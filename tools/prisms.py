"""Draw the launcher's eight glass prisms offline. Requires only Pillow.

Run `python tools/prisms.py` to regenerate the PNGs. An optional --preview
path writes a light-background contact sheet, including toolbar-size proofs.
"""

import argparse
from math import cos, hypot, pi, sin
from pathlib import Path

from PIL import Image, ImageChops, ImageColor, ImageDraw, ImageFilter

S = 4
N = 256 * S
OUTPUT = Path(__file__).resolve().parents[1] / 'Assets' / 'Prisms'
WHITE = 'ffffff'
ICE = 'd8faff'


def rgb(code):
    return ImageColor.getrgb('#' + code)


def mix(a, b, t):
    return tuple(i + (j - i) * t for i, j in zip(a, b))


def move(points, x=0, y=0):
    return [(u + x, v + y) for u, v in points]


def rounded(points, radius):
    """Trim each corner, then connect its adjacent edges with a quadratic."""
    if not radius:
        return points
    result = []
    for i, p in enumerate(points):
        def trim(q):
            d = hypot(q[0] - p[0], q[1] - p[1])
            return mix(p, q, min(.49, radius / max(d, .001)))
        a, b = trim(points[i - 1]), trim(points[(i + 1) % len(points)])
        for k in range(13):
            t = k / 12
            result.append(mix(mix(a, p, t), mix(p, b, t), t))
    return result


def box(l, t, r, b, radius, skew=0):
    points = rounded([(l, t), (r, t), (r, b), (l, b)], radius)
    return [(x, y + skew * (x - (l + r) / 2)) for x, y in points]


def arc(x, y, rx, ry, start=0, end=360):
    return [(x + rx * cos(t * pi / 180), y + ry * sin(t * pi / 180))
            for t in (start + (end - start) * i / 180 for i in range(181))]


def pixels(points):
    return [(round(x * S), round(y * S)) for x, y in points]


def mask(points, hole=None):
    m = Image.new('L', (N, N))
    d = ImageDraw.Draw(m)
    d.polygon(pixels(points), 255)
    if hole:
        d.polygon(pixels(hole), 0)
    return m


def gradient(extent, palette, tilt):
    """Linear ramp from the upper left to the lower right of this face."""
    l, t, r, b = extent
    w, h = r - l, b - t
    colors = [rgb(c) for c in palette.split()]
    if len(colors) == 1:
        return Image.new('RGB', (w, h), colors[0])
    ramp = Image.new('RGB', (1, 1024))
    shades = []
    for i in range(1024):
        u = i * (len(colors) - 1) / 1023
        k = min(int(u), len(colors) - 2)
        shades.append(tuple(round(v) for v in mix(colors[k], colors[k + 1], u - k)))
    ramp.putdata(shades)
    coeff = (0, 0, .5, 1023 * tilt / w, 1023 * (1 - abs(tilt)) / h,
             .5 + 1023 * max(0, -tilt))
    return ramp.transform((w, h), Image.Transform.AFFINE, coeff, Image.Resampling.BILINEAR)


class Prism:
    def __init__(self):
        self.image = Image.new('RGBA', (N, N))

    def fill(self, m, palette, tilt=.25, alpha=255):
        extent = m.getbbox()
        if extent:
            layer = gradient(extent, palette, tilt)
            opacity = m.crop(extent)
            if alpha != 255:
                opacity = opacity.point(lambda p: round(p * alpha / 255))
            layer.putalpha(opacity)
            self.image.alpha_composite(layer, extent[:2])

    def face(self, path, palette, tilt=.25, alpha=255, clip=None, hole=None):
        m = mask(path, hole)
        self.fill(ImageChops.multiply(m, clip) if clip else m, palette, tilt, alpha)

    def line(self, path, color=WHITE, width=2, alpha=230, clip=None):
        m = Image.new('L', (N, N))
        d = ImageDraw.Draw(m)
        pts = pixels(path)
        d.line(pts, fill=255, width=round(S * width), joint='curve')
        for p in (pts[0], pts[-1]):
            d.circle(p, S * width / 2, 255)
        self.fill(ImageChops.multiply(m, clip) if clip else m, color, 0, alpha)

    def glow(self, path, color, radius, alpha, clip=None):
        m = mask(path).filter(ImageFilter.GaussianBlur(radius * S))
        self.fill(ImageChops.multiply(m, clip) if clip else m, color, 0, alpha)

    def lens(self, path, palette, edge, tilt=.22, bevel=5, hole=None):
        """Shade a clear bevel using inward offsets of the silhouette."""
        m = mask(path, hole)
        self.fill(m, palette, tilt)
        for dx, dy, color, strength in [(-.55, -1, edge, 125), (.55, 1, WHITE, 135),
                                        (.24, .26, WHITE, 175), (-.12, -.18, edge, 100)]:
            offset = ImageChops.offset(m, round(dx * bevel * S), round(dy * bevel * S))
            rim = ImageChops.subtract(m, offset)
            self.fill(rim, color, alpha=strength)
        return m

    def raised(self, path, palette, edge, offset=(3, 7), tilt=.22, bevel=4, hole=None):
        dx, dy = offset
        depth = max(abs(dx), abs(dy))
        for i in range(depth, 0, -1):
            delta = (dx * i / depth, dy * i / depth)
            self.face(move(path, *delta), edge, .68, hole=move(hole, *delta) if hole else None)
        return self.lens(path, palette, edge.split()[-1], tilt, bevel, hole)

    def pearl(self, path, shadow, offset=(2, 5)):
        self.glow(move(path, 3, 7), shadow, 5, 148)
        self.raised(path, 'ffffff ffffff e2f6ff', 'd7faff 95d6ff 67b2f6', offset, bevel=3)

    def glint(self, x, y, size):
        self.glow(arc(x, y, size, size * .72), WHITE, size * .6, 215)
        self.face(rounded([(x, y - size), (x + size * .22, y - size * .18),
                           (x + size, y), (x + size * .2, y + size * .2), (x, y + size),
                           (x - size * .2, y + size * .2), (x - size, y),
                           (x - size * .2, y - size * .18)], size * .16), WHITE)

    def finish(self, tint):
        # Fit the solid silhouette, not the diffuse shadow, to the common grid.
        bounds = self.image.getchannel('A').point(lambda a: 255 if a > 180 else 0).getbbox()
        l, t, r, b = bounds
        scale = 226 * S / max(r - l, b - t)
        x, y = 128 * S - (l + r) * scale / 2, 124 * S - (t + b) * scale / 2
        body = self.image
        self.image = Image.new('RGBA', (N, N))
        floor = 124 + (b - t) * scale / (2 * S)
        self.glow(arc(132, floor - 2, 83, 8), tint, 8, 61)
        self.glow(arc(130, floor - 2, 52, 4), tint, 4, 58)
        body = body.resize((round(N * scale),) * 2, Image.Resampling.LANCZOS)
        self.image.alpha_composite(body, (round(x), round(y)))
        return self.image.resize((256, 256), Image.Resampling.LANCZOS)


def home():
    p = Prism()
    a, b, c, d, e, f = (155, 9), (239, 49), (239, 177), (100, 242), (16, 200), (16, 61)
    g = (100, 101)
    body = rounded([a, b, c, d, e, f], 19)
    m = mask(body)
    p.face(body, '44c8ff 186fdc 1544b4')
    p.face([f, g, d, (5, 220), (5, 42)], '91f4ff 36cffd 1298f6 2962e8', -.27, clip=m)
    p.face([(0, 53), (0, 0), (256, 0), (256, 42), g, f],
           'efffff 92f3ff 4ad8ff 50b8ff', .39, clip=m)
    p.face([g, b, (254, 44), (254, 191), d], '53e9ff 12bafa 1888f7 2053d7', .4, clip=m)
    p.face([(20, 187), (100, 101), (100, 241), (18, 200)], '94faff 214ddd', alpha=85, clip=m)
    p.face([g, (238, 49), (238, 103), (100, 183)], 'ffffff 9dfbff', alpha=57, clip=m)
    p.face([(100, 242), (238, 108), (238, 178)], '48ccff 1c38c4', alpha=116, clip=m)
    p.face([(16, 61), (155, 9), (100, 101)], 'ffffff 5ae9ff', alpha=154, clip=m)
    p.line([(19, 63), g, (235, 51)], WHITE, 5, 190, m)
    p.line([(100, 103), (100, 235)], 'bafaff', 4, 190, m)
    p.line([(23, 72), (23, 190), (27, 197), (91, 230)], ICE, 3, 150)
    p.line([(109, 230), (225, 176), (231, 169), (231, 65)], '8ee9ff', 3, 125)
    p.line(body + [body[0]], '1265db', 4, 90, m)
    p.line([(30, 58), (149, 14), (157, 14), (219, 44)], WHITE, 3.5, 239)
    p.glint(99, 101, 12)
    p.glint(47, 51, 8)
    triangle = rounded([(128, 94), (128, 202), (220, 127)], 14)
    p.pearl(triangle, '0643b5', (3, 6))
    return p.finish('225cb5')


def instances():
    p = Prism()
    for i, y in enumerate((158, 109, 60)):
        a, b, c, d = (117, y - 48), (224, y), (117, y + 51), (10, y)
        shell = rounded([a, b, (224, y + 34), (117, y + 87), (10, y + 34), d], 13)
        m = mask(shell)
        p.face(shell, '38e6ce 0eb9ae 04758d')
        p.face([d, c, (117, y + 90), (5, y + 40), (5, y)], '98ffec 37e6c6 08afac', .3, clip=m)
        p.face([(8, y - 1), (8, y - 58), (240, y - 58), (240, y - 6), c],
               'c2fff5 5ffbe2 29dbc5' if i == 2 else '4fe6dc 0caab6 077b9a', .32, clip=m)
        if i < 2:
            p.glow(arc(113, y + 1, 93, 29), '026896', 7, 147, m)
        p.line([(14, y + 2), c, (219, y + 2)], WHITE, 3.5, 205, m)
        p.line([(117, y + 52), (117, y + 82)], ICE, 3, 172, m)
        p.line([(17, y + 11), (17, y + 26), (22, y + 32), (106, y + 73)], ICE, 2.5, 155)
        p.line(shell + [shell[0]], '038c9c', 3, 106, m)
    p.face([(22, 60), (117, 18), (136, 27), (71, 83)], WHITE, alpha=64)
    p.line([(24, 58), (113, 18), (120, 18), (197, 52)], WHITE, 4)
    p.glint(62, 41, 10)
    p.glow(arc(188, 184, 59, 57), '00558c', 6, 135)
    p.raised(arc(188, 178, 57, 57), '69f9db 14d7bc 03abae', '19cbbf 0798ab 047e9a', (2, 6), bevel=5)
    plus = [(-12, -36), (12, -36), (12, -12), (36, -12), (36, 12), (12, 12),
            (12, 36), (-12, 36), (-12, 12), (-36, 12), (-36, -12), (-12, -12)]
    p.pearl(move(rounded(plus, 5), 188, 177), '047891', (1, 3))
    return p.finish('078e92')


def packs():
    p = Prism()
    top, left, mid, right = (127, 11), (11, 64), (127, 117), (243, 64)
    outer = rounded([top, right, (243, 188), (127, 245), (11, 188), left], 14)
    m = mask(outer)
    p.face(outer, 'c9b8ff 9578fa 6237c7')
    p.face([left, mid, (127, 250), (6, 191), (6, 58)], 'd9cdff ae93ff 8459ec', -.18, clip=m)
    p.face([(0, 60), (0, 0), (256, 0), (256, 58), right, mid, left],
           'e8ddff c8acff b79fff', .42, clip=m)
    p.face([(11, 98), (127, 151), (243, 98), (243, 108), (127, 161), (11, 108)],
           '6d49d6 572aba', alpha=142, clip=m)
    p.line([(13, 98), (127, 151), (241, 98)], 'ede8ff', 2, 166, m)
    p.line([(13, 65), mid, (241, 65)], WHITE, 3, 214, m)
    p.line([mid, (127, 243)], 'e7dcff', 3, 192, m)
    p.line([(18, 77), (18, 183), (23, 188), (122, 236)], 'faf2ff', 3, 115)
    p.line(outer + [outer[0]], '7e58d0', 3, 98, m)
    p.line([(23, 61), (121, 16), (131, 16), (226, 59)], WHITE, 3)
    def mirrored(points):
        return [(254 - x, y) for x, y in points]

    for reflect in (list, mirrored):
        strap = reflect([(47, 80), (88, 98), (88, 228), (47, 208)])
        p.line(reflect([(89, 99), (89, 227)]), '6343b3', 5, 94, m)
        p.face(strap, 'fff7ff f0dfff ffffff e9d2ff' if reflect is list else 'ebdfff c9aeff e6ceff', clip=m)
        p.face(reflect([(47, 80), (164, 28), (205, 46), (88, 99)]), 'ffffff fcefff ffffff', clip=m)
        p.line(reflect([(49, 82), (87, 100)]), WHITE, 3, 248, m)
    p.glow(arc(127, 65, 53, 12), '7257c4', 6, 97)
    for reflect in (list, mirrored):
        loop = reflect([(128, 62), (88, 54), (67, 37), (69, 17), (95, 10), (115, 22)])
        hole = reflect([(116, 50), (86, 39), (81, 28), (94, 24), (106, 31)])
        p.line(rounded(loop, 12), 'a576ee', 3, 172)
        p.raised(rounded(loop, 12), 'ffffff fff4ff dbbdff', 'd9bdff af87ed', (0, 5),
                 bevel=3, hole=rounded(hole, 6))
    p.raised(box(111, 40, 143, 69, 10), 'ffffff f5e6ff ddbbff', 'bb90ed', (0, 4))
    p.glint(36, 55, 9)
    return p.finish('6446bd')


def discover():
    p = Prism()
    def handle(lo, hi, width, radius):
        return [(x - y, y + x + 1) for x, y in box(lo, -width / 2, hi, width / 2, radius)]
    p.raised(handle(149, 201, 28, 8), 'e5faff 7fcbff 3970ca', '2b5396', (0, 5), -.55)
    p.raised(handle(174, 237, 43, 19), '8ae8ff 289dff 2865e9', '226fe5 1b45ae', (0, 7), -.48, 6)
    p.line([(202, 180), (234, 212)], WHITE, 4, 184)
    o = arc(102, 99, 91, 87)
    h = arc(102, 99, 66, 63)
    p.face(arc(102, 100, 71, 69), '9decff dfffff 72dbff', .31, 218)
    p.glow(arc(85, 78, 40, 29), WHITE, 14, 110, mask(h))
    p.face([(29, 98), (95, 27), (143, 40), (44, 138)], WHITE, alpha=98, clip=mask(h))
    p.line(arc(102, 99, 57, 54, 199, 248), WHITE, 8, 249)
    p.line(arc(102, 99, 57, 54, 18, 61), WHITE, 4, 161)
    p.raised(o, 'a2f5ff 42c8ff 1492fb 295edd', '1e93f7 2f6ce2 1c42a9', (3, 10), .39, 6, h)
    p.line(arc(102, 99, 84, 80, 187, 274), WHITE, 4, 205)
    p.line(arc(102, 99, 69, 66, 15, 99), ICE, 3, 184)
    p.glint(49, 37, 10)
    return p.finish('254bb2')


def content():
    p = Prism()
    back = rounded([(10, 28), (95, 19), (119, 43), (222, 34), (222, 206), (10, 230)], 14)
    p.raised(back, 'ffe493 ffad39 f77a17', 'ffa13e e05b16', (2, 6), bevel=5)
    p.face(box(21, 69, 216, 205, 13, -.1), 'dd5411 f99521', .3)
    for i in range(2):
        paper = box(29 + 10 * i, 69 + i * 19, 209 + 7 * i, 203, 11, -.1)
        p.raised(paper, 'ffffff fff9e7 ffe7be', 'ffc473 e36b11', (0, 4), bevel=2)
    front = rounded([(10, 232), (34, 109), (247, 86), (223, 208)], 15)
    p.glow(move(front, 0, 2), 'dc6404', 5, 123, mask(back))
    m = p.raised(front, 'fff394 ffcd45 ffa018 ff8311', 'ffaa19 ef6d0f d85c09', (2, 6), .18, 6)
    p.face([(31, 103), (159, 87), (57, 226), (8, 235)], WHITE, alpha=42, clip=m)
    p.line([(42, 114), (231, 94)], WHITE, 4, 211)
    p.line([(37, 125), (20, 211)], 'fffac2', 4, 170)
    p.line([(24, 33), (87, 26)], WHITE, 3, 206)
    p.glint(60, 112, 11)
    return p.finish('c2671c')


def settings():
    p = Prism()
    def gear(radius, scale):
        path = []
        for i in range(8):
            for angle, r in [(-16, 84), (-10, radius), (10, radius), (16, 84)]:
                t = (angle + i * 45 + 8) * pi / 180
                path.append((125 + cos(t) * r, 119 + sin(t) * r * scale))
        return rounded(path, 7)
    ring = arc(125, 119, 42, 39)
    path = gear(113, .93)
    m = p.raised(path, 'bfeaff 8eb3ff 697cf8 6651dc', '637fed 5054d9 3926a3', (5, 14), .34, 7, ring)
    p.face([(2, 108), (98, 3), (195, 3), (41, 182)], WHITE, alpha=35, clip=m)
    p.line(arc(125, 119, 49, 45, 0, 360), '6156d6', 8, 74)
    p.line(arc(125, 119, 46, 43), 'daeaff', 5, 193)
    p.line(arc(125, 119, 48, 45, 20, 133), WHITE, 4, 211)
    p.glint(65, 35, 10)
    return p.finish('4533a8')


def logs():
    p = Prism()
    def sheet(l, t, r, b, radius):
        return box(l, t, r, b, radius, -.115)
    p.raised(sheet(30, 25, 218, 234, 21), '9ceeff 38bbff 1c83f6 235ed9',
             '378cfa 1c65d2 1942a4', (7, 8), .31, 5)
    page = sheet(48, 45, 200, 215, 11)
    p.raised(page, 'ffffff f8fdff e3f7ff', 'bdefff 77bcff 3b8fe5', (0, 4), .3, 3)
    p.glow(sheet(79, 27, 172, 65, 13), '1c69cb', 5, 135)
    clip = rounded([(78, 27), (100, 24), (104, 7), (140, 3), (146, 19),
                    (170, 16), (170, 54), (78, 65)], 8)
    p.raised(clip, '8bcfff 4e97f6 375dde', '2a61ce 243ca7', (2, 5), bevel=4)
    p.face(sheet(100, 32, 148, 40, 4), 'f2ffff aee1ff')
    for i in range(3):
        y = 94 + i * 41
        p.lens(arc(79, y + 5, 10, 10), '95eaff 21a6fe 3578ef', '2874db', bevel=2)
        p.face(box(101, y - 9, 181 if i < 2 else 158, y + 6, 7, -.115),
               '62bbff 388ff6 4876ed')
    p.glint(38, 50, 9)
    return p.finish('194fb0')


def account():
    p = Prism()
    # A faceted, anonymous player bust: light porcelain head and a sapphire hoodie.
    shoulders = rounded([(12, 208), (21, 165), (54, 138), (118, 122), (193, 128),
                         (234, 154), (246, 198), (150, 239), (81, 235)], 24)
    m = p.raised(shoulders, '7eeaff 28b6ff 1680ee 3357d7', '239ae9 1c5cd1 1a3cb1', (1, 7), .32, 6)
    p.face([(12, 142), (81, 130), (151, 185), (151, 240), (4, 246)], '97ecff 37b3ff 247ef6', clip=m)
    p.face([(143, 181), (236, 149), (260, 205), (144, 247)], '168ceb 334ed2', clip=m)
    p.line([(22, 201), (29, 173), (52, 153)], ICE, 4, 181, m)
    collar = rounded([(49, 143), (121, 114), (205, 137), (150, 195)], 15)
    p.raised(collar, '357ce3 334acf 2346b9', '1a47bc', (0, 5))
    p.glow(arc(131, 154, 77, 25), '082586', 9, 170, m)
    head = rounded([(42, 35), (151, 5), (216, 32), (216, 133), (152, 169), (42, 139)], 22)
    m = p.raised(head, 'ddfaff 8de8ff 4dbafa', '4fb4fa 287ee9', (0, 5), .33, 6)
    p.face([(42, 35), (152, 64), (152, 169), (35, 142)], 'f4ffff bdecff 71d0fc', clip=m)
    p.face([(152, 64), (221, 30), (221, 148), (152, 172)], '73dafa 35a6f6 337bea', clip=m)
    p.face([(24, 30), (155, -2), (220, 30), (152, 64)], 'd6fbff 8cefff 59c3ff', clip=m)
    p.line(head + [head[0]], '038ad8', 4, 100, m)
    p.line([(54, 35), (143, 10), (151, 10), (195, 28)], WHITE, 3, 195)
    p.line([(46, 37), (152, 64), (211, 34)], WHITE, 3, 209, m)
    p.line([(152, 65), (152, 163)], ICE, 3, 173)
    p.line([(49, 50), (49, 122)], WHITE, 4, 165)
    for x, y in [(72, 92), (124, 105)]:
        eye = box(x - 10, y - 17, x + 10, y + 17, 7, .27)
        p.face(move(eye, 0, 2), WHITE, alpha=211)
        p.lens(eye, '18257e 174597 1673cf', '152a83', bevel=2)
        p.face(arc(x - 3, y - 10, 3, 3), WHITE, alpha=200)
    p.glint(76, 28, 10)
    return p.finish('234aae')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--preview', type=Path)
    preview = parser.parse_args().preview
    OUTPUT.mkdir(parents=True, exist_ok=True)
    sheet = Image.new('RGB', (1024, 624), '#f5faff')
    for index, render in enumerate((home, instances, packs, discover, content, settings, logs, account)):
        image = render()
        name = render.__name__.capitalize()
        image.save(OUTPUT / (name + '.png'), optimize=True)
        x, y = 256 * (index % 4), 312 * (index // 4)
        sheet.paste(image, (x, y), image)
        for left, size in [(54, 24), (100, 32), (156, 44)]:
            small = image.resize((size, size), Image.Resampling.LANCZOS)
            sheet.paste(small, (x + left, y + 280 - size // 2), small)
    if preview:
        sheet.save(preview)


if __name__ == '__main__':
    main()
