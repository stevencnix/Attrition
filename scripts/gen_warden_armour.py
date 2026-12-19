"""Builds the Warden's armour (Models/warden_armour.obj and its textures), fitted to the body it's worn on.

    blender -b -P scripts/gen_warden_armour.py -- <body LOD0 .obj from the game's demolition bundle> <out folder>

The body isn't ours, so it isn't in the repo. Any exporter that flips X (UnityPy does) gives the right one.
The .obj written is in Unity's own space (left handed, Y up, facing +Z, metres), one object per plate, named
<plate>@<bone>, with the materials "steel" and "glow". Source/BossLook.cs reads it.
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


def helm():
    """A closed helm that runs to a keel in front, with a lit slit to look through, and two horns."""
    n, cols = "helm@Head", 33
    prof = [(1.535, 1.04), (1.56, 1.02), (1.62, 1.0), (1.685, 1.0), (1.712, 1.0), (1.76, .99), (1.81, .9), (1.85, .7), (1.875, .4), (1.882, .08)]
    c = Vector((0, 0.04, 0))
    def pt(z, s, th, grow=0.0):
        keel = max(0.0, math.cos(th)) ** 10
        return Vector((math.sin(th) * (0.13 * s + grow), c.y - math.cos(th) * (0.15 * s + grow) - keel * 0.05 * s, z - keel * (0.035 if z < 1.6 else 0)))
    rows = [[pt(z, s, 2 * math.pi * j / (cols - 1) - math.pi) for j in range(cols)] for z, s in prof]
    for lo, hi in ((0, 4), (4, len(rows))):  # below and above the slit
        g = rows[lo:hi]
        if lo == 4:
            g = [[pt(1.712, 1.02, 2 * math.pi * j / (cols - 1) - math.pi, .006) for j in range(cols)]] + g[1:]
        v, f = slab(g, 0.012, lambda r: Vector((0, c.y, g[r][0].z)))
        add(n, v, f, "steel")
    slit = [[pt(z, .95, 2.0 * j / 20 - 1.0) for j in range(21)] for z in (1.68, 1.718)]
    v, f = slab(slit, 0.004, lambda r: Vector((0, c.y, 1.7)))
    add(n, v, f, "glow")
    for j in range(2):  # the slit's back half is shut
        a0, a1 = (1.0, math.pi) if j == 0 else (-math.pi, -1.0)
        g = [[pt(z, .985, a0 + (a1 - a0) * i / 14) for i in range(15)] for z in (1.675, 1.72)]
        v, f = slab(g, 0.01, lambda r: Vector((0, c.y, 1.7)))
        add(n, v, f, "steel")
    for th in (-.5, -.36, -.22, .22, .36, .5):  # breath holes, lit
        g = [[pt(z, 1.015, th + e) for e in (-.028, .028)] for z in (1.585, 1.645)]
        v, f = slab(g, 0.004, lambda r: Vector((0, c.y, 1.61)))
        add(n, v, f, "glow")
    brow = [[pt(1.722 + .03 * k + .022 * abs(j - 12) / 12, 1.03, 2.5 * j / 24 - 1.25, .012 - .008 * k) for j in range(25)] for k in (0, 1)]
    v, f = slab(brow, 0.014, lambda r: Vector((0, c.y, 1.74)))
    add(n, v, f, "steel")
    for s in (1, -1):
        spike(n, (s * .105, .03, 1.79), (s * 1, -.12, .3), .44, .042, bend=(-s * .75, -.45, 1.75), seg=10, rings=12)
        spike(n, (s * .118, .0, 1.665), (s * 1, -.5, -.2), .12, .02, bend=(0, -1, -.6))
    for i, y in enumerate((-.06, .02, .10)):
        spike(n, (0, y, 1.862 - .012 * abs(i - 1)), (0, -.25 + .25 * i, 1), .13 - .02 * abs(i - 1), .016)


def torso():
    chest, belly = "chest@Spine3", "belly@Spine1"
    shell(chest, (0, 0, 1.14), (0, 0, 1.50), (0, -1, 0), 74, rows=12, cols=23, off=.004, thick=.006, mat="glow", limit=.30)
    for i in range(4):
        z = 1.145 + i * .092
        shell(chest, (0, 0, z + .080), (0, 0, z), (0, -1, 0), 80 - 3 * abs(i - 1), rows=5, cols=23, off=.024, thick=.014, flare=.016, ridge=.026, point=.035, limit=.30)
    for s in (1, -1):
        for x, z in ((.075, 1.43), (.075, 1.34), (.15, 1.385)):
            spike(chest, (s * x, -.27, z), (s * .25, -1, .1), .13, .017)
    for i in range(2):
        z = 1.075 - i * .07
        shell(belly, (0, 0, z + .065), (0, 0, z), (0, -1, 0), 72, rows=4, cols=19, off=.028, thick=.012, flare=.014, ridge=.02, point=.03)
    shell("hips@Hips", (0, 0, 1.0), (0, 0, .80), (0, -1, 0), 40, rows=6, cols=13, off=.03, thick=.012, flare=.02, ridge=.02, point=.09, limit=.215)


def limbs():
    for s, w in ((1, "Left"), (-1, "Right")):
        arm = f"pauldron{w}@{w}Arm"
        sh, el, ha = Vector((s * .17, .07, 1.47)), Vector((s * .357, .07, 1.283)), Vector((s * .555, .07, 1.085))
        up = Vector((s * .75, 0, .75))
        for i in range(3):  # overlapping lames down the shoulder
            k = i * .27
            o, e = sh.lerp(el, -.22 + k), sh.lerp(el, .2 + k)
            rows, grid = 6, []
            size = .168 - .018 * i
            ax = (e - o).normalized()
            fr = Vector((0, -1, 0))
            for r in range(rows):
                t = r / (rows - 1)
                rr = size * (.62 + .38 * math.sin(math.pi * .5 * min(1, t * 1.5))) + .012 * t
                row = []
                for c in range(15):
                    th = math.radians(112) * (2 * c / 14 - 1)
                    row.append(o.lerp(e, t) + (up * math.cos(th) + fr * math.sin(th)) * rr)
                grid.append(row)
            v, f = slab(grid, .014, lambda r, o=o, e=e: o.lerp(e, r / 5))
            add(arm, v, f, "steel")
            if i < 2:
                g = [[o.lerp(e, t) + (up * math.cos(th) + fr * math.sin(th)) * (size * .93) for th in np.linspace(-1.8, 1.8, 15)] for t in (.55, 1.1)]
                v, f = slab(g, .004, lambda r, o=o, e=e: o.lerp(e, .8))
                add(arm, v, f, "glow")
        for y, ln, t in ((-.085, .20, .02), (0.0, .30, -.02), (.085, .20, .02)):
            spike(arm, sh.lerp(el, t) + up * .135 + Vector((0, y, 0)), up + Vector((-s * .12, y * 4, .25)), ln, .026, bend=(-s * .5, 0, .5), rings=8)
        fore = f"vambrace{w}@{w}ForeArmRoll"
        shell(fore, el, ha, (s * .7, -.5, .7), 105, rows=7, cols=17, off=.014, thick=.012, flare=.014, span=(.12, .92), ridge=.012, reach=.13, limit=.085)
        for k in (.3, .52, .74):
            spike(fore, el.lerp(ha, k) + Vector((s * .05, -.03, .05)), (s * .7, -.45, .7), .13, .017, bend=(-s * .4, 0, .6))
        hip, knee, foot = Vector((s * .10, .0, .97)), Vector((s * .134, -.025, .547)), Vector((s * .18, .025, .115))
        shell(f"cuisse{w}@{w}UpLeg", hip, knee, (s * .45, -1, 0), 72, rows=8, cols=15, off=.016, thick=.012, flare=.01, span=(.22, .86), ridge=.016, point=.03, reach=.2, limit=.128)
        shin = f"greave{w}@{w}Leg"
        shell(shin, knee, foot, (s * .15, -1, 0), 78, rows=8, cols=15, off=.014, thick=.012, flare=.004, span=(-.04, .93), ridge=.026, reach=.16, limit=.098)
        spike(shin, knee + Vector((s * .01, -.12, .01)), (s * .1, -1, .35), .15, .032)


helm(); torso(); limbs()

# ---- Out ----
os.makedirs(out, exist_ok=True)
lines, nv, nt, nn, tris = ["# Attrition: the Warden's armour. Made by scripts/gen_warden_armour.py"], 1, 1, 1, 0
for name, (V, F, M) in parts.items():
    me = bpy.data.meshes.new(name)
    me.from_pydata(V, [], F)
    import bmesh
    for m in ("steel", "glow"):
        me.materials.append(bpy.data.materials.get(m) or bpy.data.materials.new(m))
    for p, m in zip(me.polygons, M):
        p.material_index = 0 if m == "steel" else 1
    bm = bmesh.new(); bm.from_mesh(me)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bmesh.ops.triangulate(bm, faces=bm.faces)
    bm.to_mesh(me); bm.free()
    for p in me.polygons:
        p.use_smooth = True
    me.set_sharp_from_angle(angle=math.radians(42))
    lines.append(f"o {name}")
    nor = [n.vector.copy() for n in me.corner_normals]
    seen, tri = {}, {0: [], 1: []}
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
    for i, m in enumerate(("steel", "glow")):
        if tri[i]:
            lines.append(f"usemtl {m}")
            lines += ["f " + " ".join(f"{a}/{a}/{a}" for a in t) for t in tri[i]]
            tris += len(tri[i])
open(os.path.join(out, "warden_armour.obj"), "w").write("\n".join(lines) + "\n")
print("ARMOUR", len(parts), "plates", nv - 1, "vertices", tris, "triangles")

# Blackened, rusting, scratched steel. Tiles.
N = 512
rng = np.random.default_rng(11)
fx, fy = np.meshgrid(np.fft.fftfreq(N) * N, np.fft.fftfreq(N) * N)
def noise(power, lo=1, sx=1.0, sy=1.0):
    f = np.sqrt((fx * sx) ** 2 + (fy * sy) ** 2)
    a = np.where(f >= lo, 1 / np.maximum(f, 1) ** power, 0)
    n = np.real(np.fft.ifft2(np.fft.fft2(rng.standard_normal((N, N))) * a))
    return (n - n.mean()) / n.std()
step = lambda x, a, b: np.clip((x - a) / (b - a), 0, 1)
rust = step(noise(1.15, 5) + .5 * noise(.6, 30), .7, 2.4) * .85
scratch = step(np.maximum(noise(.35, 40, 12, 1), noise(.35, 40, 1, 12)), 2.3, 3.2) * (1 - rust * .7)
dent = noise(1.9, 4)
base = np.array([.085, .085, .095]) * (1 + .22 * noise(1.1, 2)[..., None])
col = base * (1 - rust[..., None]) + np.array([.16, .055, .022]) * (1 + .3 * noise(.9, 10)[..., None]) * rust[..., None]
col = col * (1 - scratch[..., None]) + .5 * scratch[..., None]
h = dent * .5 + rust * noise(.7, 40) * .12 - scratch * .25
gx, gy = (np.roll(h, 1, 1) - np.roll(h, -1, 1)) * .9, (np.roll(h, 1, 0) - np.roll(h, -1, 0)) * .9
ln = np.sqrt(gx ** 2 + gy ** 2 + 1)
nrm = np.stack([gx / ln, gy / ln, 1 / ln], -1) * .5 + .5
rmo = np.stack([np.clip(.42 + .42 * rust - .15 * scratch, 0, 1), np.clip(.95 - .85 * rust, 0, 1), np.ones((N, N))], -1)
def save(name, rgb, srgb):
    a = np.ones((N, N, 4), np.float32); a[..., :3] = np.clip(rgb, 0, 1)
    im = bpy.data.images.new(name, N, N, alpha=False)
    im.colorspace_settings.name = "sRGB" if srgb else "Non-Color"
    if srgb: a[..., :3] = np.where(a[..., :3] < .0031308, a[..., :3] * 12.92, 1.055 * a[..., :3] ** (1 / 2.4) - .055)
    im.pixels.foreach_set(a.ravel()); im.filepath_raw = os.path.join(out, name + ".png"); im.file_format = "PNG"; im.save()
save("warden_steel", col, True); save("warden_steel_n", nrm, False); save("warden_steel_rmo", rmo, False)
