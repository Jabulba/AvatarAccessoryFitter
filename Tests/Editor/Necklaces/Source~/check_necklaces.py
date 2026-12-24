"""Reimports every test necklace, prints its facts, checks them and draws one picture for each.

  blender --background --factory-startup --python check_necklaces.py -- [FBX_FOLDER] [PICTURE_FOLDER]
"""
import math
import os
import sys

import bpy
import numpy as np
from io_scene_fbx import parse_fbx
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

NAMES = ["PlainSplit", "PlainMerged", "OneBone", "GoodRig", "BadWeights", "PendantBoneOnly", "PlainCord",
         "OpenCord"]
RIGGED = {"OneBone", "GoodRig", "BadWeights", "PendantBoneOnly"}
failures = []


def expect(ok, text):
    print("   ", "ok  " if ok else "FAIL", text)
    if not ok:
        failures.append(text)


def mm(v):
    return "(" + ", ".join(f"{x * 1000:.1f}" for x in v) + ")"


class Island:
    def __init__(self, obj, ids, triangles):
        self.obj, self.ids = obj, sorted(ids)
        index = {v: i for i, v in enumerate(self.ids)}
        self.points = [obj.matrix_world @ obj.data.vertices[i].co for i in self.ids]
        self.triangles = [tuple(index[i] for i in t) for t in triangles]
        a = np.array(self.points)
        self.low, self.high = a.min(0), a.max(0)
        self.size = self.high - self.low
        p = a - a.mean(0)
        t = np.array(self.triangles)
        cross = np.cross(p[t[:, 1]] - p[t[:, 0]], p[t[:, 2]] - p[t[:, 0]])
        self.volume = float((p[t[:, 0]] * cross).sum() / 6)
        self.double_area = float(np.linalg.norm(cross, axis=1).sum())
        self.smallest = float(np.linalg.norm(cross, axis=1).min() / 2)
        edges = {}
        for t in self.triangles:
            for i in range(3):
                e = tuple(sorted((t[i], t[(i + 1) % 3])))
                edges[e] = edges.get(e, 0) + 1
        self.edges = edges
        self.closed = all(n == 2 for n in edges.values())
        self.euler = len(self.ids) - len(edges) + len(self.triangles)
        self.tree = BVHTree.FromPolygons(self.points, self.triangles)

    # The same rule as the tool: a piece this thin for its span counts as a strand.
    @property
    def slender(self):
        return self.double_area < float((self.size ** 2).sum())


def islands(obj):
    """Connected geometry, with vertices at exactly the same place counted as one, as the tool does."""
    mesh = obj.data
    mesh.calc_loop_triangles()
    first, parent = {}, list(range(len(mesh.vertices)))
    for v in mesh.vertices:
        parent[v.index] = first.setdefault(tuple(v.co), v.index)
    doubles = len(mesh.vertices) - len(first)

    def root(i):
        while parent[i] != i:
            i = parent[i]
        return i
    triangles = [tuple(t.vertices) for t in mesh.loop_triangles]
    for a, b, c in triangles:
        parent[root(b)] = root(a)
        parent[root(c)] = root(a)
    groups = {}
    for t in triangles:
        groups.setdefault(root(t[0]), []).append(t)
    found = [Island(obj, {i for t in g for i in t}, g) for g in groups.values()]
    return sorted(found, key=lambda i: -np.linalg.norm(i.size)), doubles, len(triangles)


def rings(cord):
    """Follow the tool: join the shortest edge of every triangle, which gives one group for each ring."""
    group = list(range(len(cord.points)))

    def root(i):
        while group[i] != i:
            i = group[i]
        return i
    links = []
    for t in cord.triangles:
        lengths = [(cord.points[t[i]] - cord.points[t[(i + 1) % 3]]).length for i in range(3)]
        i = lengths.index(min(lengths))
        a, b, c = t[i], t[(i + 1) % 3], t[(i + 2) % 3]
        group[root(b)] = root(a)
        links.append((a, c))
    members, near = {}, {}
    for i in range(len(cord.points)):
        members.setdefault(root(i), []).append(i)
    for a, b in links:
        a, b = root(a), root(b)
        if a != b:
            near.setdefault(a, set()).add(b)
            near.setdefault(b, set()).add(a)
    ends = [r for r in near if len(near[r]) == 1]
    walk = [ends[0] if ends else max(near, key=lambda r: -sum(cord.points[i].y for i in members[r]))]
    while True:
        following = [r for r in sorted(near[walk[-1]]) if r not in walk[-2:] and r != walk[0]]
        if not following:
            break
        walk.append(following[0])
    order = [members[r] for r in walk]
    centers = [sum((cord.points[i] for i in m), Vector()) / len(m) for m in order]
    clean = len(walk) == len(members) and all(len(n) in (1, 2) for n in near.values()) and len(ends) in (0, 2)
    return order, centers, clean, bool(ends)


