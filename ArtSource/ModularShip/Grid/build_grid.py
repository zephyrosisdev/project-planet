"""Retired. The game now forges every part in C# (ShipForge*.cs); this is the modelled kit those parts were
ported from, kept for reference. It writes to TestResults, never into the game.

  blender -b --factory-startup --python-exit-code 1 -P ArtSource/ModularShip/Grid/build_grid.py

Coordinates are Unity part-local metres. The anchor cell is centred on the origin and
multi-cell parts grow towards +X, +Y, +Z. Part ids and sizes match IndustrialShipGrid.cs.
"""
import bpy, math, os, struct, sys
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
sys.path.insert(0, os.path.join(HERE, "..", "Hull"))
sys.dont_write_bytecode = True
import hull_kit as kit
from hull_kit import Piece, PAINT, PAINT_2, ACCENT, ARMOUR, METAL, CERAMIC, GLOW, WARNING, DRIVE

WARM, DARK_GLASS, RADIATOR = 7, 8, 9
# Interior paints, so cabin colours can differ from the outer hull.
IVORY, SHELL, DECK = 13, 14, 15
SEE_THROUGH = 12
kit.PREVIEW.append(((.25, .45, .55), .1, .05, 0))
OUTPUT = os.path.join(ROOT, "TestResults", "GridCatalogue.bytes")
CONDITIONS = {"always": 0, "exposed": 1, "covered": 2, "open": 3, "doorway": 4, "linked": 5, "unlinked": 6}
H = 1.5
FACES = {"+x": ((0, 0, -1), (0, 1, 0), (1, 0, 0)), "-x": ((0, 0, 1), (0, 1, 0), (-1, 0, 0)),
         "+y": ((1, 0, 0), (0, 0, 1), (0, 1, 0)), "-y": ((1, 0, 0), (0, 0, -1), (0, -1, 0)),
         "+z": ((1, 0, 0), (0, 1, 0), (0, 0, 1)), "-z": ((-1, 0, 0), (0, 1, 0), (0, 0, -1))}


class Part:
    """All pieces of one catalogue entry at one level of detail."""

    def __init__(self, name, lod):
        self.name, self.lod, self.pieces = name, lod, {}

    def on(self, condition="always", socket=""):
        key = (condition, socket)
        if key not in self.pieces:
            self.pieces[key] = Piece(self.name, condition, socket, self.lod)
        return self.pieces[key]


def onto(piece, face, build):
    """Build in face coordinates (u across, v up, w outward from the cell centre)."""
    temp = Piece("temp", lod=piece.lod)
    build(temp)
    u, v, n = (Vector(a) for a in FACES[face])
    base = len(piece.verts)
    piece.verts += [u * p.x + v * p.y + n * p.z for p in temp.verts]
    for f, m, b in zip(temp.faces, temp.mats, temp.bevels):
        piece.faces.append([base + i for i in f]); piece.mats.append(m); piece.bevels.append(b)


def octagon(hu, hv, cut, w):
    return [(-hu + cut, -hv, w), (hu - cut, -hv, w), (hu, -hv + cut, w), (hu, hv - cut, w),
            (hu - cut, hv, w), (-hu + cut, hv, w), (-hu, hv - cut, w), (-hu, -hv + cut, w)]


def pad(p, u, v, hu, hv, w0, w1, mat, cut=.14, chamfer=.07):
    """Chamfered raised plate in face coordinates."""
    cut = min(cut, hu * .6, hv * .6)
    def ring(w, s):
        return [(x + u, y + v, z) for x, y, z in octagon(hu - s, hv - s, max(.01, cut - s * .4), w)]
    p.loft([ring(w0, 0), ring(w1 - chamfer * .7, 0), ring(w1, chamfer)], mat, 0, caps=(True, True))


def disc(p, u, v, r0, r1, w0, w1, mat, sides=16):
    p.tube((u, v, w0), (u, v, w1), r0, r1, mat, sides)


def hoop(p, u, v, radius, thick, w, mat, sides=20):
    for i in range(sides):
        a, b = math.tau * i / sides, math.tau * (i + 1) / sides
        p.tube((u + math.cos(a) * radius, v + math.sin(a) * radius, w),
               (u + math.cos(b) * radius, v + math.sin(b) * radius, w), thick, thick, mat, 6)


# ---------------------------------------------------------------- mechanical detail library
# Shared manufactured parts, so every module reads as built by the same yard.
def pipe(p, a, b, radius=.035, mat=METAL, clamps=2):
    """A run of pipe with collars: couplings give it a sense of size."""
    a, b = Vector(a), Vector(b)
    p.tube(a, b, radius, radius, mat, 5, caps=(False, False))
    step = (b - a).normalized() * radius * 1.3
    for i in range(clamps):
        mid = a.lerp(b, (i + .5) / clamps)
        p.tube(mid - step, mid + step, radius * 1.55, radius * 1.55, ARMOUR, 6, caps=(False, False))


def grille(p, u, v, w, hu, hv, out, slats=5):
    """A framed vent. `out` is the direction of the viewer along w."""
    p.box((u, v, w), (hu * 2, hv * 2, .02), ARMOUR, 0)
    for i in range(slats):
        p.box((u, v - hv + (i + .5) * 2 * hv / slats, w + out * .016), (hu * 1.8, hv * .7 / slats, .016), METAL, 0)


def gauge(p, u, v, w, radius, out, turn=0.0):
    """An analogue dial: bezel, pale face and a needle."""
    p.tube((u, v, w), (u, v, w + out * .025), radius, radius, METAL, 8, caps=(False, True))
    p.tube((u, v, w + out * .025), (u, v, w + out * .03), radius * .8, radius * .8, CERAMIC, 8, caps=(False, True))
    p.tube((u, v, w + out * .036), (u + math.cos(turn) * radius * .68, v + math.sin(turn) * radius * .68, w + out * .036),
           radius * .07, radius * .04, ARMOUR, 4)


def switches(p, u, v, w, count, out, lit=2):
    """A row of physical toggles under indicator lamps."""
    for i in range(count):
        x = u + (i - (count - 1) / 2) * .085
        p.box((x, v - .035, w + out * .02), (.035, .07, .04), METAL, 0)
        p.box((x, v + .055, w + out * .012), (.034, .026, .02), WARM if i % 3 == lit else WARNING if i % 5 == 1 else ARMOUR, 0)


def readout(p, u, v, w, hu, hv, seed=0):
    """A lit instrument face on an inner wall: header rule, bar graph and a trace. Viewer is towards -w."""
    p.box((u, v + hv * .74, w), (hu * 1.7, hv * .09, .006), WARM, 0)
    for i in range(6):
        tall = hv * (.18 + .62 * ((i * 7 + seed * 5) % 9) / 9)
        p.box((u - hu * .78 + i * hu * .17, v - hv * .78 + tall / 2, w), (hu * .09, tall, .006), WARM if (i + seed) % 4 else WARNING, 0)
    points = [(u + hu * (.14 + .14 * i), v + hv * (-.45 + .8 * ((i * 5 + seed * 3) % 7) / 7), w) for i in range(6)]
    for a, b in zip(points, points[1:]):
        p.tube(a, b, hv * .035, hv * .035, GLOW, 3)
    for i in range(3):
        p.box((u + hu * (.2 + .26 * i), v - hv * .72, w), (hu * .14, hv * .14, .006), GLOW if i == seed % 3 else ARMOUR, 0)


def trench(p, v, half, w, lod):
    """A recessed service run across a hull face: the practical-miniature layer."""
    p.box((0, v, w), (2.3, half * 2, .025), ARMOUR, 0)
    pipe(p, (-1.14, v + half * .45, w + .045), (1.14, v + half * .45, w + .045), .036, METAL, 3)
    pipe(p, (-1.14, v - half * .5, w + .035), (.35, v - half * .5, w + .035), .024, RADIATOR, 2)
    for x, sx, mat in ((-.72, .26, PAINT_2), (.18, .16, METAL), (.66, .38, PAINT_2)):
        p.box((x, v - half * .1, w + .045), (sx, half * .7, .06), mat, 0)
    grille(p, .66, v - half * .1, w + .08, .15, half * .26, 1, 3)


def bulkhead(p, room):
    """Equipment on an inner wall, chosen by what the room is for. Viewer is towards -w."""
    pipe(p, (-1.06, .93, 1.19), (1.06, .93, 1.19), .032, METAL, 2)
    pipe(p, (-1.06, .83, 1.2), (1.06, .83, 1.2), .022, RADIATOR, 0)
    if room in ("engineering", "reactor", "hatch", "garage"):
        p.box((.5, .22, 1.22), (.78, .72, .07), SHELL, 0)
        for i, turn in enumerate((2.3, 1.1, .4)):
            gauge(p, .26 + i * .24, .42, 1.185, .09, -1, turn)
        switches(p, .5, .12, 1.185, 7, -1)
        p.box((.5, -.08, 1.18), (.68, .035, .02), WARNING, 0)
        for x in (-.82, -.62):
            pipe(p, (x, -1.2, 1.19), (x, .82, 1.19), .045, METAL, 3)
    elif room in ("quarters", "habitat", "airlock"):
        for x in (.28, .68):
            p.box((x, .02, 1.21), (.36, 1.3, .08), SHELL, 0)
            grille(p, x, .46, 1.165, .11, .09, -1, 3)
            p.box((x + .12, .02, 1.16), (.025, .16, .025), METAL, 0)
            p.box((x, -.32, 1.168), (.16, .06, .008), WARNING, 0)
    elif room in ("bridge", "cockpit"):
        # The ship's live screens own the middle of these walls.
        for x in (-.66, -.42, .42, .66):
            gauge(p, x, .66, 1.18, .07, -1, 1.9 + x)
        p.box((0, -.5, 1.21), (1.5, .18, .07), ARMOUR, 0)
        switches(p, 0, -.5, 1.17, 14, -1)
    elif room == "navroom":
        p.box((0, .3, 1.22), (1.6, .62, .07), ARMOUR, 0)
        for x in (-.48, 0, .48):
            p.box((x, .39, 1.18), (.38, .26, .02), DARK_GLASS, 0)
            readout(p, x, .39, 1.162, .18, .12, int((x + .5) * 4))
            switches(p, x, .13, 1.185, 4, -1, abs(int(x * 2)))
        for x in (-.66, .66):
            gauge(p, x, .12, 1.18, .07, -1, 1.9)
    else:
        grille(p, -.52, -.74, 1.18, .28, .16, -1)
        # A status station: every corridor wall reports something.
        pad(p, -.46, .3, .42, .3, 1.24, 1.19, ARMOUR, .08)
        p.box((-.46, .34, 1.182), (.66, .34, .014), DARK_GLASS, 0)
        readout(p, -.46, .34, 1.17, .3, .15, len(room))
        switches(p, -.46, .08, 1.185, 6, -1, 1)
        p.box((.56, .28, 1.21), (.34, .46, .08), SHELL, 0)
        switches(p, .56, .2, 1.165, 3, -1, 0)
        p.box((.56, .42, 1.165), (.2, .08, .008), WARNING, 0)
        pipe(p, (.56, .51, 1.19), (.56, .82, 1.19), .026, METAL, 1)


# ---------------------------------------------------------------- rooms
def frame(p):
    """Dark structural surround with corner castings: the visible grid."""
    for s in (-1, 1):
        p.box((0, s * 1.39, 1.37), (2.45, .22, .26), ARMOUR, .04)
        p.box((s * 1.39, 0, 1.37), (.22, 2.45, .26), ARMOUR, .04)
        for t in (-1, 1):
            pad(p, s * 1.33, t * 1.33, .15, .15, 1.24, 1.49, PAINT_2, .1)


