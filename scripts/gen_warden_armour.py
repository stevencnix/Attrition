"""Builds the Warden's armour (Models/warden_armour.obj and its textures), fitted to the body it's worn on.

    blender -b -P scripts/gen_warden_armour.py -- <body LOD0 .obj from the game's demolition bundle> <out folder>

The body isn't ours, so it isn't in the repo. Any exporter that flips X (UnityPy does) gives the right one.
The .obj written is in Unity's own space (left handed, Y up, facing +Z, metres), one object per plate, named
<plate>@<bone>, with the materials "steel" (painted plate), "dark" (rubber and webbing) and "glow". Source/BossLook.cs reads it.
"""
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

body_path, out = sys.argv[sys.argv.index("--") + 1:][:2]
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.wm.obj_import(filepath=body_path)
body = bpy.context.selected_objects[0]
verts = [body.matrix_world @ v.co for v in body.data.vertices]
tree = BVHTree.FromPolygons(verts, [tuple(p.vertices) for p in body.data.polygons])
MATS = ("steel", "dark", "glow")
parts = {}  # name -> (verts, faces, mats), Blender space: facing -Y, Z up, its left at +X


def add(name, v, f, mat):
    V, F, M = parts.setdefault(name, ([], [], []))
    n = len(V)
    V.extend(Vector(p) for p in v)
    F.extend(tuple(i + n for i in q) for q in f)
    M.extend([mat] * len(f))


def slab(grid, thick, centre):
    """A grid of points (rows of columns) as a plate with a thickness, outward from centre(row)."""
    R, C = len(grid), len(grid[0])
    v = [p for row in grid for p in row]
    back = []
    for r, row in enumerate(grid):
        for p in row:
            d = p - centre(r)
            back.append(p - d.normalized() * thick)
    v += back
    n, f = R * C, []
    at = lambda r, c: r * C + c
    for r in range(R - 1):
        for c in range(C - 1):
            q = (at(r, c), at(r, c + 1), at(r + 1, c + 1), at(r + 1, c))
            f += [q, tuple(i + n for i in q[::-1])]
    rim = [at(0, c) for c in range(C)] + [at(r, C - 1) for r in range(1, R)] + \
          [at(R - 1, c) for c in range(C - 2, -1, -1)] + [at(r, 0) for r in range(R - 2, 0, -1)]
    for i, a in enumerate(rim):
        b = rim[(i + 1) % len(rim)]
        f.append((b, a, a + n, b + n))
    return v, f


def shell(name, a, b, front, half, rows=5, cols=15, off=0.02, thick=0.012, flare=0.0, reach=0.45, mat="steel",
          span=(0.0, 1.0), ridge=0.0, point=0.0, limit=None, bump=0.0):
    """A plate round the line a-b, over the body's own shape: rays in from outside find the skin."""
    a, b, front = Vector(a), Vector(b), Vector(front)
    axis = (b - a).normalized()
    front = (front - axis * front.dot(axis)).normalized()
    side = axis.cross(front)
    rad = np.zeros((rows, cols))
    for r in range(rows):
        t = span[0] + (span[1] - span[0]) * r / (rows - 1)
        o = a.lerp(b, t)
        for c in range(cols):
            th = math.radians(half) * (2 * c / (cols - 1) - 1)
            d = front * math.cos(th) + side * math.sin(th)
            hit = tree.ray_cast(o + d * reach, -d, reach)
            rad[r, c] = (hit[0] - o).length if hit[0] else 0.06
    if limit:
        rad = np.minimum(rad, limit)
    # A plate bridges the hollows: take the local maximum, then smooth it.
    p = np.pad(rad, 2, mode="edge")
    rad = np.max([p[i:i + rows, j:j + cols] for i in range(1, 4) for j in range(5)], axis=0)
    for _ in range(3):
        p = np.pad(rad, 1, mode="edge")
        rad = (p[:-2, 1:-1] + p[2:, 1:-1] + p[1:-1, :-2] + p[1:-1, 2:] + 2 * p[1:-1, 1:-1]) / 6
    grid = []
    for r in range(rows):
        k = r / (rows - 1)
        o = a.lerp(b, span[0] + (span[1] - span[0]) * k)
        row = []
        for c in range(cols):
            u = 2 * c / (cols - 1) - 1
            th = math.radians(half) * u
            d = front * math.cos(th) + side * math.sin(th)
            m = rad[r, c] + off + flare * k + ridge * max(0.0, 1 - abs(u) * 3.5) + bump * math.sin(math.pi * k)
            row.append(o + d * m + axis * point * k * max(0.0, 1 - abs(u) * 1.6))
        grid.append(row)
    mid = lambda r: a.lerp(b, span[0] + (span[1] - span[0]) * r / (rows - 1))
    v, f = slab(grid, thick, mid)
    add(name, v, f, mat)
    return grid