def surrounded(part, center, axis):
    """Something of the part lies on both sides in four directions around the axis, and the center is not inside it."""
    axis = axis.normalized()
    u = axis.cross(Vector((0, 0, 1)) if abs(axis.z) < .9 else Vector((0, 1, 0))).normalized()
    v = axis.cross(u)
    around = all(part.tree.ray_cast(center, s * d)[0] for d in (u, v, u + v, u - v) for s in (1, -1))
    return around and not inside(part, center)


def inside(part, p):
    angle = 0
    for t in part.triangles:
        a, b, c = (part.points[i] - p for i in t)
        x, y, z = a.length, b.length, c.length
        angle += 2 * math.atan2(a.dot(b.cross(c)), x * y * z + a.dot(b) * z + b.dot(c) * x + c.dot(a) * y)
    return abs(angle) > 2 * math.pi


def gap(a, b):
    """Smallest distance between two surfaces, sampled densely on both."""
    best = math.inf
    for one, two in ((a, b), (b, a)):
        for t in one.triangles:
            p, q, r = (one.points[i] for i in t)
            if min((p - Vector(two.low)).length, (p - Vector(two.high)).length) > .3:
                continue
            for i in range(9):
                for j in range(9 - i):
                    s = p + (q - p) * i / 8 + (r - p) * j / 8
                    found = two.tree.find_nearest(s, .02)
                    if found[0]:
                        best = min(best, found[3])
    return best


def clearance(name, cord, part):
    expect(not cord.tree.overlap(part.tree), f"{name}: no triangle of the cord cuts it, smallest gap {gap(cord, part) * 1000:.2f} mm")


def turned(obj, armature, bone, axis, degrees=20):
    """World points of the object with one bone turned around an axis through its head."""
    pose = armature.pose.bones[bone]
    rest = armature.data.bones[bone].matrix_local
    head = rest.translation
    turn = Matrix.Translation(head) @ Matrix.Rotation(math.radians(degrees), 4, axis) @ Matrix.Translation(-head)
    pose.matrix = turn @ rest
    bpy.context.view_layer.update()
    evaluated = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
    mesh = evaluated.to_mesh()
    result = np.array([evaluated.matrix_world @ v.co for v in mesh.vertices])
    evaluated.to_mesh_clear()
    pose.matrix_basis = Matrix()
    bpy.context.view_layer.update()
    return result


def bend(before, after):
    """Largest distance left after the best rigid move: 0 means that the shape is the same."""
    p, q = before - before.mean(0), after - after.mean(0)
    u, _, v = np.linalg.svd(p.T @ q)
    d = np.sign(np.linalg.det(v.T @ u.T))
    r = v.T @ np.diag([1, 1, d]) @ u.T
    return np.linalg.norm(p @ r.T - q, axis=1).max() * 1000


def raw(path):
    """Object transforms, units and axes exactly as they are written in the file."""
    root, version = parse_fbx.parse(path)
    find = lambda e, key: next((c for c in e.elems if c.id == key), None)

    def props(e):
        block = find(e, b"Properties70")
        return {p.props[0]: p.props[4:] for p in block.elems} if block else {}
    settings = props(find(root, b"GlobalSettings"))
    print("  file: version", version, *(f"{k.decode()}={settings[k][0]}" for k in
          (b"UpAxis", b"FrontAxis", b"FrontAxisSign", b"CoordAxis", b"UnitScaleFactor")))
    for e in find(root, b"Objects").elems:
        if e.id == b"Model" and e.props[2] in (b"Mesh", b"Null"):
            p = props(e)
            print("   node", e.props[1].split(b"\0")[0].decode(), *(f"{k.decode()[4:]}="
                  + str(tuple(round(x, 4) for x in p.get(k, d))) for k, d in
                  ((b"Lcl Translation", (0, 0, 0)), (b"Lcl Rotation", (0, 0, 0)), (b"Lcl Scaling", (1, 1, 1)))))


