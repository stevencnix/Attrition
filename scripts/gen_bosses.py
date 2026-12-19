"""Sculpts what seven of the bosses have become (Models/<boss>.obj and textures), each fitted to one of the
game's zombies. The Warden has its own script; the Caller and the Stalker need none.

    blender -b -P scripts/gen_bosses.py -- <boss> <its zombie's LOD0 .obj from the game's bundle> <out folder>

    butcher ZLumberjackFeral   matron ZNurseFeral   furnace ZBurntFeral   shade ZWightFeral
    brood ZBigMamaFeral        conductor ZWorkerFeral   quarryman ZChuckFeral

Then gzip the .obj files: the mod reads either.

The zombies share a skeleton: shoulders at (+-.17, .07, 1.47), elbows (+-.357, .07, 1.283), wrists
(+-.555, .07, 1.085), head joint (0, .035, 1.675), hips 1.03, knees .547. The tools are in sculpt.py.
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sculpt import *  # noqa: E402,F403

U = random.uniform
SIDES = ((1, "Left"), (-1, "Right"))


def teeth(name, bone, at, way, n, wide, deep, length, width, skip=(), mat="bone"):
    """A row round an arch: at is its middle front, way the way they point."""
    for k in range(n):
        if k in skip: continue
        t = (k - (n - 1) / 2) / ((n - 1) / 2)
        p = Vector(at) + Vector((wide * math.sin(t * 1.45), deep * (1 - math.cos(t * 1.45)), 0))
        horn(name, bone, p, Vector(way) + Vector((t * .25 + U(-.14, .14), U(-.1, .1), 0)), length * U(.7, 1.25), width, (0, .3, 0), seg=6, rings=5, flat=.75, seed=k, blunt=.12, mat=mat)


def face_teeth(dz=0.0, skip=((4, True), (9, False), (1, False))):
    """The Warden's teeth, for a head whose joint is dz higher or lower."""
    for k in range(13):
        t = (k - 6) / 6
        for up in (True, False):
            if (k, up) in skip: continue
            w = .034 if up else .031
            fang = abs(k - 6) in (3, 4)
            horn("fangs", "Head" if up else "Jaw", (w * math.sin(t * 1.45) * 1.05, (-.056 if up else -.046) - (.040 if up else .038) * math.cos(t * 1.45), (1.674 if up else 1.594) + dz),
                 (t * .25 + U(-.15, .15), -.22, -1 if up else 1), (.030 if fang else .019) * U(.8, 1.2), .0054 if fang else .0046, (0, .35, 0), seg=6, rings=5, flat=.75, seed=k, blunt=.12)


def refit(first, scale, dy=0.0, dz=0.0):
    """A face made for the Warden's head, put on another: everything made since first."""
    c = Vector((0, .02, 1.72))
    m = Matrix.Translation(c + Vector((0, dy, dz))) @ Matrix.Scale(scale, 4) @ Matrix.Translation(-c)
    for o in pieces[first:]: o.data.transform(m)


def at_height(f, dz): return lambda X, Y, Z: f(X, Y, Z - dz)


def glint(bone, at, r, mat="light"): blob("eyes", bone, [(*at, r)], 60, rough=0, voxel=r / 4, mat=mat)


# ---- The Butcher: a bull's skull over its head, a back like one, hooks and chain, an apron of skin ----

