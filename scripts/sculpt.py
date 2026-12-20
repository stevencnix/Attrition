"""Tools for sculpting what a boss has become, fitted to one of the game's zombies. Used by gen_warden.py and
gen_bosses.py, inside Blender: begin(body) first, then pieces, then end().

The zombie isn't ours, so it isn't in the repo. Any exporter that flips X (UnityPy does) gives the right .obj.
The .obj written is in the zombie mesh's own space, one object per piece, named <piece>@<bone>, all on one baked
texture set: colour, normal, rmo (roughness, metal, occlusion) and glow. Source/BossLook.cs reads them.
"""
import math
import os
import random

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector, noise
from mathutils.bvhtree import BVHTree

BONES, pieces = [], []
tree = scene = body = None
lying = False
SKIN = (.12, .066, .050)  # the zombie's own, in daylight: what grows on it should match


def begin(body_path, seed, lies=False, skin_colour=None):
    """Loads the body and stands it up: facing -Y, Z up, its left at +X. lies: its mesh is kept lying down."""
    global tree, scene, lying, body, SKIN
    SKIN = skin_colour or SKIN
    lying = lies
    random.seed(seed)
    BONES.clear(); pieces.clear(); outs.clear()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    bpy.ops.wm.obj_import(filepath=body_path)
    body = bpy.context.selected_objects[0]
    body.data.transform(Matrix.Rotation(-math.pi / 2 if lies else 0, 4, "X") @ body.matrix_world)
    body.matrix_world = Matrix()
    tree = BVHTree.FromPolygons([v.co.copy() for v in body.data.vertices], [tuple(p.vertices) for p in body.data.polygons])
    body.hide_render = True
    return tree


def rnd(p, f=1.0, seed=0.0):
    return noise.noise(Vector(p) * f + Vector((seed, seed * 1.7, -seed)))


def make(verts, faces):
    me = bpy.data.meshes.new("m")
    me.from_pydata([tuple(v) for v in verts], [], faces)
    o = bpy.data.objects.new("m", me)
    scene.collection.objects.link(o)
    return o


def cook(o, *mods):
    for kind, args in mods:
        m = o.modifiers.new(kind, kind)
        for k, v in args.items():
            setattr(m, k, v)
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg))
    o.modifiers.clear()
    o.data = me
    return o


def keep(o, name, bone, mat, tris=None):
    """Finish a piece: to its budget, its material and its bone."""
    if tris:
        n = sum(len(p.vertices) - 2 for p in o.data.polygons)
        if n > tris:
            cook(o, ("DECIMATE", dict(ratio=tris / n)))
    o.data.materials.clear()
    o.data.materials.append(material(mat))
    for p in o.data.polygons:
        p.use_smooth = True
    key = f"{name}@{bone}"
    if key not in BONES:
        BONES.append(key)
    a = o.data.attributes.new("piece", "INT", "FACE")
    a.data.foreach_set("value", [BONES.index(key)] * len(o.data.polygons))
    pieces.append(o)
    return o


def material(name): return bpy.data.materials.get(name) or bpy.data.materials.new(name)


def one_sheet(bm):
    """Only the biggest piece: no loose flakes."""
    seen, best = set(), []
    for s in bm.faces:
        if s in seen: continue
        isle, todo = [], [s]; seen.add(s)
        while todo:
            x = todo.pop(); isle.append(x)
            for e in x.edges:
                for y in e.link_faces:
                    if y not in seen: seen.add(y); todo.append(y)
        if len(isle) > len(best): best = isle
    best = set(best)
    bmesh.ops.delete(bm, geom=[x for x in bm.faces if x not in best], context="FACES")


# ---- Plates: thick, bent, and torn ----

def plate(name, bone, a, b, front, half, off=.02, thick=.014, rows=60, cols=84, reach=.3, limit=.26, rag=.03,
          cut=None, dents=7, tris=1500, seed=1.0, flare=0.0, radius=None, bulge=0.0):
    a, b, front = Vector(a), Vector(b), Vector(front)
    axis = (b - a).normalized()
    front = (front - axis * front.dot(axis)).normalized()
    side = axis.cross(front)
    rad = np.zeros((rows, cols))
    for r in range(rows):
        o = a.lerp(b, r / (rows - 1))
        for c in range(cols):
            th = math.radians(half) * (2 * c / (cols - 1) - 1)
            d = front * math.cos(th) + side * math.sin(th)
            hit = None if radius else tree.ray_cast(o + d * reach, -d, reach)[0]
            rad[r, c] = radius or ((hit - o).length if hit else .05)
    rad = np.minimum(rad, limit)
    if not radius:  # bridge the hollows, then smooth
        p = np.pad(rad, 3, mode="edge")
        rad = np.max([p[i:i + rows, j:j + cols] for i in range(7) for j in range(7)], axis=0)
        for _ in range(60):
            p = np.pad(rad, 1, mode="edge")
            rad = (p[:-2, 1:-1] + p[2:, 1:-1] + p[1:-1, :-2] + p[1:-1, 2:]) / 4
    hits = [(random.random(), random.random(), random.uniform(.06, .16), random.uniform(.006, .018)) for _ in range(dents)]
    v, ok = [], []
    wide = rad.mean() * math.radians(half) * 2
    tall = (b - a).length
    for r in range(rows):
        t = r / (rows - 1)
        o = a.lerp(b, t)
        for c in range(cols):
            u = c / (cols - 1)
            th = math.radians(half) * (2 * u - 1)
            d = front * math.cos(th) + side * math.sin(th)
            m = rad[r, c] + off + flare * t + bulge * math.sin(math.pi * t)
            for x, y, w, h in hits:
                q = ((u - x) * wide) ** 2 + ((t - y) * tall) ** 2
                m -= h * math.exp(-q / (w * .35) ** 2)
            p = o + d * m
            edge = min(u, 1 - u) * wide, min(t, 1 - t) * tall
            curl = max(0, 1 - min(edge) / .03)
            p += d * curl * .012 * rnd(p, 14, seed + 3)
            v.append(p)
            ok.append(min(edge) > rag * max(0, .35 + 1.5 * rnd(p, 11, seed) + .6 * rnd(p, 37, seed)) and not (cut and cut(p)))
    f = [(i, i + 1, i + cols + 1, i + cols) for r in range(rows - 1) for c in range(cols - 1)
         for i in [r * cols + c] if ok[i] and ok[i + 1] and ok[i + cols] and ok[i + cols + 1]]
    o = make(v, f)
    bm = bmesh.new(); bm.from_mesh(o.data)
    bmesh.ops.delete(bm, geom=[x for x in bm.verts if not x.link_faces], context="VERTS")
    one_sheet(bm)
    c0 = sum((x.co for x in bm.verts), Vector()) / max(1, len(bm.verts))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    n0 = sum((x.normal for x in bm.faces), Vector())
    if n0.dot(c0 - (a + b) / 2) < 0:
        bmesh.ops.reverse_faces(bm, faces=bm.faces)
    bm.to_mesh(o.data); bm.free()
    cook(o, ("SMOOTH", dict(factor=.5, iterations=5)), ("SOLIDIFY", dict(thickness=thick, offset=1, use_even_offset=False)),
         ("BEVEL", dict(width=thick * .22, segments=1, limit_method="ANGLE")))
    return keep(o, name, bone, "paint", tris)


# ---- Flesh ----

def blob(name, bone, balls, tris, rough=.022, seed=0.0, voxel=.011, mat="flesh"):
    bm = bmesh.new()
    for x, y, z, r in balls:
        bmesh.ops.create_icosphere(bm, subdivisions=3, radius=r, matrix=Matrix.Translation((x, y, z)))
    me = bpy.data.meshes.new("b"); bm.to_mesh(me); bm.free()
    o = bpy.data.objects.new("b", me); scene.collection.objects.link(o)
    cook(o, ("REMESH", dict(mode="VOXEL", voxel_size=voxel)), ("SMOOTH", dict(factor=.5, iterations=9)))
    for p, n in [(p, p.normal.copy()) for p in o.data.vertices]:
        c = p.co
        # lumps, then strands pulled along the surface
        h = rnd(c, 9, seed) * rough + rnd((c.x * 38, c.y * 38, c.z * 9), 1, seed) * rough * .45 + abs(rnd(c, 26, seed)) * -rough * .5
        p.co = c + n * h
    return keep(o, name, bone, mat, tris)


