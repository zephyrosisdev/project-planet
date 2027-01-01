"""Author the exterior hull for every ship module and export HullCatalogue.bytes.

Run through Blender MCP or headless:
    blender -b --factory-startup -P build_hull.py
Set HULL_ROOT when the project is somewhere else.
"""
import bpy, math, os, struct, sys

ROOT = os.environ.get("HULL_ROOT") or os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
HERE = os.path.join(ROOT, "ArtSource", "ModularShip", "Hull")
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import importlib, hull_kit
importlib.reload(hull_kit)
from hull_kit import *

OUTPUT = os.path.join(ROOT, "Assets", "MassiveArmy", "Resources", "MassiveArmy", "ShipArt", "HullCatalogue.bytes")

def superellipse(w, top, bottom, centre=0.0, n=2.6, m=None, half=12):
    """Right half of a rounded cross-section, bottom-centre to top-centre."""
    points = []
    for i in range(half):
        a = -math.pi / 2 + math.pi * i / (half - 1)
        c, s = math.cos(a), math.sin(a)
        e = 2 / (n if s >= 0 else (m or n))
        x = 0.0 if i in (0, half - 1) else w * abs(c) ** e
        points.append((x, centre + ((top - centre) if s >= 0 else (centre - bottom)) * math.copysign(abs(s) ** e, s)))
    return points


# Shared joint profile: every 19 x 7 m pressure section starts and ends on it,
# so any chain of corridors and cockpits meets without a step.
NECK = superellipse(11.4, 5.6, -4.9, 0.0, 3.0)

# The bay carapace: local z, half width, crown, keel, chine height.
STATIONS = [(-25.0, 27.8, 8.6, -7.0, 0.0), (-23.2, 28.6, 9.2, -7.0, 0.0), (-16.0, 30.0, 10.4, -7.0, 0.1),
            (-4.0, 30.8, 11.0, -7.0, 0.2), (11.0, 30.0, 10.4, -7.0, 0.0), (19.0, 29.2, 9.6, -7.1, -.3),
            (24.4, 28.2, 8.7, -7.1, -.6), (28.0, 22.0, 6.9, -6.8, -1.0), (32.0, 16.2, 5.5, -6.5, -1.4),
            (36.0, 12.1, 4.4, -6.2, -1.6)]
UPPER, LOWER = 3.2, 4.2


def station(z):
    """Smooth (Catmull-Rom) interpolation of the carapace dimensions."""
    z = max(STATIONS[0][0], min(STATIONS[-1][0], z))
    i = next(i for i in range(len(STATIONS) - 1) if z <= STATIONS[i + 1][0])
    a, b = STATIONS[i], STATIONS[i + 1]
    before, after = STATIONS[max(0, i - 1)], STATIONS[min(len(STATIONS) - 1, i + 2)]
    h = b[0] - a[0]; u = (z - a[0]) / h
    out = []
    for k in range(1, 5):
        m0 = (b[k] - before[k]) / (b[0] - before[0]) * h
        m1 = (after[k] - a[k]) / (after[0] - a[0]) * h
        out.append((2 * u ** 3 - 3 * u * u + 1) * a[k] + (u ** 3 - 2 * u * u + u) * m0 +
                   (-2 * u ** 3 + 3 * u * u) * b[k] + (u ** 3 - u * u) * m1)
    return out


def carapace(z, lod, shrink=1.0):
    w, top, bottom, chine = station(z)
    return ring_at(superellipse(w * shrink, top * shrink, bottom, chine, UPPER, LOWER, (17, 11, 8)[lod]), z)


def crown(x, z):
    """Height of the carapace's upper skin."""
    w, top, _, chine = station(z)
    return chine + (top - chine) * max(0.0, 1 - min(1.0, abs(x) / w) ** UPPER) ** (1 / UPPER)


def flank(y, z):
    """Half width of the carapace at a height."""
    w, top, bottom, chine = station(z)
    n, reach = (UPPER, top - chine) if y >= chine else (LOWER, chine - bottom)
    return w * max(0.0, 1 - min(1.0, abs(y - chine) / reach) ** n) ** (1 / n)


def ribbon(p, path, width, mat, lift=.16, step=2.4):
    """Panel or light line flowing over the upper skin along (x, z) points; width may vary."""
    points = []
    for (x0, z0, *w0), (x1, z1, *w1) in zip(path, path[1:]):
        n = max(1, int(math.hypot(x1 - x0, z1 - z0) / step))
        a, b = (w0[0] if w0 else width), (w1[0] if w1 else width)
        points += [(x0 + (x1 - x0) * i / n, z0 + (z1 - z0) * i / n, a + (b - a) * i / n) for i in range(n)]
    x1, z1, *w1 = path[-1]
    points.append((x1, z1, w1[0] if w1 else width))
    rings = []
    for x, z, w in points:
        across = [x - w / 2 + w * i / 3 for i in range(4)]
        rings.append([(u, crown(u, z) + lift, z) for u in across] + [(u, crown(u, z) - .25, z) for u in reversed(across)])
    p.loft(rings, mat, 0)


def side_band(p, side, y0, y1, z0, z1, mat, lift=.14, step=2.5):
    """Strip wrapped on the carapace flank."""
    n = max(1, int((z1 - z0) / step))
    rings = []
    for i in range(n + 1):
        z = z0 + (z1 - z0) * i / n
        ys = [y0 + (y1 - y0) * j / 3 for j in range(4)]
        rings.append([(side * (flank(y, z) + lift), y, z) for y in ys] + [(side * (flank(y, z) - .35), y, z) for y in reversed(ys)])
    p.loft(rings, mat, 0)


def scaled(profile, k, grow=0.0):
    return [(x * k + (grow if x else 0), y * k + (grow if y > 0 else -grow)) for x, y in profile]


