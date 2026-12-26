#!/usr/bin/env python3
"""Fit sculpted pieces to the player, for costumes ("kit" in costumes.json): the boss models, or a costume's own.

    python3 scripts/costumes/bake_kits.py [--only Rime] [--preview folder]

A slot of a costume takes:
    "kit": {"from": "rime", "pieces": ["crown@Head", "glacier", ...], "scale": 1.1, "move": [0, 0.02, 0]}
  from    the model: models/<from>.obj.gz here (made on a player, by gen_biome_kits.py; its textures
          are Costumes/kits/<from>_col.jpg and so on), else the boss's Models/<from>.obj.gz
          Cloth that follows the body is an object "name@*": in the player's rest pose, each "v" followed by "w <bone> <weight> ..."
          and the bones' bind poses in "b" lines. It needs a fit for each body: <from>_Female.obj.gz and <from>_Male.obj.gz
          (fit_knit.py), which give kits/<Key><Slot>_Female.obj.gz and _Male.obj.gz
  pieces  its objects: "name@Bone", or "name" for every one of that name. A piece can also be
          {"piece": "horns@Head", "scale": 1.2, "move": [x, y, z], "bone": "Spine3"}
          (metres in the player's rest pose: x to its left, y up, z forward)
  scale   about the middle of the slot's pieces on each bone (default 1); move: metres, for all of them

The zombies stand with other proportions than the players, but their bones have the same names and axes, so each
piece goes from the zombie's bone to the player's (skeletons.json: both rest poses, from the game's own files).
Pieces on the Jaw go on the Head: a mask doesn't talk. Written as Costumes/kits/<Key><Slot>.obj.gz in each
bone's own space, which Source/CostumeKits.cs hangs on the player. A boss's textures stay in Models/.
"""
import argparse
import gzip
import io
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
MOD = os.path.dirname(os.path.dirname(HERE))
SEXES = ("Female", "Male")
BINDS = {}  # bone -> its bind pose, from the "b" lines (the same for both bodies)
SLOTS = {"head": "Head", "chest": "Chest", "hands": "Hands", "feet": "Feet"}


def inverse(m):
    """Of a rotation and a move, 3 rows of 4."""
    r = [[m[c * 4 + k] for c in range(3)] for k in range(3)]
    t = [m[3], m[7], m[11]]
    return [x for k in range(3) for x in (*r[k], -sum(r[k][c] * t[c] for c in range(3)))]


def point(m, p):
    return [m[k * 4] * p[0] + m[k * 4 + 1] * p[1] + m[k * 4 + 2] * p[2] + m[k * 4 + 3] for k in range(3)]


def turn(m, p):
    return [m[k * 4] * p[0] + m[k * 4 + 1] * p[1] + m[k * 4 + 2] * p[2] for k in range(3)]


def read(path):
    """[(name, bone, vertices, normals, uvs, triangles, weights)]; the three lists run together, as Attrition writes them."""
    out, first = [], 1
    with gzip.open(path, "rt", encoding="utf-8") as f:
        for line in f:
            s = line.split()
            if not s:
                continue
            if s[0] == "o":
                first += len(out[-1][2]) if out else 0
                name, bone = s[1].split("@")
                out.append((name, bone, [], [], [], [], []))
            elif s[0] == "b":
                BINDS[s[1]] = " ".join(s[2:])
            elif s[0] == "w":
                out[-1][6].append(" ".join(s[1:]))
            elif s[0] == "v":
                out[-1][2].append([float(x) for x in s[1:4]])
            elif s[0] == "vn":
                out[-1][3].append([float(x) for x in s[1:4]])
            elif s[0] == "vt":
                out[-1][4].append(s[1:3])
            elif s[0] == "f":
                out[-1][5].append([int(x.split("/")[0]) - first for x in s[1:4]])
    return out


