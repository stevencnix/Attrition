# Changelog

## Unreleased
- **Packed towns.** Towns and cities are packed: you have to thin a town out before you can walk in, and sometimes run. Per 80 × 80 m area: downtown 90 (was 40), commercial and industrial 45 (was 15), residential 30 (was 8), country towns 30 plus 8 rural (was 10 plus 2), farms and country homes 8 (was 2), wilderness up to 2 stragglers (was 1). Street groups are up to 8 strong (was 6), and the alive cap is 240 (was 180) so a downtown can hold them; lower `MaxAliveZombies` in settings.xml if your frame rate suffers. The houses around a country town (`countryresidential`) now count as part of the town. Before, they got only the 2 rural stragglers and were never filled as streets; now they get the country town's 30 and are filled when you arrive. Farms are filled ahead of time like streets now, so they aren't empty when you walk up. Military (10) is unchanged. **Existing worlds:** areas you have already visited are topped up once, in proportion to what's left in them, so an untouched town gets the full raise, a half-cleared one gets half, and a cleared one stays clear. Reclaimed areas stay clear. The population map's red skull now means 60 or more left in an area (was 30), orange 20 (was 12), so it still picks out the worst blocks.
- **Fix: snakes, boars and other animals came at you in packs.** The game counts hostile animals (snakes, boars, wolves, coyotes, lions, bears, zombie dogs, vultures) as "enemies", and Attrition's population used that rule, so their spawn lines were run like zombie lines: they spawned in street groups, came to noises with called-in zombies, migrated, and the whole group came for you when one of them did. Only lines whose group is made of zombies (by the game's own first-entry rule) are Attrition's now; animal lines go back to the game's spawner, which spawns them one at a time and lets normal wildlife respawn, as spawning.xml always said. The difficulty density multiplier no longer scales animal lines either. (A rare wolf or zombie dog from the downtown group can still turn up with a street group.)
- **Fix: eating or drinking from merged claim storage looked like it didn't use the item.** The item was used up in its crate, but the window kept showing it when it came from any crate other than the one you opened, and moving that stale stack afterwards put it back. The merged window now redraws from the crates whenever a slot changes.
- **Map markers no longer bury the map in text.** Cleared-building markers, reclaimed markers and the population map's skulls and houses show only their icon; hover one to see its name. Facility markers and your own waypoints keep their labels. `<Census quietLabels="false">` brings the old labels back.
- **Fix: animals hunted you down.** Noise (gunshots, and even footsteps) sent every wolf, coyote, boar, bear, mountain lion and snake in earshot to where you were, because the hearing system treated them like zombies; arriving, they found you and attacked. Now only zombies hear and come to look. Hostile animals near you also despawn normally again instead of being kept loaded like street zombies, so they no longer pile up around you.
- **Fix: searching a crate stopped at 0.0** and stayed there until you cancelled it and opened the crate again. Search-time cuts stack: Attrition's Perception (up to -30%), the Lucky Looter perk (-79% at rank 5) and a Rogue hood (up to -20%) can add up past -100%, which gave the timer a negative length, and the game never finishes a timer like that. A timer now starts at no less than 0.01 s (vanilla's own minimum), so with every cut stacked the crate opens at once. A watchdog still finishes any timer that sits still for over a second and writes `[Attrition] Timer stuck: ...` to the game log.
- **Electric appliances are the last Electrician blueprint.** Electrician magazines now teach everything vanilla has first (through the car battery), then the appliances together with the Appliance Outlet (no longer always known). They can't be learned by reverse engineering (recipe tag `attritionMagazineOnly`), and salvaging a POI kitchen stove no longer gives a working electric stove.
- **Plumbing: a sink plumbed to your dew collectors.** A **Plumbed Sink** built inside a land claim draws the water that the dew collectors in that claim have made. **Drink** is what a tap does (pick up is in the hold-E menu), and **Fill jars** fills every empty jar you carry. It gives clean water first, from collectors that have their Water Filter, then murky water. The sink holds no water of its own, so each collector you add raises both how much it holds and how fast it refills. The empty jar from a drink, and the empties you swap in, go back into the collectors' jar slots, so they keep making water. Collectors someone has open are skipped. Looking at the sink shows how much clean and murky water its collectors hold, or why it's dry: it isn't in a land claim, the claim has no dew collectors, or they haven't made water yet. It works in multiplayer: the server does the taking. The sink is always known (no blueprint) and crafted at a workbench. (Earlier versions pumped river water through pipe blocks, then through a wired Water Pump; the pump, pipes and filter block can no longer be crafted, and any already placed can be picked up. A sink that still holds an installed filter offers **Remove filter**.)
- **Electric appliances.** An Electric Stove, Forge and Chemistry Station: workstations with no fuel slot that run while they touch a powered **Appliance Outlet** (wired like a light). They make no fire, smoke or heat, and they work faster (forge 2x, stove and chemistry station 1.5x). The stove's built-in pot and grill count as quality 6 tools, so it cancels the Master Chef cooking penalty the way a campfire's pot and grill do (before, it paid the full penalty and cooked far slower than a campfire). The outlet draws what its appliances need (stove 30 W, chemistry station 40 W, forge 60 W), and crafting stops when the power does, even with the window open. The outlet and the appliances are one Electrician blueprint, the second-to-last one.
- **Learning gear works again.** Vanilla's "XP gain" only raised player level, which gives nothing in Attrition, so the Nerd helmet did nothing. Now it, the Scavenger helmet, the Treasure Hunter helmet mod and Grandpa's Learnin' Elixir add **practice XP** instead (skills.xml `<Learning>`): Nerd helmet +5/10/15/20/25/35% to every skill by quality (vanilla's XP numbers were +2–20%), Treasure Hunter mod +5–30%, the elixir +20%, Scavenger helmet +10–60% while salvaging. Their vanilla XP gain is removed and the tooltips say *Practice XP*. Every other armor set was checked against Attrition's systems and still works as described.
- **Nerd outfit:** its description now says what it does here (a chance to learn a second blueprint from a magazine, not two skill points). When the bonus fires, the tooltip names both blueprints; before, the second message replaced the first, and said "You already know every ... blueprint" when the bonus had nothing left to teach.
- **Zombies lose interest in noise.** One that comes to look at a sound and finds nothing now wanders around the spot for a while (two to four looks, 10-20 s apart), then drifts off: a street group goes back to roaming, and any other zombie walks back to where it was when it heard it. Sleepers a fight woke go back to their building: they still follow a herd to the noise, but never join a street group, so they don't roam off with it (their room keeps them, for clearing). Before, they stood where the noise had been until you came back. Zombies on their way to a noise still pull in followers, so herds still form.
- **Building noise fades.** The heat that wakes a building's room ("spill") halves every 30 s of quiet. Before, it never went down, so a few shots spread over days added up the same as a fight, and buildings near your base would eventually spill.
- **Merged claim storage is on by default** (it was already on in the shipped settings.xml); the README no longer calls it experimental. **Debug logging ships off.**
- **Fix: contracts could pay twice.** A paid contract wasn't saved until the next in-game day, so quitting and reloading before then let you collect it again.
- **Fix (multiplayer): a client could act for another player.** The craft-from-storage take and the trader-visit / scout's-notes requests trusted the player id the client sent, so a modified client could empty someone else's claim crates. The server now only accepts them for the sender.
- **Fix: `atsettings` could scale the preset twice.** Changing a setting reloads settings.xml; kill XP and district loot bonuses missing from the file were multiplied by the preset again on each reload.
- Smaller fixes: street recounts no longer carry over from a previous world in the same session, the siege no longer does its bookkeeping every frame while you're away from base, and a damaged regrowth entry in `Attrition_world.xml` is skipped instead of failing.
- **Revenant death** (`<DeathMode value="revenant">`, now the default, and `<Revenant>`). You keep your level, perks, attributes, crafting skills, books and blueprints (no XP debt either), but everything you carried (backpack, toolbelt and worn gear) rises as a zombie that hunts you. You wake with nothing on your bedroll. With no bedroll, you wake just outside the nearest trader you've found (been inside its compound, or been sent to by a quest); with no trader found, somewhere in the pine forest. The spawn window shows only **Respawn**: you don't get to choose. While it's far away it walks toward you at 0.6 m/s, even while you're out of range, and it's put in the world within 70 m. Kill it and it all drops as a backpack, marked on your map. Its zombie, health and damage scale with the perk ranks and attribute levels you had: Feral from 20, Radiated from 60, health +5% and damage +2% per rank, up to 6x and 3x. It's saved with the world (`Attrition_world.xml`), so it survives restarts. `atrevenant` lists them, and `atrevenant call` brings yours close for testing.
- **New Game+** (`<NewGamePlus>`). Reclaiming 50% of the county unlocks the next run. Your next character in a new world starts from nothing (no items, levels or recipes) but learns +25% faster per run, up to 3x. The run count is kept per player outside the save, in `Attrition/legacy.xml` in the game's user data folder.

