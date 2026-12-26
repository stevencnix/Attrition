"""Sculpts the biome costumes: what a survivor would wear to live in each one. Inside Blender:

    blender -b --factory-startup -P scripts/costumes/gen_biome_kits.py -- <biome> <dressed player .obj> <out folder>

    forest   stealth outfit                              desert     assassin head, ranger outfit
    burnt    assassin head and hands, miner outfit       snow       nomad head and hands, lumberjack outfit
    wasteland   assassin head, commando outfit, nomad hands
    samurai  stealth outfit; and the katana (its body: any small mesh out of the way, so nothing of it is hidden)
    knit     what goes with the backless jumper: see fit_knit.py, which also makes its two bodies

The dressed player is those outfit meshes together, from the game's own files in their rest pose, X flipped (as UnityPy
exports). It isn't ours, so it isn't here. Writes <biome>.obj (for scripts/costumes/models, gzipped) and
<biome>_col/_n/_rmo/_glow.jpg (for Costumes/kits). bake_kits.py takes it from there.

The sculpting tools and most materials are in scripts/sculpt.py. Here: facing -Y, Z up, the player's left at
+X; shoulders (+-.156, .04, 1.49), elbows (+-.352, .063, 1.292), wrists (+-.51, -.11, 1.157), hips .974, knees .562.
"""
import os
import sys

ARGS = sys.argv[sys.argv.index("--") + 1:]
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))
import sculpt  # noqa: E402
from sculpt import *  # noqa: E402,F403

SIDES = ((1, "Left"), (-1, "Right"))
SHOULDER, ELBOW, WRIST = (.156, .040, 1.490), (.352, .063, 1.292), (.500, -.095, 1.165)
KNEE, ANKLE = (.114, .026, .562), (.150, .035, .110)
UP = Vector((0, 0, 1))


# How far out to look for the clothes: past the thickest of them, short of the other leg, or the body.
def near(bone): return .098 if bone.endswith("Leg") else .088 if bone.endswith("ForeArm") else .112 if bone.endswith("Arm") else .200


def side(s, p): return Vector((s * p[0], p[1], p[2]))


# ---- Shapes ----

def ribbon(name, bone, pts, widths, normal, mat, ridge=.18, thick=.0012, out=None):
    """A flat tapering strip with a raised middle: a blade of grass, a tuft of fur, a feather, a strap.
    out: a list to add it to, to be finished together with others by bundle()."""
    P, n0, v = [Vector(p) for p in pts], Vector(normal), []
    for i, p in enumerate(P):
        d = (P[min(i + 1, len(P) - 1)] - P[max(i - 1, 0)]).normalized()
        n = n0 - d * n0.dot(d)
        n = n.normalized() if n.length > 1e-4 else d.orthogonal().normalized()
        x, w = d.cross(n), widths[i]
        v += [p - x * w, p + n * (w * ridge + thick), p + x * w, p - n * thick + n * w * ridge * .5]
    k = len(P)
    f = [(i * 4 + j, i * 4 + (j + 1) % 4, i * 4 + 4 + (j + 1) % 4, i * 4 + 4 + j) for i in range(k - 1) for j in range(4)] + [(3, 2, 1, 0), (k * 4 - 4, k * 4 - 3, k * 4 - 2, k * 4 - 1)]
    if out is not None: out.append((v, f)); return
    bundle(name, bone, [(v, f)], mat)


def bundle(name, bone, parts, mat):
    v, f = [], []
    for a, b in parts:
        n = len(v); v += a; f += [tuple(i + n for i in q) for q in b]
    if not v: return
    o = make(v, f); fix(o)
    return keep(o, name, bone, mat)


def tuft(out, at, n, fall, length, width, r, curl=.35):
    """A lock of fur or a clump of strands: rooted at, lifting off along n, falling along fall."""
    at, n, d = Vector(at), Vector(n).normalized(), Vector(fall).normalized()
    d = (d + n * curl + Vector((r.uniform(-.28, .28), r.uniform(-.28, .28), r.uniform(-.10, .10)))).normalized()
    p, pts = at - n * .006, []
    for i in range(4):
        pts.append(p); p = p + d * length / 3; d = (d - n * curl * .55 + Vector(fall).normalized() * .18).normalized()
    ribbon(None, None, pts, [width * .75, width, width * .62, width * .06], n + Vector((r.uniform(-.4, .4), r.uniform(-.4, .4), 0)), None, ridge=.35, out=out)


def ringed(o, a, front=0.0):
    """Where the clothes are, round the body: a in degrees from the front, to its left."""
    d = Vector((math.sin(math.radians(a)), -math.cos(math.radians(a)), front))
    return (*stick_on(o, d, .225 if o[2] > 1.08 else .30), d)


def coat_of(name, bone, rows, mat, r, length, width, curl=.35, fall=(0, 0, -1)):
    """Rows of tufts round the body. rows: (middle, first degree, last degree, how many)."""
    out = []
    for o, a0, a1, n in rows:
        for i in range(n):
            a = a0 + (a1 - a0) * (i + r.uniform(.2, .8)) / n
            p, _, d = ringed(Vector(o) + Vector((0, 0, r.uniform(-.018, .018))), a)
            tuft(out, p, d, Vector(fall) + d * .15, length * r.uniform(.7, 1.25), width * r.uniform(.75, 1.2), r, curl)
    bundle(name, bone, out, mat)


def limb_coat(name, bone, a, b, rows, n, mat, r, length, width, curl=.35, fall=None, off=0.0):
    """Tufts round a limb from a to b."""
    a, b = Vector(a), Vector(b); d = (b - a).normalized(); x = d.orthogonal().normalized(); y = d.cross(x); out = []
    for i in range(rows):
        for j in range(n):
            t, an = (i + r.uniform(.2, .8)) / rows, 2 * math.pi * (j + r.uniform(0, 1)) / n
            o = x * math.cos(an) + y * math.sin(an); p = stick_on(a.lerp(b, t), o, near(bone))[0]
            tuft(out, p + o * off, o, fall or d, length * r.uniform(.7, 1.25), width * r.uniform(.75, 1.2), r, curl)
    bundle(name, bone, out, mat)


def cuff(name, bone, a, b, off, thick, mat, front=(0, -1, 0), half=187, rag_=.004, dents=3, tris=420, flare=0.0, seed=1.0, **kw):
    """plate(), all the way round, and lapped, unless half says less, in any material."""
    o = plate(name, bone, a, b, front, half, off=off, thick=thick, rows=26, cols=60, reach=near(bone), limit=near(bone) - .008, rag=rag_, dents=dents, tris=tris, seed=seed, flare=flare, **kw)
    o.data.materials[0] = material(mat)
    return o


def plank(name, bone, at, along, out_, length, wide, thick, mat, seed, tris=110):
    """A sawn board, split at the ends."""
    r = random.Random(seed * 13 + 1); u = Vector(along).normalized(); f = Vector(out_); f = (f - u * f.dot(u)).normalized(); s = u.cross(f); at = Vector(at)
    v, n = [], 9
    for e in (-1, 1):
        for i in range(n):
            t = i / (n - 1) * 2 - 1; ln = length / 2 * (1 - r.uniform(0, .30) * (.4 + abs(math.sin(i * 2.4 + seed))))
            for k in (1, -1): v.append(at + u * e * ln + s * t * wide / 2 + f * k * thick / 2)
    F = []
    for i in range(n - 1):
        a, b, c, d = i * 2, i * 2 + 2, n * 2 + i * 2, n * 2 + i * 2 + 2
        F += [(a, b, d, c), (a + 1, c + 1, d + 1, b + 1), (a, a + 1, b + 1, b), (c, d, d + 1, c + 1)]
    F += [(0, n * 2, n * 2 + 1, 1), (n * 2 - 2, n * 2 - 1, n * 4 - 1, n * 4 - 2)]
    o = make(v, F); fix(o); cook(o, ("BEVEL", dict(width=thick * .16, segments=1, limit_method="ANGLE")))
    for q in o.data.vertices: q.co += Vector((rnd(q.co, 30, seed), rnd(q.co, 30, seed + 5), rnd(q.co, 30, seed + 9))) * thick * .35
    return keep(o, name, bone, mat)


def frond(name, bone, at, way, length, wide, r, mat="leaf", droop=.9):
    """A fern: a stem, and leaflets down both sides."""
    p, d, out, pts = Vector(at), Vector(way).normalized(), [], []
    n = 13
    s = d.cross(UP); s = s.normalized() if s.length > .1 else Vector((1, 0, 0))
    for i in range(n + 1):
        t = i / n; pts.append(p.copy()); up = s.cross(d).normalized()
        if i > 1:
            w = wide * math.sin(math.pi * min(1, .16 + t * .86)) ** .8
            for k in (1, -1):
                e = (s * k + d * .55 - UP * .18 + up * r.uniform(-.1, .12)).normalized()
                ribbon(None, None, [p, p + e * w * .5, p + e * w - UP * w * .15], [length * .016, length * .024, .0008], up, None, ridge=.12, out=out)
        p = p + d * length / n; d = (d - UP * droop / n * (1 + t)).normalized()
    ribbon(None, None, pts, [.0035 * (1 - .75 * i / n) for i in range(n + 1)], s.cross(Vector(way)), None, ridge=.8, out=out)
    bundle(name, bone, out, mat)


def feather(out, at, way, normal, length, width, r):
    at, d, n = Vector(at), Vector(way).normalized(), Vector(normal)
    pts = [at + d * length * t + n.normalized() * .05 * length * math.sin(t * 2.6) for t in (0, .15, .4, .7, .9, 1)]
    ribbon(None, None, pts, [width * k for k in (.12, .55, 1, .95, .6, .08)], n, None, ridge=.16, out=out)


def disc(X, Y, Z, c, axis, r, h, soft=.006):
    """A round, flat-ended solid."""
    a = np.array(Vector(axis).normalized()); dx, dy, dz = X - c[0], Y - c[1], Z - c[2]
    k = dx * a[0] + dy * a[1] + dz * a[2]
    q = np.sqrt(np.maximum(dx * dx + dy * dy + dz * dz - k * k, 0))
    return -join(-(q - r), -(np.abs(k) - h), soft)


def strap(name, bone, pts, width, mat="leather", off=.006):
    """A belt lying on the clothes. pts: (point, the way out from the body there)."""
    P = [stick_on(p, w, .30)[0] + Vector(w).normalized() * off for p, w in pts]; out = []
    fine = []
    for i in range(len(P) - 1):
        for t in (0, .5): fine.append((P[i].lerp(P[i + 1], t), Vector(pts[i][1]).lerp(Vector(pts[i + 1][1]), t)))
    fine.append((P[-1], Vector(pts[-1][1])))
    for i in range(1, len(fine) - 1, 2):
        w = fine[i][1].normalized(); fine[i] = (stick_on(fine[i][0], w, .25)[0] + w * off, w)
    v = []
    for i, (p, n) in enumerate(fine):
        d = (fine[min(i + 1, len(fine) - 1)][0] - fine[max(i - 1, 0)][0]).normalized(); x = d.cross(n).normalized(); n = x.cross(d)
        v += [p - x * width / 2, p - x * width / 2 + n * .005, p + x * width / 2 + n * .005, p + x * width / 2]
    k = len(fine)
    f = [(i * 4 + j, i * 4 + (j + 1) % 4, i * 4 + 4 + (j + 1) % 4, i * 4 + 4 + j) for i in range(k - 1) for j in range(4)] + [(3, 2, 1, 0), (k * 4 - 4, k * 4 - 3, k * 4 - 2, k * 4 - 1)]
    bundle(name, bone, [(v, f)], mat)


def harness(name, mat="leather", low=1.07):
    for s, _ in SIDES:
        strap(name, "Spine3", [((s * .080, 0, low), (s * .1, -1, 0)), ((s * .085, 0, low + .055), (s * .1, -1, 0)), ((s * .095, 0, 1.33), (s * .1, -1, 0)), ((s * .105, 0, 1.43), (s * .1, -1, .35)), ((s * .105, .02, 1.50), (0, -.3, 1)), ((s * .100, .06, 1.48), (0, .8, 1)), ((s * .090, .05, 1.40), (0, 1, .1))], .034, mat)


# ---- Pine forest: lies down, and there's nobody there ----