def moulded(p, lod, floor_mat=ARMOUR, rim=PAINT):
    """The yard's module face: a chamfered shoulder, a raised light frame and a deep recess.
    Neighbouring faces slope away from each other, so a stack of cells reads as moulded blocks."""
    def ring(half, w, cut):
        return octagon(half, half, cut, w)
    p.loft([ring(1.5, 1.36, .1), ring(1.33, 1.57, .3)], PAINT_2, 0, caps=(False, False))
    p.loft([ring(1.33, 1.57, .3), ring(1.12, 1.57, .34)], rim, 0, caps=(False, False))
    p.loft([ring(1.12, 1.57, .34), ring(1.04, 1.43, .34)], PAINT_2, 0, caps=(False, False))
    p.add(ring(1.04, 1.43, .34), [list(range(8))], floor_mat, 0)
    if lod:
        return
    for s in (-1, 1):
        for t in (-1, 1):
            # Chunky corner castings with a locking pin.
            pad(p, s * 1.1, t * 1.1, .19, .19, 1.52, 1.66, ARMOUR, .09, .04)
            disc(p, s * 1.1, t * 1.1, .07, .055, 1.65, 1.69, METAL, 8)
        for k in (-.42, .42):
            pad(p, s * 1.215, k, .07, .16, 1.55, 1.62, PAINT_2, .03, .02)
            pad(p, k, s * 1.215, .16, .07, 1.55, 1.62, PAINT_2, .03, .02)


def window(p, u, v, hu, hv, lit=True):
    """A deep-set viewport: gunmetal surround proud of the recess, glass set back inside it."""
    def ring(a, b, w, cut):
        return [(x + u, y + v, z) for x, y, z in octagon(a, b, cut, w)]
    p.loft([ring(hu + .2, hv + .2, 1.43, .24), ring(hu + .12, hv + .12, 1.6, .2)], ARMOUR, 0, caps=(False, False))
    p.loft([ring(hu + .12, hv + .12, 1.6, .2), ring(hu + .02, hv + .02, 1.6, .14)], PAINT_2, 0, caps=(False, False))
    p.loft([ring(hu + .02, hv + .02, 1.6, .14), ring(hu - .03, hv - .03, 1.47, .12)], METAL, 0, caps=(False, False))
    p.add(ring(hu - .03, hv - .03, 1.47, .12), [list(range(8))], WARM if lit else DARK_GLASS, 0)
    for i in (-1, 1):
        p.box((u + i * hu / 3, v, 1.5), (.055, hv * 2 - .06, .05), ARMOUR, 0)


def chevrons(p, u, v, count, w):
    for i in range(count):
        x = u + (i - (count - 1) / 2) * .19
        p.add([(x - .09, v - .07, w), (x - .01, v - .07, w), (x + .09, v + .07, w), (x + .01, v + .07, w)],
              [[0, 1, 2, 3]], ACCENT, 0)


def plate(p, u, v, hu, hv, mat=PAINT, top=1.53, cut=.14):
    pad(p, u, v, hu, hv, 1.43, top, mat, cut, .05)


def chine(p):
    """Layered side mass along the foot of an exposed wall."""
    profile = ((-1.5, 1.4), (-1.5, 1.98), (-1.05, 1.98), (-.58, 1.56), (-.58, 1.4))
    p.loft([[(u, v, w) for v, w in profile] for u in (-1.48, 1.48)], PAINT, .05)
    p.box((0, -1.05, 1.99), (2.8, .06, .03), ACCENT, 0)
    for u in (-.75, .75):
        p.box((u, -1.32, 1.99), (.7, .2, .03), ARMOUR, 0)


def liner_band(p):
    """Sill and head panels around a station's side window."""
    p.box((0, -.8, 1.34), (2.6, 1.0, .2), IVORY, .06)
    p.box((0, 1.1, 1.34), (2.6, .44, .2), IVORY, .06)
    p.box((0, -.3, 1.22), (2.6, .07, .06), METAL, .02)


def outer_skin(p, room, side, lod):
    """Exposed face of a room, so an unclad design still reads as a finished ship."""
    if side in ("+y", "-y"):
        moulded(p, lod)
        mat = PAINT if side == "+y" else PAINT_2
        for s in (-1, 1):
            plate(p, s * .5, 0, .44, .9, mat, 1.54, .2)
        if lod == 0:
            for s in (-1, 1):
                grille(p, s * .5, -.45, 1.55, .26, .22, 1, 5)
                plate(p, s * .5, .45, .28, .26, PAINT_2, 1.58, .1)
            p.box((0, 0, 1.45), (.05, 1.7, .03), WARM, 0)
        return
    moulded(p, lod)
    if side in ("+x", "-x") and room not in ("hatch", "garage", "airlock", "stairs"):
        chine(p)
        if lod == 0 and room in ("habitat", "cargo"):
            # A ladder gives the hull a human measure.
            for s in (-1, 1):
                p.box((1.0 + s * .24, .3, 1.58), (.04, 1.7, .04), METAL, 0)
            for i in range(6):
                p.box((1.0, -.4 + i * .3, 1.58), (.48, .035, .035), METAL, 0)
    if lod:
        if room in ("habitat", "quarters", "bridge", "cockpit"):
            plate(p, 0, .12, .7, .36, WARM, 1.52)
        else:
            plate(p, 0, 0, .84, .7)
        return
    if room in ("habitat", "quarters", "bridge", "cockpit"):
        if room == "quarters":
            for s in (-1, 1):
                window(p, s * .46, .18, .24, .42)
        else:
            window(p, 0, .18, .66, .42 if room == "habitat" else .34)
        plate(p, -.34, -.66, .5, .19, PAINT, 1.53, .1)
        chevrons(p, .5, -.66, 4, 1.437)
        p.box((0, .82, 1.46), (1.3, .07, .05), ACCENT, 0)
    elif room == "engineering":
        plate(p, -.46, .12, .42, .74, PAINT, 1.54, .18)
        plate(p, .46, .12, .42, .74, PAINT_2, 1.5, .18)
        for i in range(6):
            p.box((.46, -.4 + i * .2, 1.52), (.62, .08, .06), METAL, 0)
        chevrons(p, -.46, -.78, 3, 1.437)
        pipe(p, (-.95, .93, 1.49), (.95, .93, 1.49), .045, METAL, 3)
    elif room == "reactor":
        disc(p, 0, .02, .86, .76, 1.43, 1.56, PAINT, 8)
        hoop(p, 0, .02, .56, .07, 1.56, ACCENT)
        disc(p, 0, .02, .34, .28, 1.46, 1.6, ARMOUR, 8)
        disc(p, 0, .02, .2, .16, 1.55, 1.63, WARM, 8)
        for i in range(8):
            a = math.tau * i / 8
            p.box((math.cos(a) * .66, .02 + math.sin(a) * .66, 1.56), (.1, .1, .06), ARMOUR, 0)
    elif room == "airlock":
        disc(p, 0, 0, .92, .84, 1.43, 1.55, PAINT, 8)
        hoop(p, 0, 0, .66, .08, 1.55, ACCENT)
        disc(p, 0, 0, .54, .48, 1.5, 1.6, PAINT_2, 8)
        p.box((0, 0, 1.63), (.62, .09, .06), METAL, 0)
        p.box((0, 0, 1.62), (.09, .4, .05), METAL, 0)
    elif room in ("cargo", "hatch", "garage", "stairs"):
        plate(p, 0, .02, .86, .78, PAINT_2, 1.5, .24)
        for s in (-1, 1):
            plate(p, s * .42, .02, .36, .68, PAINT, 1.56, .14)
            p.box((s * .12, .02, 1.57), (.05, .7, .04), METAL, 0)
        chevrons(p, 0, -.88, 7, 1.437)
        p.box((0, .88, 1.46), (.5, .08, .05), WARM, 0)
    else:
        plate(p, 0, .34, .84, .42, PAINT, 1.55, .16)
        plate(p, -.42, -.46, .4, .28, PAINT, 1.52, .1)
        grille(p, .46, -.46, 1.47, .36, .24, 1, 5)
        p.box((-.3, .34, 1.56), (.7, .09, .03), ACCENT, 0)
        disc(p, .56, .34, .14, .11, 1.54, 1.6, ARMOUR, 8)
        chevrons(p, 0, -.88, 5, 1.437)


def liner(p, lod, room="corridor"):
    """Inner wall: two-tone panel, ribs, waist rail and a soft ceiling cove."""
    p.box((0, 0, 1.28), (2.6, 2.6, .06), SHELL, 0)
    if lod:
        return
    pad(p, 0, .34, .98, .64, 1.29, 1.2, IVORY, .24, -.0)
    pad(p, 0, -.82, .98, .4, 1.29, 1.2, SHELL, .12, -.0)
    if room in ("bridge", "cockpit", "station"):
        p.loft([[(u, v, w) for v, w in ((.95, 1.29), (1.02, 1.2), (1.46, .92), (1.46, 1.29))] for u in (-1.5, 1.5)], IVORY, .02)
        for u in (-1.43, 1.43):
            p.box((u, -.08, 1.22), (.14, 2.45, .14), IVORY, .04)
            for v in (-1.0, -.2, .6):
                p.box((u, v, 1.14), (.07, .07, .03), METAL, 0)
    for s in (-1, 1):
        p.box((s * 1.15, 0, 1.2), (.16, 2.6, .14), METAL, .03)
    p.box((0, -.36, 1.18), (2.2, .07, .07), METAL, .02)
    p.box((0, 1.14, 1.2), (1.9, .06, .05), WARM, .01)
    bulkhead(p, room)
    # Low guide lamps along the skirting: what you steer by with the cabin lights down.
    for u in (-.75, -.25, .25, .75):
        p.box((u, -1.232, 1.157), (.2, .022, .016), WARM, 0)
    # Sloped skirting and cove, each a solid wedge along the wall.
    for profile, mat in (([(-1.3, 1.29), (-1.3, 1.165), (-1.2, 1.165), (-.96, 1.29)], PAINT_2),
                         ([(1.02, 1.29), (1.3, 1.158), (1.44, 1.158), (1.44, 1.29)], ARMOUR)):
        p.loft([[(u, v, w) for v, w in profile] for u in (-1.5, 1.5)], mat, .02)
    for u in (-.9, -.3, .3, .9):
        p.box((u, -1.1, 1.2), (.06, .2, .05), METAL, 0)


def deck(p, side, lod, room="corridor"):
    """Floor (-y) or ceiling (+y) of a room, in face coordinates."""
    service = room in ("corridor", "engineering", "reactor")
    command = room in ("bridge", "cockpit", "station")
    if side == "-y":
        p.box((0, 0, 1.36), (3.0, 3.0, .12), SHELL, 0)
        if lod:
            return
        # Large flush plates with tight seams; open grating only where services run.
        half = .41 if service else 0
        for s in (-1, 1):
            for t in (-1, 1):
                pad(p, s * (half + (1.46 - half) / 2), t * .74, (1.46 - half) / 2 - .012, .725, 1.3, 1.252, DECK, .05, .012)
                for u in (-.12, .12):
                    p.box((s * (half + (1.46 - half) / 2) + u, t * 1.36, 1.249), (.1, .035, .006), METAL, 0)
        if service:
            for s in (-1, 1):
                p.box((s * .39, 0, 1.262), (.04, 2.96, .045), METAL, 0)
                pipe(p, (s * .16, -1.5, 1.33), (s * .16, 1.5, 1.33), .03, RADIATOR if s > 0 else METAL, 2)
            for i in range(15):
                p.box((0, -1.4 + i * .2, 1.262), (.74, .05, .025), METAL, 0)
    else:
        p.box((0, 0, 1.4), (3.0, 3.0, .1), SHELL, 0)
        if lod:
            return
        pad(p, 0, 0, 1.3, 1.3, 1.36, 1.28, IVORY, .45, -.0)
        # Two recessed fluorescent troughs behind louvres.
        for s in (-1, 1):
            p.box((s * .36, 0, 1.268), (.2, 1.0, .02), ARMOUR, 0)
            p.box((s * .36, 0, 1.252), (.09, .9, .012), WARM, 0)
            for i in range(4):
                p.box((s * .36, -.33 + i * .22, 1.235), (.2, .025, .02), METAL, 0)
        if command:
            for u in (-1.43, 1.43):
                p.box((u, 0, 1.23), (.14, 3.0, .14), IVORY, .04)
            for s in (-1, 1):
                p.box((s * .95, 0, 1.24), (.22, 3.0, .07), SHELL, .02)
            return
        for s in (-1, 1):
            p.tube((s * 1.22, -1.5, 1.24), (s * 1.22, 1.5, 1.24), .06, .06, METAL, 8)
            if not service:
                p.box((s * .84, 0, 1.25), (.26, 3.0, .07), SHELL, .02)
                continue
            # An open cable tray with three looms in it.
            for t in (-1, 1):
                p.box((s * .82 + t * .13, 0, 1.27), (.025, 3.0, .08), METAL, 0)
            for i in range(4):
                p.box((s * .82, -1.12 + i * .75, 1.3), (.26, .035, .02), METAL, 0)
            for t, mat in ((-.055, ARMOUR), (.055, RADIATOR)):
                p.tube((s * .82 + t, -1.5, 1.27), (s * .82 + t, 1.5, 1.27), .022, .022, mat, 4, caps=(False, False))


