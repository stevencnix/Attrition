#!/usr/bin/env python3
"""Writes Config/costumes.xml (items.xml includes it) and the costumes' lines in Config/Localization.csv from costumes.json.

    python3 scripts/costumes/gen_costumes.py                    # finds the game itself
    python3 scripts/costumes/gen_costumes.py --game "/path/to/7 Days To Die"

Run bake_kits.py first if a "kit" changed. In costumes.json:
  "index"    NEVER change or reuse one: wardrobe ids are idBase + index*4 + slot (head 0, chest 1, hands 2, feet 3), and
             they're saved in player files
  "key"      "Scavenger" gives the items costumeAttrScavengerHead/Chest/Hands/Feet and the box costumeAttrScavengerBox
  "name", "desc", "earn"   what the player reads; how it's really earned is in Costumes/rewards.xml
  "tint"     the box icon's colour; "glow": "r,g,b" is the colour of what glows on its kits
  "recolor"  "r,g,b" (0-255) tints every piece
  "head", "chest", "hands", "feet"   leave one out to not change it. Either a game item to copy the look of, or
      {"item": "armorPreacherOutfit", "recolor": "40,40,40", "kit": {...}}   the same, with its own tint or sculpted pieces
      {"base": "body", "textures": {"_Albedo": "textures/x_{sex}.png"}}      the player's own body (or hands, feet), with
                                                                             other textures (in Costumes/) or a kit on it
      "kit" is described in bake_kits.py
"""
import argparse
import csv
import io
import json
import os
import sys
import xml.etree.ElementTree as ET
from xml.sax.saxutils import quoteattr

HERE = os.path.dirname(os.path.abspath(__file__))
MOD = os.path.dirname(os.path.dirname(HERE))
ASSETS = os.path.join(MOD, "Costumes")
AT = "Attrition/Costumes"  # how the mod's code finds them
SLOTS = [("head", "Head", 0), ("chest", "Chest", 1), ("hands", "Hands", 2), ("feet", "Feet", 3)]
TAGS = {
    "Head": "head,armor,armorHead,costume",
    "Chest": "upperbody,chest,armor,armorChest,costume",
    "Hands": "upperbody,hands,armor,armorHands,costume",
    "Feet": "lowerbody,feet,armor,armorFeet,costume",
}
WORD = {"Head": "Headwear", "Chest": "Outfit", "Hands": "Gloves", "Feet": "Boots"}


def find_game(explicit):
    cands = [explicit, os.environ.get("ATTRITION_GAME"), os.path.dirname(os.path.dirname(MOD))]
    home = os.path.expanduser("~")
    for lib in (home + "/.local/share/Steam", home + "/.steam/steam", home + "/.var/app/com.valvesoftware.Steam/.local/share/Steam"):
        libs = [lib]
        vdf = lib + "/steamapps/libraryfolders.vdf"
        if os.path.isfile(vdf):
            libs += [x.split('"')[3] for x in open(vdf, encoding="utf-8", errors="replace") if x.strip().startswith('"path"')]
        cands += [f"{x}/steamapps/common/{g}" for x in libs for g in ("7 Days To Die", "7 Days to Die Dedicated Server")]
    for c in cands:
        if c and os.path.isfile(os.path.join(c, "Data", "Config", "items.xml")):
            return c
    sys.exit('Can\'t find 7 Days To Die. Pass --game "/path/to/7 Days To Die" (or set ATTRITION_GAME).')


def game_looks(game):
    looks = {}
    for it in ET.parse(os.path.join(game, "Data", "Config", "items.xml")).getroot().iter("item"):
        for c in it.findall("property"):
            if c.get("class") == "SDCS":
                p = {x.get("name"): x.get("value") for x in c.findall("property")}
                looks[it.get("name")] = {"Prefab": p.get("Prefab", ""), "TransformName": p.get("TransformName", ""), "Excludes": p.get("Excludes", ""),
                                         "HairMaskType": p.get("HairMaskType"), "FacialHairMaskType": p.get("FacialHairMaskType")}
    return looks


def inside(name):
    """What a hand-written XML file has in its <configs>."""
    text = open(os.path.join(HERE, name), encoding="utf-8").read()
    return text[text.index("<configs>") + len("<configs>"):text.rindex("</configs>")].strip("\n").rstrip() + "\n"


def prop(name, value, tabs=3):
    return "\t" * tabs + f'<property name="{name}" value={quoteattr(str(value))}/>'


