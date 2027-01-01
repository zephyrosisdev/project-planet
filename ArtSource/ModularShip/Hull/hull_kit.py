"""Hard-surface kit for the modular ship hull.

All coordinates are Unity module-local metres: X right, Y up, Z forward.
Blender receives (x, z, y); the handedness flip is undone at export.
"""
import bpy, bmesh, math, random
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from mathutils.geometry import tessellate_polygon

# Material slots. The Unity shader and the preview materials share this order.
PAINT, PAINT_2, ACCENT, ARMOUR, METAL, CERAMIC, GLOW, WINDOW, GLASS, RADIATOR, WARNING, DRIVE = range(12)
PREVIEW = [
    ((.56, .60, .64), .55, .42, 0), ((.17, .21, .27), .55, .40, 0), ((.02, .24, .30), .6, .35, 0),
    ((.055, .062, .072), .65, .50, 0), ((.34, .36, .39), .9, .32, 0), ((.10, .085, .075), .4, .65, 0),
    ((.05, .75, 1.0), 0, .4, 4), ((1.0, .62, .28), 0, .4, 3), ((.015, .03, .045), .2, .08, 0),
    ((.12, .045, .03), .7, .45, 0), ((.85, .30, .02), .2, .45, 0), ((.10, .55, 1.0), 0, .4, 9),
    # Glazing, then the two interior paints.
    ((0.02, 0.05, 0.08), 0.2, 0.08, 0), ((0.55, 0.52, 0.45), 0.1, 0.55, 0), ((0.22, 0.22, 0.19), 0.2, 0.55, 0), ((0.14, 0.13, 0.11), 0.2, 0.7, 0),
]