## 0.11.6
- **Packed streets** (`<Streets>`, replaces 0.11.5's `<Hordes>`). Towns now work more like Project Zomboid. Instead of the game spawning zombies a few at a time in the area around you, every downtown, commercial, residential and military area within 110 m is filled ahead of you with its own counted zombies, nearest first, never within 40 m or in your view inside 60 m. They stand about in loose groups of one to six and drift; when one goes for you its group follows, and noise pulls in every group in range. They stay loaded while you are within 110 m (vanilla: 80 m). Nothing is created: kills count for good, walking away puts them back. The single roaming downtown horde is gone.
- **More zombies in towns:** downtown 40 per area (was 16), commercial/industrial 15 (was 7), residential 8 (was 4). Alive cap 180 (was 120). Population map: dense from 30, moderate from 12. New counts apply to areas you have not visited yet; areas of an existing save keep what they have.
- **Pick up your storage crates** (`<CratePickup>`). Crates you placed inside your own land claim get a **Take** option (hold the interact key). Its items move into free space in the claim's other crates (the ones merged storage and craft-from-storage link), then the empty crate goes to your inventory. If they won't all fit, nothing moves and you're told how many stacks are left over. Multiplayer clients can take a crate once it's empty. Crates' saved data is untouched.
- **Pick locked doors** (`<DoorLockpick>`). Locked POI doors, which vanilla only lets you break, get **Pick lock** (hold the interact key). It works like picking a safe: it needs a lockpick, takes 10 s with no perk, each pick breaks with a 50% chance somewhere along the way and your progress so far is kept. The Lock Picking perk and lockpick mods make it faster and save picks, and a successful pick trains Lock Picking. The door is unlocked for everyone. That includes doors a building left open but locked, which can't be closed until they're picked. That includes doors a building left open but locked, which can't be closed until picked. Doors a player placed are offered only inside your own land claim; trader doors never. When a locked door gets no **Pick lock**, the reason is written to the game log once per door.
- **Practice feed** (skills.xml `<XPFeed>`). A quiet line per skill at the left edge of the screen while you train it, e.g. "Machine Gunner  +480", with a thin bar and % toward the next level. Gains to the same skill add up on one line, up to 4 lines, fading 4 s after the last gain; a level up turns the line gold and keeps it twice as long. Shows the skill the action trains, not the attribute share it passes on.
- **Noise no longer makes zombies pop in around you.** A loud fight wakes a building's room only if that room is at least 20 m from every player and not in view within 40 m, and never a street tile's open-air "room". Before, it woke the room nearest the noise, often right where you stood, and its sleepers appeared in place.
- **Blood moon zombies the game sends away go home.** When the night ends, the player dies or a zombie falls far behind, the game kills off blood moon zombies. Those no longer count as kills: each goes back to the area it was drawn from. An area can't count as clear while its drawn zombies are still out.
- **Street zombies act like Project Zomboid's** (`<Roaming>`). **Herds:** an idle zombie that sees another going somewhere within 14 m (or hears it within 6 m) falls in behind it and joins its group, so crowds snowball into herds. **Roaming:** groups wander across town a 15-30 m shuffle every 40-120 s, keeping roughly one direction and turning away from wilderness and reclaimed districts. Before, they stayed in their own 80 m area. A zombie that walks into another area now moves to that area's count, so kills, census and reclaiming follow it. **Losing interest:** a zombie that loses you goes to where it last had you and looks around for up to 60 s. **Remembered spots:** when you walk away, each street zombie's spot and kind are saved in its area's spawn record (up to 40 per area). When you come back it reappears there instead of at a random spot.
- **Gunfire wakes sleepers** (`<Hearing wakeSleepers=…>`). Loud sounds wake sleeping zombies within half their range (a gunshot: 25-75 m), and they come to look. Before, only the game's stealth woke them. **Buildings spill sooner:** a handful of shots near a building wakes one of its unopened rooms (`spillHeat` 4, was 8).
- **Country towns have streets too.** Areas with a country-town POI (the gas station, bar and shops of a small town) get 10 zombies each (plus the 2 rural ones), and Streets fills them, so small towns have crowds that can herd. Before, they got only the 2 rural stragglers and Streets skipped them. Existing saves get the 10 the next time you visit, even in country-town areas you already cleared. Farms and country homes stay sparse.
- **Street zombies are only placed within 110 m of you.** An area counts as near when its centre does, but its far corner can be 170 m away, and the game despawns open-world zombies past 128 m within seconds. Those were spawned and despawned over and over.
- **Loud noise calls the neighbourhood** (`<Hearing callIn=…>`). A gunshot, explosion, alarm or bell now also brings out zombies of the surrounding areas that aren't on screen (in the buildings by day, or not loaded yet), in any district, farms and wilderness included. They come out of sight and run for the noise: about 1 per 20 noise (a pipe rifle 3, an explosion 6), at most 12 every 30 s, each from its own area's count. Before, noise only moved zombies already loaded, and outside towns there were almost none.
- **Car alarms and church bells make noise instead of zombies.** Vanilla spawned a fat cop and 4 zombies 10-20 m from you (bells: 4 sleepers). Now they're a loud noise (100 / 90, heard up to 150 m) that draws what's really there. The alarm always sounds (was 80%).
- **Sneak attacks work on a group.** Zombies falling in behind one that's after you no longer count as alerted (no sneak bonus is lost), and a street group follows the zombie that went for you rather than walking to your exact position. Loud starts at noise 40 (was 30): doors, crates, cars and your own pain grunts no longer alert everything within 45 m or wake sleepers.
- **Fix: NullReferenceException spam on death.** An arrow, bolt or thrown weapon still in flight when you died (or put the weapon away) threw `ItemAction.GetDismemberChance` errors every tick and never landed its hit. A vanilla bug, guarded in `Source/VanillaFixes.cs`.
- **Fix: cities thinning out to a trickle.** Each area remembers how many of its zombies are out right now, saved with the world, and only lets that many more onto the streets. The game lowers that number only when a zombie leaves while its home area is loaded, and only resets it when the area respawns, which in Attrition's finite world never happens. So every zombie that roamed off, despawned while its home was unloaded, or was lost on a quit kept a place on the street taken for good, and districts slowly filled up with zombies that weren't there. Areas near you are now recounted every 10 s against the zombies really in the world, and places still wrongly taken after 20 s are freed (`Streets: area … freed N` in the log with `debug` on). Existing saves are repaired as you walk through them.
- **Sneak attacks, take two.** The game turns a zombie alert for 10-17 s every time it finishes looking at a spot, and an alert zombie can't be sneak attacked. Attrition sends zombies to spots all the time (roaming, following a herd, faint sounds), so a whole street was always just done looking and on edge. A calm look now ends calm; looking at a gunshot or for a player it lost still ends alert, as in vanilla.
- **Fix: Living off the Land never trained.** Planting was meant to train it, but the game's planting XP is the crop's material XP, which is 0 for every crop, so it gave nothing. Planting a seed and picking a crop (planted or wild) are now activities with their own amounts (skills.xml `<Activity name="plant">` and `"harvestCrop"`): 40 and 60 Living off the Land, plus 25 and 15 Seeds. Rank 1 takes about 3 plots planted and picked, rank 3 about 46. Crafting seeds still trains it too.
- **Rotting flesh can be made.** Leave raw meat to rot: 1 raw meat makes 1 rotting flesh in the backpack (30 s). Farm plots, chicken feed, Fort Bites, Sham and Hobo Stew need it, and its only sources (zombie corpses, gore, loot) run out in a finite world. Wildlife still respawns, so hunting keeps it coming.
- **Skill costs fit the skill and curve upward** (skills.xml `<PerkCost first power>`, `<AttributeCost first power>`, `<CraftingCost first power>`, `<Pace>`). Every level now costs `first x level^power`, so first steps come quickly and later ones take much longer. Each skill also has a pace, set from how fast its XP comes in while you're doing that thing. Before, every perk had the same costs, so a weapon perk (about 2,400 XP a kill) hit rank 1 in 3 kills while Parkour (25 a jump) needed about 320 jumps. Now rank 1 of a weapon perk is about 5 kills and rank 5 about 315 in all; Parkour rank 1 is about 12 jumps. Attributes: 4,000 for level 2 up to 168,000 for level 10 (was 5,000 to 120,000). Crafting skills: 60 XP for level 2 rising to 14,900 for level 100 (was 440 to 4,360 in a straight line). Old fixed lists (`value="…"`, `base`/`perLevel`) still work if you prefer them.

## 0.11.5
- **Crowded districts hold a horde** (`<Hordes>`). Where the zombies left within 120 m add up to 80 or more (with the defaults, downtown), the district keeps one horde on its streets: a fifth of its population, 8 to 30 (about 29 in a full downtown), smaller by day. It is gathered from the district's own counted zombies, nothing is created: kills lower the count for good, and walking away puts it back until you return. The pack roams its area together and turns on you together.
- **Zombies hear** (`<Hearing>`). Every noisy sound carries its noise value x 1.5 metres, up to 150 m: footsteps 5-22 m (about half crouched), tools 15-45 m, guns 50-150 m. Awake zombies in range come to look, running for loud sounds; the farther away, the rougher their guess. A horde in range comes as one. Sneaking through a city works; a shotgun downtown calls the block.

## 0.11.4
- **Jars are never destroyed.** Drinking or eating from a jar always gives the empty jar back, and crafting returns every jar its ingredients used (boiled water into stew, glue or antibiotics gives the jar back; into tea it stays in the tea). Works at workstations while you're away too.
- **Gun containers hold guns.** Gun safes, gun racks, gun store crates, ammo displays, ammo piles and munitions boxes no longer roll melee weapons, melee mods, robotics or the primitive bow. Weapon bags, military lockers and police cars are unchanged. Regenerate with `scripts/gen_gun_loot.py` after a game update.
- **Scout's notes** no longer show the Duke's note prompt or give its XP and quest flag.
- **Grow lights** (`<GrowLights>`): crops plant and grow by lamp or torch light, not only sunlight, so bunkers and basements can be farmed. The Blue Sky Project bunker (`rooms="bombshelter_10"`) counts as fully lit.

## 0.11.3
- **Storage is fast again.** In the merged claim storage view, each change redrew the whole window (up to 900 slots) several times and re-sent the crate; now the window redraws at most once per frame. Quick-stacking into a large claim no longer crawls.
- Crafting from storage counts the claim crates once per frame instead of rescanning every crate for every ingredient of every recipe.
- Every storage window (crates, loot bags) skips the per-frame work of the unused slots past its own size.
- The storage log is written to disk once per frame instead of opening the file for every line.
- Regrowth no longer stalls when the first 40 due spots are all unloaded or in sight: those wait an in-game hour and the rest get their turn.
- The skill window looks up blueprints only for the values it changes.

## 0.11.2
- `atsettings` now changes only the value you set and keeps settings.xml's comments and layout (0.11.0 and 0.11.1 rewrote the file's formatting, though values were unaffected). Restored the shipped file's layout.

