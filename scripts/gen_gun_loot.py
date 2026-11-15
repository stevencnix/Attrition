#!/usr/bin/env python3
"""Gun containers hold guns: writes the gun-only loot section of Config/loot.xml.

Vanilla gun safes, gun racks, gun store crates, ammo displays, ammo piles and munitions boxes draw from
the shared weapon groups, which mix melee weapons, melee mods and robotics in with the guns (a bone knife
in a locked gun safe). For each such container this builds gun-only copies of every group it draws from
that can reach a melee/robotic item, and points the container at the copies. Groups with no melee stay
shared. Weapon bags, military lockers and police cars are left alone: a machete or baton fits there.

Run after a game update:  scripts/gen_gun_loot.py ["/path/to/7 Days To Die"]
"""
import copy
import os
import re
import sys
import xml.etree.ElementTree as ET

GAME = sys.argv[1] if len(sys.argv) > 1 else os.path.expanduser("~/.local/share/Steam/steamapps/common/7 Days To Die")
VANILLA = os.path.join(GAME, "Data/Config/loot.xml")
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Config", "loot.xml")

CONTAINERS = ["gunSafe", "gunRack", "shotgunMessiahCrate", "ammoDisplay",
              "ammoPileSmall", "ammoPileMed", "ammoPileLarge", "munitions"]
NOT_GUN = re.compile(r"^(meleeWpn|modMelee|gunBot|meleeBot|gunBowT0PrimitiveBow$)")  # melee weapons, parts and mods; robotics; the stick bow
PREFIX = "attritionGun_"
BEGIN, END = "<!-- BEGIN gun-only containers (scripts/gen_gun_loot.py) -->", "<!-- END gun-only containers -->"

root = ET.parse(VANILLA).getroot()
order = [g.get("name") for g in root.iter("lootgroup")]
groups = {g.get("name"): g for g in root.iter("lootgroup")}
containers = {c.get("name"): c for c in root.iter("lootcontainer")}

dirty_memo = {}
def dirty(name, seen=()):
    """Can this group give a melee or robotic item?"""
    if name in dirty_memo: return dirty_memo[name]
    g = groups.get(name)
    d = False
    if g is not None and name not in seen:
        for it in g.findall("item"):
            if it.get("group"): d = d or dirty(it.get("group"), seen + (name,))
            elif NOT_GUN.match(it.get("name") or ""): d = True
    dirty_memo[name] = d
    return d

made = {}  # vanilla name -> gun copy element (None when nothing gun-like is left)
def gun_copy(name):
    if name in made: return made[name]
    made[name] = None  # cycle guard
    src = groups[name]
    g = ET.Element("lootgroup", dict(src.attrib, name=PREFIX + name))
    for it in src.findall("item"):
        sub = it.get("group")
        if sub:
            if dirty(sub):
                if gun_copy(sub) is None: continue
                it = copy.deepcopy(it); it.set("group", PREFIX + sub)
            g.append(copy.deepcopy(it))
        elif not NOT_GUN.match(it.get("name") or ""):
            g.append(copy.deepcopy(it))
    made[name] = g if len(g) else None
    return made[name]

sets, tops = [], []
for cname in CONTAINERS:
    c = containers.get(cname)
    if c is None: print(f"warning: no container {cname}", file=sys.stderr); continue
    for it in c.findall("item"):
        top = it.get("group")
        if not top or not dirty(top) or top in tops: continue
        tops.append(top)
        for child in groups[top].findall("item"):
            sub = child.get("group")
            if sub and dirty(sub):
                if gun_copy(sub) is None:
                    sets.append(f"\t<remove xpath=\"/lootcontainers/lootgroup[@name='{top}']/item[@group='{sub}']\"/>")
                else:
                    sets.append(f"\t<set xpath=\"/lootcontainers/lootgroup[@name='{top}']/item[@group='{sub}']/@group\">{PREFIX}{sub}</set>")
        for child in groups[top].findall("item"):
            if not child.get("group") and NOT_GUN.match(child.get("name") or ""):
                sets.append(f"\t<remove xpath=\"/lootcontainers/lootgroup[@name='{top}']/item[@name='{child.get('name')}']\"/>")

# Each copy goes in just before its vanilla original, so everything it references is already defined.
new = [n for n in order if made.get(n) is not None]
inserts = []
for n in new:
    g = made[n]
    ET.indent(g, space="\t", level=2)
    inserts += [f"\t<insertBefore xpath=\"/lootcontainers/lootgroup[@name='{n}']\">",
                "\t\t" + ET.tostring(g, encoding="unicode").strip(), "\t</insertBefore>"]
sets = list(dict.fromkeys(sets))  # a group can list the same child twice; one set covers both
section = "\n".join([
    "\t" + BEGIN,
    "\t<!-- Gun safes, gun racks, gun store crates, ammo displays, ammo piles and munitions boxes hold",
    "\t     guns, gun parts, gun mods and ammo: no melee weapons, melee mods or robotics. -->",
    *inserts,
    *sets,
    "\t" + END,
])

text = open(OUT, encoding="utf-8").read()
if BEGIN in text:
    text = re.sub(r"\t?" + re.escape(BEGIN) + r".*?" + re.escape(END), lambda m: section, text, flags=re.S)
else:
    i = text.rstrip().rfind("</configs>")
    text = text[:i] + section + "\n</configs>\n"
open(OUT, "w", encoding="utf-8").write(text)
print(f"{len(new)} gun-only groups, {len(sets)} redirects for: {', '.join(tops)}")