def forest():
    r = random.Random(41)
    out, moss = [], []
    for i in range(230):  # the hood, all but the face
        a, h = r.uniform(-180, 180), r.uniform(-.25, 1)
        if abs(a) < 52 and h < .62: continue
        d = Vector((math.sin(math.radians(a)) * math.sqrt(1 - h * h), -math.cos(math.radians(a)) * math.sqrt(1 - h * h), h))
        p, _ = stick_on(Vector((0, .01, 1.70)), d, .25)
        back = Vector((d.x * .5, .35 + d.y * .5, -.75))
        tuft(moss if i % 4 == 0 else out, p, d, back, r.uniform(.09, .17) * (.6 if abs(a) < 70 else 1), r.uniform(.007, .012), r, .55)
    bundle("hood", "Head", out, "burlap"); bundle("hoodMoss", "Head", moss, "moss")
    for i, (x, y, z, way, ln) in enumerate(((.03, .03, 1.82, (.35, .5, 1), .27), (-.045, .05, 1.81, (-.6, .6, 1), .30), (.0, .09, 1.79, (.1, 1, .8), .32), (.075, .06, 1.76, (1, .6, .6), .24), (-.08, .07, 1.74, (-1, .8, .4), .22))):
        frond("ferns", "Head", (x, y, z), way, ln, ln * .30, r)
    for s, x, w in ((1, .055, (.5, .2, 1)), (-1, .060, (-.8, .3, 1)), (-1, .02, (-.2, .1, 1))):
        branch("twigs", "Head", (s * x, .02, 1.805), w, .19, .0062, r, 1)
    # Strips of sacking, row over row, longest behind
    for z, a0, a1, n, ln in ((1.50, 20, 340, 46, .17), (1.44, 16, 344, 50, .19), (1.37, 12, 348, 48, .20), (1.29, 8, 352, 38, .21), (1.20, 6, 354, 44, .22), (1.12, 0, 360, 44, .24)):
        coat_of("ghillie", "Spine3", [((0, .02, z), a0, a1, n)], "burlap" if n != 38 else "straw", r, ln, .0125, .30)
    out = []
    for i in range(84):  # and over the shoulders, from the neck out
        s, x = 1 if i % 2 else -1, r.uniform(.055, .185); y = r.uniform(-.055, .105); p, n = stick_on((s * x, y, 1.45), (0, 0, 1), .20)
        tuft(out, p, (s * .3, 0, 1), (s * .8, y * 5, -.55), r.uniform(.11, .18), r.uniform(.009, .014), r, .35)
    bundle("ghillie", "Spine3", out, "burlap")
    coat_of("ghillieMoss", "Spine3", [((0, .02, 1.44), 30, 330, 14), ((0, .02, 1.27), 20, 340, 14)], "moss", r, .24, .022, .4)
    coat_of("ghillieSkirt", "Hips", [((0, .02, 1.05), 12, 348, 34), ((0, .02, .97), 16, 344, 30)], "burlap", r, .27, .0150, .25)
    coat_of("ghillieSkirt", "Hips", [((0, .02, 1.02), 20, 340, 14)], "moss", r, .30, .022, .3)
    for i in range(7):
        a = 110 + 140 * i / 6; p, _, d = ringed(Vector((0, .02, 1.50)), a)
        rag("cape", "Spine3", p + d * .012, (math.cos(math.radians(a)), math.sin(math.radians(a)), 0), r.uniform(.55, .80), .16, d, i * 1.7, mat="moss" if i % 2 else "netting", tris=380, top=.08)
    for i, (x, y, z, way, ln) in enumerate(((.13, .09, 1.52, (.7, .8, .9), .34), (-.12, .10, 1.52, (-.8, .7, 1), .36), (.05, .13, 1.50, (.2, 1, 1), .38), (-.04, .14, 1.44, (-.3, 1, .6), .34), (.10, .14, 1.36, (.8, 1, .3), .28))):
        p, _ = stick_on((x, 0, z), (0, 1, .3), .3); frond("fernsBack", "Spine3", p, way, ln, ln * .30, r)
    for x, y, z, q in ((.125, .01, 1.535, .020), (.150, .035, 1.532, .027), (.128, .050, 1.545, .016), (.170, .010, 1.520, .013)):  # what comes up after rain
        p, _ = stick_on((x, y, z - .1), (0, 0, 1), .3); p -= UP * .006
        lathe("stalks", "Spine3", p, (.1, -.1, 1), ((0, q * .34), (q * 1.1, q * .26), (q * 1.6, q * .24)), "stalk", seg=9)
        lathe("caps", "Spine3", p + Vector((.1, -.1, 1)).normalized() * q * 1.35, (.1, -.1, 1), ((0, q * .9), (q * .12, q * 1.12), (q * .45, q * 1.0), (q * .78, q * .62), (q * .92, 0)), "toadstool", seg=16)
    # A quiver across the back
    a, b = Vector((-.115, .185, 1.17)), Vector((.115, .225, 1.60)); d = (b - a).normalized(); ln = (b - a).length
    lathe("quiver", "Spine3", a, d, ((0, .030), (.01, .042), (ln * .5, .046), (ln - .02, .052), (ln, .054), (ln - .004, .046), (ln * .6, .040)), "leather", seg=16)
    for k in (.18, .82): lathe("quiver", "Spine3", a + d * ln * k, d, ((-.012, .046), (-.010, .054), (.010, .056), (.012, .048)), "barkstrip", seg=16)
    fl = []
    for i in range(7):
        an = i * 2.4; o = (d.orthogonal() * math.cos(an) + d.cross(d.orthogonal()) * math.sin(an)) * .024 * (i > 0); q = b + o + d * r.uniform(.10, .17); w = (d + o * 3).normalized()
        sweep("arrows", "Spine3", [b + o - d * .12, q], .0036, .0036, "stalk", seg=5, rings=2)
        for k in range(3):
            c = 2.094 * k + i; m = (w.orthogonal() * math.cos(c) + w.cross(w.orthogonal()) * math.sin(c)).normalized()
            ribbon(None, None, [q - w * .075 + m * .006, q - w * .045 + m * .013, q - w * .008 + m * .014], [.007, .0115, .009], w.cross(m), None, ridge=.05, out=fl)
    bundle("fletching", "Spine3", fl, "feather")
    strap("quiverStrap", "Spine3", [((-.10, 0, 1.17), (-.6, -1, 0)), ((-.04, 0, 1.26), (0, -1, 0)), ((.03, 0, 1.36), (0, -1, 0)), ((.09, 0, 1.45), (.1, -1, .3)), ((.11, .03, 1.50), (0, 0, 1))], .036)
    for s, w in SIDES:
        sh, el, wr = side(s, SHOULDER), side(s, ELBOW), side(s, WRIST)
        limb_coat("ghillieArm", w + "Arm", sh.lerp(el, .02), el, 4, 12, "burlap", r, .20, .0140, r.uniform(.3, .4), (s * .35, 0, -1))
        limb_coat("ghillieArm", w + "Arm", sh, el, 2, 6, "moss", r, .22, .021, .35, (s * .35, 0, -1))
        frond("fernsArm", w + "Arm", side(s, (.20, .06, 1.51)), (s * .9, .5, .6), .25, .075, r)
        limb_coat("ghillieFore", w + "ForeArm", el, el.lerp(wr, .82), 3, 10, "burlap", r, .15, .0125, .3, (s * .3, -.1, -1))
        limb_coat("ghillieFore", w + "ForeArm", el, el.lerp(wr, .75), 1, 6, "moss", r, .15, .019, .3, (s * .3, -.1, -1))
        limb_wrap("vines", w + "ForeArm", el.lerp(wr, .15), el.lerp(wr, .95), 2, 1.6, .0065, "bark", 20 + s)
        kn, an = side(s, KNEE), side(s, ANKLE)
        limb_coat("ghillieLeg", w + "Leg", kn.lerp(an, .06), kn.lerp(an, .80), 4, 11, "burlap", r, .17, .0135, .3, (0, 0, -1))
        limb_coat("ghillieLeg", w + "Leg", kn.lerp(an, .05), kn.lerp(an, .6), 2, 6, "moss", r, .18, .020, .35, (0, 0, -1))
        limb_wrap("vines", w + "Leg", kn.lerp(an, .1), kn.lerp(an, .95), 3, 1.4, .0080, "bark", 40 + s)
        frond("fernsLeg", w + "Leg", side(s, (.175, .03, .50)), (s * 1, .3, .9), .20, .060, r)


# ---- Burnt forest: the last engine out never came back ----

def burnt():
    r = random.Random(43)
    c = Vector((0, .012, 1.745))
    def helmet(X, Y, Z):
        dome = ball(X, Y, Z, (0, .012, 1.752), (.121, .141, .122))
        rib = np.minimum(np.abs(X), np.minimum(np.abs(X * .72 - (Y - .012) * .69), np.abs(X * .72 + (Y - .012) * .69)))
        dome = dome - .0065 * np.clip(1 - rib / .007, 0, 1)
        R = np.sqrt((X / .121) ** 2 + ((Y - .012) / .141) ** 2)
        reach = 1.26 + .62 * np.clip((Y - .02) / .16, 0, 1.15) + .10 * np.clip(-(Y + .02) / .12, 0, 1)
        brim = np.maximum(np.abs(Z - (1.757 - .055 * np.clip(R - 1, 0, 1) - .10 * np.clip(Y - .13, 0, .2))) - .0048, (R - reach) * .12)
        f = join(dome, brim, .012)
        f = join(f, rod(X, Y, Z, (0, -.075, 1.872), (0, .115, 1.858), .0085, .0070), .010)  # the comb
        f = np.maximum(f, -ball(X, Y, Z, (0, .012, 1.750), (.113, .133, .113)))
        return np.maximum(f, 1.742 - .09 * np.clip(Y - .10, 0, .2) * 1.4 - Z - .03 * (Y > .10))
    field("helmet", "Head", helmet, (-.20, -.21, 1.66), (.20, .30, 1.90), 3400, "lacquer", cell=.0032, rough=.0022, seed=3)
    slab("shield", "Head", (0, -.142, 1.822), (0, -1, .28), (0, .28, 1), .034, .050, .005, 3, "brass", tris=260)
    sweep("shield", "Head", [(0, -.128, 1.862), (0, -.140, 1.884), (0, -.120, 1.892), (0, -.08, 1.880)], .0065, .005, "brass", seg=7)
    # Something to breathe through
    def mask(X, Y, Z):
        f = ball(X, Y, Z, (0, -.082, 1.640), (.058, .058, .052))
        f = join(f, disc(X, Y, Z, (0, -.140, 1.632), (0, -1, -.25), .026, .020), .012)
        for s in (1, -1): f = join(f, disc(X, Y, Z, (s * .050, -.112, 1.626), (s * .75, -.7, -.25), .028, .016), .008)
        return f
    field("respirator", "Head", mask, (-.10, -.18, 1.57), (.10, -.03, 1.71), 1500, "rubber", cell=.0022, rough=.0012, seed=6)
    for s, _ in SIDES:
        w = Vector((s * .75, -.7, -.25)).normalized(); p = Vector((s * .050, -.112, 1.626)) + w * .014
        lathe("filters", "Head", p, w, ((0, .030), (.004, .034), (.026, .034), (.030, .031), (.031, .020), (.027, .018), (.027, 0)), "scorched", seg=18)
        sweep("maskStraps", "Head", [(s * .050, -.085, 1.655), (s * .092, -.02, 1.672), (s * .095, .06, 1.69), (0, .150, 1.70)], .0065, .0065, "rubber", seg=6)
    lathe("filters", "Head", (0, -.156, 1.628), (0, -1, -.25), ((0, .022), (.006, .024), (.010, .018), (.011, 0)), "iron", seg=16)
    # Two cylinders on the back, long empty
    for s, _ in SIDES:
        x = s * .062; bot = 1.09
        lathe("tanks", "Spine3", (x, .235, bot), (0, 0, 1), ((0, .020), (.006, .042), (.028, .057), (.05, .060), (.33, .060), (.365, .052), (.390, .030), (.398, .016), (.425, .016), (.426, 0)), "scorched", seg=20)
        lathe("tankFittings", "Spine3", (x, .235, bot + .418), (0, 0, 1), ((0, .022), (.014, .022), (.015, .010), (.034, .010), (.035, .0)), "brass", seg=12)
        for z in (.09, .27): lathe("tankFittings", "Spine3", (x, .235, bot + z), (0, 0, 1), ((-.013, .058), (-.012, .0635), (.012, .0635), (.013, .058)), "iron", seg=20)
    plank("tankFittings", "Spine3", (0, .170, 1.29), (0, 0, 1), (0, 1, 0), .40, .17, .012, "iron", 3)
    sweep("tankFittings", "Spine3", [(-.062, .235, 1.528), (0, .245, 1.552), (.062, .235, 1.528)], .0075, .0075, "brass", seg=7)
    hose = [(-.062, .235, 1.53), (-.120, .19, 1.575), (-.150, .06, 1.555), (-.125, -.07, 1.505), (-.060, -.135, 1.520)]
    sweep("hose", "Spine3", hose, .0135, .0135, "rubber", seg=9, rings=52, rough=0)
    for i in range(24):  # corrugated
        t = i / 23 * 3.999; k = int(t); p = Vector(hose[k]).lerp(Vector(hose[k + 1]), t - k)
    harness("harness", "turnout")
    # The coat: what's left below the belt, and its collar
    cuff("collar", "Spine3", (0, .035, 1.485), (0, .030, 1.575), .016, .010, "turnout", half=150, front=(0, 1, 0), rag_=.012, tris=620, flare=.030, seed=4)
    for i in range(10):
        a = 24 + 312 * i / 9; p, _, d = ringed(Vector((0, .02, 1.04)), a)
        rag("coat", "Hips", p + d * .010, (math.cos(math.radians(a)), math.sin(math.radians(a)), 0), r.uniform(.42, .62), .175, d, i * 1.9 + .6, mat="turnout", tris=460, top=.05)
    cuff("belt", "Hips", (0, .02, 1.010), (0, .02, 1.058), .014, .008, "leather", rag_=.0, dents=0, tris=380)
    # Roof timbers, worn on the shoulders
    for s, w in SIDES:
        sh, el, wr = side(s, SHOULDER), side(s, ELBOW), side(s, WRIST)
        cuff("sleeve", w + "Arm", sh.lerp(el, .06), el.lerp(sh, .04), .012, .008, "turnout", front=(s, 0, 1), rag_=.012, tris=700, flare=.012, seed=6 + s)
        d = (el - sh).normalized(); up = Vector((s * .72, 0, .70)).normalized()
        for i, (t, off, dy, ln, wd) in enumerate(((.10, .082, -.055, .27, .062), (.14, .092, .010, .33, .070), (.12, .082, .075, .29, .058), (.42, .074, -.030, .22, .066), (.46, .072, .045, .25, .062))):
            plank("timbers", w + "Arm", sh.lerp(el, t) + up * off + Vector((0, dy, 0)), d + up * r.uniform(-.10, .22) + Vector((0, r.uniform(-.12, .12), 0)), up + Vector((0, dy * 5, 0)), ln, wd, .021, "char", i + 10 + s)
        for i in range(4): horn("nails", w + "Arm", sh.lerp(el, .05 + .17 * i) + up * (.090 - .008 * i) + Vector((0, r.uniform(-.05, .07), 0)), up + Vector((r.uniform(-.4, .4), r.uniform(-.4, .4), .2)), r.uniform(.05, .085), .0042, (r.uniform(-1, 1), r.uniform(-1, 1), 0), seg=5, rings=6, mat="iron", blunt=.5)
        fd = (wr - el).normalized(); fo = Vector((s * .6, .35, .75)); fo = (fo - fd * fo.dot(fd)).normalized(); fs = fd.cross(fo)
        for i, k in enumerate((-1, 0, 1)):
            plank("bracers", w + "ForeArm", el.lerp(wr, .50) + fo * (.066 - .014 * abs(k)) + fs * k * .046, fd + fs * r.uniform(-.06, .06), fo + fs * k * .75, .23 - .03 * abs(k), .046, .016, "char", i + 30 + s)
        for t in (.26, .72): cuff("bracerStraps", w + "ForeArm", el.lerp(wr, t - .045), el.lerp(wr, t + .045), .030, .006, "leather", front=tuple(fo), rag_=0, dents=0, tris=240)
        kn, an = side(s, KNEE), side(s, ANKLE)
        for i, k in enumerate((-1, 0, 1)):
            q = kn.lerp(an, .44); hit, _ = stick_on(q + Vector((k * .040, 0, 0)), (k * .35, -1, 0), .2)
            plank("shins", w + "Leg", hit + Vector((k * .006, -.012, .0)), an - kn + Vector((0, r.uniform(-.02, .02), 0)), (k * .6, -1, 0), .33 - .04 * abs(k), .048, .017, "char", i + 40 + s)
        for t in (.22, .66): cuff("shinStraps", w + "Leg", kn.lerp(an, t - .035), kn.lerp(an, t + .035), .030, .006, "leather", rag_=0, dents=0, tris=260)
    # And the axe
    a, b = Vector((.235, .310, .84)), Vector((-.150, .325, 1.47))
    sweep("axe", "Spine3", [a, a.lerp(b, .35) + Vector((.012, 0, 0)), a.lerp(b, .7), b], .0165, .0140, "char", seg=9)
    d = (b - a).normalized(); f = Vector((0, 1, 0)); x = d.cross(f).normalized(); h = b - d * .045
    def blade(X, Y, Z):
        q = [X - h.x, Y - h.y, Z - h.z]; dot = lambda v: q[0] * v.x + q[1] * v.y + q[2] * v.z
        u, t, n = dot(x), dot(d), np.abs(dot(f))
        body_ = np.maximum(np.maximum(np.abs(t) - (.026 + .22 * np.clip(u - .03, 0, 1) ** 1.15), n - (.017 - .115 * np.clip(u - .02, 0, .13))), np.maximum(u - .145 + 1.8 * t * t, -u - .030))
        pick = np.maximum(np.maximum(np.abs(t + .25 * np.clip(-u - .03, 0, 1)) - (.022 + .15 * np.minimum(u + .03, 0)), n - (.013 + .055 * np.minimum(u + .03, 0))), np.maximum(u, -u - .16))
        return np.minimum(body_, pick)
    field("axeHead", "Spine3", blade, tuple(h - Vector((.19, .03, .19))), tuple(h + Vector((.19, .03, .19))), 700, "lacquer", cell=.0026, rough=.0010, seed=8)


# ---- Desert: walks in from the shimmer ----

