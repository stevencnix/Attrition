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
tree = scene = None
lying = False


def begin(body_path, seed, lies=False):
    """Loads the body and stands it up: facing -Y, Z up, its left at +X. lies: its mesh is kept lying down."""
    global tree, scene, lying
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
def finish(g, m, col, rough, metal, glow, height, bump=.5, dist=.006, ao_dist=.08):
    ao = g.n("ShaderNodeAmbientOcclusion", {"Distance": ao_dist}, samples=16).outputs[1]
    col = g.mix(g.step(ao, .15, .85), g.mix(.82, col, (.012, .006, .004)), col)
    b = g.n("ShaderNodeBump", {"Strength": bump, "Distance": dist, "Height": height}).outputs[0]
    bsdf = g.n("ShaderNodeBsdfDiffuse", {"Normal": b})
    rmo = g.n("ShaderNodeCombineColor", {0: rough, 1: metal, 2: ao}).outputs[0]
    e = {k: g.n("ShaderNodeEmission", {0: v}).outputs[0] for k, v in (("col", col), ("rmo", rmo), ("glow", g.n("ShaderNodeCombineColor", {0: glow, 1: glow, 2: glow}).outputs[0]))}
    e["n"] = bsdf.outputs[0]
    outs[m.name] = (g, e, g.n("ShaderNodeOutputMaterial"), g.n("ShaderNodeTexImage"))


