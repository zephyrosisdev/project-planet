"""Fast offline clearance check of the starter layout, grouped by hull piece (no Blender needed).

The Unity review (PlanetSpacecraft.ReviewHull) is the acceptance check; this narrows down faults.
"""
import math, os, struct, collections, sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
PATH = os.path.join(ROOT, "Assets", "MassiveArmy", "Resources", "MassiveArmy", "ShipArt", "HullCatalogue.bytes")
ROOMS = [("hangar", (0, 1, -14), (52, 11, 48)), ("corridor", (0, -1, 16), (19, 7, 12)), ("cockpit", (0, -1, 30), (19, 7, 16))]
STARTER = [("hangar", (0, 1, -14), 0), ("corridor", (0, -1, 16), 0), ("cockpit", (0, -1, 30), 0),
           ("main-engine", (-30, 0, -32), 0), ("main-engine", (30, 0, -32), 0),
           ("thruster", (-28, 0, -26), -270), ("thruster", (-28, 0, 2), -270),
           ("thruster", (28, 0, -26), -90), ("thruster", (28, 0, 2), -90)]
STARTER += [("saucer-port", (-26, 1, -14), 0), ("saucer-starboard", (26, 1, -14), 0),
            ("pod-port", (-30, 1, -30), 0), ("pod-starboard", (30, 1, -30), 0)]
if "wings" in sys.argv:
    STARTER[-4:] = [("wing-port", (-26, 1, -14), 0), ("wing-starboard", (26, 1, -14), 0),
                    ("fin-port", (-30, 1, -30), 0), ("fin-starboard", (30, 1, -30), 0)]
OCCUPIED = {"hangar": {"forward", "core", "engine--1", "engine-1"}, "corridor": {"aft", "forward"}, "cockpit": {"aft"}}

if "port" in sys.argv:  # an engineering module plugged into the port socket
    ROOMS.append(("engineering", (-32, -1, -10), (12, 7, 12)))  # yaw -90 keeps a square footprint
    STARTER.append(("engineering", (-32, -1, -10), -90))
    OCCUPIED["hangar"].add("engineering")
    OCCUPIED["engineering"] = {"aft"}


def pieces():
    with open(PATH, "rb") as f:
        take = lambda fmt: struct.unpack(fmt, f.read(struct.calcsize(fmt)))
        text = lambda: f.read(take("<B")[0]).decode()
        f.read(4); _, count = take("<ii")
        for number in range(count):
            module = text(); condition = take("<B")[0]; socket = text()
            lod, nv, ni = take("<Bii")
            data = [take("<6f4B") for _ in range(nv)]
            yield number, module, condition, socket, lod, data, take("<%di" % ni)


faults = collections.defaultdict(list)
bad = collections.Counter()
for number, module, condition, socket, lod, data, indices in pieces():
    for d in data:
        if not .5 < d[3] ** 2 + d[4] ** 2 + d[5] ** 2 < 1.6:
            bad[(number, module, socket, lod, d[6] // 16)] += 1
    for definition, at, yaw in STARTER:
        if definition != module or lod != 0:
            continue
        taken = socket in OCCUPIED.get(module, set())
        if condition == 1 and taken or condition == 2 and not taken:
            continue
        c, s = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))
        world = [(at[0] + d[0] * c + d[2] * s, at[1] + d[1], at[2] - d[0] * s + d[2] * c) for d in data]
        for i in range(0, len(indices), 3):
            a, b, d = (world[indices[i + k]] for k in range(3))
            steps = max(1, min(40, math.ceil(max(math.dist(a, b), math.dist(a, d)) / .6)))
            for x in range(steps + 1):
                for y in range(steps + 1 - x):
                    p = [a[k] + (b[k] - a[k]) * x / steps + (d[k] - a[k]) * y / steps for k in range(3)]
                    key = "%s #%d %s %s" % (module, number, ["always", "free", "occupied"][condition], socket)
                    for name, centre, size in ROOMS:
                        if all(abs(p[k] - centre[k]) < size[k] / 2 - .55 for k in range(3)):
                            faults[("room " + name, key)].append(p)
                    if abs(p[0]) < 6.4 and -4 + (p[2] + 38) * 4 / 14 - .1 < p[1] < 4.6 and -52 < p[2] < -38.6:
                        faults[("ramp", key)].append(p)
                    if p[1] < -6.3 and not (16 < abs(p[0]) < 22 and -6 < p[2] < 2):  # landing gear
                        faults[("low", key)].append(p)
for key, points in sorted(faults.items()):
    lows = [round(min(p[k] for p in points), 2) for k in range(3)]
    highs = [round(max(p[k] for p in points), 2) for k in range(3)]
    print(key, len(points), "x/y/z", list(zip(lows, highs)))
print("bad normals (piece, module, socket, lod, material):", dict(bad))
print("clear" if not faults and not bad else "%d fault groups" % len(faults))