def doorway(p, lod):
    for s in (-1, 1):
        p.box((s * 1.08, -.1, 1.41), (.56, 2.5, .18), SHELL, .05)
        if lod == 0:
            p.box((s * .82, .55, 1.34), (.05, .7, .06), WARM, .01)
            pad(p, s * 1.1, -.9, .16, .16, 1.33, 1.28, WARNING, .05, -.0)
    p.box((0, 1.13, 1.41), (1.62, .44, .18), SHELL, .05)
    p.box((0, -1.262, 1.41), (1.62, .05, .2), ARMOUR, 0)
    for z in (1.33, 1.49):
        p.box((0, -1.232, z), (1.56, .012, .025), WARNING, 0)
    if lod == 0:
        for i in range(11):
            p.box((-.7 + i * .14, -1.232, 1.41), (.05, .012, .11), METAL, 0)


def hatch_frame(p, lod):
    """The boarding opening: 2.4 wide from the deck to 2.3 above it."""
    for s in (-1, 1):
        p.box((s * 1.35, 0, 1.38), (.3, 3.0, .24), PAINT, .06)
        if lod == 0:
            p.box((s * 1.19, -.1, 1.38), (.04, 2.3, .28), WARNING, .005)
    p.box((0, 1.27, 1.38), (2.4, .44, .24), PAINT, .06)
    p.box((0, -1.38, 1.38), (2.4, .24, .24), ARMOUR, .02)
    if lod == 0:
        p.box((0, 1.09, 1.52), (1.5, .06, .04), GLOW, .01)


def bay_mouth(p, lod):
    """The open front of the vehicle bay: a header, and a warning lip to drive over."""
    p.box((0, 1.52, 1.4), (3.0, .2, .2), PAINT, .04)
    p.box((0, -1.37, 1.75), (3.0, .22, .5), ARMOUR, .02)
    p.box((0, -1.255, 1.9), (3.0, .02, .16), WARNING, .002)
    if lod == 0:
        p.box((0, 1.4, 1.44), (2.6, .05, .06), GLOW, .01)


def bay_ceiling(p, lod):
    p.box((0, 0, 1.55), (3.0, 3.0, .08), ARMOUR, 0)
    if lod == 0:
        p.box((0, 0, 1.5), (.9, .14, .03), WARM, .005)


def crate(p, x, z, size=.55, mat=PAINT_2, lift=0):
    p.box((x, -1.28 + lift + size / 2, z), (size, size, size), mat, .05)
    p.box((x, -1.28 + lift + size / 2, z), (size * 1.04, size * .16, size * 1.04), WARNING, .01)