def spike(name, at, way, length, width, bend=None, seg=8, rings=6, mat="steel"):
    """A cone from at, along way, curving towards bend."""
    at, way = Vector(at), Vector(way).normalized()
    v, f, p, d = [], [], at.copy(), way.copy()
    for i in range(rings):
        k = i / rings
        x = d.orthogonal().normalized() if i == 0 else (x - d * x.dot(d)).normalized()
        y = d.cross(x)
        w = width * (1 - k) ** 0.8
        v += [p + (x * math.cos(2 * math.pi * j / seg) + y * math.sin(2 * math.pi * j / seg)) * w for j in range(seg)]
        p = p + d * (length / rings)
        if bend:
            d = (d + Vector(bend) / rings).normalized()
    v.append(p)
    for i in range(rings - 1):
        for j in range(seg):
            f.append((i * seg + j, i * seg + (j + 1) % seg, (i + 1) * seg + (j + 1) % seg, (i + 1) * seg + j))
    f += [((rings - 1) * seg + j, (rings - 1) * seg + (j + 1) % seg, rings * seg) for j in range(seg)]
    add(name, v, f, mat)


def box(name, at, size, x=(1, 0, 0), y=(0, 1, 0), mat="steel", taper=0.88):
    """A box with its edges taken off. y is the way its back faces; its front is a little smaller."""
    at, x, y = Vector(at), Vector(x).normalized(), Vector(y)
    y = (y - x * y.dot(x)).normalized()
    z = x.cross(y)
    w, d, h = (s / 2 for s in size)
    c = min(w, h) * .22
    ring = [(-w + c, -h), (w - c, -h), (w, -h + c), (w, h - c), (w - c, h), (-w + c, h), (-w, h - c), (-w, -h + c)]
    lay = [(d, 1), (-d * .7, 1), (-d, taper)]
    v = [at + x * (a * k) + z * (b * k) + y * e for e, k in lay for a, b in ring]
    f = [(i * 8 + j, i * 8 + (j + 1) % 8, i * 8 + 8 + (j + 1) % 8, i * 8 + 8 + j) for i in range(2) for j in range(8)]
    add(name, v, f + [tuple(range(7, -1, -1)), tuple(range(16, 24))], mat)


def tube(name, at, way, length, r0, r1=None, seg=16, mat="dark"):
    """A closed cylinder from at, along way."""
    at, way = Vector(at), Vector(way).normalized()
    r1 = r0 if r1 is None else r1
    x = way.orthogonal().normalized()
    y = way.cross(x)
    v = [at + way * t + (x * math.cos(2 * math.pi * j / seg) + y * math.sin(2 * math.pi * j / seg)) * r
         for t, r in ((0, r0), (length * .92, r1), (length, r1 * .86)) for j in range(seg)]
    f = [(i * seg + j, i * seg + (j + 1) % seg, (i + 1) * seg + (j + 1) % seg, (i + 1) * seg + j) for i in range(2) for j in range(seg)]
    add(name, v, f + [tuple(range(seg - 1, -1, -1)), tuple(range(2 * seg, 3 * seg))], mat)


