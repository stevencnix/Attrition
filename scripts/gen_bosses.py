"""Sculpts what seven of the bosses have become (Models/<boss>.obj and textures), each fitted to one of the
game's zombies. The Warden has its own script; the Caller and the Stalker need none.

    blender -b -P scripts/gen_bosses.py -- <boss> <its zombie's LOD0 .obj from the game's bundle> <out folder>

    butcher ZLumberjackFeral   matron ZNurseFeral   furnace ZBurntFeral   shade ZWightFeral
    brood ZBigMamaFeral        conductor ZWorkerFeral   quarryman ZChuckFeral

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


def glint(bone, at, r, mat="eye"): blob("eyes", bone, [(*at, r)], 160, rough=0, voxel=r / 6, mat=mat)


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
        blob("insulators", "Spine3", [(*tip, .0185)], 120, rough=.004, voxel=.004, mat="iron")
        blob("growth", "Spine3", [(*(at + d * .03), .046), (*(at + d * .015 + Vector((.02, .02, 0))), .04)], 320, rough=.014, seed=20 + i)
    for i in range(9):  # sparks: BossLook shows one or two at a time, for an instant
        a, c = ((0, 2), (2, 3), (3, 1))[i % 3]
        arc(f"arcs{i}", "Spine3", tips[a], tips[c], .0013, 17, .075, seed=i)
    for s, w in SIDES:  # and down the arms
        for i in range(4):
            p = [Vector((s * x, .07, z)) for x, z in ((.19, 1.45), (.30, 1.34), (.40, 1.24), (.50, 1.14))]
            rr = random.Random(i * 7 + s)
            q = []
            for k in p:
                a = rr.uniform(0, 6.28); hit, n = stick_on(k, (math.cos(a) * .7, math.sin(a), math.cos(a) * .7), .25); q.append(hit + n * .011)
            arc(f"arcs{i}", w + "Arm", q[0], q[1], .0011, 15, .07, seed=i)
            arc(f"arcs{i}", w + "ForeArm", q[2], q[3], .0011, 15, .07, seed=i + 9)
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


# ---- For the six below ----

def limb_wrap(name, bone, a, b, n, turns, w, mat, seed=0, off=.35, out=.22):
    """Roots or cords wound round a limb from a to b, lying on it."""
    a, b = Vector(a), Vector(b); d = (b - a).normalized()
    x = d.orthogonal().normalized(); y = d.cross(x); r = random.Random(seed)
    for k in range(n):
        pts, t0 = [], 2 * math.pi * k / n + r.uniform(-.4, .4)
        sense = 1 if k % 2 else -1
        for i in range(11):
            t = i / 10; an = t0 + sense * turns * 2 * math.pi * t + .25 * math.sin(i * 1.7 + k)
            o = x * math.cos(an) + y * math.sin(an)
            hit, _ = stick_on(a.lerp(b, t), o, out)
            pts.append(hit + o * w * off)
        sweep(name, bone, pts, w * r.uniform(.8, 1.2), w * .45, mat, seg=6, rings=27, rough=.28, seed=seed + k)


def branch(name, bone, at, way, length, w, mat, r, depth=2, lift=.35):
    """Dead wood: crooked, forking, snapped off here and there."""
    at, d = Vector(at), Vector(way).normalized()
    pts, p = [at - d * w, at], at
    for i in range(4):
        d = (d + Vector((r.uniform(-.34, .34), r.uniform(-.30, .30), r.uniform(-.12, .34) * lift * 2))).normalized()
        p = p + d * length / 4; pts.append(p)
    sweep(name, bone, pts, w, w * (.22 if depth == 0 or r.random() > .3 else .5), mat, seg=8 if depth > 1 else 5, rings=(5 if depth > 1 else 3) * (len(pts) - 1) + 1, rough=.26, seed=r.uniform(0, 99))
    if depth:
        for i in (2, 3, 4):
            s = Vector((r.uniform(-1, 1), r.uniform(-.7, .7), r.uniform(.1, 1))).normalized()
            branch(name, bone, pts[i], (pts[i] - pts[i - 1]).normalized() * .6 + s * .8, length * r.uniform(.36, .55), w * (.62 - .09 * i / 2), mat, r, depth - 1, lift)


def slab(name, bone, at, out_, up, wide, tall, thick, seed, mat, tris=260):
    """A flat broken piece, standing along up and facing out_."""
    r = random.Random(seed * 31 + 5); at, u = Vector(at), Vector(up).normalized()
    f = (Vector(out_) - u * Vector(out_).dot(u)).normalized(); s = u.cross(f)
    bm = bmesh.new()
    for i in range(22):
        a = 2 * math.pi * i / 11 + r.uniform(-.2, .2); k = r.uniform(.72, 1.08)
        bm.verts.new(at + s * math.cos(a) * wide * k + u * math.sin(a) * tall * k + f * thick * (1 if i < 11 else -1) * r.uniform(.6, 1.1))
    h = bmesh.ops.convex_hull(bm, input=bm.verts)
    bmesh.ops.delete(bm, geom=list({x for x in h["geom_interior"] + h["geom_unused"] if isinstance(x, bmesh.types.BMVert)}), context="VERTS")
    me = bpy.data.meshes.new("s"); bm.to_mesh(me); bm.free()
    o = bpy.data.objects.new("s", me); bpy.context.scene.collection.objects.link(o)
    cook(o, ("REMESH", dict(mode="VOXEL", voxel_size=max(thick / 2.6, .005))), ("SMOOTH", dict(factor=.5, iterations=1)))
    for v, n in [(v, v.normal.copy()) for v in o.data.vertices]:
        v.co += n * thick * (.45 * rnd(v.co, .5 / thick, seed) - .5 * max(0, rnd(v.co, 1.2 / thick, seed + 2)))
    return keep(o, name, bone, mat, tris)


def icicles(name, bone, spots, r, mat="ice", down=(0, 0, -1)):
    for i, (p, ln, w) in enumerate(spots):
        horn(name, bone, p, Vector(down) + Vector((r.uniform(-.07, .07), r.uniform(-.07, .07), 0)), ln, w, (0, 0, -.1), seg=7, rings=9, mat=mat, seed=i * 1.3 + r.random(), blunt=.03)


# ---- The Hollow: a hunter the wood has grown through ----

def hollow():
    r = random.Random(21)
    field("skull", "Head", skull, (-.10, -.13, 1.64), (.10, .045, 1.80), 3000, "bark", rough=.0040, seed=3)
    field("jawbone", "Jaw", lambda X, Y, Z: mandible(X, Y, Z + .018), (-.10, -.12, 1.53), (.10, .04, 1.71), 1400, "bark", rough=.0036, seed=7)
    face_teeth()
    blob("throat", "Head", [(x, -.060, z, .021) for x in (-.026, 0, .026) for z in (1.598, 1.628, 1.655)], 400, rough=.005, seed=12, voxel=.005, mat="black")
    for s, _ in SIDES: glint("Head", (s * .0375, -.062, 1.721), .0118)
    refit(0, 1.13, -.018, -.006)
    for i in range(13):  # a beard of roots
        t = (i - 6) / 6
        p = Vector((.062 * math.sin(t * 1.4), -.070 - .040 * math.cos(t * 1.4), 1.575))
        ln = .24 - .10 * abs(t) + r.uniform(-.04, .05)
        sweep("beard", "Jaw", [p + Vector((0, .02, .015)), p + Vector((t * .02, -.015, -ln * .35)), p + Vector((t * .05 + r.uniform(-.02, .02), -.02, -ln * .7)), p + Vector((t * .06 + r.uniform(-.04, .04), r.uniform(-.03, .02), -ln))], .0105, .0022, "bark", seg=6, rings=16, rough=.3, seed=i)
    for s, _ in SIDES:  # antlers, through the hat
        branch("antlers", "Head", (s * .070, .020, 1.835), (s * .80, .12, .85), .44, .0265, "bark", r, 2, .5)
        branch("antlers", "Head", (s * .045, .060, 1.850), (s * .25, .55, 1), .26, .0170, "bark", r, 1, .4)
    back = blob("growth", "Spine3", [(0, .16, 1.54, .135), (.13, .13, 1.52, .115), (-.13, .13, 1.52, .115), (0, .22, 1.41, .125), (.12, .18, 1.36, .10), (-.12, .18, 1.36, .10), (0, .20, 1.26, .10), (.05, .15, 1.64, .07)], 4200, rough=.032, seed=1, mat="bark")
    t = skin(back)
    for i, (x, z, way, ln, w) in enumerate(((.12, 1.60, (.55, .55, 1), .46, .034), (-.10, 1.62, (-.45, .60, 1), .54, .038), (.02, 1.52, (.1, 1, .8), .36, .030), (.15, 1.42, (1, .7, .35), .30, .024), (-.15, 1.44, (-1, .75, .4), .34, .026), (-.03, 1.34, (-.2, 1, .25), .24, .022))):
        hit = t.ray_cast(Vector((x, .8, z)), Vector((0, -1, 0)))[0]
        if hit: branch("boughs", "Spine3", hit - Vector((0, .03, 0)), way, ln, w, "bark", r, 2 if i < 3 else 1, .45)
    # What gives it its name: no heart, only a hollow with light at the bottom
    blob("hollow", "Spine3", [(x, -.072 + abs(x) * .3, z, .040) for x in (-.045, 0, .045) for z in (1.24, 1.29, 1.34, 1.39)], 900, rough=.012, seed=4, mat="maw_belly")
    for i in range(16):
        a = 2 * math.pi * i / 16
        p = [stick_on((.098 * math.cos(a + k) * (1 + .25 * j), 0, 1.315 + .128 * math.sin(a + k) * (1 + .20 * j)), (0, -1, 0))[0] + Vector((0, -.030 + .012 * j, 0)) for j, k in enumerate((-.1, .30, .62, .85))]
        sweep("rim", "Spine3", p, .0225, .0085, "bark", seg=7, rings=18, rough=.32, seed=i)
    for i in range(5):
        for s in (1, -1): horn("ribs", "Spine3", (s * .080, -.112, 1.405 - i * .040), (-s * .55, -.62, .1), .080, .0090, (-s * .5, 1.1, 0), seg=6, rings=9, flat=.7, seed=i + s, mat="bark", blunt=.15)
    for i, (x, y, z, q) in enumerate(((.020, -.112, 1.270, .026), (-.030, -.112, 1.300, .021), (.034, -.110, 1.335, .019), (-.008, -.114, 1.365, .022), (-.044, -.104, 1.250, .016))):
        lathe("fungus", "Spine3", (x, y, z), (r.uniform(-.3, .3), -1, .5), ((-.01, q * .30), (.010, q * .34), (.014, q * .95), (.019, q), (.027, q * .62), (.030, .0)), "fungus", seg=13)
    for i in range(11):  # shelves of it, up her back and shoulders
        a = r.uniform(-1.2, 1.2); z = r.uniform(1.26, 1.62); c = Vector((0, .12, z)); d = Vector((math.sin(a), math.cos(a), .05)).normalized()
        hit = t.ray_cast(c + d * .8, -d, .9)[0]
        if not hit: continue
        q = r.uniform(.035, .068)
        lathe("shelf", "Spine3", hit - d * q * .25 - Vector((0, 0, .012)), (d.x * .15, d.y * .15, 1), ((0, q * .25), (.004, q * .86), (.010, q), (.017, q * .90), (.024, q * .35), (.026, 0)), "fungus", seg=15)
    for s, w in SIDES:
        blob("growthArm", w + "Arm", [(s * .19, .07, 1.49, .095), (s * .24, .075, 1.44, .088), (s * .30, .07, 1.36, .068)], 1100, rough=.026, seed=3 + s, mat="bark")
        limb_wrap("roots", w + "Arm", (s * .22, .07, 1.43), (s * .345, .07, 1.295), 4, .7, .0155, "bark", seed=10 + s)
        limb_wrap("roots", w + "ForeArm", (s * .37, .07, 1.27), (s * .535, .07, 1.105), 5, .9, .0150, "bark", seed=20 + s)
        limb_wrap("roots", w + "UpLeg", (s * .105, .03, .94), (s * .135, .03, .60), 4, .6, .0180, "bark", seed=30 + s, out=.115)
        limb_wrap("roots", w + "Leg", (s * .140, .03, .55), (s * .165, .04, .14), 5, .8, .0175, "bark", seed=40 + s, out=.12)
        branch("boughsArm", w + "Arm", (s * .245, .09, 1.515), (s * .8, .35, .8), .26, .0190, "bark", r, 1, .4)
        for i in range(3): branch("thorns", w + "ForeArm", (s * (.40 + .04 * i), .11, 1.275 - .04 * i), (s * .45, .9, .5), .13 - .02 * i, .0100, "bark", r, 0, .2)
        for i in range(3): rag("mossArm", w + "Arm" if i < 2 else w + "ForeArm", (s * (.22 + .085 * i), .075, 1.485 - .085 * i), (1, .1, -.8), r.uniform(.22, .36), .11, (s * .3, .9 if i % 2 else -.6, 0), i * 2.3 + s, mat="moss", tris=320, top=.06)
    for i in range(8):
        a = math.radians(92 + 176 * i / 7); x, y = math.sin(a), -math.cos(a)
        rag("moss", "Spine3", (x * .20, .10 + y * .135, 1.55), (math.cos(a), math.sin(a), 0), r.uniform(.42, .82), .16, (x, y, 0), i * 1.9 + .4, mat="moss", tris=420, top=.08)


# ---- The Ashen: what stood up out of the fire, cold ----

def ashen():
    r = random.Random(8)
    def half(X, Y, Z):  # the top of it has gone
        f = skull(X, Y, Z)
        return carve(f, ball(X, Y, Z, (.070, .010, 1.800), (.062, .085, .052)), .006)
    field("skull", "Head", half, (-.10, -.13, 1.64), (.10, .045, 1.82), 3200, "ash", rough=.0040, seed=2)
    field("jawbone", "Jaw", lambda X, Y, Z: mandible(X, Y, Z + .030), (-.10, -.12, 1.52), (.10, .04, 1.69), 1400, "ash", rough=.0036, seed=6)
    face_teeth()
    blob("throat", "Head", [(x, -.058, z, .020) for x in (-.024, 0, .024) for z in (1.590, 1.622, 1.655)], 400, rough=.006, seed=12, voxel=.005, mat="black")
    blob("brain", "Head", [(.045, .015, 1.765, .034), (.060, .045, 1.750, .032), (.030, .045, 1.780, .030)], 420, rough=.010, seed=3, voxel=.005, mat="coal")
    for s, _ in SIDES: glint("Head", (s * .0375, -.052, 1.721), .0105)
    refit(0, 1.10, -.012, -.004)
    back = blob("growth", "Spine3", [(0, .13, 1.52, .115), (.12, .11, 1.51, .095), (-.12, .11, 1.51, .095), (0, .18, 1.41, .105), (.10, .15, 1.36, .085), (-.10, .15, 1.36, .085), (0, .16, 1.27, .085), (0, .11, 1.60, .065)], 3400, rough=.030, seed=1, mat="ash")
    t = skin(back)
    blob("crust", "Head", [(0, .035, 1.800, .084), (-.050, .045, 1.775, .068), (.040, .085, 1.750, .062), (0, .095, 1.710, .070), (-.025, -.035, 1.802, .046)], 1300, rough=.018, seed=9, mat="ash")
    # Burnt in leaves, like a book: they lift, and the topmost are coming away
    for i in range(62):
        a = r.uniform(-2.0, 2.0); z = r.uniform(1.22, 1.64); c = Vector((0, .09, z)); d = Vector((math.sin(a), math.cos(a), .10)).normalized()
        hit = t.ray_cast(c + d * .8, -d, .9)[0] or stick_on(c, d, .5)[0]
        lift = max(0, (z - 1.36) / .28)
        up = Vector((d.x * (.25 + .7 * lift), d.y * (.25 + .7 * lift), 1)).normalized()
        size = r.uniform(.034, .070) * (1 + .35 * lift)
        slab("leaves", "Spine3", hit + d * .008 + up * size * .75, d, up + Vector((r.uniform(-.25, .25), 0, 0)), size * r.uniform(.6, .9), size * 1.25, .0065, i, "ash", tris=130)
    for i in range(15):  # a mane of them, off the crown and neck
        a = math.radians(-110 + 220 * i / 14); d = Vector((math.sin(a), math.cos(a) * .9 + .1, 0)).normalized()
        z = 1.80 - .15 * abs(math.sin(a)) * (1 if i % 2 else .6)
        p = Vector((d.x * .080, .035 + d.y * .070, z)); up = (Vector((0, 0, 1)) + d * r.uniform(.5, 1.0)).normalized()
        slab("leavesHead", "Head", p + up * .042, d, up, r.uniform(.026, .038), r.uniform(.055, .095), .0060, i + 80, "ash", tris=130)
    for i in range(24):  # and these have let go
        a = r.uniform(.5, 2.6); h = r.uniform(0, 1)
        p = Vector((.16 + .10 * math.sin(a) + .10 * h, .20 + .16 * h + .06 * math.cos(a), 1.58 + .42 * h))
        u = Vector((r.uniform(-1, 1), r.uniform(-1, 1), r.uniform(-.3, 1))).normalized()
        q = (1 - .60 * h) * r.uniform(.014, .030)
        slab("adrift", "Spine3", p + Vector((r.uniform(-.07, .07), r.uniform(-.05, .05), 0)), u.orthogonal(), u, q, q * 1.4, .0046, i + 120, "ash", tris=46)
    # Chest: caved in, ribs through it, and embers at the back
    blob("pit", "Spine3", [(x, -.068 + abs(x) * .3, z, .038) for x in (-.045, 0, .045) for z in (1.22, 1.27, 1.32, 1.37)], 800, rough=.013, seed=4, mat="coal")
    for i in range(6):
        for s in (1, -1): horn("ribs", "Spine3", (s * .100, -.080, 1.415 - i * .042), (-s * .10, -1, .05), .105 - .006 * abs(i - 2), .0105, (-s * 2.1, .5, -.3), seg=7, rings=11, flat=.7, seed=i + s, blunt=.14, mat="ash")
    for s, w in SIDES:
        blob("growthArm", w + "Arm", [(s * .19, .07, 1.475, .080), (s * .245, .07, 1.425, .070), (s * .30, .07, 1.365, .058)], 900, rough=.024, seed=6 + s, mat="ash")
        blob("growthForearm", w + "ForeArm", [(s * .385, .07, 1.255, .056), (s * .43, .07, 1.21, .062), (s * .475, .07, 1.165, .060), (s * .515, .07, 1.125, .050)], 900, rough=.022, seed=8 + s, mat="ash")
        for i in range(13):
            fore = i > 5; k = (i - 6) / 6 if fore else i / 5
            p = Vector((s * (.39 + .12 * k), .07, 1.25 - .12 * k)) if fore else Vector((s * (.19 + .12 * k), .07, 1.475 - .12 * k))
            d = Vector((s * .4, r.uniform(-.9, 1), .75)).normalized(); up = (Vector((-s * .7, 0, .7)) * .6 + d * .8).normalized()
            q = r.uniform(.026, .044)
            slab("leaves" + ("Fore" if fore else "Arm"), w + ("ForeArm" if fore else "Arm"), p + d * (.060 if fore else .074) + up * q * .5, d, up, q * .75, q * 1.25, .0058, i + 40 + (60 if s > 0 else 0), "ash", tris=120)
        blob("growthLeg", w + "Leg", [(s * .142, .02, .52, .078), (s * .150, .03, .43, .080), (s * .155, .04, .33, .072)], 800, rough=.022, seed=12 + s, mat="ash")
    for i in range(9):  # the coat burnt to strips
        a = 2 * math.pi * i / 9 + .3; x, y = math.sin(a), -math.cos(a)
        rag("coat", "Hips", (x * .165, .02 + y * .135, 1.04), (math.cos(a), math.sin(a), 0), r.uniform(.40, .66), .16, (x, y, 0), i * 1.9, mat="black", tris=420, top=.07)


# ---- The Buried: the desert has got into it, and it has got into the desert ----

def buried():
    r = random.Random(17)
    def cave(X, Y, Z):
        f = skull(X, Y, Z)
        return carve(f, ball(X, Y, Z, (-.052, -.072, 1.700), (.020, .030, .026)), .006)
    field("skull", "Head", cave, (-.10, -.13, 1.64), (.10, .045, 1.80), 3000, "grit", rough=.0036, seed=5)
    field("jawbone", "Jaw", lambda X, Y, Z: mandible(X, Y, Z + .042), (-.10, -.12, 1.50), (.10, .04, 1.68), 1400, "grit", rough=.0032, seed=6)  # it has been open a long time
    face_teeth()
    blob("throat", "Head", [(x, -.050, z, .020) for x in (-.024, 0, .024) for z in (1.580, 1.612, 1.645)], 400, rough=.005, seed=12, voxel=.005, mat="black")
    blob("sand", "Jaw", [(x, -.066 - .006 * (x == 0), 1.558 + .012 * (x == 0), .021) for x in (-.032, -.016, 0, .016, .032)] + [(.030, -.098, 1.530, .013), (.034, -.104, 1.505, .010), (.033, -.104, 1.480, .007)], 500, rough=.006, seed=13, voxel=.005, mat="grit")  # it runs out as it opens
    for s, _ in SIDES: glint("Head", (s * .0375, -.060, 1.721), .0108)
    refit(0, 1.12, -.012, -.002)
    # Caked over to the brow, and horned like a lizard that lives under sand
    blob("crust", "Head", [(0, .030, 1.800, .088), (.050, .045, 1.780, .070), (-.050, .045, 1.780, .070), (0, .090, 1.730, .076), (0, -.040, 1.806, .046), (0, .085, 1.650, .062)], 1500, rough=.016, seed=5, mat="grit")
    for i, (an, up, ln, w) in enumerate(((0, .75, .20, .034), (34, .62, .25, .038), (-34, .62, .23, .038), (66, .40, .27, .040), (-66, .40, .21, .040), (96, .10, .20, .034), (-96, .10, .23, .034))):
        x, y = math.sin(math.radians(an)), math.cos(math.radians(an))
        horn("crest", "Head", (x * .078, .040 + y * .075, 1.765 + .045 * up), (x, y, up), ln, w, (0, -.12, .55), seg=9, rings=14, mat="grit", flat=.75, seed=i * 1.3, blunt=.07 if i not in (2, 4) else .45)
    for s, _ in SIDES:
        for i in range(3): horn("crest", "Head", (s * (.030 + .026 * i), -.068 + .018 * i, 1.792 - .006 * i), (s * .35 * i, -.45, 1), .070 + .016 * i, .017, (0, .5, 0), seg=7, rings=8, mat="grit", seed=i + s, blunt=.12)
    for i in range(11):
        a = 2 * math.pi * i / 11 + .2; x, y = math.sin(a), -math.cos(a)
        rag("mantle", "Spine3", (x * .19, .05 + y * .135, 1.555), (math.cos(a), math.sin(a), 0), r.uniform(.22, .42) * (1.4 if y > .2 else .8), .16, (x, y, 0), i * 1.7, mat="shroud", tris=360, top=.06)
    # A shell of sandstone: what it pushes up with
    for i, (x, y, z, w, h, ox, oz) in enumerate(((0, .235, 1.55, .155, .150, 0, .55), (.135, .20, 1.50, .120, .135, .55, .45), (-.135, .20, 1.50, .120, .135, -.55, .45), (0, .265, 1.38, .145, .125, 0, .15), (.125, .22, 1.34, .105, .115, .60, .05), (-.125, .22, 1.34, .105, .115, -.60, .05), (0, .225, 1.22, .120, .100, 0, -.15), (.04, .17, 1.67, .100, .085, .2, 1.0), (-.06, .165, 1.66, .085, .080, -.4, 1.0))):
        o = Vector((ox, 1, oz)).normalized(); slab("shell", "Spine3", (x, y, z), o, Vector((ox * .15, -oz, 1)), w, h, .030, i + 3, "grit", tris=420)
    for i in range(7):  # fins down the middle
        z = 1.70 - .080 * i; horn("fins", "Spine3", (U(-.012, .012), .235 + .035 * math.sin(i * .6), z), (0, 1, .75 - .10 * i), .175 - .014 * abs(i - 2), .048, (0, -.25, .5), seg=8, rings=10, mat="grit", flat=.32, seed=i * 1.7, blunt=.12)
    for s, w in SIDES:
        for i, (x, z, q) in enumerate(((.205, 1.545, .115), (.265, 1.490, .095), (.325, 1.425, .075))): slab("shellArm", w + "Arm", (s * x, .075, z), (s * .75, .1, 1), (s * .8, 0, -.7), q * .95, q, .025, i + 20 + s, "grit", tris=300)
        blob("growthForearm", w + "ForeArm", [(s * .375, .07, 1.265, .060), (s * .42, .075, 1.22, .076), (s * .465, .075, 1.175, .078), (s * .510, .07, 1.130, .062)], 1200, rough=.020, seed=8 + s, mat="grit")
        for i, (k, q) in enumerate(((.0, .100), (.5, .085), (1.0, .066))):  # spades, along the bone
            slab("spade", w + "ForeArm", (s * (.385 + .11 * k), .125, 1.285 - .11 * k), (s * .55, .55, .75), (s * .72, .25, -.70), q * .62, q, .016, i + 30 + s, "grit", tris=240)
        horn("spade", w + "ForeArm", (s * .375, .105, 1.275), (-s * .40, .75, .55), .21, .040, (0, .1, .4), seg=8, rings=10, mat="grit", flat=.36, seed=s, blunt=.08)
        for i in range(3): rag("wrapArm", w + "ForeArm", (s * (.40 + .05 * i), .06, 1.215 - .05 * i), (1, .4 * (i - 1), -.6), r.uniform(.14, .26), .085, (s * .4, (.8 if i % 2 else -.8), 0), i * 2.3 + s, mat="shroud", tris=260, top=.06)
        for i, (z, q) in enumerate(((.560, .080), (.430, .070))): slab("shellLeg", w + "Leg" if i else w + "Leg", (s * .150, -.050, z), (s * .2, -1, .25), (0, 0, 1), q * .85, q * 1.1, .022, i + 40 + s, "grit", tris=260)
        blob("shellShin", w + "Leg", [(s * (.152 + .012 * k), .020 + .016 * k, .36 - .20 * k, .066 - .010 * k) for k in (0, .25, .5, .75, 1)], 800, rough=.022, seed=50 + s, mat="grit")
        for i in range(3): rag("wrapLeg", w + "Leg", (s * .150, .02 + .03 * (i - 1), .40 - .05 * i), (.4 * (i - 1), 1, 0), r.uniform(.14, .24), .09, (s * (1 if i % 2 else .4), -.6 + .6 * i, 0), i * 1.9 + s, mat="shroud", tris=220, top=.07)
    blob("sandpit", "Spine3", [(x, -.085, z, .040) for x in (-.040, 0, .040) for z in (1.10, 1.15, 1.20, 1.25)], 800, rough=.012, seed=4, mat="grit")  # its belly is full of it
    for i in range(6):
        for s in (1, -1): horn("ribs", "Spine3", (s * .090, -.100, 1.40 - i * .044), (s * .22, -1, .05), .120 - .008 * abs(i - 2), .0120, (-s * 1.9, .2, -.2), seg=7, rings=11, flat=.7, seed=i + s, blunt=.18, mat="bone")
    for i in range(8):
        a = 2 * math.pi * i / 8 + .3; x, y = math.sin(a), -math.cos(a)
        rag("skirt", "Hips", (x * .150, .02 + y * .125, 1.02), (math.cos(a), math.sin(a), 0), r.uniform(.34, .62), .16, (x, y, 0), i * 2.1, mat="shroud", tris=380, top=.07)


# ---- The Rime: frozen through, and still coming ----

def rime():
    r = random.Random(31)
    field("skull", "Head", skull, (-.10, -.13, 1.64), (.10, .045, 1.80), 3000, "face", rough=.0020, seed=3)
    field("jawbone", "Jaw", lambda X, Y, Z: mandible(X, Y, Z + .018), (-.10, -.12, 1.53), (.10, .04, 1.71), 1400, "face", rough=.0020, seed=7)
    face_teeth()
    blob("throat", "Head", [(x, -.060, z, .021) for x in (-.026, 0, .026) for z in (1.598, 1.628, 1.655)], 400, rough=.005, seed=12, voxel=.005, mat="black")
    for s, _ in SIDES: glint("Head", (s * .0375, -.062, 1.721), .0118)
    refit(0, 1.12, -.014, -.004)
    blob("cap", "Head", [(0, .040, 1.800, .090), (.055, .045, 1.775, .070), (-.055, .045, 1.775, .070), (0, .095, 1.73, .078), (0, -.045, 1.812, .046)], 1300, rough=.014, seed=5, mat="ice")
    for i in range(13):  # a crown of it, blown back
        a = math.radians(-115 + 230 * i / 12); d = Vector((math.sin(a), .35 - .55 * math.cos(a), 0))
        crystal("crown", "Head", (d.x * .078, .045 + d.y * .07, 1.815 - .035 * abs(math.sin(a))), (d.x * .75, .55 + d.y * .3, 1), U(.12, .20) * (1.35 if i % 3 == 0 else .8), .0205, "ice", seed=i)
    icicles("beard", "Jaw", [((.062 * math.sin(t * 1.4), -.074 - .042 * math.cos(t * 1.4), 1.578), (.20 - .09 * abs(t)) * r.uniform(.7, 1.15), .0125) for t in ((i - 7) / 7 for i in range(15))], r)
    icicles("brow", "Head", [((s * x, -.118 + abs(x) * .45, 1.752), ln, .0062) for s in (1, -1) for x, ln in ((.014, .016), (.056, .030), (.066, .040))], r)
    # A glacier on its shoulders
    back = blob("glacier", "Spine3", [(0, .18, 1.54, .145), (.14, .14, 1.53, .125), (-.14, .14, 1.53, .125), (0, .24, 1.40, .135), (.13, .20, 1.35, .105), (-.13, .20, 1.35, .105), (0, .21, 1.24, .105)], 3600, rough=.030, seed=1, mat="ice")
    t = skin(back)
    for i, (x, z, way, ln) in enumerate(((.0, 1.60, (.05, .65, 1), .40), (.11, 1.60, (.45, .50, 1), .36), (-.12, 1.60, (-.55, .50, 1), .44), (.05, 1.48, (.2, 1, .8), .30), (-.07, 1.46, (-.3, 1, .7), .33), (.15, 1.46, (.9, .7, .6), .28), (-.16, 1.44, (-.9, .7, .6), .25), (.02, 1.34, (.1, 1, .3), .24), (-.10, 1.32, (-.5, 1, .2), .20), (.11, 1.31, (.6, 1, .2), .20))):
        hit = t.ray_cast(Vector((x, .8, z)), Vector((0, -1, 0)))[0]
        if not hit: continue
        crystal("shards", "Spine3", hit - Vector(way).normalized() * .05, way, ln + .05, ln * .125, "ice", seed=i + 30)
        for k in range(2): crystal("shards", "Spine3", hit + Vector((U(-.04, .04), -.02, U(-.04, .04))), Vector(way) + Vector((U(-.6, .6), U(-.3, .3), U(-.4, .3))), ln * U(.35, .6), ln * .075, "ice", seed=i * 3 + k + 60)
    # A slab across the chest, and somebody in it
    blob("breastplate", "Spine3", [(x, -.085 + abs(x) * .35, z, .062 - .012 * (z < 1.28)) for x in (-.110, -.055, 0, .055, .110) for z in (1.46, 1.39, 1.32)] + [(x, -.075 + abs(x) * .3, z, .046) for x in (-.06, 0, .06) for z in (1.25, 1.19)] + [(.02, -.07, 1.12, .036)], 1900, rough=.016, seed=3, mat="ice")
    icicles("breastplate", "Spine3", [((x, -.112 + abs(x) * .35, 1.195 - .5 * abs(x - .01)), r.uniform(.06, .15), .0100) for x in (-.09, -.055, -.02, .02, .055, .09)], r)
    def small(X, Y, Z): return skull((X + .030) / .78, (Y + .150) / .78 - .05, (Z - 1.385) / .78 + 1.715) * .78
    field("drowned", "Spine3", small, (-.115, -.262, 1.315), (.055, -.085, 1.470), 1100, "face", cell=.002, rough=.0014, seed=9)
    sweep("drowned", "Spine3", [(.095, -.135, 1.33), (.100, -.200, 1.385), (.078, -.215, 1.45)], .0150, .0110, "face", seg=8, rough=.1, seed=4)
    for k in range(4): horn("drowned", "Spine3", (.078 + .010 * (k - 1.5), -.215, 1.45), (.28 * (k - 1.5), -.5, 1), .052, .0055, (0, -.6, -.3), seg=5, rings=7, seed=k, mat="face")
    for s, w in SIDES:
        blob("iceArm", w + "Arm", [(s * .195, .07, 1.500, .105), (s * .25, .075, 1.450, .092), (s * .31, .07, 1.370, .070)], 1100, rough=.020, seed=3 + s, mat="ice")
        for i in range(5): crystal("shardsArm", w + "Arm", (s * (.18 + .030 * i), .07 + .03 * (i % 2), 1.575 - .030 * i), (s * (.25 + .2 * i), .25 - .2 * (i % 3), 1), U(.12, .20), .022, "ice", seed=i + 90 + s)
        blob("iceFore", w + "ForeArm", [(s * .385, .07, 1.255, .062), (s * .43, .07, 1.21, .072), (s * .475, .07, 1.165, .070), (s * .512, .07, 1.128, .056)], 1100, rough=.016, seed=6 + s, mat="ice")
        for i in range(3): crystal("shardsFore", w + "ForeArm", (s * (.40 + .040 * i), .105, 1.275 - .040 * i), (s * .5, .8, .65), .13 - .02 * i, .019, "ice", seed=i + 110 + s)
        icicles("dripArm", w + "Arm", [((s * (.21 + .030 * i), .07 + .02 * (i % 2), 1.385 - .030 * i), r.uniform(.07, .17), .0100) for i in range(5)], r, down=(s * .75, 0, -.70))
        icicles("dripFore", w + "ForeArm", [((s * (.385 + .030 * i), .07 + .02 * (i % 2), 1.195 - .030 * i), r.uniform(.06, .15), .0090) for i in range(5)], r, down=(s * .75, 0, -.70))
        blob("iceLeg", w + "Leg", [(s * (.145 + .018 * k), -.005 + .042 * k, .53 - .35 * k, .086 - .016 * k + .006 * math.sin(k * 9)) for k in (0, .13, .26, .39, .52, .65, .78, .91, 1)], 1200, rough=.022, seed=12 + s, mat="ice")
        for i in range(3): crystal("shardsLeg", w + "Leg", (s * (.150 + .02 * i), -.065 + .02 * i, .560 - .05 * i), (s * .45 * i, -1 + .4 * i, .9), .12, .021, "ice", seed=i + 130 + s)
    for i in range(10):  # its coat, stiff as board
        a = 2 * math.pi * i / 10 + .3; x, y = math.sin(a), -math.cos(a)
        rag("coat", "Hips", (x * .160, .02 + y * .135, 1.035), (math.cos(a), math.sin(a), 0), r.uniform(.40, .70), .16, (x, y, 0), i * 1.9, mat="cloth", tris=420, top=.06)
    icicles("hem", "Hips", [((.185 * math.sin(a), .02 - .160 * math.cos(a), .99 + .02 * math.sin(a * 5)), r.uniform(.09, .24), .0120) for a in (2 * math.pi * i / 22 for i in range(22))], r)


# ---- The Halflife: the suit kept it in for a while ----

def halflife():
    r = random.Random(13)
    back = blob("tumour", "Spine3", [(.03, .20, 1.54, .155), (.17, .15, 1.55, .150), (-.12, .15, 1.50, .110), (.05, .27, 1.40, .140), (.18, .20, 1.38, .120), (-.10, .21, 1.35, .095), (.03, .23, 1.24, .110), (.22, .08, 1.62, .115), (.14, .10, 1.69, .100)], 5200, rough=.030, seed=1, mat="tumour")
    t, c = skin(back), Vector((.05, .14, 1.48))
    for i in range(34):
        d = Vector((r.uniform(-.7, 1), r.uniform(-.15, 1.1), r.uniform(-.7, 1.1))).normalized(); hit = t.ray_cast(c + d * .9, -d, .95)[0]
        if not hit: continue
        q = r.uniform(.016, .038) * (1.5 if i < 6 else 1)
        blob("sacs", "Spine3", [(*(hit - d * q * .35), q), (*(hit + d * q * .25), q * .8)], 150, rough=.004, seed=i, voxel=q / 5, mat="sac")
    # The left of its head is out of the hood; another has come up beside it
    n = len(pieces)
    field("skull", "Head", skull, (-.10, -.13, 1.64), (.10, .045, 1.80), 3000, "face", rough=.0026, seed=9)
    field("jawbone", "Jaw", lambda X, Y, Z: mandible(X, Y, Z + .022), (-.10, -.12, 1.53), (.10, .04, 1.71), 1300, "face", rough=.0022, seed=6)
    face_teeth()
    blob("throat", "Head", [(x, -.060, z, .020) for x in (-.026, 0, .026) for z in (1.595, 1.625, 1.655)], 400, rough=.005, seed=12, voxel=.005, mat="maw")
    for s, _ in SIDES: glint("Head", (s * .0375, -.062, 1.721), .0118)
    refit(n, 1.22, -.034, -.012)
    blob("tumourHead", "Head", [(.072, .01, 1.80, .066), (.105, .03, 1.75, .056), (.045, .05, 1.845, .062), (.095, .075, 1.80, .060), (.02, .075, 1.86, .050), (.10, -.015, 1.70, .036)], 1500, rough=.018, seed=3, mat="tumour")
    for i, (x, y, z, q) in enumerate(((.100, -.035, 1.800, .022), (.060, -.040, 1.852, .026), (.130, .010, 1.770, .024), (.085, .030, 1.890, .028), (.130, .060, 1.820, .026))): blob("sacsHead", "Head", [(x, y, z, q)], 130, rough=.003, seed=i + 40, voxel=q / 5, mat="sac")
    n = len(pieces)
    field("second", "Spine3", skull, (-.10, -.13, 1.64), (.10, .045, 1.80), 1700, "face", rough=.0026, seed=19)
    field("second", "Spine3", lambda X, Y, Z: mandible(X, Y, Z + .030), (-.10, -.12, 1.52), (.10, .04, 1.69), 800, "face", rough=.0022, seed=26)
    for k in range(9):
        a = (k - 4) / 4
        for up in (True, False): horn("second", "Spine3", (.036 * math.sin(a * 1.4), -.056 - .038 * math.cos(a * 1.4), 1.672 if up else 1.582), (a * .25, -.2, -1 if up else 1), U(.016, .028), .0052, (0, .3, 0), seg=5, rings=5, flat=.75, seed=k, blunt=.12)
    blob("second", "Spine3", [(x, -.055, z, .022) for x in (-.022, .022) for z in (1.59, 1.62, 1.655)], 260, rough=.005, seed=2, voxel=.006, mat="maw")
    for s, _ in SIDES: glint("Spine3", (s * .0375, -.062, 1.721), .0108)
    m = Matrix.Translation((.225, -.028, 1.625)) @ Matrix.Rotation(math.radians(24), 4, "Z") @ Matrix.Rotation(math.radians(26), 4, "Y") @ Matrix.Scale(.94, 4) @ Matrix.Translation((0, 0, -1.700))
    for o in pieces[n:]: o.data.transform(m)
    blob("tumour", "Spine3", [(.215, .045, 1.64, .088), (.250, .030, 1.57, .080), (.175, .01, 1.54, .080)], 1300, rough=.016, seed=7, mat="tumour")
    # The seam it came out by, all down the front
    blob("split", "Spine3", [(.010 + .020 * math.sin(z * 17), -.098, z, .044) for z in (1.06, 1.11, 1.16, 1.21, 1.26, 1.31, 1.36, 1.41)] + [(.055, -.09, 1.33, .045), (-.035, -.09, 1.20, .042), (.06, -.09, 1.40, .045)], 2000, rough=.018, seed=8, mat="tumour")
    for i in range(6):
        for s in (1, -1): horn("ribs", "Spine3", (s * .050 + .012, -.120, 1.415 - i * .045), (s * .85, -1, .18 - .08 * i), .125 - .008 * abs(i - 2), .0098, (-s * 1.3, -.1, -.1), seg=7, rings=10, flat=.7, seed=i + s, blunt=.15)
    for i, (x, z, q) in enumerate(((.02, 1.36, .034), (-.02, 1.28, .028), (.035, 1.22, .030), (.0, 1.13, .027))): blob("sacs", "Spine3", [(x, -.140, z, q)], 170, rough=.003, seed=i + 60, voxel=q / 5, mat="sac")
    for s, _ in SIDES:  # the suit, peeled back
        for i in range(4):
            z = 1.40 - .100 * i; p = stick_on((s * .095, 0, z), (s * .3, -1, 0))[0]
            rag("peel", "Spine3" if i < 3 else "Hips", p + Vector((s * .012, -.014, .03)), (s * .35, -.35, -1), r.uniform(.13, .22), .13, (s * 1, -1, 0), i * 2.1 + s, mat="suit", tris=360, top=.05)
    for i in range(9):
        a = math.radians(55 + 250 * i / 8); x, y = math.sin(a), -math.cos(a)
        rag("peelBack", "Spine3", (x * .21 + .02, .10 + y * .15, 1.47 - .03 * (i % 3)), (math.cos(a), math.sin(a), 0), r.uniform(.26, .50), .15, (x, y, 0), i * 1.8, mat="suit", tris=400, top=.07)
    for i in range(6):
        a = 2 * math.pi * i / 6 + .5; x, y = math.sin(a), -math.cos(a)
        rag("peelHips", "Hips", (x * .165, .02 + y * .140, 1.02), (math.cos(a), math.sin(a), 0), r.uniform(.26, .44), .15, (x, y, 0), i * 2.3, mat="suit", tris=360, top=.07)
    # One arm has outgrown its sleeve
    blob("armL", "LeftArm", [(.20, .07, 1.485, .128), (.26, .075, 1.43, .122), (.32, .07, 1.355, .105), (.35, .06, 1.31, .094)], 1900, rough=.026, seed=4, mat="tumour")
    blob("foreL", "LeftForeArm", [(.375, .07, 1.265, .096), (.425, .07, 1.215, .112), (.475, .07, 1.165, .098), (.520, .07, 1.120, .076)], 1900, rough=.024, seed=5, mat="tumour")
    blob("handL", "LeftHand", [(.570, .065, 1.070, .052), (.600, .060, 1.035, .046)], 420, rough=.010, seed=6, mat="tumour", voxel=.008)
    for i in range(13):
        k = r.uniform(0, 1); fore = i > 5
        p = Vector((.385 + .13 * k, .07, 1.255 - .13 * k)) if fore else Vector((.20 + .12 * k, .07, 1.485 - .13 * k))
        d = Vector((.6 * r.uniform(-.3, 1), r.uniform(-1, 1), .7 * r.uniform(-.2, 1))).normalized(); q = r.uniform(.020, .036)
        blob("sacsFore" if fore else "sacsArm", "LeftForeArm" if fore else "LeftArm", [(*(p + d * (.094 if fore else .112)), q)], 140, rough=.003, seed=i + 70, voxel=q / 5, mat="sac")
    for i in range(5): horn("spurs", "LeftForeArm", (.40 + .028 * i, .135, 1.275 - .028 * i), (.45, .8, .55), .13 - .014 * i, .0155, (0, -.1, .5), seg=7, rings=9, seed=i)
    for i in range(3): rag("sleeve", "LeftArm", (.25 + .04 * i, .07, 1.43 - .04 * i), (1, .5 * (i - 1), -.7), r.uniform(.18, .30), .12, (.4, (.9 if i % 2 else -.9), 0), i * 2.1, mat="suit", tris=300, top=.06)
    blob("armR", "RightForeArm", [(-.42, .07, 1.22, .060), (-.46, .075, 1.18, .058)], 360, rough=.016, seed=9, mat="tumour")
    for i in range(4):  # hoses, torn out
        x = -.06 - .03 * i; o = Vector((x, -.115, 1.50 - .02 * i))
        sweep("hoses", "Spine3", [o + Vector((0, .04, 0)), o + Vector((-.02, -.05, -.05)), o + Vector((-.05, -.06, -.17 - .03 * i)), o + Vector((-.04 - .02 * i, -.025, -.28 - .05 * i))], .0130, .0125, "rubber", seg=9, rings=26, rough=.06, seed=i)


# ---- The Red Harvest: the whole horde, on one pair of legs ----

def harvest():
    r = random.Random(29)
    back = blob("mound", "Spine3", [(0, .19, 1.58, .175), (.18, .15, 1.57, .150), (-.18, .15, 1.57, .150), (0, .31, 1.45, .165), (.19, .25, 1.39, .135), (-.19, .25, 1.39, .135), (0, .30, 1.26, .140), (.10, .22, 1.16, .10), (-.10, .22, 1.16, .10), (0, .20, 1.73, .105)], 5200, rough=.032, seed=1)
    t, c = skin(back), Vector((0, .18, 1.48))
    def head(at, turn, size, seed, jaw=.026, tris=1250):  # somebody
        n = len(pieces)
        field("heads", "Spine3", skull, (-.10, -.13, 1.64), (.10, .045, 1.82), tris, "face", cell=.0021, rough=.0022, seed=seed)
        field("heads", "Spine3", lambda X, Y, Z: mandible(X, Y, Z + jaw), (-.10, -.12, 1.50), (.10, .04, 1.70), 560, "face", cell=.0021, rough=.002, seed=seed + 7)
        for k in range(7):
            a = (k - 3) / 3
            for up in (True, False): horn("heads", "Spine3", (.035 * math.sin(a * 1.4), -.056 - .038 * math.cos(a * 1.4), 1.672 if up else 1.612 - jaw), (a * .2, -.2, -1 if up else 1), U(.014, .024), .0056, (0, .3, 0), seg=5, rings=4, flat=.75, seed=k, blunt=.15)
        blob("heads", "Spine3", [(x, -.050, z, .023) for x in (-.022, .022) for z in (1.600, 1.630, 1.660)], 160, rough=.005, seed=seed, voxel=.007, mat="maw")
        blob("heads", "Spine3", [(s * .0375, -.056, 1.721, .0110) for s in (1, -1)], 120, rough=0, voxel=.0035, mat="black")
        m = Matrix.Translation(at) @ turn @ Matrix.Scale(size, 4) @ Matrix.Translation((0, 0, -1.70))
        for o in pieces[n:]: o.data.transform(m)
    for i, (d, size) in enumerate((((.85, .05, .75), 1.0), ((-.88, .0, .70), 1.02), ((.62, .85, .80), .95), ((-.55, .90, .85), .98), ((1, .70, .05), .92), ((-1, .75, .0), .94), ((.15, 1, .35), .98), ((-.45, 1, -.10), .90), ((.50, 1, -.30), .92), ((.0, 1, -.75), .86))):
        d = Vector(d).normalized(); hit = t.ray_cast(c + d * .9, -d, .95)[0]
        if not hit: continue
        face = math.atan2(d.x, -d.y)
        turn = Matrix.Rotation(face, 4, "Z") @ Matrix.Rotation(math.radians(-22 * d.z - 8), 4, "X") @ Matrix.Rotation(math.radians(r.uniform(-28, 28)), 4, "Y")
        head(hit - d * .012 + Vector((0, 0, .02)), turn, size, i * 3 + 2, r.uniform(.012, .040))
    def limb(at, out_, size, seed):  # an arm, still reaching
        rr = random.Random(seed); d = Vector(out_).normalized(); at = Vector(at)
        e = at + d * .20 * size + Vector((0, 0, -.02)); bend = (d * .45 + Vector((rr.uniform(-.5, .5), rr.uniform(-.8, .1), rr.uniform(.25, 1)))).normalized(); h = e + bend * .20 * size
        def f(X, Y, Z): return join(join(join(rod(X, Y, Z, at - d * .05, e, .036 * size, .026 * size), ball(X, Y, Z, e, (.032 * size,) * 3), .012), rod(X, Y, Z, e, h, .027 * size, .0165 * size), .010), ball(X, Y, Z, h + bend * .02, (.027 * size, .024 * size, .030 * size)), .012)
        lo, hi = [min(p[i] for p in (at - d * .05, e, h + bend * .02)) - .05 for i in range(3)], [max(p[i] for p in (at - d * .05, e, h + bend * .02)) + .05 for i in range(3)]
        field("arms", "Spine3", f, lo, hi, 760, "face", cell=.0036, rough=.0034, seed=seed)
        side = bend.orthogonal().normalized()
        for k in range(5): horn("arms", "Spine3", h + bend * .030 + side * (k - 2) * .0115 * size, bend + side * (k - 2) * .24, (.085 if k else .055) * size * rr.uniform(.85, 1.1), .0082 * size, tuple(-side.cross(bend) * .9), seg=6, rings=8, seed=k, mat="face", blunt=.25)
    for i, (x, z, d) in enumerate(((.10, 1.72, (.35, .55, 1)), (-.13, 1.71, (-.45, .40, 1)), (.24, 1.55, (1, .55, .55)), (-.25, 1.53, (-1, .60, .45)), (.16, 1.30, (.9, 1, .05)), (-.17, 1.28, (-.9, 1, .0)), (.02, 1.60, (.05, 1, .75)), (-.05, 1.34, (-.1, 1, .15)), (.10, 1.17, (.5, 1, -.35)))):
        hit = t.ray_cast(Vector((x, .9, z)), Vector((0, -1, 0)))[0] or Vector((x, .2, z))
        limb(hit - Vector((0, .02, 0)), d, 1.08 if i < 4 else .95, i + 5)
    # Its own face: a skull too big for it, and a crown of other people's bones
    n = len(pieces)
    field("skull", "Head", skull, (-.10, -.13, 1.64), (.10, .045, 1.80), 3200, "face", rough=.0028, seed=4)
    field("jawbone", "Jaw", lambda X, Y, Z: mandible(X, Y, Z + .030), (-.10, -.12, 1.52), (.10, .04, 1.70), 1500, "face", rough=.0026, seed=7)
    face_teeth(skip=((9, False),))
    for s, _ in SIDES:
        horn("fangs", "Jaw", (s * .044, -.060, 1.588), (s * .30, -.35, 1), .075, .0100, (0, .25, .2), seg=7, rings=8, seed=s, blunt=.08)
        glint("Head", (s * .0375, -.062, 1.721), .0132)
    blob("throat", "Head", [(x, -.058, z, .022) for x in (-.026, 0, .026) for z in (1.588, 1.622, 1.655)], 400, rough=.005, seed=12, voxel=.005, mat="maw")
    refit(n, 1.34, -.026, .006)
    blob("scalp", "Head", [(0, .045, 1.82, .112), (.06, .05, 1.79, .085), (-.06, .05, 1.79, .085), (0, .11, 1.74, .100)], 1300, rough=.020, seed=21)
    for i in range(15):
        a = math.radians(-118 + 236 * i / 14); d = Vector((math.sin(a), .25 - .70 * math.cos(a), 0))
        ln = (.30 if i % 2 == 0 else .19) * U(.9, 1.1)
        p = Vector((d.x * .108, .045 + d.y * .095, 1.850 - .030 * abs(math.sin(a))))
        horn("crown", "Head", p, (d.x * .62, d.y * .25 + .10, 1), ln, .0185, (-d.x * .25, .1, .1), seg=8, rings=12, seed=i * 1.3, blunt=.20, flat=.8)
        if i % 2 == 0:  # the knuckle at the end of a thigh bone
            e = p + (Vector((d.x * .55, d.y * .22 + .13, 1.05))).normalized() * ln * .97
            blob("crown", "Head", [(*(e + Vector((q * .011, 0, 0))), .0140) for q in (1, -1)], 90, rough=.003, voxel=.005, seed=i, mat="bone")
    sweep("crown", "Head", [(.120 * math.sin(a), .045 - .118 * math.cos(a), 1.850 - .020 * abs(math.sin(a)) + .006 * math.sin(a * 7)) for a in (2 * math.pi * i / 20 for i in range(21))], .0165, .0165, "flesh", seg=8, rings=70, rough=.4, seed=3)
    # Chest: ribs on ribs, and the moon behind them
    blob("heart", "Spine3", [(0, -.120, 1.335, .062), (.035, -.112, 1.375, .048), (-.040, -.112, 1.365, .050), (.01, -.115, 1.275, .050)], 900, rough=.013, seed=4, mat="ember")
    blob("wound", "Spine3", [(s * .080, -.100, z, .040) for s in (1, -1) for z in (1.22, 1.28, 1.34, 1.40)] + [(0, -.100, 1.44, .044), (0, -.100, 1.18, .044)], 1200, rough=.018, seed=8)
    for i in range(7):
        for s in (1, -1): horn("ribs", "Spine3", (s * .090, -.125, 1.445 - i * .042), (s * .85, -1, .22 - .08 * i), .185 - .011 * abs(i - 2), .0135, (-s * 1.9, -.05, -.1), seg=8, rings=12, flat=.7, seed=i + s, blunt=.14)
    for s, w in SIDES:
        blob("growthArm", w + "Arm", [(s * .20, .07, 1.49, .128), (s * .26, .075, 1.43, .122), (s * .315, .07, 1.365, .102), (s * .35, .07, 1.315, .084)], 1900, rough=.026, seed=2 + s)
        blob("growthFore", w + "ForeArm", [(s * .375, .07, 1.265, .084), (s * .425, .07, 1.215, .092), (s * .475, .07, 1.165, .082), (s * .515, .07, 1.125, .064)], 1700, rough=.022, seed=5 + s)
        for i in range(5):  # bracers of fingers
            a = 2 * math.pi * i / 5 + .4; p = Vector((s * .455, .07, 1.185)); dd = Vector((s * .7, 0, -.7)); x = Vector((0, 1, 0)); y = dd.cross(x).normalized()
            o = x * math.cos(a) + y * math.sin(a)
            horn("bracers", w + "ForeArm", p + o * .088 - dd * .05, dd + o * .10, .135, .0115, tuple(-o * .5), seg=6, rings=10, seed=i, mat="face", blunt=.25)
        for i in range(4): horn("shoulder", w + "Arm", (s * (.19 + .040 * i), .06 + .02 * i, 1.605 - .035 * i), (s * (.35 + .25 * i), .10, 1), .20 - .025 * i, .0235, (-s * .4, 0, .3), seed=i * 2 + s, flat=.75)
        for i in range(3): horn("growthLeg", w + "Leg", (s * (.140 + .020 * i), -.060 + .03 * i, .570 - .03 * i), (s * .4 * i, -1 + .4 * i, .9), .12, .0200, (0, .3, .5), seed=i, flat=.7)
    for i in range(11):  # a cloak of what they wore, skin and all
        a = math.radians(78 + 204 * i / 10); x, y = math.sin(a), -math.cos(a)
        rag("cloak", "Spine3", (x * .235, .11 + y * .16, 1.48), (math.cos(a), math.sin(a), 0), r.uniform(.80, 1.12), .20, (x, y, 0), i * 1.7 + .3, mat="hide" if i % 2 else "cloth", tris=560, top=.08)
    for i in range(9):
        a = 2 * math.pi * i / 9 + .3; x, y = math.sin(a), -math.cos(a)
        rag("belt", "Hips", (x * .185, .02 + y * .165, 1.05), (math.cos(a), math.sin(a), 0), r.uniform(.36, .62), .17, (x, y, 0), i * 2.1, mat="hide" if i % 3 else "cloth", tris=420, top=.07)
    for s, d in ((1, .07), (-1, -.07)):  # spines, for a girdle
        for k in range(13): horn("girdle", "Hips", (.200 * math.sin(k * .242 * s), .02 - .172 * math.cos(k * .242 * s), 1.045 - .010 * math.sin(k * .8)), (math.sin(k * .242 * s), -math.cos(k * .242 * s), .3), .048, .0190, (0, 0, .3), seg=6, rings=6, seed=k, flat=.6, blunt=.2)


def alone():
    """Not worn by anybody: the body is moved away, so it neither shades nor hides anything."""
    import sculpt
    me = sculpt.body.data
    me.transform(Matrix.Translation((0, 0, 60)))
    sculpt.tree = BVHTree.FromPolygons([v.co.copy() for v in me.vertices], [tuple(p.vertices) for p in me.polygons])


def heap():
    """What the Ashen falls into, and gets up from."""
    alone(); r = random.Random(5)
    blob("heap", "Origin", [(0, 0, .02, .34), (.22, .08, .0, .26), (-.24, .05, .0, .27), (.05, -.22, .0, .25), (-.06, .22, .0, .26), (0, .02, .28, .25), (.06, .0, .50, .20), (-.03, .02, .70, .165), (.02, -.01, .90, .125)], 2600, rough=.050, seed=2, voxel=.018, mat="ash")
    t = skin(pieces[-1])
    for i in range(44):
        a, z = r.uniform(0, 6.283), r.uniform(.05, 1.0) ** 1.3
        d = Vector((math.sin(a), math.cos(a), .15)).normalized(); hit = t.ray_cast(Vector((0, 0, z)) + d * 1.2, -d, 1.3)[0]
        if hit: q = r.uniform(.035, .085); up = (Vector((0, 0, 1)) + d * r.uniform(.1, .9)).normalized(); slab("leaves", "Origin", hit + up * q * .5, d, up, q * .75, q * 1.25, .0075, i, "ash", tris=110)
    n = len(pieces)  # somebody's in there
    field("skull", "Origin", skull, (-.10, -.13, 1.64), (.10, .045, 1.80), 2200, "ash", rough=.0040, seed=2)
    field("skull", "Origin", lambda X, Y, Z: mandible(X, Y, Z + .030), (-.10, -.12, 1.52), (.10, .04, 1.69), 900, "ash", rough=.0036, seed=6)
    m = Matrix.Translation((.01, -.06, 1.02)) @ Matrix.Rotation(math.radians(-24), 4, "X") @ Matrix.Rotation(math.radians(14), 4, "Y") @ Matrix.Scale(1.15, 4) @ Matrix.Translation((0, 0, -1.68))
    for o in pieces[n:]: o.data.transform(m)
    for i in range(6):
        for s in (1, -1): horn("ribs", "Origin", (s * .05, -.10, .84 - i * .060), (s * .9, -.9, .2), .20 - .008 * i, .0130, (-s * 2.0, .3, -.1), seg=7, rings=10, flat=.7, seed=i + s, mat="ash", blunt=.15)
    for s, x, z in ((1, .20, .62), (-1, -.22, .50)):  # and reaching out of it
        a, e, h = Vector((x * .6, -.04, z)), Vector((x * 1.5, -.22, z + .04)), Vector((x * 1.35, -.42, z + .17))
        sweep("arms", "Origin", [a, e, h], .040, .022, "ash", seg=9, rings=18, rough=.25, seed=s)
        for k in range(5): horn("arms", "Origin", h + Vector(((k - 2) * .014, 0, 0)), ((k - 2) * .22, -.6, .7), .10, .0090, (0, -.5, -.8), seg=6, rings=8, seed=k, mat="ash", blunt=.25)
    blob("coals", "Origin", [(0, -.085, z, .075) for z in (.50, .60, .70, .78)] + [(.10, -.26, .16, .07), (-.16, -.22, .12, .07)], 900, rough=.020, seed=4, mat="coal")


def pool():
    """What the Halflife leaves: flat, and still working."""
    alone(); r = random.Random(9)
    def slick(X, Y, Z):
        R, A = np.sqrt(X * X + Y * Y), np.arctan2(Y, X)
        edge = 1.05 + .17 * np.sin(A * 3 + 1) + .12 * np.sin(A * 5 + 2.3) + .07 * np.sin(A * 9)
        top = .050 * np.clip(1 - (R / edge) ** 4, -1, 1) + .010 * np.sin(X * 13 + 1) * np.sin(Y * 11)
        return np.maximum(Z - top, -.03 - Z)
    field("slick", "Origin", slick, (-1.5, -1.5, -.05), (1.5, 1.5, .10), 2600, "tumour", cell=.018, rough=.010, seed=3)
    for i in range(26):
        a, q = r.uniform(0, 6.283), r.uniform(.03, .10); d = r.uniform(.05, .95)
        blob("bubbles", "Origin", [(math.sin(a) * d, math.cos(a) * d, .030, q)], 170, rough=.006, seed=i, voxel=q / 6, mat="sac")
    for i in range(7):
        a = r.uniform(0, 6.283); d = r.uniform(.3, .8); sweep("strands", "Origin", [(math.sin(a) * d, math.cos(a) * d, .03), (math.sin(a + .3) * d, math.cos(a + .3) * d, .10), (math.sin(a + .7) * d * .9, math.cos(a + .7) * d * .9, .03)], .022, .012, "tumour", seg=7, rough=.3, seed=i)


# Each zombie's own skin as the game has it, under the tint BossLook gives it.
SKINS = dict(butcher=(.098, .050, .041), matron=(.088, .056, .046), furnace=(.10, .062, .050), shade=(.10, .075, .058), brood=(.105, .060, .042), conductor=(.076, .044, .027), quarryman=(.105, .080, .062),
             hollow=(.100, .060, .034), ashen=(.080, .060, .052), buried=(.100, .066, .042), rime=(.085, .088, .098), halflife=(.105, .060, .040), harvest=(.092, .050, .040), heap=(.080, .060, .052), pool=(.095, .080, .030))
BODIES = dict(butcher=butcher, matron=matron, furnace=furnace, shade=shade, brood=brood, conductor=conductor, quarryman=quarryman,
              hollow=hollow, ashen=ashen, buried=buried, rime=rime, halflife=halflife, harvest=harvest, heap=heap, pool=pool)
who, body_path, out = sys.argv[sys.argv.index("--") + 1:][:3]
os.makedirs(out, exist_ok=True)
tree = begin(body_path, 7, skin_colour=SKINS[who])
BODIES[who]()
end(out, who, maw_z=1.628 + (.047 if who == "quarryman" else 0))