def curve(points, steps=4, closed=False):
    """Catmull-Rom through the control points, so outlines and stations flow instead of kinking."""
    n = len(points)
    out = []
    for i in range(n if closed else n - 1):
        p0, p1, p2, p3 = (points[(i + k) % n] if closed else points[max(0, min(n - 1, i + k))] for k in (-1, 0, 1, 2))
        for s in range(steps):
            u = s / steps
            out.append(tuple(.5 * (2 * b + (c - a) * u + (2 * a - 5 * b + 4 * c - d) * u * u + (3 * b - a - 3 * c + d) * u ** 3)
                             for a, b, c, d in zip(p0, p1, p2, p3)))
    return out if closed else out + [tuple(points[-1])]


def by_height(ring):
    """Dark belly and a waistline stripe, whatever the ring's resolution."""
    bands = {}
    for i, (a, b) in enumerate(zip(ring, ring[1:] + ring[:1])):
        y = (a[1] + b[1]) / 2
        if y < -3.6:
            bands[i] = ARMOUR
        elif -1.9 < y < -.3:
            bands[i] = PAINT_2
    return bands


def collar(p, profile, z, depth, lod, oy=0.0):
    """Raised joint ring: a deliberate manufacturing seam that hides the module join."""
    outer = scaled(profile, 1.0, .22)
    inner = scaled(profile, .96)
    p.loft([ring_at(inner, z - depth / 2, oy=oy), ring_at(outer, z - depth / 2 + .15, oy=oy),
            ring_at(outer, z + depth / 2 - .15, oy=oy), ring_at(inner, z + depth / 2, oy=oy)],
           PAINT_2, .08, caps=(False, False))