def kit(key, slot, frm, glow):
    """Cloth that follows the body has a model for each sex. The textures are its own, or those of the boss of that name."""
    sex = "_{sex}" if os.path.exists(os.path.join(HERE, "models", frm + "_Female.obj.gz")) else ""
    own = os.path.exists(os.path.join(ASSETS, "kits", frm + "_col.jpg"))
    model = f"{key}{slot}{sex}.obj.gz"
    for s in ("Male", "Female"):
        if not os.path.exists(os.path.join(ASSETS, "kits", model.replace("{sex}", s))):
            sys.exit(f"Costumes/kits/{model} isn't there: run bake_kits.py first")
    return [prop("CostumeKit", f"{AT}/kits/{model}"), prop("CostumeKitSkin", f"{AT}/kits/{frm}" if own else frm), prop("CostumeKitGlow", glow)]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--game")
    looks = game_looks(find_game(ap.parse_args().game))
    spec = json.load(open(os.path.join(HERE, "costumes.json"), encoding="utf-8"))
    prefix, base = spec["prefix"], spec["idBase"]
    items, loc, seen, errors = [], [], set(), []

    for c in spec["costumes"]:
        key, group = c["key"], prefix + c["key"]
        if c["index"] in seen:
            errors.append(f"{key}: index {c['index']} is used twice")
        seen.add(c["index"])
        box_icon = None
        items.append(f"\n\t\t<!-- {c['name']} -->")
        for field, slot, n in SLOTS:
            piece = c.get(field)
            if piece is None:
                continue
            if isinstance(piece, str):
                piece = {"item": piece}
            if "base" in piece:
                part = piece["base"]
                icon = piece.get("icon", "clothingOutfitT1")
                look = {"Prefab": "@:Entities/Player/{sex}/Common/Meshes/player{sex}.fbx", "TransformName": part, "Excludes": part}
            else:
                icon = piece.get("icon", piece["item"])
                look = looks.get(piece["item"])
                if look is None:
                    errors.append(f"{key}: {field} '{piece['item']}' isn't a game item with a look")
                    continue
                if any(x in look["Prefab"].lower() for x in ("dlc/", "twitchdrops/")):
                    errors.append(f"{key}: {field} '{piece['item']}' is DLC; players without it couldn't see it")
            if slot == "Chest" or box_icon is None:
                box_icon = icon
            recolor = piece.get("recolor", c.get("recolor"))
            items += [f'\t\t<item name="{group}{slot}">',
                      prop("Extends", prefix + "Master"),
                      prop("CustomIcon", icon),
                      prop("EquipSlot", slot),
                      prop("ArmorGroup", group),
                      prop("Tags", TAGS[slot]),
                      prop("CostumeID", base + c["index"] * 4 + n)]
            if recolor:
                items.append(prop("CostumeRecolor", recolor))
            if piece.get("textures"):
                items.append(prop("CostumeTextures", ";".join(f"{k}={AT}/{v}" for k, v in piece["textures"].items())))
            if piece.get("kit"):
                items += kit(key, slot, piece["kit"]["from"], c.get("glow", "0,0,0"))
            if "base" in piece:
                items.append(prop("CostumeBaseBody", piece["base"]))
            items += [prop("DescriptionKey", group + "Desc"), '\t\t\t<property class="SDCS">',
                      *(prop(k, v, 4) for k, v in look.items() if v or k in ("Prefab", "TransformName", "Excludes")), "\t\t\t</property>", "\t\t</item>"]
            loc.append((group + slot, f"{c['name']} {piece.get('label') or c.get('labels', {}).get(field) or WORD[slot]}"))

        desc = c["desc"] + (f"\n\nHow to get it: {c['earn']}" if c.get("earn") else "")
        items += [f'\t\t<item name="{group}Box">', prop("Extends", prefix + "BoxMaster"), prop("CustomIcon", box_icon),
                  *([prop("CustomIconTint", c["tint"])] if c.get("tint") else []),
                  prop("DescriptionKey", group + "BoxDesc"),
                  '\t\t\t<property class="Action0">', prop("Class", "Eat", 4), prop("Delay", "1.0", 4),
                  prop("Sound_start", "outfit_cloth_grab", 4), prop("Sound_in_head", "true", 4), "\t\t\t</property>",
                  '\t\t\t<effect_group tiered="false">',
                  f'\t\t\t\t<triggered_effect trigger="onSelfPrimaryActionEnd" action="UnlockAttritionCostume, Attrition" costume="{group}"/>',
                  "\t\t\t</effect_group>", "\t\t</item>"]
        loc += [(group, c["name"]), (group + "Desc", desc), (group + "Box", f"Costume Box: {c['name']}"),
                (group + "BoxDesc", desc + "\n\nUse it to unlock this costume in your wardrobe (Cosmetics screen) for good.")]

    if errors:
        sys.exit("costumes.json problems:\n  " + "\n  ".join(errors))

    with open(os.path.join(MOD, "Config", "costumes.xml"), "w", encoding="utf-8", newline="\n") as f:
        f.write('<?xml version="1.0" encoding="UTF-8"?>\n'
                "<!-- Attrition: costumes and the katana. items.xml includes this file.\n"
                "     GENERATED by scripts/costumes/gen_costumes.py from costumes.json, items_first.xml and items_extra.xml there:\n"
                "     change those, not this. -->\n<configs>\n")
        f.write(inside("items_first.xml") + '\t<append xpath="/items">' + "\n".join(items) + "\n\t</append>\n" + inside("items_extra.xml") + "</configs>\n")

    # Its own lines are replaced; "costumes..." and the katana's are written by hand and stay.
    path = os.path.join(MOD, "Config", "Localization.csv")
    keep = []
    for line in open(path, encoding="utf-8").read().splitlines():
        if not (line.startswith(prefix) and not line.startswith((prefix + "Master,", prefix + "BoxMaster,"))):
            keep.append(line)
    out = io.StringIO()
    w = csv.writer(out, lineterminator="\n")
    for k, text in loc:
        w.writerow([k, "items", "Item", "", "", text.replace("\n", "\\n")])  # the game's line break is a literal \n
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(keep) + "\n" + out.getvalue())
    print(f"{len(spec['costumes'])} costumes -> Config/costumes.xml, Config/Localization.csv")


if __name__ == "__main__":
    main()