def desert():
    r = random.Random(47)
    # A straw hat, wide as a doorway
    R, C, v, ok = 15, 72, [], []
    for i in range(R):
        t = i / (R - 1)
        for j in range(C):
            a = 2 * math.pi * j / C; q = .112 + (.300 - .112) * t
            z = 1.795 - .050 * t + .040 * t * t * math.cos(2 * a) * -1 + .012 * math.sin(a * 5 + 1) * t + .008 * rnd((math.cos(a) * 3, math.sin(a) * 3, t * 2), 1.5, 4)
            v.append(Vector((math.sin(a) * q, .012 - math.cos(a) * q * 1.04, z)))
            ok.append(t < .80 + .26 * (.5 + rnd((math.cos(a) * 4, math.sin(a) * 4, 2), 2.2, 9)) and not (t > .45 and rnd((math.cos(a) * 2.2, math.sin(a) * 2.2, t), 2.0, 3) > .42))
    f = [(i * C + j, i * C + (j + 1) % C, (i + 1) * C + (j + 1) % C, (i + 1) * C + j) for i in range(R - 1) for j in range(C) if all(ok[k] for k in (i * C + j, i * C + (j + 1) % C, (i + 1) * C + (j + 1) % C, (i + 1) * C + j))]
    o = make(v, f); bm = bmesh.new(); bm.from_mesh(o.data)
    bmesh.ops.delete(bm, geom=[x for x in bm.verts if not x.link_faces], context="VERTS"); one_sheet(bm); bm.to_mesh(o.data); bm.free()
    keep(cook(o, ("SOLIDIFY", dict(thickness=.007, offset=0))), "hat", "Head", "straw", 2300)
    def crown(X, Y, Z):
        f = ball(X, Y, Z, (0, .012, 1.790), (.119, .127, .118))
        f = join(f, -ball(X, Y, Z, (0, .012, 1.935), (.030, .080, .035)), -.0) if False else np.maximum(f, -ball(X, Y, Z, (0, .005, 1.935), (.040, .085, .045)))
        f = np.maximum(f, -ball(X, Y, Z, (0, .012, 1.783), (.111, .119, .110)))
        return np.maximum(f, 1.785 - Z)
    field("hat", "Head", crown, (-.13, -.13, 1.77), (.13, .15, 1.93), 1100, "straw", cell=.0032, rough=.0030, seed=4)
    fe = []
    for i, (w, ln) in enumerate((((.75, .55, 1), .26), ((.9, .8, .75), .23), ((.55, .7, 1.2), .20))): feather(fe, (.112, .035 + .014 * i, 1.810), w, (1, -.8, 0), ln, .020, r)
    bundle("hatFeathers", "Head", fe, "feather")
    sweep("hatBand", "Head", [(math.sin(a) * .122, .012 - math.cos(a) * .131, 1.812) for a in (2 * math.pi * i / 16 for i in range(17))], .0085, .0085, "snake", seg=8)
    # A scarf over nose and mouth, and its tail
    for k in range(3): cuff("scarf", "Head", (0, .015, 1.555 + .036 * k), (0, .012, 1.612 + .036 * k), .008 + .004 * (k % 2), .009, "serape", rag_=.006, dents=7, tris=560, seed=3 + k)
    cuff("shawl", "Spine3", (0, .03, 1.455), (0, .02, 1.560), .020, .012, "serape", rag_=.010, dents=9, tris=1300, seed=8)
    for i, (x, y, al, ln, wd) in enumerate(((.05, .12, (1, .2, 0), .62, .15), (-.06, .13, (1, -.2, 0), .78, .17))):
        rag("scarfTail", "Spine3", (x, y + .02, 1.53), al, ln, wd, (x, 1, 0), i * 2.3 + 1, mat="serape", tris=620, top=.03)
    # The serape: front and back, open at the arms
    for i, a in enumerate((-38, -8, 24, 150, 180, 212)):
        p, _, d = ringed(Vector((0, .02, 1.40)), a)
        rag("poncho", "Spine3", p + d * .014 + UP * .06, (math.cos(math.radians(a)), math.sin(math.radians(a)), 0), r.uniform(.44, .56), .175, d, i * 1.3 + 2, mat="serape", tris=620, top=.03)
    # A diamondback across the shoulders, and it isn't quite a belt yet
    S = [(.02, -.205, 1.17), (.075, -.200, 1.27), (.130, -.165, 1.40), (.165, -.055, 1.545), (.130, .085, 1.585), (.02, .150, 1.575), (-.10, .110, 1.590), (-.170, -.010, 1.565), (-.150, -.130, 1.450), (-.105, -.200, 1.360)]
    P = [Vector(p) for p in S]
    v, N, n = [], 84, 11
    ex = [P[0] * 2 - P[1]] + P + [P[-1] * 2 - P[-2]]; line = []
    for i in range(N):
        t = i / (N - 1) * (len(P) - 1); k = min(int(t), len(P) - 2); t -= k; a, b, c, d = ex[k:k + 4]
        line.append(.5 * (b * 2 + (c - a) * t + (a * 2 - b * 5 + c * 4 - d) * t * t + (b * 3 - a - c * 3 + d) * t ** 3))
    x = None
    for i, p in enumerate(line):
        t = i / (N - 1); d = (line[min(i + 1, N - 1)] - line[max(i - 1, 0)]).normalized()
        x = d.orthogonal().normalized() if x is None else (x - d * x.dot(d)).normalized()
        y = d.cross(x); w = .027 * min(1, .32 + t * 3.0) * (1 - .45 * max(0, t - .86) / .14)
        for j in range(n): v.append(p + (x * math.cos(2 * math.pi * j / n) + y * math.sin(2 * math.pi * j / n)) * w)
    f = [(i * n + j, i * n + (j + 1) % n, (i + 1) * n + (j + 1) % n, (i + 1) * n + j) for i in range(N - 1) for j in range(n)] + [tuple(range(n - 1, -1, -1)), tuple(range((N - 1) * n, N * n))]
    o = make(v, f); fix(o); keep(o, "snake", "Spine3", "snake")
    lathe("rattle", "Spine3", P[0], (P[0] - P[1]) + Vector((0, -.02, .02)), [(h * .011 + e, w * (1 - h * .07)) for h in range(7) for e, w in ((.0, .0065), (.003, .0125), (.007, .0120), (.010, .0065))] + [(.080, 0)], "stalk", seg=10)
    h, hd = P[-1], (P[-1] - P[-2]).normalized() + Vector((.25, -.75, .15)); hd.normalize(); hs = hd.cross(UP).normalized(); hu = hs.cross(hd)
    def head(X, Y, Z):
        q = [X - h.x, Y - h.y, Z - h.z]; dot = lambda v_: q[0] * v_.x + q[1] * v_.y + q[2] * v_.z
        a, b, c = dot(hs), dot(hd), dot(hu); A = np.abs(a)
        f = ball(A, b, c, (.014, .022, .004), (.021, .030, .016)); f = join(f, ball(A, b, c, (0, .052, .002), (.019, .034, .013)), .010)
        f = join(f, ball(a, b, c, (0, -.004, 0), (.018, .022, .016)), .012); f = join(f, rod(A, b, c, (.014, .030, .017), (.012, .056, .012), .0045, .003), .004)
        f = carve(f, ball(A, b, c, (.0215, .046, .008), (.006, .006, .005)), .002)
        return join(f, ball(A, b + .22 * c, c, (0, .040, -.020), (.017, .034, .006)), .004)
    field("snakeHead", "Spine3", head, tuple(h - Vector((.09, .10, .07))), tuple(h + Vector((.09, .09, .07))), 800, "snake", cell=.0017, rough=.0006, seed=3)
    for s in (1, -1): blob("snakeEyes", "Spine3", [(*(h + hs * s * .0200 + hd * .046 + hu * .008), .0048)], 60, rough=0, voxel=.0012, mat="ember2")
    for s in (1, -1): sweep("tongue", "Spine3", [h + hd * .080 - hu * .008, h + hd * .100 - hu * .007, h + hd * .122 + hs * s * .010 - hu * .010], .0018, .0009, "black", seg=5)
    # Vultures lose them, too
    fe = []
    for row, (z, n_, ln) in enumerate(((1.50, 9, .22), (1.545, 7, .17))):
        for i in range(n_):
            t = (i + .5) / n_ - .5; at, _ = stick_on((-.205 + .02 * row, .035 + t * .17, z - .10), (-.45, t * .5, 1), .25)
            feather(fe, at + Vector((-.004, 0, .006)), (-1, t * 1.6 + r.uniform(-.1, .1), -.55 + r.uniform(-.15, .15)), (-.45, 0, 1), ln * r.uniform(.85, 1.1), .024, r)
    bundle("feathers", "RightArm", fe, "feather")
    # Bedroll, canteens
    for s in (1, -1):
        lathe("bedroll", "Spine3", (0, .215, 1.265), (s, 0, 0), ((0, .066), (.06, .068), (.075, .062), (.09, .067), (.17, .069), (.185, .064), (.188, .050), (.181, .046), (.186, .034), (.180, .028), (.184, .012), (.182, 0)), "serape", seg=22)
        lathe("bedrollStraps", "Spine3", (s * .075, .215, 1.265), (s, 0, 0), ((-.013, .064), (-.012, .071), (.012, .071), (.013, .064)), "leather", seg=20)
    harness("harness")
    for s, a, z in ((1, 78, .985), (-1, -102, .975)):
        p, _, d = ringed(Vector((0, .02, z)), a); p += d * .036
        lathe("canteens", "Hips", p - d * .032, d, ((0, .040), (.008, .066), (.022, .078), (.040, .078), (.054, .066), (.062, .040), (.063, 0)), "tin" if s > 0 else "leather", seg=20)
        lathe("canteens", "Hips", p + UP * .070, (0, 0, 1), ((0, .016), (.016, .015), (.017, .019), (.034, .019), (.036, 0)), "iron", seg=12)
        sweep("canteenStraps", "Hips", [p + Vector((0, -.05, .055)), p + Vector((-d.x * .03, -.03, .115)), p + Vector((-d.x * .03, .03, .115)), p + Vector((0, .05, .055))], .006, .006, "leather", seg=6)
    for s, w in SIDES:
        el, wr, kn, an = side(s, ELBOW), side(s, WRIST), side(s, KNEE), side(s, ANKLE)
        for k in range(4): cuff("wraps", w + "ForeArm", el.lerp(wr, .10 + .19 * k), el.lerp(wr, .33 + .19 * k), .010 + .004 * (k % 2), .006, "linen", front=(s * r.uniform(-.5, .5), 0, 1), rag_=.006, dents=5, tris=330, seed=20 + k + s)
        rag("wrapTails", w + "ForeArm", el.lerp(wr, .35) + Vector((0, .05, -.02)), (1, .1, 0), .24, .055, (s * .3, 1, 0), 3 + s, mat="linen", tris=170)
        for k in range(5): cuff("legWraps", w + "Leg", kn.lerp(an, .30 + .13 * k), kn.lerp(an, .47 + .13 * k), .010 + .004 * (k % 2), .007, "linen", rag_=.006, dents=5, tris=330, seed=30 + k + s)
        cuff("kneePads", w + "Leg", kn + UP * -.085, kn + UP * .035, .014, .010, "leather", half=70, rag_=.010, tris=420, bulge=.012, seed=9 + s)
        fe = []
        for i in range(4):
            q, _ = stick_on(kn.lerp(an, .22), (s, .1 * i - .2, 0), .2); feather(fe, q, (s * .3, .25 * i - .3, -1), (s, 0, .2), r.uniform(.12, .17), .014, r)
        bundle("legFeathers", w + "Leg", fe, "feather")


# ---- Snow: it was the wolf's winter, until it wasn't ----