class Piece:
    """Parts that are exported together and share one visibility condition."""

    def __init__(self, module, condition="always", socket="", lod=0):
        self.module, self.condition, self.socket, self.lod = module, condition, socket, lod
        self.verts, self.faces, self.mats, self.bevels = [], [], [], []

    def add(self, points, faces, mat, bevel=.12):
        base = len(self.verts)
        self.verts += [Vector(p) for p in points]
        for face in faces:
            self.faces.append([base + i for i in face])
            self.mats.append(mat)
            self.bevels.append(bevel)

    # ---- primitives -----------------------------------------------------
    def loft(self, rings, mat, bevel=.12, caps=(True, True), band_mats=None, faces=None):
        """rings: list of equal-length point lists. band_mats overrides by edge index.
        faces(band, edge) filters side faces, so one surface can be split between pieces."""
        n = len(rings[0])
        points = [p for ring in rings for p in ring]
        base = len(self.verts)
        self.verts += [Vector(p) for p in points]
        def face(ids, m):
            self.faces.append([base + i for i in ids]); self.mats.append(m); self.bevels.append(bevel)
        for r in range(len(rings) - 1):
            for i in range(n):
                if faces and not faces(r, i):
                    continue
                j = (i + 1) % n
                m = band_mats.get(i, mat) if band_mats else mat
                face([r * n + i, r * n + j, (r + 1) * n + j, (r + 1) * n + i], m)
        for end, ring, on in ((0, 0, caps[0]), (1, len(rings) - 1, caps[1])):
            if not on:
                continue
            tris = tessellate_polygon([[Vector(p) for p in rings[ring]]])
            for tri in tris:
                face([ring * n + i for i in tri], mat)

    def box(self, centre, size, mat, bevel=.08, taper=(1, 1)):
        """Box whose +Z end can be scaled in X and Y."""
        cx, cy, cz = centre
        hx, hy, hz = (s * .5 for s in size)
        def ring(z, sx, sy):
            return [(cx - hx * sx, cy - hy * sy, z), (cx + hx * sx, cy - hy * sy, z),
                    (cx + hx * sx, cy + hy * sy, z), (cx - hx * sx, cy + hy * sy, z)]
        self.loft([ring(cz - hz, 1, 1), ring(cz + hz, *taper)], mat, bevel)

    def plate(self, outline, y0, y1, mat, bevel=.12, inset=0.0, tip=None):
        """Extrude an XZ outline. inset shrinks the top; tip=(x0,x1,scale) thins outboard."""
        cx = sum(p[0] for p in outline) / len(outline)
        cz = sum(p[1] for p in outline) / len(outline)
        def thin(x, y):
            if not tip:
                return y
            x0, x1, scale = tip
            t = min(1, max(0, (abs(x) - x0) / (x1 - x0)))
            mid = (y0 + y1) * .5
            return mid + (y - mid) * (1 + (scale - 1) * t)
        def ring(y, shrink):
            out = []
            for x, z in outline:
                dx, dz = x - cx, z - cz
                length = max(.001, math.hypot(dx, dz))
                k = max(0, 1 - shrink / length)
                px, pz = cx + dx * k, cz + dz * k
                out.append((px, thin(px, y), pz))
            return out
        self.loft([ring(y0, inset * .5), ring((y0 + y1) * .5, 0), ring(y1, inset)], mat, bevel)

    def blade(self, root, tip, thickness, mat, bevel=.08):
        """Fin: root/tip are (x, y, z_back, z_front)."""
        def ring(v, t):
            x, y, zb, zf = v
            return [(x - t, y, zb), (x + t, y, zb), (x + t * .35, y, zf), (x - t * .35, y, zf)]
        self.loft([ring(root, thickness), ring(tip, thickness * .45)], mat, bevel)

    def tube(self, a, b, r0, r1, mat, sides=12, bevel=0, caps=(True, True)):
        # Close up, round things need enough facets to read as turned metal.
        if self.lod == 0 and sides >= 8 and max(r0, r1) >= .3:
            sides = sides * 2 if sides < 16 else sides * 3 // 2
        a, b = Vector(a), Vector(b)
        axis = (b - a).normalized()
        u = axis.orthogonal().normalized(); v = axis.cross(u)
        def ring(c, r):
            return [tuple(c + (u * math.cos(t) + v * math.sin(t)) * r)
                    for t in (2 * math.pi * (i + .5) / sides for i in range(sides))]
        self.loft([ring(a, r0), ring(b, r1)], mat, bevel, caps)

    def nozzle(self, x, y, z, radius, length, lod):
        """Bell pointing -Z with a throat glow and cooling rings."""
        sides = 20 if lod == 0 else (12 if lod == 1 else 8)
        end = z - length
        self.tube((x, y, z), (x, y, end), radius * .72, radius, CERAMIC, sides, caps=(False, False))
        self.tube((x, y, end), (x, y, z - length * .25), radius * .86, radius * .52, ARMOUR, sides, caps=(False, False))
        self.tube((x, y, z - length * .22), (x, y, z - length * .30), radius * .58, radius * .58, DRIVE, sides)
        if lod == 0:
            for t in (.18, .48, .78):
                zz = z - length * t
                r = radius * (.72 + .28 * t)
                self.tube((x, y, zz), (x, y, zz - length * .09), r * 1.09, r * 1.11, METAL, sides, caps=(False, False))
            for i in range(8):
                a = math.tau * i / 8
                c, s = math.cos(a), math.sin(a)
                self.tube((x + c * radius * .78, y + s * radius * .78, z + .1),
                          (x + c * radius * 1.04, y + s * radius * 1.04, end + length * .2), .09, .09, METAL, 6)

    def vents(self, centre, size, count, mat=ARMOUR):
        """Louvred vent lying flat on a top surface."""
        cx, cy, cz = centre
        w, h, d = size
        self.box((cx, cy, cz), (w, h, d), mat, .05)
        for i in range(count):
            z = cz - d / 2 + (i + .5) * d / count
            self.box((cx, cy + h * .6, z), (w * .86, h * .5, d / count * .45), METAL, .02)

    def mirrored(self):
        """Append an X-mirrored copy of everything added so far."""
        n = len(self.verts)
        self.verts += [Vector((-v.x, v.y, v.z)) for v in self.verts[:n]]
        for face, m, b in list(zip(self.faces, self.mats, self.bevels)):
            self.faces.append([n + i for i in reversed(face)]); self.mats.append(m); self.bevels.append(b)


def ring_at(profile, z, sx=1.0, sy=1.0, oy=0.0):
    """Mirror a right-half (x, y) profile, listed bottom-centre to top-centre, into a loop."""
    right = [(x * sx, y * sy + oy, z) for x, y in profile]
    left = [(-x, y, zz) for x, y, zz in reversed(right[1:-1])]
    return right + left


def preview_materials():
    out = []
    for i, (colour, metal, rough, emission) in enumerate(PREVIEW):
        name = "Hull_%02d" % i
        m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
        m.use_nodes = True
        bsdf = m.node_tree.nodes.get("Principled BSDF")
        bsdf.inputs["Base Color"].default_value = (*colour, 1)
        bsdf.inputs["Metallic"].default_value = metal
        bsdf.inputs["Roughness"].default_value = rough
        bsdf.inputs["Emission Color"].default_value = (*colour, 1)
        bsdf.inputs["Emission Strength"].default_value = emission
        out.append(m)
    return out