def furniture(p, room):
    floor = -1.26
    if room == "cockpit":
        p.box((0, floor + .22, -.1), (.34, .44, .34), METAL, .04)
        # Seat pan and a curved, tapering back with bolsters and a headrest.
        def shell(y, z, half, deep):
            return [(-half, y, z), (-half * .62, y, z - deep), (half * .62, y, z - deep), (half, y, z),
                    (half * .72, y, z + .07), (-half * .72, y, z + .07)]
        p.loft([shell(floor + h, z, w, d) for h, z, w, d in ((.5, -.36, .34, .06), (.78, -.45, .3, .1), (1.12, -.51, .36, .11),
                                                             (1.38, -.54, .25, .08), (1.52, -.53, .14, .05))], PAINT_2, .03)
        p.loft([[(-w, floor + h, z), (w, floor + h, z), (w * .9, floor + h + t, z), (-w * .9, floor + h + t, z)]
                for z, w, h, t in ((-.42, .33, .47, .11), (-.05, .35, .45, .11), (.2, .29, .47, .07))], PAINT_2, .03)
        for s in (-1, 1):
            p.tube((s * .25, floor + .62, -.38), (s * .27, floor + 1.2, -.46), .065, .05, IVORY, 8)
            p.tube((s * .3, floor + .62, -.42), (s * .34, floor + .68, .12), .04, .035, METAL, 8)
            p.box((s * .1, floor + 1.02, -.405), (.045, .62, .02), WARNING, 0)
        p.box((0, floor + 1.36, -.45), (.26, .14, .09), ARMOUR, .04)
        # The back of the seat is what the rest of the crew sees: spine rails, a band and a locator lamp.
        for s in (-1, 1):
            p.tube((s * .17, floor + .56, -.46), (s * .2, floor + 1.1, -.635), .028, .028, METAL, 8)
            p.tube((s * .2, floor + 1.1, -.635), (s * .11, floor + 1.43, -.625), .028, .02, METAL, 8)
        p.box((0, floor + .98, -.632), (.34, .09, .02), ACCENT, 0)
        p.box((0, floor + .84, -.6), (.2, .14, .035), ARMOUR, .02)
        p.box((0, floor + 1.37, -.64), (.12, .03, .012), WARM, 0)
        # Lamps let into the deck ring the pilot's position.
        for i in range(20):
            a = math.tau * (i + .5) / 20
            p.box((math.cos(a) * 1.12, floor + .014, -.1 + math.sin(a) * 1.12), (.1, .012, .1), WARM if i % 2 else METAL, 0)
        # An overhead switch panel, above head height, with its own indicator rows.
        p.box((0, 1.2, .42), (1.12, .1, .66), ARMOUR, .04)
        p.box((0, 1.14, .42), (.98, .03, .54), SHELL, 0)
        for row in range(4):
            for i in range(9):
                x, z = -.4 + i * .1, .24 + row * .12
                p.box((x, 1.112, z), (.032, .03, .055), METAL, 0)
                if (i + row * 2) % 4 == 0:
                    p.box((x, 1.122, z + .048), (.03, .008, .02), WARM if row % 2 else WARNING, 0)
        for s in (-1, 1):
            p.box((s * .47, 1.12, .42), (.025, .014, .5), GLOW, 0)
            p.tube((s * .42, 1.24, .42), (s * .42, 1.46, .42), .03, .03, METAL, 6)
        # A wrapping dashboard: centre pod, two angled wings, a padded lip and a footwell.
        def slab(x0, x1, z0, z1, drop0, drop1, mat):
            def end(x, z, drop):
                return [(x, floor + .5 - drop * .2, z - .19), (x, floor + .73 - drop, z - .17), (x, floor + .77 - drop, z - .1),
                        (x, floor + .7 - drop, z + .2), (x, floor + .48 - drop * .2, z + .2)]
            p.loft([end(x0, z0, drop0), end(x1, z1, drop1)], mat, .025)
        slab(-.52, .52, .92, .92, 0, 0, PAINT_2)
        for s in (-1, 1):
            slab(s * .53, s * .95, .91, .72, .0, .06, PAINT_2)
            p.tube((s * .53, floor + .735, .745), (s * .94, floor + .675, .555), .028, .028, ARMOUR, 8)
            p.tube((s * .36, floor, .96), (s * .46, floor + .42, .92), .09, .12, ARMOUR, 8)
            for i in range(6):
                t = i / 5
                p.box((s * (.62 + .24 * t), floor + .755 - .045 * t, .84 - .11 * t), (.045, .018, .045), WARM if i % 3 == 0 else METAL, 0)
        p.tube((-.52, floor + .745, .745), (.52, floor + .745, .745), .03, .03, ARMOUR, 8)
        # Control column between the knees and a throttle quadrant to the left.
        p.tube((0, floor, .5), (0, floor + .52, .42), .045, .03, METAL, 8)
        p.tube((-.15, floor + .57, .41), (.15, floor + .57, .41), .026, .026, ARMOUR, 8)
        for s in (-1, 1):
            p.tube((s * .15, floor + .51, .41), (s * .15, floor + .65, .42), .032, .032, ARMOUR, 8)
        for dx, mat in ((-.045, WARNING), (.045, METAL)):
            p.tube((-.52 + dx, floor + .76, .22), (-.52 + dx, floor + .9, .34), .016, .016, METAL, 6)
            p.tube((-.555 + dx, floor + .9, .34), (-.485 + dx, floor + .9, .34), .026, .026, mat, 6)
        for i in (-1, 0, 1):
            p.box((i * .5, floor + .86, .92), (.42, .2, .04), DARK_GLASS, .01)
        for s in (-1, 1):
            p.box((s * .52, floor + .7, .2), (.18, .1, .7), PAINT_2, .03)
            for i in range(5):
                p.box((s * .52, floor + .775, -.04 + i * .12), (.05, .05, .035), METAL, 0)
                p.box((s * .46, floor + .755, -.04 + i * .12), (.022, .012, .03), WARM if i % 2 else WARNING, 0)
        for i, turn in enumerate((2.4, 1.6, .9, .3)):
            gauge(p, -.36 + i * .24, floor + .62, .715, .075, -1, turn)
        switches(p, 0, floor + .4, .72, 11, -1)
    elif room == "bridge":
        # Small posts in the aft corners, leaving the middle of the flight deck to walk.
        for s in (-1, 1):
            p.tube((s * 1.02, floor, -1.02), (s * 1.02, floor + .12, -1.02), .2, .13, ARMOUR, 10)
            p.tube((s * 1.02, floor + .12, -1.02), (s * 1.0, floor + .86, -1.0), .07, .06, METAL, 8)
            def top(y, half, z0, z1, lift):
                return [(s * 1.0 - half, y + lift, z0), (s * 1.0 + half, y + lift, z0), (s * 1.0 + half, y, z1), (s * 1.0 - half, y, z1)]
            p.loft([top(floor + .86, .17, -1.16, -.82, .12), top(floor + .93, .19, -1.18, -.8, .12)], PAINT_2, .02)
            p.loft([top(floor + .932, .13, -1.1, -.86, .085), top(floor + .94, .13, -1.1, -.86, .085)], DARK_GLASS, 0)
            for i in range(4):
                p.box((s * 1.0 - .09 + i * .06, floor + .945, -.835), (.028, .012, .022), WARM if i % 2 else GLOW, 0)
    elif room == "station":
        # A standing crew station under the window. The live screen sits on the bezel.
        def body(x):
            return [(x, floor, .98), (x, floor + .12, 1.0), (x, floor + .72, .72), (x, floor + .73, 1.12), (x, floor, 1.15)]
        p.loft([body(x) for x in (-.92, .92)], SHELL, .03)
        p.box((0, floor + .09, .985), (1.7, .1, .03), ARMOUR, 0)
        for s in (-1, 1):
            p.box((s * .94, floor + .38, 1.0), (.07, .76, .34), IVORY, .02)
            gauge(p, s * .62, floor + .46, .845, .085, -1, 1.2 + s)
        switches(p, 0, floor + .42, .85, 9, -1)
        switches(p, 0, floor + .24, .93, 7, -1, 0)
        def desk(x, z0, z1, y0, y1):
            return [(x, y0 - .07, z0), (x, y1 - .07, z1), (x, y1, z1), (x, y0, z0)]
        p.loft([desk(x, .68, 1.0, floor + .72, floor + .8) for x in (-.92, .92)], PAINT_2, .025)
        p.loft([desk(x, .74, .92, floor + .735, floor + .78) for x in (-.6, .6)], DARK_GLASS, 0)
        for i in range(9):
            p.box((-.48 + i * .12, floor + .765, .8), (.06, .014, .045), WARM if i % 3 == 0 else METAL, 0)
        up, back = Vector((0, .87, .49)), Vector((0, -.49, .87))
        def bezel(depth, grow):
            c = Vector((0, -.22, .98)) + back * depth
            return [tuple(c + Vector((x * (.54 + grow), 0, 0)) + up * y * (.26 + grow)) for x, y in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
        p.loft([bezel(.015, 0), bezel(.07, .045)], ARMOUR, .01)
        for s in (-1, 1):
            p.tube((s * .83, floor + .78, .9), (s * .83, floor + .93, .9), .035, .035, METAL, 6)
            p.tube((s * .83, floor + .93, .9), (s * .83, floor + .97, .9), .06, .05, WARNING if s < 0 else GLOW, 8)
    elif room == "habitat":
        p.box((-1.0, floor + .36, -.98), (.42, .08, .42), METAL, .03)
        p.box((-1.0, floor + .18, -.98), (.08, .36, .08), ARMOUR, .01)
        p.box((1.02, floor + .35, 1.02), (.4, .7, .4), PAINT_2, .08)
        p.box((1.02, floor + .76, 1.02), (.3, .12, .3), WARM, .02)
    elif room == "quarters":
        for y in (.35, 1.45):
            p.box((-.98, floor + y, 0), (.5, .14, 2.0), METAL, .04)
            p.box((-.98, floor + y + .12, 0), (.46, .1, 1.9), ACCENT, .05)
            p.box((-.98, floor + y + .2, .74), (.36, .1, .34), PAINT, .05)
        p.box((1.06, floor + .9, -1.02), (.36, 1.8, .36), PAINT_2, .05)
    elif room == "engineering":
        for x, z in ((-1, -1), (1, -1), (1, 1)):
            p.box((x * 1.02, floor + .75, z * 1.02), (.4, 1.5, .4), PAINT_2, .06)
            p.box((x * .8, floor + 1.1, z * 1.02), (.04, .3, .26), GLOW, .005)
            p.tube((x * 1.02, floor + 1.5, z * 1.02), (x * 1.02, 1.3, z * 1.02), .08, .08, METAL, 8)
    elif room == "reactor":
        p.tube((0, floor, 0), (0, floor + .28, 0), .66, .5, ARMOUR, 12)
        p.tube((0, floor + .28, 0), (0, 1.04, 0), .24, .24, WARM, 12)
        for i in range(5):
            y = floor + .42 + i * .42
            p.tube((0, y, 0), (0, y + .12, 0), .42, .42, METAL, 12, caps=(False, False))
        p.tube((0, 1.04, 0), (0, 1.34, 0), .5, .66, ARMOUR, 12)
        for i in range(4):
            a = math.tau * (i + .5) / 4
            p.tube((math.cos(a) * .48, floor, math.sin(a) * .48), (math.cos(a) * .48, 1.2, math.sin(a) * .48), .05, .05, WARNING, 8)
    elif room == "cargo":
        crate(p, -.95, -.95, .62)
        crate(p, -.95, -.95, .44, PAINT, .62)
        crate(p, .98, .98, .56)
    elif room == "airlock":
        for s in (-1, 1):
            p.box((s * 1.04, floor + .9, -1.04), (.32, 1.8, .32), WARNING, .05)
            p.box((s * 1.04, floor + 1.2, 1.04), (.3, .5, .3), PAINT, .08)
    elif room == "shaft":
        for s in (-1, 1):
            p.tube((s * .32, -1.5, -1.08), (s * .32, 1.5, -1.08), .05, .05, WARNING, 8)
        for i in range(9):
            y = -1.35 + i * .34
            p.tube((-.32, y, -1.08), (.32, y, -1.08), .035, .035, METAL, 6)
    elif room == "corridor":
        for s in (-1, 1):
            p.tube((s * 1.14, floor, -1.14), (s * 1.14, floor + .26, -1.14), .08, .055, PAINT_2, 8)
            p.tube((s * 1.14, floor + .26, -1.14), (s * 1.14, floor + .285, -1.14), .042, .042, WARM, 8)


ROOMS = ("corridor", "habitat", "quarters", "cockpit", "bridge", "engineering", "cargo", "airlock", "shaft", "reactor", "hatch", "garage", "stairs", "navroom", "station")


def room(name, lod):
    part = Part(name, lod)
    if lod == 0:
        furniture(part.on(), name)
    for face in FACES:
        side = face in ("+x", "-x", "+z", "-z")
        if name == "hatch" and face == "-z":
            onto(part.on("exposed", face), face, lambda p: hatch_frame(p, lod))
            onto(part.on("covered", face), face, lambda p: liner(p, lod, name))
            onto(part.on("doorway", face), face, lambda p: doorway(p, lod))
            continue
        if name == "garage" and face == "+z":
            onto(part.on("exposed", face), face, lambda p: bay_mouth(p, lod))
            onto(part.on("covered", face), face, lambda p: liner(p, lod, name))
            onto(part.on("doorway", face), face, lambda p: doorway(p, lod))
            continue
        if name == "garage" and face == "+y":
            onto(part.on("exposed", face), face, lambda p: (outer_skin(p, name, face, lod), deck(p, face, lod, name)))
            onto(part.on("covered", face), face, lambda p: bay_ceiling(p, lod))
            continue
        glazed = name == "cockpit" and face == "+z" or name == "station" and face in ("+x", "-x")
        if glazed and name == "station":
            onto(part.on("exposed", face), face, lambda p: (frame(p), chine(p), liner_band(p),
                                                            [p.box((s * .46, .29, 1.45), (.09, 1.2, .08), IVORY, .02) for s in (-1, 1)]))
            onto(part.on("exposed", face), face, lambda p: p.box((0, .29, 1.42), (2.56, 1.18, .03), SEE_THROUGH, 0))
            onto(part.on("covered", face), face, lambda p: liner(p, lod, name))
            continue
        if glazed:
            onto(part.on("exposed", face), face, lambda p: (frame(p), [p.box((s * .46, 0, 1.45), (.08, 2.56, .08), METAL, .02) for s in (-1, 1)],
                                                            p.box((0, -.98, 1.38), (2.56, .6, .2), PAINT, .08)))
            onto(part.on("exposed", face), face, lambda p: p.box((0, .24, 1.42), (2.56, 1.92, .03), SEE_THROUGH, 0))
            onto(part.on("covered", face), face, lambda p: liner(p, lod, name))
            continue
        if side:
            onto(part.on("exposed", face), face, lambda p: (outer_skin(p, name, face, lod), liner(p, lod, name)))
            onto(part.on("covered", face), face, lambda p: liner(p, lod, name))
            onto(part.on("doorway", face), face, lambda p: doorway(p, lod))
        else:
            onto(part.on("exposed", face), face, lambda p: (outer_skin(p, name, face, lod), deck(p, face, lod, name)))
            onto(part.on("covered", face), face, lambda p: deck(p, face, lod, name))
    return part


# ---------------------------------------------------------------- hull shapes
def face_socket(points):
    """The cell face a polygon lies flat against, or None for sloped and curved skin."""
    for axis, name in enumerate("xyz"):
        values = [p[axis] for p in points]
        if max(values) - min(values) < .01 and abs((abs(values[0]) - H) % 3.0) < .01:
            return ("+" if values[0] > 0 else "-") + name
    return None


def layer(piece, ring, normal, lift, paint, number):
    """A second tier of plating on a large panel, and a service trench on the largest."""
    ring = [Vector(p) for p in ring]
    centre = sum(ring, Vector()) / len(ring)
    area = sum(((a - centre).cross(ring[(i + 1) % len(ring)] - centre)).length for i, a in enumerate(ring)) * .5
    if area < 1.3:
        return
    def plate(corners, low, high, mat):
        middle = sum(corners, Vector()) / len(corners)
        top = [tuple(p + (middle - p).normalized() * .035 + normal * high) for p in corners]
        piece.loft([[tuple(p + normal * low) for p in corners], top], mat, 0, caps=(False, True))
    if len(ring) != 4:
        # Irregular outlines are laid out by the part itself.
        return
    # Turn the quad so that s runs along its longest edge.
    if (ring[1] - ring[0]).length + (ring[2] - ring[3]).length < (ring[2] - ring[1]).length + (ring[3] - ring[0]).length:
        ring = ring[1:] + ring[:1]
    def at(s, t):
        return ring[0].lerp(ring[1], s).lerp(ring[3].lerp(ring[2], s), t)
    def patch(s0, s1, t0, t1, low, high, mat):
        plate([at(s0, t0), at(s1, t0), at(s1, t1), at(s0, t1)], low, high, mat)
    # Alternate the arrangement so neighbouring plates are not copies.
    flip = number % 2
    s = (lambda v: 1 - v) if flip else (lambda v: v)
    patch(s(.08), s(.55), .14, .56, lift, lift + .04, paint)
    patch(s(.63), s(.9), .2, .5, lift, lift + .03, paint)
    if area < 4.5:
        return
    patch(s(.16), s(.36), .22, .42, lift + .04, lift + .062, PAINT_2 if number % 3 == 0 else paint)
    patch(.05, .95, .68, .82, lift, lift + .008, ARMOUR)
    for t, mat, radius in ((.715, METAL, .034), (.78, RADIATOR, .022)):
        a, b = at(.07, t) + normal * (lift + .04), at(.93, t) + normal * (lift + .04)
        piece.tube(a, b, radius, radius, mat, 5, caps=(False, False))
    for v, wide in ((.2, .09), (.52, .05), (.74, .11)):
        patch(s(v), s(v) + (-wide if flip else wide), .69, .81, lift + .008, lift + .085, PAINT_2)


def clad(part, points, faces, mat=PAINT, under=ARMOUR, gap=.11, lift=.07, centre=None, accent=()):
    """A dark body with a separate raised panel on every face: seams come free."""
    points = [Vector(p) for p in points]
    core = part.on()
    core.add(points, faces, under, 0)
    middle = Vector(centre) if centre else sum(points, Vector()) / len(points)
    for number, face in enumerate(faces):
        ring = [points[i] for i in face]
        unique = []
        for p in ring:
            if not unique or (p - unique[-1]).length > .01:
                unique.append(p)
        if len(unique) > 2 and (unique[0] - unique[-1]).length < .01:
            unique.pop()
        if len(unique) < 3:
            continue
        c = sum(unique, Vector()) / len(unique)
        normal = Vector()
        for i, a in enumerate(unique):
            normal += (a - c).cross(unique[(i + 1) % len(unique)] - c)
        if normal.length < .05:
            continue
        normal.normalize()
        if normal.dot(c - middle) < 0:
            normal = -normal
        def shrink(amount, height):
            out = []
            for p in unique:
                d = c - p
                out.append(tuple(p + d * min(.45, amount / max(.001, d.length)) + normal * height))
            return out
        socket = face_socket(unique)
        target = part.on("exposed", socket) if socket else core
        paint = PAINT_2 if number in accent else mat
        area = sum(((p - c).cross(unique[(i + 1) % len(unique)] - c)).length for i, p in enumerate(unique)) * .5
        high = lift + .09
        if area < .9:
            target.loft([shrink(gap, .005), shrink(gap, lift * .55), shrink(gap + lift * .8, lift)], paint, 0, caps=(False, True))
            continue
        edge = gap * .45
        outer, lip = shrink(edge, .005), shrink(edge + .11, high)
        target.loft([outer, lip], PAINT_2, 0, caps=(False, False))
        if part.lod:
            target.loft([lip, shrink(edge + .14, high)], paint, 0, caps=(False, True))
            continue
        inner, floor = shrink(edge + .25, high), shrink(edge + .31, .02)
        target.loft([lip, inner], paint, 0, caps=(False, False))
        target.loft([inner, floor], PAINT_2, 0, caps=(False, False))
        target.loft([floor, shrink(edge + .315, .021)], ARMOUR, 0, caps=(False, True))
        if area > 1.6:
            target.loft([shrink(edge + .4, .02), shrink(edge + .46, high - .02)], paint, 0, caps=(False, True))
            layer(target, shrink(edge + .48, 0), normal, high - .02, paint, number)


def prism(part, profile, x0, x1, cuts=1, **style):
    """Extrude a (z, y) outline along X, panelled in `cuts` bays."""
    n = len(profile)
    xs = [x0 + (x1 - x0) * i / cuts for i in range(cuts + 1)]
    points = [(x, y, z) for x in xs for z, y in profile]
    faces = [[k * n + i, k * n + (i + 1) % n, (k + 1) * n + (i + 1) % n, (k + 1) * n + i]
             for k in range(cuts) for i in range(n)]
    faces += [list(range(n)), list(range(cuts * n, cuts * n + n))]
    clad(part, points, faces, **style)


def lofted(part, rings, caps=(True, True), **style):
    n = len(rings[0])
    points = [p for ring in rings for p in ring]
    faces = [[r * n + i, r * n + (i + 1) % n, (r + 1) * n + (i + 1) % n, (r + 1) * n + i]
             for r in range(len(rings) - 1) for i in range(n)]
    if caps[0]:
        faces.append(list(range(n)))
    if caps[1]:
        faces.append([(len(rings) - 1) * n + i for i in range(n)])
    clad(part, points, faces, **style)


def circle(z, radius, sides=12, cx=0, cy=0, squash=1.0):
    return [(cx + math.cos(math.tau * (i + .5) / sides) * radius, cy + math.sin(math.tau * (i + .5) / sides) * radius * squash, z)
            for i in range(sides)]


def stripe(p, a, b, width=.16, mat=WARNING, thick=.05):
    p.tube(a, b, width / 2, width / 2, mat, 6)


def shell(part, grid, centre, rows, cols, paints=None, gap=.09, lift=.085):
    """Curved hull as a few large moulded plates over a dark body, instead of a plate per facet.
    grid[r][c] is the surface; rows and cols are the grid lines where one plate ends and the next begins."""
    grid = [[Vector(p) for p in row] for row in grid]
    centre = Vector(centre)
    height, width = len(grid), len(grid[0])
    def normal(r, c):
        along = grid[min(r + 1, height - 1)][c] - grid[max(r - 1, 0)][c]
        across = grid[r][min(c + 1, width - 1)] - grid[r][max(c - 1, 0)]
        n = across.cross(along)
        out = grid[r][c] - centre
        if n.length < 1e-4:
            return out.normalized()
        n.normalize()
        return n if n.dot(out) >= 0 else -n
    core = part.on()
    for r in range(height - 1):
        for c in range(width - 1):
            core.add([grid[r][c], grid[r][c + 1], grid[r + 1][c + 1], grid[r + 1][c]], [[0, 1, 2, 3]], ARMOUR, 0)
    for i in range(len(rows) - 1):
        for j in range(len(cols) - 1):
            r0, r1, c0, c1 = rows[i], rows[i + 1], cols[j], cols[j + 1]
            h, w = r1 - r0 + 1, c1 - c0 + 1
            def point(r, c, inset, up):
                p = grid[r][c].copy()
                for edge, to in (((r == r0), (r0 + 1, c)), ((r == r1), (r1 - 1, c)), ((c == c0), (r, c0 + 1)), ((c == c1), (r, c1 - 1))):
                    if edge:
                        d = grid[to[0]][to[1]] - grid[r][c]
                        if d.length > 1e-4:
                            p += d.normalized() * min(d.length * .45, inset)
                return p + normal(r, c) * up
            paint = paints.get((i, j), PAINT) if paints else PAINT
            top = [point(r, c, gap * .5 + .06, lift) for r in range(r0, r1 + 1) for c in range(c0, c1 + 1)]
            core.add(top, [[a * w + b, a * w + b + 1, (a + 1) * w + b + 1, (a + 1) * w + b]
                           for a in range(h - 1) for b in range(w - 1)], paint, 0)
            border = [(r0, c) for c in range(c0, c1)] + [(r, c1) for r in range(r0, r1)] + \
                     [(r1, c) for c in range(c1, c0, -1)] + [(r, c0) for r in range(r1, r0, -1)]
            n = len(border)
            skirt = [point(r, c, gap * .5, .004) for r, c in border] + [point(r, c, gap * .5 + .06, lift) for r, c in border]
            core.add(skirt, [[k, (k + 1) % n, n + (k + 1) % n, n + k] for k in range(n)], PAINT_2, 0)


def hull(name, lod):
    part = Part(name, lod)
    core = part.on()
    detail = lod == 0
    if name == "armour":
        prism(part, [(-H, -H), (H, -H), (H, H), (-H, H)], -H, H)
    elif name == "slope":
        prism(part, [(-H, -H), (H, -H), (H, -H + .28), (-H + .28, H), (-H, H)], -H, H)
        if detail:
            for s in (-1, 1):
                stripe(core, (s * 1.05, 1.16, -.82), (s * 1.05, -.82, 1.16), .12)
    elif name == "slope-long":
        prism(part, [(-H, -H), (3 * H, -H), (3 * H, -H + .28), (H, .1), (-H + .2, H), (-H, H)], -H, H)
        if detail:
            stripe(core, (-.9, 1.12, -.6), (-.9, -.72, 3.3), .1)
            core.vents((.55, .92, -.2), (.9, .07, .9), 5)
    elif name == "corner":
        a, b, c, d = (-H, -H, -H), (H, -H, -H), (-H, -H, H), (-H, H, -H)
        clad(part, [a, b, c, d], [[0, 1, 2], [0, 1, 3], [0, 2, 3], [1, 2, 3]])
        # A raised insert breaks up the sloping face.
        lift = Vector((1, 1, 1)).normalized() * .1
        middle = (Vector(b) + Vector(c) + Vector(d)) / 3
        core.add([tuple(middle + (Vector(q) - middle) * .5 + lift) for q in (b, c, d)], [[0, 1, 2]], PAINT_2, 0)
        for q, r in ((b, c), (c, d), (d, b)):
            stripe(core, middle + (Vector(q) - middle) * .5 + lift, middle + (Vector(r) - middle) * .5 + lift, .08, WARNING)
    elif name == "corner-in":
        points = [(-H, -H, -H), (H, -H, -H), (H, -H, H), (-H, -H, H), (-H, H, -H), (H, H, -H), (-H, H, H)]
        clad(part, points, [[0, 1, 2, 3], [0, 1, 5, 4], [0, 3, 6, 4], [4, 5, 6], [5, 1, 2], [3, 2, 6], [5, 2, 6]], centre=(-.5, -.5, -.5))
    elif name == "round":
        steps = 12 if detail else 4
        arc = [(-H + math.sin(math.pi / 2 * i / steps) * 3, -H + math.cos(math.pi / 2 * i / steps) * 3) for i in range(steps + 1)]
        xs = [-H, -.95, .95, H]
        shell(part, [[(x, y, z) for x in xs] for z, y in arc], (0, -H, -H),
              [0, 7, 12] if detail else [0, steps], [0, 3], None, gap=.05)
        za, ya = arc[steps * 5 // 12]
        stripe(core, (-H, ya + .1, za + .1), (H, ya + .1, za + .1), .2, ACCENT)
        # The flat back, floor and both ends still take the framed panels.
        profile = [(-H, -H)] + arc[::-1]
        points = [(x, y, z) for x in (-H, H) for z, y in profile]
        n = len(profile)
        clad(part, points, [list(range(n)), list(range(n, 2 * n)), [0, n, 2 * n - 1, n - 1], [0, 1, n + 1, n]], gap=.08, centre=(0, -.4, -.4))
        if detail:
            for x in (-1.2, 1.2):
                za, ya = arc[2]; zb, yb = arc[4]
                core.tube((x, ya + .11, za + .11), (x, yb + .11, zb + .11), .045, .045, METAL, 6)
    elif name == "round-corner":
        steps = 8 if detail else 3
        def at(i, j):
            lon, lat = math.pi / 2 * i / steps, math.pi / 2 * j / steps
            return (-H + math.cos(lat) * math.sin(lon) * 3, -H + math.sin(lat) * 3, -H + math.cos(lat) * math.cos(lon) * 3)
        rows = [0, 3, 6, 8] if detail else [0, steps]
        shell(part, [[at(i, j) for i in range(steps + 1)] for j in range(steps + 1)], (-H, -H, -H), rows,
              [0, 4, 8] if detail else [0, steps], {(2, 0): PAINT_2, (2, 1): PAINT_2} if detail else None)
        row = steps + 1
        points = [at(i, j) for j in range(row) for i in range(row)] + [(-H, -H, -H)]
        o = len(points) - 1
        clad(part, points, [[o] + [i for i in range(row)], [o] + [j * row for j in range(row)], [o] + [j * row + steps for j in range(row)]],
             gap=.08, centre=(-.4, -.4, -.4))
    elif name == "dome":
        sides, levels = (24, 9) if detail else (10, 3)
        def ring(i):
            k = math.cos(math.pi / 2 * i / levels) * 1.5 + .001
            y = -H + math.sin(math.pi / 2 * i / levels) * 1.7
            return [(x, y, z) for x, z, _ in circle(0, k, sides)]
        grid = [ring(i) for i in range(levels + 1)]
        grid = [row + row[:1] for row in grid]
        shell(part, grid, (0, -H, 0), [0, 2, 7, 9] if detail else [0, levels], [0, 6, 12, 18, 24] if detail else [0, 5, 10],
              {(0, 0): PAINT_2, (0, 1): PAINT_2, (0, 2): PAINT_2, (0, 3): PAINT_2} if detail else None)
        core.tube((0, .15, 0), (0, .34, 0), .34, .2, METAL, 12)
        core.tube((0, .34, 0), (0, .42, 0), .16, .16, GLOW, 12)
    elif name == "cylinder":
        sides = 24 if detail else 12
        grid = [circle(z, 1.5, sides) for z in (-H, -1.15, -.3, .3, 1.15, H)]
        grid = [row + row[:1] for row in grid]
        quarter = sides // 4
        shell(part, grid, (0, 0, 0), [0, 1, 2, 3, 4, 5] if detail else [0, 5], [quarter * i for i in range(5)],
              {(0, j): PAINT_2 for j in range(4)} | {(4, j): PAINT_2 for j in range(4)} | {(2, j): ACCENT for j in range(4)} if detail else None)
    elif name == "taper":
        lofted(part, [circle(z, r, 8) for z, r in ((-H, 1.62), (0, 1.5), (2.2, 1.15), (3 * H, .82))])
        core.tube((0, 0, 4.4), (0, 0, 4.56), .68, .58, METAL, 8)
        if detail:
            for s in (-1, 1):
                stripe(core, (s * 1.44, 0, -1.2), (s * .86, 0, 4.1), .14)
    elif name == "nose":
        sides = 24 if detail else 8
        grid = [circle(z, r, sides, squash=q) for z, r, q in ((-H, 1.6, 1), (-1.0, 1.58, .98), (.2, 1.52, .94), (1.1, 1.38, .9), (2.0, 1.18, .84), (2.8, .94, .78), (3.5, .7, .72), (4.5, .16, .6))]
        grid = [row + row[:1] for row in grid]
        half = sides // 8
        shell(part, grid, (0, 0, .5), [0, 2, 5, 7], [0, half, half * 3, half * 5, half * 7, sides] if detail else [0, 4, 8],
              {(0, 1): PAINT_2, (1, 0): PAINT_2, (1, 4): PAINT_2} if detail else None)
        core.add(grid[0][:-1], [list(range(sides))], ARMOUR, 0)
        core.tube((0, 0, 4.4), (0, 0, 5.2), .06, .01, METAL, 6)
        if detail:
            for x in (-1, 1):
                core.tube((x * 1.56, -.1, -1.2), (x * 1.0, -.08, 2.7), .05, .05, GLOW, 6)
                core.box((x * 1.45, .36, .5), (.14, .22, .8), ARMOUR, .02)
    elif name == "bow-side":
        # One tapering chine along the cockpit and glazed nose. Inboard it follows the glass;
        # ahead of the cockpit it stays below the sill, so the pilot's view is unchanged.
        stations = ((-H, -1.5, 1.5, 1.5, .55, -1.5), (1.5, -1.5, .95, .12, -.42, -1.48),
                    (4.2, -1.62, -.3, -.42, -.62, -1.38), (6.4, -2.1, -1.35, -.5, -.74, -1.12),
                    (7.7, -2.62, -2.22, -.56, -.7, -.88))
        def section(z, inner, outer, top, chine, bottom):
            width = outer - inner
            return [(inner, bottom, z), (inner + width * .66, bottom, z), (outer, chine, z),
                    (inner + width * .7, top, z), (inner, top, z)]
        lofted(part, [section(*s) for s in stations], centre=(-1.3, -.6, 2.0))
        for a, b in zip(stations, stations[1:]):
            stripe(core, (a[2] + .03, a[4], a[0]), (b[2] + .03, b[4], b[0]), .13)
        core.box((-2.42, -.72, 7.66), (.22, .1, .14), GLOW, .02)
        if detail:
            # Intake let into the root, where the chine is widest.
            core.box((.3, .9, -.3), (.9, .2, 1.3), ARMOUR, .05)
            core.vents((.3, 1.02, -.3), (.7, .07, 1.0), 5)
            core.tube((.9, -.95, -1.1), (-.55, -1.05, 3.4), .09, .09, METAL, 8)
    elif name == "bow-crest":
        # The spine falling from the deck roof to a brow over the canopy.
        stations = ((-H, 1.5, 1.5, .9), (1.5, 1.45, 1.22, .55), (4.5, 1.38, .1, -.7), (7.55, 1.3, -1.22, -1.56))
        def section(z, half, top, shoulder):
            return [(-half, -H, z), (half, -H, z), (half, max(shoulder, -1.48), z), (half * .55, top, z),
                    (-half * .55, top, z), (-half, max(shoulder, -1.48), z)]
        lofted(part, [section(*s) for s in stations], centre=(0, -1.1, 2.0))
        for a, b in zip(stations, stations[1:]):
            for x in (-.34, .34):
                stripe(core, (x, a[2] + .09, a[0]), (x, b[2] + .09, b[0]), .09)
        core.box((0, -1.16, 7.58), (1.5, .07, .08), WARM, .01)
    elif name == "bow-shoulder":
        # The rounded flank of the dorsal hull, drawn down to nothing beside the cockpit.
        steps = 6 if detail else 3
        def arc(z, wide, tall):
            return [(-H + math.sin(math.pi / 2 * i / steps) * 3 * wide, -H + math.cos(math.pi / 2 * i / steps) * 3 * tall, z)
                    for i in range(steps + 1)]
        grid = [arc(-H, 1, 1), arc(0, .97, .9), arc(1.5, .92, .76), arc(4.0, .8, .48), arc(7.5, .55, .1)]
        shell(part, grid, (-H, -H, 2.5), [0, 2, 4], [0, steps // 2, steps],
              {(0, 0): PAINT, (1, 1): PAINT_2} if detail else None)
        core.add([(-H, -H, -H)] + grid[0], [[0] + [i + 1 for i in range(steps + 1)]], ARMOUR, 0)
    elif name == "panorama":
        # One wraparound windscreen across a three-wide flight deck, on a nose that falls away
        # beneath it. The anchor is the port cell, so the middle of the ship is at x = 3.
        # The sill drops away quickly so the crew can see down past the nose.
        stations = ((-H, 4.5, 1.5, -.45, -1.5), (0, 4.3, 1.5, -.6, -1.55), (.75, 4.0, 1.36, -.76, -1.55),
                    (3.0, 2.45, -.9, -1.08, -1.52), (4.3, 1.3, -1.05, -1.22, -1.46), (5.3, .45, -1.2, -1.3, -1.42))
        def arch(z, w, top, sill):
            points = []
            for i in range(6):
                c, s = math.cos(math.pi * i / 5), max(0.0, math.sin(math.pi * i / 5))
                points.append((3 + w * math.copysign(abs(c) ** .6, c), sill + (top - sill) * s ** .6, z))
            return points
        def keel(z, w, top, sill, bottom):
            chine = max(sill - .38, bottom + .05)
            return [(3 - w, sill, z), (3 - w * .95, chine, z), (3 - w * .62, bottom, z),
                    (3 + w * .62, bottom, z), (3 + w * .95, chine, z), (3 + w, sill, z)]
        # Panelled flanks, belly and tip. The deck on top is plain dark, so sunlight on the nose
        # does not dazzle the flight deck.
        hoops = [keel(*s) for s in stations]
        points = [p for hoop in hoops for p in hoop]
        faces = [[r * 6 + i, r * 6 + i + 1, (r + 1) * 6 + i + 1, (r + 1) * 6 + i] for r in range(len(hoops) - 1) for i in range(5)]
        faces.append([(len(hoops) - 1) * 6 + i for i in range(6)])
        clad(part, points, faces, centre=(3, -1.3, 1.0))
        for a, b in zip(hoops, hoops[1:]):
            core.add([a[0], b[0], b[5], a[5]], [[0, 1, 2, 3]], ARMOUR, 0)
            core.add([a[5], b[5], b[0], a[0]], [[0, 1, 2, 3]], ARMOUR, 0)
        rings = [arch(z, w, top, sill) for z, w, top, sill, _ in stations[:4]]
        glass = part.on("always", "glass")
        for r in range(len(rings) - 1):
            for i in range(5):
                glass.add([rings[r][i], rings[r][i + 1], rings[r + 1][i + 1], rings[r + 1][i]], [[0, 1, 2, 3]], SEE_THROUGH, 0)
        def bar(a, b, width, depth, mat=PAINT):
            """A framing member standing proud of the glass: its depth reads outside, not from the seats."""
            a, b = Vector(a), Vector(b)
            along = (b - a).normalized()
            out = (a + b) / 2 - Vector((3, -1.6, (a.z + b.z) / 2))
            out = (out - along * out.dot(along)).normalized()
            side = along.cross(out)
            def ring(p):
                return [tuple(p + side * width * .5 - out * .02), tuple(p + side * width * .34 + out * depth),
                        tuple(p - side * width * .34 + out * depth), tuple(p - side * width * .5 - out * .02)]
            core.loft([ring(a - along * .04), ring(b + along * .04)], mat, .015)
        for i in range(5):
            a, b = rings[0][i], rings[0][i + 1]
            bar(a, b, .46, .24)
            bar(rings[2][i], rings[2][i + 1], .15, .17)
            bar(rings[3][i], rings[3][i + 1], .4, .2)
            # A two-step brow overhanging the top of the glass.
            for lift, reach, mat in ((.16, .7, PAINT), (.27, .34, PAINT_2)):
                brow = [(a[0], a[1] + lift, a[2] - .06), (b[0], b[1] + lift, b[2] - .06),
                        (b[0], b[1] + lift, b[2] + reach), (a[0], a[1] + lift, a[2] + reach)]
                under = [(x, y - .09, z) for x, y, z in brow]
                core.loft([under, brow], mat, .02)
        for i, width, depth in ((0, .42, .22), (1, .13, .17), (2, .11, .15), (3, .11, .15), (4, .13, .17), (5, .42, .22)):
            for r in range(len(rings) - 1):
                bar(rings[r][i], rings[r + 1][i], width, depth)
                if i in (0, 5):
                    bar(tuple(Vector(rings[r][i]).lerp(Vector(rings[r + 1][i]), .12) + Vector((0, depth - .03, 0))),
                        tuple(Vector(rings[r][i]).lerp(Vector(rings[r + 1][i]), .88) + Vector((0, depth - .03, 0))), .1, .06, ACCENT if r == 0 else METAL)
        # Bolted gussets where the members meet.
        for r in (1, 2):
            for i in range(1, 5):
                x, y, z = rings[r][i]
                core.box((x, y + .13, z), (.24, .1, .24), PAINT_2, .03)
        # Armoured cheeks along both sides, wholly under the sill.
        for side in (-1, 1):
            for n, (a, b) in enumerate(zip(stations[:4], stations[1:5])):
                def cheek(st, t):
                    z, w, _, sill, bottom = st
                    low = max(sill - .62, bottom)
                    return [(3 + side * (w - .05), sill - .03, z + t), (3 + side * (w + .34), sill - .12, z + t),
                            (3 + side * (w + .34), low + .14, z + t), (3 + side * (w - .08), low, z + t)]
                core.loft([cheek(a, .05), cheek(b, -.05)], PAINT if n % 2 == 0 else PAINT_2, .05)
                mid = [(p + q) / 2 for p, q in zip((a[0], a[1], a[3]), (b[0], b[1], b[3]))]
                core.box((3 + side * (mid[1] + .35), mid[2] - .28, mid[0]), (.05, .14, .7), ARMOUR, .01)
        # The prow ahead of the glass is layered armour with a service trench.
        def prow(z, w, top, sill):
            return [(3 - w, sill, z), (3 - w * .55, top, z), (3 + w * .55, top, z), (3 + w, sill, z)]
        humps = [prow(z, w, top, sill) for z, w, top, sill, _ in stations[3:]]
        points = [p for hump in humps for p in hump]
        clad(part, points, [[r * 4 + i, r * 4 + i + 1, (r + 1) * 4 + i + 1, (r + 1) * 4 + i] for r in range(2) for i in range(3)],
             centre=(3, -2.0, 4.0))
        stripe(core, (3, -.8, 3.1), (3, -1.08, 5.0), .2, ARMOUR)
        for a, b in zip(stations, stations[1:]):
            for side in (-1, 1):
                stripe(core, (3 + side * (a[1] * .95 + .05), max(a[3] - .38, a[4] + .05), a[0]),
                       (3 + side * (b[1] * .95 + .05), max(b[3] - .38, b[4] + .05), b[0]), .07, ACCENT)
        core.box((3, -1.36, 5.34), (.7, .1, .1), GLOW, .02)
        # Layered bulkhead under the sill: cap rail, ribs and vent bays.
        core.box((3, -.47, -1.55), (8.9, .08, .1), METAL, .01)
        for x in (-4.4, -3.0, -1.5, 1.5, 3.0, 4.4):
            core.box((3 + x, -.98, -1.54), (.1, .95, .07), IVORY, 0)
        for x in (-3.7, -2.25, 2.25, 3.7):
            for i in range(4):
                core.box((3 + x, -.78 - i * .11, -1.53), (.9, .045, .04), METAL, 0)
        # Bulkheads where the nose meets the deck: under the sill, and in the corners over the glass.
        def panel(a, b, c, d):
            core.add([a, b, c, d], [[0, 1, 2, 3]], ARMOUR, 0)
            core.add([d, c, b, a], [[0, 1, 2, 3]], ARMOUR, 0)
        panel((-H, -H, -H), (6 + H, -H, -H), (6 + H, -.45, -H), (-H, -.45, -H))
        for i in range(5):
            a, b = rings[0][i], rings[0][i + 1]
            panel(a, b, (b[0], 1.5, b[2]), (a[0], 1.5, a[2]))
    elif name == "canopy":
        keel = [(-1.5, 0), (-1.2, -1.1), (-.5, -1.5), (.5, -1.5), (1.2, -1.1), (1.5, 0)]
        def lower(z, k, top):
            return [(x * k, y * k if y < 0 else top, z) for x, y in keel]
        lofted(part, [lower(-H, 1.0, -.42), lower(1.2, .92, -.5), lower(3.4, .6, -.55), lower(4.5, .2, -.5)])
        def arch(z, w, h, base):
            return [(math.cos(math.pi * i / 6) * w, base + math.sin(math.pi * i / 6) * h, z) for i in range(7)]
        rings = [arch(-H, 1.4, 1.8, -.42), arch(0, 1.32, 1.72, -.46), arch(1.8, 1.0, 1.3, -.52), arch(3.6, .42, .5, -.55)]
        glass = part.on("always", "glass")
        for r in range(len(rings) - 1):
            for i in range(6):
                glass.add([rings[r][i], rings[r][i + 1], rings[r + 1][i + 1], rings[r + 1][i]], [[0, 1, 2, 3]], SEE_THROUGH, 0)
        for r, ring in enumerate(rings):
            for i in range(6):
                stripe(core, ring[i], ring[i + 1], .11 if r in (0, 3) else .09, ARMOUR)
        for i in (0, 2, 4, 6):
            for r in range(len(rings) - 1):
                stripe(core, rings[r][i], rings[r + 1][i], .09, ARMOUR)
        core.box((0, -.45, .1), (1.3, .12, 1.6), ARMOUR, .02)
        core.box((0, -.34, .9), (1.0, .2, .3), PAINT_2, .08)
        core.box((0, -.22, .86), (.7, .05, .24), GLOW, .01)
    elif name == "wing":
        top = [(-H, -H), (-H, 6.4), (.6, 5.2), (7.5, .9), (7.5, -1.2), (1.4, -H)]
        n = len(top)
        def level(y, x_scale):
            return [(x, y * (1 - .62 * max(0, (x + H) / 9)), z) for x, z in top]
        points = level(-.3, 1) + level(.3, 1)
        faces = [[i, (i + 1) % n, n + (i + 1) % n, n + i] for i in range(n)] + [list(range(n)), list(range(n, 2 * n))]
        clad(part, points, faces, gap=.16, lift=.06, centre=(2, 0, 1.5))
        stripe(core, (-1.2, .3, 5.7), (7.3, .15, .8), .2, WARNING)
        core.blade((7.5, -.1, -1.4, .9), (8.0, 1.5, -1.9, -.7), .14, PAINT_2)
        core.box((7.55, .0, -.1), (.16, .24, 2.0), GLOW, .02)
        def root(z, half, out):
            return [(-H, -half, z), (out, -half * .7, z), (out, half * .7, z), (-H, half, z)]
        core.loft([root(-1.45, .34, -1.0), root(-.6, .56, -.45), root(2.6, .52, -.55), root(5.6, .2, -1.2)], PAINT, .03)
        core.tube((7.62, 0, -1.7), (7.62, 0, .7), .26, .26, PAINT_2, 8)
        core.tube((7.62, 0, .7), (7.62, 0, 1.4), .26, .05, METAL, 8)
        core.tube((7.62, 0, -.3), (7.62, 0, -.05), .3, .3, ACCENT, 8)
        if detail:
            pad_x = ((1.2, .7, 1.6), (3.6, .2, 1.1))
            for x, z, w in pad_x:
                core.vents((x, .34, z), (w, .06, 1.0), 5)
            # Upper skin: armoured root, mid panel, a hinged trailing surface and a service run.
            def skin(x, above=0.0):
                return .37 - .3 * .62 * max(0, (x + H) / 9) + above
            def plate(outline, low, high, mat):
                core.loft([[(x, skin(x, low), z) for x, z in outline], [(x, skin(x, high), z) for x, z in outline]], mat, 0, caps=(False, True))
            plate([(-1.15, -.9), (.85, -.9), (.85, 2.9), (.2, 3.5), (-1.15, 3.5)], -.02, .045, PAINT)
            plate([(1.05, -.75), (4.6, -.75), (4.6, -.2), (2.9, 1.0), (1.05, 1.0)], -.02, .03, PAINT)
            plate([(1.6, -1.42), (6.8, -1.16), (6.8, -.9), (1.6, -.9)], -.02, .04, PAINT_2)
            plate([(1.6, -.9), (6.8, -.9), (6.8, -.84), (1.6, -.84)], -.02, .012, ARMOUR)
            for x in (2.5, 5.4):
                core.tube((x, skin(x, .07), -.55), (x, skin(x, .07), -1.12), .06, .06, METAL, 6)
                core.box((x, skin(x, .06), -.5), (.22, .1, .2), ARMOUR, 0)
            def run(x):
                return 4.1 - .623 * (x - .6)
            plate([(-.5, run(-.5) - .24), (5.0, run(5.0) - .24), (5.0, run(5.0) + .24), (-.5, run(-.5) + .24)], -.02, .012, ARMOUR)
            for off, mat, radius in ((.09, METAL, .045), (-.1, RADIATOR, .03)):
                core.tube((-.45, skin(-.45, .06), run(-.45) + off), (4.95, skin(4.95, .06), run(4.95) + off), radius, radius, mat, 6, caps=(False, False))
            for x in (.3, 1.9, 3.4, 4.3):
                core.box((x, skin(x, .065), run(x)), (.26, .09, .44), PAINT_2, 0)
            for i in range(3):
                core.tube((2.2 + i * 1.5, -.24, .2), (2.2 + i * 1.5, -.24, 2.6 - i * .5), .22, .14, PAINT_2, 8)
    elif name == "fin":
        base = [(-.35, -H, -1.4), (.35, -H, -1.4), (.12, -H, 4.2), (-.12, -H, 4.2)]
        tip = [(-.14, 4.4, -1.5), (.14, 4.4, -1.5), (.05, 4.4, .4), (-.05, 4.4, .4)]
        clad(part, base + tip, [[0, 1, 2, 3], [4, 5, 6, 7], [0, 1, 5, 4], [1, 2, 6, 5], [2, 3, 7, 6], [3, 0, 4, 7]], gap=.14)
        stripe(core, (0, 3.9, -1.5), (0, 3.9, .7), .34)
        core.box((0, 4.45, -.8), (.16, .12, .8), GLOW, .02)
    elif name == "truss":
        # Heavy box girders with cast nodes at every corner and tubular bracing.
        e = 1.34
        for a in (-e, e):
            for b in (-e, e):
                core.box((a, b, 0), (.22, .22, 2.4), PAINT_2, .05)
                core.box((0, a, b), (2.4, .2, .2), PAINT_2, .05)
                core.box((a, 0, b), (.2, 2.4, .2), PAINT_2, .05)
                for c in (-e, e):
                    core.box((a, b, c), (.4, .4, .4), ARMOUR, .12)
                    if detail:
                        core.box((a * 1.16, b, c), (.04, .16, .16), ACCENT, 0)
        if detail:
            for s in (-e, e):
                core.tube((s, -e, -e), (s, e, e), .065, .065, METAL, 8)
                core.tube((-e, -e, s), (e, e, s), .065, .065, METAL, 8)
                core.tube((-e, s, e), (e, s, -e), .065, .065, METAL, 8)
    elif name == "container":
        prism(part, [(-1.35, -1.05), (-1.05, -1.35), (4.05, -1.35), (4.35, -1.05), (4.35, 1.05), (4.05, 1.35), (-1.05, 1.35), (-1.35, 1.05)],
              -1.3, 1.3, mat=PAINT)
        # Banded ends, corner castings and ribbed sides, as a freight box should read.
        for z in (-.7, 3.7):
            for x in (-1.36, 1.36):
                core.box((x, 0, z), (.16, 2.5, .34), ACCENT, .04)
            for y in (-1.42, 1.42):
                core.box((0, y, z), (2.5, .16, .34), ACCENT, .04)
                for x in (-1.3, 1.3):
                    core.box((x, y * .96, z), (.34, .34, .46), ARMOUR, .1)
        if detail:
            for i in range(7):
                for s in (-1, 1):
                    core.box((s * 1.41, 0, .12 + i * .46), (.1, 1.8, .18), PAINT_2, .04)
            for y in (-1.45, 1.45):
                core.box((0, y, 1.5), (1.5, .1, 2.5), PAINT_2, .04)
    return part


# ---------------------------------------------------------------- systems
def system(name, lod):
    part = Part(name, lod)
    p = part.on()
    detail = lod == 0
    sides = 16 if detail else 10
    if name in ("engine", "engine-heavy"):
        big = name == "engine-heavy"
        cx = cy = 1.5 if big else 0
        r = 2.75 if big else 1.34
        front = 7.5 if big else 4.5
        throat = 1.6 if big else .7
        profile = ((throat, r * .9), (throat + .8, r), (front - 1.8, r), (front - .5, r * .82), (front, r * .7))
        lofted(part, [circle(z, rr, 12, cx, cy) for z, rr in profile], mat=PAINT)
        for z in (throat + .25, front - 1.5):
            p.tube((cx, cy, z), (cx, cy, z + .45), r * 1.06, r * 1.06, ARMOUR, sides, caps=(False, False))
        p.tube((cx, cy, throat + .9), (cx, cy, throat + 1.08), r * 1.07, r * 1.07, WARNING, sides, caps=(False, False))
        if not big:
            def octa(z, rr):
                return circle(z, rr, 8, cx, cy)
            lofted(part, [octa(front - 2.6, 1.5), octa(front - 1.9, 1.72), octa(front, 1.6)], caps=(False, False), mat=PAINT)
            back, inner = octa(front - 2.6, 1.5), octa(front - 2.6, 1.3)
            for i in range(8):
                quad = [back[i], back[(i + 1) % 8], inner[(i + 1) % 8], inner[i]]
                p.add(quad, [[0, 1, 2, 3]], ARMOUR, 0)
                p.add(quad[::-1], [[0, 1, 2, 3]], ARMOUR, 0)
            for s in (-1, 1):
                p.box((cx + s * .72, cy + 1.6, front - 1.0), (.5, .08, 1.3), ARMOUR, .02)
            for rr in (.78, .46):
                p.tube((cx, cy, -.95), (cx, cy, -.8), rr, rr, ARMOUR, sides, caps=(False, False))
        if big:
            for dx, dy in ((-1, -1), (1, -1), (-1, 1), (1, 1)):
                p.nozzle(cx + dx * 1.05, cy + dy * 1.05, throat + .1, 1.02, 2.4, lod)
            p.nozzle(cx, cy, throat + .1, .62, 2.0, lod)
        else:
            p.nozzle(cx, cy, throat + .1, 1.16, 2.1, lod)
        if detail:
            # Overlapping actuator petals round the back of the drive.
            count, reach = 20, r * .99
            for i in range(count):
                a = math.tau * i / count
                def at(radius, z, off):
                    b = a + off * math.tau / count
                    return (cx + math.cos(b) * radius, cy + math.sin(b) * radius, z)
                rows = [[at(reach * k, z, -.42), at(reach * k, z, .42), at(reach * k + .09, z, .3), at(reach * k + .09, z, -.3)]
                        for z, k in ((throat - .55, .86), (throat - .1, .985), (throat + .45, 1.0))]
                p.loft(rows, ARMOUR if i % 2 else PAINT_2, .015)
                p.tube(at(reach + .1, throat + .1, 0), at(reach * .9 + .1, throat - .38, 0), .03, .03, METAL, 6)
            span = front - 2.0 - (throat + .95)
            for i in range(7):
                z = throat + 1.2 + i * span / 7
                p.tube((cx, cy, z), (cx, cy, z + .07), r * 1.035, r * 1.035, METAL, sides, caps=(False, False))
            p.tube((cx, cy, throat - .05), (cx, cy, throat + .3), r * .98, r * .93, ARMOUR, sides, caps=(False, False))
            p.tube((cx, cy, throat + .38), (cx, cy, throat + .46), r * 1.08, r * 1.08, GLOW, sides, caps=(False, False))
            for i in range(3):
                a = math.tau * (i + .5) / 3 + .3
                c, s = math.cos(a), math.sin(a)
                pipe(p, (cx + c * r * 1.1, cy + s * r * 1.1, throat + .2), (cx + c * r * 1.1, cy + s * r * 1.1, front - 1.3), .07 * (1.8 if big else 1), RADIATOR, 4)
                p.box((cx + c * r * 1.08, cy + s * r * 1.08, front - 1.25), (.3, .3, .34), PAINT_2, .07)
        for i in range(6):
            a = math.tau * i / 6
            c, s = math.cos(a), math.sin(a)
            p.tube((cx + c * r * 1.02, cy + s * r * 1.02, throat + .4), (cx + c * r * 1.02, cy + s * r * 1.02, front - 1.6), .12 * (2 if big else 1), .12, METAL, 8)
            if detail:
                p.box((cx + c * r * .99, cy + s * r * .99, (throat + front) / 2), (.34, .34, 1.1), PAINT_2, .08)
    elif name == "thruster":
        # A moulded pod on a short neck: framed armour cheeks and two bells ringed in heat light.
        prism(part, [(.45, -.72), (.8, -1.08), (1.5, -1.08), (1.5, 1.08), (.8, 1.08), (.45, .72)], -.95, .95, gap=.06)
        p.box((0, 0, 1.45), (2.2, 2.44, .14), ARMOUR, .05)
        for y in (-.44, .44):
            p.tube((0, y, .5), (0, y, .32), .44, .42, ARMOUR, 12)
            p.tube((0, y, .34), (0, y, .26), .45, .45, GLOW, 12, caps=(False, False))
            p.nozzle(0, y, .3, .37, .85, lod)
        if detail:
            for x in (-1.04, 1.04):
                p.box((x, 0, 1.0), (.12, 1.2, .5), PAINT_2, .03)
                for i in range(3):
                    p.box((x * 1.07, -.36 + i * .36, 1.0), (.05, .18, .3), WARM, 0)
    elif name == "gear":
        # Mount plate, armoured strut, piston, side braces and a broad two-toed foot.
        p.box((0, 1.36, 0), (1.5, .26, 1.8), ARMOUR, .08)
        p.box((0, 1.16, 0), (1.1, .2, 1.3), PAINT_2, .07)
        p.loft([[(-w, y, z - d), (w, y, z - d), (w, y, z + d), (-w, y, z + d)]
                for y, w, z, d in ((1.1, .42, -.1, .42), (.5, .34, .05, .34), (.05, .27, .2, .27))], PAINT, .07)
        p.tube((0, .15, .2), (0, -.55, .1), .17, .17, METAL, 10)
        p.tube((0, -.45, .11), (0, -1.1, 0), .11, .11, CERAMIC, 10)
        p.tube((-.42, .05, .2), (.42, .05, .2), .13, .13, ARMOUR, 10)
        for x in (-.55, .55):
            p.tube((x, 1.1, -.65), (x * .5, -.9, -.2), .08, .07, METAL, 8)
            p.tube((x, 1.1, .65), (x * .5, -.9, .25), .06, .05, ARMOUR, 8)
        p.tube((0, -1.12, -.26), (0, -1.12, .26), .2, .2, ARMOUR, 10)
        for z in (-.62, .62):
            p.loft([[(-w, y, z - d), (w, y, z - d), (w, y, z + d), (-w, y, z + d)]
                    for y, w, d in ((-1.46, .8, .46), (-1.3, .78, .44), (-1.14, .52, .26))], PAINT, .04)
            p.box((0, -1.47, z), (1.68, .08, .98), ARMOUR, 0)
            for x in (-.7, .7):
                p.box((x, -1.22, z), (.1, .1, .5), ACCENT, 0)
        p.box((0, -1.36, 0), (.46, .12, .5), PAINT_2, .03)
    elif name == "antenna":
        p.tube((0, -1.5, 0), (0, -1.1, 0), .7, .5, PAINT_2, sides)
        p.tube((0, -1.1, 0), (0, .2, 0), .14, .12, METAL, 8)
        rings = [circle(z, r, sides, 0, .35) for z, r in ((-.2, .12), (.02, .7), (.34, 1.3))]
        p.loft(rings, PAINT, 0, caps=(True, False))
        p.tube((0, .35, 0), (0, .35, .9), .06, .06, METAL, 6)
        p.tube((0, .35, .86), (0, .35, 1.02), .14, .1, GLOW, 8)
    elif name == "turret":
        p.tube((0, -1.5, 0), (0, -.9, 0), 1.3, 1.1, ARMOUR, 12)
        prism(part, [(-1.0, -.9), (.9, -.9), (1.1, -.35), (.4, .2), (-1.0, .2)], -.85, .85, mat=PAINT)
        for s in (-1, 1):
            p.tube((s * .42, -.3, .6), (s * .42, -.3, 2.3), .16, .12, METAL, 8)
            p.tube((s * .42, -.3, 1.9), (s * .42, -.3, 2.42), .2, .2, ARMOUR, 8)
        p.box((0, .28, -.4), (.5, .14, .6), WARNING, .04)
    elif name == "sensor":
        p.tube((0, -1.5, 0), (0, -.8, 0), .6, .3, PAINT_2, 8)
        p.tube((0, -.8, 0), (0, .5, 0), .12, .1, METAL, 8)
        p.tube((0, .3, -.6), (0, .3, .8), .34, .26, PAINT, 10)
        p.tube((0, .3, .8), (0, .3, .9), .2, .2, GLOW, 10)
        for s in (-1, 1):
            p.box((s * .7, .3, -.1), (.8, .06, .4), ARMOUR, .01)
            p.tube((s * 1.1, .3, -.1), (s * 1.1, 1.2, -.1), .035, .01, METAL, 6)
    elif name == "shield":
        p.tube((0, -1.5, 0), (0, -1.0, 0), 1.35, 1.15, ARMOUR, 12)
        for i in range(6):
            a = math.tau * i / 6
            p.tube((math.cos(a) * 1.0, -1.05, math.sin(a) * 1.0), (math.cos(a) * .6, .1, math.sin(a) * .6), .14, .08, PAINT, 8)
        p.tube((0, -1.0, 0), (0, -.55, 0), .55, .4, METAL, 12)
        p.tube((0, -.55, 0), (0, .0, 0), .4, .1, GLOW, 12)
    elif name == "docking":
        p.tube((0, 0, -1.5), (0, 0, .7), 1.2, 1.2, PAINT_2, 12)
        p.tube((0, 0, .7), (0, 0, 1.5), 1.42, 1.3, PAINT, 12)
        p.tube((0, 0, 1.5), (0, 0, 1.56), .92, .92, ARMOUR, 12)
        onto(p, "+z", lambda q: (hoop(q, 0, 0, 1.08, .08, 1.54, WARNING), hoop(q, 0, 0, .66, .05, 1.6, GLOW)))
    elif name == "radiator":
        # A framed heat panel on a root coupling: dark vanes in bays, not a flat slab.
        p.box((0, 0, -1.32), (.62, 1.2, .36), ARMOUR, .1)
        p.tube((0, 0, -1.3), (0, 0, -.9), .3, .26, PAINT_2, 10)
        p.box((0, 0, 1.65), (.08, 2.5, 5.1), ARMOUR, 0)
        for y in (-1.36, 1.36):
            p.box((0, y, 1.65), (.26, .24, 5.5), PAINT, .07)
            pipe(p, (0, y * .86, -.9), (0, y * .86, 4.2), .055, METAL, 4)
        for z in (-1.0, .75, 2.55, 4.33):
            p.box((0, 0, z), (.24, 2.6, .18), PAINT_2, .05)
        for bay in range(3):
            start = -.88 + bay * 1.78
            for i in range(7 if detail else 3):
                z = start + (i + .5) * 1.52 / (7 if detail else 3)
                p.box((0, 0, z), (.17, 2.1, .1 if detail else .3), RADIATOR, 0)
        for y in (-1.36, 1.36):
            p.box((0, y, 4.5), (.3, .26, .22), ACCENT, .04)
            p.tube((0, y * .35, -1.2), (0, y * 1.05, 1.7), .09, .07, METAL, 8)
    elif name == "solar":
        p.tube((0, -1.5, 0), (1.5, 0, 1.5), .2, .14, METAL, 8)
        p.box((1.5, 0, 1.5), (5.8, .08, 5.8), ARMOUR, .02)
        for i in range(4):
            for j in range(4):
                p.box((-.66 + i * 1.44, .07, -.66 + j * 1.44), (1.32, .05, 1.32), ACCENT, .01)
        p.box((1.5, .12, 1.5), (5.9, .06, .12), METAL, .01)
    elif name == "battery":
        p.box((0, -1.2, 0), (2.2, .5, 2.2), ARMOUR, .1)
        for x in (-.55, .55):
            for z in (-.55, .55):
                p.tube((x, -.95, z), (x, .5, z), .44, .44, PAINT_2, 10)
                p.tube((x, -.4, z), (x, .1, z), .47, .47, GLOW, 10, caps=(False, False))
                p.tube((x, .5, z), (x, .68, z), .22, .16, METAL, 8)
    return part


# ---------------------------------------------------------------- power conduit
CABLE_Y, RISER = -1.238, 1.06


def conduit(name, lod):
    """A hub with one arm per linked neighbour; risers hug a corner so rooms stay walkable."""
    part = Part(name, lod)
    live = name == "cable-live"
    def run(p, a, b):
        mid = (Vector(a) + Vector(b)) / 2
        if live:
            lift = Vector((0, .034, 0)) if abs(a[1] - b[1]) < .01 else Vector((-.03, 0, -.03))
            step = (Vector(b) - Vector(a)).normalized() * .035
            p.tube(mid - step + lift, mid + step + lift, .014, .014, WARM, 4)
        else:
            p.tube(a, b, .024, .024, ARMOUR, 6)
            step = (Vector(b) - Vector(a)).normalized() * .07
            p.tube(mid - step, mid + step, .036, .036, METAL, 6)
    hub = part.on()
    if live:
        hub.box((0, CABLE_Y + .036, 0), (.05, .012, .05), WARM, 0)
    else:
        hub.box((0, CABLE_Y, 0), (.14, .06, .14), PAINT_2, 0)
    centre = (0, CABLE_Y, 0)
    for face, (_, _, n) in FACES.items():
        p = part.on("linked", face)
        if n[1] == 0:
            run(p, centre, (n[0] * H, CABLE_Y, n[2] * H))
        else:
            corner = (RISER, CABLE_Y, RISER)
            run(p, centre, corner)
            run(p, corner, (RISER, n[1] * H, RISER))
    return part


def switch(lod):
    part = Part("switch", lod)
    p = part.on()
    p.box((0, CABLE_Y + .12, 0), (.62, .34, .62), PAINT_2, .08)
    p.box((0, CABLE_Y + .34, 0), (.36, .1, .36), WARNING, .03)
    p.tube((0, CABLE_Y + .36, 0), (.14, CABLE_Y + .72, 0), .05, .05, METAL, 8)
    p.tube((.14, CABLE_Y + .72, 0), (.17, CABLE_Y + .8, 0), .09, .09, WARNING, 8)
    return part


def holotable(lod):
    """Origin is the glass of the table; the deck is a metre below."""
    part = Part("holotable", lod)
    p = part.on()
    n = 48 if lod == 0 else 16
    def lathe(profile, mat, bevel=0):
        rings = [[(math.cos(math.tau * i / n) * r, y, math.sin(math.tau * i / n) * r) for i in range(n)] for r, y in profile]
        p.loft(rings, mat, bevel, caps=(False, False))
    lathe(((.5, -1.0), (.47, -.93), (.27, -.86), (.19, -.62), (.2, -.4), (.34, -.24)), ARMOUR)
    lathe(((.34, -.24), (.58, -.17), (.69, -.085), (.7, -.035)), PAINT_2)
    lathe(((.7, -.035), (.685, .004), (.625, .006), (.615, -.035)), METAL)
    lathe(((.615, -.035), (.02, -.04)), ARMOUR)
    lathe(((.205, -.55), (.215, -.53), (.215, -.49), (.205, -.47)), GLOW)
    lathe(((.595, -.172), (.63, -.152), (.648, -.136)), WARM)
    if lod == 0:
        for i in range(8):
            a = math.tau * (i + .5) / 8
            c, s = math.cos(a), math.sin(a)
            p.tube((c * .5, -.985, s * .5), (c * .23, -.7, s * .23), .028, .028, METAL, 6)
            p.tube((c * .2, -.42, s * .2), (c * .57, -.2, s * .57), .024, .024, METAL, 6)
        for i in range(24):
            a = math.tau * i / 24
            p.tube((math.cos(a) * .66, .004, math.sin(a) * .66), (math.cos(a) * .66, .016, math.sin(a) * .66), .012, .012, WARM if i % 6 == 0 else ARMOUR, 6)
    return part


HULLS = ("armour", "slope", "slope-long", "corner", "corner-in", "round", "round-corner", "dome", "cylinder", "taper",
         "nose", "canopy", "bow-side", "bow-crest", "bow-shoulder", "panorama", "wing", "fin", "truss", "container")
SYSTEMS = ("engine", "engine-heavy", "thruster", "gear", "antenna", "turret", "sensor", "shield", "docking", "radiator",
           "solar", "battery")


def parts(lod):
    for name in ROOMS:
        yield room(name, lod)
    yield holotable(lod)
    for name in HULLS:
        yield hull(name, lod)
    for name in SYSTEMS:
        yield system(name, lod)
    yield conduit("cable", lod)
    yield conduit("cable-live", lod)
    yield switch(lod)


def build():
    materials = kit.preview_materials()
    scene = bpy.context.scene
    for obj in list(scene.collection.objects):
        bpy.data.objects.remove(obj)
    objects = []
    for lod in (0, 1):
        collection = bpy.data.collections.new("LOD%d" % lod)
        scene.collection.children.link(collection)
        for part in parts(lod):
            for piece in part.pieces.values():
                if not piece.faces:
                    continue
                obj = kit.realise(piece, collection, materials, bevel=True, longest=9)
                if "Machined edges" in obj.modifiers:
                    obj.modifiers["Machined edges"].width = .045
                    obj.modifiers["Machined edges"].segments = 1
                objects.append((piece, obj))
    depsgraph = bpy.context.evaluated_depsgraph_get()
    # Pieces overlap in place, so each is shaded alone: hide the rest from the occlusion rays.
    counts = [0, 0]
    with open(OUTPUT, "wb") as f:
        def text(s):
            raw = s.encode("utf-8"); f.write(struct.pack("<B", len(raw)) + raw)
        f.write(b"SHUL" + struct.pack("<ii", 1, len(objects)))
        for piece, obj in objects:
            positions, normals, colours, indices = kit.export(obj, depsgraph)
            counts[piece.lod] += len(indices) // 3
            text(piece.module); f.write(struct.pack("<B", CONDITIONS[piece.condition])); text(piece.socket)
            f.write(struct.pack("<Bii", piece.lod, len(positions), len(indices)))
            for p, n, c in zip(positions, normals, colours):
                f.write(struct.pack("<6f4B", *p, *n, *c))
            f.write(struct.pack("<%di" % len(indices), *indices))
    return {"pieces": len(objects), "triangles_by_lod_all_pieces": counts, "bytes": os.path.getsize(OUTPUT)}


if __name__ == "__main__":
    print(build())