def butcher():
    def cranium(X, Y, Z):
        A = np.abs(X)
        f = ball(X, Y, Z, (0, .015, 1.790), (.108, .125, .095))
        f = join(f, rod(X, Y, Z, (0, -.07, 1.765), (0, -.275, 1.620), .070, .046), .035)             # muzzle
        f = join(f, rod(A, Y, Z, (.020, -.115, 1.800), (.098, -.045, 1.822), .018, .022), .016)       # brows
        f = join(f, rod(A, Y, Z, (.092, -.050, 1.765), (.060, -.155, 1.700), .017, .014), .016)       # cheekbones
        f = join(f, rod(A, Y, Z, (.070, .035, 1.845), (.125, .035, 1.862), .034, .034), .020)         # where the horns grow
        f = carve(f, ball(A, Y, Z, (.079, -.092, 1.770), (.027, .040, .022)))
        f = carve(f, rod(A, Y, Z, (.014, -.330, 1.640), (.017, -.215, 1.672), .016, .008), .004)      # nose, open to the bone
        f = carve(f, rod(X, Y, Z, (0, -.05, 1.640), (0, -.26, 1.565), .036, .027), .006)              # roof of the mouth
        return np.maximum(f, -(Z - 1.585) - (Y + .20) * .55)

    def jaw(X, Y, Z):
        A = np.abs(X)
        f = rod(A, Y, Z, (.088, -.005, 1.735), (.078, -.030, 1.630), .016, .020)
        f = join(f, rod(A, Y, Z, (.078, -.030, 1.630), (.030, -.235, 1.505), .020, .015), .014)
        return join(f, rod(X, Y, Z, (-.03, -.235, 1.505), (.03, -.235, 1.505), .016, .016), .016)

    field("skull", "Head", cranium, (-.17, -.34, 1.52), (.17, .16, 1.92), 4200, "face", cell=.0026, rough=.003, seed=2)
    field("jawbone", "Head", jaw, (-.13, -.28, 1.46), (.13, .04, 1.78), 1600, "face", cell=.0026, rough=.003, seed=6)
    for s, _ in SIDES:
        sweep("horns", "Head", [(s * .10, .035, 1.858), (s * .22, .045, 1.885), (s * .34, -.02, 1.900), (s * .385, -.15, 1.955), (s * .335, -.255, 2.045)], .041, .004, "bone", seg=12, rings=34, rough=.10, seed=s)
        glint("Head", (s * .070, -.080, 1.770), .0145)
        for k in range(7):
            for up in (True, False):
                if (k, up) in ((2, True), (5, False)) and s > 0: continue
                a, b = ((.060, -.070, 1.660), (.034, -.250, 1.585)) if up else ((.064, -.075, 1.610), (.030, -.228, 1.522))
                p = Vector(a).lerp(Vector(b), k / 6)
                horn("fangs", "Head", (s * p.x, p.y, p.z), (s * .12, -.2, -1 if up else 1), U(.018, .034), .0085, (0, .3, 0), seg=6, rings=5, flat=.7, seed=k, blunt=.18)
    blob("throat", "Head", [(0, -.02 - .03 * i, 1.655 - .017 * i, .036 - .003 * i) for i in range(6)], 600, rough=.008, seed=3, voxel=.006, mat="maw")
    sweep("tongue", "Head", [(0, -.10, 1.585), (.008, -.20, 1.545), (.024, -.268, 1.520), (.034, -.283, 1.455), (.030, -.270, 1.400)], .021, .008, "flesh", seg=10, rough=.08)

    hump = blob("growth", "Spine3", [(0, .16, 1.56, .155), (.13, .13, 1.53, .13), (-.13, .13, 1.53, .13), (0, .25, 1.45, .15), (.15, .21, 1.40, .12), (-.15, .21, 1.40, .12), (0, .27, 1.29, .12), (0, .20, 1.69, .09), (.06, .13, 1.66, .075), (-.06, .13, 1.66, .075)], 5200, rough=.026, seed=1)
    for s, w in SIDES:
        blob("growthArm", w + "Arm", [(s * .20, .07, 1.465, .115), (s * .25, .075, 1.42, .118), (s * .30, .075, 1.36, .105), (s * .34, .07, 1.31, .088)], 1800, seed=2 + s)
        blob("growthForearm", w + "ForeArm", [(s * .37, .07, 1.27, .085), (s * .42, .07, 1.22, .092), (s * .47, .07, 1.17, .080), (s * .51, .07, 1.13, .062)], 1600, seed=5 + s)
    t = skin(hump)
    for i in range(7):  # the spine stands out of it
        z = 1.74 - i * .085
        hit = t.ray_cast(Vector((0, .8, z)), Vector((0, -1, 0)))[0]
        if hit: horn("spines", "Spine3", hit - Vector((0, .02, 0)), (U(-.15, .15), 1, .9 - i * .12), .17 - abs(i - 2) * .018, .027, (0, -.2, .6), seed=i * 1.7, flat=.6)
    c = Vector((0, .18, 1.5))
    for i, (d, r) in enumerate((((.45, 1, .2), .045), ((-.5, 1, .05), .05), ((.3, 1, -.55), .04), ((-.25, 1, -.75), .036), ((.8, .4, .6), .034), ((-.8, .5, .5), .036))):
        d = Vector(d).normalized(); hit = t.ray_cast(c + d * .8, -d, .8)[0]
        if hit: blob("growth", "Spine3", [(*(hit - d * r * .4), r)], 230, rough=.006, seed=9 + i, voxel=r / 6, mat="ember")
    for i, (d, n) in enumerate((((.55, .9, .55), 7), ((-.6, .9, .35), 8), ((.75, .8, -.2), 6), ((-.75, .7, -.3), 6))):  # hooks, long healed over
        d = Vector(d).normalized(); p = t.ray_cast(c + d * .8, -d, .8)[0]
        if not p: continue
        sweep("hooks", "Spine3", [p - d * .05, p + d * .03, p + d * .075 + Vector((0, 0, .03)), p + d * .055 + Vector((0, 0, .075)), p + d * .01 + Vector((0, 0, .065))], .0095, .004, "iron", seg=7)
        chain("chain", "Spine3", p + d * .075 + Vector((0, 0, .01)), d * .4 + Vector((0, 0, -1)), n, .0195)
    for i, (x, al, ln, wd, push) in enumerate(((0, (1, 0, 0), .70, .33, (0, -1, 0)), (.16, (.8, .55, 0), .58, .17, (.5, -1, 0)), (-.16, (.8, -.55, 0), .62, .17, (-.5, -1, 0)))):
        rag("apron", "Hips", (x, -.175 + abs(x) * .35, 1.08), al, ln, wd, push, i * 2.3 + 1, mat="hide", tris=700)
    plate("apron", "Spine3", (0, .03, 1.10), (0, .03, 1.44), (0, -1, 0), 52, off=.022, thick=.008, rag=.035, dents=4, tris=1200, seed=3, limit=.27).data.materials[0] = material("hide")


# ---- The Matron: a halo of ribs, a shroud, her chest open, and arms that aren't hers folded in prayer ----

