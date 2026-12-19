"""Sculpts what the Warden has become (Models/warden.obj and its textures), fitted to the game's soldier zombie.

    blender -b -P scripts/gen_warden.py -- <soldier LOD0 .obj from the game's bundle> <out folder>

The soldier isn't ours, so it isn't in the repo. Any exporter that flips X (UnityPy does) gives the right one.
The .obj written is in the soldier mesh's own space, one object per piece, named <piece>@<bone>, all on one
baked texture set: colour, normal, rmo (roughness, metal, occlusion) and glow. Source/BossLook.cs reads them.
"""
import math
import os
import random
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector, noise
from mathutils.bvhtree import BVHTree

body_path, out = sys.argv[sys.argv.index("--") + 1:][:2]
os.makedirs(out, exist_ok=True)
random.seed(7)
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
bpy.ops.wm.obj_import(filepath=body_path)
body = bpy.context.selected_objects[0]
# Stand it up: facing -Y, Z up, its left at +X.
body.data.transform(Matrix.Rotation(-math.pi / 2, 4, "X") @ body.matrix_world)
body.matrix_world = Matrix()
tree = BVHTree.FromPolygons([v.co.copy() for v in body.data.vertices], [tuple(p.vertices) for p in body.data.polygons])
body.hide_render = True

BONES, pieces = [], []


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
    o.data.materials.append(bpy.data.materials.get(mat) or bpy.data.materials.new(mat))
    for p in o.data.polygons:
        p.use_smooth = True
    key = f"{name}@{bone}"
    if key not in BONES:
        BONES.append(key)
    a = o.data.attributes.new("piece", "INT", "FACE")
    a.data.foreach_set("value", [BONES.index(key)] * len(o.data.polygons))
    pieces.append(o)
    return o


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


def rag(name, bone, at, along, length, width, push, seed):
    """A strip of torn uniform, hanging."""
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
            ok.append(t < .50 + .62 * (.5 + rnd((u * 7, seed, 0), 1.3, seed)) and abs(u) < .5 - .10 * t + .12 * rnd((0, t * 5, seed), 1, seed) and not (t > .3 and rnd((u * 4, t * 3.2, seed), 1.6) > .33))
    f = [(i, i + 1, i + C + 1, i + C) for r in range(R - 1) for c in range(C - 1) for i in [r * C + c] if ok[i] and ok[i + 1] and ok[i + C] and ok[i + C + 1]]
    o = make(v, f)
    bm = bmesh.new(); bm.from_mesh(o.data)
    bmesh.ops.delete(bm, geom=[x for x in bm.verts if not x.link_faces], context="VERTS")
    one_sheet(bm)
    bm.to_mesh(o.data); bm.free()
    return keep(cook(o, ("SMOOTH", dict(factor=.5, iterations=6)), ("SOLIDIFY", dict(thickness=.005, offset=0))), name, bone, "cloth", 420)


# ---- What it has become ----

# Growth: out of its left shoulder, over its back, down its arm.
hump = blob("growth", "Spine3", [(.13, .10, 1.50, .105), (.19, .15, 1.53, .10), (.08, .20, 1.57, .115), (-.02, .24, 1.56, .10), (-.10, .20, 1.51, .08),
            (.17, .26, 1.46, .11), (.07, .33, 1.50, .11), (-.05, .35, 1.44, .10), (.12, .38, 1.36, .10), (-.12, .33, 1.35, .075), (.02, .43, 1.36, .10),
            (.16, .25, 1.30, .08), (.03, .42, 1.24, .08), (.10, .03, 1.58, .06), (.07, .08, 1.64, .05), (.15, -.04, 1.45, .06), (.16, -.09, 1.38, .045)], 5200, seed=1)
