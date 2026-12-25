"""Builds the test necklaces from code and exports one FBX for each.

  blender --background --factory-startup --python make_necklaces.py -- [OUTPUT_FOLDER] [ModelName ...]

Without a folder the files go to "out" next to this script. All geometry is made here.
Blender axes: Z is up and the wearer faces -Y, which becomes Y up and +Z in Unity.
The necklaces hang at the height of a standing person whose feet are at the scene origin.
"""
import datetime
import hashlib
import math
import os
import sys

import bpy
from io_scene_fbx import export_fbx_bin, fbx_utils
from mathutils import Matrix, Vector

MM = 0.001
CORD_RADIUS = 1.25 * MM
RINGS = 64          # closed necklace: ring 0 is the front, ring 32 the back, 1..31 the wearer's left (+X)
SIDES = 8

# Right half of the cord as control points of a smooth curve, back to front, in metres.
NECKLACE = [(0, .058, 1.452), (.050, .054, 1.451), (.092, .014, 1.440), (.094, -.032, 1.408),
            (.066, -.068, 1.360), (.028, -.090, 1.318), (0, -.094, 1.300)]
CHOKER = [(0, .062, 1.462), (.040, .061, 1.461), (.070, .030, 1.455), (.072, -.018, 1.445),
          (.044, -.060, 1.436), (0, -.070, 1.433)]


# --- Curve ---------------------------------------------------------------------------------

def closed_curve(half):
    """Dense, exactly symmetric B-spline loop that starts at the front and runs over +X to the back."""
    half = [Vector(p) for p in reversed(half)]
    control = half + [Vector((-p.x, p.y, p.z)) for p in reversed(half[1:-1])]
    n, steps, side = len(control), 256, []
    for i in range(len(half) - 1):
        a, b, c, d = (control[(i + k) % n] for k in (-1, 0, 1, 2))
        for s in range(steps):
            t = s / steps
            side.append((a * (1 - t) ** 3 + b * (3 * t ** 3 - 6 * t * t + 4)
                         + c * (-3 * t ** 3 + 3 * t * t + 3 * t + 1) + d * t ** 3) / 6)
    k = len(half) - 1
    side.append((control[k - 1] + control[k] * 4 + control[(k + 1) % n]) / 6)
    side[0].x = side[-1].x = 0
    return side + [Vector((-p.x, p.y, p.z)) for p in reversed(side[1:-1])]


def spaced(points, count, gap=None):
    """Evenly spaced points along a closed curve. A gap leaves it open around the first point."""
    lengths = [0.0]
    for i, p in enumerate(points):
        lengths.append(lengths[-1] + (points[(i + 1) % len(points)] - p).length)
    total, result, j = lengths[-1], [], 0
    for i in range(count):
        at = total * i / count if gap is None else gap / 2 + (total - gap) * i / (count - 1)
        while lengths[j + 1] < at and j + 2 < len(lengths):
            j += 1
        t = (at - lengths[j]) / (lengths[j + 1] - lengths[j])
        result.append(points[j].lerp(points[(j + 1) % len(points)], t))
    return result


# --- Shapes: (vertices, faces, uvs per face corner, smooth) -----------------------------------

def tube(centers, sides, closed):
    n = len(centers)
    tangents = []
    for i in range(n):
        before = centers[i - 1] if closed or i else centers[i]
        after = centers[(i + 1) % n] if closed or i < n - 1 else centers[i]
        tangents.append((after - before).normalized())
    # Carry one direction along the cord so that the rings do not twist.
    up = Vector((0, 0, 1)) if abs(tangents[0].z) < .9 else Vector((1, 0, 0))   # a hanging thread runs along Z
    ups = []
    for t in tangents:
        up = (up - t * up.dot(t)).normalized()
        ups.append(up)
    turn = 0.0
    if closed:
        end = (up - tangents[0] * up.dot(tangents[0])).normalized()
        turn = -math.atan2(tangents[0].dot(ups[0].cross(end)), ups[0].dot(end))
    vertices, faces, uvs = [], [], []
    for i in range(n):
        across = tangents[i].cross(ups[i])
        for j in range(sides):
            a = 2 * math.pi * j / sides + turn * i / n
            vertices.append(centers[i] + (ups[i] * math.cos(a) + across * math.sin(a)) * CORD_RADIUS)
    for i in range(n if closed else n - 1):
        for j in range(sides):
            k, m = (i + 1) % n, (j + 1) % sides
            faces.append((i * sides + j, i * sides + m, k * sides + m, k * sides + j))
            u, w, v, x = i / n, (i + 1) / n, .02 + .16 * j / sides, .02 + .16 * (j + 1) / sides
            uvs.append(((u, v), (u, x), (w, x), (w, v)))
    if not closed:
        for first, order in ((0, range(sides - 1, -1, -1)), ((n - 1) * sides, range(sides))):
            faces.append(tuple(first + j for j in order))
            uvs.append(tuple((.9 + .04 * math.cos(2 * math.pi * j / sides),
                              .95 + .04 * math.sin(2 * math.pi * j / sides)) for j in order))
    return vertices, faces, uvs, True