def end(out, name, maw_z=1.640, flat_jpg=True):
    """One mesh, one sheet of texture, written out."""
    for o in bpy.context.selected_objects: o.select_set(False)
    for o in pieces: o.select_set(True)
    bpy.context.view_layer.objects.active = pieces[0]
    bpy.ops.object.join()
    ob = bpy.context.view_layer.objects.active
    bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.quads_convert_to_tris()
    bpy.ops.uv.smart_project(angle_limit=math.radians(62), island_margin=.0025, margin_method="FRACTION")
    bpy.ops.object.mode_set(mode="OBJECT")
    ob.data.set_sharp_from_angle(angle=math.radians(50))


    for m in ob.data.materials:
        g = Net(m)
        point = g.pos.outputs["Pointiness"]
        if m.name == "paint":
            big, fine = g.noise(7), g.noise(60, 8, .7)
            col = g.mix(g.step(big, .42, .58), (.105, .092, .058), (.062, .066, .038))
            col = g.mix(g.step(g.noise(11, 3), .60, .66), col, (.032, .030, .022))
            col = g.mix(g.math("MULTIPLY", g.step(fine, .4, .75), .5), col, (.155, .135, .095))
            chip = g.math("ADD", g.step(g.math("ADD", point, g.math("MULTIPLY", g.math("SUBTRACT", fine, .38), .22)), .535, .575), g.step(g.math("SUBTRACT", g.noise(24, 8, .72), g.math("MULTIPLY", big, .12)), .56, .60))
            rust = g.step(g.noise(40, 8, .7), .42, .6)
            col = g.mix(chip, col, g.mix(rust, (.16, .155, .15), (.095, .034, .013)))
            drip = g.step(g.math("ADD", g.math("MULTIPLY", g.noise(6, 4), .62), g.math("MULTIPLY", g.noise(30, 5, .6, (1, 1, .16)), .42)), .545, .60)
            col = g.mix(drip, col, (.052, .005, .004))
            cr = g.step(g.crack(9), .028, .0)
            cr = g.math("MULTIPLY", cr, g.step(g.noise(5, 2), .52, .60))
            rough = g.num(drip, g.num(chip, .82, g.num(rust, .42, .9)), .34)
            metal = g.math("MULTIPLY", g.math("SUBTRACT", chip, rust), .9)
            h = g.math("SUBTRACT", g.math("ADD", g.math("MULTIPLY", fine, .25), .55), g.math("ADD", g.math("MULTIPLY", chip, .28), g.math("MULTIPLY", cr, .5)))
            finish(g, m, g.mix(cr, col, (.01, .006, .005)), rough, metal, g.math("MULTIPLY", cr, .0), h, .8, .004)
        elif m.name in ("flesh", "ember", "maw", "maw_belly", "coal"):
            hot = m.name in ("ember", "coal")
            fib, big = g.noise(34, 8, .65, (1, 1, .28)), g.noise(8, 5)
            col = g.mix(g.step(big, .38, .62), (.088, .022, .017), (.125, .070, .052))
            col = g.mix(g.step(g.noise(13, 5), .55, .68), col, (.040, .026, .030))
            col = g.mix(g.step(fib, .50, .72), col, (.21, .035, .025))
            where = g.step(g.noise(5.5, 3), .47, .66)
            vein = g.math("MAXIMUM", g.step(g.crack(15, .8), g.num(where, .004, .034), .0), g.math("MULTIPLY", g.step(g.crack(34, .8), .05, .0), .55))
            under = g.math("MULTIPLY", g.step(g.crack(15, .8), .22, .0), .16)  # light through the skin beside it
            glow = g.math("MULTIPLY", g.math("ADD", vein, under), where)
            if hot:
                glow = g.math("MAXIMUM", g.num(g.step(g.noise(45, 5), .38, .66), .80, .10), g.math("MULTIPLY", vein, .2))
                glow = g.math("SUBTRACT", glow, g.math("MULTIPLY", g.step(g.crack(30, .7), .09, .0), .8))
                col = g.mix(glow, (.03, .008, .005), (.30, .045, .012))
            if m.name == "coal":  # a bed of them: ash, and fire between
                z = g.crack(17, .6)
                glow = g.math("MAXIMUM", g.num(g.step(z, .01, .13), .85, .03), g.math("MULTIPLY", g.step(g.noise(9, 5), .56, .68), .6))
                col = g.mix(glow, g.mix(g.step(fib, .45, .65), (.012, .010, .010), (.15, .14, .13)), (.50, .12, .02))
            if m.name == "maw_belly":
                glow = g.math("MULTIPLY", g.math("ADD", g.math("MULTIPLY", g.step(g.crack(26, .8), .10, .0), .42), .05), 1.0)
                col = g.mix(g.step(fib, .4, .7), (.045, .008, .007), (.14, .018, .014))
            if m.name == "maw":
                z = g.n("ShaderNodeSeparateXYZ", {0: g.pos.outputs["Position"]}).outputs
                mid = g.math("MULTIPLY", g.step(g.n("ShaderNodeMath", {0: z[0]}, operation="ABSOLUTE").outputs[0], .034, .006), g.step(g.n("ShaderNodeMath", {0: z[2], 1: maw_z}, operation="COMPARE").outputs[0], -1.0, 1.0))
                glow = g.math("MULTIPLY", g.math("ADD", g.math("MULTIPLY", g.step(g.crack(60, .8), .10, .0), .75), .10), mid)
                col = g.mix(g.step(fib, .4, .7), (.045, .008, .007), (.14, .018, .014))
            col = g.mix(g.math("MULTIPLY", glow, .6), col, (.30, .05, .015))
            h = g.math("ADD", g.math("MULTIPLY", fib, .55), g.math("SUBTRACT", g.math("MULTIPLY", big, .3), g.math("MULTIPLY", vein, .25)))
            finish(g, m, col, g.num(g.step(fib, .4, .65), .52, .26), 0.0, glow, h, .9, .007)
        elif m.name == "face":
            gr, fib = g.noise(60, 7, .65), g.noise(90, 7, .65, (1, 1, .35))
            bone = g.mix(g.step(gr, .34, .64), (.17, .105, .058), (.46, .385, .27))
            meat = g.mix(g.step(fib, .42, .66), (.060, .012, .010), (.21, .040, .028))
            meat = g.mix(g.step(g.noise(28, 5), .52, .66), meat, (.115, .078, .060))
            k = g.math("ADD", g.math("MULTIPLY", g.noise(21, 6, .6), .8), g.math("MULTIPLY", g.noise(70, 4), .2))
            on = g.step(k, .485, .515)
            rim = g.math("MULTIPLY", g.step(k, .440, .488), g.math("SUBTRACT", 1.0, on))
            cr = g.math("MULTIPLY", g.step(g.crack(52), .03, .0), g.math("SUBTRACT", 1.0, on))
            col = g.mix(on, g.mix(g.math("MULTIPLY", rim, .85), bone, (.10, .012, .008)), meat)
            col = g.mix(cr, col, (.04, .012, .008))
            h = g.math("ADD", g.math("MULTIPLY", on, .45), g.math("SUBTRACT", g.math("MULTIPLY", g.num(on, gr, fib), .45), g.math("MULTIPLY", cr, .4)))
            finish(g, m, col, g.num(on, .55, .28), 0.0, 0.0, h, .9, .0035, .035)
        elif m.name == "bone":
            gr = g.noise(26, 7, .65, (1, 1, .3))
            col = g.mix(g.step(gr, .36, .62), (.15, .095, .052), (.43, .36, .255))
            col = g.mix(g.step(g.noise(10, 5), .50, .64), col, (.085, .018, .011))
            cr = g.step(g.crack(30), .035, .0)
            finish(g, m, g.mix(cr, col, (.05, .02, .012)), .58, 0.0, 0.0, g.math("SUBTRACT", g.math("MULTIPLY", gr, .7), g.math("MULTIPLY", cr, .5)), .7, .004, .05)
        elif m.name == "crust":  # burnt black, lit in the cracks
            big, fine = g.noise(9, 6), g.noise(55, 8, .7)
            cr = g.crack(13, .7)
            where = g.step(g.noise(6.5, 4), .50, .68)
            glow = g.math("MULTIPLY", g.math("ADD", g.step(cr, g.num(where, .010, .050), .0), g.math("MULTIPLY", g.step(cr, .22, .0), .10)), g.num(where, .04, .85))
            col = g.mix(g.step(big, .40, .62), (.010, .009, .009), (.032, .028, .026))
            col = g.mix(g.math("MULTIPLY", g.step(fine, .55, .72), .6), col, (.13, .12, .115))
            finish(g, m, g.mix(glow, col, (.40, .10, .02)), .82, 0.0, glow, g.math("ADD", g.math("MULTIPLY", fine, .4), g.math("MULTIPLY", g.step(cr, .0, .12), .6)), .9, .008)
        elif m.name == "rock":
            big, fine = g.noise(6, 7), g.noise(70, 9, .72)
            bed = g.noise(16, 5, .6, (.35, .35, 2.2))
            col = g.mix(g.step(big, .36, .64), (.085, .080, .074), (.205, .190, .168))
            col = g.mix(g.math("MULTIPLY", g.step(bed, .50, .62), .55), col, (.060, .052, .046))
            col = g.mix(g.math("MULTIPLY", g.step(fine, .56, .70), .6), col, (.30, .28, .25))
            col = g.mix(g.step(g.noise(9, 6, .65), .60, .68), col, (.075, .016, .011))
            cr = g.step(g.crack(11, .6), .022, .0)
            ore = g.math("MULTIPLY", g.step(g.crack(7, .9), .020, .0), g.step(g.noise(5, 3), .52, .62))
            finish(g, m, g.mix(ore, g.mix(cr, col, (.02, .016, .013)), (.05, .30, .28)), .88, 0.0, ore, g.math("SUBTRACT", g.math("ADD", g.math("MULTIPLY", fine, .35), g.math("MULTIPLY", bed, .35)), g.math("MULTIPLY", cr, .5)), .95, .008)
        elif m.name == "crystal":
            st = g.noise(30, 6, .6, (1, 1, .25))
            lit = g.num(g.step(g.noise(9, 4), .36, .66), .10, .62)
            col = g.mix(g.step(st, .4, .65), (.012, .085, .090), (.10, .36, .34))
            finish(g, m, col, .14, 0.0, g.math("MULTIPLY", lit, g.num(g.step(st, .35, .65), .6, 1.0)), st, .25, .002, .04)
        elif m.name == "iron":
            fine = g.noise(60, 8, .7)
            rust = g.step(g.noise(22, 8, .7), .40, .58)
            wet = g.step(g.noise(10, 5), .56, .64)
            col = g.mix(wet, g.mix(rust, (.15, .145, .14), g.mix(fine, (.055, .020, .009), (.17, .062, .022))), (.055, .005, .004))
            finish(g, m, col, g.num(wet, g.num(rust, .42, .9), .3), g.math("MULTIPLY", g.math("SUBTRACT", 1.0, rust), .9), 0.0, fine, .7, .003, .04)
        elif m.name == "sac":  # skin stretched thin over something alive
            veins = g.step(g.crack(20, .9), .05, .0)
            dark = g.step(g.noise(17, 3), .48, .60)  # what's inside
            glow = g.math("MULTIPLY", g.num(dark, .20, .015), g.math("SUBTRACT", 1.0, g.math("MULTIPLY", veins, .8)))
            col = g.mix(veins, g.mix(dark, (.36, .27, .15), (.10, .045, .030)), (.13, .018, .015))
            finish(g, m, col, .13, 0.0, glow, g.math("ADD", g.math("MULTIPLY", veins, .5), g.math("MULTIPLY", g.noise(30, 4), .25)), .6, .004, .05)
        elif m.name == "black":  # neither flesh nor cloth
            fib = g.noise(30, 8, .68, (1, 1, .22))
            col = g.mix(g.step(fib, .42, .68), (.0035, .0035, .0045), (.020, .021, .027))
            finish(g, m, col, g.num(g.step(fib, .4, .65), .62, .24), 0.0, 0.0, fib, 1.0, .010)
        elif m.name == "shroud":
            wv = g.n("ShaderNodeTexChecker", {"Vector": g.pos.outputs["Position"], "Scale": 420.0}).outputs[1]
            col = g.mix(g.step(g.noise(8, 7, .65), .36, .64), (.30, .27, .22), (.115, .092, .066))
            col = g.mix(g.step(g.math("ADD", g.math("MULTIPLY", g.noise(6, 5), .6), g.math("MULTIPLY", g.noise(26, 5, .6, (1, 1, .16)), .42)), .52, .60), col, (.075, .009, .007))
            finish(g, m, col, .92, 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", wv, .25), g.math("MULTIPLY", g.noise(30, 5), .5)), .5, .002)
        elif m.name == "hide":  # tanned, and not from an animal
            fine = g.noise(50, 8, .7)
            col = g.mix(g.step(g.noise(7, 6), .38, .62), (.20, .115, .066), (.105, .050, .030))
            col = g.mix(g.step(g.math("ADD", g.math("MULTIPLY", g.noise(5, 5), .6), g.math("MULTIPLY", g.noise(24, 5, .6, (1, 1, .16)), .42)), .48, .56), col, (.060, .006, .004))
            cr = g.step(g.crack(26), .03, .0)
            finish(g, m, g.mix(cr, col, (.03, .010, .007)), .55, 0.0, 0.0, g.math("SUBTRACT", fine, g.math("MULTIPLY", cr, .5)), .8, .003)
        elif m.name == "porcelain":
            chip = g.step(g.noise(20, 7, .7), .58, .62)
            col = g.mix(chip, g.mix(g.step(g.noise(12, 5), .5, .7), (.20, .085, .045), (.075, .028, .016)), (.36, .32, .27))
            finish(g, m, col, g.num(chip, .12, .85), 0.0, 0.0, g.math("SUBTRACT", .5, g.math("MULTIPLY", chip, .4)), .5, .002, .03)
        elif m.name == "copper":
            g1 = g.step(g.noise(30, 6), .50, .62)
            finish(g, m, g.mix(g1, (.46, .16, .065), (.07, .16, .12)), g.num(g1, .30, .8), g.num(g1, .95, .1), 0.0, g.noise(80, 5), .4, .001, .03)
        elif m.name == "plastic":
            g1 = g.step(g.noise(14, 7, .7), .46, .60)
            finish(g, m, g.mix(g1, (.17, .165, .15), (.035, .028, .022)), .5, 0.0, 0.0, g.noise(40, 6), .5, .003, .03)
        elif m.name == "rubber":
            cut = g.step(g.noise(18, 6, .7), .62, .66)
            finish(g, m, g.mix(cut, (.012, .012, .013), (.36, .13, .045)), g.num(cut, .5, .3), g.math("MULTIPLY", cut, .9), 0.0, g.noise(40, 5), .5, .002, .03)
        elif m.name == "light":
            finish(g, m, (.9, .9, .9), .5, 0.0, 1.0, 0.5, 0.0, .001, .01)
        else:
            wv = g.n("ShaderNodeTexChecker", {"Vector": g.pos.outputs["Position"], "Scale": 420.0}).outputs[1]
            col = g.mix(g.step(g.noise(9, 6), .4, .62), (.115, .094, .064), (.055, .044, .030))
            col = g.mix(g.step(g.noise(7, 6, .65), .53, .62), col, (.060, .007, .005))
            finish(g, m, col, .93, 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", wv, .3), g.math("MULTIPLY", g.noise(30, 5), .5)), .5, .002)

    scene.render.engine = "CYCLES"
    scene.cycles.samples = 12
    scene.render.bake.margin = 12
    scene.view_settings.view_transform = "Standard"
    SIZE = 2048
    for o in scene.objects: o.hide_render = o is not ob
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
