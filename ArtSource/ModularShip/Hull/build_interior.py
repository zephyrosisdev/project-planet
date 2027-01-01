"""Author the interior dressing for the walkable modules and export InteriorCatalogue.bytes.

    blender -b --factory-startup --python-exit-code 1 -P build_interior.py

Used industrial look: quilted wall pads, chamfered ribs, grated deck, exposed pipes,
caged amber lamps and green cathode screens. Presentation only: collision is unchanged,
so nothing below head height may stand more than REACH off a wall unless it wraps an
existing solid. Lamp light is baked into vertex colour (b warm, a cool).
"""
import bpy, bmesh, json, math, os, struct, sys
from mathutils import Vector
from mathutils.bvhtree import BVHTree

ROOT = os.environ.get("HULL_ROOT") or os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
HERE = os.path.join(ROOT, "ArtSource", "ModularShip", "Hull")
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import hull_kit
from hull_kit import Piece

OUTPUT = os.path.join(ROOT, "Assets", "MassiveArmy", "Resources", "MassiveArmy", "ShipArt", "InteriorCatalogue.bytes")
PAD, TRIM, PIPE, DARK, METAL, GRATE, LAMP, SCREEN, HAZARD, RED, COOL, KEYS = range(12)
REACH = .45
HEAD = 3.4  # metres above the deck that must stay walkable