def pendant(at):
    """A drop with a hanging loop, one closed surface. The cord runs along X through the loop."""
    segments, around = 12, 12
    drop = .9          # the loop hangs on the cord, so its middle is a little lower
    ring = [(2.6, -.6), (3.4, -1.2), (4.2, -.9), (4.2, .9), (3.4, 1.2), (2.6, .6)]   # radius, x
    vertices, faces, uvs = [], [], []

    def add(x, y, z):
        vertices.append(at + Vector((x, y, z)) * MM)
        return len(vertices) - 1

    def face(ids, uv):
        faces.append(tuple(ids))
        uvs.append(tuple(uv))

    for s in range(segments):
        a = math.radians(-105 + 360 * s / segments)
        for r, x in ring:
            add(x, r * math.cos(a), r * math.sin(a) - drop)
    k = len(ring)
    for s in range(segments):
        for j in range(k):
            if s == 0 and j == 2:
                continue   # the drop grows out of this face
            t, m = (s + 1) % segments, (j + 1) % k
            u, w, v, x = .02 + .4 * s / segments, .02 + .4 * (s + 1) / segments, .22 + .2 * j / k, .22 + .2 * (j + 1) / k
            face((s * k + j, s * k + m, t * k + m, t * k + j), ((u, v), (u, x), (w, x), (w, v)))

    # depth, half width, thickness to the front and to the back
    body = [(6, 1.7, 1.5, 1.5), (10, 4.6, 2.4, 1.8), (17, 9.6, 3.4, 2.2), (25, 13, 4.2, 2.4),
            (32, 13.4, 4.4, 2.4), (38, 11, 3.8, 2.2), (43, 6.6, 2.6, 1.7), (46, 2.6, 1.3, 1)]
    rows = []
    for depth, half, front, back in body:
        row = []
        for i in range(around):
            a = math.radians(15 + 360 * i / around)
            y = math.sin(a)
            row.append(add(half * math.cos(a), y * (front if y < 0 else back), -depth))
        rows.append(row)
    tip = add(0, -.1, -47)

    def spot(v):   # front and back of the drop side by side
        p = (vertices[v] - at) / MM
        return p

    def body_uv(ids):
        points = [spot(v) for v in ids]
        shift = .25 if sum(p.y for p in points) < 0 else .75
        return [(shift + p.x / 60, .92 + p.z / 100) for p in points]

    def body_face(*ids):
        face(ids, body_uv(ids))

    # Corners of the open face by angle: 45, 135, 225 and 315 degrees around the drop.
    corners = [k + 3, 0 * k + 3, 0 * k + 2, k + 2]
    corners.sort(key=lambda v: math.atan2(spot(v).y, spot(v).x) % (2 * math.pi))
    top = rows[0]
    for c in range(4):
        a, b, d = top[3 * c], top[3 * c + 1], top[3 * c + 2]
        body_face(corners[c], a, b)
        body_face(corners[c], b, d)
        body_face(corners[c], d, top[(3 * c + 3) % around], corners[(c + 1) % 4])
    for upper, lower in zip(rows, rows[1:]):
        for i in range(around):
            j = (i + 1) % around
            body_face(upper[i], lower[i], lower[j], upper[j])
    for i in range(around):
        body_face(rows[-1][i], tip, rows[-1][(i + 1) % around])
    return vertices, faces, uvs, False


def clasp(at):
    """A barrel with a bore along X. Both cord ends go into it."""
    around = 12
    profile = [(-7, 2.0), (-7, 2.7), (-6, 3.3), (-2, 3.3), (-1.4, 2.8), (1.4, 2.8), (2, 3.3), (6, 3.3), (7, 2.7), (7, 2.0)]
    vertices, faces, uvs = [], [], []
    k = len(profile)
    for i in range(around):
        a = math.radians(15 + 360 * i / around)
        vertices += [at + Vector((x, r * math.cos(a), r * math.sin(a))) * MM for x, r in profile]
    for i in range(around):
        for j in range(k):
            n, m = (i + 1) % around, (j + 1) % k
            u, w, v, x = .02 + .4 * i / around, .02 + .4 * (i + 1) / around, .22 + .2 * j / k, .22 + .2 * (j + 1) / k
            faces.append((i * k + j, n * k + j, n * k + m, i * k + m))
            uvs.append(((u, v), (w, v), (w, x), (u, x)))
    return vertices, faces, uvs, False