arm = blob("growthArm", "LeftArm", [(.19, .07, 1.47, .115), (.235, .075, 1.44, .12), (.28, .07, 1.38, .112), (.325, .075, 1.325, .10), (.30, .13, 1.40, .07), (.25, -.01, 1.40, .065)], 2200, seed=2)
fore = blob("growthForearm", "LeftForeArm", [(.35, .07, 1.29, .098), (.39, .075, 1.25, .108), (.435, .07, 1.20, .112), (.475, .07, 1.16, .10), (.515, .07, 1.12, .078), (.42, .14, 1.24, .065), (.46, .01, 1.22, .055)], 2400, seed=3)
blob("heart", "Spine3", [(.015, -.125, 1.35, .05), (-.02, -.115, 1.395, .042), (.03, -.12, 1.30, .04)], 500, rough=.012, seed=4, mat="ember")
blob("growthNeck", "Neck", [(.055, .06, 1.63, .05), (.07, .09, 1.68, .042), (.04, .12, 1.64, .05)], 450, rough=.012, seed=5)

# Where it is soft, it is lit: pustules, the biggest on its back.
for name, bone, o, spots in (
        ("growth", "Spine3", hump, [((.03, 1, .25), .064), ((.30, 1, .05), .055), ((-.28, 1, .12), .05), ((.12, 1, -.55), .052), ((.55, .7, .35), .045), ((-.08, 1, -.28), .042), ((-.42, .9, -.2), .036), ((.42, 1, -.4), .04), ((.1, .5, 1), .038), ((.75, .3, .6), .032)]),
        ("growthArm", "LeftArm", arm, [((.7, .5, .7), .040), ((.8, -.5, .5), .034), ((.5, -.9, .1), .022), ((.2, 1, 0), .034)]),
        ("growthForearm", "LeftForeArm", fore, [((.7, -.4, .7), .032), ((.3, 1, .2), .036), ((.2, -1, .1), .026)])):
    t, c = skin(o), sum((v.co for v in o.data.vertices), Vector()) / len(o.data.vertices)
    for i, (d, r) in enumerate(spots):
        d = Vector(d).normalized()
        hit = t.ray_cast(c + d * .8, -d, .8)[0]
        if hit:
            at = hit - d * r * .42
            blob(name, bone, [(*at, r), (*(at + Vector((r * .5, 0, -r * .5))), r * .62)], 230, rough=.006, seed=9 + i, voxel=r / 6, mat="ember")

# Bone, through the skin.
for i, (at, way, ln, w, bend) in enumerate((
        ((.20, .14, 1.59), (.55, .15, 1), .36, .034, (-.5, .1, .5)), ((.11, .21, 1.65), (.2, .35, 1), .42, .036, (-.3, -.35, .5)),
        ((.00, .26, 1.63), (-.12, .5, 1), .33, .031, (.1, -.4, .5)), ((.16, .31, 1.54), (.45, .8, .9), .30, .032, (0, -.3, 1)),
        ((.04, .40, 1.53), (.05, 1, .7), .27, .030, (0, -.2, 1)), ((-.09, .27, 1.57), (-.5, .5, 1), .22, .025, (.2, 0, .4)),
        ((.25, .10, 1.54), (1, .0, .8), .20, .026, (-.5, 0, .9)))):
    horn("spines", "Spine3", at, way, ln, w, bend, seed=i * 2.1)
for i in range(4):  # ribs, opened from inside
    for s in (1, -1):
        z = 1.425 - i * .052
        left = s > 0
        horn("ribs", "Spine3", ((.066 if left else -.035) + .008 * i, -.115, z + (0 if left else .02)), ((.25 if left else .1), -1, .18 - .1 * i), (.19 if left else .085) - .012 * i + .02 * random.random(), .0135,
             ((1.6 if left else 1.1), (.35 if left else .1), -.3), seg=7, rings=10, flat=.7, seed=i + s, blunt=.25)