## 0.11.1
- **Death modes** (`<DeathMode>`): `practice` (default, lose 20% banked practice), `newPerson` (semi-hardcore: level, skills, attributes, books and blueprints start over; you keep everything you carry) and `oneLife` (hardcore: the same, and your carried items are lost). Both new-person modes also reset your player level and clear the XP debt. The old `<OneLife value="true">` still works and maps to `oneLife`.

## 0.11.0
- **Reclaim contracts:** trader visits pay finished contracts or offer the nearest unreclaimed district (map marker, 300–1,500 dukes plus XP by district). Saved with the world; works in multiplayer.
- **Scout's notes** (book piles, bookcases): reading marks unreclaimed districts within 2 km with a population estimate.
- **Weather moves the dead:** heavy rain or snow keeps half of a town's outdoor zombies indoors.
- **Barricades slow the siege:** built blocks around your bedroll cut the daily drift, up to 75%.
- **One-life mode** (off by default): death wipes everything learned.
- **End-of-run record** window when the county is reclaimed.
- **Craft from storage for multiplayer clients:** the server takes the items from the crates. Merged storage stays single player and host.
- **`atsettings`**: list and change settings in game.

## 0.10.1
- **Regrowth respects your builds:** before anything regrows, the space it would grow into is checked (trees 2 blocks around and 10 up, rocks 1 around and 3 up, plants the spot and 1 up). Anything built there cancels the regrowth for good, so a tree can no longer grow up through a floor or wall built over its old spot.