def shell(p, z0, z1, lod):
    """Pressure-section fairing between two joints."""
    ring = ring_at(NECK, z0)
    p.loft([ring, ring_at(NECK, z1)], PAINT, caps=(False, False), band_mats=by_height(ring))
    collar(p, NECK, z0 + .45, .9, lod)
    collar(p, NECK, z1 - .45, .9, lod)
    if lod > 1:
        return
    mid, span = (z0 + z1) / 2, z1 - z0
    # Overlapping dorsal armour and a side channel with cabin lights.
    p.plate(curve([(-6.2, z0 + 2.2), (0, z0 + .9), (6.2, z0 + 2.2), (4.6, z1 - 2.6), (0, z1 - .9), (-4.6, z1 - 2.6)], 4, True),
            5.25, 6.05, PAINT, 0, inset=.7)
    for side in (-1, 1):
        p.box((side * 11.35, -.35, mid), (.5, 2.1, span - 2.2), ARMOUR, .1)
        p.box((side * 11.75, 1.05, mid), (.55, .45, span - 2.6), PAINT, .12)
        p.box((side * 11.75, -1.75, mid), (.55, .45, span - 2.6), PAINT_2, .12)
        if lod == 0:
            for i in range(int(span // 2.2) - 1):
                p.box((side * 11.66, -.2, z0 + 2.3 + i * 2.2), (.14, .5, 1.1), WINDOW, .02)
            p.tube((side * 9.9, -4.55, z0 + .9), (side * 9.9, -4.55, z1 - .9), .28, .28, METAL, 8)
            for i in range(3):
                p.box((side * 9.9, -4.55, z0 + 2 + i * (span - 4) / 2), (.85, .85, .5), ARMOUR)
            p.vents((side * 8.6, 5.0, mid), (1.5, .25, 3.4), 6)


def end_cap(p, z, direction, lod):
    """Closed, stepped bulkhead for a free structural socket."""
    d = direction
    p.loft([ring_at(NECK, z), ring_at(scaled(NECK, .86), z + d * 1.6), ring_at(scaled(NECK, .55), z + d * 3.0)],
           PAINT_2, caps=(False, True))
    p.tube((0, .2, z + d * 2.9), (0, .2, z + d * 3.5), 2.4, 2.2, ARMOUR, 16 if lod == 0 else 8)
    if lod == 0:
        p.tube((0, .2, z + d * 3.45), (0, .2, z + d * 3.65), 1.5, 1.5, METAL, 16)
        for side in (-1, 1):
            p.box((side * 3.8, .2, z + d * 2.95), (.35, 1.6, .35), WARNING)


def corridor(lod):
    body = Piece("corridor", lod=lod); shell(body, -6, 6, lod)
    aft = Piece("corridor", "free", "aft", lod); end_cap(aft, -6, -1, lod)
    fore = Piece("corridor", "free", "forward", lod); end_cap(fore, 6, 1, lod)
    return [body, aft, fore]


def cockpit(lod):
    body = Piece("cockpit", lod=lod); shell(body, -8, -3, lod)
    aft = Piece("cockpit", "free", "aft", lod); end_cap(aft, -8, -1, lod)
    link = Piece("cockpit", "occupied", "forward", lod); shell(link, -3, 8, lod); collar(link, NECK, 8.2, .8, lod)
    nose = Piece("cockpit", "free", "forward", lod)
    # Observation deck: the shell opens from the sill to the header, leaving a
    # bulwark below and a canopy roof above.
    fine = superellipse(11.4, 5.6, -4.9, 0.0, 3.0, half=(25, 17, 11)[lod])
    low = [(x, y) for x, y in fine if y < -2.9] + [(11.0, -2.75), (9.3, -2.5)]
    high = [(9.3, 2.8), (10.5, 3.15)] + [(x, y) for x, y in fine if y > 3.4]
    for outline in (low, high):
        ring = outline + [(-x, y) for x, y in reversed(outline) if x]
        rings = [[(x, y, z) for x, y in ring] for z in (-3.0, 2.5, 8.0)]
        edge = len(outline) - 1 if outline is low else len(ring) - 1  # the side facing the room
        nose.loft(rings, PAINT, 0, caps=(False, False), faces=lambda r, i, e=edge: i != e,
                  band_mats={i: ARMOUR for i, (a, b) in enumerate(zip(ring, ring[1:])) if (a[1] + b[1]) / 2 < -3.6})
    for side in (-1, 1):
        nose.box((side * 10.3, .15, -3.15), (2.2, 6.0, .35), PAINT_2, .1)
    # The glazing curves from z 8.35 back to z 3.2, sill at y -2.15. The bow is a
    # rounded chin below the sill and a rounded pillar either side, nothing longer.
    half = (25, 15, 9)[lod]
    chin = [(7.9, 11.4, -2.6, -4.9), (8.7, 11.0, -2.7, -4.9), (9.4, 9.8, -2.85, -4.65), (9.95, 7.8, -3.05, -4.3),
            (10.3, 5.2, -3.2, -3.9), (10.5, 2.0, -3.35, -3.65)]
    if lod:
        chin = chin[::2] + chin[-1:]

    def bowl(z, w, top, bottom):
        # Closed section: rounded belly underneath, gently crowned deck on top.
        ring = []
        for i in range(half):
            a = math.pi * i / (half - 1)
            c, s = math.cos(a), math.sin(a)
            ring.append((w * math.copysign(abs(c) ** .7, c), top - (top - bottom) * s ** .7, z))
        for i in range(1, half - 1):
            x = -w + 2 * w * i / (half - 1)
            ring.append((x, top + .14 * (1 - (x / w) ** 2), z))
        return ring

    rings = [bowl(*v) for v in (curve(chin, 3) if lod == 0 else chin)]
    bands = {i: ARMOUR for i, (u, v) in enumerate(zip(rings[0], rings[0][1:] + rings[0][:1])) if (u[1] + v[1]) / 2 < -4.3}
    nose.loft(rings, PAINT, 0, caps=(False, True), band_mats=bands)
    if lod < 2:
        lip = [(w * .97 * side, top - .42, z + .06) for side in (-1,) for z, w, top, bottom in reversed(chin)]
        lip += [(-x, y, z) for x, y, z in reversed(lip)]
        for u, v in zip(lip, lip[1:]):
            nose.tube(u, v, .12, .12, GLOW, 6)
    # Brow: a raked two-layer visor above the glazing that sweeps aft over the roof.
    smooth = (5, 3, 2)[lod]
    nose.plate(curve([(-12.2, 6.8), (-8.6, 9.65), (0, 10.4), (8.6, 9.65), (12.2, 6.8), (7.6, 3.0), (0, 1.8), (-7.6, 3.0)], smooth, True),
               3.9, 5.7, PAINT, 0, inset=1.1)
    nose.plate(curve([(-7.2, 3.8), (-4.8, 8.4), (0, 9.3), (4.8, 8.4), (7.2, 3.8), (3.6, .9), (0, .4), (-3.6, .9)], smooth, True),
               5.6, 6.5, PAINT_2, 0, inset=.6)
    if lod == 0:
        nose.box((0, 4.15, 10.2), (7.0, .22, .3), GLOW, .03)
        nose.box((0, 6.55, 5.4), (2.4, .4, 3.0), ARMOUR)
    return [body, aft, link, nose]


def side_belt(p, side, lod):
    """Window gallery sunk into the flank, above the lit chine line."""
    if lod > 1:
        return
    side_band(p, side, .7, 3.3, -21.0, 14.0, ARMOUR, .1)
    side_band(p, side, 3.5, 4.1, -20.0, 17.0, PAINT_2, .2)
    side_band(p, side, -.2, .25, -22.0, 22.0, GLOW, .12)
    if lod == 0:
        for i in range(14):
            side_band(p, side, 1.45, 2.45, -17.0 + i * 2.1, -15.9 + i * 2.1, WINDOW, .2)
        for i in range(8):
            side_band(p, side, -3.6, -2.2, -19.0 + i * 4.6, -18.4 + i * 4.6, ARMOUR, .12)


def transom(p, lod):
    """Sculpted stern. Nothing inside |x| 11.4 below y 6.4, which is the hatch and ramp."""
    def slab(outline, z0, z1, mat, inset=.25):
        # Panel standing on the stern face: outline in XY, raised aft from z0 to z1.
        cx = sum(x for x, y in outline) / len(outline); cy = sum(y for x, y in outline) / len(outline)
        back = [(x + (inset if x < cx else -inset), y + (inset if y < cy else -inset), z1) for x, y in outline]
        p.loft([[(x, y, z0) for x, y in outline], back], mat, .12)

    def pylon(x0, x1, outline, mat):
        # Buttress: side profile in ZY, extruded across x.
        p.loft([[(x0, y, z) for z, y in outline], [(x1, y, z) for z, y in outline]], mat, .16)

    # Upper deck overhang: a swept lip that shades the stern.
    p.plate([(-26.0, -22.6), (26.0, -22.6), (24.0, -27.0), (15.0, -30.0), (9.0, -27.2), (-9.0, -27.2), (-15.0, -30.0), (-24.0, -27.0)],
            6.45, 8.0, PAINT, inset=.7)
    for side in (-1, 1):
        def mirrored(points):
            return [(side * x, y) for x, y in points]
        # Main buttresses either side of the hatch, and lighter ones outboard.
        pylon(side * 11.6, side * 14.4, [(-23.6, 7.4), (-29.0, 6.8), (-32.0, 2.0), (-30.0, -5.6), (-23.6, -6.2)], PAINT)
        pylon(side * 23.2, side * 25.4, [(-23.6, 6.6), (-27.0, 5.8), (-28.6, 1.0), (-26.8, -5.0), (-23.6, -5.6)], PAINT)
        if lod == 2:
            continue
        pylon(side * 12.3, side * 13.7, [(-28.6, 5.2), (-32.5, 1.9), (-30.2, -4.4), (-28.6, -4.4)], ARMOUR)
        # Radiator bay between the buttresses: framed, with raked louvres.
        slab(mirrored([(14.8, 3.6), (22.8, 3.6), (22.8, 5.9), (14.8, 5.9)]), -24.9, -26.2, PAINT)
        slab(mirrored([(14.8, -5.5), (22.8, -5.0), (22.8, -3.3), (14.8, -3.3)]), -24.9, -26.2, PAINT)
        for i in range(5):
            y = -2.55 + i * 1.3
            p.loft([[(side * x, y + .45, -25.0), (side * x, y - .05, -26.6), (side * x, y - .3, -26.45), (side * x, y + .2, -25.0)]
                    for x in (14.9, 22.7)], METAL, .05)
        if lod == 0:
            p.box((side * 18.8, 4.75, -26.3), (5.6, .35, .2), GLOW if side > 0 else WARNING, .03)
            p.box((side * 18.8, -4.4, -26.3), (3.4, .9, .25), ARMOUR, .05)
            p.box((side * 13.0, 1.9, -32.1), (.5, 1.6, .4), GLOW, .05)
            for y in (-4.4, -3.6, 4.2, 5.0):
                p.tube((side * 14.5, y, -26.0), (side * 23.1, y, -26.0), .16, .16, CERAMIC, 8)
            for x in (16.0, 18.8, 21.6):
                p.box((side * x, 7.2, -28.6 if x < 17 else -27.6), (1.5, .5, .5), ARMOUR, .08)
    # Header over the hatch.
    slab([(-9.6, 6.35), (9.6, 6.35), (8.0, 7.7), (-8.0, 7.7)], -26.8, -27.6, ARMOUR, .15)
    if lod == 0:
        for i in range(9):
            p.box((-6.4 + i * 1.6, 6.9, -27.68), (.8, .35, .12), WARNING if i % 2 == 0 else METAL, .02)


def disc_edge(z):
    """Plan outline of the saucer brim: half width at a station."""
    return 46.0 * max(0.0, 1 - abs((z - 3.0) / 34.0) ** 2.3) ** (1 / 2.3)


def brim(p, side, lod):
    """Thin lens-edged saucer brim. It passes above every side module and never enters the bay."""
    count = (34, 18, 10)[lod]
    rings, edge = [], []
    for i in range(count + 1):
        z = -23.0 + 59.0 * i / count
        inner = max(0.0, flank(4.6, z) - 1.2)
        if z <= 24.0:
            inner = max(inner, 25.9)
        outer = max(inner + .6, disc_edge(z))
        span = outer - inner
        top = [(inner, 6.0), (inner + span * .45, 5.65), (inner + span * .85, 5.15), (outer, 4.7)]
        bottom = [(inner + span * .85, 4.3), (inner + span * .45, 3.95), (inner, 3.7)]
        rings.append([(side * x, y, z) for x, y in top + bottom])
        edge.append((side * outer, 4.7, z))
    p.loft(rings, PAINT, 0, band_mats={3: ARMOUR, 4: ARMOUR, 5: ARMOUR, 2: PAINT_2})
    for a, b in zip(edge, edge[1:]):
        p.tube(a, b, .28, .28, GLOW, 6)
    if lod == 0:
        for i in range(2, count - 3, 2):
            x, y, z = edge[i]
            p.box((x - side * 1.6, 5.05, z), (.7, .45, 1.1), WINDOW, .02)


def nacelle(p, side, lod):
    """Long drive pod carried high on a swept pylon."""
    sides = (10, 8, 6)[lod]
    x, y = side * 43.0, 14.0

    def ring(z, w, h):
        # Flattened, chined section: a blade, not a tube.
        return [(x + w * math.cos(math.tau * i / sides), y + h * math.sin(math.tau * i / sides), z) for i in range(sides)]

    shape = [(-48.0, .5, .4), (-40.0, 2.6, 1.3), (-28.0, 4.6, 2.2), (-14.0, 5.2, 2.6), (-7.0, 4.6, 2.5)]
    p.loft([ring(*v) for v in curve(shape, 3 if lod == 0 else 1)], PAINT, .1)
    # Open intake: a lip, then a throat that steps back into the pod and glows at the bottom.
    p.loft([ring(-7.0, 4.6, 2.5), ring(-5.6, 4.0, 2.1), ring(-9.0, 2.7, 1.3)], ARMOUR, 0, caps=(False, False))
    p.loft([ring(-9.0, 2.7, 1.3), ring(-11.0, 2.2, 1.0)], DRIVE, 0, caps=(False, True))
    p.box((x, y, -8.0), (.45, 3.6, 2.2), METAL, .05)
    # Forked prongs carry the intake forward; a single thin fin stands on top.
    for s in (-1, 1):
        p.loft([[(x + s * u, y + v, z) for u, v in ((w - .5, -h), (w + .5, 0), (w - .5, h), (w - 1.1, 0))]
                for z, w, h in ((-16.0, 5.2, .7), (-6.0, 5.0, .55), (3.0, 3.9, .12))], PAINT_2, .08)
        p.tube((x + s * 4.9, y + .1, -34.0), (x + s * 5.3, y + .1, -12.0), .22, .22, GLOW, 6)
    p.blade((x, y + 1.9, -38.0, -18.0), (x, y + 6.0, -46.0, -40.0), .35, PAINT_2)
    p.tube((x, y, -48.4), (x, y, -47.6), .55, .55, DRIVE, sides)
    # Pylon: one curved aerofoil from the flank up into the pod.
    spine = curve([(29.0, 1.0, -8.0, -22.0), (36.0, 2.6, -13.0, -25.0), (40.5, 7.0, -18.0, -29.0), (43.0, 11.9, -20.0, -31.0)], 6 if lod == 0 else 2)
    rings = []
    for px, py, lead, trail in spine:
        mid = lead - (lead - trail) * .35
        rings.append([(side * px, py, lead), (side * (px - .35), py + .65, mid), (side * px, py, trail), (side * (px + .35), py - .65, mid)])
    p.loft(rings, PAINT, 0)


def hangar(lod):
    body = Piece("hangar", lod=lod)
    # The lower port flank beside a side module is its own piece and is left out
    # when that socket is taken, so the hull never runs through the attached room.
    zs = [-23.2, -19.0, -14.0, -9.0, -3.4, 2.0, 7.0, 11.4, 16.0, 20.0, 24.4]
    if lod:
        zs = [-23.2, -14.0, -3.4, 4.0, 11.4, 18.0, 24.4]
    rings = [carapace(z, lod) for z in zs]

    def port_flank(band, i):
        a, b = rings[band][i], rings[band][(i + 1) % len(rings[band])]
        return -3.41 < zs[band] < 11.39 and a[0] + b[0] < -1.0 and (a[1] + b[1]) / 2 < 2.8

    skin_bands = {i: ARMOUR for i, m in by_height(rings[3]).items() if m == ARMOUR}
    body.loft(rings, PAINT, 0, caps=(False, False), band_mats=skin_bands, faces=lambda r, i: not port_flank(r, i))
    closed_flank = Piece("hangar", "free", "engineering", lod)
    closed_flank.loft(rings, PAINT, 0, caps=(False, False), band_mats=skin_bands, faces=port_flank)
    # The carapace flows forward over the neck module, or closes itself off.
    nose = Piece("hangar", "occupied", "forward", lod)
    ahead = [24.4, 26.0, 28.0, 30.0, 32.0, 34.0, 36.0] if lod == 0 else [24.4, 28.0, 32.0, 36.0]
    front = [carapace(z, lod) for z in ahead]
    nose.loft(front, PAINT, 0, caps=(False, False), band_mats=skin_bands)
    blunt = Piece("hangar", "free", "forward", lod)
    half = (17, 11, 8)[lod]
    blunt.loft([carapace(24.4, lod), ring_at(superellipse(20.0, 6.4, -6.0, -1.2, 2.8, 3.4, half), 29.0),
                ring_at(superellipse(9.0, 3.0, -4.2, -1.2, 2.4, 2.4, half), 32.5)], PAINT, 0, caps=(False, True))
    if lod < 2:
        for side in (-1, 1):
            # Lit flowing strakes: the lines that carry the eye from bow to tail.
            ribbon(nose, [(side * 9.5, 35.5), (side * 14.0, 30.0), (side * 20.0, 24.4)], .45, GLOW, .2, 1.2)
            ribbon(nose, [(side * 6.0, 35.0, .6), (side * 9.5, 30.0, 3.4), (side * 12.5, 24.4, 4.6)], 1, PAINT_2, .14, 1.2)
            ribbon(body, [(side * 20.0, 24.4), (side * 23.6, 14.0), (side * 24.2, -6.0), (side * 21.0, -22.6)], .45, GLOW, .2)
            ribbon(body, [(side * 12.5, 24.4, 4.6), (side * 14.8, 10.0, 6.4), (side * 13.6, -8.0, 4.0), (side * 11.0, -21.0, .8)], 1, PAINT_2, .14)
    # Aft frame: annular face leaving the rear hatch and ramp aperture open.
    mouth = superellipse(11.0, 6.2, -5.8, 0.0, 3.6, 3.6, (17, 11, 8)[lod])
    face, lip = carapace(-25.0, lod), ring_at(mouth, -25.0)
    body.loft([carapace(-23.2, lod), face], ARMOUR, 0, caps=(False, False))
    body.loft([face, lip], PAINT_2, caps=(False, False))
    body.loft([lip, ring_at(mouth, -23.55)], METAL, caps=(False, False))
    transom(body, lod)
    # Dorsal spine: the primary line from tail to bridge.
    spine = [(0, 7.6), (6.4, 7.6), (6.0, 8.6), (4.8, 9.7), (2.6, 10.5), (0, 10.7)]
    ride = lambda z: crown(0, z) - 8.3
    body.loft([ring_at(spine, z, k, 1.0, ride(z)) for z, k in ((-22.0, .7), (-14.0, 1.0), (-4.0, 1.05), (6.0, .95), (16.0, .8), (24.4, .55), (31.0, .18))],
              PAINT, caps=(True, True), band_mats={1: PAINT_2, 8: PAINT_2})
    if lod < 2:
        # Dark trenches beside the spine break up the broad roof.
        for side in (-1, 1):
            ribbon(body, [(side * 7.6, -20.0, 1.4), (side * 8.2, -5.0, 2.2), (side * 6.8, 15.0, .9)], 2, ARMOUR, .12)
            ribbon(body, [(side * 19.0, -18.0, .2), (side * 19.6, -4.0, 1.3), (side * 17.0, 13.0, .2)], 1, ACCENT, .15)
            if lod == 0:
                for i in range(11):
                    z = -18.0 + i * 2.8
                    body.box((side * 7.9, crown(7.9, z) + .25, z), (1.2, .2, .6), METAL, .03)
    # Belly keel and landing-gear bays.
    body.plate([(-12.0, -20.0), (12.0, -20.0), (15.0, 0.0), (8.0, 24.0), (-8.0, 24.0), (-15.0, 0.0)], -7.1, -6.2, ARMOUR, inset=.0)
    if lod == 0:
        for side in (-1, 1):
            # Gear: fairing, twin hydraulic struts and segmented foot around the existing leg.
            body.box((side * 19.0, -6.45, 12.0), (4.4, .7, 6.4), PAINT_2, .15)
            for dz in (-1.9, 1.9):
                body.tube((side * 19.0, -6.3, 12.0 + dz), (side * 19.0, -8.0, 12.0 + dz * .55), .34, .34, METAL, 10)
                body.box((side * 19.0, -8.15, 12.0 + dz), (4.5, .35, 1.5), ARMOUR, .12)
            # Spine radiators.
            for i in range(9):
                z = -12.0 + i * 1.55
                body.box((side * 5.9, crown(5.9, z) + .4, z), (.9, 1.0, .55), RADIATOR, .04)
            body.vents((side * 11.0, crown(11.0, -16.0) + .15, -16.0), (3.6, .25, 5.0), 8)
            for z in (-6.0, 1.0):
                top = crown(18.0, z)
                body.tube((side * 18.0, top - .1, z), (side * 18.0, top + .25, z), 1.2, 1.0, METAL, 16)
            body.box((side * 8.2, 5.8, -25.1), (1.6, .5, .25), WARNING, .03)
        # Sensor mast.
        up = ride(-15.0)
        body.box((0, 11.0 + up, -15.0), (2.8, 1.2, 4.0), ARMOUR, .15, taper=(.7, .8))
        body.tube((0, 11.4 + up, -15.0), (0, 15.2 + up, -15.8), .22, .1, METAL, 8)
        body.tube((0, 13.0 + up, -15.3), (0, 13.45 + up, -15.4), 1.7, 1.7, PAINT_2, 20)
        body.tube((0, 13.4 + up, -15.4), (0, 13.6 + up, -15.4), 1.0, .9, METAL, 20)
        body.box((0, 15.3 + up, -15.8), (.35, .35, .35), WARNING)

    pieces = [body, closed_flank, nose, blunt]
    starboard = Piece("hangar", lod=lod); side_belt(starboard, 1, lod); pieces.append(starboard)
    port = Piece("hangar", "free", "engineering", lod); side_belt(port, -1, lod); pieces.append(port)

    for side in (-1, 1):
        # Engine root fairing appears only when a drive is installed.
        mount = Piece("hangar", "occupied", "engine-%d" % side, lod)
        mount.plate([(side * 28.0, -25.0), (side * 33.0, -23.0), (side * 33.0, -14.0), (side * 28.5, -6.0)], -3.4, 1.4, PAINT_2, inset=.8)
        if lod == 0:
            mount.box((side * 30.8, 1.55, -17.0), (2.6, .35, 5.0), ARMOUR)
            for y in (-2.4, .4):
                mount.tube((side * 29.0, y, -8.0), (side * 30.0, y, -18.0), .3, .3, METAL, 8)
        pieces.append(mount)
    return pieces


DRIVE_PROFILE = superellipse(4.45, 4.8, -4.8, 0.0, 2.4, 2.4, 10)


def main_engine(lod):
    p = Piece("main-engine", lod=lod)
    p.loft([ring_at(DRIVE_PROFILE, -9.4, .94, .94), ring_at(DRIVE_PROFILE, -7.0), ring_at(DRIVE_PROFILE, 5.0),
            ring_at(DRIVE_PROFILE, 10.0, .84, .84), ring_at(DRIVE_PROFILE, 14.0, .62, .62)], PAINT,
           caps=(True, False), band_mats=by_height(ring_at(DRIVE_PROFILE, 0)))
    # Intake: lip, recessed throat and spinner.
    p.loft([ring_at(DRIVE_PROFILE, 14.0, .62, .62), ring_at(DRIVE_PROFILE, 14.3, .50, .50), ring_at(DRIVE_PROFILE, 11.5, .42, .42)],
           METAL, caps=(False, True))
    p.tube((0, 0, 11.6), (0, 0, 14.6), 1.1, .15, ARMOUR, 12 if lod == 0 else 8)
    p.nozzle(0, .1, -9.3, 3.1, 4.2, lod)
    for x in (-3.9, 3.9):
        p.nozzle(x, -2.6, -9.3, 1.0, 2.2, lod)
        if lod < 2:
            p.nozzle(x, 2.6, -9.3, 1.0, 2.2, lod)
    if lod < 2:
        for z0, z1 in ((-6.6, -1.8), (-1.0, 3.8)):
            p.loft([ring_at(DRIVE_PROFILE, z0, 1.0, 1.04), ring_at(DRIVE_PROFILE, z0 + .5, 1.0, 1.09),
                    ring_at(DRIVE_PROFILE, z1, 1.0, 1.04)], PAINT_2, 0, caps=(False, False))
        for side in (-1, 1):
            p.box((side * 4.3, 0, -1.0), (.2, 3.4, 10.0), ARMOUR, .05)
            p.box((side * 4.3, 1.9, -1.0), (.3, .7, 11.0), PAINT, .08)
            p.box((side * 4.3, -1.9, -1.0), (.3, .7, 11.0), PAINT, .08)
            p.blade((side * 2.8, 4.4, -9.0, 1.0), (side * 4.1, 7.4, -11.5, -7.0), .3, PAINT_2)
    if lod == 0:
        for side in (-1, 1):
            for i in range(8):
                p.box((side * 4.4, 0, -5.4 + i * 1.25), (.1, 2.9, .45), RADIATOR, .02)
            p.box((side * 4.44, 1.9, -1.0), (.06, .2, 8.0), GLOW, 0)
            p.tube((side * 2.2, -5.0, -7.5), (side * 2.2, -5.0, 6.0), .3, .3, METAL, 8)
        for z in (-7.4, 6.2):
            p.loft([ring_at(DRIVE_PROFILE, z - .35, 1.0, 1.05), ring_at(DRIVE_PROFILE, z + .35, 1.0, 1.05)], METAL, caps=(False, False))
        p.vents((0, 4.85, 6.0), (3.4, .2, 2.8), 6)
    return [p]


def thruster(lod):
    p = Piece("thruster", lod=lod)
    profile = superellipse(2.55, 2.5, -2.5, 0.0, 2.3, 2.3, 8)
    # Local +Z faces the hull, -Z is the exhaust.
    p.loft([ring_at(profile, -3.3), ring_at(profile, -1.0, 1.06, 1.06), ring_at(profile, 2.5, .86, .86)], PAINT,
           caps=(True, True), band_mats=by_height(ring_at(profile, 0)))
    p.nozzle(0, 0, -3.2, 1.45, 1.5, lod)
    if lod == 0:
        for x, y in ((0, 2.55), (0, -2.55), (2.6, 0), (-2.6, 0)):
            p.tube((x * .9, y * .9, -.4), (x * 1.18, y * 1.18, -.9), .5, .65, CERAMIC, 10)
            p.tube((x * 1.17, y * 1.17, -.88), (x * 1.2, y * 1.2, -.92), .35, .35, DRIVE, 10)
        p.loft([ring_at(profile, .6, 1.13, 1.13), ring_at(profile, 1.3, 1.13, 1.13)], ARMOUR, caps=(False, False))
    return [p]


def engineering(lod):
    body = Piece("engineering", lod=lod)
    pod = superellipse(7.2, 5.4, -4.7, 0.0, 2.7)
    body.loft([ring_at(pod, -3.6, 1.04, 1.03), ring_at(pod, 6.0)], PAINT, caps=(False, False),
              band_mats=by_height(ring_at(pod, 0)))
    collar(body, pod, -2.9, 1.1, lod)
    collar(body, pod, 5.4, .9, lod)
    if lod < 2:
        body.plate([(-3.8, -1.8), (3.8, -1.8), (3.0, 4.8), (-3.0, 4.8)], 5.05, 5.95, PAINT_2, inset=.6)
    if lod == 0:
        for side in (-1, 1):
            for i in range(6):
                body.box((side * 7.25, .3, -1.5 + i * 1.25), (.4, 2.4, .5), RADIATOR, .05)
            body.tube((side * 6.3, -4.0, -3.0), (side * 6.3, -4.0, 6.0), .3, .3, METAL, 8)
            body.vents((side * 2.0, 6.0, 1.4), (1.5, .2, 3.6), 7)
        body.tube((0, 5.8, -.4), (0, 6.4, -.4), 1.0, .85, METAL, 16)
    free = Piece("engineering", "free", "forward", lod)
    free.loft([ring_at(pod, 6.0), ring_at(pod, 8.2, .82, .82), ring_at(pod, 10.2, .46, .46)], PAINT_2, caps=(False, True))
    free.tube((0, 0, 10.0), (0, 0, 10.8), 2.0, 1.7, ARMOUR, 16 if lod == 0 else 8)
    if lod == 0:
        free.tube((0, 0, 10.75), (0, 0, 11.0), 1.0, 1.0, GLOW, 16)
    joined = Piece("engineering", "occupied", "forward", lod)
    collar(joined, pod, 6.2, .8, lod)
    return [body, free, joined]


# Spanwise stations: x, leading z, trailing z, centre y, thickness.
WING = [(27.4, 23.5, -13.0, -3.9, 2.5), (35.0, 12.0, -16.0, -3.8, 1.9), (44.0, -1.0, -20.0, -3.7, 1.4), (55.5, -13.5, -24.0, -.4, .55)]

def wing_station(x):
    for a, b in zip(WING, WING[1:]):
        if x <= b[0]:
            t = max(0.0, (x - a[0]) / (b[0] - a[0]))
            return [a[i] + (b[i] - a[i]) * t for i in range(5)]
    return list(WING[-1])

def wing(piece, side, lod):
    def foil(x, lead, trail, y, thick):
        chord, h = lead - trail, thick * .5
        return [(side * x, y, lead), (side * x, y + h, lead - chord * .16), (side * x, y + h * .75, lead - chord * .68),
                (side * x, y, trail), (side * x, y - h * .5, lead - chord * .68), (side * x, y - h * .65, lead - chord * .16)]
    piece.loft([foil(*v) for v in WING], PAINT, .1, band_mats={0: ARMOUR, 5: ARMOUR, 3: PAINT_2, 4: PAINT_2})
    strake = [(11.4, 46.0), (15.0, 37.0), (28.5, 22.0), (27.4, 21.0), (26.2, 24.6), (15.0, 27.0), (11.4, 30.0)]
    piece.plate([(side * x, z) for x, z in strake], -4.6, -2.9, PAINT_2, inset=.6)

    def skin(x0, x1, c0, c1, mat, lift=.14):
        """Panel lying on the upper surface between two chord fractions."""
        rings = []
        for x in (x0, x1):
            _, lead, trail, y, thick = wing_station(x)
            chord, h = lead - trail, thick * .5
            def top(c):
                return y + (h * c / .16 if c < .16 else h - h * .25 * (c - .16) / .52 if c < .68 else h * .75 * (1 - c) / .32)
            rings.append([(side * x, top(c0) + lift, lead - chord * c0), (side * x, top(c1) + lift, lead - chord * c1),
                          (side * x, top(c1) - .1, lead - chord * c1), (side * x, top(c0) - .1, lead - chord * c0)])
        piece.loft(rings, mat, .04)

    if lod < 2:
        # Separate trailing control surfaces and a raised spar panel.
        skin(29.0, 34.6, .72, .96, PAINT_2); skin(35.6, 43.4, .72, .96, PAINT_2); skin(45.0, 53.5, .70, .95, PAINT_2)
        skin(30.0, 43.0, .22, .60, PAINT, .3)
        skin(45.0, 54.0, .22, .58, ACCENT, .1)
    # Crank pod: a long nacelle that breaks the span and carries the outer panel.
    pod = [(0, -1.0), (.8, -1.0), (1.25, -.3), (1.25, .45), (.7, 1.05), (0, 1.1)]
    piece.loft([[(side * 44.0 + x, y - 3.7, z) for x, y, z in ring_at(pod, z, k, k)]
                for z, k in ((-23.5, .55), (-20.0, 1.0), (-2.0, 1.15), (5.0, .5))], PAINT_2, .1, band_mats={0: ARMOUR, 8: ARMOUR, 9: ARMOUR})
    piece.tube((side * 44.0, -3.7, 4.8), (side * 44.0, -3.7, 13.0), .3, .12, METAL, 10 if lod == 0 else 6)
    # Winglets: a tall upper fin and a short lower one.
    piece.blade((side * 55.3, -.5, -24.0, -13.5), (side * 58.0, 5.4, -28.0, -23.0), .4, PAINT)
    if lod < 2:
        piece.blade((side * 55.3, -.5, -23.0, -15.0), (side * 56.6, -3.4, -25.0, -21.5), .3, PAINT_2)
    if lod == 0:
        piece.box((side * 58.0, 5.55, -25.5), (.25, .25, 4.0), GLOW if side > 0 else WARNING, .03)
        piece.tube((side * 44.0, -3.7, -23.4), (side * 44.0, -3.7, -24.2), .6, .5, DRIVE, 12)
        for x in (31.0, 34.0, 37.0, 40.0):
            _, lead, trail, y, thick = wing_station(x)
            piece.box((side * x, y + thick * .5 + .3, lead - (lead - trail) * .4), (1.6, .14, 1.4), ARMOUR, .03)
        for x in (33.0, 40.0, 49.0):
            _, lead, trail, y, thick = wing_station(x)
            piece.tube((side * x, y - thick * .4, lead - (lead - trail) * .6), (side * x, y - thick * .4, trail - 1.0), .3, .12, METAL, 8)



def fitted(module, side, lod, shape, origin):
    """A separate hull part: authored in bay coordinates, exported about its own socket."""
    piece = Piece(module, lod=lod)
    shape(piece, side, lod)
    for v in piece.verts:
        v.x -= side * origin[0]
        v.z -= origin[1]
    return piece


def tail_fin(piece, side, lod):
    root = crown(17.0, -21.0) - .7
    piece.blade((side * 17.0, root, -23.0, -7.0), (side * 22.5, 18.6, -26.5, -21.0), .75, PAINT, .12)
    if lod < 2:
        piece.blade((side * 17.8, root + 1.2, -23.3, -15.0), (side * 21.0, 15.6, -25.6, -21.4), .95, PAINT_2)
    if lod == 0:
        piece.box((side * 22.6, 18.75, -24.0), (.3, .3, 4.6), GLOW, .03)


def hull_parts(lod):
    """Player-chosen exterior parts for the bay's flank and crown sockets."""
    parts = []
    for side, hand in ((-1, "port"), (1, "starboard")):
        parts += [fitted("saucer-" + hand, side, lod, brim, (26.0, 0.0)),
                  fitted("wing-" + hand, side, lod, wing, (26.0, 0.0)),
                  fitted("pod-" + hand, side, lod, nacelle, (30.0, -16.0)),
                  fitted("fin-" + hand, side, lod, tail_fin, (30.0, -16.0))]
    return parts


BUILDERS = (hangar, corridor, cockpit, engineering, main_engine, thruster, hull_parts)
CONDITIONS = {"always": 0, "free": 1, "occupied": 2}


def build():
    old = bpy.data.scenes.get("Ship_Hull_Kit")
    if old:
        for obj in list(old.objects):
            bpy.data.objects.remove(obj)
        bpy.data.scenes.remove(old)
    for mesh in [m for m in bpy.data.meshes if m.users == 0]:
        bpy.data.meshes.remove(mesh)
    scene = bpy.data.scenes.new("Ship_Hull_Kit")
    if bpy.context.window:
        bpy.context.window.scene = scene
    materials = preview_materials()
    objects = []
    for lod in (0, 1, 2):
        collection = bpy.data.collections.new("LOD%d" % lod)
        scene.collection.children.link(collection)
        for builder in BUILDERS:
            for piece in builder(lod):
                if piece.faces:
                    objects.append((piece, realise(piece, collection, materials)))
    depsgraph = scene.view_layers[0].depsgraph
    depsgraph.update()
    counts = [0, 0, 0]
    os.makedirs(os.path.dirname(OUTPUT), exist_ok=True)
    with open(OUTPUT, "wb") as f:
        def text(s):
            raw = s.encode("utf-8"); f.write(struct.pack("<B", len(raw)) + raw)
        f.write(b"SHUL" + struct.pack("<ii", 1, len(objects)))
        for piece, obj in objects:
            positions, normals, colours, indices = export(obj, depsgraph)
            counts[piece.lod] += len(indices) // 3
            text(piece.module); f.write(struct.pack("<B", CONDITIONS[piece.condition])); text(piece.socket)
            f.write(struct.pack("<Bii", piece.lod, len(positions), len(indices)))
            for p, n, c in zip(positions, normals, colours):
                f.write(struct.pack("<6f4B", *p, *n, *c))
            f.write(struct.pack("<%di" % len(indices), *indices))
    return {"pieces": len(objects), "triangles_by_lod_all_pieces": counts, "bytes": os.path.getsize(OUTPUT)}


summary = build()
print(summary)
result = summary