def snow():
    r = random.Random(53)
    # The wolf, worn as a hood: its brow on yours
    def wolf(X, Y, Z):
        A = np.abs(X)
        f = ball(X, Y, Z, (0, .005, 1.865), (.098, .112, .072))
        f = join(f, rod(X, Y, Z, (0, -.085, 1.868), (0, -.218, 1.838), .046, .027), .030)
        f = join(f, ball(A, Y, Z, (.052, -.060, 1.862), (.040, .055, .036)), .020)
        f = join(f, rod(A, Y, Z, (.030, -.092, 1.902), (.012, -.150, 1.880), .014, .009), .016)
        f = join(f, ball(X, Y, Z, (0, -.236, 1.850), (.0185, .016, .0145)), .006)
        f = carve(f, ball(A, Y, Z, (.043, -.108, 1.887), (.0125, .020, .0085)), .004)
        for s in (1, -1): f = carve(f, ball(X, Y, Z, (s * .009, -.250, 1.851), (.0045, .010, .004)), .002)
        f = carve(f, rod(A, Y, Z, (.030, -.225, 1.822), (.062, -.080, 1.822), .006, .010), .006)
        ear = np.maximum(ball(A, Y, Z, (.070, .010, 1.942), (.030, .015, .058)), -ball(A, Y, Z, (.073, -.007, 1.940), (.019, .012, .044)))
        f = join(f, ear, .012)
        f = np.maximum(f, -ball(X, Y, Z, (0, .010, 1.730), (.112, .125, .128)))
        return np.maximum(f, 1.800 - Z + .10 * np.clip(-Y - .09, -.02, .2) * 0)
    field("wolf", "Head", wolf, (-.13, -.27, 1.78), (.13, .13, 2.02), 3600, "pelt", cell=.0026, rough=.0030, seed=4)
    for s, _ in SIDES:
        glint_ = [(s * .0415, -.104, 1.886, .0098)]; blob("wolfEyes", "Head", glint_, 140, rough=0, voxel=.002, mat="ember2")
        for i, (y, ln) in enumerate(((-.226, .018), (-.212, .036), (-.190, .015), (-.172, .017), (-.154, .016), (-.136, .014))):
            horn("wolfTeeth", "Head", (s * (.013 + (.226 + y) * .33), y, 1.824), (s * .08, -.05, -1), ln, .0052 if ln > .03 else .0042, (0, .35, 0), seg=6, rings=6, seed=i, mat="tooth", blunt=.05)
    blob("wolfNose", "Head", [(0, -.243, 1.853, .0135), (.007, -.240, 1.849, .010), (-.007, -.240, 1.849, .010)], 160, rough=.001, voxel=.0026, mat="black")
    tw = skin(next(o for o in reversed(pieces) if o.data.materials[0].name == "pelt")); out = []
    for i in range(330):  # its coat, combed back, over the hood and down
        a, h = r.uniform(-180, 180), r.uniform(-.55, 1)
        if abs(a) < 62 and h < .75: continue
        d = Vector((math.sin(math.radians(a)) * math.sqrt(1 - h * h), -math.cos(math.radians(a)) * math.sqrt(1 - h * h), h)); c = Vector((0, .01, 1.76))
        hit = tw.ray_cast(c + d * .5, -d, .5)[0] or stick_on(c, d, .25)[0]
        if hit.z > 1.90 and abs(hit.x) > .055 and hit.y < .03: continue
        tuft(out, hit, d, (d.x * .4, .75, -.85), r.uniform(.055, .10), r.uniform(.010, .016), r, .45)
    for i in range(46):  # and a mane at the cheeks
        s = 1 if i % 2 else -1; z = r.uniform(1.60, 1.83); hit, _ = stick_on((s * .02, .0, z), (s, -.55, 0), .25)
        tuft(out, hit, (s, -.7, 0), (s * .3, -.1, -1), r.uniform(.06, .11), r.uniform(.011, .016), r, .5)
    bundle("wolfFur", "Head", out, "pelt")
    # The mantle
    coat_of("mantle", "Spine3", [((0, .03, 1.545), 0, 360, 46), ((0, .03, 1.505), 0, 360, 50)], "pelt", r, .13, .0200, .75, (0, 0, -.8))
    coat_of("mantle", "Spine3", [((0, .03, 1.46), 0, 360, 50), ((0, .03, 1.41), 20, 340, 42)], "pelt", r, .15, .0210, .50)
    coat_of("mantle", "Spine3", [((0, .03, 1.35), 100, 260, 24), ((0, .03, 1.28), 105, 255, 22), ((0, .03, 1.20), 110, 250, 22)], "pelt", r, .16, .0220, .40)
    for i in range(7):
        a = 122 + 116 * i / 6; p, _, d = ringed(Vector((0, .02, 1.38)), a)
        rag("cloak", "Spine3", p + d * .012, (math.cos(math.radians(a)), math.sin(math.radians(a)), 0), r.uniform(.72, .92), .185, d, i * 1.7, mat="buckskin", tris=480, top=.05)
    # Snowshoes, crossed
    for s, w in SIDES:
        c, u = Vector((s * .035, .262 + (.026 if s > 0 else 0), 1.36)), Vector((s * .50, 0, 1)).normalized(); x = u.cross(Vector((0, 1, 0))).normalized(); ln = .37
        rim = [(math.sin(t) * .098 * (1 - .22 * math.cos(t)) * (1 if math.cos(t) > -.72 else .55), math.cos(t) * ln * (1 if math.cos(t) > 0 else 1.12)) for t in (2 * math.pi * k / 20 for k in range(21))]
        sweep("snowshoes", "Spine3", [c + x * a + u * b for a, b in rim], .0092, .0092, "ashwood", seg=7, rings=54, rough=.10)
        for b in (.17, -.13): sweep("snowshoes", "Spine3", [c + u * b * 1 - x * .092, c + u * b + x * .092], .0082, .0082, "ashwood", seg=6, rings=2)
        def half(b): return .098 * (1 - .22 * b / ln) * math.sqrt(max(0, 1 - (b / (ln * (1 if b > 0 else 1.12))) ** 2))
        for k in range(13):
            for sg in (1, -1):
                b0 = -.27 + .046 * k; b1 = b0 + .105
                if b1 > .34: continue
                sweep("lacing", "Spine3", [c + u * b0 - x * sg * half(b0) * .96, c + u * b1 + x * sg * half(b1) * .96], .0026, .0026, "sinew", seg=4, rings=2)
    harness("harness", "buckskin")
    # A light, for coming home by
    p, _, d = ringed(Vector((0, .02, .99)), 66); p += d * .060 - UP * .10
    lathe("lantern", "Hips", p, UP, ((0, .034), (.004, .044), (.024, .044), (.030, .036), (.031, .0)), "iron", seg=16)
    lathe("lanternGlass", "Hips", p + UP * .030, UP, ((0, .026), (.012, .034), (.035, .037), (.058, .032), (.068, .024), (.069, 0)), "lamp", seg=16)
    lathe("lantern", "Hips", p + UP * .097, UP, ((0, .028), (.004, .038), (.014, .034), (.026, .020), (.040, .020), (.042, .026), (.046, .024), (.048, 0)), "iron", seg=16)
    for k in range(4):
        a = math.pi / 2 * k + .4; o = Vector((math.cos(a), math.sin(a), 0)) * .040; sweep("lantern", "Hips", [p + o + UP * .02, p + o * 1.06 + UP * .062, p + o + UP * .106], .0030, .0030, "iron", seg=5)
    sweep("lantern", "Hips", [p + Vector((.030, 0, .125)), p + Vector((.026, 0, .175)), p + Vector((0, 0, .195)), p + Vector((-.026, 0, .175)), p + Vector((-.030, 0, .125))], .0032, .0032, "iron", seg=5)
    cuff("belt", "Hips", (0, .02, 1.015), (0, .02, 1.065), .012, .008, "leather", rag_=0, dents=0, tris=380)
    for i in range(9):
        a = 40 + 280 * i / 8; p, _, d = ringed(Vector((0, .02, 1.03)), a)
        rag("skirt", "Hips", p + d * .008, (math.cos(math.radians(a)), math.sin(math.radians(a)), 0), r.uniform(.26, .38), .155, d, i * 2.1, mat="buckskin", tris=300, top=.05)
    coat_of("skirtFur", "Hips", [((0, .02, 1.00), 34, 326, 34)], "pelt", r, .11, .0180, .4)
    for s, w in SIDES:
        sh, el, wr, kn, an = side(s, SHOULDER), side(s, ELBOW), side(s, WRIST), side(s, KNEE), side(s, ANKLE)
        limb_coat("furArm", w + "Arm", sh.lerp(el, -.05), sh.lerp(el, .72), 5, 15, "pelt", r, .125, .0200, .55, (s * .55, 0, -1))
        cuff("mitts", w + "ForeArm", el.lerp(wr, .22), el.lerp(wr, .86), .014, .009, "buckskin", front=(0, 0, 1), rag_=.006, tris=460, seed=5 + s)
        limb_coat("furFore", w + "ForeArm", el.lerp(wr, .10), el.lerp(wr, .34), 2, 17, "pelt", r, .080, .0165, .65)
        limb_coat("furFore", w + "ForeArm", el.lerp(wr, .74), el.lerp(wr, .86), 1, 15, "pelt", r, .060, .0140, .65)
        limb_wrap("thongs", w + "ForeArm", el.lerp(wr, .30), el.lerp(wr, .80), 2, 1.5, .0050, "sinew", 20 + s, off=2.6)
        cuff("mukluks", w + "Leg", kn.lerp(an, .24), kn.lerp(an, .93), .014, .010, "buckskin", rag_=.004, tris=620, seed=7 + s)
        limb_coat("furLeg", w + "Leg", kn.lerp(an, .10), kn.lerp(an, .30), 3, 17, "pelt", r, .105, .0180, .6)
        limb_coat("furLeg", w + "Leg", kn.lerp(an, .86), kn.lerp(an, .94), 1, 15, "pelt", r, .060, .0150, .6)
        limb_wrap("thongs", w + "Leg", kn.lerp(an, .32), kn.lerp(an, .90), 2, 2.0, .0055, "sinew", 40 + s, off=3.0)


# ---- Wasteland: everything here is someone's warning ----

def wasteland():
    r = random.Random(59)
    def mask(X, Y, Z):
        A = np.abs(X)
        f = ball(X, Y, Z, (0, -.020, 1.690), (.092, .108, .108))
        f = join(f, ball(X, Y, Z, (0, -.095, 1.632), (.050, .052, .046)), .020)
        f = join(f, disc(A, Y, Z, (.0405, -.112, 1.716), (.30, -1, .04), .0345, .014, .005), .008)
        f = np.maximum(f, -disc(A, Y, Z, (.0430, -.126, 1.7165), (.30, -1, .04), .0270, .013, .003))
        f = join(f, rod(X, Y, Z, (0, -.128, 1.745), (0, -.140, 1.670), .009, .012), .010)
        f = join(f, disc(X, Y, Z, (0, -.146, 1.630), (0, -1, -.30), .025, .018), .008)
        for s in (1, -1): f = join(f, disc(X, Y, Z, (s * .058, -.108, 1.622), (s * .85, -.55, -.25), .027, .020), .010)
        return np.maximum(f, Y - .030)
    field("mask", "Head", mask, (-.12, -.19, 1.56), (.12, .05, 1.82), 3400, "rubber", cell=.0021, rough=.0012, seed=5)
    for s, _ in SIDES:
        n = Vector((s * .30, -1, .04)).normalized(); lathe("lenses", "Head", Vector((s * .0415, -.118, 1.7162)), n, ((0, .0285), (.003, .0282), (.007, .022), (.0095, .011), (.0100, 0)), "lens", seg=18)
        lathe("maskMetal", "Head", Vector((s * .0420, -.122, 1.7165)), n, ((0, .030), (.001, .0355), (.007, .0355), (.008, .0275), (.002, .0270)), "iron", seg=20)
        w = Vector((s * .85, -.55, -.25)).normalized(); p = Vector((s * .058, -.108, 1.622)) + w * .016
        lathe("canisters", "Head", p, w, ((0, .026), (.006, .030), (.008, .039), (.050, .039), (.053, .036), (.054, .026), (.050, .024), (.050, 0)), "hazard", seg=20)
        lathe("maskMetal", "Head", p + w * .024, w, ((-.004, .038), (-.003, .042), (.003, .042), (.004, .038)), "iron", seg=20)
    lathe("maskMetal", "Head", (0, -.160, 1.626), (0, -1, -.30), ((0, .022), (.008, .027), (.012, .027), (.013, .017), (.009, .015), (.009, 0)), "iron", seg=16)
    def shell(X, Y, Z):  # a road crew's hard hat, cut and bolted
        f = ball(X, Y, Z, (0, .012, 1.765), (.118, .138, .112)); f = f - .006 * np.clip(1 - np.abs(np.abs(X) - .030) / .008, 0, 1) - .008 * np.clip(1 - np.abs(X) / .010, 0, 1)
        q = np.sqrt((X / .118) ** 2 + ((Y - .012) / .138) ** 2)
        peak = np.maximum(np.abs(Z - (1.782 - .16 * np.clip(q - 1, 0, 1))) - .0042, np.maximum((q - 1.10 - .30 * np.clip(-(Y + .06) / .08, 0, 1)) * .12, -(q - .9)))
        f = join(f, peak, .008); f = np.maximum(f, -ball(X, Y, Z, (0, .012, 1.763), (.110, .130, .104)))
        return np.maximum(f, 1.778 - .30 * np.clip(Y - .02, 0, .3) - Z - .006 * np.clip(-Y, 0, 1))
    field("hardhat", "Head", shell, (-.16, -.20, 1.68), (.16, .19, 1.90), 2300, "hazard", cell=.0030, rough=.0016, seed=7)
    for i in range(9):  # someone gave it a crest: rebar
        t = i / 8; horn("crest", "Head", (0, -.085 + .200 * t, 1.872 + .010 * math.sin(math.pi * t) - .030 * abs(t - .4)), (r.uniform(-.15, .15), -.5 + 1.5 * t, 1.1), .085 + .055 * math.sin(math.pi * t), .0062, (0, .3, 0), seg=6, rings=8, mat="iron", seed=i, blunt=.55)
    lathe("lamp", "Head", (.098, -.055, 1.800), (.35, -1, .10), ((-.030, .012), (-.024, .022), (.010, .027), (.014, .029), (.018, .029), (.018, .024), (.014, 0)), "iron", seg=16)
    lathe("lampGlass", "Head", (.098, -.055, 1.800) + Vector((.35, -1, .10)).normalized() * .013 if False else Vector((.098, -.055, 1.800)) + Vector((.35, -1, .10)).normalized() * .013, (.35, -1, .10), ((0, .0235), (.004, .021), (.007, .010), (.0075, 0)), "lens", seg=16)
    # A road sign for a breastplate, another behind
    for nm, fr, a, b, hf, mt, off in (("sign", (0, -1, 0), 1.165, 1.445, 56, "roadsign", .030), ("signBack", (0, 1, 0), 1.13, 1.47, 50, "hazard", .022)):
        cuff(nm, "Spine3", (0, .02, a), (0, .02, b), off, .008, mt, front=fr, half=hf, rag_=.012, dents=9, tris=1100, seed=4)
    for x, z in ((.095, 1.415), (-.095, 1.415), (.095, 1.195), (-.095, 1.195)):
        q, _ = stick_on((x, .0, z), (x * 2, -1, 0), .3); lathe("bolts", "Spine3", q + Vector((x * .3, -.034, 0)), (x * 2, -1, 0), ((-.012, .010), (.006, .010), (.007, .0065), (.014, .0065), (.015, 0)), "iron", seg=6)
    harness("harness", "rubber")
    # Something from the plant, still warm, in a cage on the back
    c = Vector((0, .270, 1.13))
    lathe("reactor", "Spine3", c, UP, ((0, .030), (.004, .082), (.030, .086), (.050, .078), (.054, .060), (.055, 0)), "iron", seg=20)
    lathe("ooze", "Spine3", c + UP * .052, UP, ((0, .062), (.010, .064), (.250, .064), (.260, .060), (.261, 0)), "ooze", seg=20)
    lathe("reactor", "Spine3", c + UP * .310, UP, ((0, .060), (.004, .078), (.024, .086), (.048, .080), (.062, .050), (.066, .024), (.092, .022), (.094, 0)), "hazard", seg=20)
    for k in range(6):
        a = math.pi / 3 * k; o = Vector((math.cos(a), math.sin(a), 0)) * .076; sweep("reactor", "Spine3", [c + o + UP * .035, c + o * 1.05 + UP * .18, c + o + UP * .325], .0068, .0068, "iron", seg=6)
    for z in (.135, .235): sweep("reactor", "Spine3", [c + UP * z + Vector((math.cos(a), math.sin(a), 0)) * .080 for a in (2 * math.pi * i / 18 for i in range(19))], .0055, .0055, "iron", seg=6)
    plank("reactor", "Spine3", (0, .190, 1.30), UP, (0, 1, 0), .40, .19, .012, "iron", 5)
    for s in (1, -1): sweep("hoses", "Spine3", [c + Vector((s * .05, .02, .36)), (s * .135, .20, 1.60), (s * .150, .03, 1.590), (s * .115, -.10, 1.505), (s * .085, -.165, 1.44)], .0115, .0115, "rubber", seg=8, rings=40)
    sweep("aerial", "Spine3", [c + Vector((-.075, 0, .33)), c + Vector((-.085, .01, .60)), c + Vector((-.10, .05, .90))], .0040, .0016, "iron", seg=5)
    q, _ = stick_on((-.055, 0, 1.10), (0, -1, 0), .3)  # it clicks
    lathe("geiger", "Hips", (-.085, -.170, 1.00), (-.15, -1, .1), ((-.02, .040), (.012, .040), (.016, .043), (.022, .043), (.023, .036), (.018, .034), (.018, 0)), "iron", seg=18)
    lathe("geigerDial", "Hips", Vector((-.085, -.170, 1.00)) + Vector((-.15, -1, .1)).normalized() * .0185, (-.15, -1, .1), ((0, .0345), (.0015, .033), (.002, 0)), "lens", seg=18)
    for i in range(8):
        a = 62 + 236 * i / 7; p, _, d = ringed(Vector((0, .02, 1.03)), a)
        rag("apron", "Hips", p + d * .010, (math.cos(math.radians(a)), math.sin(math.radians(a)), 0), r.uniform(.40, .62), .175, d, i * 2.3 + 1, mat="suit", tris=360, top=.05)
    cuff("belt", "Hips", (0, .02, 1.005), (0, .02, 1.050), .020, .010, "rubber", rag_=0, dents=0, tris=380)
    # Tyres, for shoulders
    for s, w in SIDES:
        sh, el, wr, kn, an = side(s, SHOULDER), side(s, ELBOW), side(s, WRIST), side(s, KNEE), side(s, ANKLE)
        d = (el - sh).normalized(); up = Vector((s * .75, 0, .66)); up = (up - d * up.dot(d)).normalized(); y = d.cross(up)
        for k, (t, rad, hw) in enumerate(((.08, .112, .046), (.44, .098, .042))):
            o = sh.lerp(el, t); v, N, M = [], 40, 9
            prof = [(-1, .74), (-1.02, .90), (-.86, 1.0), (-.30, 1.03), (.30, 1.03), (.86, 1.0), (1.02, .90), (1, .74), (0, .86)]
            for i in range(N + 1):
                a = math.radians(-112 + 224 * i / N); e = up * math.cos(a) + y * math.sin(a); tread = 1.0 + (.055 if i % 2 else 0)
                for j, (q, z) in enumerate(prof): v.append(o + d * q * hw + e * rad * (z * (tread if 2 <= j <= 5 else 1)))
            f = [(i * M + j, i * M + (j + 1) % M, (i + 1) * M + (j + 1) % M, (i + 1) * M + j) for i in range(N) for j in range(M)] + [tuple(range(M)), tuple(range(N * M, N * M + M))]
            m = make(v, f); fix(m); keep(m, "tyres", w + "Arm", "rubber")
        for i in range(5): horn("rebar", w + "Arm", sh.lerp(el, .02 + .03 * i) + up * .100 + y * (.05 - .026 * i), up + y * (.45 - .22 * i) + d * r.uniform(-.35, .1), r.uniform(.07, .12), .0065, (0, 0, .2), seg=6, rings=7, mat="iron", seed=i, blunt=.6)
        cuff("bracers", w + "ForeArm", el.lerp(wr, .16), el.lerp(wr, .84), .020, .007, "hazard" if s > 0 else "roadsign", front=(s * .55, .3, .8), half=98, rag_=.008, dents=6, tris=640, flare=-.004, seed=6 + s)
        for t in (.30, .70): cuff("bracerStraps", w + "ForeArm", el.lerp(wr, t - .05), el.lerp(wr, t + .05), .012, .006, "rubber", rag_=0, dents=0, tris=230)
        cuff("greaves", w + "Leg", kn.lerp(an, .06), kn.lerp(an, .84), .022, .008, "roadsign" if s > 0 else "hazard", half=78, rag_=.010, dents=7, tris=820, seed=9 + s)
        cuff("knees", w + "Leg", kn + UP * -.055, kn + UP * .065, .034, .011, "rubber", half=72, rag_=.0, dents=0, tris=360, bulge=.016)
        for t in (.28, .68): cuff("greaveStraps", w + "Leg", kn.lerp(an, t - .035), kn.lerp(an, t + .035), .014, .007, "rubber", rag_=0, dents=0, tris=240)