## 0.10.0
- **Natural resources regrow:** trees, stumps, cacti, boulders, rocks and wild plants grow back after 5 / 10 / 3 days if the spot is still free (or only the stump is left), outside POIs and land claims, and out of sight of players. Saved with the world.
- **No essential material is loot-only:** stumps yield beeswax (25%) and honey (15%) when harvested; beeswax from 2 honey at a campfire; sham sandwich from canned sham + corn bread (antibiotics need it); scrapping quality-6 gear has a 10% chance to recover a Legendary Part.

## 0.9.1
- **Traders always sell antibiotics** (2–4 at every restock).

## 0.9.0
- **Loot fixed by place.** Containers and loot bags roll by district (wilderness 5–35 … military 130–190 loot stage), with the POI's difficulty choosing the point in the range, plus biome, reclaimed and container bonuses; your level doesn't matter (optional `levelWeight`). Quest rewards, traders and loot bundles stay level-based. The old level + district-bonus model remains as `LootByPlace enabled="false"`.
- **Infection clears on death again** (0.8.3's carry-over is removed). Herbal antibiotics stay known from the start.

## 0.8.3
- **Infection survives death.** Dying was the cheapest cure (vanilla clears infection on death, or restarts it from scratch in "Injured" mode). You now respawn with the infection you died with, minus a 20% grace margin. Dying from the infection itself still clears it.
- **Herbal antibiotics are known from the start** (campfire + cooking pot), so a cure is always within reach.

## 0.8.2
- **Removed "patience pays"** (the +0.5 loot stage per day). It made waiting 40 days the best play. Loot quality now comes from where you loot (district bonus) and what you've reclaimed (permanent bonus there), plus your level as in vanilla. `perDay` stays available in settings.xml but defaults to 0.

## 0.8.1
- **Slower learning.** The first playtest reached attribute level 3 in four attributes in ten minutes. Attributes now take 40% of activity XP (was 100%). Perk ranks cost about twice as much. Crafting XP is ×12 with stronger diminishing returns (was ×25). Movement, damage, lockpicking and consumption pay about half. Mastery perks take 10% (was 20%). Books arrive every 40k XP (was 25k). Crafting no longer feeds Intellect twice.
- **Crafting skills that only unlocked recipes now do something:** Food, Medical, Seeds, Traps, Workstations and Vehicles levels make those recipes up to 50% faster, and Food, Medical and Seeds add an extra serving, dose or seed from half (Medical: three-quarters) of the max level.
- **Skill XP by source** in `atbalance` and the playtest log (`skill_xp_by_source` column), to see what drives leveling.

## 0.8.0
- **Bigger stacks:** stackable items without quality stack ×4 by default (`<StackMultiplier>` in settings.xml), using the game's own Stack Size Multiplier (max 30000 per stack). A Stack Size Multiplier chosen in the sandbox options takes precedence.

## 0.7.1
- **Merged claim storage: fixed crates being left out.** The view was capped at 540 slots and filled in position order, so in a claim with 19 crates the crates holding items could be left out. The cap is now 900 slots, and crates holding items come first (most stacks first), so a cap only ever drops empty crates. A crate left out while holding items is logged as a warning.
- Storage log: closing is labelled correctly, and repeated save/send lines are collapsed.

## 0.7.0
- **Merged claim storage (experimental, off by default):** every crate in your land claim opens as one scrolling storage sized by their total slots (up to 540); items stay physically in their own crates. Saves always write each crate's own contents; the window closes if a crate in the view is broken.
- **Detailed storage log** (`Attrition_storage.log` and the game log): crates in each merged view, every slot written back, saves while open, spare-slot handling, every ingredient craft-from-storage takes, and an item audit on every close that flags anything that appeared or vanished.

## 0.6.0
- **Craft from storage:** inside your own land claim, player-placed storage boxes in the claim count toward crafting (recipe list, ingredient counts, max craft, craft), taken after your own inventory. Locked boxes you can't open are skipped. Single player and hosts.
- Removed a self-referencing Harmony ordering rule (harmless warning in the log).

## 0.5.1
- **Fixed: skill points could still be spent.** In learn-by-doing mode, perks and attributes can no longer be bought: the buy buttons are hidden and blocked, and any skill points a player gets (the intro quest's reward, refunds, events, older saves) are cleared. The intro quest now gives 5000 XP instead of 5 skill points, and the Forgetting Elixir can't be drunk (it would wipe practiced perks). `SkillPointsFromLevels` in skills.xml restores vanilla buying.

## 0.5.0
- **Skills window integration:** practice bars and percentages on every perk, attribute and crafting skill row; practice XP in the info panel; county progress in the header.
- **Reverse engineering:** scrapping an item can teach its recipe (chance by quality and Intellect).
- **Crafting the uncraftable:** new recipes for beakers, acid, headlights, sewing kits (known), small engines, solar cells, insulated liners, night vision, clothing (by reverse engineering), painkillers and vitamins (learned by using them).
- **Day and night:** by day most town zombies keep to the buildings; the streets fill at night.
- **Death costs practice** (20% of banked progress, optional). **Learning together:** +25% skill XP per nearby party member.
- **Food pressure and repairs:** +50% crop yields, +25% salvage, repair kits craft in twos.
- **Ambience** follows the population: distant zombie sounds from dense districts.
- **Compatibility** section and a startup warning for known overhauls.

## 0.4.1
- Bandits, survivor NPCs and bandit scavenging are left out for now (they need an NPC pack in 3.4). Raid statistics are removed from `atgoal` and the playtest log.

## 0.4.0
- **Reclaim the county:** every district on the map is tracked (`atgoal`), with milestones and a final goal. Saved as `Attrition_world.xml`.
- **Reclaimed ground is safe** (no siege, noise or arrival zombies), and **trader goodwill** improves prices near reclaimed districts.
- **The last ones standing are the worst:** depleted areas spawn feral and radiated variants more often.
- **Optional arrivals** from beyond the map for very long games (off by default).
- **Bandits scavenge** unopened containers over time. **Bandit raids and survivor settlements** use an NPC pack (e.g. 0-SCore + NPCCore), detected automatically. 3.4 has no usable human NPC bodies of its own.
- **Multiplayer sync:** the population map, entry hints and goodwill now work for every player.
- **Playtest log:** one CSV row per in-game day for balance tuning.
- Zombies drop their themed loot bags more often.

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