horn("elbow", "LeftForeArm", (.35, .12, 1.31), (-.25, .8, 1), .40, .034, (.1, .5, .4), flat=.55, seed=4)
horn("elbow", "LeftForeArm", (.40, .14, 1.28), (.2, 1, .7), .20, .022, (0, .2, .5), seed=6)
horn("blade", "LeftForeArmRoll", (.50, .03, 1.15), (.72, -.28, -.75), .46, .034, (-.35, -.25, -.4), flat=.38, rings=14, seed=8)
horn("blade", "LeftForeArmRoll", (.515, .09, 1.14), (.8, .12, -.6), .34, .026, (-.45, .0, -.5), flat=.45, rings=12, seed=3)
horn("blade", "LeftForeArmRoll", (.48, .12, 1.19), (.7, .6, -.2), .18, .02, (0, 0, -.5), seed=2)
horn("growthArm", "LeftArm", (.30, .09, 1.47), (.6, .2, 1), .24, .028, (-.3, 0, .6), seed=1)

# What's left of the plates: its right side and its front. Its left side tore out of them, its back was never covered.
wound = Vector((.02, -.16, 1.34))
gone = lambda p: ((p.x - wound.x) / 1.0) ** 2 + ((p.z - wound.z) / 1.75) ** 2 < (.068 + .03 * rnd(p, 13, 2)) ** 2 and p.y < -.03
plate("chest", "Spine3", (0, .03, 1.16), (0, .03, 1.52), (-.42, -1, 0), 62, off=.022, thick=.022, cut=lambda p: gone(p) or p.x > .055 + .05 * rnd(p, 12, 5), dents=9, tris=2400, seed=1, limit=.25)
plate("chest", "Spine3", (0, .03, 1.30), (0, .03, 1.475), (-.75, -1, 0), 30, off=.048, thick=.018, cut=gone, dents=5, tris=800, seed=6, limit=.25)
plate("chest", "Spine3", (0, .03, 1.15), (0, .03, 1.35), (.85, -.75, 0), 34, off=.024, thick=.018, cut=gone, rag=.05, tris=1000, seed=3, limit=.25)
plate("belly", "Spine1", (0, .02, 1.02), (0, .02, 1.17), (-.35, -1, 0), 60, off=.020, thick=.016, rag=.035, dents=6, tris=1000, seed=4, cut=lambda p: p.x > .02 + .05 * rnd(p, 10, 1), limit=.27)
plate("groin", "Hips", (0, .02, 1.02), (0, .02, .72), (0, -1, 0), 33, off=.03, thick=.014, rag=.045, dents=5, tris=900, seed=5, flare=.015)
sh, el, ha = Vector((-.17, .07, 1.47)), Vector((-.357, .07, 1.283)), Vector((-.555, .07, 1.085))
for i, (t0, t1, r) in enumerate(((.22, .78, .128), (.0, .55, .142), (-.28, .28, .150))):
    plate("shoulder", "RightArm", sh.lerp(el, t0), sh.lerp(el, t1), (-.75, -.25, .75), 88 - 6 * i, radius=r, off=0, thick=.017, rag=.03, dents=6, tris=1000, seed=11 + i, flare=.03, bulge=.012)
plate("forearm", "RightForeArmRoll", el.lerp(ha, .12), el.lerp(ha, .86), (-.7, -.5, .7), 96, off=.02, thick=.013, reach=.14, limit=.085, tris=1100, seed=15, flare=.01)
for s, w in ((1, "Left"), (-1, "Right")):
    hip, knee, foot = Vector((s * .10, .03, .97)), Vector((s * .145, .03, .547)), Vector((s * .185, .05, .115))
    plate("shin" + w, w + "Leg", knee.lerp(foot, -.06), knee.lerp(foot, .86), (s * .15, -1, 0), 78, off=.018, thick=.015, reach=.17, limit=.12, rag=.028, tris=1100, seed=20 + s)
    plate("thigh" + w, w + "UpLeg", hip.lerp(knee, .30), hip.lerp(knee, .84 if s < 0 else .62), (s * .6, -1, 0), 62, off=.018, thick=.015, reach=.2, limit=.14, rag=.04, tris=800, seed=25 + s)
# ---- His face: a skull with the flesh coming off it, sculpted as a distance field ----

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


