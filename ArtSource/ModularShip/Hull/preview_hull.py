"""Assemble the starter ship from the hull kit in Blender and render review views.

Run after build_hull.py. HULL_PREVIEW sets the output folder.
"""
import bpy, json, math, os, struct
from mathutils import Vector

ROOT = os.environ.get("HULL_ROOT") or os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
OUT = os.environ.get("HULL_PREVIEW") or os.path.join(ROOT, "ArtSource", "ModularShip", "Hull", "renders")
CATALOGUE = os.path.join(ROOT, "Assets", "MassiveArmy", "Resources", "MassiveArmy", "ShipArt", "HullCatalogue.bytes")
os.makedirs(OUT, exist_ok=True)

# (definition, unity position, yaw) exactly as ShipModules.Starter lays them out.
STARTER = [("hangar", (0, 1, -14), 0), ("corridor", (0, -1, 16), 0), ("cockpit", (0, -1, 30), 0),
           ("main-engine", (-30, 0, -32), 0), ("main-engine", (30, 0, -32), 0),
           ("thruster", (-28, 0, -26), -270), ("thruster", (-28, 0, 2), -270),
           ("thruster", (28, 0, -26), -90), ("thruster", (28, 0, 2), -90)]
OCCUPIED = {"hangar": {"forward", "core", "engine--1", "engine-1", "thruster--1--12", "thruster--1-16", "thruster-1--12", "thruster-1-16"},
            "corridor": {"aft", "forward"}, "cockpit": {"aft"}}


def read():
    pieces = []
    with open(CATALOGUE, "rb") as f:
        def take(fmt):
            return struct.unpack(fmt, f.read(struct.calcsize(fmt)))
        def text():
            return f.read(take("<B")[0]).decode()
        assert f.read(4) == b"SHUL"
        _, count = take("<ii")
        for _ in range(count):
            module = text(); condition = take("<B")[0]; socket = text()
            lod, vertices, indices = take("<Bii")
            data = [take("<6f4B") for _ in range(vertices)]
            pieces.append((module, condition, socket, lod, data, take("<%di" % indices)))
    return pieces


def mesh_for(name, data, indices, materials):
    mesh = bpy.data.meshes.new(name)
    # Unity (x, y, z) -> Blender (x, z, y); the swap also restores winding.
    mesh.from_pydata([(d[0], d[2], d[1]) for d in data], [],
                     [(indices[i], indices[i + 2], indices[i + 1]) for i in range(0, len(indices), 3)])
    for m in materials:
        mesh.materials.append(m)
    for p in mesh.polygons:
        p.material_index = data[p.vertices[0]][6] // 16
        p.use_smooth = True
    if mesh.validate(clean_customdata=False):
        print("repaired", name)
    if len(mesh.vertices) == len(data):
        mesh.normals_split_custom_set_from_vertices([(d[3], d[5], d[4]) for d in data])
    return mesh


def flat(name, colour, alpha=1.0, emission=0.0):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*colour, 1)
    bsdf.inputs["Roughness"].default_value = .4 if alpha == 1 else .05
    bsdf.inputs["Alpha"].default_value = alpha
    bsdf.inputs["Emission Color"].default_value = (*colour, 1)
    bsdf.inputs["Emission Strength"].default_value = emission
    if alpha < 1:
        m.surface_render_method = "BLENDED"
    return m


def interior(scene):
    """The runtime's existing module meshes and cockpit glazing, so poke-through shows."""
    with open(os.path.join(os.path.dirname(CATALOGUE), "ModularShipCatalogue.json")) as f:
        assets = {a["id"]: a for a in json.load(f)["assets"]}
    for index, (definition, at, yaw) in enumerate(STARTER):
        asset = assets[definition]
        v, c, t = asset["vertices"], asset["colours"], asset["triangles"]
        mesh = bpy.data.meshes.new("interior_%d" % index)
        mesh.from_pydata([(v[i], v[i + 2], v[i + 1]) for i in range(0, len(v), 3)], [],
                         [(t[i], t[i + 2], t[i + 1]) for i in range(0, len(t), 3)])
        slots = {}
        for polygon in mesh.polygons:
            key = tuple(c[polygon.vertices[0] * 4:polygon.vertices[0] * 4 + 4])
            if key not in slots:
                slots[key] = len(mesh.materials)
                mesh.materials.append(flat("int_%.2f_%.2f_%.2f_%.1f" % key, key[:3], emission=key[3] * 1.3))
            polygon.material_index = slots[key]
        mesh.validate()
        obj = bpy.data.objects.new(mesh.name, mesh)
        obj.location = (at[0], at[2], at[1])
        obj.rotation_euler = (0, 0, -math.radians(yaw))
        scene.collection.objects.link(obj)
    glass = bpy.data.meshes.new("glazing")
    glass.from_pydata([(-9, 38.25, -4), (9, 38.25, -4), (9, 38.25, 2), (-9, 38.25, 2)], [], [(0, 1, 2, 3)])
    glass.materials.append(flat("glazing", (.02, .12, .2), alpha=.45))
    scene.collection.objects.link(bpy.data.objects.new("glazing", glass))


