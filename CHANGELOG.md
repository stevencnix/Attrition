# Changelog

## 0.3.0
- **Trader quests no longer create zombies.** A quest-reset building is repopulated from the unspawned population nearby (at least one per room, so "clear" quests still mean something). Quests prefer buildings you haven't cleared.
- **POI spawner blocks** (dog packs, farms, soldier camps, caves) no longer start new waves.
- **Population map:** as you scout, districts get map markers (red skull = dense, orange = moderate, green house = reclaimed), with a hint when you enter a dense or reclaimed district. Single player and hosts.
- **Buildings spill:** sustained gunfire or explosions next to a building wake one of its unopened rooms, and its occupants come out toward the noise.
- **The slow siege:** each day, a few zombies drift from the region toward your bedroll, more each week, until the region runs dry.
- **Balance tools:** `atbalance` (session pacing) and `atdebug` (give XP, inspect or set an area, learn a blueprint).
- Smoke-tested on a V 3.4.0 dedicated server: loads cleanly, all XML patches apply, commands register.

## 0.2.0
- Attributes level from activity (guns → Perception, mining → Strength, crafting → Intellect…); perk attribute gates removed; health from Fortitude, stamina from Agility.
- Finite blood moons and screamers (drawn from nearby population); noise migrates zombies between areas.
- `atcensus`, cleared-building markers, reclaimed districts with a permanent loot bonus.
- Blueprint copies; magazines that would teach nothing aren't consumed; skill window shows known blueprints.
- Difficulty presets (Scavenger, Survivor, Last Stand); localization file; startup config checks.

## 0.1.0
- Fixed, location-based zombie population that never respawns; military zombies at military sites.
- Finite loot with location-based loot stage; ×2 kill XP.
- Learn-by-doing skills; magazines as blueprints.