def matron():
    dz = -.022
    field("skull", "Head", skull, (-.10, -.13, 1.64), (.10, .045, 1.80), 3000, "face", rough=.0016, seed=3)
    field("jawbone", "Jaw", lambda X, Y, Z: mandible(X, Y, Z - .012), (-.10, -.12, 1.55), (.10, .04, 1.73), 1400, "face", rough=.0016, seed=7)
    face_teeth()
    blob("throat", "Head", [(x, -.070, z, .016) for x in (-.026, 0, .026) for z in (1.62, 1.645, 1.665)], 500, rough=.005, seed=12, voxel=.004, mat="maw")
    for s, _ in SIDES: glint("Head", (s * .0365, -.066, 1.719), .0095)
    refit(0, 1.09, -.010, dz)
    for i in range(17):  # the halo
        a = math.radians(-112 + 224 * i / 16)
        d = Vector((math.sin(a), .10, math.cos(a)))
        horn("halo", "Spine3", Vector((0, .165, 1.66)) + d * .115, d, (.37 if i % 2 == 0 else .24) * U(.93, 1.07) * (1 - .22 * abs(a) / 2), .0165, (-.5 * math.sin(a) * .5, -.35, .10), seg=7, rings=12, flat=.65, seed=i * 1.3)
    ring = [(math.sin(a) * .135, .165, 1.66 + math.cos(a) * .135) for a in (math.radians(-125 + 250 * i / 12) for i in range(13))]
    sweep("halo", "Spine3", ring, .019, .019, "bone", seg=9, rough=.22, seed=2)
    blob("halo", "Spine3", [(0, .15, 1.53, .05), (.07, .15, 1.56, .04), (-.07, .15, 1.56, .04), (0, .12, 1.46, .06), (.03, .10, 1.60, .04)], 700, rough=.014, seed=4)
    # Veil, over the crown and down her back
    def veil(X, Y, Z):
        f = ball(X, Y, Z, (0, .030, 1.750 + dz), (.112, .126, .112))
        g = ball(X, Y, Z, (0, .030, 1.750 + dz), (.103, .117, .103))
        f = np.maximum(f, -g)
        return np.maximum(f, -(Y + .062 + (Z - 1.72) * .18 + .012 * np.sin(X * 90) + .010 * np.sin(Z * 70)))
    field("veil", "Head", veil, (-.12, -.08, 1.60), (.12, .17, 1.85), 1500, "shroud", cell=.003, rough=.004, seed=5)
    for i, (x, y, al, ln, wd, push) in enumerate(((0, .125, (1, 0, 0), .95, .20, (0, 1, 0)), (.075, .115, (.8, -.6, 0), .86, .15, (.4, 1, 0)), (-.075, .115, (.8, .6, 0), .92, .15, (-.4, 1, 0)))):
        rag("veil", "Spine3", (x, y, 1.70 + dz), al, ln, wd, push, i * 2.1 + .7, mat="shroud", tris=700, top=.05)
    # What she carries
    blob("heart", "Spine3", [(0, -.100, 1.315, .055), (.03, -.095, 1.355, .042), (-.035, -.095, 1.345, .045), (.01, -.095, 1.26, .045)], 700, rough=.012, seed=4, mat="ember")
    blob("wound", "Spine3", [(s * .062, -.085, z, .034) for s in (1, -1) for z in (1.23, 1.28, 1.33, 1.38)] + [(0, -.085, 1.415, .035), (0, -.085, 1.20, .035)], 900, rough=.014, seed=8)
    for i in range(6):
        for s in (1, -1):
            horn("ribs", "Spine3", (s * .055, -.105, 1.405 - i * .036), (s * .9, -1, .22 - .1 * i), .145 - .010 * abs(i - 2), .0095, (-s * 1.5, -.1, -.1), seg=7, rings=11, flat=.7, seed=i + s, blunt=.15)
    # Two more pairs of arms, long dead
    for s, _ in SIDES:
        for pair, (a, e, h) in enumerate((((.12, .15, 1.46), (.39, -.02, 1.35), (.030, -.275, 1.50)), ((.10, .16, 1.34), (.34, -.04, 1.14), (.16, -.270, 1.215)))):
            a, e, h = (Vector((s * v[0], v[1], v[2])) for v in (a, e, h))
            wr = h - (h - e).normalized() * .05
            def limb(X, Y, Z, a=a, e=e, w=wr, h=h):
                f = join(rod(X, Y, Z, a, e, .027, .019), ball(X, Y, Z, e, (.027, .027, .027)), .012)
                f = join(f, rod(X, Y, Z, e, w, .021, .0135), .010)
                return join(f, ball(X, Y, Z, h, (.023, .021, .027)), .012)
            lo, hi = [min(a[i], e[i], h[i]) - .05 for i in range(3)], [max(a[i], e[i], h[i]) + .05 for i in range(3)]
            field("arms", "Spine3", limb, lo, hi, 1100, "face", cell=.003, rough=.0032, seed=pair + s)
            up = Vector((0, -.25, 1)) if pair == 0 else Vector((-s * .5, -1, .55))
            for k in range(5):
                side = Vector((0, 1, .2)) if pair == 0 else Vector((s, 0, .3))
                q = h + side * (k - 2) * .0105 + up.normalized() * .018
                horn("arms", "Spine3", q, up + side * (k - 2) * .13, (.080 if k else .050) * U(.9, 1.1), .0075, (-s * .5, -.5, 0) if pair else (0, 0, 0), seg=6, rings=9, seed=k, mat="face", blunt=.25)
    # Her skirts: what they buried her in
    for i in range(9):
        a = 2 * math.pi * i / 9 + .35
        x, y = math.sin(a), -math.cos(a)
        rag("skirt", "Hips", (x * .165, .02 + y * .145, 1.05), (math.cos(a), math.sin(a), 0), U(.62, .86), .175, (x, y, 0), i * 1.9, mat="shroud", tris=520, top=.06)
    for k in range(2): sweep("girdle", "Hips", [(.172 * math.sin(a), .02 - .150 * math.cos(a), 1.035 - .022 * k + .012 * math.sin(a * 3 + k)) for a in (2 * math.pi * i / 14 for i in range(15))], .013, .013, "shroud", seg=7, rough=.3, seed=k)


# ---- The Furnace: burnt through, with the fire still in it ----