class Room(Piece):
    def __init__(self, module, condition="always", socket=""):
        super().__init__(module, condition, socket, 0)
        self.lamps = []

    def lamp(self, at, cool=False, power=1.0, radius=7.0):
        self.lamps.append((Vector(at), 1 if cool else 0, power, radius))

    def block(self, x0, x1, y0, y1, z0, z1, mat, bevel=.04):
        x0, x1 = sorted((x0, x1)); y0, y1 = sorted((y0, y1)); z0, z1 = sorted((z0, z1))
        self.box(((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2), (x1 - x0, y1 - y0, z1 - z0), mat, bevel)

    def cushion(self, axis, face, out, u0, u1, v0, v1, depth=.14, mat=PAD):
        """Quilted pad on a wall. axis 'x': face is x, u is z. axis 'z': face is z, u is x."""
        def point(u, v, d):
            return (face + out * d, v, u) if axis == "x" else (u, v, face + out * d)
        def ring(d, s):
            return [point(u0 + s, v0 + s, d), point(u1 - s, v0 + s, d), point(u1 - s, v1 - s, d), point(u0 + s, v1 - s, d)]
        self.loft([ring(0, 0), ring(depth * .7, .03), ring(depth, .14)], mat, .03, caps=(False, True))


def arch_outline(u0, u1, v0, v1, rise=None, corner=.22):
    """Round-footed panel with an elliptical head, anticlockwise in (u, v)."""
    mid, half_width = (u0 + u1) / 2, (u1 - u0) / 2
    rise = min(half_width * .9, (v1 - v0) * .4) if rise is None else rise
    corner = min(corner, half_width * .6)
    points = []
    for cu, start in ((u0 + corner, 180), (u1 - corner, 270)):
        for k in range(4):
            a = math.radians(start + 30 * k)
            points.append((cu + corner * math.cos(a), v0 + corner + corner * math.sin(a)))
    for k in range(13):
        a = math.pi * k / 12
        points.append((mid + half_width * math.cos(a), v1 - rise + rise * math.sin(a)))
    return points


def arch(p, axis, face, out, u0, u1, v0, v1, depth=.1, mat=PAD, rise=None, corner=.22):
    """Arched panel standing off a wall, with a rolled edge."""
    outline = arch_outline(u0, u1, v0, v1, rise, corner)
    mid_u, mid_v = (u0 + u1) / 2, (v0 + v1) / 2
    def ring(d, shrink):
        ku, kv = 1 - 2 * shrink / (u1 - u0), 1 - 2 * shrink / (v1 - v0)
        points = [(mid_u + (u - mid_u) * ku, mid_v + (v - mid_v) * kv) for u, v in outline]
        return [(face + out * d, v, u) if axis == "x" else (u, v, face + out * d) for u, v in points]
    p.loft([ring(0, 0), ring(depth * .65, .015), ring(depth, .09)], mat, .02, caps=(False, True))


def screen(p, sx, wall, z, y, w=1.1, h=.8):
    """Recessed cathode screen with a keyboard shelf, on a side wall."""
    s = -sx
    p.block(wall, wall + s * .3, y - .62, y + .62, z - w / 2 - .18, z + w / 2 + .18, TRIM, .1)
    p.block(wall + s * .3, wall + s * .34, y - h / 2 + .1, y + h / 2 + .1, z - w / 2, z + w / 2, SCREEN, .02)
    p.block(wall + s * .28, wall + s * .42, y - .56, y - .4, z - w / 2, z + w / 2, KEYS, .02)
    p.lamp((wall + s * .8, y, z), True, .45, 3.0)


# Window outline of the bridge in plan (x, z); ShipBridge.cs holds the same points.
OUTLINE = [(-9, -3.0), (-9, .2), (-9, 3.2), (-7.6, 5.5), (-5.4, 7.15), (-2.8, 8.05), (0, 8.35), (2.8, 8.05), (5.4, 7.15), (7.6, 5.5), (9, 3.2), (9, .2), (9, -3.0)]
GLASS = [(-2.45, -.35), (.2, 0), (2.75, -.8)]  # height, radial lean
FRONT = [(x, z) for x, z in OUTLINE if z >= 3.2]


def lean(x, z, off):
    d = math.hypot(x, z + 1) or 1
    return x + x / d * off, z + (z + 1) / d * off


def outline_z(x):
    for (ax, az), (bx, bz) in zip(FRONT, FRONT[1:]):
        if ax <= x <= bx:
            return az + (bz - az) * (x - ax) / (bx - ax)
    return 3.2


def prism(p, plan, y0, y1, mat, bevel=0):
    p.loft([[(x, y, z) for x, z in plan] for y in (y0, y1)], mat, bevel)


def band(p, i, y0, off0, y1, off1, thick, mat, bevel=.03):
    """A strip following window facet i, leaning from (y0, off0) up to (y1, off1)."""
    (ax, az), (bx, bz) = OUTLINE[i], OUTLINE[i + 1]
    def at(x, z, y, off):
        u, w = lean(x, z, off)
        return (u, y, w)
    p.loft([[at(x, z, y0, off0 - thick), at(x, z, y0, off0), at(x, z, y1, off1), at(x, z, y1, off1 - thick)]
            for x, z in ((ax, az), (bx, bz))], mat, bevel)


def panel(p, centre, right, up, w, h, mat=None):
    """Bezel and dark glass behind one of the live instruments drawn by ShipScreens.cs."""
    c, r, u = Vector(centre), Vector(right), Vector(up).normalized()
    n = u.cross(r)
    def ring(grow, d):
        return [c + r * sx * (w / 2 + grow) + u * sy * (h / 2 + grow) + n * d for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
    p.loft([ring(.09, -.09), ring(.09, -.02), ring(.04, -.004)], TRIM, .02, caps=(True, False))
    p.loft([ring(.04, -.004), ring(.0, -.002)], DARK, 0, caps=(False, True))


def octagon(cx, cz, r):
    return [(cx + r * math.cos(math.pi * (k + .5) / 4), cz + r * math.sin(math.pi * (k + .5) / 4)) for k in range(8)]


# Right-hand wall of each room in plan (x, z), aft to fore; ShipBridge.cs holds the same points.
PLANS = {
    "corridor": [(9, -6), (9, -5), (6, -2.5), (6, 2.5), (9, 5), (9, 6)],
    "engineering": [(3.7, -6), (5.5, -3.8), (5.5, 3.8), (3.7, 6)],
    "cockpit": [(6.5, -8), (9, -5), (9, -3.0)],
    "hangar": [(18, -24), (25.5, -16.5), (25.5, 16.5), (18, 24)],
}


def half(module, z):
    plan = PLANS[module]
    for (ax, az), (bx, bz) in zip(plan, plan[1:]):
        if az <= z <= bz:
            return ax + (bx - ax) * (z - az) / (bz - az)
    return 9.0 if module == "cockpit" else plan[0][0] if z < plan[0][1] else plan[-1][0]


def run(p, a, b, build):
    """Builds a wall at x = 0 facing -x along +z, then lays it from a to b in plan."""
    length = math.dist(a, b)
    tx, tz = (b[0] - a[0]) / length, (b[1] - a[1]) / length
    nx, nz = tz, -tx
    def place(v):
        return Vector((a[0] + nx * v[0] + tx * v[2], v[1], a[1] + nz * v[0] + tz * v[2]))
    temp = Room(p.module)
    build(temp, length)
    base = len(p.verts)
    p.verts += [place(v) for v in temp.verts]
    p.faces += [[base + i for i in face] for face in temp.faces]
    p.mats += temp.mats; p.bevels += temp.bevels
    p.lamps += [(place(at), cool, power, radius) for at, cool, power, radius in temp.lamps]


def shaped_walls(p, module, yf, bay, stations=True):
    plan = PLANS[module]
    for (ax, az), (bx, bz) in zip(plan, plan[1:]):
        if math.dist((ax, az), (bx, bz)) < 1.2:
            continue  # covered by the joint frame
        for a, b in (((ax, az), (bx, bz)), ((-bx, bz), (-ax, az))):
            run(p, a, b, lambda t, length: side_wall(t, 1, 0.0, yf, yf + 6, 0, length, bay, stations))


def crown(w, sh, apex, k, steps=14, inset=0.0):
    """Flattened elliptical arch from one wall to the other."""
    a = math.pi * k / steps
    c, s = math.cos(a), max(0.0, math.sin(a))
    return ((w - inset) * math.copysign(abs(c) ** .6, c), sh + (apex - inset - sh) * s ** .6)


def returns(p, x0, x1, z, d, yf, yc):
    """Flat panelled face where a narrowed room end meets a wider opening. d points into the room."""
    for s in (-1, 1):
        a, b = sorted((s * x0, s * x1))
        p.block(a, b, yf, yc, z, z + d * .3, DARK, .05)
        for face, out in ((z, -d), (z + d * .3, d)):
            arch(p, "z", face, out, a + .18, b - .18, yf + .6, yf + 3.4, .09, TRIM)
            arch(p, "z", face + out * .09, out, a + .34, b - .34, yf + .8, yf + 3.2, .05, PAD)


def vault(p, module, z0, z1, sh, apex, bay, ends=(True, True), services=True):
    bays = max(1, round((z1 - z0) / bay))
    step = (z1 - z0) / bays
    ribs = [z0 + i * step for i in range(bays + 1)]
    breaks = [z for _, z in PLANS[module] if z0 < z < z1]
    zs = sorted(set([z0, z1] + breaks))
    width = lambda z: half(module, z) if z <= PLANS[module][-1][1] else 9.0
    for k in range(14):
        p.loft([[(*crown(width(z), sh, apex, k), z), (*crown(width(z), sh, apex, k, inset=.14), z),
                 (*crown(width(z), sh, apex, k + 1, inset=.14), z), (*crown(width(z), sh, apex, k + 1), z)] for z in zs],
               DARK if k in (3, 6, 7, 10) else TRIM, .02)
    for z in ribs:
        za, zb = max(z0, z - .16), min(z1, z + .16)
        for k in range(14):
            p.loft([[(*crown(width(zz), sh, apex, k), zz), (*crown(width(zz), sh, apex, k, inset=.36), zz),
                     (*crown(width(zz), sh, apex, k + 1, inset=.36), zz), (*crown(width(zz), sh, apex, k + 1), zz)] for zz in (za, zb)],
                   DARK, .05)
    # Close the gap above the arch where one room meets the next.
    for z, on, d in ((z0, ends[0], 1), (z1, ends[1], -1)):
        if not on:
            continue
        for k in range(14):
            (xa, ya), (xb, yb) = crown(width(z), sh, apex, k), crown(width(z), sh, apex, k + 1)
            p.loft([[(xa, ya, zz), (xb, yb, zz), (xb, apex + .06, zz), (xa, apex + .06, zz)] for zz in (z, z + d * .08)], DARK, 0)
    if not services:
        return
    mid = [(a + b) / 2 for a, b in zip(ribs, ribs[1:])]
    for side, r, m in ((-.55, .18, PIPE), (-.47, .09, METAL), (.52, .14, METAL), (.6, .08, PIPE)):
        y = sh + (apex - sh) * .72
        for za, zb in zip(zs, zs[1:]):
            p.tube((width(za) * side, y, za), (width(zb) * side, y, zb), r, r, m, 8)
    for i, z in enumerate(mid):
        w = width(z)
        if i % 2 == 0:
            p.block(-.75, .75, apex - .3, apex - .12, z - .5, z + .5, METAL, .06)
            p.block(-.6, .6, apex - .38, apex - .3, z - .36, z + .36, LAMP, .05)
            for k in range(4):
                p.block(-.66 + k * .42, -.6 + k * .42, apex - .43, apex - .3, z - .46, z + .46, DARK, 0)
            p.lamp((0, apex - .75, z), False, 1.5, 9.5)
        else:
            p.block(-.9, .9, apex - .24, apex - .12, z - .7, z + .7, DARK, .05)
            for k in range(7):
                p.block(-.8, .8, apex - .28, apex - .24, z - .57 + k * .18, z - .48 + k * .18, METAL, 0)
        for s in (-1, 1):
            x, y = crown(w, sh, apex, 2 if s > 0 else 12, inset=.2)
            p.block(x - .18, x + .18, y - .1, y + .04, z - .4, z + .4, LAMP, .03)
            p.lamp((x * .9, y - .4, z), False, .5, 6.0)


def side_wall(p, sx, W, yf, yc, z0, z1, bay, stations=True):
    """Ribbed, padded wall with a sloped soffit into the ceiling. sx is the side sign."""
    wall, s = sx * W, -sx
    count = max(1, round((z1 - z0) / bay))
    step = (z1 - z0) / count
    shoulder = yf + 3.7
    sh = yf + 3.6
    profile = [(.44, yf), (.3, yf + .55), (.15, yf + 1.5), (.17, yf + 2.5), (.27, yf + 3.15), (.36, sh)]
    for i in range(count + 1):
        z = z0 + i * step
        za, zb = max(z0, z - .2), min(z1, z + .2)
        # Waisted rib: a broad foot that flows up into the ceiling arch.
        p.loft([[(wall, y, zz) for y in (yf, sh)] + [(wall + s * d, y, zz) for d, y in reversed(profile)] for zz in (za, zb)], DARK, .07)
        for (da, ya), (db, yb) in zip(profile, profile[1:]):
            p.tube((wall + s * (da + .012), ya, z), (wall + s * (db + .012), yb, z), .028, .028, METAL, 6)
    for i in range(count):
        a, b = z0 + i * step + .2, z0 + (i + 1) * step - .2
        mid = (a + b) / 2
        kind = i % 4 if stations else 0
        p.block(wall, wall + s * .05, yf, sh, a, b, DARK, 0)
        p.block(wall, wall + s * .2, yf, yf + .5, a, b, TRIM, .12)
        p.block(wall + s * .2, wall + s * .23, yf + .38, yf + .48, a + .1, b - .1, HAZARD if kind == 2 else DARK, .01)
        # One tall arched bay: rim, shadow gap, padded face.
        inner = wall + s * .05
        arch(p, "x", inner, s, a + .06, b - .06, yf + .6, yf + 3.45, .09, TRIM, corner=.34)
        arch(p, "x", inner + s * .09, s, a + .2, b - .2, yf + .74, yf + 3.3, .02, DARK, corner=.3)
        face = inner + s * .11
        if kind == 0:
            arch(p, "x", face, s, a + .27, b - .27, yf + .81, yf + 3.22, .07, PAD, corner=.28)
            for y in (yf + 1.35, yf + 1.42):
                p.block(face + s * .07, face + s * .085, y, y + .025, a + .42, b - .42, DARK, 0)
            p.block(face + s * .07, face + s * .09, yf + 2.55, yf + 2.6, mid - .45, mid + .45, COOL, .004)
        elif kind == 1:
            arch(p, "x", face, s, a + .27, b - .27, yf + .81, yf + 1.3, .07, PAD, corner=.2)
            screen(p, sx, wall + s * .02, mid, yf + 2.05, min(1.2, (b - a) * .5))
        elif kind == 3:
            for k in range(7):
                p.block(face, face + s * .08, yf + 1.0 + k * .22, yf + 1.08 + k * .22, a + .42, b - .42, METAL, .02)
            p.tube((face, yf + 2.75, mid), (face + s * .14, yf + 2.75, mid), .24, .2, RED, 14)
        else:
            arch(p, "x", face, s, a + .27, b - .27, yf + .81, yf + 3.22, .05, TRIM, corner=.28)
            arch(p, "x", face + s * .05, s, mid - .34, mid + .34, yf + 1.5, yf + 2.55, .12, RED, corner=.3)
        for y, r, m in ((sh - .02, .075, PIPE), (sh + .17, .05, METAL)):
            p.tube((wall + s * .3, y, a - .2), (wall + s * .3, y, b + .2), r, r, m, 8)
        # Low cool marker lamp.
        p.block(wall + s * .2, wall + s * .25, yf + .2, yf + .28, mid - .45, mid + .45, COOL, .01)
        p.lamp((wall + s * .65, yf + .3, mid), True, .3, 2.6)


def deck(p, W, yf, z0, z1, x0=None):
    """Grated centre walkway between solid side plates."""
    x0 = W * .42 if x0 is None else x0
    p.block(-x0, x0, yf + .005, yf + .03, z0, z1, GRATE, 0)
    for s in (-1, 1):
        p.block(s * x0, s * (x0 + .22), yf + .005, yf + .06, z0, z1, METAL, .01)
        p.block(s * (x0 + .22), s * (W - .02), yf + .005, yf + .05, z0, z1, DARK, 0)
        for k in range(int((z1 - z0) // 2.0)):
            z = z0 + 1.0 + k * 2.0
            p.block(s * (x0 + .25), s * (W - .3), yf + .05, yf + .06, z, z + .06, METAL, 0)


def ceiling(p, W, yc, z0, z1, bay):
    count = max(1, round((z1 - z0) / bay))
    step = (z1 - z0) / count
    p.block(-W + 1.1, W - 1.1, yc - .04, yc - .01, z0, z1, DARK, 0)
    for i in range(count + 1):
        z = z0 + i * step
        p.block(-W + 1.2, W - 1.2, yc - .42, yc - .04, max(z0, z - .15), min(z1, z + .15), DARK, .07)
        for k in range(int((W - 2) // 1.5)):
            x = -W + 2.2 + k * 3.0
            if x < W - 2:
                p.block(x, x + .5, yc - .5, yc - .42, max(z0, z - .1), min(z1, z + .1), METAL, .02)
    # Pipe runs and a cable tray.
    for x, y, r, m in ((-W * .55, yc - .62, .2, PIPE), (-W * .55 + .5, yc - .56, .11, METAL), (W * .5, yc - .6, .16, METAL),
                       (W * .5 + .42, yc - .55, .09, PIPE), (W * .5 - .4, yc - .54, .08, DARK), (-1.9, yc - .52, .07, PIPE)):
        p.tube((x, y, z0), (x, y, z1), r, r, m, 8)
        for i in range(count):
            z = z0 + (i + .5) * step
            p.block(x - r - .05, x + r + .05, y - r - .05, yc - .04, z - .07, z + .07, METAL, .01)
    p.block(1.5, 2.6, yc - .5, yc - .44, z0, z1, METAL, .01)
    for i in range(count * 3):
        z = z0 + (i + .5) * step / 3
        p.block(1.55, 2.55, yc - .46, yc - .4, z - .05, z + .05, DARK, 0)
    for i in range(count):
        z = z0 + (i + .5) * step
        if i % 2 == 0:
            # Caged amber lamp.
            p.block(-.75, .75, yc - .26, yc - .04, z - .5, z + .5, METAL, .06)
            p.block(-.6, .6, yc - .34, yc - .26, z - .36, z + .36, LAMP, .05)
            for k in range(4):
                p.block(-.66 + k * .42, -.6 + k * .42, yc - .39, yc - .26, z - .46, z + .46, DARK, 0)
            p.lamp((0, yc - .7, z), False, 1.5, 9.5)
        else:
            p.block(-1.1, 1.1, yc - .2, yc - .04, z - .8, z + .8, TRIM, .05)
            for k in range(7):
                p.block(-.95, .95, yc - .24, yc - .2, z - .65 + k * .2, z - .55 + k * .2, DARK, 0)
        for s in (-1, 1):
            p.block(s * (W - 2.5), s * (W - 1.7), yc - .2, yc - .04, z - .28, z + .28, METAL, .04)
            p.block(s * (W - 2.4), s * (W - 1.8), yc - .25, yc - .2, z - .2, z + .2, LAMP, .02)
            p.lamp((s * (W - 2.1), yc - .6, z), False, .55, 6.0)


def joint(p, W, yf, yc, z, d):
    """Pressure-frame at a module joint. d points into the room."""
    for s in (-1, 1):
        p.block(s * (W - .72), s * W, yf, yc - .2, z, z + d * .96, DARK, .12)
        for k in range(9):
            y = yf + .2 + k * .5
            p.block(s * (W - .75), s * (W - .72), y, y + .25, z + d * .2, z + d * .7, HAZARD, 0)
        p.block(s * (W - .78), s * (W - .72), yf + 1.7, yf + 2.3, z + d * .3, z + d * .6, KEYS, .01)
        p.tube((s * (W - .9), yc - .9, z + d * .5), (s * (W - .9), yc - .75, z + d * .5), .14, .14, RED, 8)
    # Elliptical portal head, springing above walking height, with a lit inner rim.
    span, spring = W - .72, yf + 3.45
    def head(k, inset=0.0):
        a = math.pi * k / 16
        c, sn = math.cos(a), max(0.0, math.sin(a))
        return ((span - inset) * math.copysign(abs(c) ** .75, c), spring + (yc - .22 - spring - inset) * sn ** .75)
    top = yc - .02
    for k in range(16):
        (xa, ya), (xb, yb) = head(k), head(k + 1)
        p.loft([[(xa, ya, zz), (xb, yb, zz), (xb, top, zz), (xa, top, zz)] for zz in (z, z + d * .5)], DARK, 0)
        for inset, radius, depth, mat in ((0.0, .09, .52, METAL), (.2, .03, .58, COOL)):
            (xa, ya), (xb, yb) = head(k, inset), head(k + 1, inset)
            p.tube((xa, ya, z + d * depth), (xb, yb, z + d * depth), radius, radius, mat, 8)
    p.block(-W + .72, W - .72, yf + .005, yf + .045, z + d * .1, z + d * .6, HAZARD, 0)


def bulkhead(p, W, yf, yc, z, d):
    """Closed end of a free socket: padded wall around a sealed round-cornered door."""
    face = z + d * .02
    p.block(-W + .72, W - .72, yf, yc - .62, z, face, DARK, 0)
    n = int((W - 2.4) // 1.25)
    for s in (-1, 1):
        for c in range(n):
            u = sorted((s * (2.3 + c * 1.25), s * (2.3 + (c + 1) * 1.25)))
            arch(p, "z", face, d, u[0] + .04, u[1] - .04, yf + .72, yf + 3.35, .12, PAD)
    frame = [(-2.0, yf), (2.0, yf)] + [(2.0 * math.cos(math.pi * k / 10), yf + 2.5 + 1.3 * math.sin(math.pi * k / 10)) for k in range(11)]
    p.loft([[(x, y, face) for x, y in frame], [(x * .9, yf + (y - yf) * .95, face + d * .24) for x, y in frame]], TRIM, .08)
    p.block(-1.3, 1.3, yf + .15, yf + 3.0, face + d * .24, face + d * .28, METAL, .02)
    p.block(-.04, .04, yf + .15, yf + 3.0, face + d * .28, face + d * .3, DARK, 0)
    p.block(-.8, .8, yf + 2.2, yf + 2.6, face + d * .28, face + d * .31, HAZARD, 0)
    p.block(1.45, 1.75, yf + 1.3, yf + 1.8, face + d * .24, face + d * .3, KEYS, .02)
    p.lamp((0, yf + 3.9, z + d * 1.0), False, .7, 5.0)


def corridor():
    W, yf, yc, D = 9.0, -3.0, 3.0, 6.0
    body = Room("corridor")
    deck(body, W, yf, -D, D)
    shaped_walls(body, "corridor", yf, 2.5)
    vault(body, "corridor", -D + .1, D - .1, yf + 3.6, yc - .05, 2.4)
    joint(body, W, yf, yc, -D, 1); joint(body, W, yf, yc, D, -1)
    out = [body]
    for socket, z, d in (("aft", -D + .18, 1), ("forward", D - .18, -1)):
        end = Room("corridor", "free", socket); bulkhead(end, W, yf, yc, z, d); out.append(end)
    return out


def bridge_window():
    """Everything that exists only while nothing is attached ahead of the bridge."""
    yf, yc = -3.0, 3.0
    p = Room("cockpit", "free", "forward")
    nose = [(x, z - .1) for x, z in reversed(FRONT)]
    prism(p, [(-9.5, 3.2), (9.5, 3.2)] + nose, yf - .5, yf, DARK)
    prism(p, [(-9.5, 3.2), (9.5, 3.2)] + [(x, z + .1) for x, z in reversed(FRONT)], yc, yc + .5, TRIM)
    prism(p, [(-2.2, 3.0), (2.2, 3.0), (1.6, 6.9), (-1.6, 6.9)], yf + .005, yf + .03, GRATE)
    for i in range(len(OUTLINE) - 1):
        band(p, i, yf, -.2, -2.45, -.2, .55, TRIM, .06)          # curb
        band(p, i, -2.45, -.3, -2.36, -.3, .5, METAL)            # sill cap
        band(p, i, -2.72, -.755, -2.66, -.755, .03, COOL, 0)
        band(p, i, 2.75, -.5, yc, -.2, .6, DARK, .08)            # header
        # Outer skin from the same outline: chin below the glass, brow above it.
        band(p, i, -3.5, .75, -2.45, -.2, .3, DARK, .08)
        band(p, i, 2.75, -.55, 3.55, .25, .3, DARK, .08)
        (ax, az), (bx, bz) = OUTLINE[i], OUTLINE[i + 1]
        if min(az, bz) < 3.2:
            continue
        # Coffered ceiling fanning back from the header.
        p.loft([[(x, 2.72, z - 1.15), (x, 2.98, z - 1.15), (x * .4, 2.98, 2.0), (x * .4, 2.9, 2.0)] for x, z in ((ax * .96, az), (bx * .96, bz))],
               TRIM if i % 2 else DARK, .02)
    for x, z in FRONT:
        p.tube((x * .96, 2.62, z - 1.15), (x * .4, 2.82, 2.0), .09, .09, METAL, 6)
    # Two slim struts a side; the rest of the glass is uninterrupted.
    for x, z in OUTLINE:
        if (abs(x), z) in ((5.4, 7.15), (9, .2)):
            pts = [(lean(x, z, off)[0], y, lean(x, z, off)[1]) for y, off in GLASS]
            for u, v in zip(pts, pts[1:]):
                p.tube(u, v, .07, .07, DARK, 8)
    p.lamp((0, 2.2, 5.6), True, .5, 6.0)
    return p


def cockpit():
    W, yf, yc, D = 9.0, -3.0, 3.0, 8.0
    body = Room("cockpit")
    deck(body, W, yf, -D, 3.0, x0=2.2)
    shaped_walls(body, "cockpit", yf, 2.2, stations=False)
    vault(body, "cockpit", -D + .1, -3.0, yf + 3.6, yc - .05, 2.5, ends=(True, False))
    # Open observation deck: a shallow ringed canopy, nothing standing at the glass.
    for rx, rz, y, r, mat in ((7.4, 4.6, 2.86, .2, TRIM), (6.9, 4.2, 2.8, .06, COOL), (4.2, 2.6, 2.86, .14, METAL)):
        ring = [(rx * math.cos(math.tau * k / 40), y, 1.2 + rz * math.sin(math.tau * k / 40)) for k in range(40)]
        for a, b in zip(ring, ring[1:] + ring[:1]):
            body.tube(a, b, r, r, mat, 8)
    joint(body, 6.5, yf, yc, -D, 1)
    returns(body, 6.5, 9.0, -D, 1, yf, yc)
    # Forward section replacing the window when another module is attached.
    closed = Room("cockpit", "occupied", "forward")
    for s in (-1, 1):
        side_wall(closed, s, W, yf, yc, -3.0, D - .96, 2.0, stations=False)
    deck(closed, W, yf, 3.0, D, x0=2.2)
    vault(closed, "cockpit", -3.0, D - .1, yf + 3.6, yc - .05, 2.4, ends=(False, True))
    joint(closed, W, yf, yc, D, -1)
    # Overhead switch panels above the pilot.
    for x in (-1.9, 0, 1.9):
        body.loft([[(x - .85, 2.95, z), (x + .85, 2.95, z), (x + .85, y, z), (x - .85, y, z)]
                   for z, y in ((2.0, 2.55), (4.6, 2.05), (5.4, 2.35))], TRIM, .06)
        for r in range(5):
            z = 2.35 + r * .42
            y = 2.55 - (z - 2.0) * .192
            body.block(x - .68, x + .68, y - .07, y - .02, z, z + .24, KEYS, .01)
    for s in (-1, 1):
        body.tube((s * 3.2, 2.4, 2.0), (s * 3.2, 2.4, 6.0), .13, .13, PIPE, 8)
        # Pilot armrest consoles, wrapping the chair solid.
        body.block(s * .62, s * .9, -2.5, -2.05, -.45, .65, TRIM, .06)
        body.block(s * .65, s * .87, -2.05, -2.02, .1, .55, KEYS, .01)
    body.lamp((0, 1.6, 3.4), True, .7, 5.5)
    # Flight console: a wraparound crescent over the existing solid x +/-2, z 2.5..3.5, y -2.45..-1.35.
    dash = [(-2.05, 2.46), (-1.4, 2.62), (1.4, 2.62), (2.05, 2.46), (2.05, 2.95), (1.5, 3.56), (-1.5, 3.56), (-2.05, 2.95)]
    def scaled(plan, k, y):
        return [(x * k, y, 3.0 + (z - 3.0) * k) for x, z in plan]
    body.loft([scaled(dash, .8, -2.47), scaled(dash, .96, -2.2), scaled(dash, 1.0, -1.45), scaled(dash, .96, -1.34)], TRIM, .08)
    body.loft([scaled(dash, .97, -1.36), scaled(dash, .95, -1.3)], DARK, .02)
    body.loft([scaled(dash, .3, yf), scaled(dash, .22, -2.75), scaled(dash, .42, -2.45)], DARK, .05)
    for a, b in zip(dash, dash[1:] + dash[:1]):
        body.tube((a[0], -1.5, a[1]), (b[0], -1.5, b[1]), .03, .03, COOL, 6)
    for x in (-1.32, 0, 1.32):
        panel(body, (x, -1.12, 3.24), (1, 0, 0), (0, .87, .49), 1.15, .36)
        body.loft([[(x - .5, y0, z), (x + .5, y0, z), (x + .5, y0 + .03, z), (x - .5, y0 + .03, z)]
                   for z, y0 in ((2.55, -1.3), (2.95, -1.28))], KEYS, 0)
    body.lamp((0, -.9, 2.2), True, .6, 3.5)
    # Station screens stand low under the side glass.
    for s, right in ((1, (0, 0, -1)), (-1, (0, 0, 1))):
        panel(body, (s * 8.75, -2.55, .8), right, (0, .5, 0) if False else (s * .5, .866, 0), 2.4, .7)
        body.block(s * 8.82, s * W, yf, -2.45, -.6, 2.2, TRIM, .08)
        body.lamp((s * 7.8, -1.6, .8), True, .5, 4.0)
    # Pilot seat: contoured pan, side bolsters, curved back and headrest around the chair solids.
    def pill(cx, cz, w, d, y):
        return [(cx + w / 2 * math.copysign(abs(math.cos(t)) ** .55, math.cos(t)), y, cz + d / 2 * math.copysign(abs(math.sin(t)) ** .55, math.sin(t)))
                for t in (math.tau * (i + .5) / 16 for i in range(16))]
    body.loft([pill(0, 0, .95, .95, -3.0), pill(0, 0, .55, .55, -2.86), pill(0, 0, .45, .45, -2.55)], METAL, .03)
    body.loft([pill(0, 0, .9, .9, -2.55), pill(0, 0, 1.22, 1.22, -2.36), pill(0, 0, 1.24, 1.24, -2.2)], TRIM, .05)
    body.loft([pill(0, .05, .8, 1.04, -2.2), pill(0, .05, .76, 1.0, -2.14)], DARK, .03)
    body.loft([pill(0, -.46, .92, .34, -2.3), pill(0, -.5, 1.22, .34, -1.75), pill(0, -.55, 1.1, .3, -1.25), pill(0, -.58, .7, .24, -1.02)], TRIM, .05)
    body.loft([pill(0, -.33, .6, .14, -2.14), pill(0, -.34, .78, .14, -1.7), pill(0, -.4, .62, .12, -1.22)], DARK, .03)
    body.loft([pill(0, -.6, .28, .16, -1.04), pill(0, -.6, .55, .2, -.92), pill(0, -.62, .4, .16, -.76)], DARK, .03)
    for x in (-.55, .55):
        body.loft([pill(x, -.02, .2, 1.0, -2.24), pill(x * 1.04, -.02, .16, .9, -2.04)], TRIM, .04)
        body.loft([pill(x, -.34, .2, .24, -2.1), pill(x * .98, -.42, .16, .2, -1.3)], TRIM, .04)
    # Navigation table set into the middle of the bridge: inlaid ring, plinth and projector above.
    cz = -4.7
    for r0, r1, y1, mat in ((2.05, 2.45, yf + .075, METAL), (1.78, 1.86, yf + .085, COOL)):
        outer, inner = octagon(0, cz, r1), octagon(0, cz, r0)
        for k in range(8):
            n = (k + 1) % 8
            prism(body, [inner[k], outer[k], outer[n], inner[n]], yf + .005, y1, mat)
    prism(body, octagon(0, cz, 1.95), yf + .005, yf + .06, DARK)
    def disc(r, y):
        return [(r * math.cos(math.tau * k / 32), y, cz + r * math.sin(math.tau * k / 32)) for k in range(32)]
    # Round table on a flared pedestal; its glass top is the hologram drawn by the station.
    body.loft([disc(1.0, yf), disc(.62, yf + .14), disc(.4, yf + .45), disc(.38, yf + .7), disc(.62, -2.06)], TRIM, .02)
    body.loft([disc(.62, -2.06), disc(1.24, -2.0), disc(1.37, -1.88), disc(1.35, -1.8), disc(1.22, -1.765)], DARK, .02)
    for r, y, radius, mat in ((1.36, -1.86, .03, COOL), (1.25, -1.765, .045, METAL), (.45, yf + .5, .03, COOL)):
        ring = disc(r, y)
        for a, b in zip(ring, ring[1:] + ring[:1]):
            body.tube(a, b, radius, radius, mat, 6)
    for r0, r1, y0, y1, mat in ((1.6, 2.35, 2.55, 3.0, DARK), (1.7, 1.95, 2.48, 2.56, METAL), (1.45, 1.58, 2.52, 2.58, COOL)):
        outer, inner = octagon(0, cz, r1), octagon(0, cz, r0)
        for k in range(8):
            n = (k + 1) % 8
            prism(body, [inner[k], outer[k], outer[n], inner[n]], y0, y1, mat, .03)
    body.lamp((0, .4, cz), True, .9, 5.5)
    aft = Room("cockpit", "free", "aft"); bulkhead(aft, 6.5, yf, yc, -D + .18, 1)
    return [body, aft, bridge_window(), closed]


def shells():
    """The walkable shell itself, rebuilt from the collision solids, so the dressed rooms
    no longer draw over a second set of walls."""
    with open(os.path.join(ROOT, "Assets", "MassiveArmy", "Resources", "MassiveArmy", "ShipArt", "ModularShipCatalogue.json")) as f:
        solids = {a["id"]: a["solids"] for a in json.load(f)["assets"]}
    out = []
    for module in ("hangar", "corridor", "engineering", "cockpit"):
        p = Room(module); p.shell = True
        if module == "cockpit":
            # The bridge keeps straight walls only as far as the window starts.
            prism(p, [(-9.5, -8), (9.5, -8), (9.5, 3.2), (-9.5, 3.2)], -3.5, -3.0, DARK)
            prism(p, [(-9.5, -8), (9.5, -8), (9.5, 3.2), (-9.5, 3.2)], 3.0, 3.5, TRIM)
            for s in (-1, 1):
                p.block(s * 9.0, s * 9.5, -3.5, 3.5, -8, -3.0, TRIM, 0)
            closed = Room(module, "occupied", "forward"); closed.shell = True
            closed.block(-9.5, 9.5, -3.5, -3.0, 3.2, 8, DARK, 0)
            closed.block(-9.5, 9.5, 3.0, 3.5, 3.2, 8, TRIM, 0)
            for s in (-1, 1):
                closed.block(s * 9.0, s * 9.5, -3.5, 3.5, -3.0, 8, TRIM, 0)
            out.append(closed)
        else:
            floor = min(s["bottom"] for s in solids[module])
            for solid in solids[module]:
                plan = [(q["x"], q["y"]) for q in solid["polygon"]]
                low = max(solid["bottom"], -8.3)
                prism(p, plan, low, solid["top"], DARK if solid["bottom"] <= floor else TRIM)
        out.append(p)
    return out


def engineering():
    W, yf, yc, D = 5.5, -3.0, 3.0, 6.0
    body = Room("engineering")
    deck(body, W, yf, -D, D, x0=2.6)
    shaped_walls(body, "engineering", yf, 2.5)
    for s in (-1, 1):
        # Machinery casings around the existing solids x +/-3..5, z -1.5..3.5.
        x0, x1 = s * 2.97, s * 5.03
        body.block(x0, x1, yf, -1.0, -1.53, 3.53, DARK, .14)
        body.block(x0, x1, -1.0, -.38, -1.2, 3.2, TRIM, .16)
        for k in range(8):
            z = -1.2 + k * .58
            body.block(s * 2.93, s * 2.97, -2.5, -1.3, z, z + .3, METAL, .01)
        body.tube((s * 4.0, -.4, -.4), (s * 4.0, 2.5, -.4), .34, .34, PIPE, 10)
        body.tube((s * 4.0, -.4, 2.3), (s * 4.0, 2.5, 2.3), .22, .22, METAL, 10)
        body.block(s * 2.92, s * 2.96, -1.0, -.75, .2, 1.8, HAZARD, 0)
        body.block(s * 2.94, s * 2.98, -1.9, -1.6, -.2, .4, LAMP, .01)
        body.lamp((s * 2.3, -1.7, .1), False, .8, 4.5)
    vault(body, "engineering", -D + .1, D - .1, yf + 3.6, yc - .05, 2.4)
    joint(body, 3.7, yf, yc, -D, 1)
    returns(body, 3.7, 5.5, -D, 1, yf, yc)
    returns(body, 3.7, 5.5, D, -1, yf, yc)
    end = Room("engineering", "free", "forward"); bulkhead(end, 3.7, yf, yc, D - .18, -1)
    return [body, end]


def hangar():
    W, yf, yc, D = 25.5, -5.0, 5.0, 24.0
    body = Room("hangar")

    def wall_run(p, s, z0, z1, y_low=yf, W=W):
        wall, inward = s * W, -s
        count = max(1, round((z1 - z0) / 5.9))
        step = (z1 - z0) / count
        for i in range(count + 1):
            z = z0 + i * step
            za, zb = max(z0, z - .3), min(z1, z + .3)
            p.block(wall, wall + inward * .42, y_low, 2.6, za, zb, DARK, .12)
            for k in range(5):
                y = -4.4 + k * 1.4
                if y > y_low:
                    p.block(wall + inward * .42, wall + inward * .44, y, y + .3, za + .1, zb - .1, HAZARD if k == 0 else METAL, .01)
        for i in range(count):
            a, b = z0 + i * step + .3, z0 + (i + 1) * step - .3
            mid = (a + b) / 2
            p.block(wall, wall + inward * .16, max(y_low, yf), 2.6, a, b, DARK, 0)
            if y_low <= yf:
                p.block(wall, wall + inward * .28, yf, yf + .8, a, b, TRIM, .07)
            low = max(y_low, yf) + .95
            arch(p, "x", wall + inward * .06, inward, a + .12, b - .12, low, .4, .16, TRIM, corner=.5)
            arch(p, "x", wall + inward * .22, inward, a + .38, b - .38, low + .26, .14, .04, DARK, corner=.4)
            if i % 3 != 1:
                arch(p, "x", wall + inward * .26, inward, a + .5, b - .5, low + .38, .02, .1, PAD, corner=.4)
            if i % 3 == 1 and y_low <= yf:
                screen(p, s, wall + inward * .03, mid, -1.9, 1.7, .9)
                p.block(wall, wall + inward * .26, -2.55, -1.3, a + .15, a + 1.1, KEYS, .04)
            p.block(wall, wall + inward * .42, .55, .75, a - .3, b + .3, METAL, .03)
            p.block(wall + inward * .42, wall + inward * .5, .1, .4, mid - .5, mid + .5, LAMP, .02)
            p.lamp((wall + inward * 1.3, .25, mid), False, 1.0, 8.0)

    wall_run(body, 1, -16.5, 16.5)
    wall_run(body, -1, -16.5, -2.6)
    wall_run(body, -1, 10.6, 16.5)
    for a, b in (((18, -24), (25.5, -16.5)), ((25.5, 16.5), (18, 24)), ((-25.5, -16.5), (-18, -24)), ((-18, 24), (-25.5, 16.5))):
        run(body, a, b, lambda t, length: wall_run(t, 1, 0, length, yf, 0.0))
    # Port doorway to the side module: framed, and sealed only while the socket is free.
    for z in (-2.3, 10.3):
        body.block(-W, -W + .4, yf, 1.6, z - .3, z + .3, DARK, .12)
        for k in range(8):
            body.block(-W + .4, -W + .43, -4.6 + k * .75, -4.25 + k * .75, z - .18, z + .18, HAZARD, 0)
    body.block(-W, -W + .45, 1.5, 2.3, -2.6, 10.6, DARK, .1)
    body.block(-W + .45, -W + .48, 1.75, 2.05, 1.0, 7.0, HAZARD, 0)
    for k in range(4):
        body.tube((-W + .3, 3.0 + 0, -2.6 + k * 3.3), (-W + .3, 3.0, .7 + k * 3.3), .2, .2, PIPE, 8)
    closed = Room("hangar", "free", "engineering")
    for k in range(6):
        for r in range(4):
            closed.cushion("x", -W + .06, 1, -1.9 + k * 2.0, -.1 + k * 2.0, -4.6 + r * 1.5, -3.2 + r * 1.5, .16, TRIM if r == 0 else PAD)
    closed.lamp((-W + 1.5, .5, 4.0), False, .8, 7.0)

    # Deck: plated bay floor, grated side walks and painted lane edges.
    body.block(-8.0, 8.0, yf + .005, yf + .05, -D, D, DARK, 0)
    def inlay(points, width, mat, lift):
        for (ax, az), (bx, bz) in zip(points, points[1:]):
            d = math.hypot(bx - ax, bz - az)
            ox, oz = -(bz - az) / d * width / 2, (bx - ax) / d * width / 2
            body.loft([[(x + ox, yf + .002, z + oz), (x - ox, yf + .002, z - oz), (x - ox, yf + lift, z - oz), (x + ox, yf + lift, z + oz)]
                       for x, z in ((ax, az), (bx, bz))], mat, 0)

    for s in (-1, 1):
        lane = [(s * (7.2 + 3.4 * (i / 12 - 1) ** 2), -D + i * 2.0) for i in range(25)]
        inlay(lane, .5, HAZARD, .045)
        inlay([(x + s * .8, z) for x, z in lane], .1, COOL, .05)
        body.block(s * 17.0, s * (W - .05), yf + .005, yf + .035, -D, D, GRATE, 0)
    for rx, rz, width, mat in ((15.0, 19.0, .16, METAL), (13.6, 17.4, .5, DARK), (5.0, 7.0, .14, METAL)):
        inlay([(rx * math.cos(math.tau * i / 48), rz * math.sin(math.tau * i / 48)) for i in range(49)], width, mat, .062)
    # Forward bulkhead faces either side of the corridor mouth (inner face at z 23.75).
    for s in (-1, 1):
        for c in range(4):
            u = sorted((s * (9.8 + c * 3.9), s * (9.8 + (c + 1) * 3.9)))
            arch(body, "z", 23.75, -1, u[0] + .2, u[1] - .2, -4.1, .4, .14, TRIM, corner=.5)
            arch(body, "z", 23.61, -1, u[0] + .5, u[1] - .5, -3.8, .1, .08, PAD, corner=.4)
        body.block(s * 9.4, s * (W - .1), yf, yf + .8, 23.5, 23.75, TRIM, .07)
        body.block(s * 9.4, s * (W - .1), .55, .75, 23.35, 23.75, METAL, .03)
        for y, r, m in ((1.3, .26, PIPE), (2.0, .14, METAL), (3.2, .34, DARK)):
            body.tube((s * 9.4, y, 23.4), (s * (W - .2), y, 23.4), r, r, m, 8)
        body.block(s * 9.15, s * 9.6, yf, 2.3, 23.2, 23.75, DARK, .1)
        for k in range(9):
            body.block(s * 9.2, s * 9.55, -4.7 + k * .75, -4.35 + k * .75, 23.16, 23.2, HAZARD, 0)
        body.block(s * 13.0, s * 14.8, -2.6, -1.2, 23.3, 23.6, TRIM, .08)
        body.block(s * 13.2, s * 14.6, -2.3, -1.4, 23.27, 23.3, SCREEN, .02)
        body.lamp((s * 13.9, -1.9, 22.6), True, .8, 5.0)
    # Rear frame faces (inner face z -24), clear of the door leaf behind them.
    for s in (-1, 1):
        for c in range(9):
            u = sorted((s * (7.0 + c * 2.0), s * (9.0 + c * 2.0)))
            for r in range(4):
                body.cushion("z", -23.97, 1, u[0] + .05, u[1] - .05, -4.1 + r * 1.8, -2.45 + r * 1.8, .16, PAD if (c + r) % 3 else TRIM)
        body.block(s * 6.05, s * 6.8, yf, 4.0, -23.98, -23.7, DARK, .08)
        for k in range(11):
            body.block(s * 6.15, s * 6.7, -4.8 + k * .8, -4.4 + k * .8, -23.7, -23.67, HAZARD, 0)
        # Inner airlock posts (frame at z -17).
        for d in (-1, 1):
            body.block(s * 6.08, s * 7.95, yf, yc - .1, -17 + d * .27, -17 + d * .36, DARK, .03)
            for k in range(11):
                body.block(s * 6.3, s * 7.7, -4.8 + k * .85, -4.4 + k * .85, -17 + d * .36, -17 + d * .39, HAZARD, 0)
    for s in (-1, 1):
        body.block(s * 9.3, s * W, .4, yc, 23.7, 23.75, DARK, 0)
        for c in range(6):
            u = sorted((s * (9.6 + c * 2.6), s * (12.2 + c * 2.6)))
            for r in range(2):
                body.cushion("z", 23.7, -1, u[0] + .06, u[1] - .06, 1.0 + r * 1.9, 2.8 + r * 1.9, .14, TRIM)
    # Header above the corridor mouth: two long arched panels flanking the status board.
    for s in (-1, 1):
        u = sorted((s * 4.9, s * 9.1))
        arch(body, "z", 23.75, -1, u[0], u[1], 1.75, 4.6, .14, TRIM, corner=.4)
        arch(body, "z", 23.61, -1, u[0] + .3, u[1] - .3, 2.05, 4.3, .08, PAD, corner=.3)
    # Elliptical head turns the square mouth into an arch, all of it above walking height.
    def head(k, inset=0.0):
        a = math.pi * k / 20
        c, sn = math.cos(a), max(0.0, math.sin(a))
        return ((9.35 - inset) * math.copysign(abs(c) ** .7, c), yf + HEAD + .05 + (1.3 - (yf + HEAD + .05) - inset) * sn ** .7)
    for k in range(20):
        (xa, ya), (xb, yb) = head(k), head(k + 1)
        body.loft([[(xa, ya, zz), (xb, yb, zz), (xb, 1.5, zz), (xa, 1.5, zz)] for zz in (23.2, 23.75)], DARK, 0)
        for inset, radius, z, mat in ((0.0, .14, 23.18, METAL), (.28, .045, 23.16, COOL)):
            (xa, ya), (xb, yb) = head(k, inset), head(k + 1, inset)
            body.tube((xa, ya, z), (xb, yb, z), radius, radius, mat, 8)
    body.block(-9.3, 9.3, 1.45, 1.68, 23.4, 23.75, METAL, .04)
    # Lit status board over the way to the bridge.
    body.block(-4.6, 4.6, 2.1, 4.3, 23.35, 23.6, DARK, .1)
    for x in (-3.0, 0, 3.0):
        body.block(x - 1.25, x + 1.25, 2.45, 3.9, 23.31, 23.35, SCREEN, .02)
    body.block(-4.2, 4.2, 4.0, 4.12, 23.31, 23.35, LAMP, .01)
    body.lamp((0, 3.2, 21.8), False, 1.2, 7.0)
    # Arched hall: broad ribs spring from the walls and carry the service runs.
    vault(body, "hangar", -23.9, 23.7, 2.6, yc - .05, 5.9, services=False)
    # Deep elliptical shoulders roll the walls into the ceiling, following the floor plan.
    plan = [(x, z) for x, z in PLANS["hangar"] if abs(z) <= D]
    stops = []
    for (ax, az), (bx, bz) in zip(plan, plan[1:]):
        n = max(1, int((bz - az) / 4.0))
        stops += [(ax + (bx - ax) * i / n, az + (bz - az) * i / n) for i in range(n)]
    stops.append(plan[-1])

    def shoulder(s, half_width, a, pull=0.0):
        return s * (half_width - .06 - (11.0 - pull) * (1 - math.cos(a))), 1.7 + (3.2 - pull * .3) * math.sin(a)

    angles = [math.pi / 2 * i / 10 for i in range(11)]
    for s in (-1, 1):
        for i, a in enumerate(angles[:-1]):
            b_ = angles[i + 1]
            body.loft([[(*shoulder(s, w, a), z), (*shoulder(s, w, b_), z), (*shoulder(s, w, b_, -.3), z), (*shoulder(s, w, a, -.3), z)]
                       for w, z in stops], TRIM if i in (0, 4) else DARK, 0)
        for a, mat, r in ((0.0, COOL, .09), (angles[4], LAMP, .06), (angles[5], METAL, .12)):
            for (w0, z0), (w1, z1) in zip(stops, stops[1:]):
                body.tube((*shoulder(s, w0, a, .14), z0), (*shoulder(s, w1, a, .14), z1), r, r, mat, 8)
        for w, z in stops[1:-1:2]:
            for a, b_ in zip(angles, angles[1:]):
                body.tube((*shoulder(s, w, a, .1), z), (*shoulder(s, w, b_, .1), z), .22, .22, METAL, 8)
    # Nested elliptical light coffers overhead.
    for rx, rz, y, r, mat in ((12.5, 17.0, 4.8, .34, TRIM), (11.9, 16.3, 4.72, .09, COOL), (6.5, 9.0, 4.78, .26, METAL), (6.0, 8.4, 4.7, .08, LAMP)):
        ring = [(rx * math.cos(math.tau * i / 48), y, rz * math.sin(math.tau * i / 48)) for i in range(49)]
        for a, b_ in zip(ring, ring[1:]):
            body.tube(a, b_, r, r, mat, 8)
    for x in (-10.0, 10.0):
        for i in range(4):
            z = -17.25 + i * 11.5
            body.tube((x, 4.85, z), (x, 3.7, z), .07, .07, DARK, 6)
            body.tube((x, 3.7, z), (x, 3.25, z), .35, .9, METAL, 12, caps=(True, False))
            body.tube((x, 3.32, z), (x, 3.24, z), .62, .62, LAMP, 12)
            body.lamp((x, 2.7, z), False, 2.3, 17.0)
    return [body, closed]


# (inner half width, deck height, boxes where geometry may stand off the walls)
CLEAR = {
    "corridor": (9.0, -3.0, 6.0, []),
    "cockpit": (9.0, -3.0, 8.0, [((-2.1, 2.1), (2.4, 3.6)), ((-1.0, 1.0), (-.7, .8)), ((-1.4, 1.4), (-6.1, -3.3))]),
    "engineering": (5.5, -3.0, 6.0, [((-5.1, -2.9), (-1.6, 3.6)), ((2.9, 5.1), (-1.6, 3.6))]),
    "hangar": (25.5, -5.0, 24.0, []),
}


def wall_gap(module, v):
    """Distance in from the shaped wall; zero or less outside it."""
    x, z = abs(v.x), v.z
    if x >= half(module, z):
        return 0.0
    if not PLANS[module][0][1] <= z <= PLANS[module][-1][1]:
        return half(module, z) - x
    best = 1e9
    for (ax, az), (bx, bz) in zip(PLANS[module], PLANS[module][1:]):
        dx, dz = bx - ax, bz - az
        t = max(0.0, min(1.0, ((x - ax) * dx + (z - az) * dz) / (dx * dx + dz * dz)))
        best = min(best, math.hypot(x - ax - dx * t, z - az - dz * t))
    return best


def intrusions(piece):
    """Vertices standing in walking space, which collision would not stop."""
    W, yf, D, allowed = CLEAR[piece.module]
    used = {i for face in piece.faces for i in face}
    bad = []
    for i in used:
        v = piece.verts[i]
        if not (yf + .1 < v.y < yf + HEAD):
            continue
        # Joint frames and end walls sit on the module ends; walls on its sides.
        if abs(v.z) > D - 1.0 or wall_gap(piece.module, v) <= REACH + .01:
            continue
        if any(x0 <= v.x <= x1 and z0 <= v.z <= z1 for (x0, x1), (z0, z1) in allowed):
            continue
        if piece.module == "cockpit" and piece.condition == "free" and (v.z >= outline_z(v.x) - .85 or abs(v.x) >= 8.2 and v.z >= -3.2):
            continue
        bad.append(tuple(round(c, 2) for c in v))
    return bad


def lit_export(obj, depsgraph, lamps):
    # Open interior pieces are wall-mounted, so their backs are never seen.
    positions, normals, colours, indices = hull_kit.export(obj, depsgraph, closed_backs=False)
    mesh = obj.evaluated_get(depsgraph).to_mesh()
    tree = BVHTree.FromPolygons([v.co.copy() for v in mesh.vertices], [list(p.vertices) for p in mesh.polygons])
    lit = []
    for position, normal, colour in zip(positions, normals, colours):
        # Unity (x, y, z) -> Blender (x, z, y).
        p = Vector((position[0], position[2], position[1])); n = Vector((normal[0], normal[2], normal[1]))
        light = [0.0, 0.0]
        for at, channel, power, radius in lamps:
            to = Vector((at.x, at.z, at.y)) - p
            distance = to.length
            if distance >= radius or distance < 1e-3:
                continue
            to /= distance
            facing = n.dot(to) * .75 + .25
            if facing <= 0:
                continue
            blocked = tree.ray_cast(p + n * .05, to, distance - .1)[0] is not None
            light[channel] += power * facing * (1 - distance / radius) ** 2 * (.3 if blocked else 1)
        lit.append((colour[0], colour[1], min(255, int(light[0] * 160)), min(255, int(light[1] * 160))))
    obj.evaluated_get(depsgraph).to_mesh_clear()
    return positions, normals, lit, indices


def build():
    materials = hull_kit.preview_materials()
    scene = bpy.data.scenes.new("Ship_Interior_Kit")
    if bpy.context.window:
        bpy.context.window.scene = scene
    collection = bpy.data.collections.new("Interior")
    scene.collection.children.link(collection)
    pieces = [piece for builder in (hangar, corridor, cockpit, engineering) for piece in builder()] + shells()
    faults = {}
    for piece in pieces:
        bad = [] if getattr(piece, "shell", False) else intrusions(piece)
        if bad:
            faults["%s %s %s" % (piece.module, piece.condition, piece.socket)] = (len(bad), bad[:4])
    # Lamps light every piece of their module.
    lamps = {}
    for piece in pieces:
        lamps.setdefault(piece.module, []).extend(piece.lamps)
    objects = [(piece, hull_kit.realise(piece, collection, materials, bevel=False, longest=9.0 if getattr(piece, "shell", False) else 1.3)) for piece in pieces]
    depsgraph = scene.view_layers[0].depsgraph
    depsgraph.update()
    triangles = 0
    with open(OUTPUT, "wb") as f:
        def text(s):
            raw = s.encode("utf-8"); f.write(struct.pack("<B", len(raw)) + raw)
        f.write(b"SHUL" + struct.pack("<ii", 1, len(objects)))
        for piece, obj in objects:
            positions, normals, colours, indices = lit_export(obj, depsgraph, lamps[piece.module])
            triangles += len(indices) // 3
            text(piece.module); f.write(struct.pack("<B", {"always": 0, "free": 1, "occupied": 2}[piece.condition])); text(piece.socket)
            f.write(struct.pack("<Bii", 0, len(positions), len(indices)))
            for p, n, c in zip(positions, normals, colours):
                f.write(struct.pack("<6f4B", *p, *n, *c))
            f.write(struct.pack("<%di" % len(indices), *indices))
    return {"pieces": len(objects), "triangles": triangles, "bytes": os.path.getsize(OUTPUT), "intrusions": faults}


summary = build()
print(summary)