def bake(model, skeleton, player, kit, where):
    """The pieces asked for, as (name, bone, vertices in the player's rest pose, normals, uvs, triangles)."""
    got = []
    for ask in kit["pieces"]:
        ask = {"piece": ask} if isinstance(ask, str) else ask
        name, _, bone = ask["piece"].partition("@")
        found = [p for p in model if p[0] == name and (not bone or p[1] == bone) and p[5]]
        if not found:
            sys.exit(f"{where}: {kit['from']} has no piece '{ask['piece']}'. It has: " + ", ".join(sorted({p[0] + '@' + p[1] for p in model})))
        for n, b, v, vn, vt, f, w in found:
            if b == "*":
                got.append([n, b, v, vn, vt, f, ask, w])
                continue
            b = "Head" if b == "Jaw" else b
            to = ask.get("bone", b)
            if b not in skeleton or to not in player:
                sys.exit(f"{where}: no bone {b} or {to} in skeletons.json")
            into, back = skeleton[b], inverse(player[b])
            got.append([n, to, [point(back, point(into, p)) for p in v], [turn(back, turn(into, p)) for p in vn], vt, f, ask, w])
    if "scale" in kit or any("scale" in g[6] for g in got):
        for bone in {g[1] for g in got}:
            pts = [p for g in got if g[1] == bone for p in g[2]]
            mid = [(min(p[k] for p in pts) + max(p[k] for p in pts)) / 2 for k in range(3)]
            for g in got:
                k = kit.get("scale", 1) * g[6].get("scale", 1)
                if g[1] == bone and k != 1:
                    g[2] = [[mid[a] + (p[a] - mid[a]) * k for a in range(3)] for p in g[2]]
    for g in got:
        m = [kit.get("move", [0, 0, 0])[a] + g[6].get("move", [0, 0, 0])[a] for a in range(3)]
        if any(m):
            g[2] = [[p[a] + m[a] for a in range(3)] for p in g[2]]
    return got


def write(path, pieces, spaces):
    """spaces: bone -> matrix to write it in, or None to leave it in the player's rest pose."""
    b, first = io.StringIO(), 1
    b.write("# Made by tools/bake_kits.py\n")
    used = dict.fromkeys(b for g in pieces if g[1] == "*" for w in g[7] for b in w.split()[::2])
    for bone in used:
        b.write(f"b {bone} {BINDS[bone]}\n")
    for name, bone, v, vn, vt, f, _, w in pieces:
        m = spaces[bone] if spaces and bone != "*" else None
        b.write(f"o {name}@{bone}\n")
        for i, p in enumerate(v):
            b.write("v %.4f %.4f %.4f\n" % tuple(point(m, p) if m else p))
            if bone == "*":
                b.write(f"w {w[i]}\n")
        for p in vn:
            b.write("vn %.3f %.3f %.3f\n" % tuple(turn(m, p) if m else p))
        for p in vt:
            b.write("vt %s %s\n" % tuple(p))
        for t in f:
            b.write("f " + " ".join(f"{i + first}/{i + first}/{i + first}" for i in t) + "\n")
        first += len(v)
    with open(path, "wb") as raw, gzip.GzipFile(filename="", mode="wb", fileobj=raw, mtime=0) as z:  # the same bytes every time
        z.write(b.getvalue().encode())


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--only", help="just this costume (its key)")
    ap.add_argument("--preview", help="also write them as they sit on a player, here")
    a = ap.parse_args()
    spec = json.load(open(os.path.join(HERE, "costumes.json"), encoding="utf-8"))
    bones = json.load(open(os.path.join(HERE, "skeletons.json")))
    models, made, total = {}, set(), 0
    out = os.path.join(MOD, "Costumes", "kits")
    for c in spec["costumes"]:
        for field, slot in SLOTS.items():
            piece = c.get(field)
            if not isinstance(piece, dict) or "kit" not in piece:
                continue
            kit = piece["kit"]
            src = kit["from"]
            both = all(os.path.exists(os.path.join(HERE, "models", f"{src}_{x}.obj.gz")) for x in SEXES)
            for sex in [f"_{x}" for x in SEXES] if both else [""]:
                file = f"{c['key']}{slot}{sex}.obj.gz"
                made.add(file)
                if a.only and a.only != c["key"]:
                    continue
                own = os.path.join(HERE, "models", f"{src}{sex}.obj.gz")
                if src + sex not in models:
                    models[src + sex] = read(own if os.path.exists(own) else os.path.join(MOD, "Models", src + ".obj.gz"))
                got = bake(models[src + sex], bones["player" if os.path.exists(own) else src], bones["player"], kit, f"{c['key']} {field}")
                os.makedirs(out, exist_ok=True)
                write(os.path.join(out, file), got, bones["player"])
                if a.preview:
                    os.makedirs(a.preview, exist_ok=True)
                    write(os.path.join(a.preview, file), got, None)
                n = sum(len(g[5]) for g in got)
                total += n
                print(f"  {c['key']}{slot}{sex}: {len(got)} pieces, {n} triangles")
    if os.path.isdir(out):
        for f in os.listdir(out):
            if f.endswith(".obj.gz") and f not in made:
                os.remove(os.path.join(out, f))  # a costume that's gone or renamed
    print(f"{total} triangles in Costumes/kits/")


if __name__ == "__main__":
    main()