def furnace():
    field("skull", "Head", skull, (-.10, -.13, 1.64), (.10, .045, 1.80), 3000, "crust", rough=.0034, seed=2)
    field("jawbone", "Jaw", lambda X, Y, Z: mandible(X, Y, Z + .016), (-.10, -.12, 1.53), (.10, .04, 1.71), 1400, "crust", rough=.0032, seed=6)
    face_teeth()
    blob("throat", "Head", [(x, -.058, z, .020) for x in (-.024, 0, .024) for z in (1.600, 1.628, 1.655)], 500, rough=.009, seed=12, voxel=.0045, mat="coal")
    for s, _ in SIDES: glint("Head", (s * .0375, -.050, 1.721), .0130)
    refit(0, 1.06, -.006)
    for i in range(9):  # a crown of char
        a = math.radians(-100 + 200 * i / 8)
        horn("crown", "Head", (math.sin(a) * .078, .03 - .045 * math.cos(a * .9), 1.785 + .025 * math.cos(a)), (math.sin(a) * .8, .30 - .25 * math.cos(a), 1), U(.12, .20), .020, (0, .5, .3), seed=i, mat="crust", flat=.75)
    back = blob("growth", "Spine3", [(0, .14, 1.50, .12), (.12, .13, 1.49, .105), (-.12, .13, 1.49, .105), (0, .20, 1.40, .115), (.10, .18, 1.36, .09), (-.10, .18, 1.36, .09), (0, .18, 1.27, .09)], 3600, rough=.030, seed=1, mat="crust")
    t = skin(back)
    for i, (x, z, ln, w, lean) in enumerate(((.02, 1.56, .34, .047, 0), (.115, 1.53, .27, .040, .25), (-.11, 1.54, .30, .043, -.25), (.07, 1.43, .22, .036, .15), (-.065, 1.42, .24, .037, -.18), (.01, 1.33, .17, .032, 0))):  # flues
        hit = t.ray_cast(Vector((x, .8, z)), Vector((0, -1, 0)))[0]
        at, d = hit - Vector((0, .05, .03)), Vector((lean, .75, 1)).normalized()
        path = [at, at + d * ln * .5 + Vector((0, .02, 0)), at + d * ln * .8 + Vector((0, 0, .05)), at + d * ln + Vector((0, -.02, .10))]
        sweep("flues", "Spine3", path, w * 1.15, w * .86, "crust", seg=12, rings=22, rough=.22, seed=i)
        way = (path[3] - path[2]).normalized()
        lathe("flues", "Spine3", path[3] - way * .012, way, ((0, w * .70), (.010, w * 1.02), (.028, w * .98), (.030, w * .70), (.016, w * .62), (.014, .0)), "crust", seg=14)
        blob("fire", "Spine3", [(*(path[3] + way * .010), w * .58)], 120, rough=.004, voxel=w / 5, mat="coal")
    # The door of it: ribs burst outward round a bed of coals
    blob("coals", "Spine3", [(x, -.072 + abs(x) * .35, z, .046) for x in (-.055, 0, .055) for z in (1.17, 1.23, 1.29, 1.35, 1.40)], 1800, rough=.016, seed=4, mat="coal")
    blob("coals", "Spine1", [(x, -.070, z, .042) for x in (-.04, .0, .04) for z in (1.07, 1.12)], 500, rough=.014, seed=5, mat="coal")
    for i in range(6):
        for s in (1, -1):
            horn("ribs", "Spine3", (s * .105, -.085, 1.43 - i * .048), (s * .85, -1, .25 - .1 * i), .175 - .012 * abs(i - 2), .0155, (-s * 2.1, .15, -.1), seg=8, rings=12, flat=.7, seed=i + s, blunt=.22, mat="crust")
    for s, w in SIDES:
        blob("growthArm", w + "Arm", [(s * .19, .07, 1.485, .095), (s * .235, .075, 1.44, .088), (s * .285, .07, 1.37, .070), (s * .325, .07, 1.32, .055)], 1100, rough=.028, seed=6 + s, mat="crust")
        blob("growthForearm", w + "ForeArm", [(s * .345, .07, 1.295, .052), (s * .385, .07, 1.255, .066), (s * .43, .07, 1.21, .078), (s * .475, .07, 1.165, .084), (s * .515, .07, 1.125, .076)], 1300, rough=.028, seed=8 + s, mat="crust")
        blob("fists", w + "Hand", [(s * .565, .065, 1.075, .060), (s * .60, .055, 1.035, .058), (s * .625, .065, .995, .046), (s * .585, .015, 1.03, .034)], 900, rough=.020, seed=10 + s, mat="crust")
        for i, (x, z, r) in enumerate(((.575, 1.10, .026), (.625, 1.045, .024), (.600, 1.02, .024))): blob("fists", w + "Hand", [(s * x, .02, z, r)], 110, rough=.005, voxel=.006, seed=i, mat="coal")
        for i in range(4): horn("shoulder", w + "Arm", (s * (.17 + .035 * i), .07 + .02 * i, 1.555 - .025 * i), (s * (.3 + .25 * i), .25, 1), .15 - .02 * i, .024, (-s * .4, 0, .4), seed=i * 2 + s, mat="crust", flat=.7)
        for k, (z, r) in enumerate(((.60, .062), (.50, .066))):
            for q in range(3): horn("growthLeg", w + "Leg" if z < .55 else w + "UpLeg", (s * (.138 + .02 * q), -.075 + .03 * q, z), (s * .4 * q, -1 + .4 * q, .9), .10 - .02 * k, .024, (0, .3, .5), seed=q + k, mat="crust", flat=.7)


# ---- The Shade: no face, too many eyes, and the dark hanging off it ----