# ---- Cold Shoulder: what goes with the backless jumper (tools/fit_knit.py), not a biome ----

def knit():
    """Made on the female body with the jumper on; fit_knit.py carries it over to the male one. The trousers bend with
    the body, so they're marked for every bone ("*") and get its weights there."""
    r = random.Random(61)
    bpy.ops.wm.obj_import(filepath=ARGS[1].replace(".obj", "_bare.obj")); o = bpy.context.selected_objects[0]
    o.data.transform(o.matrix_world); o.matrix_world = Matrix()
    bm = bmesh.new(); bm.from_mesh(o.data); bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=.0002)
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if any(v.co.z > 1.13 or v.co.z < .09 or abs(v.co.x) > .30 for v in f.verts)], context="FACES")
    bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], plane_co=(0, 0, .992), plane_no=(0, .10, 1), clear_outer=True)
    bm.to_mesh(o.data); bm.free()
    cook(o, ("SUBSURF", dict(levels=2, render_levels=2, boundary_smooth="PRESERVE_CORNERS")), ("SMOOTH", dict(factor=.5, iterations=4)))
    for v, n in [(v, v.normal.copy()) for v in o.data.vertices]:
        z = v.co.z; low = max(0, min(1, (.80 - z) / .12)); calf = max(0, min(1, (.55 - z) / .2)); knee = math.exp(-((z - .56) / .10) ** 2)
        fold = (rnd((v.co.x * 7, v.co.y * 7, z * 26), 1, 3) * .55 + rnd((v.co.x * 5, v.co.y * 5, z * 48 + v.co.x * 30), 1, 8) * .45)
        v.co += n * (.0045 + low * (.010 + .006 * calf + .011 * fold * (.55 + .8 * knee + .5 * calf)) + (.0022 if z > .965 else 0))
    keep(o, "trousers", "*", "canvas", 9000)
    # A belt slung over it, and what hangs there
    a, b = Vector((0, .045, .900)), Vector((.012, .045, .948))
    cuff("belt", "Hips", a, b, .008, .008, "leather", rag_=0, dents=0, tris=420)
    p, _ = stick_on((-.045, .045, .925), (-.2, -1, 0), .3); lathe("buckle", "Hips", p + Vector((-.002, -.014, 0)), (-.2, -1, 0), ((0, .024), (.002, .030), (.007, .030), (.008, .024), (.004, .020), (.004, 0)), "brass", seg=6)
    for a_, z, w_, h_ in ((-62, .895, .040, .052), (-100, .900, .046, .060), (112, .880, .044, .056)):
        p, _, d = ringed(Vector((0, .045, z)), a_); c_, x = p + d * .030, d.cross(UP).normalized()
        def pouch(X, Y, Z):
            q = [X - c_.x, Y - c_.y, Z - c_.z]; dot = lambda v: q[0] * v.x + q[1] * v.y + q[2] * v.z
            u, n_, t = np.abs(dot(x)) - w_ + .012, np.abs(dot(d)) - .022 + .010, np.abs(dot(UP)) - h_ + .012
            return np.sqrt(np.maximum(u, 0) ** 2 + np.maximum(n_, 0) ** 2 + np.maximum(t, 0) ** 2) - .012 - .003 * (dot(UP) > .012)
        field("pouches", "Hips", pouch, tuple(c_ - Vector((.09, .09, .08))), tuple(c_ + Vector((.09, .09, .08))), 420, "canvasTan", cell=.004, rough=.004, seed=z * 9)
        lathe("studs", "Hips", c_ + d * .0225 + UP * .004, d, ((-.004, .006), (.002, .006), (.004, .003), (.0045, 0)), "brass", seg=9)
    # Tied at the nape, with whatever was in her pockets
    for s, ln in ((1, .30), (-1, .40)):
        q = [stick_on((s * (.012 + .010 * t), .03, 1.475 - ln * t), (0, 1, 0), .3)[0] + Vector((0, .010, 0)) for t in (0, .25, .5, .75, 1)]
        sweep("napeCord", "Spine3", q, .0038, .0034, "leather", seg=6, rings=26)
        lathe("casings", "Spine3", q[-1] + UP * .006, (0, 0, -1), ((0, .004), (.004, .0062), (.040, .0062), (.041, .0070), (.044, .0070), (.045, 0)), "brass", seg=10)
        sweep("napeCord", "Spine3", [q[0], q[0] + Vector((s * .035, .012, .020)), q[0] + Vector((s * .058, .004, -.006)), q[0] + Vector((s * .030, .008, -.018)), q[0]], .0040, .0040, "leather", seg=6, rings=22)
    lathe("casings", "Spine3", stick_on((.0, .03, 1.475), (0, 1, 0), .3)[0] + Vector((0, .004, 0)), (0, 1, 0), ((0, .012), (.004, .015), (.010, .012), (.011, 0)), "leather", seg=10)
    for s, w in SIDES:
        kn, an, hp = side(s, KNEE), side(s, ANKLE), Vector((s * .105, .026, .93))
        # Leg warmers, from the same wool
        for k, (t0, t1, off) in enumerate(((.30, .50, .026), (.44, .66, .029), (.60, .82, .027))): cuff("legWarmers", w + "Leg", kn.lerp(an, t1), kn.lerp(an, t0), off, .009, "wool", half=187, rag_=0, dents=4, tris=760, bulge=.012, seed=k + s)
        if s > 0:
            for t in (.42, .58): cuff("thighRig", w + "UpLeg", hp.lerp(kn, t - .035), hp.lerp(kn, t + .035), .021, .006, "leather", rag_=0, dents=0, tris=280)
            p, _ = stick_on(hp.lerp(kn, .47), (1, -.12, 0), .12); d, u = Vector((1, -.12, 0)).normalized(), (hp - kn).normalized(); x = u.cross(d)
            plank("holster", w + "UpLeg", p + d * .030, u, d, .235, .082, .010, "leather", 4, tris=160)
            for q0, q1, wd, m_ in ((-.090, .070, .030, "iron"), (.055, .135, .034, "barkstrip")): plank("sidearm", w + "UpLeg", p + d * .044 + u * (q0 + q1) / 2 + x * (.012 if q0 > 0 else 0), u + x * (.35 if q0 > 0 else 0), d, q1 - q0, wd, .022, m_, 9)
            plank("holster", w + "UpLeg", p + d * .056 - u * .030, u, d, .130, .070, .008, "leather", 6, tris=160)
        else:
            cuff("kneePlate", w + "Leg", kn + UP * -.060, kn + UP * .062, .030, .007, "roadsign", half=66, rag_=.010, dents=5, tris=560, bulge=.014, seed=3)
            for z in (-.035, .040): cuff("kneeStraps", w + "Leg", kn + UP * (z - .010), kn + UP * (z + .010), .024, .005, "leather", rag_=0, dents=0, tris=260)
    el, wr = side(1, ELBOW), side(1, WRIST)
    for k in range(5): cuff("wraps", "LeftForeArm", el.lerp(wr, .10 + .15 * k), el.lerp(wr, .29 + .15 * k), .007 + .003 * (k % 2), .005, "linen", front=(r.uniform(-.5, .5), 0, 1), rag_=.005, dents=5, tris=300, seed=20 + k)
    sweep("bangles", "RightForeArm", [side(-1, ELBOW).lerp(side(-1, WRIST), .66) + Vector((0, 0, 0)) + (Vector((0, .75, .66)) * math.cos(a) + Vector((.72, .45, -.52)) * math.sin(a)).normalized() * .043 for a in (2 * math.pi * i / 16 for i in range(17))], .0050, .0050, "brass", seg=6)


# ---- The dead samurai, and his katana: not a biome ----

def panel(name, bone, top, down, out_, width, length, rows, mat="lames", taper=0.0, step=.0045, thick=.007, bow=.12):
    """Armour that hangs: rows of lacquered plates laced together, each lapping the one above, bowed across."""
    d = Vector(down).normalized(); n = Vector(out_); n = (n - d * n.dot(d)).normalized(); x = d.cross(n); top = Vector(top); C, h = 9, length / rows; parts = []
    for i in range(rows):
        v = []
        for side_ in (1, 0):
            for t in (-.12, .5, 1.0):
                w = width * (1 + taper * (i + t) / rows)
                for c in range(C):
                    u = c / (C - 1) * 2 - 1
                    v.append(top + d * h * (i + t) + x * u * w / 2 + n * (step * i + .004 * t - bow * w * u * u / 2 + side_ * thick))
        k = 3 * C; f = []
        for a in range(2):
            for c in range(C - 1):
                q = a * C + c; f += [(q, q + 1, q + C + 1, q + C), (k + q, k + q + C, k + q + C + 1, k + q + 1)]
        for c in range(C - 1): f += [(c, k + c, k + c + 1, c + 1), (2 * C + c, 2 * C + c + 1, k + 2 * C + c + 1, k + 2 * C + c)]
        for a in range(2): f += [(a * C, a * C + C, k + a * C + C, k + a * C), (a * C + C - 1, k + a * C + C - 1, k + a * C + 2 * C - 1, a * C + 2 * C - 1)]
        parts.append((v, f))
    return bundle(name, bone, parts, mat)


def arrow(at, way, length, r, name="arrows", bone="Spine3"):
    """Stuck in, at an angle, the feathers outward."""
    at, w = Vector(at), Vector(way).normalized(); q = at + w * length; fl = []
    sweep(name, bone, [at - w * .05, q], .0040, .0040, "stalk", seg=6, rings=2)
    for k in range(3):
        c = 2.094 * k + r.uniform(0, 2); m = (w.orthogonal() * math.cos(c) + w.cross(w.orthogonal()) * math.sin(c)).normalized()
        ribbon(None, None, [q - w * .085 + m * .006, q - w * .050 + m * .014, q - w * .010 + m * .015], [.007, .0125, .009], w.cross(m), None, ridge=.05, out=fl)
    bundle("fletching", bone, fl, "feather")


def hilt(name, bone, at, way, edge, length, k=1.0):
    """A sword's handle: ray skin, wrapped crosswise in cord, capped at both ends. at: under the guard; way: to the pommel."""
    at, d, e = Vector(at), Vector(way).normalized(), Vector(edge); e = (e - d * e.dot(d)).normalized(); x = d.cross(e)
    rx, ry = .0105 * k, .0158 * k; waist = lambda t: 1 - .10 * math.sin(math.pi * t)
    def tube(nm, t0, t1, grow, mat, rings=8, seg=16):
        v = []
        for i in range(rings):
            t = t0 + (t1 - t0) * i / (rings - 1)
            for j in range(seg): a = 2 * math.pi * j / seg; v.append(at + d * length * t + (x * math.cos(a) * (rx + grow) + e * math.sin(a) * (ry + grow)) * waist(t))
        f = [(i * seg + j, i * seg + (j + 1) % seg, (i + 1) * seg + (j + 1) % seg, (i + 1) * seg + j) for i in range(rings - 1) for j in range(seg)] + [tuple(range(seg - 1, -1, -1)), tuple(range((rings - 1) * seg, rings * seg))]
        bundle(nm, bone, [(v, f)], mat)
    tube(name, .0, 1.0, 0, "ray"); tube(name + "Fittings", -.005, .055, .0026, "tsuba", 3); tube(name + "Fittings", .945, 1.02, .0030, "tsuba", 4)
    turns = length / .030
    for s, ph in ((1, 0), (-1, 0), (1, math.pi), (-1, math.pi)):
        n = int(turns * 7); pts = []
        for i in range(n + 1):
            t = .055 + .89 * i / n; a = ph + s * math.pi * turns * i / n; lift = .0012 + .0009 * math.cos(a * 2) * s
            pts.append(at + d * length * t + (x * math.cos(a) * (rx + lift) + e * math.sin(a) * (ry + lift)) * waist(t))
        sweep(name + "Cord", bone, pts, .0036 * k, .0036 * k, "cord", seg=5, rings=n + 1)


def guard(name, bone, at, way, rad):
    lathe(name, bone, at, way, ((-.0032, rad * .30), (-.0032, rad * .84), (-.0045, rad * .90), (-.0040, rad), (.0040, rad), (.0045, rad * .90), (.0032, rad * .84), (.0032, rad * .30)), "tsuba", seg=28)


KATANA = dict(length=.690, start=.100, bend=.034, wide=.0310, tip=.0225)


def katana():
    """In the hand's own space, like the game's machete: the blade up Z from the grip, its edge to -Y."""
    r = random.Random(71); K = KATANA; L, n = K["length"], 74
    ring = []
    for i in range(n):
        s = i / (n - 1); z = K["start"] + L * s; w = K["wide"] + (K["tip"] - K["wide"]) * s; t = .0078 - .0024 * s
        c = K["bend"] * s * s; point = max(0, (s - .935) / .065); back, edge = c + w / 2, c - w / 2
        edge = edge + (back - edge) * point ** 1.7; z += .0  # the edge sweeps up to meet the back
        nick = max(0, rnd((0, 0, z), 46, 3) - .33) * .012 * (point == 0); edge += nick
        t *= 1 - point ** 2 * .85; w = back - edge
        ring.append([Vector((x * t, back - w * y, z)) for x, y in ((0, 0), (.36, .05), (.5, .36), (0, 1), (-.5, .36), (-.36, .05))])
    parts = []
    for j in range(6):  # each face its own strip, so the ridges stay crisp
        a, b = j, (j + 1) % 6; v = [q for g in ring for q in (g[a], g[b])]; f = [(i * 2, i * 2 + 1, i * 2 + 3, i * 2 + 2) for i in range(n - 1)]
        p = ring[8]; nrm = (p[b] - p[a]).cross(ring[9][a] - p[a]); out_ = (p[a] + p[b]) / 2 - sum(p, Vector()) / 6
        parts.append((v, f if nrm.dot(out_) > 0 else [q[::-1] for q in f]))
    v, f = [], []
    for a, b in parts: k = len(v); v += a; f += [tuple(i + k for i in q) for q in b]
    keep(make(v, f), "blade", "Hips", "blade")
    z = K["start"]
    v = [Vector((sx * .0056, (sy * .0168), z + h)) for h in (-.012, .024) for sx, sy in ((1, 1), (1, -.6), (0, -1), (-1, -.6), (-1, 1))]
    bundle("habaki", "Hips", [(v, [(i, (i + 1) % 5, 5 + (i + 1) % 5, 5 + i) for i in range(5)] + [(4, 3, 2, 1, 0), (5, 6, 7, 8, 9)])], "brass")
    guard("tsuba", "Hips", (0, 0, z - .015), UP, .0385)
    hilt("hilt", "Hips", (0, 0, z - .019), -UP, (0, -1, 0), .262)
    for x, t in ((1, .36), (-1, .62)): lathe("menuki", "Hips", (x * .0085, 0, z - .019 - .262 * t), (x, 0, 0), ((0, .0062), (.0035, .0056), (.0055, .0030), (.006, 0)), "brass", seg=10)