field("skull", "Head", skull, (-.10, -.13, 1.64), (.10, .045, 1.80), 3200, "face", rough=.0022, seed=2)
field("jawbone", "Jaw", mandible, (-.10, -.12, 1.55), (.10, .04, 1.71), 1500, "face", rough=.0020, seed=6)
for k in range(13):  # teeth: long, crooked, some gone
    t = (k - 6) / 6
    for up in (True, False):
        if (k, up) in ((4, True), (9, False), (1, False)): continue
        w = .034 if up else .031
        at = (w * math.sin(t * 1.45) * 1.05, (-.056 if up else -.046) - (.040 if up else .038) * math.cos(t * 1.45), 1.674 if up else 1.594)
        fang = abs(k - 6) in (3, 4)
        ln = (.030 if fang else .019) * random.uniform(.8, 1.2)
        horn("fangs", "Head" if up else "Jaw", at, (t * .25 + random.uniform(-.15, .15), -.22, -1 if up else 1), ln, .0054 if fang else .0046,
             (0, .35, 0), seg=6, rings=5, flat=.75, seed=k, blunt=.12)
# His mouth: raw and wet, over the soldier's lips, lit only from the back of it.
lips = [(x, tree.ray_cast(Vector((x, -.3, z)), Vector((0, 1, 0)))[0].y, z) for x in (-.034, -.018, 0, .018, .034) for z in (1.612, 1.630, 1.648, 1.664)]
blob("throat", "Head", [(x, y + .011 - .004 * (abs(x) > .02), z, .0150) for x, y, z in lips], 700, rough=.005, seed=12, voxel=.0035, mat="maw")
blob("tongue", "Jaw", [(.004 * math.sin(i * 1.3), -.066 - .0065 * i, 1.618 + .006 * math.sin(i * .9) - .0012 * i * i * .5, .0135 - .0011 * i) for i in range(7)], 320, rough=.003, seed=3, voxel=.003)
for i in range(13):  # sinew, from cheek to jaw: slack, crossed, some of it snapped
    s_ = 1 if i % 2 else -1
    y0, y1 = random.uniform(-.062, -.012), random.uniform(-.060, -.014)
    x0, x1 = (.074 - .30 * max(0, -.03 - y0)), (.067 - .45 * max(0, -.02 - y1))
    a_, b_ = Vector((s_ * x0, y0, 1.694)), Vector((s_ * x1, y1, 1.606 + .25 * max(0, y1 + .03)))
    torn = i in (3, 6, 9)
    way = b_ - a_
    bow = Vector((s_ * random.uniform(-.25, .05), random.uniform(-.25, .25), 0))
    horn("sinew", "Head", a_, way.normalized() - bow * .5, way.length * (random.uniform(.4, .6) if torn else 1.03), random.uniform(.0022, .0052), bow, seg=6, rings=10, mat="flesh", seed=i * 1.3, blunt=.15 if torn else .5)
for i, (at, way, ln, w, bend) in enumerate((  # through the helmet
        ((.085, .02, 1.835), (1, -.35, .9), .17, .019, (-.5, -.4, .6)), ((.060, .09, 1.870), (.7, .3, 1), .15, .017, (-.3, .2, .6)),
        ((.108, .06, 1.775), (1, -.1, .35), .11, .015, (0, -.5, .5)))):
    horn("crown", "Head", at, way, ln, w, bend, seed=i * 1.7)
blob("growthHead", "Head", [(.082, .03, 1.800, .030), (.100, .055, 1.770, .030), (.072, .075, 1.850, .026), (.092, .050, 1.735, .026), (.080, .060, 1.700, .026)], 700, rough=.010, seed=14, voxel=.006)
plate("gorget", "Spine3", (0, .05, 1.46), (0, .05, 1.555), (-.7, -1, 0), 80, radius=.145, off=0, thick=.014, rag=.03, dents=4, tris=900, seed=33, flare=.035)