def helm():
    """A ballistic helmet with night vision pushed up, over a gas mask with lit lenses."""
    n, cols, cy = "helm@Head", 33, .04
    ths = [2 * math.pi * j / (cols - 1) - math.pi for j in range(cols)]  # 0 is the front
    def rim(th):  # high over the brow, down over the ears and the neck
        return 1.742 - .10 * max(0.0, min(1.0, (abs(th) - .75) / .55))
    grid = []
    for k, s in ((0, 1.05), (.04, 1.03), (.3, 1.02), (.55, .97), (.75, .84), (.9, .6), (.98, .3), (1, .04)):
        grid.append([Vector((math.sin(t) * .142 * s, cy - math.cos(t) * .172 * s, rim(t) + (1.895 - rim(t)) * k)) for t in ths])
    v, f = slab(grid, .014, lambda r: Vector((0, cy, 1.74)))
    add(n, v, f, "steel")
    # Mask: rubber over the face, out to a snout.
    face = []
    for z, s, snout in ((1.535, .84, .0), (1.565, .95, .02), (1.60, 1.0, .035), (1.64, 1.0, .03), (1.68, 1.0, .01), (1.72, 1.0, 0), (1.755, .98, 0)):
        face.append([Vector((math.sin(t) * .124 * s, cy - math.cos(t) * .150 * s - snout * max(0, math.cos(t)) ** 6, z)) for t in np.linspace(-1.75, 1.75, 23)])
    v, f = slab(face, .01, lambda r: Vector((0, cy, face[r][0].z)))
    add(n, v, f, "dark")
    for s in (1, -1):
        out = Vector((s * .42, -1, .02))
        eye = Vector((s * .05, -.088, 1.695))
        tube(n, eye, out, .032, .036, .033, 20)
        tube(n, eye + out.normalized() * .026, out, .009, .028, .027, 20, "glow")
        tube(n, (s * .05, -.10, 1.60), (s * .75, -1, -.25), .075, .034, .036, 18, "steel")  # filters
        tube(n, Vector((s * .05, -.10, 1.60)) + Vector((s * .75, -1, -.25)).normalized() * .07, (s * .75, -1, -.25), .014, .03, .027, 18)
        tube(n, (s * .128, .045, 1.685), (s, 0, 0), .036, .046, .04, 18)  # ear cups
        tube(n, (s * .165, .03, 1.70), (-s * .25, -1, -.35), .13, .005, .005, 6)  # microphone
        box(n, (s * .146, .02, 1.775), (.012, .11, .02), mat="dark")  # rail
    tube(n, (0, -.135, 1.60), (0, -1, -.2), .035, .026, .022, 16)
    box(n, (0, -.142, 1.80), (.05, .03, .06), mat="dark")
    for x, a in ((-.072, -.16), (-.026, 0), (.026, 0), (.072, .16)):  # four tubes, swung up
        tube(n, (x, -.145, 1.825), (a, -.62, 1), .095, .021, .025, 16)
        tube(n, Vector((x, -.145, 1.825)) + Vector((a, -.62, 1)).normalized() * .09, (a, -.62, 1), .009, .019, .018, 16, "glow")
    box(n, (0, -.158, 1.835), (.15, .022, .03), mat="dark")


def torso():
    chest, belly = "chest@Spine3", "belly@Spine1"
    front = dict(limit=.30, ridge=0, point=0)
    shell(chest, (0, 0, 1.135), (0, 0, 1.52), (0, -1, 0), 84, rows=10, cols=25, off=.010, thick=.02, mat="dark", **front)  # the carrier
    shell(chest, (0, 0, 1.175), (0, 0, 1.505), (0, -1, 0), 47, rows=9, cols=19, off=.034, thick=.024, **front)  # its plate
    shell(chest, (0, 0, 1.30), (0, 0, 1.475), (0, -1, 0), 30, rows=6, cols=13, off=.056, thick=.022, **front)   # and one over the heart
    for s in (1, -1):
        shell(chest, (0, 0, 1.16), (0, 0, 1.38), (s * .9, -.42, 0), 22, rows=6, cols=9, off=.032, thick=.02, limit=.30)  # sides
        box(chest, (s * .125, -.06, 1.545), (.075, .30, .03), y=(0, 1, .25), mat="dark")  # straps
        tube(chest, (s * .145, -.335, 1.44), (0, 0, -1), .085, .012, .012, 10, "glow")  # light sticks
        box(chest, (s * .145, -.325, 1.45), (.04, .02, .02), mat="dark")
    for i in range(4):  # magazines across the plate
        x = -.135 + i * .09
        box(chest, (x, -.345 + abs(x) * .22, 1.215), (.078, .07, .125), x=(1, x * 1.6, 0))
        box(chest, (x, -.352 + abs(x) * .22, 1.268), (.082, .074, .035), x=(1, x * 1.6, 0), mat="dark")
    # A collar to the chin, open at the back.
    col = [[Vector((math.sin(t) * (.175 + .02 * k), .02 - math.cos(t) * (.195 + .035 * k), 1.485 + .075 * k + .02 * abs(math.sin(t)))) for t in np.linspace(-1.9, 1.9, 25)] for k in (0, .5, 1)]
    v, f = slab(col, .018, lambda r: Vector((0, .02, 1.5)))
    add(chest, v, f, "steel")
    for s, h in ((1, .62), (-1, .48)):  # whip aerials off the radio
        tube(chest, (s * .15, .20, 1.48), (0, 0, 1), .10, .014, .012, 10)
        spike(chest, (s * .15, .20, 1.57), (s * .12, .10, 1), h, .006, bend=(s * .1, .25, 0), seg=6, rings=8, mat="dark")
    shell(belly, (0, 0, .985), (0, 0, 1.13), (0, -1, 0), 70, rows=5, cols=19, off=.024, thick=.02, limit=.3)
    for i, w in ((-1, .10), (0, .13), (1, .10)):
        box(belly, (i * .135, -.285 + abs(i) * .035, 1.05), (w, .075, .10), x=(1, i * .45, 0), mat="dark")
    shell("hips@Hips", (0, 0, .985), (0, 0, .80), (0, -1, 0), 34, rows=6, cols=11, off=.035, thick=.02, flare=.015, limit=.215)