def samurai():
    r = random.Random(67)
    # The helmet: ribbed iron, a peak, a neck guard, and what's left of a crescent
    def bowl(X, Y, Z):
        f = ball(X, Y, Z, (0, .014, 1.768), (.124, .144, .122)); an = np.arctan2(X, -(Y - .014)); up = np.clip((1.875 - Z) / .05, 0, 1)
        f = f - .0042 * np.clip(np.cos(an * 18) * 1.6 - .5, 0, 1) * up
        q = np.sqrt((X / .124) ** 2 + ((Y - .014) / .144) ** 2)
        peak = np.maximum(np.abs(Z - (1.785 - .24 * np.clip(q - 1, 0, 1))) - .0040, np.maximum((q - 1.06 - .32 * np.clip(-(Y + .05) / .09, 0, 1)) * .13, np.maximum(-(q - .9), Y + .035)))
        f = join(f, peak, .008); f = np.maximum(f, -ball(X, Y, Z, (0, .014, 1.766), (.115, .135, .113)))
        return np.maximum(f, 1.778 - Z)
    field("kabuto", "Head", bowl, (-.17, -.22, 1.70), (.17, .18, 1.91), 3400, "blackened", cell=.0030, rough=.0012, seed=3)
    lathe("kabutoGold", "Head", (0, .014, 1.884), UP, ((0, .024), (.004, .026), (.008, .018), (.016, .016), (.020, .009), (.018, 0)), "brass", seg=16)
    for i in range(4):
        rad, z = .134 + .017 * i, 1.782 - .030 * i; v, N = [], 30
        for j in range(N + 1):
            a = math.radians(58 + 244 * j / N); o = Vector((math.sin(a), -math.cos(a) * 1.10, 0))
            for q, h in ((0, 0), (.014, -.036), (.021, -.036), (.007, 0)): v.append(Vector((0, .014, z + h)) + o * (rad + q))
        f = [(j * 4 + k, j * 4 + (k + 1) % 4, j * 4 + 4 + (k + 1) % 4, j * 4 + 4 + k) for j in range(N) for k in range(4)] + [(3, 2, 1, 0), (N * 4, N * 4 + 1, N * 4 + 2, N * 4 + 3)]
        bundle("shikoro", "Head", [(v, f)], "lames")
    horns = []
    for s, pts in ((1, ((.012, 1.815), (.052, 1.842), (.092, 1.893), (.108, 1.960), (.092, 2.030))), (-1, ((.012, 1.815), (.052, 1.842), (.088, 1.886), (.099, 1.920)))):
        w = (.012, .019, .021, .016, .001) if s > 0 else (.012, .019, .020, .013)
        ribbon(None, None, [(s * x, -.158 - .10 * (z - 1.815), z) for x, z in pts], w, (0, -1, 0), None, ridge=.10, thick=.0022, out=horns)
    bundle("crescent", "Head", horns, "brass")
    lathe("kabutoGold", "Head", (0, -.150, 1.816), (0, -1, .2), ((0, .022), (.006, .022), (.010, .014), (.013, 0)), "brass", seg=16)
    for s, _ in SIDES: panel("shikoro", "Head", (s * .134, -.066, 1.796), (s * .12, 0, -1), (s * .45, -1, .05), .050, .052, 1, "blackened", bow=-.45)
    # Under it, the man, some of him, and an iron grin over the rest
    k = 1.24
    field("face", "Head", lambda X, Y, Z: skull(X / k, (Y + .018) / k, 1.70 + (Z - 1.704) / k) * k, (-.12, -.17, 1.60), (.12, .06, 1.84), 3000, "face", cell=.0021, rough=.0016, seed=9)
    for s, _ in SIDES: lathe("eyes", "Head", (s * .0450, -.088, 1.7255), (s * .12, -1, 0), ((0, .0085), (.003, .0078), (.006, .0048), (.0075, 0)), "ember2", seg=14)
    def menpo(X, Y, Z):  # cheek guards, a hooked nose, a jutting chin, and a snarl cut through it
        A = np.abs(X); f = ball(X, Y, Z, (0, -.034, 1.650), (.083, .106, .074))
        f = np.maximum(f, (A * .80 - (Z - 1.585) * .42 - .045))                                      # the jaw draws in
        f = join(f, rod(X, Y, Z, (0, -.128, 1.716), (0, -.164, 1.678), .0085, .0135), .012)          # nose
        f = join(f, rod(A, Y, Z, (.012, -.150, 1.674), (.019, -.143, 1.672), .0085, .0080), .006)
        f = join(f, rod(A, Y, Z, (.030, -.128, 1.690), (.072, -.078, 1.704), .0100, .0085), .012)    # cheekbones
        f = join(f, rod(A, Y, Z, (.020, -.142, 1.668), (.050, -.106, 1.622), .0062, .0062), .007)    # the crease of the snarl
        f = join(f, ball(X, Y, Z, (0, -.120, 1.592), (.027, .030, .020)), .014)
        f = np.maximum(f, -ball(A, Y, Z, (.018, -.140, 1.640 ), (.033, .030, .0125)))
        f = np.maximum(f, -ball(X, Y, Z, (0, -.030, 1.650), (.076, .097, .067)))
        return np.maximum(np.maximum(f, Z - (1.712 - .30 * np.clip(A - .012, 0, .022) + .30 * np.clip(A - .050, 0, .03))), Y - .010)
    field("menpo", "Head", menpo, (-.11, -.20, 1.55), (.11, .04, 1.74), 3000, "sayalac", cell=.0020, rough=.0008, seed=5)
    for i in range(8):
        x = (i - 3.5) * .0100
        for up, z in ((-1, 1.6515), (1, 1.6285)): horn("teeth", "Head", (x, -.131 + 5.5 * x * x, z), (x * 2, -.10, up), .0125 if i not in (0, 7) else .020, .0044, (0, 0, 0), seg=6, rings=4, mat="tooth", seed=i, blunt=.45)
    hair = []
    for s, _ in SIDES:
        for i in range(11): tuft(hair, (s * (.012 + .0042 * i), -.150 + .0030 * i, 1.6655 - .0006 * i), (s * .15, -1, 0), (s * .45, -.05, -1), r.uniform(.034, .055), .0026, r, .18)
    for i in range(14): tuft(hair, (r.uniform(-.020, .020), -.142, 1.584), (0, -1, -.2), (0, -.12, -1), r.uniform(.045, .085), .0030, r, .12)
    bundle("whiskers", "Head", hair, "pelt")
    for i in range(3): cuff("throat", "Spine3", (0, .012, 1.522 - .020 * i), (0, .012, 1.552 - .020 * i), .006 + .006 * i, .006, "lames", rag_=0, dents=0, tris=330, flare=.006)
    # The cuirass, laced plate over laced plate
    for i in range(5): cuff("dou", "Spine3" if i else "Hips", (0, .02, 1.055 + .058 * i), (0, .02, 1.120 + .058 * i), .020 + .003 * (i == 4), .008, "lames", rag_=.002, dents=1, tris=640, flare=.005, seed=i)
    for fr, z, hf in (((0, -1, 0), 1.462, 44), ((0, 1, 0), 1.500, 46)):
        cuff("dou", "Spine3", (0, .02, 1.325), (0, .02, z), .024, .008, "blackened", front=fr, half=hf + 14, rag_=.004, dents=5, tris=700, seed=8)
    for s, _ in SIDES:
        strap("douStraps", "Spine3", [((s * .085, 0, 1.41), (s * .1, -1, 0)), ((s * .100, 0, 1.46), (s * .1, -1, .4)), ((s * .105, .02, 1.50), (0, -.3, 1)), ((s * .100, .06, 1.48), (0, .8, 1)), ((s * .090, .05, 1.42), (0, 1, .1))], .042, "blackened", off=.012)
        for z in (1.40, 1.43): p, _ = stick_on((s * .080, 0, z), (0, -1, 0), .3); lathe("rivets", "Spine3", p + Vector((0, -.030, 0)), (0, -1, 0), ((-.004, .009), (.003, .009), (.006, .005), (.007, 0)), "brass", seg=10)
    # What killed him
    p, _ = stick_on((-.078, 0, 1.215), (-.35, -1, 0), .3); c = p + Vector((-.006, -.016, 0))
    def wound(X, Y, Z):
        d = ball(X, Y, Z, c, (.058, .030, .078)); return d + .004 * np.sin(Z * 210 + X * 60)
    field("wound", "Spine3", wound, tuple(c - Vector((.08, .06, .10))), tuple(c + Vector((.08, .06, .10))), 700, "maw_belly", cell=.0036, rough=.004, seed=2)
    for i in range(4):
        z = c.z - .048 + .032 * i; sweep("ribs", "Spine3", [(c.x + .060, c.y + .006, z - .010), (c.x + .022, c.y - .030, z), (c.x - .024, c.y - .028, z + .008), (c.x - (.062 if i != 1 else .034), c.y + .010, z + .016)], .0075, .0058, "bone", seg=8, rings=14, rough=.10, seed=i)
    arrow(c + Vector((.150, .010, .150)), (.42, -1, .30), .30, r)
    for x, z, w, ln in ((-.10, 1.43, (-.35, 1, .45), .34), (.045, 1.30, (.25, 1, .15), .30), (-.02, 1.20, (-.15, 1, .55), .32)): arrow(stick_on((x, 0, z), (0, 1, 0), .3)[0] + Vector((0, .030, 0)), w, ln, r)
    # Sash, skirt plates, and the banner he still carries
    cuff("sash", "Hips", (0, .02, 1.012), (0, .02, 1.068), .026, .010, "silk", rag_=.0, dents=0, tris=460, seed=3)
    q, _ = stick_on((-.030, 0, 1.040), (0, -1, 0), .3); lathe("sash", "Hips", q + Vector((-.030, -.040, 0)), (1, 0, .1), ((0, .012), (.006, .021), (.030, .023), (.054, .020), (.060, .010)), "silk", seg=14)
    for x, ln, sd in ((-.045, .34, 1.0), (.005, .27, 3.1)): rag("sashEnds", "Hips", q + Vector((x + .02, -.036, -.005)), (1, 0, 0), ln, .062, (0, -1, 0), sd, mat="silk", tris=260)
    for a, rows, ln, wd in ((-26, 3, .125, .125), (26, 3, .125, .125), (78, 5, .215, .150), (127, 5, .225, .150), (180, 5, .230, .155), (233, 5, .225, .150), (282, 5, .215, .150)):
        p, _, d = ringed(Vector((0, .02, 1.000)), a); panel("kusazuri", "Hips", p + d * .034 + UP * .012, Vector((0, 0, -1)) + d * .20, d, wd, ln, rows, taper=.12)
    pole = Vector((.075, .215, 1.06)); sweep("pole", "Spine3", [pole, pole + UP * .55, pole + UP * 1.12 + Vector((0, .015, 0))], .0115, .0095, "ashwood", seg=9)
    sweep("pole", "Spine3", [pole + Vector((.02, .013, 1.085)), pole + Vector((-.33, .013, 1.085))], .0075, .0065, "ashwood", seg=7, rings=6)
    for z in (1.14, 1.38): plank("poleBracket", "Spine3", (.075, .185, z), (1, 0, 0), (0, 1, 0), .075, .036, .030, "iron", 4)
    rag("banner", "Spine3", pole + Vector((-.160, .010, 1.080)), (1, 0, 0), .82, .300, (0, 1, 0), 2.4, mat="banner", tris=900)
    # Scabbards: the long one is empty
    m = [(.168, -.115, 1.052), (.205, .060, 1.005), (.222, .260, .935), (.226, .520, .815)]
    sweep("saya", "Hips", m, .0185, .0150, "sayalac", seg=12, rings=26); d = (Vector(m[0]) - Vector(m[1])).normalized()
    lathe("sayaFittings", "Hips", Vector(m[0]) - d * .010, d, ((0, .0195), (.002, .0220), (.018, .0220), (.020, .0190), (.012, .0130), (.012, 0)), "brass", seg=16)
    e = (Vector(m[3]) - Vector(m[2])).normalized(); lathe("sayaFittings", "Hips", Vector(m[3]) - e * .030, e, ((0, .0165), (.002, .0185), (.030, .0175), (.036, .010), (.037, 0)), "brass", seg=14)
    sweep("sayaCord", "Hips", [(.205, .060, 1.027), (.232, .070, .995), (.222, .085, .930), (.215, .060, .885)], .0050, .0040, "cord", seg=6)
    w = [Vector((.128, -.150, 1.040)), Vector((.176, .040, .960)), Vector((.196, .260, .860))]; d = (w[0] - w[1]).normalized()
    sweep("saya", "Hips", w, .0170, .0140, "sayalac", seg=12, rings=18); guard("sayaFittings", "Hips", w[0] + d * .006, d, .030); hilt("wakizashi", "Hips", w[0] + d * .010, d, (0, 0, -1), .165, .95)
    for s, wd in SIDES:
        sh, el, wr, kn, an = side(s, SHOULDER), side(s, ELBOW), side(s, WRIST), side(s, KNEE), side(s, ANKLE)
        d = (el - sh).normalized(); up = Vector((s * .75, 0, .66)); up = (up - d * up.dot(d)).normalized()
        panel("sode", wd + "Arm", sh + up * .092 - d * .030, d, up, .205, .250, 6 if s > 0 else 4, taper=.10, step=.0052, bow=.16)  # one has lost its last rows
        panel("sodeCap", wd + "Arm", sh + up * .097 - d * .050, d, up, .200, .034, 1, "blackened", bow=.16)
        for t in (.18, .80): cuff("sodeCord", wd + "Arm", sh.lerp(el, t - .02), sh.lerp(el, t + .02), .010, .006, "silk", rag_=0, dents=0, tris=200)
        fd = (wr - el).normalized(); fo = Vector((s * .6, .35, .75)); fo = (fo - fd * fo.dot(fd)).normalized(); fs = fd.cross(fo)
        cuff("kote", wd + "ForeArm", el.lerp(wr, .10), el.lerp(wr, .94), .008, .005, "linen", front=tuple(fo), rag_=.006, dents=4, tris=520, seed=4 + s)
        for i in range(-2, 3):
            a = i * .52; o = fo * math.cos(a) + fs * math.sin(a); h, _ = stick_on(el.lerp(wr, .52), o, near("ForeArm")); plank("koteSplints", wd + "ForeArm", h + o * .017, fd, o, .165 - .012 * abs(i), .019, .007, "blackened", 50 + i + 7 * s, tris=90)
        for t in (.22, .82): cuff("koteStraps", wd + "ForeArm", el.lerp(wr, t - .03), el.lerp(wr, t + .03), .018, .005, "silk", front=tuple(fo), rag_=0, dents=0, tris=220)
        th = side(s, (.108, .02, .885)); h, _ = stick_on(th, (s * .25, -1, 0), .2); panel("haidate", wd + "UpLeg", h + Vector((s * .004, -.020, 0)), (s * .02, -.03, -1), (s * .25, -1, 0), .158, .215, 5, taper=-.10, bow=.30)
        cuff("suneate", wd + "Leg", kn.lerp(an, .10), kn.lerp(an, .88), .014, .007, "blackened", half=84, rag_=.004, dents=5, tris=700, seed=9 + s)
        for i in (-1, 0, 1):
            a = i * .55; o = Vector((math.sin(a), -math.cos(a), 0)); h, _ = stick_on(kn.lerp(an, .50), o, near("Leg")); plank("suneateRibs", wd + "Leg", h + o * .024, an - kn, o, .29, .016, .009, "blackened", 70 + i + 7 * s, tris=90)
        cuff("kneePlates", wd + "Leg", kn + UP * -.050, kn + UP * .062, .026, .009, "lames", half=74, rag_=0, dents=0, tris=380, bulge=.014)
        for t in (.26, .74): cuff("suneateStraps", wd + "Leg", kn.lerp(an, t - .028), kn.lerp(an, t + .028), .012, .006, "silk", rag_=0, dents=0, tris=230)