def weights_of(obj):
    names = [g.name for g in obj.vertex_groups]
    return [{names[g.group]: g.weight for g in v.groups if g.weight > 0} for v in obj.data.vertices]


def check(name, folder):
    print(f"\n=== {name}")
    path = os.path.join(folder, name + ".fbx")
    raw(path)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)
    bpy.context.view_layer.update()
    meshes = sorted((o for o in bpy.data.objects if o.type == 'MESH'), key=lambda o: o.name)
    armatures = [o for o in bpy.data.objects if o.type == 'ARMATURE']
    everything, vertices, triangles = [], 0, 0
    for o in sorted(bpy.data.objects, key=lambda o: o.name):
        print(f"  object {o.name} ({o.type.lower()}), parent {o.parent.name if o.parent else '-'}, origin {mm(o.matrix_world.translation)} mm")
    for o in meshes:
        found, doubles, count = islands(o)
        everything += found
        vertices += len(o.data.vertices)
        triangles += count
        expect(not doubles and len(o.data.uv_layers) == 1 and [m.name for m in o.data.materials] == ["Necklace"],
               f"{o.name}: no doubled vertices, one UV map, one material")
        uv = np.array([d.uv for d in o.data.uv_layers[0].data])
        expect(uv.min() >= 0 and uv.max() <= 1, f"{o.name}: UVs inside 0..1")
    everything.sort(key=lambda i: -np.linalg.norm(i.size))      # the cord spans the most
    a = np.array([p for i in everything for p in i.points])
    print(f"  total: {len(everything)} islands, {vertices} vertices, {triangles} triangles, {len(bpy.data.materials)} material, size {mm(a.max(0) - a.min(0))} mm (wide, deep, high)")
    for i in everything:
        print(f"   island in {i.obj.name}: {len(i.ids)} vertices, {len(i.triangles)} triangles, size {mm(i.size)} mm, slender {i.slender}")
        expect(i.closed and i.volume > 0 and i.smallest > 1e-9, "closed surface, faces point outward, no empty faces")

    cord, others = everything[0], everything[1:]
    order, centers, clean, is_open = rings(cord)
    sides = {len(m) for m in order}
    radii = [(cord.points[i] - c).length * 1000 for m, c in zip(order, centers) for i in m]
    spacing = [(b - a).length * 1000 for a, b in zip(centers, centers[1:])]
    print(f"   cord: {'two ends' if is_open else 'closed loop'}, {len(order)} rings of {sides}, radius {min(radii):.3f} to {max(radii):.3f} mm, rings {min(spacing):.1f} to {max(spacing):.1f} mm apart")
    expect(clean and len(sides) == 1 and is_open == (name == "OpenCord") and cord.euler == (2 if is_open else 0),
           "cord is one island, one row of equal rings" + ("" if is_open else " that closes"))
    n = len(centers)
    front = min(range(n), key=lambda i: centers[i].y)
    top = max(range(n), key=lambda i: centers[i].z)
    print(f"   front ring at {mm(centers[front])}, highest ring at {mm(centers[top])} mm")
    pendant = next((i for i in others if i.low[2] < cord.low[2]), None)
    has_pendant = name != "PlainCord"
    expect(bool(pendant) == has_pendant and len(others) == has_pendant + (name == "OpenCord"), "right number of parts")
    attachment = centers[front]
    if pendant:
        along = centers[(front + 1) % n] - centers[front - 1]
        expect(surrounded(pendant, attachment, along) and not pendant.slender, "cord middle goes through the pendant's loop")
        clearance("pendant", cord, pendant)
        expect(len(pendant.triangles) < 600 and .03 <= pendant.size[2] <= .06, "pendant size and triangle count in range")
        d = (pendant.obj.matrix_world.translation - attachment).length * 1000
        print(f"   pendant object's origin is {d:.1f} mm from the attachment point {mm(attachment)}")
        if name == "PlainSplit":
            expect(d > 1000 and pendant.obj.matrix_world.translation.length < 1e-6, "FLAW: pendant origin is at the scene origin")
        if name == "OpenCord":
            expect(d < .05, "pendant origin is at the attachment point")
    if name == "OpenCord":
        barrel = next(i for i in others if i is not pendant)
        gap_axis = centers[-1] - centers[0]
        expect(barrel.obj.name == "Clasp" and surrounded(barrel, centers[0], gap_axis) and surrounded(barrel, centers[-1], gap_axis),
               f"both cord ends are inside the clasp, {gap_axis.length * 1000:.1f} mm apart")
        clearance("clasp", cord, barrel)

    expect(bool(armatures) == (name in RIGGED) and len(armatures) <= 1, "armature only where it belongs")
    shares = {}
    for armature in armatures:
        for b in armature.data.bones:
            print(f"   bone {b.name}, parent {b.parent.name if b.parent else '-'}, head {mm(armature.matrix_world @ b.head_local)}")
        for o in meshes:
            if not o.vertex_groups:
                expect(name == "PendantBoneOnly" and o.name == "Cord" and not o.parent, f"{o.name} has no bones")
                continue
            shares[o] = w = weights_of(o)
            sums = [sum(x.values()) for x in w]
            most = max(map(len, w))
            print(f"   weights of {o.name}: up to {most} bones for each vertex, sums {min(sums):.6f} to {max(sums):.6f}")
            expect(most <= 4 and min(map(len, w)) >= 1 and max(abs(s - 1) for s in sums) < 1e-4, "weights are normalized, at most 4")
        bones = armature.data.bones
        if pendant and "PendantBone" in bones:
            d = (armature.matrix_world @ bones["PendantBone"].head_local - attachment).length * 1000
            expect(abs(d - (15 if name == "BadWeights" else 0)) < .05,
                   ("FLAW: " if name == "BadWeights" else "") + f"pendant bone is {d:.2f} mm from the attachment point")
        if pendant:
            w = [shares[pendant.obj][i] for i in pendant.ids]
            if name == "BadWeights":
                expect(all(set(x) == {"PendantBone", "Cord4.L"} for x in w),
                       f"FLAW: pendant shared with Cord4.L, {min(x['Cord4.L'] for x in w):.2f} to {max(x['Cord4.L'] for x in w):.2f}")
            else:
                only = "Bone" if name == "OneBone" else "PendantBone"
                expect(all(set(x) == {only} for x in w), f"whole pendant follows only {only}")
            obj = pendant.obj
            rest = np.array([obj.matrix_world @ v.co for v in obj.data.vertices])
            for bone in ["PendantBone", "Cord4.L"] if "Cord4.L" in bones else [bones[0].name]:
                bends = {a: bend(rest[pendant.ids], turned(obj, armature, bone, a)[pendant.ids]) for a in "XYZ"}
                moves = max(np.linalg.norm(turned(obj, armature, bone, a) - rest, axis=1)[pendant.ids].max() for a in "XY") * 1000
                worst = max(bends.values())
                expect(worst > 1 if name == "BadWeights" else worst < .01,
                       ("FLAW: " if name == "BadWeights" else "") + f"{bone} turned 20 degrees: pendant shape changes "
                       + ", ".join(f"{b:.3f} mm ({a})" for a, b in bends.items()) + f", moves up to {moves:.1f} mm")
        if name in ("GoodRig", "BadWeights", "OneBone"):
            w = shares[cord.obj]
            wrong = [i for i in cord.ids if cord.obj.data.vertices[i].co.x > .012 and any(b.endswith(".R") for b in w[i])]
            expect(len(wrong) == (6 if name == "BadWeights" else 0),
                   ("FLAW: " if name == "BadWeights" else "") + f"{len(wrong)} cord vertices on the left follow a bone on the right")
            jumps = [abs(w[cord.ids[i]].get(b, 0) - w[cord.ids[j]].get(b, 0)) for i, j in cord.edges
                     for b in {**w[cord.ids[i]], **w[cord.ids[j]]}]
            expect(max(jumps) > .5 if name == "BadWeights" else max(jumps) < .3,
                   f"largest weight step between neighbouring cord vertices {max(jumps):.2f}")
            expect({b for x in w for b in x} == {b.name for b in bones}, "every bone has weight")
    return cord, pendant, attachment, armatures[0] if armatures else None, shares