def limbs():
    for s, w in ((1, "Left"), (-1, "Right")):
        arm = f"shoulder{w}@{w}Arm"
        sh, el, ha = Vector((s * .17, .07, 1.47)), Vector((s * .357, .07, 1.283)), Vector((s * .555, .07, 1.085))
        up, fr = Vector((s * .75, 0, .75)), Vector((0, -1, 0))
        for i, (t0, t1, size, half, mat) in enumerate(((-.12, .62, .150, 92, "dark"), (-.06, .34, .172, 78, "steel"), (.30, .66, .160, 70, "steel"))):
            o, e, grid = sh.lerp(el, t0), sh.lerp(el, t1), []
            for r in range(6):
                t = r / 5
                rr = size * (.80 + .20 * math.sin(math.pi * .5 * min(1, t * 1.8))) if i < 2 else size
                grid.append([o.lerp(e, t) + (up * math.cos(a) * .95 + fr * math.sin(a)) * rr for a in np.radians(np.linspace(-half, half, 15))])
            v, f = slab(grid, .02, lambda r, o=o, e=e: o.lerp(e, r / 5))
            add(arm, v, f, mat)
        fore = f"forearm{w}@{w}ForeArmRoll"
        shell(fore, el, ha, (s * .7, -.5, .7), 105, rows=7, cols=17, off=.008, thick=.012, mat="dark", span=(.10, .92), reach=.13, limit=.085)
        shell(fore, el, ha, (s * .7, -.5, .7), 62, rows=7, cols=13, off=.024, thick=.016, span=(.18, .86), reach=.13, limit=.085)
        hip, knee, foot = Vector((s * .10, .0, .97)), Vector((s * .134, -.025, .547)), Vector((s * .18, .025, .115))
        thigh = f"thigh{w}@{w}UpLeg"
        shell(thigh, hip, knee, (s * .45, -1, 0), 62, rows=8, cols=15, off=.018, thick=.018, span=(.24, .80), reach=.2, limit=.128)
        box(thigh, (s * .235, -.02, .74), (.06, .10, .17), mat="dark")  # a drop pouch
        shin = f"shin{w}@{w}Leg"
        shell(shin, knee, foot, (s * .15, -1, 0), 70, rows=8, cols=15, off=.014, thick=.016, span=(.16, .90), reach=.16, limit=.098)
        pad = [[knee + Vector((math.sin(a) * .085 * c, -.06 - math.cos(a) * .075 * c, z)) for a in np.linspace(-1.4, 1.4, 13)] for z, c in ((-.085, .75), (-.05, 1), (0, 1.12), (.05, 1), (.085, .75))]
        v, f = slab(pad, .018, lambda r: knee)
        add(shin, v, f, "dark")


helm(); torso(); limbs()