def shade():
    def head(X, Y, Z):
        f = ball(X, Y, Z, (0, .030, 1.770), (.098, .120, .112))
        f = join(f, rod(X, Y, Z, (0, -.035, 1.745), (0, -.092, 1.620), .060, .024), .040)  # drawn down to a long chin
        f = join(f, rod(X, Y, Z, (0, .04, 1.69), (0, .06, 1.53), .062, .085), .030)
        return carve(f, rod(X, Y, Z, (0, -.130, 1.705), (0, -.128, 1.635), .0065, .011), .010)  # a slit, not a mouth
    field("head", "Head", head, (-.16, -.16, 1.52), (.16, .19, 1.90), 3000, "black", cell=.0028, rough=.006, seed=2)
    t = BVHTree.FromPolygons([v.co.copy() for v in pieces[-1].data.vertices], [tuple(p.vertices) for p in pieces[-1].data.polygons])
    for x, z, r in ((.034, 1.765, .0105), (-.034, 1.765, .0105), (.062, 1.790, .0075), (-.060, 1.793, .0080), (.022, 1.806, .0060), (-.018, 1.812, .0052), (.050, 1.735, .0055), (-.052, 1.732, .0060), (.078, 1.750, .0048), (-.004, 1.842, .0050)):
        hit = t.ray_cast(Vector((x, -.5, z)), Vector((0, 1, 0)))[0]
        if hit: glint("Head", (hit.x, hit.y + r * .25, hit.z), r)
    blob("shoulders", "Spine3", [(0, .10, 1.52, .105), (.11, .08, 1.51, .080), (-.11, .08, 1.51, .080), (.19, .07, 1.49, .065), (-.19, .07, 1.49, .065), (0, .13, 1.40, .10), (0, .12, 1.28, .08)], 2600, rough=.034, seed=1, mat="black")
    r = random.Random(5)
    for i in range(30):  # it trails away upward and back, like smoke that has set
        a = r.uniform(-1.75, 1.75)
        at = Vector((math.sin(a) * .16, .09 + .07 * math.cos(a), 1.53 + .05 * math.cos(a * 1.3)))
        out_ = Vector((math.sin(a) * .9, .55 + .45 * math.cos(a), 0))
        ln = r.uniform(.22, .52)
        w = Vector((r.uniform(-.09, .09), r.uniform(-.05, .09), 0))
        sweep("wisps", "Spine3", [at, at + out_ * ln * .35 + Vector((0, 0, ln * .30)), at + out_ * ln * .62 + w + Vector((0, 0, ln * .78)), at + out_ * ln * .55 + w * 2.2 + Vector((0, 0, ln * 1.25))], r.uniform(.014, .026), .0012, "black", seg=6, rings=16, rough=.25, seed=i)
    for i in range(9):  # and off the head
        a = math.radians(-80 + 20 * i)
        at = Vector((math.sin(a) * .085, .075, 1.80 + .07 * math.cos(a)))
        sweep("wisps", "Head", [at, at + Vector((math.sin(a) * .08, .10, .05)), at + Vector((math.sin(a) * .13, .20, .07 + r.uniform(-.03, .05))), at + Vector((math.sin(a) * .12, .30, .03 + r.uniform(-.04, .10)))], .017, .0012, "black", seg=6, rings=14, rough=.25, seed=i + 40)
    for i in range(13):  # a cloak in ribbons
        a = math.radians(82 + 196 * i / 12)
        x, y = math.sin(a), -math.cos(a)
        rag("cloak", "Spine3", (x * .185, .07 + y * .115, 1.535), (math.cos(a), math.sin(a), 0), r.uniform(.85, 1.25), .16, (x, y, 0), i * 1.7 + .3, mat="black", tris=480, top=.09)
    for s, w in SIDES:
        for i in range(3):
            k = i / 2
            rag("sleeves", w + "ForeArm", (s * (.39 + .05 * i), .07 + .03 * (i - 1), 1.235 - .05 * i), (1, .3 * (i - 1), -.6), r.uniform(.26, .40), .10, (s * .9, .6 if i % 2 else -.6, 0), i * 2.3 + s, mat="black", tris=300, top=.08)
        blob("growthArm", w + "Arm", [(s * .21, .07, 1.44, .052), (s * .27, .07, 1.37, .045), (s * .33, .07, 1.31, .042)], 500, rough=.016, seed=4 + s, mat="black")
    for i in range(5):
        for s in (1, -1): horn("ribs", "Spine3", (s * .035, -.105 - .004 * i, 1.40 - .042 * i), (s, -.75, .25), .135 - .01 * i, .0085, (-s * .6, 1.7, -.4), seg=6, rings=10, flat=.7, seed=i + s, mat="black", blunt=.2)


# ---- The Brood: full of them ----