def skin(o):
    return BVHTree.FromPolygons([v.co.copy() for v in o.data.vertices], [tuple(p.vertices) for p in o.data.polygons])


def horn(name, bone, at, way, length, width, bend=(0, 0, 0), seg=9, rings=11, mat="bone", flat=1.0, seed=0.0, blunt=0.0):
    """Bone: knuckled, splintered, curving. flat < 1 makes a blade."""
    at, d, bend = Vector(at), Vector(way).normalized(), Vector(bend)
    p, v, x = at - d * width, [], None
    for i in range(rings):
        k = i / (rings - 1)
        x = d.orthogonal().normalized() if x is None else (x - d * x.dot(d)).normalized()
        y = d.cross(x)
        w = width * ((1 - k) ** .75 * (1 - blunt) + blunt) * (1 + .16 * math.sin(k * 19 + seed)) + .0012
        for j in range(seg):
            a = 2 * math.pi * j / seg
            q = p + x * math.cos(a) * w + y * math.sin(a) * w * flat
            v.append(q + (q - p) * rnd(q, 45, seed) * .7)
        p = p + d * ((length + width) / (rings - 1))
        d = (d + bend / rings).normalized()
    f = [(i * seg + j, i * seg + (j + 1) % seg, (i + 1) * seg + (j + 1) % seg, (i + 1) * seg + j) for i in range(rings - 1) for j in range(seg)]
    f += [tuple(range(seg - 1, -1, -1)), tuple(range((rings - 1) * seg, rings * seg))]
    return keep(make(v, f), name, bone, mat)


def rag(name, bone, at, along, length, width, push, seed, mat="cloth", tris=420, top=0.0):
    """A torn strip of cloth, hanging."""
    at, along, push = Vector(at), Vector(along).normalized(), Vector(push).normalized()
    R, C, v, ok = 46, 20, [], []
    for r in range(R):
        t = r / (R - 1)
        for c in range(C):
            u = c / (C - 1) - .5
            q = at + along * u * width * (1 - .35 * t) + Vector((0, 0, -length * t))
            q += push * (.02 + .05 * t * t + .018 * math.sin(t * 7 + seed + u * 4) + .016 * math.cos(u * 8 + seed))
            q += along * .03 * math.sin(t * 4 + seed)
            v.append(q)
            ok.append((not top or t > top * (.55 + 1.6 * rnd((u * 5, seed, 3), 1.2, seed) + 1.2 * abs(u))) and t < .50 + .62 * (.5 + rnd((u * 7, seed, 0), 1.3, seed)) and abs(u) < .5 - .10 * t + .12 * rnd((0, t * 5, seed), 1, seed) and not (t > .3 and rnd((u * 4, t * 3.2, seed), 1.6) > .33))
    f = [(i, i + 1, i + C + 1, i + C) for r in range(R - 1) for c in range(C - 1) for i in [r * C + c] if ok[i] and ok[i + 1] and ok[i + C] and ok[i + C + 1]]
    o = make(v, f)
    bm = bmesh.new(); bm.from_mesh(o.data)
    bmesh.ops.delete(bm, geom=[x for x in bm.verts if not x.link_faces], context="VERTS")
    one_sheet(bm)
    bm.to_mesh(o.data); bm.free()
    return keep(cook(o, ("SMOOTH", dict(factor=.5, iterations=6)), ("SOLIDIFY", dict(thickness=.005, offset=0))), name, bone, mat, tris)


# ---- Other makings ----

def sweep(name, bone, pts, ra, rb, mat, seg=8, rings=None, rough=0.0, seed=0.0, tris=None):
    """A cord through the points, ra thick at the start and rb at the end."""
    P = [Vector(p) for p in pts]
    P = [P[0] * 2 - P[1]] + P + [P[-1] * 2 - P[-2]]
    n = rings or (len(pts) - 1) * 7 + 1
    line = []
    for i in range(n):
        t = i / (n - 1) * (len(pts) - 1)
        k = min(int(t), len(pts) - 2); t -= k
        a, b, c, d = P[k:k + 4]
        line.append(.5 * (b * 2 + (c - a) * t + (a * 2 - b * 5 + c * 4 - d) * t * t + (b * 3 - a - c * 3 + d) * t ** 3))
    v, x = [], None
    for i, p in enumerate(line):
        d = (line[min(i + 1, n - 1)] - line[max(i - 1, 0)]).normalized()
        x = d.orthogonal().normalized() if x is None else (x - d * x.dot(d)).normalized()
        y, w = d.cross(x), ra + (rb - ra) * i / (n - 1)
        for j in range(seg):
            o = (x * math.cos(2 * math.pi * j / seg) + y * math.sin(2 * math.pi * j / seg)) * w
            v.append(p + o * (1 + rough * rnd(p + o, 40, seed) * 2))
    f = [(i * seg + j, i * seg + (j + 1) % seg, (i + 1) * seg + (j + 1) % seg, (i + 1) * seg + j) for i in range(n - 1) for j in range(seg)]
    f += [tuple(range(seg - 1, -1, -1)), tuple(range((n - 1) * seg, n * seg))]
    return keep(make(v, f), name, bone, mat, tris)


def lathe(name, bone, at, way, profile, mat, seg=16):
    """Turned: profile is (along, radius) from at along way."""
    at, d = Vector(at), Vector(way).normalized()
    x = d.orthogonal().normalized(); y = d.cross(x)
    v = [at + d * h + (x * math.cos(2 * math.pi * j / seg) + y * math.sin(2 * math.pi * j / seg)) * max(r, .0005) for h, r in profile for j in range(seg)]
    n = len(profile)
    f = [(i * seg + j, i * seg + (j + 1) % seg, (i + 1) * seg + (j + 1) % seg, (i + 1) * seg + j) for i in range(n - 1) for j in range(seg)]
    f += [tuple(range(seg - 1, -1, -1)), tuple(range((n - 1) * seg, n * seg))]
    return keep(make(v, f), name, bone, mat)


def chain(name, bone, at, way, links, size, mat="iron"):
    at, d = Vector(at), Vector(way).normalized()
    for i in range(links):
        x = d.orthogonal().normalized(); y = d.cross(x)
        if i % 2: x, y = y, -x
        c = at + d * size * 1.45 * i
        loop = [c + d * math.cos(t) * size + x * math.sin(t) * size * .62 for t in (2 * math.pi * k / 10 for k in range(10))]
        v, f = [], []
        for k, p in enumerate(loop):
            o = (p - c).normalized()
            for j in range(5): v.append(p + (o * math.cos(2 * math.pi * j / 5) + y * math.sin(2 * math.pi * j / 5)) * size * .2)
            f += [(k * 5 + j, k * 5 + (j + 1) % 5, (k + 1) % 10 * 5 + (j + 1) % 5, (k + 1) % 10 * 5 + j) for j in range(5)]
        o = make(v, f); fix(o); keep(o, name, bone, mat)
        d = (d + Vector((random.uniform(-.1, .1), random.uniform(-.1, .1), -.25))).normalized()
    return at