# --- Pictures --------------------------------------------------------------------------------

COLORS = [(.90, .30, .25), (.95, .65, .15), (.55, .75, .20), (.15, .65, .55), (.20, .45, .90), (.60, .35, .85),
          (.90, .40, .70), (.55, .40, .25), (.10, .75, .90), (.75, .75, .30), (.45, .45, .45)]


def draw(name, facts, folder):
    cord, pendant, attachment, armature, shares = facts
    scene = bpy.context.scene
    sources = [o for o in bpy.data.objects if o.type == 'MESH']
    bones = []
    for b in armature.data.bones if armature else ():
        # An FBX has no bone lengths. Where a tail does not meet the next bone, the importer guessed it: draw 15 mm.
        head, tail = armature.matrix_world @ b.head_local, armature.matrix_world @ b.tail_local
        if not any((c.head_local - b.tail_local).length < 1e-4 for c in b.children) and not (b.name[-1] in "LR" or b.name == "Chain10"):
            tail = head + (tail - head).normalized() * .015
        bones.append((b.name, head, tail))
    middle = Vector((0, -.018, 1.36))
    hue = {b[0]: COLORS[i % len(COLORS)] for i, b in enumerate(bones)}
    if "PendantBone" in hue:
        hue["PendantBone"] = (1, .1, .9)
    if name == "BadWeights":
        hue["Cord3.R"] = (1, .1, .05)

    def put(points, faces, colors, at, smooth=False):
        mesh = bpy.data.meshes.new("p")
        mesh.from_pydata(points, [], faces)
        mesh.color_attributes.new("c", 'FLOAT_COLOR', 'POINT').data.foreach_set("color", [x for c in colors for x in (*c, 1)])
        mesh.polygons.foreach_set("use_smooth", [smooth] * len(faces))
        o = bpy.data.objects.new("p", mesh)
        o.location = at
        scene.collection.objects.link(o)

    def model(at, turn=Matrix(), scale=1, near=None, by_weight=False, center=middle):
        for o in sources:
            points = [o.matrix_world @ v.co for v in o.data.vertices]
            faces = [tuple(p.vertices) for p in o.data.polygons
                     if near is None or any((points[i] - center).length < near for i in p.vertices)]
            colors = []
            for i in range(len(points)):
                c = (.78, .60, .28) if pendant and o is pendant.obj and i in pendant.ids else (.36, .42, .52)
                if o.name == "Clasp":
                    c = (.85, .45, .2)
                if by_weight:
                    c = tuple(sum(hue[b][k] * w for b, w in shares[o][i].items()) for k in range(3)) if o in shares else (.8, .8, .8)
                colors.append(c)
            put([turn @ (p - center) * scale for p in points], faces, colors, at)

    def rig(at, turn=Matrix(), scale=1, near=None, center=middle, thick=.0022, ahead=-.1):
        for bone, head, tail in bones:
            if near and (head - center).length > near:
                continue
            axis = tail - head
            if near:      # only show where the bone starts
                axis = axis.normalized() * .005
                tail = head + axis
            u = axis.cross(Vector((0, 1, 0)) if abs(axis.normalized().y) < .9 else Vector((1, 0, 0))).normalized() * thick
            v = axis.cross(u).normalized() * thick
            waist = head + axis * .2
            points = [head, waist + u, waist + v, waist - u, waist - v, tail]
            faces = [(0, 2, 1), (0, 3, 2), (0, 4, 3), (0, 1, 4), (5, 1, 2), (5, 2, 3), (5, 3, 4), (5, 4, 1)]
            # Pull the bones toward the camera so that the cord does not hide them.
            put([turn @ (p - center) * scale + Vector((0, ahead, 0)) for p in points], faces, [hue[bone]] * 6, at)

    def label(text, x, z, size=.011):
        curve = bpy.data.curves.new("t", 'FONT')
        curve.body, curve.size, curve.align_x = text, size, 'CENTER'
        o = bpy.data.objects.new("t", curve)
        o.location, o.rotation_euler = (x, -.3, z), (math.pi / 2, 0, 0)
        scene.collection.objects.link(o)

    side = Matrix.Rotation(math.pi / 2, 4, 'Z')     # the wearer now faces the right edge of the picture
    from_left = Matrix.Rotation(-math.pi / 2, 4, 'Z')
    slots = [("front", 0), ("side, front is right", .19)]
    model(Vector((0, 0, 0)))
    model(Vector((.19, 0, 0)), side)
    if armature:
        rig(Vector((0, 0, 0)))
        rig(Vector((.19, 0, 0)), side)
    x = .36
    if pendant or name == "OpenCord":
        for text, turn, dx in (("attachment, front", Matrix(), 0), ("attachment, side", side, .085)):
            model(Vector((x + dx, 0, .06)), turn, 5, .006, center=attachment)
            if armature:
                rig(Vector((x + dx, 0, .06)), turn, 5, .013, attachment, .0005)
            label(text, x + dx, .112, .008)
    else:
        model(Vector((x + .04, 0, .06)), Matrix.Rotation(math.radians(-35), 4, 'X'), 5, .008, center=attachment)
        label("front of the cord", x + .04, .112, .008)
    if name == "OpenCord":
        back = max(cord.points, key=lambda p: p.y)
        model(Vector((x + .04, 0, -.06)), Matrix.Rotation(math.pi, 4, 'Z'), 4, .008, center=Vector((0, back.y, back.z)))
        label("clasp, from behind", x + .04, -.03, .008)
    elif armature:
        model(Vector((x + .045, 0, -.066)), scale=.45, by_weight=True)
        label("colored by bone weight", x + .045, -.022, .008)
        if name == "BadWeights":
            spot = Vector((.083, -.045, 1.390))
            model(Vector((.145, 0, -.055)), Matrix.Rotation(math.radians(30), 4, 'X') @ from_left, 2.5, .025, True, spot)
            label("wrong weights, left side", .145, -.115, .007)
    for text, at in slots:
        label(text, at, .112, .008)
    label(name, .0, .126, .012)

    for o in bpy.data.objects:
        o.hide_render = o.name.split(".")[0] not in ("p", "t")
    camera = bpy.data.objects.new("camera", bpy.data.cameras.new("camera"))
    camera.data.type, camera.data.ortho_scale = 'ORTHO', .62
    camera.location, camera.rotation_euler = (.2, -2, .01), (math.pi / 2, 0, 0)
    scene.collection.objects.link(camera)
    scene.camera = camera
    scene.render.engine = 'BLENDER_WORKBENCH'
    scene.display.shading.light = 'STUDIO'
    scene.display.shading.color_type = 'VERTEX'
    scene.display.shading.show_cavity = True
    scene.display.render_aa = '16'
    scene.display.shading.background_type = 'WORLD'
    scene.view_settings.view_transform = 'Standard'
    scene.world = bpy.data.worlds.new("w")
    scene.world.color = (.03, .035, .045)
    scene.render.resolution_x, scene.render.resolution_y = 1860, 780
    scene.render.use_stamp = False
    scene.render.image_settings.file_format = 'PNG'
    scene.render.filepath = os.path.join(folder, name + ".png")
    bpy.ops.render.render(write_still=True)


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    folder = args[0] if args else os.path.join(here, "out")
    pictures = args[1] if len(args) > 1 else os.path.join(here, "pictures")
    expect(sorted(f[:-4] for f in os.listdir(folder)) == sorted(NAMES), "exactly the nine models are there")
    for name in NAMES:
        facts = check(name, folder)
        draw(name, facts, pictures)
    print(f"\n{len(failures)} failures", *failures, sep="\n  ")


try:
    main()
except BaseException:
    import traceback
    traceback.print_exc()
    sys.exit(1)
sys.exit(1 if failures else 0)