def brood():
    back = blob("growth", "Spine3", [(0, .20, 1.52, .17), (.16, .17, 1.49, .145), (-.16, .17, 1.49, .145), (0, .33, 1.42, .16), (.17, .27, 1.34, .13), (-.17, .27, 1.34, .13), (0, .30, 1.22, .13), (.05, .24, 1.70, .13), (-.10, .24, 1.67, .12), (.23, .09, 1.52, .09), (-.23, .09, 1.52, .09)], 4200, rough=.030, seed=1)
    t, r, c = skin(back), random.Random(3), Vector((0, .20, 1.46))
    for i in range(46):  # the clutch: sunk in her back, each in a collar of her own flesh
        d = Vector((r.uniform(-1, 1), r.uniform(.05, 1.1), r.uniform(-.75, 1.15))).normalized()
        hit = t.ray_cast(c + d * .9, -d, .9)[0]
        if not hit: continue
        size = r.uniform(.034, .058) * (1.75 if i < 6 else 1.2 if i < 16 else .85)
        p = hit - d * size * .62
        blob("sacs", "Spine3", [(*p, size), (*(p + d * size * .45 + Vector((0, 0, -size * .22))), size * .80)], 200, rough=.006, seed=i, voxel=size / 6, mat="sac")
        if i < 22:
            x = d.orthogonal().normalized(); y = d.cross(x)
            ring = [p + d * size * .30 + (x * math.cos(a) + y * math.sin(a)) * size * 1.0 for a in (2 * math.pi * k / 9 for k in range(10))]
            sweep("growth", "Spine3", ring, size * .24, size * .24, "flesh", seg=6, rings=19, rough=.5, seed=i)
    for s, w in SIDES:
        blob("growthArm", w + "Arm", [(s * .25, .07, 1.47, .115), (s * .31, .07, 1.42, .10), (s * .36, .07, 1.37, .085)], 1000, rough=.028, seed=4 + s)
        for i, (x, y, z, q) in enumerate(((.27, .00, 1.55, .042), (.33, .03, 1.49, .036), (.30, .14, 1.52, .048), (.37, .10, 1.43, .034))):
            blob("sacsArm", w + "Arm", [(s * x, y, z, q), (s * (x + .012), y, z + .012, q * .8)], 170, rough=.005, seed=i + 50, voxel=q / 6, mat="sac")
    # Her belly, open like a mouth
    front = lambda x, z: (tree.ray_cast(Vector((x, -.8, z)), Vector((0, 1, 0)))[0] or Vector((x, -.2, z)))
    n = 18
    rim = [front(.165 * math.cos(2 * math.pi * i / n), 1.14 + .205 * math.sin(2 * math.pi * i / n)) for i in range(n)]
    blob("lips", "Spine1", [(p.x, p.y + .004, p.z, .030 + .006 * (i % 3)) for i, p in enumerate(rim)], 2000, rough=.018, seed=8, voxel=.009)
    blob("womb", "Spine1", [(x, front(x, z).y + .022, z, .040) for x in (-.12, -.072, -.024, .024, .072, .12) for z in (.98, 1.03, 1.08, 1.13, 1.18, 1.23, 1.28, 1.31) if (x / .15) ** 2 + ((z - 1.14) / .19) ** 2 < 1.1], 900, rough=.012, seed=9, mat="maw_belly")
    for i, p in enumerate(rim):
        inward = (Vector((0, p.y, 1.14)) - p).normalized()
        horn("fangs", "Spine1", p + Vector((0, -.018, 0)), inward * .55 + Vector((0, -1, 0)), U(.10, .17), .0165, (inward.x * 1.8, .5, inward.z * 1.8), seg=7, rings=9, seed=i, flat=.8)
    for i, (x, z) in enumerate(((-.050, 1.245), (.060, 1.20), (-.025, 1.12), (.065, 1.06), (-.080, 1.05))):  # what's next
        p = front(x, z)
        if i in (1, 4): blob("sacs", "Spine1", [(p.x, p.y - .018, p.z, .042)], 240, rough=.004, seed=i, voxel=.007, mat="sac"); continue
        dx, dy, dz = p.x, p.y - .035, p.z
        def small(X, Y, Z, dx=dx, dy=dy, dz=dz): return skull((X - dx) / .62, (Y - dy) / .62 - .04, (Z - dz) / .62 + 1.715) * .62
        field("young", "Spine1", small, (dx - .066, dy - .088, dz - .05), (dx + .066, dy + .045, dz + .066), 900, "face", cell=.0016, rough=.0012, seed=i)
        for s in (1, -1): glint("Spine1", (dx + s * .0235, dy - .0240, dz + .0045), .0070)
    for i in range(10):  # and their arms
        a = r.uniform(0, 2 * math.pi); p = front(.085 * math.cos(a), 1.13 + .115 * math.sin(a))
        way = Vector((math.cos(a) * .7, -1, math.sin(a) * .7 + .2)).normalized()
        e = p + way * r.uniform(.06, .10); h = e + Vector((math.cos(a) * .05, -.03, r.uniform(-.06, .07)))
        sweep("young", "Spine1", [p + Vector((0, .03, 0)), e, h], .0115, .0070, "face", seg=7, rough=.12, seed=i)
        for k in range(4): horn("young", "Spine1", h, (h - e).normalized() + Vector((.45 * (k - 1.5), -.1, .25 * (k - 1.5))), .036, .0040, (0, -.2, -.5), seg=5, rings=6, seed=k, mat="face")
    for i in range(6):  # cords
        a = r.uniform(3.4, 6.0); p = front(.12 * math.cos(a), 1.13 + .15 * math.sin(a)); x = r.uniform(-.06, .06)
        sweep("cords", "Hips", [p, p + Vector((x * .5, -.05, -.07)), p + Vector((x, -.035, -.20)), p + Vector((x * 1.6, -.045, -.30 - r.uniform(0, .18)))], .0115, .0045, "flesh", seg=7, rough=.2, seed=i)
    # Her head: half of it is theirs now
    n = len(pieces)
    field("skull", "Head", skull, (-.10, -.13, 1.64), (.10, .045, 1.80), 3000, "face", rough=.0022, seed=9)
    field("jawbone", "Jaw", lambda X, Y, Z: mandible(X, Y, Z + .016), (-.10, -.12, 1.53), (.10, .04, 1.71), 1300, "face", rough=.002, seed=6)
    face_teeth()
    blob("throat", "Head", [(x, -.066, z, .020) for x in (-.026, 0, .026) for z in (1.600, 1.630, 1.655)], 400, rough=.005, seed=12, voxel=.005, mat="maw")
    glint("Head", (-.0375, -.066, 1.721), .0115)
    blob("scalp", "Head", [(0, .05, 1.79, .085), (.05, .06, 1.77, .07), (-.05, .06, 1.77, .07), (0, .10, 1.72, .08)], 900, rough=.014, seed=21)
    refit(n, 1.14, -.012, .006)
    for i, (x, y, z, q) in enumerate(((.052, -.055, 1.735, .038), (.085, -.01, 1.760, .046), (.060, .0, 1.810, .050), (.015, -.02, 1.838, .040), (.095, .05, 1.800, .050), (.03, .06, 1.860, .052), (.09, .06, 1.730, .042), (-.04, .07, 1.850, .042), (.075, -.045, 1.790, .028))):
        blob("sacsHead", "Head", [(x * 1.12, y * 1.1 - .008, z + .012, q * .88), (x * 1.16, y * 1.1 - .008, z + .030, q * .66)], 220, rough=.005, seed=i + 90, voxel=q / 6, mat="sac")


# ---- The Conductor: grown round its own cables, and live ----

