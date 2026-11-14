# Attrition

*Every zombie counted, every crate final.*

A 7 Days to Die (V1.x/V2.x) mod that gives the map a **fixed zombie population based on location** that **never respawns**.

| Place | Open-world zombies per 80×80 m area | Sleepers inside buildings |
|---|---|---|
| Downtown (city) | 16, downtown mix with ferals | ×2.0 |
| Commercial / industrial | 7 | ×1.5 |
| Residential | 4 | ×1.0 |
| Rural / country town / farms | 2, ~1 in 3 slots empty | ×0.6 |
| Military (army camps, base, bunkers, checkpoints, Red Mesa) | 10 soldiers/hazmat | ×1.5, generic groups → soldiers |
| Wilderness | 1 straggler in ~35% of areas | ×0.5 |

Wasteland cities use the wasteland downtown mix, and each biome has its own stragglers (burnt, rancher, Chuck, mutated…).

## How "no respawn" works

* **Open world:** the engine keeps a count per 80 m area, saved with the world. Killing a zombie lowers it for good. A zombie that only despawns because you walked away comes back when you return, so survivors stay where they were. The respawn delay is set to 50,000 days, so an area never refills.
* **Buildings:** once a sleeper volume is cleared it never refills, whatever the *Loot Respawn* setting is. Volumes already cleared in an existing save are switched over too.
* **Wandering hordes** are off. Blood moons, screamers and trader-quest resets of their target POI are left as vanilla.
* Normal wildlife still respawns. Zombie animals and vultures do not.

## Loot balance

Zombies are finite, so loot is too, and the reward sits where the danger is:

* **Loot never respawns.** World containers stay empty once looted, whatever *Loot Respawn Days* is set to. Player storage is untouched. Trader quests still reset their target POI with fresh loot, and traders, quest rewards and crafting stay renewable.
* **Location-based loot stage.** Containers roll their loot when first opened. Opening one in a downtown or military POI adds a large loot-stage bonus (level × 0.5 + 20/25), and commercial/industrial adds a smaller one. High-tier loot exists early, but only in the places that are hard to survive.
* **Patience pays.** +0.5 loot stage per in-game day (cap 40), so a city you leave alone gets richer.
* **×2 XP per zombie kill** offsets the smaller population. Playtest it and tune it, since how close this lands to vanilla pace depends on how much you fight.

Everything is tunable in `settings.xml`.

## Learn by doing

Perks, attributes, crafting skills and books are all earned by doing related things. Level-ups give no skill points.

### Magazines are blueprints

* Reading a crafting magazine teaches the **next blueprint** of that skill, in vanilla order (stone/pipe → iron → steel → …). It no longer raises the skill level. The tooltip names what you learned.
* **Crafting skill level comes from crafting and fighting.** Crafting an item trains its skill (less for each repeat of the same recipe), and fighting or working with it trains it too: pistol kills train Handguns, mining trains Harvesting Tools. The level still sets crafting **quality** as in vanilla, so a new blueprint crafts at low quality until you practise.
* Tier-1 blueprints (stone tools, pipe weapons, primitive armor) are known from the start.
* Blueprint groups follow vanilla's unlocks: 138 blueprints across 24 skills. Armor is split into its four tiers, so one magazine doesn't teach every armor set.
* Traders sell every skill magazine, so blueprints stay obtainable even though world loot doesn't respawn. A magazine shows as *known* only once you know all of that skill's blueprints.
* **Existing saves:** the first time a player loads in, every recipe the old level system had already unlocked becomes a known blueprint.

### Perks, attributes, books

* **Weapons and tools teach themselves.** Every item's own tags route XP: pistol kills train *Gunslinger*, mining trains *Miner 69'er* and *Mother Lode*. A new item works automatically if it is tagged like vanilla.
* **Everything else** is in `skills.xml` rules: selling → Better Barter, looting → Lucky Looter, cooking → Master Chef, sneaking kills → Hidden Strike, sprinting → Cardio, jumping → Parkour, getting hit → Pain Tolerance and your worn armor's perk, lockpicking, healing, driving, carrying a full pack, planting and more. Every vanilla perk and crafting skill has at least one route.
* **Attributes** grow from all XP of their perks. Perk ranks still need vanilla attribute levels, so a specialist banks XP until the attribute catches up. Mastery perks take a share of attribute XP.
* **Books:** every 25k XP in a series' perks grants the next unread volume. Reading all volumes still gives the Complete bonus. Found books still work.
* Rough pace with a pistol (about 1000 skill XP per zombie kill, ignoring attribute gates): Gunslinger 1/3/5 after about 4/46/216 kills, a Pistol Pete volume every 25 kills, Handgun crafting 100 after about 480 kills alone (fewer if you also craft). Tune `PerkCost`, `CraftingCost`, `CraftingSkillXP`, `Scale` and `every`.
* Console: `atskills` (or `atskills all`) lists banked XP, perks waiting on an attribute, and known and next blueprints per skill.

## Files

* `Config/spawning.xml`: open-world counts per district. Edit `maxcount` to tune.
* `Config/entitygroups.xml`: military, rural and straggler mixes. Raise `none` to make a place emptier.
* `skills.xml`: learn-by-doing costs, blueprint and crafting-XP settings, rules, activities, masteries and book series.
* `settings.xml`: sleeper multipliers, loot settings (respawn, loot-stage bonuses, kill XP), the military POI list, the alive cap (`MaxAliveZombies`, default 120 vs vanilla 64), and toggles. Restart the game after editing.
* `Attrition.dll` + `Source/`: Harmony patches. It adds the `military` area tag, sleeper scaling and the soldier swap, no sleeper respawn, no wandering hordes, no loot respawn, the loot-stage bonus and kill XP.

## Install

Copy (or symlink) this folder into `7 Days To Die/Mods/` and launch **with EAC off**, because the mod includes a DLL. On a dedicated server, install it on the server **and on every client**. Skill progression runs on each player's own game, as vanilla progression does.

Start a **new game** for the intended experience. Existing saves work, but areas you already visited keep vanilla state until their old timers run out.

## Build

```
dotnet build Source -c Release            # writes Attrition.dll to the mod root
dotnet build Source -c Release -p:GamePath="/path/to/7 Days To Die"
```

## Notes

* Sandbox "Enemy Spawn/Respawn count" overrides still apply on top of these counts. Leave them at default.
* Higher `MaxAliveZombies` and denser cities cost FPS/CPU. If a city feels thin, the alive cap is usually the limit.
* Turn on `<Debug value="true"/>` to log zone and multiplier decisions to the game log.