def branch(name, bone, at, way, length, w, r, depth=1):
    at, d = Vector(at), Vector(way).normalized(); pts, p = [at - d * .01, at], at
    for _ in range(3): d = (d + Vector((r.uniform(-.35, .35), r.uniform(-.3, .3), r.uniform(-.1, .2)))).normalized(); p = p + d * length / 3; pts.append(p)
    sweep(name, bone, pts, w, w * .35, "bark", seg=6, rings=13, rough=.25, seed=r.uniform(0, 99))
    if depth:
        for i in (2, 3): branch(name, bone, pts[i], (pts[i] - pts[i - 1]).normalized() + Vector((r.uniform(-1, 1), r.uniform(-.7, .7), r.uniform(0, .8))) * .8, length * .5, w * .6, r, depth - 1)


def limb_wrap(name, bone, a, b, n, turns, w, mat, seed=0, off=.35):
    a, b = Vector(a), Vector(b); d = (b - a).normalized(); x = d.orthogonal().normalized(); y = d.cross(x); r = random.Random(seed)
    for k in range(n):
        pts, t0 = [], 2 * math.pi * k / n + r.uniform(-.4, .4)
        for i in range(15):
            t = i / 14; an = t0 + (1 if k % 2 else -1) * turns * 2 * math.pi * t; o = x * math.cos(an) + y * math.sin(an)
            pts.append(stick_on(a.lerp(b, t), o, near(bone))[0] + o * w * off)
        sweep(name, bone, pts, w * r.uniform(.85, 1.15), w * .7, mat, seg=6, rings=36, rough=.15, seed=seed + k)


def slab(name, bone, at, out_, up, wide, tall, thick, seed, mat, tris=260):
    """A badge: pointed below, cut square above."""
    at, u = Vector(at), Vector(up).normalized(); f = Vector(out_); f = (f - u * f.dot(u)).normalized(); s = u.cross(f)
    edge = [(-.8, 1), (0, 1.12), (.8, 1), (1, .55), (.92, -.2), (.55, -.75), (0, -1.05), (-.55, -.75), (-.92, -.2), (-1, .55)]
    v = [at + s * x * wide + u * z * tall + f * (k * thick - 1.2 * abs(x) ** 2 * wide * .22) for k in (1, -1) for x, z in edge]; n = len(edge)
    o = make(v, [tuple(range(n)), tuple(range(2 * n - 1, n - 1, -1))] + [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in range(n)]); fix(o)
    cook(o, ("BEVEL", dict(width=thick * .5, segments=1, limit_method="ANGLE")))
    return keep(o, name, bone, mat)


# ---- Materials: sculpt.end() knows its own; these come in where it would have made a spark ----

def xyz(g): return g.n("ShaderNodeSeparateXYZ", {0: g.pos.outputs["Position"]}).outputs
def raw(g, op, a, b=0.0): return g.n("ShaderNodeMath", {0: a, 1: b}, operation=op).outputs[0]
def wave(g, x, per): return g.math("ADD", g.math("MULTIPLY", raw(g, "SINE", raw(g, "MULTIPLY", x, 2 * math.pi / per)), .5), .5)
def warp(g, x, by, scale): return raw(g, "ADD", x, raw(g, "MULTIPLY", raw(g, "SUBTRACT", g.noise(scale, 5), .5), by))


def worn(g, m, base, base2, bare=.55, chips=.565, rusty=.5):
    """Paint over steel, and what the weather did to it."""
    fine, big = g.noise(110, 8, .74), g.noise(9, 8, .68)
    col = g.mix(g.math("MULTIPLY", g.step(big, .40, .66), .55), base, base2)
    chip = g.step(g.math("ADD", g.math("MULTIPLY", g.noise(17, 9, .74), .8), g.math("MULTIPLY", fine, .2)), chips, chips + .022)
    rust = g.step(g.noise(33, 8, .72), rusty - .1, rusty + .06)
    col = g.mix(chip, col, g.mix(rust, (.16, .15, .14), g.mix(fine, (.045, .017, .008), (.140, .052, .020))))
    drip = g.step(g.math("ADD", g.math("MULTIPLY", g.noise(8, 5), .55), g.math("MULTIPLY", g.noise(36, 6, .65, (1, 1, .12)), .48)), .545, .60)
    col = g.mix(g.math("MULTIPLY", drip, .62), col, (.052, .022, .010))
    sculpt_finish(g, m, col, g.num(chip, g.num(big, .42, .72), g.num(rust, .40, .92)), g.math("MULTIPLY", g.math("MULTIPLY", chip, g.math("SUBTRACT", 1.0, rust)), .9), 0.0, g.math("SUBTRACT", g.math("ADD", g.math("MULTIPLY", fine, .30), .5), g.math("MULTIPLY", chip, .32)), 1.0, .0024, .04, .8)