def aim(camera, position, target):
    camera.location = position
    camera.rotation_euler = (Vector(target) - Vector(position)).to_track_quat("-Z", "Y").to_euler()


def main():
    old = bpy.data.scenes.get("Ship_Hull_Preview")
    if old:
        for obj in list(old.objects):
            bpy.data.objects.remove(obj)
        bpy.data.scenes.remove(old)
    scene = bpy.data.scenes.new("Ship_Hull_Preview")
    if bpy.context.window:
        bpy.context.window.scene = scene
    materials = [bpy.data.materials["Hull_%02d" % i] for i in range(12)]
    pieces = read()
    cache = {}
    triangles = 0
    for index, (definition, at, yaw) in enumerate(STARTER):
        for number, (module, condition, socket, lod, data, indices) in enumerate(pieces):
            if module != definition or lod != 0:
                continue
            occupied = socket in OCCUPIED.get(module, set())
            if condition == 1 and occupied or condition == 2 and not occupied:
                continue
            if number not in cache:
                cache[number] = mesh_for("preview_%d" % number, data, indices, materials)
            triangles += len(indices) // 3
            obj = bpy.data.objects.new("%s_%d_%d" % (module, index, number), cache[number])
            obj.location = (at[0], at[2], at[1])
            obj.rotation_euler = (0, 0, -math.radians(yaw))
            scene.collection.objects.link(obj)

    interior(scene)
    world = bpy.data.worlds.get("HullPreview") or bpy.data.worlds.new("HullPreview")
    world.use_nodes = True
    background = world.node_tree.nodes.get("Background")
    background.inputs[0].default_value = (.028, .036, .052, 1)
    background.inputs[1].default_value = 1.0
    scene.world = world
    for name, energy, colour, rotation in (("Key", 4.2, (1, .95, .88), (42, 12, 38)), ("Fill", 1.1, (.55, .7, 1), (65, 0, -100)), ("Rim", 2.4, (.7, .82, 1), (-55, 0, 25))):
        light = bpy.data.lights.new(name, "SUN")
        light.energy, light.color, light.angle = energy, colour, .02
        obj = bpy.data.objects.new(name, light)
        obj.rotation_euler = tuple(math.radians(a) for a in rotation)
        scene.collection.objects.link(obj)
    camera = bpy.data.objects.new("Camera", bpy.data.cameras.new("Camera"))
    scene.collection.objects.link(camera)
    scene.camera = camera
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x, scene.render.resolution_y = 1600, 1000
    scene.view_settings.view_transform = "AgX"
    # Blender coordinates: +Y is the nose.
    views = {
        "three_quarter": ((98, 118, 62), (0, 0, -2), 52),
        "rear_quarter": ((-92, -125, 48), (0, -4, 0), 52),
        "top": ((0, 6, 215), (0, 6.01, 0), 60),
        "side": ((230, 4, 6), (0, 4, 1), 70),
        "front": ((0, 210, 10), (0, 0, 1), 70),
        "close": ((34, 58, 14), (6, 26, -1), 45),
        "below": ((70, 80, -70), (0, 0, -2), 45),
    }
    for name in os.environ.get("HULL_VIEWS", ",".join(views)).split(","):
        position, target, lens = views[name]
        camera.data.lens = lens
        aim(camera, position, target)
        scene.render.filepath = os.path.join(OUT, name + ".png")
        bpy.ops.render.render(write_still=True, scene=scene.name)
    return {"visible_hull_triangles": triangles, "out": OUT}


summary = main()
print(summary)
result = summary