def conductor():
    back = blob("growth", "Spine3", [(0, .15, 1.49, .125), (.12, .13, 1.48, .105), (-.12, .13, 1.48, .105), (0, .21, 1.37, .115), (.11, .18, 1.33, .09), (-.11, .18, 1.33, .09), (0, .19, 1.25, .085), (0, .13, 1.60, .075)], 3600, rough=.026, seed=1)
    t = skin(back); r = random.Random(11)
    tips = []
    for i, (x, z, ln, lean) in enumerate(((.145, 1.53, .34, .62), (-.145, 1.53, .36, -.62), (.055, 1.57, .44, .20), (-.055, 1.57, .42, -.22))):  # insulators, up through the shoulders
        hit = t.ray_cast(Vector((x, .6, z)), Vector((0, -1, 0)))[0] or Vector((x, .2, z))
        d = Vector((lean, .42, 1)).normalized(); at = hit - Vector((0, .05, 0)) - d * .02
        prof = [(0, .020), (.03, .022)]
        n = 5 + i // 2
        for k in range(n):
            h, w = .04 + k * (ln - .10) / n, .058 - .0045 * k
            prof += [(h, .019), (h + .006, w), (h + .015, w * .96), (h + .026, .024)]
        prof += [(ln - .05, .017), (ln - .04, .024), (ln - .01, .022), (ln, .010)]
        lathe("insulators", "Spine3", at, d, prof, "porcelain", seg=18)
        tip = at + d * (ln + .010); tips.append(tip)
        blob("insulators", "Spine3", [(*tip, .0225)], 120, rough=0, voxel=.005, mat="light")
        blob("growth", "Spine3", [(*(at + d * .03), .046), (*(at + d * .015 + Vector((.02, .02, 0))), .04)], 320, rough=.014, seed=20 + i)
    for i, (a, b) in enumerate(((0, 2), (2, 3), (3, 1), (0, 2), (2, 3), (3, 1), (2, 3))): arc("arcs", "Spine3", tips[a], tips[b], .0034 if i < 3 else .0019, 11, .15 + .05 * (i > 2), seed=i)
    for s, w in SIDES:  # and down the arms
        for i in range(6):
            p = [Vector((s * x, .07, z)) for x, z in ((.19, 1.45), (.30, 1.34), (.40, 1.24), (.50, 1.14))]
            rr = random.Random(i * 7 + s)
            q = []
            for k in p:
                a = rr.uniform(0, 6.28); hit, n = stick_on(k, (math.cos(a) * .7, math.sin(a), math.cos(a) * .7), .25); q.append(hit + n * .011)
            arc("arcsArm", w + "Arm", q[0], q[1], .0022, 9, .12, seed=i)
            arc("arcsFore", w + "ForeArm", q[2], q[3], .0024, 9, .14, seed=i + 9)
        blob("growthArm", w + "Arm", [(s * .20, .07, 1.465, .088), (s * .25, .075, 1.415, .080), (s * .30, .07, 1.355, .066)], 900, rough=.020, seed=3 + s)
        fore = blob("growthForearm", w + "ForeArm", [(s * .39, .07, 1.25, .066), (s * .43, .07, 1.21, .076), (s * .475, .07, 1.165, .072), (s * .51, .07, 1.13, .058)], 1100, rough=.020, seed=6 + s)
        a, b = Vector((s * .375, .07, 1.265)), Vector((s * .525, .07, 1.115))  # wound round like a coil
        d = (b - a).normalized(); x = d.orthogonal().normalized(); y = d.cross(x)
        sweep("coil", w + "ForeArm", [a.lerp(b, k / 44) + (x * math.cos(k * .95) + y * math.sin(k * .95)) * (.070 + .020 * math.sin(math.pi * k / 44) + .004 * math.sin(k * 3.1)) for k in range(45)], .0068, .0068, "copper", seg=6, rings=170)
        for i in range(3):
            o = Vector((s * .42, .10 - .05 * i, 1.19)); ln = r.uniform(.16, .26)
            pts = [o, o + Vector((s * .05, (1 - i) * .06, -.04)), o + Vector((s * (.05 + ln * .30), (1 - i) * .08, -ln * .55)), o + Vector((s * (ln * .5 + r.uniform(0, .05)), (1 - i) * .10, -ln * .85))]
            sweep("cables", w + "ForeArm", pts, .0105, .0100, "rubber", seg=8)
            for k in range(5): sweep("cables", w + "ForeArm", [pts[-1], pts[-1] + Vector((r.uniform(-.015, .015), r.uniform(-.015, .015), -.03)), pts[-1] + Vector((r.uniform(-.04, .04), r.uniform(-.04, .04), -.05 - r.uniform(0, .02)))], .0030, .0012, "copper", seg=5, rings=6)
            glint(w + "ForeArm", pts[-1] + Vector((0, 0, -.035)), .009)
    for i in range(12):  # cables, in at the chest and out at the back
        x, z = r.uniform(-.12, .12), r.uniform(1.16, 1.42)
        hit, n = stick_on((x, 0, z), (0, -1, 0)); s = 1 if x > 0 else -1
        end = Vector((s * r.uniform(.16, .25), .20 + r.uniform(0, .08), r.uniform(1.15, 1.50)))
        sweep("cables", "Spine3", [hit + Vector((0, .03, 0)), hit + Vector((s * .02, -.055, r.uniform(-.03, .05))), Vector((s * (.22 + r.uniform(0, .05)), -.05, (z + end.z) / 2 - .05)), end + Vector((s * .05, 0, -.03)), end * .6 + Vector((0, .07, .5))], .0115, .0115, "rubber", seg=8)
        blob("growth", "Spine3", [(*(hit + Vector((0, .004, 0))), .024)], 120, rough=.008, seed=30 + i, voxel=.006)
    blob("heart", "Spine3", [(.02, -.115, 1.33, .046), (-.02, -.115, 1.37, .038), (0, -.11, 1.28, .038)], 500, rough=.010, seed=4, mat="ember")
    for i in range(5):
        for s in (1, -1): horn("ribs", "Spine3", (s * .055, -.115, 1.415 - i * .042), (s * .9, -1, .1), .10, .010, (-s * 2.2, .2, 0), seg=7, rings=9, flat=.7, seed=i + s, blunt=.2)
    # Its head: the hat has melted on
    field("skull", "Head", skull, (-.10, -.13, 1.64), (.10, .045, 1.80), 3000, "face", rough=.0024, seed=2)
    field("jawbone", "Jaw", lambda X, Y, Z: mandible(X, Y, Z + .016), (-.10, -.12, 1.53), (.10, .04, 1.71), 1400, "face", rough=.0022, seed=6)
    face_teeth()
    blob("throat", "Head", [(x, -.064, z, .021) for x in (-.026, 0, .026) for z in (1.600, 1.628, 1.655)], 400, rough=.004, seed=12, voxel=.005, mat="maw")
    for s, _ in SIDES:
        glint("Head", (s * .0375, -.068, 1.721), .0125)
        for k in range(4): arc("arcsFace", "Head", (s * .0375, -.085, 1.721), (s * r.uniform(.07, .10), r.uniform(-.07, .03), 1.721 + r.uniform(-.05, .10)), .0017, 7, .2, seed=k + s)
        for k in range(2): arc("arcsFace", "Head", (s * r.uniform(.005, .03), -.095, 1.668), (s * r.uniform(-.02, .03), -.088, 1.585), .0019, 7, .2, seed=k + 5 + s)
    for i in range(7):  # drips of it
        a = math.radians(-105 + 35 * i); p = Vector((math.sin(a) * .100, .03 - math.cos(a) * .114, 1.798))
        sweep("hat", "Head", [p + Vector((-math.sin(a) * .030, math.cos(a) * .030, .022)), p, p + Vector((math.sin(a) * .006, -math.cos(a) * .006, -r.uniform(.02, .06)))], .016, .005, "plastic", seg=8, rough=.1, seed=i)