def fibre(g, m, dark, light, tip, scale=95, stretch=(1, 1, .16), odd=None, bump=.006, rough=.95):
    """Hair, grass, sacking: strands down the piece, darker at the root."""
    st, big, fine = g.noise(scale, 7, .70, stretch), g.noise(12, 7, .68), g.noise(210, 6, .75, (1, 1, .3))
    col = g.mix(g.step(st, .34, .66), dark, light)
    col = g.mix(g.math("MULTIPLY", g.step(big, .46, .66), .62), col, tip)
    if odd: col = g.mix(g.math("MULTIPLY", g.step(g.noise(15, 6, .66), .55, .64), .75), col, odd)
    sculpt_finish(g, m, g.mix(g.math("MULTIPLY", fine, .30), col, dark), rough, 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", st, .75), g.math("MULTIPLY", fine, .25)), 1.0, bump, .05, .75)


def mine(g, m):
    k, z = m.name, xyz(g)
    if k == "burlap": fibre(g, m, (.030, .030, .013), (.130, .118, .058), (.066, .082, .028), odd=(.150, .110, .058))
    elif k == "straw": fibre(g, m, (.110, .070, .030), (.420, .310, .150), (.290, .215, .115), scale=120, stretch=(1, 1, .5), odd=(.170, .110, .055), bump=.004)
    elif k == "netting": fibre(g, m, (.020, .022, .010), (.082, .082, .040), (.045, .055, .022), scale=140, stretch=(1, 1, 1), bump=.005)
    elif k == "leaf":
        fine, big = g.noise(140, 7, .7), g.noise(10, 6)
        col = g.mix(g.step(big, .36, .64), (.024, .062, .014), (.082, .150, .032)); col = g.mix(g.math("MULTIPLY", g.step(g.noise(16, 7, .7), .54, .66), .8), col, (.160, .105, .035))
        sculpt_finish(g, m, g.mix(g.math("MULTIPLY", fine, .35), col, (.030, .045, .014)), .62, 0.0, 0.0, fine, 1.0, .002, .04, .5)
    elif k == "stalk": fibre(g, m, (.130, .095, .055), (.380, .310, .200), (.260, .200, .125), bump=.002, rough=.7)
    elif k == "barkstrip": fibre(g, m, (.030, .018, .010), (.120, .075, .042), (.075, .045, .026), bump=.003, rough=.8)
    elif k == "toadstool":
        spots = g.step(g.n("ShaderNodeTexVoronoi", {"Vector": g.pos.outputs["Position"], "Scale": 105.0}).outputs[0], .30, .22)
        up = g.step(g.n("ShaderNodeSeparateXYZ", {0: g.pos.outputs["Normal"]}).outputs[2], -.25, .05)
        col = g.mix(g.noise(40, 6), (.300, .018, .010), (.440, .050, .018)); col = g.mix(spots, col, (.62, .56, .46))
        sculpt_finish(g, m, g.mix(up, (.46, .38, .27), col), g.num(spots, .30, .75), 0.0, 0.0, spots, 1.0, .0018, .03, .5)
    elif k == "feather":
        bars, fine = wave(g, warp(g, raw(g, "ADD", raw(g, "ADD", z[0], z[1]), z[2]), .020, 30), .040), g.noise(190, 6, .72)
        col = g.mix(g.step(bars, .45, .62), (.030, .021, .015), (.165, .115, .072)); col = g.mix(g.math("MULTIPLY", g.step(g.noise(8, 5), .52, .62), .8), col, (.014, .012, .012))
        sculpt_finish(g, m, g.mix(g.math("MULTIPLY", fine, .3), col, (.25, .21, .16)), .70, 0.0, 0.0, fine, 1.0, .0025, .03, .6)
    elif k == "pelt":
        fibre(g, m, (.040, .036, .034), (.330, .315, .295), (.560, .550, .530), scale=125, stretch=(1, 1, .22), odd=(.090, .080, .072), bump=.007)
    elif k == "buckskin":
        fine, big, cr = g.noise(150, 8, .75), g.noise(7, 8, .68), g.noise(32, 8, .7)
        col = g.mix(g.step(big, .36, .64), (.120, .070, .036), (.255, .165, .092)); col = g.mix(g.math("MULTIPLY", g.step(cr, .54, .68), .6), col, (.066, .036, .020))
        frost = g.math("MULTIPLY", g.step(g.math("ADD", g.math("MULTIPLY", g.noise(11, 8, .72), .7), g.math("MULTIPLY", fine, .3)), .53, .62), .55)
        sculpt_finish(g, m, g.mix(frost, col, (.42, .45, .47)), .86, 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", cr, .6), g.math("MULTIPLY", fine, .3)), 1.0, .0050, .05, .9)
    elif k == "leather":
        fine, cr = g.noise(170, 8, .75), g.noise(36, 8, .7)
        col = g.mix(g.step(g.noise(9, 7, .68), .36, .64), (.050, .027, .014), (.130, .072, .036)); col = g.mix(g.math("MULTIPLY", g.step(cr, .55, .68), .6), col, (.200, .130, .075))
        sculpt_finish(g, m, col, g.num(cr, .52, .82), 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", cr, .6), g.math("MULTIPLY", fine, .25)), 1.0, .0032, .04, .9)
    elif k == "linen":
        fine, big = g.noise(190, 7, .75), g.noise(9, 8, .7); col = g.mix(g.step(big, .36, .66), (.400, .330, .225), (.215, .155, .092))
        sculpt_finish(g, m, g.mix(g.math("MULTIPLY", fine, .35), col, (.110, .072, .040)), .95, 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", wave(g, z[2], .0036), .35), g.math("MULTIPLY", g.noise(30, 8, .7), .6)), 1.0, .0045, .05, .9)
    elif k in ("canvas", "canvasTan"):
        fine, big, cr = g.noise(190, 8, .75), g.noise(7, 8, .68), g.noise(24, 8, .7, (1, 1, 1.8)); a, b = ((.030, .031, .032), (.068, .066, .062)) if k == "canvas" else ((.110, .085, .050), (.200, .160, .100))
        col = g.mix(g.step(big, .36, .66), a, b); col = g.mix(g.math("MULTIPLY", g.step(cr, .56, .68), .5), col, g.mix(.5, b, (.25, .21, .16)))
        mud = g.math("MULTIPLY", g.step(z[2], .62, .20), g.step(g.noise(11, 8, .72), .38, .60)); col = g.mix(g.math("MULTIPLY", mud, .8), col, (.105, .070, .040))
        weave = g.math("ADD", g.math("MULTIPLY", wave(g, z[2], .0032), .25), g.math("MULTIPLY", wave(g, raw(g, "ADD", z[0], z[1]), .0032), .25))
        sculpt_finish(g, m, g.mix(g.math("MULTIPLY", fine, .30), col, a), .93, 0.0, 0.0, g.math("ADD", weave, g.math("MULTIPLY", cr, .5)), 1.0, .0032, .05, .9)
    elif k == "wool":  # the jumper's own colour (fit_knit.py: WOOL)
        an = raw(g, "ARCTAN2", raw(g, "SUBTRACT", g.n("ShaderNodeMath", {0: z[0]}, operation="ABSOLUTE").outputs[0], .138), raw(g, "SUBTRACT", z[1], .030)); rib = wave(g, an, 2 * math.pi / 34); st = wave(g, raw(g, "ADD", z[2], raw(g, "MULTIPLY", rib, .003)), .0075); fine = g.noise(170, 8, .76)
        col = g.mix(rib, (.034, .006, .005), (.140, .026, .018)); col = g.mix(g.math("MULTIPLY", fine, .4), col, (.200, .065, .046)); col = g.mix(g.math("MULTIPLY", g.step(g.noise(9, 8, .7), .50, .64), .6), col, (.060, .034, .024))
        sculpt_finish(g, m, col, .95, 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", rib, .55), g.math("ADD", g.math("MULTIPLY", st, .25), g.math("MULTIPLY", fine, .20))), 1.0, .0075, .05, .8)
    elif k == "lames":  # small lacquered plates, side by side, laced in red silk
        an = raw(g, "MULTIPLY", raw(g, "ARCTAN2", z[0], raw(g, "SUBTRACT", .018, z[1])), .165); far = g.step(g.n("ShaderNodeMath", {0: z[0], 1: 0.0}, operation="ABSOLUTE").outputs[0], .185, .186); far = g.math("MULTIPLY", far, g.step(z[2], 1.20, 1.21))
        u = raw(g, "ADD", raw(g, "MULTIPLY", an, raw(g, "SUBTRACT", 1.0, far)), raw(g, "MULTIPLY", z[1], far)); fine, big = g.noise(150, 8, .74), g.noise(9, 8, .7)
        plate_ = wave(g, u, .0165); gap = g.step(wave(g, raw(g, "ADD", u, .00825), .0165), .955, .985); lace = g.math("MULTIPLY", g.step(plate_, .72, .84), g.step(wave(g, z[2], .0145), .60, .72)); lost = g.step(g.noise(15, 7, .7), .55, .60); lace = g.math("MULTIPLY", lace, g.math("SUBTRACT", 1.0, lost))
        col = g.mix(g.step(big, .38, .66), (.012, .010, .010), (.040, .024, .018)); chip = g.step(g.noise(24, 9, .74), .575, .60); rust = g.mix(fine, (.050, .018, .008), (.150, .056, .022)); col = g.mix(chip, col, rust)
        col = g.mix(lace, col, g.mix(fine, (.200, .016, .012), (.340, .040, .026))); col = g.mix(gap, col, (.004, .003, .003))
        h = g.math("SUBTRACT", g.math("ADD", g.math("MULTIPLY", g.math("SUBTRACT", 1.0, gap), .45), g.math("MULTIPLY", lace, .35)), g.math("MULTIPLY", chip, .12))
        sculpt_finish(g, m, col, g.num(lace, g.num(chip, .32, .85), .90), g.math("MULTIPLY", chip, .25), 0.0, h, 1.0, .0032, .05, .7)
    elif k == "blackened": worn(g, m, (.014, .012, .012), (.036, .024, .018), chips=.570)
    elif k == "sayalac": worn(g, m, (.012, .008, .008), (.050, .010, .008), chips=.590)
    elif k == "silk":
        fine, big = g.noise(180, 7, .75), g.noise(10, 8, .7); col = g.mix(g.step(big, .36, .66), (.230, .018, .014), (.110, .014, .012)); col = g.mix(g.math("MULTIPLY", g.step(g.noise(14, 8, .7), .54, .66), .7), col, (.050, .026, .018))
        sculpt_finish(g, m, g.mix(g.math("MULTIPLY", fine, .30), col, (.040, .008, .006)), .80, 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", wave(g, z[2], .0036), .4), g.math("MULTIPLY", g.noise(30, 8, .7), .5)), 1.0, .0036, .05, .9)
    elif k == "cord":
        fine = g.noise(300, 6, .75); wv = wave(g, raw(g, "ADD", z[2], raw(g, "MULTIPLY", raw(g, "ADD", z[0], z[1]), .8)), .0026)
        sculpt_finish(g, m, g.mix(wv, g.mix(fine, (.040, .006, .005), (.075, .010, .008)), (.150, .017, .013)), .86, 0.0, 0.0, wv, .8, .0010, .012, .5)
    elif k == "ray":  # ray skin: pale, pebbled
        v = g.n("ShaderNodeTexVoronoi", {"Vector": g.pos.outputs["Position"], "Scale": 520.0}).outputs[0]; b = g.step(v, .55, .10)
        sculpt_finish(g, m, g.mix(b, (.130, .095, .060), (.420, .360, .260)), .60, 0.0, 0.0, b, .9, .0012, .010, .5)
    elif k == "tsuba":
        fine = g.noise(170, 8, .74); rust = g.step(g.noise(60, 8, .72), .52, .62)
        sculpt_finish(g, m, g.mix(rust, g.mix(fine, (.040, .036, .034), (.090, .082, .076)), g.mix(fine, (.055, .022, .010), (.130, .052, .022))), g.num(rust, .45, .85), g.num(rust, .85, .15), 0.0, g.math("SUBTRACT", g.math("MULTIPLY", fine, .4), g.math("MULTIPLY", rust, .25)), .8, .0010, .012, .4)
    elif k == "blade":  # polished once: a misty temper line along the edge, pits, and somebody's blood
        K = KATANA; s = g.math("DIVIDE", raw(g, "SUBTRACT", z[2], K["start"]), K["length"]); y = raw(g, "SUBTRACT", z[1], raw(g, "MULTIPLY", raw(g, "MULTIPLY", s, s), K["bend"]))
        edge = raw(g, "ADD", y, raw(g, "ADD", K["wide"] / 2, raw(g, "MULTIPLY", s, (K["tip"] - K["wide"]) / 2))); fine = g.noise(420, 7, .72, (1, 1, .12)); line = raw(g, "ADD", .0082, raw(g, "ADD", raw(g, "MULTIPLY", raw(g, "SUBTRACT", wave(g, z[2], .021), .5), .0030), raw(g, "MULTIPLY", raw(g, "SUBTRACT", g.noise(90, 5), .5), .0055)))
        hard = g.step(raw(g, "SUBTRACT", line, edge), -.0018, .0014); pit = g.step(g.noise(75, 9, .76), .630, .665)
        col = g.mix(hard, g.mix(fine, (.250, .255, .265), (.360, .365, .375)), g.mix(fine, (.400, .405, .410), (.520, .525, .525))); col = g.mix(pit, col, g.mix(fine, (.060, .028, .014), (.150, .066, .030)))
        gore = g.math("MULTIPLY", g.step(g.math("ADD", g.math("MULTIPLY", g.noise(22, 7, .66, (1, 1, .35)), .75), g.math("MULTIPLY", s, .10)), .480, .505), g.step(s, .30, .50)); col = g.mix(gore, col, g.mix(fine, (.012, .0016, .0012), (.034, .0036, .0025)))
        sculpt_finish(g, m, col, g.num(gore, g.num(pit, g.num(hard, .26, .36), .80), .30), g.num(gore, g.num(pit, .95, .20), .05), 0.0, g.math("SUBTRACT", .6, g.math("MULTIPLY", pit, .4)), .6, .0007, .004, 0.0)
    elif k == "banner":  # his house's crest: a ring, and three bars in it
        fine, big = g.noise(170, 7, .75), g.noise(7, 8, .7); x, zz = raw(g, "ADD", z[0], .085), raw(g, "SUBTRACT", z[2], 1.885)
        rr = raw(g, "SQRT", raw(g, "ADD", raw(g, "MULTIPLY", x, x), raw(g, "MULTIPLY", zz, zz))); ring_ = g.math("MULTIPLY", g.step(rr, .076, .079), g.step(rr, .101, .098)); bars = g.math("MULTIPLY", g.step(rr, .066, .063), g.step(wave(g, raw(g, "ADD", zz, .0105), .042), .56, .62)); ink = g.math("MAXIMUM", ring_, bars)
        col = g.mix(g.step(big, .36, .66), (.420, .355, .250), (.260, .205, .135)); col = g.mix(g.math("MULTIPLY", g.step(g.noise(11, 8, .72), .56, .66), .8), col, (.110, .030, .018)); col = g.mix(g.math("MULTIPLY", ink, g.num(fine, 1.0, .7)), col, (.150, .012, .010)); col = g.mix(g.step(z[2], 2.080, 2.084), col, (.160, .014, .012))
        sculpt_finish(g, m, g.mix(g.math("MULTIPLY", fine, .25), col, (.090, .060, .036)), .94, 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", wave(g, z[2], .0040), .35), g.math("MULTIPLY", g.noise(26, 8, .7), .55)), 1.0, .0040, .05, .8)
    elif k == "ashwood": fibre(g, m, (.090, .052, .026), (.300, .190, .100), (.200, .125, .066), scale=60, bump=.0025, rough=.6)
    elif k == "sinew": fibre(g, m, (.130, .090, .052), (.360, .280, .180), (.270, .200, .125), bump=.0015, rough=.7)
    elif k == "tooth":
        fine = g.noise(90, 7); sculpt_finish(g, m, g.mix(g.step(fine, .35, .68), (.26, .18, .09), (.62, .55, .41)), .34, 0.0, 0.0, fine, 1.0, .001, .02, .8)
    elif k == "turnout":  # a fireman's coat: canvas, and bands that shine back at you
        fine, big = g.noise(170, 8, .75), g.noise(8, 8, .68); burn = g.step(g.math("ADD", g.math("MULTIPLY", big, .8), g.math("MULTIPLY", g.noise(40, 7, .7), .2)), .47, .60)
        col = g.mix(g.noise(26, 7), (.200, .140, .066), (.300, .215, .105))
        q = raw(g, "FRACT", raw(g, "DIVIDE", warp(g, z[2], .012, 9), .19)); band = g.math("MULTIPLY", g.step(q, .30, .32), g.step(q, .62, .60)); core = g.math("MULTIPLY", g.step(q, .39, .41), g.step(q, .53, .51))
        col = g.mix(band, col, (.520, .560, .040)); col = g.mix(core, col, (.55, .56, .55))
        col = g.mix(g.math("MULTIPLY", burn, .93), col, g.mix(fine, (.010, .009, .008), (.052, .045, .040)))
        sculpt_finish(g, m, col, g.num(core, .88, g.num(burn, .38, .9)), 0.0, 0.0, g.math("ADD", g.math("MULTIPLY", fine, .4), g.math("MULTIPLY", g.noise(30, 8, .7), .5)), 1.0, .0040, .05, .8)
    elif k == "lacquer":  # red, once
        fine, big = g.noise(130, 8, .75), g.noise(10, 8, .7); soot = g.step(g.math("ADD", g.math("MULTIPLY", big, .75), g.math("MULTIPLY", fine, .25)), .42, .60)
        col = g.mix(g.noise(24, 6), (.250, .018, .010), (.360, .036, .016)); blister = g.step(g.crack(46, .8), .05, .0)
        col = g.mix(g.math("MULTIPLY", blister, .6), col, (.030, .010, .008)); col = g.mix(g.math("MULTIPLY", soot, .90), col, g.mix(fine, (.008, .007, .007), (.050, .044, .040)))
        sculpt_finish(g, m, col, g.num(soot, .34, .88), 0.0, 0.0, g.math("SUBTRACT", g.math("ADD", g.math("MULTIPLY", fine, .3), .4), g.math("MULTIPLY", blister, .3)), 1.0, .0025, .04, .7)
    elif k == "brass":
        fine, old = g.noise(120, 7, .72), g.step(g.noise(22, 8, .7), .40, .58)
        sculpt_finish(g, m, g.mix(old, (.50, .33, .11), g.mix(fine, (.060, .036, .016), (.130, .088, .040))), g.num(old, .34, .80), g.num(old, .95, .25), 0.0, fine, 1.0, .0014, .03, .8)
    elif k == "scorched": worn(g, m, (.40, .27, .025), (.090, .065, .030), chips=.53, rusty=.42)
    elif k == "tin": worn(g, m, (.20, .21, .17), (.13, .14, .11), chips=.57)
    elif k == "char":  # alligatored, and not out yet
        st, fine = g.noise(40, 8, .7, (1, 1, .25)), g.noise(170, 7, .75); c = g.crack(31, .7); hot = g.step(g.noise(6.5, 5), .50, .64)
        glow = g.math("MULTIPLY", g.step(c, g.num(hot, .001, .050), .0), g.num(hot, .0, .60))
        col = g.mix(g.step(st, .36, .66), (.0070, .0062, .0060), (.040, .034, .030)); col = g.mix(g.math("MULTIPLY", g.step(g.noise(19, 8, .72), .55, .66), .75), col, (.170, .160, .150))
        sculpt_finish(g, m, g.mix(glow, col, (.22, .050, .010)), .86, 0.0, glow, g.math("ADD", g.math("MULTIPLY", g.step(c, .0, .10), .55), g.math("ADD", g.math("MULTIPLY", st, .30), g.math("MULTIPLY", fine, .15))), 1.0, .0070, .05, .3)
    elif k == "serape":
        fine, big = g.noise(180, 7, .75), g.noise(8, 8, .7); h = warp(g, z[2], .010, 14)
        a, b, c = g.step(wave(g, h, .115), .60, .64), g.step(wave(g, h, .043), .74, .78), g.step(wave(g, raw(g, "ADD", h, .031), .23), .86, .89)
        col = g.mix(a, (.330, .058, .026), (.420, .200, .060)); col = g.mix(b, col, (.032, .058, .066)); col = g.mix(c, col, (.480, .400, .280))
        col = g.mix(g.math("MULTIPLY", g.step(big, .38, .66), .62), col, (.260, .180, .110))  # dust and sun
        weave = g.math("MULTIPLY", wave(g, z[2], .0042), .5)
        sculpt_finish(g, m, g.mix(g.math("MULTIPLY", fine, .35), col, (.080, .040, .024)), .94, 0.0, 0.0, g.math("ADD", weave, g.math("ADD", g.math("MULTIPLY", g.noise(28, 8, .7), .45), g.math("MULTIPLY", fine, .15))), 1.0, .0045, .05, .9)
    elif k == "snake":
        sc = g.n("ShaderNodeTexVoronoi", {"Vector": g.pos.outputs["Position"], "Scale": 165.0}, feature="DISTANCE_TO_EDGE").outputs[0]
        blot = g.n("ShaderNodeTexVoronoi", {"Vector": g.pos.outputs["Position"], "Scale": 24.0}, distance="MANHATTAN").outputs[0]
        col = g.mix(g.noise(30, 5), (.170, .110, .052), (.260, .180, .095)); col = g.mix(g.step(blot, .74, .70), col, (.480, .390, .250)); col = g.mix(g.step(blot, .62, .58), col, (.040, .022, .012)); col = g.mix(g.step(blot, .36, .31), col, (.150, .085, .040))
        edge = g.step(sc, .045, .0)
        sculpt_finish(g, m, g.mix(g.math("MULTIPLY", edge, .65), col, (.030, .018, .010)), .42, 0.0, 0.0, g.step(sc, .0, .16), 1.0, .0022, .04, .7)
    elif k == "hazard":
        d = raw(g, "FRACT", raw(g, "DIVIDE", raw(g, "ADD", warp(g, z[0], .004, 20), z[2]), .105)); s = g.math("MULTIPLY", g.step(d, .50, .515), g.step(d, .995, .98))
        worn(g, m, g.mix(s, (.560, .330, .010), (.014, .013, .012)), g.mix(s, (.300, .170, .020), (.040, .034, .028)), chips=.555)
    elif k == "roadsign":  # part of a STOP: red field, white rule
        q = raw(g, "FRACT", raw(g, "DIVIDE", warp(g, z[2], .003, 20), .21)); s = g.math("MULTIPLY", g.step(q, .16, .17), g.step(q, .27, .26))
        worn(g, m, g.mix(s, (.380, .020, .014), (.560, .540, .500)), g.mix(s, (.200, .030, .020), (.300, .260, .210)), chips=.555)
    elif k == "lens":
        n = g.noise(26, 6); scratch = g.step(g.noise(60, 5, .6, (5, 1, .4)), .62, .68)
        sculpt_finish(g, m, g.mix(scratch, (.050, .090, .014), (.120, .150, .070)), g.num(scratch, .06, .5), 0.0, g.math("MULTIPLY", g.num(g.step(n, .3, .7), .30, .62), g.num(scratch, 1.0, .5)), n, 0.4, .0008, .01, 0.0)
    elif k == "ooze":
        n, b = g.noise(20, 7, .7, (1, 1, .6)), g.step(g.n("ShaderNodeTexVoronoi", {"Vector": g.pos.outputs["Position"], "Scale": 62.0}).outputs[0], .34, .20)
        glow = g.math("ADD", g.num(g.step(n, .32, .70), .16, .62), g.math("MULTIPLY", b, .25)); sculpt_finish(g, m, (.040, .085, .012), .08, 0.0, glow, n, 0.3, .001, .01, 0.0)
    elif k == "lamp":
        n = g.step(g.n("ShaderNodeMath", {0: raw(g, "SUBTRACT", z[2], .955), 1: 0.0}, operation="ABSOLUTE").outputs[0], .040, .0)
        sculpt_finish(g, m, (.30, .20, .09), .10, 0.0, g.num(n, .30, .95), 0.5, 0.0, .001, .01, 0.0)
    elif k == "ember2": sculpt_finish(g, m, (.20, .11, .020), .08, 0.0, .45, 0.5, 0.0, .001, .01, 0.0)
    else: return False
    return True


def finish_or_mine(g, m, *a, **k):
    if a[0] == (.9, .9, .9) and mine(g, m): return
    sculpt_finish(g, m, *a, **k)


if __name__ == "__main__":
    who, body_path, out = ARGS[:3]
    os.makedirs(out, exist_ok=True)
    sculpt_finish, sculpt.finish = sculpt.finish, finish_or_mine
    sculpt.begin(body_path, 7)
    # `from sculpt import *` copied the names before begin() filled them; plate() and the rest use sculpt's own
    {"forest": forest, "burnt": burnt, "desert": desert, "snow": snow, "wasteland": wasteland, "knit": knit, "samurai": samurai, "katana": katana}[who]()
    n = sum(len(p.vertices) - 2 for o in pieces for p in o.data.polygons)
    try:  # baking takes minutes on the processor and seconds on a graphics card
        cy = bpy.context.preferences.addons["cycles"].preferences
        for kind in ("OPTIX", "CUDA", "HIP", "ONEAPI", "METAL"):
            try: cy.compute_device_type = kind
            except TypeError: continue
            cy.refresh_devices()
            if any(x.type == kind for x in cy.devices):
                for x in cy.devices: x.use = x.type == kind
                sculpt.scene.cycles.device = "GPU"; print("baking on", kind); break
    except (KeyError, AttributeError): pass
    print(who, "sculpted:", len(pieces), "parts", n, "triangles", flush=True)
    sculpt.end(out, who)