def fix(o):
    bm = bmesh.new(); bm.from_mesh(o.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(o.data); bm.free()


def stone(name, bone, at, size, tris=260, seed=0.0, mat="rock", cell=None):
    """A broken block: size is its three half-widths."""
    r = random.Random(seed * 977 + 3)
    bm = bmesh.new()
    for _ in range(15):
        d = Vector((r.gauss(0, 1), r.gauss(0, 1), r.gauss(0, 1))).normalized() * r.uniform(.82, 1.1)
        bm.verts.new(Vector(at) + Vector((d.x * size[0], d.y * size[1], d.z * size[2])))
    h = bmesh.ops.convex_hull(bm, input=bm.verts)
    bmesh.ops.delete(bm, geom=list({x for x in h["geom_interior"] + h["geom_unused"] if isinstance(x, bmesh.types.BMVert)}), context="VERTS")
    me = bpy.data.meshes.new("s"); bm.to_mesh(me); bm.free()
    o = bpy.data.objects.new("s", me); scene.collection.objects.link(o)
    w = min(size)
    cook(o, ("REMESH", dict(mode="VOXEL", voxel_size=cell or w / 8)), ("SMOOTH", dict(factor=.5, iterations=1)))
    for v, n in [(v, v.normal.copy()) for v in o.data.vertices]:
        v.co += n * w * (.16 * rnd(v.co, .9 / w, seed) - .28 * max(0, rnd(v.co, 2.2 / w, seed + 2)))
    return keep(o, name, bone, mat, tris)


def crystal(name, bone, at, way, length, width, mat="crystal", seed=0):
    r = random.Random(seed)
    at, d = Vector(at), Vector(way).normalized()
    x = d.orthogonal().normalized(); y = d.cross(x)
    v = []
    for h, k in ((-.15, .75), (r.uniform(.6, .75), 1.0)):
        for j in range(6):
            a = 2 * math.pi * j / 6 + seed
            v.append(at + d * length * (h + (.06 * math.cos(a * 2 + seed) if h > 0 else 0)) + (x * math.cos(a) * r.uniform(.8, 1.15) + y * math.sin(a) * r.uniform(.75, 1.1)) * width * k)
    v.append(at + d * length + x * width * r.uniform(-.4, .4))
    f = [(j, (j + 1) % 6, 6 + (j + 1) % 6, 6 + j) for j in range(6)] + [(6 + j, 6 + (j + 1) % 6, 12) for j in range(6)] + [(5, 4, 3, 2, 1, 0)]
    o = make(v, f)
    for p in o.data.polygons: p.use_smooth = False
    cook(o, ("BEVEL", dict(width=width * .07, segments=1, limit_method="NONE")))
    return keep(o, name, bone, mat)


def arc(name, bone, a, b, r=.003, steps=9, wild=.16, seed=0, mat="light"):
    """A spark's jagged path."""
    rr = random.Random(seed)
    a, b = Vector(a), Vector(b)
    pts = [a.lerp(b, i / steps) + (Vector((rr.uniform(-1, 1), rr.uniform(-1, 1), rr.uniform(-1, 1))) * (b - a).length * wild * math.sin(math.pi * i / steps)) for i in range(steps + 1)]
    v, f = [], []
    for i, p in enumerate(pts):
        d = (pts[min(i + 1, steps)] - pts[max(i - 1, 0)]).normalized()
        x = d.orthogonal().normalized(); y = d.cross(x)
        v += [p + (x * math.cos(t) + y * math.sin(t)) * r for t in (0, 2.094, 4.189)]
    f = [(i * 3 + j, i * 3 + (j + 1) % 3, i * 3 + 3 + (j + 1) % 3, i * 3 + 3 + j) for i in range(steps) for j in range(3)] + [(2, 1, 0), (steps * 3, steps * 3 + 1, steps * 3 + 2)]
    return keep(make(v, f), name, bone, mat)


def stick_on(at, way, reach=.4):
    """Where a line from outside meets the body: the point and its normal."""
    d = Vector(way).normalized()
    hit, n, *_ = tree.ray_cast(Vector(at) + d * reach, -d, reach * 2)
    return (hit, n) if hit else (Vector(at), d)


# ---- Distance fields, and the skull they were made for ----

def field(name, bone, f, lo, hi, tris, mat, cell=.0016, rough=0.0, seed=0.0):
    """The surface where f(x, y, z) is 0."""
    import openvdb
    n = [int((h - l) / cell) + 1 for l, h in zip(lo, hi)]
    X, Y, Z = np.meshgrid(*(np.linspace(l, l + cell * (k - 1), k) for l, k in zip(lo, n)), indexing="ij")
    g = openvdb.FloatGrid(1.0)
    g.copyFromArray(f(X, Y, Z).astype(np.float32))
    pts, quads = g.convertToQuads(0.0)
    o = make(np.asarray(pts) * cell + np.array(lo), [tuple(int(i) for i in q) for q in quads])
    bm = bmesh.new(); bm.from_mesh(o.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(o.data); bm.free()
    cook(o, ("SMOOTH", dict(factor=.5, iterations=2)))
    for v, k in [(v, v.normal.copy()) for v in o.data.vertices]:
        v.co += k * rough * (rnd(v.co, 55, seed) + .6 * rnd(v.co, 130, seed) - 1.1 * max(0, rnd(v.co, 24, seed + 4)))
    return keep(o, name, bone, mat, tris)


def ball(X, Y, Z, c, r):
    k = np.sqrt(((X - c[0]) / r[0]) ** 2 + ((Y - c[1]) / r[1]) ** 2 + ((Z - c[2]) / r[2]) ** 2)
    return (k - 1) * min(r)


def rod(X, Y, Z, a, b, ra, rb):
    a, b = np.array(a), np.array(b)
    d = b - a
    t = np.clip(((X - a[0]) * d[0] + (Y - a[1]) * d[1] + (Z - a[2]) * d[2]) / d.dot(d), 0, 1)
    return np.sqrt((X - a[0] - t * d[0]) ** 2 + (Y - a[1] - t * d[1]) ** 2 + (Z - a[2] - t * d[2]) ** 2) - (ra + (rb - ra) * t)


def join(a, b, k=.012):  # with a soft seam
    h = np.clip(.5 + .5 * (b - a) / k, 0, 1)
    return b + (a - b) * h - k * h * (1 - h)


def carve(a, b, k=.006): return -join(-a, b, k)


def skull(X, Y, Z):
    A = np.abs(X)
    f = ball(X, Y, Z, (0, .020, 1.745), (.080, .098, .070))
    f = join(f, rod(A, Y, Z, (.006, -.083, 1.738), (.066, -.052, 1.760), .0125, .0135), .012)   # brows, drawn down to the middle
    f = join(f, rod(A, Y, Z, (.034, -.080, 1.698), (.080, -.012, 1.712), .0115, .0095), .012)   # cheekbones
    f = join(f, ball(X, Y, Z, (0, -.048, 1.690), (.038, .050, .032)), .014)                     # the upper jaw
    f = join(f, rod(X, Y, Z, (0, -.090, 1.728), (0, -.099, 1.712), .007, .006), .010)           # what's left of the nose
    f = carve(f, ball(A, Y, Z, (.0375, -.080, 1.7215), (.0215, .042, .0150)))                   # sockets, deep enough for his eyes
    f = carve(f, ball(A, Y, Z, (.0065, -.104, 1.700), (.0065, .024, .0125)), .003)              # nostrils
    f = carve(f, ball(A, Y, Z, (.062, -.045, 1.675), (.020, .030, .022)), .010)                 # hollow under the cheek
    f = np.maximum(f, 1.668 - Z)                                                                # ends at the teeth
    return np.maximum(f, Y - .035)                                                              # the helmet has the rest


def mandible(X, Y, Z):
    A = np.abs(X)
    f = rod(A, Y, Z, (.072, .012, 1.690), (.066, -.002, 1.622), .011, .0125)
    f = join(f, rod(A, Y, Z, (.066, -.002, 1.622), (.034, -.078, 1.588), .0125, .0120), .010)
    f = join(f, rod(X, Y, Z, (-.034, -.078, 1.588), (.034, -.078, 1.588), .0120, .0120), .016)
    f = join(f, ball(X, Y, Z, (0, -.088, 1.580), (.022, .014, .014)), .010)
    return f


# ---- Texture ----

class Net:
    """A short way to write shader nodes."""
    def __init__(self, m):
        m.use_nodes = True
        self.t = m.node_tree; self.t.nodes.clear()
        self.pos = self.n("ShaderNodeNewGeometry")
    def n(self, kind, inp=None, **kw):
        x = self.t.nodes.new(kind)
        for k, v in kw.items(): setattr(x, k, v)
        for k, v in (inp or {}).items():
            if isinstance(v, bpy.types.NodeSocket): self.t.links.new(v, x.inputs[k])
            else: x.inputs[k].default_value = v
        return x
    def noise(self, scale, detail=6, rough=.6, stretch=None):
        p = self.pos.outputs["Position"]
        if stretch: p = self.n("ShaderNodeVectorMath", {0: p, 1: stretch}, operation="MULTIPLY").outputs[0]
        return self.n("ShaderNodeTexNoise", {"Vector": p, "Scale": scale, "Detail": detail, "Roughness": rough}).outputs[0]
    def crack(self, scale, warp=.35):
        w = self.n("ShaderNodeTexNoise", {"Vector": self.pos.outputs["Position"], "Scale": scale * .8, "Detail": 4})
        p = self.n("ShaderNodeVectorMath", {0: self.pos.outputs["Position"], 1: self.n("ShaderNodeVectorMath", {0: w.outputs[1], "Scale": warp / scale * 2}, operation="SCALE").outputs[0]}, operation="ADD").outputs[0]
        return self.n("ShaderNodeTexVoronoi", {"Vector": p, "Scale": scale}, feature="DISTANCE_TO_EDGE").outputs[0]
    def step(self, x, a, b): return self.n("ShaderNodeMapRange", {0: x, 1: a, 2: b, 3: 0.0, 4: 1.0}, interpolation_type="SMOOTHSTEP").outputs[0]
    def math(self, op, a, b=0.0): return self.n("ShaderNodeMath", {0: a, 1: b}, operation=op, use_clamp=True).outputs[0]
    def mix(self, k, a, b):
        x = self.n("ShaderNodeMix", data_type="RGBA")
        for i, v in ((0, k), (6, a), (7, b)):
            if isinstance(v, bpy.types.NodeSocket): self.t.links.new(v, x.inputs[i])
            else: x.inputs[i].default_value = (*v, 1) if isinstance(v, tuple) else v
        return x.outputs[2]
    def num(self, k, a, b):
        x = self.n("ShaderNodeMix", data_type="FLOAT")
        for i, v in ((0, k), (2, a), (3, b)):
            if isinstance(v, bpy.types.NodeSocket): self.t.links.new(v, x.inputs[i])
            else: x.inputs[i].default_value = v
        return x.outputs[0]


outs = {}
def finish(g, m, col, rough, metal, glow, height, bump=1.0, dist=.006, ao_dist=.06, grime=.6):
    ao = g.n("ShaderNodeAmbientOcclusion", {"Distance": ao_dist}, samples=16).outputs[1]
    # Dirt and old blood gather where things meet, and lie about everywhere else.
    low = g.math("SUBTRACT", 1.0, g.step(g.math("ADD", ao, g.math("MULTIPLY", g.math("SUBTRACT", g.noise(38, 7, .7), .5), .55)), .25, .80))
    col = g.mix(g.math("MULTIPLY", g.step(g.noise(6.5, 8, .72), .50, .70), grime * .55), col, g.mix(.5, g.mix(.75, col, (.030, .023, .016)), (.045, .034, .023)))
    col = g.mix(low, col, g.mix(.86, col, (.014, .005, .003)))
    b = g.n("ShaderNodeBump", {"Strength": bump, "Distance": dist * 1.8, "Height": height}).outputs[0]
    bsdf = g.n("ShaderNodeBsdfDiffuse", {"Normal": b})
    rmo = g.n("ShaderNodeCombineColor", {0: rough, 1: metal, 2: ao}).outputs[0]
    e = {k: g.n("ShaderNodeEmission", {0: v}).outputs[0] for k, v in (("col", col), ("rmo", rmo), ("glow", g.n("ShaderNodeCombineColor", {0: glow, 1: glow, 2: glow}).outputs[0]))}
    e["n"] = bsdf.outputs[0]
    outs[m.name] = (g, e, g.n("ShaderNodeOutputMaterial"), g.n("ShaderNodeTexImage"))


def tone(k, red=0.0):
    """The zombie's skin, lighter or darker, and redder."""
    return tuple(min(1, c * k * f) for c, f in zip(SKIN, (.96 + red * .5, 1.10 - red * .35, 1.04 - red * .35)))


def meat(g, fib):
    """Open flesh: dark, wet, stringy."""
    c = g.mix(g.step(fib, .36, .66), (.020, .0030, .0022), (.135, .020, .013))
    return g.mix(g.step(g.noise(48, 6), .58, .70), c, (.16, .085, .048))  # fat


def torn(g, scale, much):
    """Where skin has come off. Returns the hole and the lip round it, both with ragged edges."""
    k = g.math("ADD", g.math("MULTIPLY", g.noise(scale, 9, .62), .86), g.math("MULTIPLY", g.noise(scale * 7, 6, .7), .14))
    return g.step(k, .5 + much, .512 + much), g.math("MULTIPLY", g.step(k, .455 + much, .495 + much), g.math("SUBTRACT", 1.0, g.step(k, .5 + much, .512 + much)))


def dead_skin(g):
    """Colour and height of skin weeks dead: blotched, veined, dry, pored."""
    pores, big = g.noise(210, 5, .75), g.noise(9, 8, .65)
    wr = g.noise(52, 7, .68, (1, 1, 2.6))
    col = g.mix(g.step(big, .36, .64), tone(.72), tone(1.22))
    col = g.mix(g.math("MULTIPLY", g.step(g.noise(13, 7, .65), .50, .66), .62), col, g.mix(.5, tone(.5, .9), (.050, .026, .034)))   # bruised
    col = g.mix(g.math("MULTIPLY", g.step(g.noise(17, 6, .65), .54, .68), .50), col, g.mix(.45, tone(1.1), (.105, .100, .050)))      # gone off
    vein = g.math("MULTIPLY", g.step(g.crack(19, 1.1), .030, .0), g.step(g.noise(7, 3), .46, .60))
    col = g.mix(g.math("MULTIPLY", vein, .55), col, g.mix(.6, tone(.4), (.030, .020, .032)))
    col = g.mix(g.math("MULTIPLY", g.step(g.math("ADD", g.math("MULTIPLY", wr, .6), g.math("MULTIPLY", pores, .4)), .50, .34), .60), col, tone(.36, .3))
    h = g.math("ADD", g.math("MULTIPLY", wr, .62), g.math("ADD", g.math("MULTIPLY", pores, .22), g.math("MULTIPLY", vein, .06)))
    return col, h


def hidden(ob):
    """Drops what nobody can see: faces well inside the body, or inside a solid piece on the same bone. It leaves
    the texture to what shows. Deep only, because the body bends."""
    me = ob.data
    which = np.zeros(len(me.polygons), int); me.attributes["piece"].data.foreach_get("value", which)
    solid = {i for i, m in enumerate(me.materials) if m.name in ("flesh", "crust", "rock", "bark", "ash", "grit", "ice", "tumour")}  # closed ones: a sheet has no inside
    co = [v.co.copy() for v in me.vertices]
    groups = {}
    for p in me.polygons:
        if p.material_index in solid: groups.setdefault(which[p.index], []).append(tuple(p.vertices))
    lump = {k: BVHTree.FromPolygons(co, f) for k, f in groups.items() if len(f) > 250}
    def within(t, p, deep):
        hit = t.find_nearest(p)
        return hit[0] is not None and deep < hit[3] < .16 and (p - hit[0]).dot(hit[1]) < -deep * .6
    out = {}
    def buried(i, k):
        key = (i, k)
        if key not in out:
            bone = BONES[k].split("@")[1]
            out[key] = within(tree, co[i], .020) or any(q != k and BONES[q].endswith("@" + bone) and within(t, co[i], .012) for q, t in lump.items())
        return out[key]
    gone = [p.index for p in me.polygons if all(buried(i, which[p.index]) for i in p.vertices)]
    bm = bmesh.new(); bm.from_mesh(me); bm.faces.ensure_lookup_table()
    bmesh.ops.delete(bm, geom=[bm.faces[i] for i in gone], context="FACES")
    bm.to_mesh(me); bm.free()
    print("hidden faces dropped:", len(gone), "of", len(which))


def end(out, name, maw_z=1.640, flat_jpg=True):
    """One mesh, one sheet of texture, written out."""
    for o in bpy.context.selected_objects: o.select_set(False)
    for o in pieces: o.select_set(True)
    bpy.context.view_layer.objects.active = pieces[0]
    bpy.ops.object.join()
    ob = bpy.context.view_layer.objects.active
    hidden(ob)
    bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.quads_convert_to_tris()
    bpy.ops.uv.smart_project(angle_limit=math.radians(72), island_margin=.001, margin_method="FRACTION")
    bpy.ops.uv.average_islands_scale()
    bpy.ops.uv.pack_islands(shape_method="CONCAVE", rotate=True, scale=True, margin_method="FRACTION", margin=.0016)
    bpy.ops.object.mode_set(mode="OBJECT")
    ob.data.set_sharp_from_angle(angle=math.radians(72))
    hard = {i for i, m in enumerate(ob.data.materials) if m.name in ("crystal", "paint", "iron", "ice")}
    bm = bmesh.new(); bm.from_mesh(ob.data)
    for x in bm.edges:
        if len(x.link_faces) == 2 and x.link_faces[0].material_index in hard and x.calc_face_angle(0) > math.radians(32): x.smooth = False
    bm.to_mesh(ob.data); bm.free()


    for m in ob.data.materials:
        g = Net(m)
        point = g.pos.outputs["Pointiness"]
        if m.name == "paint":
            big, fine = g.noise(7, 7), g.noise(90, 8, .72)
            col = g.mix(g.step(big, .42, .58), (.105, .092, .058), (.062, .066, .038))
            col = g.mix(g.step(g.noise(11, 5), .60, .66), col, (.032, .030, .022))
            col = g.mix(g.math("MULTIPLY", g.step(fine, .4, .75), .5), col, (.155, .135, .095))
            chip = g.math("ADD", g.step(g.math("ADD", point, g.math("MULTIPLY", g.math("SUBTRACT", fine, .38), .22)), .535, .575), g.step(g.math("SUBTRACT", g.noise(24, 9, .74), g.math("MULTIPLY", big, .12)), .56, .585))
            rust = g.step(g.noise(40, 8, .7), .42, .6)
            col = g.mix(chip, col, g.mix(rust, (.12, .115, .11), g.mix(fine, (.045, .017, .008), (.13, .050, .020))))
            drip = g.step(g.math("ADD", g.math("MULTIPLY", g.noise(6, 4), .62), g.math("MULTIPLY", g.noise(30, 6, .65, (1, 1, .16)), .42)), .545, .575)
            col = g.mix(drip, col, (.034, .004, .003))
            rough = g.num(drip, g.num(chip, .82, g.num(rust, .42, .9)), .36)
            metal = g.math("MULTIPLY", g.math("SUBTRACT", chip, rust), .9)
            scratch = g.step(g.noise(16, 4, .6, (6, 1, .5)), .66, .70)
            h = g.math("SUBTRACT", g.math("ADD", g.math("MULTIPLY", fine, .4), .5), g.math("ADD", g.math("MULTIPLY", chip, .30), g.math("MULTIPLY", scratch, .25)))
            finish(g, m, g.mix(g.math("MULTIPLY", scratch, .6), col, (.10, .095, .085)), rough, metal, 0.0, h, 1.0, .0018)
        elif m.name in ("flesh", "ember"):  # skin, where it hasn't split; ember: it has, and something is lit underneath
            sore = m.name == "ember"
            fib = g.noise(70, 9, .70, (1, 1, .30))
            sk, sh = dead_skin(g)
            hole, lip = torn(g, 15 if sore else 8.5, .02 if sore else .075)
            col = g.mix(lip, sk, g.mix(g.noise(60, 5), (.050, .007, .005), tone(.8, 1.4)))
            col = g.mix(hole, col, meat(g, fib))
            deep = g.math("MULTIPLY", hole, g.step(g.crack(34, .9), .07, .0))
            glow = g.math("MULTIPLY", g.math("MULTIPLY", deep, g.step(g.noise(22, 5), .42, .62)), .36) if sore else g.math("MULTIPLY", g.math("MULTIPLY", deep, g.step(g.noise(5, 3), .52, .64)), .22)
            run = g.math("MULTIPLY", g.step(g.math("ADD", g.math("MULTIPLY", g.noise(7, 4), .60), g.math("MULTIPLY", g.noise(34, 6, .65, (1, 1, .14)), .42)), .555, .575), g.math("SUBTRACT", 1.0, hole))
            col = g.mix(run, col, (.030, .0035, .0028))
            h = g.num(hole, g.math("ADD", g.math("ADD", sh, g.math("MULTIPLY", lip, .22)), .12), g.math("MULTIPLY", fib, .55))
            finish(g, m, col, g.num(hole, g.num(run, .64, .30), g.num(fib, .42, .16)), 0.0, glow, h, 1.0, .0058)
        elif m.name in ("maw", "maw_belly"):
            fib = g.noise(80, 8, .68, (1, 1, .30))
            col = g.mix(.35, meat(g, fib), (.020, .003, .002))
            glow = g.math("MULTIPLY", g.step(g.crack(38, .9), .07, .0), .07)
            if m.name == "maw":
                z = g.n("ShaderNodeSeparateXYZ", {0: g.pos.outputs["Position"]}).outputs
                mid = g.math("MULTIPLY", g.step(g.n("ShaderNodeMath", {0: z[0]}, operation="ABSOLUTE").outputs[0], .030, .006), g.step(g.n("ShaderNodeMath", {0: g.n("ShaderNodeMath", {0: z[2], 1: maw_z}, operation="SUBTRACT").outputs[0]}, operation="ABSOLUTE").outputs[0], .026, .004))
                glow = g.math("MULTIPLY", g.math("ADD", g.math("MULTIPLY", g.step(g.crack(60, .8), .09, .0), .09), .035), mid)
            finish(g, m, col, g.num(fib, .34, .12), 0.0, glow, fib, 1.0, .006)
        elif m.name == "coal":  # ash over fire
            z, fine = g.crack(24, .9), g.noise(120, 8, .72)
            hot = g.step(g.noise(8, 6, .65), .40, .62)
            glow = g.math("MULTIPLY", g.step(z, g.num(hot, .012, .075), .0), g.num(hot, .16, .62))
            glow = g.math("ADD", glow, g.math("MULTIPLY", g.math("MULTIPLY", g.step(fine, .50, .72), hot), .10))
            col = g.mix(g.step(g.noise(26, 8, .7), .40, .64), (.010, .0085, .008), (.125, .115, .105))
            finish(g, m, g.mix(glow, col, (.20, .045, .010)), .93, 0.0, glow, g.math("ADD", g.math("MULTIPLY", g.step(z, .0, .16), .6), g.math("MULTIPLY", fine, .4)), 1.0, .010, grime=.2)
        elif m.name == "face":  # bone, with what's left on it
            fib, gr, fine = g.noise(110, 8, .68, (1, 1, .35)), g.noise(34, 9, .72), g.noise(230, 4, .75)
            bone = g.mix(g.step(gr, .36, .64), (.125, .074, .038), (.40, .325, .215))
            bone = g.mix(g.math("MULTIPLY", g.step(fine, .52, .40), .5), bone, (.085, .050, .026))
            bone = g.mix(g.math("MULTIPLY", g.step(g.noise(19, 7, .7), .52, .64), .75), bone, (.085, .030, .016))
            k = g.math("ADD", g.math("MULTIPLY", g.noise(19, 9, .62), .84), g.math("MULTIPLY", g.noise(120, 5, .7), .16))
            on = g.step(k, .480, .492)
            sk, sh = dead_skin(g)
            skin_ = g.math("MULTIPLY", g.step(k, .535, .545), 1.0)
            rim = g.math("MULTIPLY", g.step(k, .435, .482), g.math("SUBTRACT", 1.0, on))
            cr = g.math("MULTIPLY", g.step(g.crack(44, .8), .022, .0), g.math("SUBTRACT", 1.0, on))
            col = g.mix(on, g.mix(g.math("MULTIPLY", rim, .85), bone, (.050, .006, .004)), meat(g, fib))
            col = g.mix(skin_, col, sk)
            col = g.mix(cr, col, (.022, .010, .006))
            h = g.math("ADD", g.math("ADD", g.math("MULTIPLY", on, .20), g.math("MULTIPLY", skin_, .22)), g.math("SUBTRACT", g.math("MULTIPLY", g.num(on, g.num(.35, gr, fine), g.num(skin_, fib, sh)), .50), g.math("MULTIPLY", cr, .3)))
            finish(g, m, col, g.num(skin_, g.num(on, .62, .22), .60), 0.0, 0.0, h, 1.0, .0060, .032)
        elif m.name == "bone":
            gr, fine = g.noise(30, 9, .72, (1, 1, .22)), g.noise(230, 4, .75)
            col = g.mix(g.step(gr, .36, .64), (.095, .055, .028), (.345, .275, .180))
            col = g.mix(g.math("MULTIPLY", g.step(fine, .52, .40), .5), col, (.070, .040, .020))
            col = g.mix(g.step(g.noise(8, 8, .7), .50, .60), col, g.mix(fine, (.030, .006, .004), (.095, .022, .012)))
            cr = g.step(g.crack(26, .9), .016, .0)
            finish(g, m, g.mix(cr, col, (.020, .010, .006)), .66, 0.0, 0.0, g.math("SUBTRACT", g.math("ADD", g.math("MULTIPLY", gr, .7), g.math("MULTIPLY", fine, .25)), g.math("MULTIPLY", cr, .3)), 1.0, .0060, .05, .9)
        elif m.name == "crust":  # burnt through, still hot in a few of the cracks
            big, fine, mid = g.noise(9, 8, .68), g.noise(130, 8, .74), g.noise(34, 8, .7)
            cr = g.crack(21, .9)
            where = g.step(g.noise(5.5, 5), .54, .68)
            glow = g.math("MULTIPLY", g.step(cr, g.num(where, .001, .032), .0), g.num(where, .0, .62))
            col = g.mix(g.step(big, .40, .62), (.0085, .0075, .007), (.030, .024, .020))
            col = g.mix(g.math("MULTIPLY", g.step(mid, .56, .68), .75), col, (.105, .096, .088))                      # ash
            col = g.mix(g.math("MULTIPLY", g.step(g.noise(15, 7, .7), .56, .64), .8), col, g.mix(fine, (.060, .012, .006), (.17, .045, .020)))  # raw, under the char
            finish(g, m, g.mix(glow, col, (.16, .035, .008)), g.num(g.step(g.noise(12, 6), .52, .60), .88, .40), 0.0, glow, g.math("ADD", g.math("MULTIPLY", g.step(cr, .0, .10), .42), g.math("ADD", g.math("MULTIPLY", mid, .34), g.math("MULTIPLY", fine, .24))), 1.0, .010, grime=.2)
        elif m.name == "rock":
            big, mid, fine = g.noise(6, 9, .70), g.noise(30, 9, .74), g.noise(170, 8, .75)
            bed = g.noise(15, 8, .68, (.35, .35, 2.4))
            col = g.mix(g.step(big, .36, .64), (.060, .053, .045), (.165, .148, .124))
            col = g.mix(g.math("MULTIPLY", g.step(bed, .50, .58), .55), col, (.048, .038, .030))
            col = g.mix(g.math("MULTIPLY", g.step(mid, .55, .70), .6), col, (.235, .215, .185))
            col = g.mix(g.math("MULTIPLY", g.step(g.noise(11, 8, .72), .52, .64), .75), col, g.mix(fine, (.050, .034, .020), (.125, .082, .046)))   # mud
            col = g.mix(g.step(g.noise(8, 8, .68), .62, .66), col, (.036, .006, .004))
            cr = g.step(g.crack(10, .9), .014, .0)
            ore = g.math("MULTIPLY", g.step(g.crack(7, 1.1), .010, .0), g.step(g.noise(5, 5), .56, .66))
            finish(g, m, g.mix(ore, g.mix(cr, col, (.013, .010, .008)), (.07, .16, .13)), .92, 0.0, g.math("MULTIPLY", ore, .30), g.math("SUBTRACT", g.math("ADD", g.math("ADD", g.math("MULTIPLY", mid, .42), g.math("MULTIPLY", fine, .20)), g.math("MULTIPLY", bed, .34)), g.math("MULTIPLY", cr, .35)), 1.0, .014, grime=1.0)
        elif m.name == "crystal":  # cloudy, chipped, and half of it still dirt
            st, fine = g.noise(26, 8, .68, (1, 1, .25)), g.noise(120, 7, .72)
            cloud = g.step(g.noise(13, 8, .68), .38, .64)
            dirt = g.step(g.math("ADD", g.math("MULTIPLY", g.noise(9, 8, .7), .7), g.math("MULTIPLY", fine, .3)), .485, .530)
            col = g.mix(cloud, g.mix(g.step(st, .4, .65), (.030, .040, .035), (.085, .110, .094)), (.195, .205, .180))
            col = g.mix(dirt, col, g.mix(fine, (.045, .034, .022), (.130, .104, .074)))
            lit = g.math("MULTIPLY", g.math("SUBTRACT", 1.0, dirt), g.math("MULTIPLY", g.step(g.noise(8, 4), .42, .68), .065))
            finish(g, m, col, g.num(dirt, g.num(cloud, .16, .42), .92), 0.0, lit, g.math("ADD", g.math("MULTIPLY", st, .4), g.math("ADD", g.math("MULTIPLY", dirt, .25), g.math("MULTIPLY", fine, .2))), 1.0, .0045, .06, .8)
        elif m.name == "iron":
            fine = g.noise(110, 8, .74)
            rust = g.step(g.noise(22, 9, .74), .36, .50)
            wet = g.step(g.noise(10, 7, .68), .57, .61)
            col = g.mix(wet, g.mix(rust, (.095, .090, .085), g.mix(fine, (.032, .013, .007), (.115, .044, .018))), (.034, .004, .003))
            finish(g, m, col, g.num(wet, g.num(rust, .45, .92), .34), g.math("MULTIPLY", g.math("SUBTRACT", 1.0, g.math("MAXIMUM", rust, wet)), .9), 0.0, g.math("ADD", g.math("MULTIPLY", fine, .6), g.math("MULTIPLY", rust, .3)), 1.0, .004, .04)
        elif m.name == "sac":  # skin stretched thin over something alive
            fine = g.noise(120, 6, .72)
            veins = g.math("MAXIMUM", g.step(g.crack(17, 1.1), .030, .0), g.math("MULTIPLY", g.step(g.crack(42, 1.0), .028, .0), .6))
            dark = g.step(g.noise(19, 6, .62), .44, .60)  # what's inside
            milky = g.step(g.noise(10, 8, .7), .50, .66)
            col = g.mix(dark, (.200, .140, .078), (.070, .036, .022))
            col = g.mix(g.math("MULTIPLY", milky, .7), col, g.mix(.5, tone(1.5), (.30, .245, .165)))
            col = g.mix(veins, col, (.060, .010, .010))
            glow = g.math("MULTIPLY", g.num(dark, .026, .002), g.math("SUBTRACT", 1.0, g.math("MAXIMUM", veins, milky)))
            finish(g, m, col, g.num(milky, .16, .46), 0.0, glow, g.math("ADD", g.math("MULTIPLY", veins, .30), g.math("ADD", g.math("MULTIPLY", fine, .18), g.math("MULTIPLY", g.noise(40, 7, .65), .42))), 1.0, .0045, .05)
        elif m.name == "black":  # rotted to tar
            fib, fine, big = g.noise(44, 9, .72, (1, 1, .22)), g.noise(160, 7, .74), g.noise(9, 8, .68)
            col = g.mix(g.step(fib, .40, .68), (.0050, .0042, .0040), (.034, .028, .024))
            col = g.mix(g.math("MULTIPLY", g.step(big, .52, .64), .7), col, g.mix(fine, (.018, .015, .013), (.070, .060, .050)))
            finish(g, m, col, g.num(g.step(g.noise(14, 7, .68), .46, .56), g.num(fib, .88, .62), .22), 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", fib, .7), g.math("MULTIPLY", fine, .25)), 1.0, .009, grime=.3)
        elif m.name == "bark":  # furrowed, wet in the furrows, and lichen on the weather side
            z, fine = g.noise(34, 9, .72, (1, 1, .20)), g.noise(170, 8, .75)
            fur = g.crack(30, .9)
            col = g.mix(g.step(z, .36, .64), (.030, .020, .013), (.125, .090, .060))
            col = g.mix(g.step(fur, .05, .0), col, (.012, .008, .005))
            lich = g.math("MULTIPLY", g.step(g.noise(13, 8, .70), .55, .63), g.step(fine, .40, .58))
            col = g.mix(g.math("MULTIPLY", lich, .8), col, g.mix(fine, (.085, .100, .060), (.190, .200, .140)))
            col = g.mix(g.math("MULTIPLY", g.step(g.noise(7, 7, .68), .56, .68), .8), col, g.mix(fine, (.018, .030, .010), (.060, .080, .026)))
            finish(g, m, col, .90, 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", g.step(fur, .0, .12), .42), g.math("ADD", g.math("MULTIPLY", z, .46), g.math("MULTIPLY", fine, .16))), 1.0, .011, grime=.8)
        elif m.name == "moss":
            fine, big = g.noise(190, 8, .78), g.noise(11, 7, .68)
            col = g.mix(g.step(big, .38, .64), (.020, .028, .010), (.072, .080, .030))
            col = g.mix(g.math("MULTIPLY", fine, .55), col, (.105, .095, .048))
            col = g.mix(g.math("MULTIPLY", g.step(g.noise(6, 7, .68), .54, .64), .75), col, (.050, .035, .018))
            finish(g, m, col, .95, 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", fine, .65), g.math("MULTIPLY", g.noise(44, 8, .72, (1, 1, .3)), .5)), 1.0, .010, grime=.9)
        elif m.name == "fungus":
            fine, big = g.noise(120, 7, .72), g.noise(16, 6, .64, (1, 1, 3.0))
            col = g.mix(g.step(big, .38, .62), (.130, .075, .036), (.330, .255, .165))
            glow = g.math("MULTIPLY", g.step(big, .56, .70), .10)
            finish(g, m, col, .58, 0.0, glow, g.math("ADD", g.math("MULTIPLY", big, .5), g.math("MULTIPLY", fine, .3)), 1.0, .004, .04, .8)
        elif m.name == "ash":  # cold, pale and flaking; under the flakes a little still lives
            z, fine, mid = g.crack(17, 1.0), g.noise(150, 8, .76), g.noise(32, 9, .74)
            big = g.noise(8, 8, .68)
            col = g.mix(g.step(big, .38, .64), (.085, .080, .076), (.270, .258, .244))
            col = g.mix(g.math("MULTIPLY", g.step(mid, .52, .62), .85), col, (.020, .018, .017))
            col = g.mix(g.math("MULTIPLY", g.step(fine, .50, .68), .4), col, (.36, .35, .335))
            col = g.mix(g.step(z, .020, .0), col, (.010, .008, .007))
            glow = g.math("MULTIPLY", g.math("MULTIPLY", g.step(z, .022, .0), g.step(g.noise(5.5, 5), .57, .68)), .55)
            finish(g, m, g.mix(glow, col, (.16, .035, .008)), .96, 0.0, glow, g.math("ADD", g.math("MULTIPLY", g.step(z, .0, .08), .34), g.math("ADD", g.math("MULTIPLY", mid, .42), g.math("MULTIPLY", fine, .24))), 1.0, .009, grime=.25)
        elif m.name == "grit":  # sandstone and dried skin, the one hard to tell from the other
            bed, fine, mid = g.noise(20, 8, .68, (.4, .4, 2.6)), g.noise(220, 8, .78), g.noise(30, 9, .74)
            cr = g.crack(15, .9)
            col = g.mix(g.step(bed, .38, .62), (.130, .085, .048), (.300, .215, .130))
            col = g.mix(g.math("MULTIPLY", g.step(mid, .54, .68), .7), col, (.085, .050, .029))
            col = g.mix(g.math("MULTIPLY", fine, .35), col, (.36, .28, .185))
            col = g.mix(g.step(cr, .020, .0), col, (.030, .016, .009))
            finish(g, m, col, .95, 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", g.step(cr, .0, .07), .36), g.math("ADD", g.math("MULTIPLY", bed, .34), g.math("ADD", g.math("MULTIPLY", mid, .26), g.math("MULTIPLY", fine, .22)))), 1.0, .010, grime=.7)
        elif m.name == "ice":  # black a hand's breadth down, white where it has cracked or been breathed on
            fine, cloud = g.noise(150, 7, .72), g.noise(12, 8, .68)
            cr = g.math("MAXIMUM", g.step(g.crack(13, 1.2), .018, .0), g.math("MULTIPLY", g.step(g.crack(41, 1.1), .016, .0), .6))
            rime = g.step(g.math("ADD", g.math("MULTIPLY", g.noise(9, 9, .72), .72), g.math("MULTIPLY", fine, .28)), .545, .630)  # frost: in drifts, not everywhere
            col = g.mix(g.step(cloud, .40, .62), (.009, .020, .028), (.075, .135, .165))
            col = g.mix(g.math("MULTIPLY", g.step(g.noise(19, 6), .56, .68), .6), col, (.050, .016, .015))   # what's in it
            col = g.mix(cr, col, (.36, .43, .46))
            col = g.mix(g.math("MULTIPLY", rime, .75), col, g.mix(fine, (.24, .30, .33), (.44, .50, .53)))
            glow = g.math("MULTIPLY", g.math("MULTIPLY", g.step(cloud, .52, .66), g.math("SUBTRACT", 1.0, rime)), .035)
            finish(g, m, col, g.num(rime, .07, .82), 0.0, glow, g.math("ADD", g.math("MULTIPLY", rime, .34), g.math("ADD", g.math("MULTIPLY", fine, .14), g.math("MULTIPLY", cloud, .34))), 1.0, .005, .05, grime=.30)
        elif m.name == "suit":  # rubberised cloth, torn by what was in it
            fine, crease = g.noise(160, 8, .75), g.noise(30, 8, .68, (1, 1, .45))
            col = g.mix(g.step(g.noise(8, 8, .68), .38, .64), (.085, .038, .011), (.190, .088, .026))
            col = g.mix(g.math("MULTIPLY", g.step(crease, .55, .66), .6), col, (.245, .140, .060))
            old = g.step(g.math("ADD", g.math("MULTIPLY", g.noise(6, 8, .66), .62), g.math("MULTIPLY", g.noise(26, 7, .68, (1, 1, .16)), .42)), .52, .56)
            col = g.mix(old, col, g.mix(fine, (.024, .004, .003), (.060, .016, .008)))
            finish(g, m, col, g.num(old, .70, .50), 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", crease, .65), g.math("MULTIPLY", fine, .15)), 1.0, .007, grime=1.0)
        elif m.name == "tumour":  # wet, veined, and lit from in there
            fine, lump = g.noise(130, 7, .72), g.noise(24, 8, .68)
            veins = g.math("MAXIMUM", g.step(g.crack(15, 1.1), .034, .0), g.math("MULTIPLY", g.step(g.crack(38, 1.0), .030, .0), .7))
            sk, sh = dead_skin(g)
            raw = g.step(g.noise(8, 8, .68), .47, .56)
            col = g.mix(raw, sk, g.mix(g.step(lump, .38, .62), (.060, .012, .010), (.210, .085, .050)))
            col = g.mix(veins, col, (.045, .030, .010))
            glow = g.math("MULTIPLY", g.math("MULTIPLY", g.step(g.crack(15, 1.1), .022, .0), g.step(g.noise(5, 4), .50, .62)), .30)
            finish(g, m, col, g.num(raw, .55, .20), 0.0, glow, g.math("ADD", g.math("MULTIPLY", veins, .28), g.math("ADD", g.math("MULTIPLY", lump, .45), g.math("MULTIPLY", fine, .2))), 1.0, .007, .05)
        elif m.name in ("shroud", "cloth", "hide"):
            fine = g.noise(150, 8, .74)
            if m.name == "hide":  # tanned, and not from an animal
                col = g.mix(g.step(g.noise(7, 8, .68), .38, .62), tone(.95, .2), g.mix(.5, tone(.5), (.070, .036, .020)))
                cr = g.step(g.crack(34, .8), .022, .0)
                h = g.math("SUBTRACT", g.math("ADD", g.math("MULTIPLY", fine, .30), g.math("MULTIPLY", g.noise(40, 8, .7), .55)), g.math("MULTIPLY", cr, .30))
                col = g.mix(cr, col, (.018, .008, .005))
            else:
                xyz = g.n("ShaderNodeSeparateXYZ", {0: g.pos.outputs["Position"]}).outputs
                wv = g.math("MULTIPLY", g.math("ADD", g.math("MULTIPLY", g.n("ShaderNodeMath", {0: g.n("ShaderNodeMath", {0: g.n("ShaderNodeMath", {0: xyz[0], 1: xyz[1]}, operation="ADD").outputs[0], 1: 1500.0}, operation="MULTIPLY").outputs[0]}, operation="SINE").outputs[0], .5), .5), g.math("ADD", g.math("MULTIPLY", g.n("ShaderNodeMath", {0: g.n("ShaderNodeMath", {0: xyz[2], 1: 1500.0}, operation="MULTIPLY").outputs[0]}, operation="SINE").outputs[0], .5), .5))
                a, b_ = ((.215, .185, .138), (.085, .066, .044)) if m.name == "shroud" else ((.105, .085, .057), (.047, .037, .025))
                col = g.mix(g.step(g.noise(8, 9, .70), .38, .62), a, b_)
                col = g.mix(g.math("MULTIPLY", fine, .4), col, (.040, .030, .020))
                h = g.math("ADD", g.math("MULTIPLY", wv, .16), g.math("ADD", g.math("MULTIPLY", g.noise(26, 8, .68), .62), g.math("MULTIPLY", fine, .16)))
            old = g.step(g.math("ADD", g.math("MULTIPLY", g.noise(6, 8, .66), .62), g.math("MULTIPLY", g.noise(26, 7, .68, (1, 1, .16)), .42)), .525, .560)
            col = g.mix(old, col, g.mix(fine, (.026, .0035, .0026), (.066, .011, .007)))
            finish(g, m, col, g.num(old, .60 if m.name == "hide" else .92, .55), 0.0, 0.0, h, 1.0, .0060, grime=1.0)
        elif m.name == "porcelain":  # years on a pole
            fine = g.noise(120, 8, .74)
            chip = g.step(g.noise(24, 9, .74), .57, .59)
            col = g.mix(g.step(g.noise(9, 8, .68), .46, .66), (.085, .040, .024), (.040, .020, .013))
            col = g.mix(g.math("MULTIPLY", g.step(g.noise(15, 8, .72), .46, .60), .8), col, g.mix(fine, (.034, .026, .018), (.105, .088, .066)))
            finish(g, m, g.mix(chip, col, (.22, .19, .15)), g.num(chip, g.num(g.step(g.noise(15, 8, .72), .46, .60), .24, .85), .92), 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", fine, .25), g.math("SUBTRACT", .6, g.math("MULTIPLY", chip, .4))), 1.0, .003, .03, .9)
        elif m.name == "copper":
            fine = g.noise(120, 7, .72)
            old = g.step(g.noise(26, 8, .7), .36, .52)
            col = g.mix(old, (.23, .085, .038), g.mix(g.step(g.noise(14, 6), .52, .62), (.050, .026, .016), (.060, .098, .075)))
            finish(g, m, col, g.num(old, .42, .86), g.num(old, .9, .15), 0.0, fine, 1.0, .002, .03)
        elif m.name == "plastic":
            fine = g.noise(120, 8, .74)
            g1 = g.step(g.noise(14, 9, .72), .44, .56)
            finish(g, m, g.mix(g1, (.125, .112, .088), g.mix(fine, (.018, .014, .011), (.055, .040, .027))), g.num(g1, .58, .88), 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", fine, .4), g.math("MULTIPLY", g.noise(36, 7), .5)), 1.0, .004, .03)
        elif m.name == "rubber":
            fine = g.noise(130, 7, .72)
            cut = g.step(g.noise(20, 8, .74), .64, .66)
            dust = g.step(g.noise(12, 8, .7), .44, .64)
            finish(g, m, g.mix(cut, g.mix(dust, (.010, .010, .010), (.052, .043, .034)), (.17, .064, .030)), g.num(cut, g.num(dust, .55, .92), .45), g.math("MULTIPLY", cut, .8), 0.0, g.math("SUBTRACT", g.math("ADD", g.math("MULTIPLY", fine, .4), .4), g.math("MULTIPLY", cut, .3)), 1.0, .003, .03)
        elif m.name == "eye":  # blind, bloodshot, lit from behind
            to = g.n("ShaderNodeSeparateXYZ", {0: g.pos.outputs["Normal"]}).outputs[1]
            front = g.n("ShaderNodeMath", {0: to, 1: -1.0}, operation="MULTIPLY").outputs[0]
            iris, hot = g.step(front, .74, .86), g.step(front, .90, .985)
            veins = g.step(g.crack(330, .9), .10, .0)
            col = g.mix(g.math("MULTIPLY", veins, .8), (.21, .155, .105), (.10, .012, .008))
            finish(g, m, g.mix(iris, col, (.055, .040, .030)), .10, 0.0, g.math("ADD", g.math("MULTIPLY", iris, .20), g.math("MULTIPLY", hot, .55)), 0.5, 0.0, .001, .01, 0.0)
        else:  # a spark
            finish(g, m, (.9, .9, .9), .5, 0.0, 1.0, 0.5, 0.0, .001, .01, 0.0)

    scene.render.engine = "CYCLES"
    scene.cycles.samples = 12
    scene.render.bake.margin = 12
    scene.view_settings.view_transform = "Standard"
    SIZE = 2560  # with the packing above, as many pixels to the centimetre as the game's own
    for o in scene.objects: o.hide_render = o is not ob and o is not body  # the body shades what grows on it
    for what in ("col", "rmo", "glow", "n"):
        im = bpy.data.images.new(name + "_" + what, SIZE, SIZE, alpha=False)
        im.colorspace_settings.name = "sRGB" if what == "col" else "Non-Color"
        for g, e, output, node in outs.values():
            node.image = im; g.t.nodes.active = node; node.select = True
            g.t.links.new(e[what], output.inputs[0])
        bpy.ops.object.bake(type="NORMAL" if what == "n" else "EMIT")
        if what in ("rmo", "glow"): im.scale(1024, 1024)
        jpg = what != "n" or flat_jpg
        scene.render.image_settings.file_format = "JPEG" if jpg else "PNG"
        im.filepath_raw = os.path.join(out, f"{name}_{what}." + ("jpg" if jpg else "png"))
        im.file_format = "JPEG" if jpg else "PNG"
        im.save(quality=92) if jpg else im.save()

    # ---- Out, in the zombie mesh's own space ----
    # A body kept lying down: (x, y, z) here is (-x, y, z) there. The others stand, Y up: (-x, z, -y).
    me = ob.data
    which = np.zeros(len(me.polygons), int); me.attributes["piece"].data.foreach_get("value", which)
    nor, uv = [tuple(n.vector) for n in me.corner_normals], [tuple(u.uv) for u in me.uv_layers.active.data]
    lines, n0, tris = ["# Attrition. Made by scripts/gen_warden.py and gen_bosses.py"], 1, 0
    for k, piece in enumerate(BONES):
        seen, tri = {}, []
        for i in np.nonzero(which == k)[0]:
            c = []
            for li in me.polygons[i].loop_indices:
                p, n, t = me.vertices[me.loops[li].vertex_index].co, nor[li], uv[li]
                key = ("%.4f %.4f %.4f" % ((-p.x, p.y, p.z) if lying else (-p.x, p.z, -p.y)), "%.4f %.4f" % t, "%.2f %.2f %.2f" % ((-n[0], n[1], n[2]) if lying else (-n[0], n[2], -n[1])))
                c.append(seen.setdefault(key, n0 + len(seen)))
            if len(set(c)) == 3: tri.append(c[::-1])
        lines.append("o " + piece)
        for j, w in enumerate(("v ", "vt ", "vn ")): lines += [w + q[j] for q in seen]
        lines += ["f " + " ".join(f"{a}/{a}/{a}" for a in c) for c in tri]
        n0 += len(seen); tris += len(tri)
    open(os.path.join(out, name + ".obj"), "w").write("\n".join(lines) + "\n")
    print(name.upper(), len(BONES), "pieces", n0 - 1, "vertices", tris, "triangles")
