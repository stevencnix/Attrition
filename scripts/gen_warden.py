"""Sculpts what the Warden has become (Models/warden.obj and its textures), fitted to the game's soldier zombie.

    blender -b -P scripts/gen_warden.py -- <soldier LOD0 .obj from the game's bundle> <out folder>

The tools are in sculpt.py.
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sculpt import *  # noqa: E402,F403

body_path, out = sys.argv[sys.argv.index("--") + 1:][:2]
os.makedirs(out, exist_ok=True)
tree = begin(body_path, 7, lies=True, skin_colour=(.088, .056, .038))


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
# ---- His face: a skull with the flesh coming off it ----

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

end(out, "warden", flat_jpg=False)