# ---- The Quarryman: the pit has closed over it ----

def quarryman():
    r = random.Random(4)
    def pile(name, bone, spots, tris):
        for i, (x, y, z, w) in enumerate(spots):
            stone(name, bone, (x, y, z), (w * r.uniform(.85, 1.2), w * r.uniform(.75, 1.05), w * r.uniform(.85, 1.2)), tris, seed=len(pieces) + i * .37)
    pile("rockBack", "Spine3", ((.02, .23, 1.60, .200), (.20, .19, 1.60, .175), (-.20, .19, 1.57, .185), (.03, .30, 1.40, .18), (.19, .25, 1.36, .145), (-.18, .26, 1.36, .15), (.0, .26, 1.20, .14), (.12, .22, 1.76, .125), (-.10, .24, 1.75, .14), (.02, .28, 1.84, .11)), 460)
    pile("rockChest", "Spine3", ((.10, -.12, 1.47, .085), (-.11, -.12, 1.46, .092), (.0, -.165, 1.39, .072), (.14, -.13, 1.34, .070), (-.14, -.13, 1.33, .074)), 280)
    for s, w in SIDES:
        pile("rockArm", w + "Arm", ((s * .27, .06, 1.56, .170), (s * .335, .07, 1.47, .130), (s * .37, .07, 1.385, .100), (s * .29, -.03, 1.45, .095)), 360)
        pile("rockFore", w + "ForeArm", ((s * .445, .07, 1.300, .100), (s * .49, .08, 1.250, .118), (s * .54, .07, 1.200, .112), (s * .48, .00, 1.23, .075), (s * .51, .14, 1.20, .070)), 320)
        pile("rockLeg", w + "Leg", ((s * .200, -.035, .545, .135), (s * .212, -.005, .42, .125), (s * .228, .0, .29, .115)), 360)
    clusters = (("Spine3", (.20, .26, 1.74), (.50, .35, 1), 9, .42), ("Spine3", (-.08, .38, 1.62), (-.25, .9, .9), 9, .36), ("Spine3", (-.24, .22, 1.74), (-.55, .15, 1), 7, .30), ("Spine3", (.15, .40, 1.36), (.5, 1, .15), 6, .22),
                ("LeftArm", (.33, .05, 1.69), (.7, -.1, 1), 6, .20), ("RightForeArm", (-.52, .10, 1.34), (-.4, .4, 1), 6, .15), ("LeftForeArm", (.55, .09, 1.27), (.8, .2, .8), 5, .12), ("Spine3", (-.03, -.215, 1.40), (-.1, -1, .25), 6, .10), ("LeftLeg", (.215, -.15, .52), (.2, -1, .6), 4, .09))
    for j, (bone, at, way, n, ln) in enumerate(clusters):
        way = Vector(way).normalized()
        for i in range(n):
            d = (way + Vector((r.gauss(0, .38), r.gauss(0, .38), r.gauss(0, .38)))).normalized()
            k = 1.0 if i == 0 else r.uniform(.4, .8)
            crystal("ore" + bone, bone, Vector(at) + (d - way) * .06 - way * .03, d, ln * k + .03, ln * .135 * k + .006, seed=j * 10 + i)
    # A face broken out of the rock
    up = .047
    def face(X, Y, Z):
        A = np.abs(X); Z = Z - up
        f = np.minimum(skull(X, Y, Z), 1)
        f = join(f, ball(X, Y, Z, (0, .045, 1.770), (.125, .120, .105)), .02)
        f = join(f, rod(A, Y, Z, (.004, -.092, 1.746), (.092, -.058, 1.782), .021, .025), .010)
        f = carve(f, ball(A, Y, Z, (.0385, -.092, 1.7200), (.0215, .044, .0140)), .004)
        return np.maximum(f, 1.664 - Z)
    def chin(X, Y, Z):
        Z = Z - up
        return join(mandible(X, Y, Z + .012), rod(X, Y, Z, (-.035, -.085, 1.575), (.035, -.085, 1.575), .024, .024), .015)
    field("face", "Head", face, (-.15, -.15, 1.69), (.15, .19, 1.95), 3400, "rock", cell=.0024, rough=.0075, seed=2)
    field("jawbone", "Jaw", chin, (-.11, -.14, 1.56), (.11, .05, 1.76), 1500, "rock", cell=.002, rough=.0060, seed=6)
    for k in range(9):
        t = (k - 4) / 4
        for lo in (True, False): horn("teeth", "Jaw" if lo else "Head", (.038 * math.sin(t * 1.4), -.056 - .036 * math.cos(t * 1.4), (1.596 if lo else 1.672) + up), (t * .2, -.2, 1 if lo else -1), U(.020, .036), .0085, (0, .2, 0), seg=5, rings=5, seed=k, mat="rock", blunt=.2)
    for i in range(11):  # its beard has turned to stone
        t = (i - 5) / 5
        horn("jawbone", "Jaw", (.060 * math.sin(t * 1.4), -.060 - .038 * math.cos(t * 1.4), 1.580 + up), (t * .25, -.25, -1), .15 - .07 * abs(t) + U(-.02, .02), .016, (0, .3, 0), seg=6, rings=9, seed=i, mat="rock")
    blob("throat", "Head", [(x, -.062, z + up, .022) for x in (-.026, 0, .026) for z in (1.605, 1.632, 1.655)], 400, rough=.005, seed=12, voxel=.005, mat="maw")
    for s, _ in SIDES: glint("Head", (s * .038, -.070, 1.7195 + up), .0125)


BODIES = dict(butcher=butcher, matron=matron, furnace=furnace, shade=shade, brood=brood, conductor=conductor, quarryman=quarryman)
who, body_path, out = sys.argv[sys.argv.index("--") + 1:][:3]
os.makedirs(out, exist_ok=True)
tree = begin(body_path, 7)
BODIES[who]()
end(out, who, maw_z=1.628 + (.047 if who == "quarryman" else 0))