# ---- Out ----
os.makedirs(out, exist_ok=True)
lines, nv, nt, nn, tris = ["# Attrition: the Warden's armour. Made by scripts/gen_warden_armour.py"], 1, 1, 1, 0
for name, (V, F, M) in parts.items():
    me = bpy.data.meshes.new(name)
    me.from_pydata(V, [], F)
    import bmesh
    for m in MATS:
        me.materials.append(bpy.data.materials.get(m) or bpy.data.materials.new(m))
    for p, m in zip(me.polygons, M):
        p.material_index = MATS.index(m)
    bm = bmesh.new(); bm.from_mesh(me)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bmesh.ops.triangulate(bm, faces=bm.faces)
    bm.to_mesh(me); bm.free()
    for p in me.polygons:
        p.use_smooth = True
    me.set_sharp_from_angle(angle=math.radians(42))
    lines.append(f"o {name}")
    nor = [n.vector.copy() for n in me.corner_normals]
    seen, tri = {}, {i: [] for i in range(len(MATS))}
    for p in me.polygons:
        ax = max(range(3), key=lambda i: abs(p.normal[i]))
        corner = []
        for li in p.loop_indices:
            c = me.vertices[me.loops[li].vertex_index].co
            uv = [(c.y, c.z), (c.x, c.z), (c.x, c.y)][ax]
            n = nor[li]
            key = (round(-c.x, 5), round(c.z, 5), round(-c.y, 5), round(uv[0] * 2.5, 4), round(uv[1] * 2.5, 4), round(-n.x, 3), round(n.z, 3), round(-n.y, 3))
            if key not in seen:
                seen[key] = nv + len(seen)
            corner.append(seen[key])
        tri[p.material_index].append(corner[::-1])  # the mirror turned it round
    for k in seen: lines.append("v %.4f %.4f %.4f" % k[:3])
    for k in seen: lines.append("vt %.3f %.3f" % k[3:5])
    for k in seen: lines.append("vn %.3f %.3f %.3f" % k[5:])
    nv += len(seen)
    for i, m in enumerate(MATS):
        if tri[i]:
            lines.append(f"usemtl {m}")
            lines += ["f " + " ".join(f"{a}/{a}/{a}" for a in t) for t in tri[i]]
            tris += len(tri[i])
open(os.path.join(out, "warden_armour.obj"), "w").write("\n".join(lines) + "\n")
print("ARMOUR", len(parts), "plates", nv - 1, "vertices", tris, "triangles")

# Olive paint over steel, faded camouflage, chipped and rusting. Tiles.
N = 512
rng = np.random.default_rng(11)
fx, fy = np.meshgrid(np.fft.fftfreq(N) * N, np.fft.fftfreq(N) * N)
def noise(power, lo=1, sx=1.0, sy=1.0):
    f = np.sqrt((fx * sx) ** 2 + (fy * sy) ** 2)
    a = np.where(f >= lo, 1 / np.maximum(f, 1) ** power, 0)
    n = np.real(np.fft.ifft2(np.fft.fft2(rng.standard_normal((N, N))) * a))
    return (n - n.mean()) / n.std()
step = lambda x, a, b: np.clip((x - a) / (b - a), 0, 1)
rust = step(noise(1.15, 5) + .5 * noise(.6, 30), 1.5, 2.6) * .85
scratch = step(np.maximum(noise(.35, 40, 12, 1), noise(.35, 40, 1, 12)), 2.3, 3.2) * (1 - rust * .7)
dent = noise(1.9, 4)
blot = lambda t: step(noise(2.2, 3), t, t + .12)[..., None]
paint = np.array([.105, .112, .058])
for c, t in (([.052, .060, .034], .45), ([.135, .105, .062], .75), ([.022, .022, .019], 1.25)):
    b = blot(t)
    paint = paint * (1 - b) + np.array(c) * b
base = paint * (1 + .13 * noise(1.1, 2)[..., None])
col = base * (1 - rust[..., None]) + np.array([.16, .055, .022]) * (1 + .3 * noise(.9, 10)[..., None]) * rust[..., None]
col = col * (1 - scratch[..., None]) + .32 * scratch[..., None]
h = dent * .12 + rust * noise(.7, 40) * .12 - scratch * .25
gx, gy = (np.roll(h, 1, 1) - np.roll(h, -1, 1)) * .9, (np.roll(h, 1, 0) - np.roll(h, -1, 0)) * .9
ln = np.sqrt(gx ** 2 + gy ** 2 + 1)
nrm = np.stack([gx / ln, gy / ln, 1 / ln], -1) * .5 + .5
rmo = np.stack([np.clip(.68 + .2 * rust - .3 * scratch, 0, 1), np.clip(.04 + .85 * scratch, 0, 1), np.ones((N, N))], -1)
def save(name, rgb, srgb):
    a = np.ones((N, N, 4), np.float32); a[..., :3] = np.clip(rgb, 0, 1)
    im = bpy.data.images.new(name, N, N, alpha=False)
    im.colorspace_settings.name = "sRGB" if srgb else "Non-Color"
    if srgb: a[..., :3] = np.where(a[..., :3] < .0031308, a[..., :3] * 12.92, 1.055 * a[..., :3] ** (1 / 2.4) - .055)
    im.pixels.foreach_set(a.ravel()); im.filepath_raw = os.path.join(out, name + ".png"); im.file_format = "PNG"; im.save()
save("warden_steel", col, True); save("warden_steel_n", nrm, False); save("warden_steel_rmo", rmo, False)