for i, (bone, at, al, ln, wd, push) in enumerate((
        ("Hips", (.15, -.12, 1.0), (1, .5, 0), .46, .13, (.4, -1, 0)), ("Hips", (-.17, -.08, 1.0), (.8, -.8, 0), .38, .11, (-1, -.5, 0)),
        ("Hips", (.20, .06, 1.0), (0, 1, 0), .52, .14, (1, 0, 0)), ("Hips", (.06, .17, 1.0), (1, 0, 0), .50, .15, (0, 1, 0)),
        ("Hips", (-.12, .17, 1.0), (1, .2, 0), .42, .13, (0, 1, 0)), ("LeftArm", (.22, -.03, 1.36), (1, 0, -.6), .26, .09, (.1, -1, 0)),
        ("LeftArm", (.26, .16, 1.36), (1, 0, -.6), .30, .10, (.1, 1, 0)), ("RightForeArm", (-.40, .07, 1.20), (1, .4, 0), .24, .09, (0, 1, 0)))):
    rag("rags", bone, at, al, ln, wd, push, i * 1.9 + .4)

# ---- One mesh, one sheet of texture ----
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
    elif m.name in ("flesh", "ember", "maw"):
        hot = m.name == "ember"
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
        if m.name == "maw":
            z = g.n("ShaderNodeSeparateXYZ", {0: g.pos.outputs["Position"]}).outputs
            mid = g.math("MULTIPLY", g.step(g.n("ShaderNodeMath", {0: z[0]}, operation="ABSOLUTE").outputs[0], .034, .006), g.step(g.n("ShaderNodeMath", {0: z[2], 1: 1.640}, operation="COMPARE").outputs[0], -1.0, 1.0))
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
    im = bpy.data.images.new("warden_" + what, SIZE, SIZE, alpha=False)
    im.colorspace_settings.name = "sRGB" if what == "col" else "Non-Color"
    for g, e, output, node in outs.values():
        node.image = im; g.t.nodes.active = node; node.select = True
        g.t.links.new(e[what], output.inputs[0])
    bpy.ops.object.bake(type="NORMAL" if what == "n" else "EMIT")
    if what in ("rmo", "glow"): im.scale(1024, 1024)
    jpg = what != "n"
    scene.render.image_settings.file_format = "JPEG" if jpg else "PNG"
    im.filepath_raw = os.path.join(out, f"warden_{what}." + ("jpg" if jpg else "png"))
    im.file_format = "JPEG" if jpg else "PNG"
    im.save(quality=92) if jpg else im.save()

# ---- Out, in the soldier mesh's space: (x, y, z) here is (-x, y, z) there ----
me = ob.data
which = np.zeros(len(me.polygons), int); me.attributes["piece"].data.foreach_get("value", which)
nor, uv = [tuple(n.vector) for n in me.corner_normals], [tuple(u.uv) for u in me.uv_layers.active.data]
lines, n0, tris = ["# Attrition: the Warden. Made by scripts/gen_warden.py"], 1, 0
for k, name in enumerate(BONES):
    seen, tri = {}, []
    for i in np.nonzero(which == k)[0]:
        c = []
        for li in me.polygons[i].loop_indices:
            p, n, t = me.vertices[me.loops[li].vertex_index].co, nor[li], uv[li]
            key = ("%.4f %.4f %.4f" % (-p.x, p.y, p.z), "%.4f %.4f" % t, "%.2f %.2f %.2f" % (-n[0], n[1], n[2]))
            c.append(seen.setdefault(key, n0 + len(seen)))
        if len(set(c)) == 3: tri.append(c[::-1])
    lines.append("o " + name)
    for j, w in enumerate(("v ", "vt ", "vn ")): lines += [w + q[j] for q in seen]
    lines += ["f " + " ".join(f"{a}/{a}/{a}" for a in c) for c in tri]
    n0 += len(seen); tris += len(tri)
open(os.path.join(out, "warden.obj"), "w").write("\n".join(lines) + "\n")
print("WARDEN", len(BONES), "pieces", n0 - 1, "vertices", tris, "triangles")