# --- Blender objects ----------------------------------------------------------------------

def clear():
    bpy.data.batch_remove([*bpy.data.objects, *bpy.data.meshes, *bpy.data.armatures, *bpy.data.materials,
                           *bpy.data.cameras, *bpy.data.lights])


def material():
    result = bpy.data.materials.get("Necklace")
    if not result:
        result = bpy.data.materials.new("Necklace")
        result.diffuse_color = (.75, .55, .22, 1)
        if not result.node_tree:
            result.use_nodes = True
        shader = next(n for n in result.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
        shader.inputs["Base Color"].default_value = result.diffuse_color
        shader.inputs["Roughness"].default_value = .4
    return result


def add_object(name, *shapes, origin=Vector()):
    vertices, faces, uvs, smooth = [], [], [], []
    for points, polygons, corners, soft in shapes:
        first = len(vertices)
        vertices += [p - origin for p in points]
        faces += [tuple(first + i for i in f) for f in polygons]
        uvs += corners
        smooth += [soft] * len(polygons)
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(vertices, [], faces)
    layer = mesh.uv_layers.new(name="UVMap")
    layer.data.foreach_set("uv", [c for corners in uvs for uv in corners for c in uv])
    mesh.polygons.foreach_set("use_smooth", smooth)
    mesh.materials.append(material())
    mesh.update()
    if mesh.validate(verbose=True):
        raise RuntimeError(name + " has invalid geometry")
    result = bpy.data.objects.new(name, mesh)
    result.location = origin
    bpy.context.scene.collection.objects.link(result)
    return result


def add_armature(name, bones):
    """bones: name, parent, head, tail"""
    result = bpy.data.objects.new(name, bpy.data.armatures.new(name))
    bpy.context.scene.collection.objects.link(result)
    bpy.context.view_layer.objects.active = result
    bpy.ops.object.mode_set(mode='EDIT')
    for bone, parent, head, tail in bones:
        edit = result.data.edit_bones.new(bone)
        edit.head, edit.tail = head, tail
        if parent:
            edit.parent = result.data.edit_bones[parent]
    bpy.ops.object.mode_set(mode='OBJECT')
    return result


def skin(obj, armature, weights):
    """weights: one {bone: weight} for each vertex"""
    for bone in armature.data.bones:
        obj.vertex_groups.new(name=bone.name)
    for i, entry in enumerate(weights):
        kept = {bone: w for bone, w in entry.items() if w >= .01}
        total = sum(kept.values())
        for bone, w in kept.items():
            obj.vertex_groups[bone].add([i], w / total, 'REPLACE')
    obj.parent = armature
    obj.modifiers.new("Armature", 'ARMATURE').object = armature


def blend_along(nodes, count):
    """Cord weights for each ring. nodes: (ring where the bone has full weight, bone)"""
    nodes = sorted(nodes)
    result = []
    for ring in range(count):
        for i, (start, bone) in enumerate(nodes):
            end, other = nodes[(i + 1) % len(nodes)]
            if i == len(nodes) - 1:
                end += count
            at = ring if ring >= start else ring + count
            if start <= at < end:
                t = (at - start) / (end - start)
                t = t * t * (3 - 2 * t)
                result.append({bone: 1 - t, other: t} if t else {bone: 1.0})
                break
    return result


# --- The models ---------------------------------------------------------------------------

def loop_centers():
    return spaced(closed_curve(NECKLACE), RINGS)


def good_rig(centers, pendant_offset=Vector()):
    """Two chains from the back of the neck, a front bone and the pendant bone. Returns bones and cord weights."""
    front, back = centers[0], centers[RINGS // 2]
    joints = [28, 22, 16, 10, 4]
    bones = [("NeckRoot", None, back, back + Vector((0, 0, .03)))]
    nodes = [(0, "CordFront"), (RINGS // 2, "NeckRoot")]
    for side, ring in (("L", lambda i: i), ("R", lambda i: RINGS - i)):
        parent = "NeckRoot"
        for i in range(4):
            name = f"Cord{i + 1}.{side}"
            bones.append((name, parent, centers[ring(joints[i])], centers[ring(joints[i + 1])]))
            nodes.append((ring((joints[i] + joints[i + 1]) // 2), name))
            parent = name
    bones.append(("CordFront", "NeckRoot", front + Vector((0, 0, .012)), front))
    at = front + pendant_offset
    bones.append(("PendantBone", "CordFront", at, at - Vector((0, 0, .02))))
    rings = blend_along(nodes, RINGS)
    return bones, [dict(rings[i // SIDES]) for i in range(RINGS * SIDES)]


def plain_split():
    c = loop_centers()
    add_object("Cord", tube(c, SIDES, True))
    add_object("Pendant", pendant(c[0]))    # origin stays at the scene origin: the flaw of this model


def plain_merged():
    c = loop_centers()
    add_object("Necklace", tube(c, SIDES, True), pendant(c[0]))


def one_bone():
    c = loop_centers()
    obj = add_object("Necklace", tube(c, SIDES, True), pendant(c[0]))
    back = c[RINGS // 2]
    armature = add_armature("Armature", [("Bone", None, back, back + Vector((0, 0, .05)))])
    skin(obj, armature, [{"Bone": 1.0}] * len(obj.data.vertices))


def good_rig_model():
    c = loop_centers()
    ornament = pendant(c[0])
    obj = add_object("Necklace", tube(c, SIDES, True), ornament)
    bones, weights = good_rig(c)
    skin(obj, add_armature("Armature", bones), weights + [{"PendantBone": 1.0}] * len(ornament[0]))


def bad_weights():
    c = loop_centers()
    ornament = pendant(c[0])
    obj = add_object("Necklace", tube(c, SIDES, True), ornament)
    bones, weights = good_rig(c, Vector((.009, 0, -.012)))      # 15 mm away from the cord
    # Six vertices on the wearer's left follow a bone on the right.
    for ring in (13, 14):
        for j in range(3):
            i = ring * SIDES + j
            weights[i] = {b: w * .3 for b, w in weights[i].items()} | {"Cord3.R": .7}
    # The pendant is shared with a cord bone, more at the top than at the tip.
    heights = [p.z for p in ornament[0]]
    low, high = min(heights), max(heights)
    for z in heights:
        share = .15 + .5 * (z - low) / (high - low)
        weights.append({"PendantBone": 1 - share, "Cord4.L": share})
    skin(obj, add_armature("Armature", bones), weights)


def pendant_bone_only():
    c = loop_centers()
    add_object("Cord", tube(c, SIDES, True))
    obj = add_object("Pendant", pendant(c[0]))
    armature = add_armature("PendantArmature", [("PendantBone", None, c[0], c[0] - Vector((0, 0, .02)))])
    skin(obj, armature, [{"PendantBone": 1.0}] * len(obj.data.vertices))


def plain_cord():
    add_object("Choker", tube(spaced(closed_curve(CHOKER), 48), 6, True))


def open_cord():
    curve = closed_curve(NECKLACE)
    half = len(curve) // 2
    c = spaced(curve[half:] + curve[:half], 61, gap=5 * MM)     # starts and ends at the back, ring 30 is the front
    add_object("Cord", tube(c, SIDES, False))
    add_object("Clasp", clasp(curve[half]), origin=curve[half])
    add_object("Pendant", pendant(c[30]), origin=c[30])


# Charms, beads and a tassel

def hung(shape, ring, c, scale=.45):
    """The same drop, smaller, turned so that the cord runs through its loop."""
    points, faces, uvs, smooth = shape(Vector())
    t = (c[(ring + 1) % RINGS] - c[ring - 1]).normalized()
    turn = Matrix.Rotation(math.atan2(t.y, t.x), 3, 'Z')
    return [c[ring] + turn @ (p * scale) for p in points], faces, uvs, smooth

def tassel():
    """A cap with 24 threads, each its own island."""
    c = loop_centers()
    add_object("Cord", tube(c, SIDES, True))
    drop = pendant(Vector())
    parts = [([c[0] + p * .35 for p in drop[0]], *drop[1:])]
    top = c[0] + Vector((0, 0, -14)) * MM
    for i in range(24):
        a = 2 * math.pi * i / 24
        r = 2.6 if i % 2 else 1.4
        path = [top + Vector((math.cos(a) * r, math.sin(a) * r, -k * 5.5)) * MM for k in range(9)]
        v, f, u, s = tube(path, SIDES, False)
        mid = [path[k // SIDES] for k in range(len(v))]
        parts.append(([m + (p - m) * .3 for p, m in zip(v, mid)], f, u, s))
    add_object("Tassel", *parts, origin=c[0])

def bead(c, ring, radius, half):
    """A bead with a bore. The cord runs through it and it sits still on the cord."""
    around, profile = 10, []
    for i in range(7):
        a = math.pi * (i / 6 * .7 + .15)
        profile.append((-half * math.cos(a) / math.cos(.15 * math.pi), radius * math.sin(a)))
    profile += [(half, 1.5), (-half, 1.5)]
    t = (c[(ring + 1) % RINGS] - c[ring - 1]).normalized()
    u = t.cross(Vector((0, 0, 1))).normalized()
    v = t.cross(u)
    k, points, faces, uvs = len(profile), [], [], []
    for i in range(around):
        a = 2 * math.pi * i / around
        points += [c[ring] + (t * x + (u * math.cos(a) + v * math.sin(a)) * r) * MM for x, r in profile]
    for i in range(around):
        for j in range(k):
            n, m = (i + 1) % around, (j + 1) % k
            faces.append((i * k + j, n * k + j, n * k + m, i * k + m))
            uvs.append(((.6, .3), (.65, .3), (.65, .35), (.6, .35)))
    return points, faces, uvs, True

# ring: size. The two on the wearer's right hang close together, and the last one is almost on the shoulder.
MIXED = {"Star": (5, .5), "Moon": (59, .42), "Shell": (57, .34), "Bell": (12, .4)}
BEADS = [3, 8, 61, 55, 53]

def charms_mixed():
    c = loop_centers()
    add_object("Cord", tube(c, SIDES, True))
    add_object("Pendant", pendant(c[0]), origin=c[0])
    for name, (ring, size) in MIXED.items():
        add_object(name, hung(pendant, ring, c, size), origin=c[ring])
    add_object("Beads", *[bead(c, ring, 3.2, 2.6) for ring in BEADS])

def charms_own_mesh():
    """A plain cord, and one mesh with the pendant and four charms that each hang from their own bone."""
    c = loop_centers()
    add_object("Cord", tube(c, SIDES, True))
    shapes, bones, weights = [pendant(c[0])], [("Root", None, c[32], c[32] + Vector((0, 0, .02)))], []
    bones.append(("PendantBone", "Root", c[0], c[0] - Vector((0, 0, .02))))
    weights += [{"PendantBone": 1}] * len(shapes[0][0])
    for name, (ring, size) in MIXED.items():
        shapes.append(hung(pendant, ring, c, size))
        bones.append((name + "Bone", "Root", c[ring], c[ring] - Vector((0, 0, .02))))
        weights += [{name + "Bone": 1}] * len(shapes[-1][0])
    skin(add_object("Ornaments", *shapes), add_armature("Armature", bones), weights)


MODELS = {"PlainSplit": plain_split, "PlainMerged": plain_merged, "OneBone": one_bone, "GoodRig": good_rig_model,
          "BadWeights": bad_weights, "PendantBoneOnly": pendant_bone_only, "PlainCord": plain_cord,
          "OpenCord": open_cord,
          "CharmsMixed": charms_mixed, "CharmsOwnMesh": charms_own_mesh, "Tassel": tassel}


# --- Export -------------------------------------------------------------------------------

EXPORT = dict(
    use_selection=False, object_types={'ARMATURE', 'MESH'},
    global_scale=1.0, apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL',
    axis_forward='-Z', axis_up='Y', use_space_transform=True, bake_space_transform=False,
    use_mesh_modifiers=True, mesh_smooth_type='OFF', use_tspace=False, use_custom_props=False,
    add_leaf_bones=False, primary_bone_axis='Y', secondary_bone_axis='X',
    use_armature_deform_only=False, armature_nodetype='NULL', bake_anim=False,
    path_mode='AUTO', embed_textures=False, batch_mode='OFF')

write_header = export_fbx_bin.fbx_header_elements


def steady_exporter():
    """Fixed date and object numbers in the file, so that two runs give the same bytes. Only for this session."""
    export_fbx_bin.fbx_header_elements = lambda root, data, time=None: \
        write_header(root, data, datetime.datetime(2026, 1, 1))
    fbx_utils.hash = lambda key: int.from_bytes(hashlib.sha256(repr(key).encode()).digest()[:8], "big") >> 1
    fbx_utils._keys_to_uuids.clear()
    fbx_utils._uuids_to_keys.clear()


def main():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    folder = args[0] if args else os.path.join(os.path.dirname(os.path.abspath(__file__)), "out")
    os.makedirs(folder, exist_ok=True)
    for name in args[1:] or MODELS:
        clear()
        MODELS[name]()
        bpy.context.view_layer.update()
        steady_exporter()
        # The file never names its source, because no .blend is ever saved.
        assert not bpy.data.filepath
        bpy.ops.export_scene.fbx(filepath=os.path.join(folder, name + ".fbx"), **EXPORT)


try:
    main()
except BaseException:
    import traceback
    traceback.print_exc()
    sys.exit(1)