def realise(piece, collection, materials, bevel=True, longest=3.2):
    """Create the editable Blender object: recalculated normals, bevel and weighted normals."""
    mesh = bpy.data.meshes.new("Hull_%s_LOD%d" % (piece.module, piece.lod))
    bm = bmesh.new()
    verts = [bm.verts.new((v.x, v.z, v.y)) for v in piece.verts]
    width = bm.faces.layers.float.new("bevel")
    for face, mat in zip(piece.faces, piece.mats):
        try:
            f = bm.faces.new([verts[i] for i in face])
        except ValueError:
            continue
        f.material_index = mat
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=.002)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    if piece.lod == 0:
        # Vertex ambient occlusion needs vertices inside large plates.
        for _ in range(3 if longest > 3 else 6):
            long_edges = [e for e in bm.edges if e.calc_length() > longest]
            if not long_edges:
                break
            bmesh.ops.subdivide_edges(bm, edges=long_edges, cuts=1, use_grid_fill=True)
    bm.to_mesh(mesh); bm.free()
    for m in materials:
        mesh.materials.append(m)
    obj = bpy.data.objects.new("%s.%s.%s.LOD%d" % (piece.module, piece.condition, piece.socket, piece.lod), mesh)
    collection.objects.link(obj)
    mesh.shade_smooth()
    mesh.set_sharp_from_angle(angle=math.radians(38))
    if piece.lod == 0 and bevel:
        bevel = obj.modifiers.new("Machined edges", "BEVEL")
        bevel.width = .11; bevel.segments = 1; bevel.limit_method = "ANGLE"
        bevel.angle_limit = math.radians(34); bevel.harden_normals = False
        weighted = obj.modifiers.new("Weighted normals", "WEIGHTED_NORMAL")
        weighted.keep_sharp = True; weighted.weight = 80
    return obj


def occlusion_rays(count=20):
    rays = []
    for i in range(count):
        t = (i + .5) / count
        phi = i * 2.399963
        r = math.sqrt(t)
        rays.append((r * math.cos(phi), r * math.sin(phi), math.sqrt(1 - t)))
    return rays


RAYS = occlusion_rays()


def export(obj, depsgraph, closed_backs=True):
    """Return Unity-space (positions, normals, colours, indices) with baked vertex AO."""
    evaluated = obj.evaluated_get(depsgraph)
    mesh = evaluated.to_mesh()
    mesh.calc_loop_triangles()
    tree = BVHTree.FromPolygons([v.co.copy() for v in mesh.vertices], [list(p.vertices) for p in mesh.polygons])
    corner = mesh.corner_normals
    cache, occlusion, positions, normals, colours, indices = {}, {}, [], [], [], []

    def ambient(co, n):
        key = (round(co.x, 2), round(co.y, 2), round(co.z, 2), round(n.x, 1), round(n.y, 1), round(n.z, 1))
        if key not in occlusion:
            u = n.orthogonal().normalized(); v = n.cross(u)
            hit = 0.0
            start = co + n * .06
            for x, y, z in RAYS:
                direction = u * x + v * y + n * z
                result = tree.ray_cast(start, direction, 4.5)
                if result[0] is not None:
                    hit += 1 - result[3] / 4.5 * .6
            occlusion[key] = max(.18, 1 - hit / len(RAYS) * 1.15)
        return occlusion[key]

    for tri in mesh.loop_triangles:
        if tri.area < 1e-5:
            continue
        poly = mesh.polygons[tri.polygon_index]
        ids = []
        for vertex, loop in zip(tri.vertices, tri.loops):
            co = mesh.vertices[vertex].co
            n = Vector(corner[loop].vector)
            if n.length_squared < .5:
                n = Vector(tri.normal)
            ao = ambient(co, poly.normal)
            position = (round(co.x, 4), round(co.z, 4), round(co.y, 4))
            normal = (round(n.x, 3), round(n.z, 3), round(n.y, 3))
            colour = (poly.material_index * 16 + 8, int(ao * 255), 0, 255)
            key = (position, normal, colour)
            index = cache.get(key)
            if index is None:
                index = cache[key] = len(positions)
                positions.append(position); normals.append(normal); colours.append(colour)
            ids.append(index)
        indices += [ids[0], ids[2], ids[1]]
    evaluated.to_mesh_clear()
    return two_sided(positions, normals, colours, indices) if closed_backs else (positions, normals, colours, indices)


def two_sided(positions, normals, colours, indices):
    """Open surfaces (nozzle bells, liners, bands) get a back face, or they look see-through."""
    weld, ids = {}, []
    for p in positions:
        ids.append(weld.setdefault(tuple(round(c, 3) for c in p), len(weld)))
    parent = list(range(len(weld)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]; a = parent[a]
        return a

    triangles = [indices[i:i + 3] for i in range(0, len(indices), 3)]
    edges = set()
    for t in triangles:
        root = find(ids[t[0]])
        for v in t[1:]:
            parent[find(ids[v])] = root
        edges.update((ids[t[a]], ids[t[b]]) for a, b in ((0, 1), (1, 2), (2, 0)))
    opened = {find(a) for a, b in edges if (b, a) not in edges}
    back = {}
    for t in triangles:
        if find(ids[t[0]]) not in opened:
            continue
        for v in (t[0], t[2], t[1]):
            if v not in back:
                back[v] = len(positions)
                positions.append(positions[v]); colours.append(colours[v])
                normals.append(tuple(-c for c in normals[v]))
            indices.append(back[v])
    return positions, normals, colours, indices
