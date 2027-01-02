<p align="center">
  <img src="assets/banner.svg" alt="Attrition: every zombie counted, every crate final" width="100%">
</p>

<p align="center">
  <img alt="7 Days to Die V3.4 tested" src="https://img.shields.io/badge/7%20Days%20to%20Die-V3.4-tested-8b1e14?style=for-the-badge">
  <img alt="Version 0.13.2" src="https://img.shields.io/badge/version-0.13.2-3a2a2c?style=for-the-badge">
  <img alt="Status: alpha" src="https://img.shields.io/badge/status-alpha-c0392b?style=for-the-badge">
  <img alt="Requires EAC off" src="https://img.shields.io/badge/EAC-off-555?style=for-the-badge">
  <img alt="Harmony mod" src="https://img.shields.io/badge/Harmony-C%23%20%2B%20XML-2b4a6b?style=for-the-badge">
</p>

<p align="center"><b>The world isn't refilled. It's used up.</b><br>
A fixed population that never respawns. Loot that is gone once taken. Skills you earn by doing.<br>
Cities are death traps full of treasure; the countryside is quiet and poor.</p>

---

## At a glance

<table>
<tr>
<td align="center" width="33%"><img src="assets/icons/population.svg" width="72"><br><b>No respawns</b><br><sub>Every area has a fixed population. Kill a zombie and it stays dead.</sub></td>
<td align="center" width="33%"><img src="assets/icons/city.svg" width="72"><br><b>Population by place</b><br><sub>Streets full of the dead when you arrive, soldiers on bases, stragglers in the woods.</sub></td>
<td align="center" width="33%"><img src="assets/icons/bloodmoon.svg" width="72"><br><b>Finite hordes</b><br><sub>Zombies hear you. Blood moons, screamers and noise draw from who's left nearby.</sub></td>
</tr>
<tr>
<td align="center"><img src="assets/icons/crate.svg" width="72"><br><b>Every crate final</b><br><sub>Loot never respawns. The best loot is where the danger is.</sub></td>
<td align="center"><img src="assets/icons/practice.svg" width="72"><br><b>Learn by doing</b><br><sub>No skill points. Perks, attributes and books grow from practice, shown as you go.</sub></td>
<td align="center"><img src="assets/icons/blueprint.svg" width="72"><br><b>Magazines are blueprints</b><br><sub>Read to learn a recipe. Craft and fight to master it.</sub></td>
</tr>
<tr>
<td align="center"><img src="assets/icons/vitals.svg" width="72"><br><b>Earned vitals</b><br><sub>Health from Fortitude, stamina from Agility, not from player level.</sub></td>
<td align="center"><img src="assets/icons/census.svg" width="72"><br><b>Census &amp; reclaiming</b><br><sub>See what's left. Clear a district to reclaim it for good.</sub></td>
<td align="center"><img src="assets/icons/presets.svg" width="72"><br><b>Presets &amp; config</b><br><sub>Scavenger, Survivor or Last Stand, and every number is tunable.</sub></td>
</tr>
</table>

---

## <img src="assets/icons/city.svg" width="32" align="center"> The world

Zombies populate the map once, based on **where** you are, and never come back.

| Place | Outside, per 80 × 80 m area | Inside buildings |
|---|---|---|
| **Downtown** | 90, a hard mix with ferals | ×2.0 |
| **Commercial / industrial** | 45 | ×1.5 |
| **Residential** | 30 | ×1.0 |
| **Country towns** (a small town's main street and the houses around it) | 30, plus 8 rural | ×0.6 |
| **Rural / farms / country homes** | 8 (about 1 in 3 slots empty, so about 5), there when you arrive | ×0.6 |
| **Military** (army camps, base, bunkers, checkpoints, Red Mesa) | 10 soldiers and hazmats | ×1.5, generic zombies swapped for soldiers |
| **Wilderness** | up to 2 stragglers (about 2 in 3 areas have one) | ×0.5 |

* Each area's count is saved with the world. **Kills are permanent.** Zombies that only despawn because you walked away are still there when you return.
* Cleared buildings never restock (trader quests still reset their target).
* Each biome has its own stragglers and its own city mix, and wasteland cities are the worst.
* **Towns are full when you arrive.** Every town, farm and military area within 110 m of you is filled with its own zombies ahead of time, in loose groups of one to eight that stand about and drift. They are never placed within 40 m of you or in your view inside 60 m, and they stay loaded while you're within 110 m. When one of a group comes for you, the rest follow. In vanilla, the game instead spawns a few at a time in the area right around you.
* The alive cap is raised from 64 to 240 so cities can actually fill up.

## <img src="assets/icons/bloodmoon.svg" width="32" align="center"> Finite hordes

Nothing in Attrition creates zombies out of thin air.

* **Blood moons** are drawn from the remaining population within 250 m. Build next to a city and you face an enormous horde. Clear your region and the nights go quiet. The zombies the game sends away (at dawn, when you die, or when one falls far behind) go back to the area they came from instead of counting as kills.
* **Screamers** call zombies that already live nearby, never fresh spawns.
* **Noise draws them in.** Zombies hear you, and loud fights pull in zombies from the streets and buildings around you (see [Noise](#noise) below).
* **Wandering hordes are off.** Blood moons themselves are unchanged otherwise (it's still a game option).
* **Trader quests don't create zombies either.** A quest building is repopulated from the population nearby (at least one per room, so "clear" quests still mean something). Quests prefer buildings you haven't cleared.
* **POI spawners** (dog packs, farms, soldier camps, caves) never start a second wave.

### Noise

Every sound you make carries, and the zombies that hear it come to look. Nothing new is created: noise only moves the zombies that are already there.

| Sound | Carries | Response |
|---|---|---|
| Footsteps | 5–22 m (about half when crouched) | walk over to look |
| Axe or pick swing | about 16 m | walk over to look |
| Opening crates, doors, tools | 15–45 m | walk over; the loudest (45 m) bring them running |
| A tree falling | about 45 m | come running |
| Chainsaw | about 90 m | come running |
| Guns | 50–150 m (pipe SMG about 90 m) | come running |
| Explosions | 150 m | come running |
| Firecrackers / alarm clock | about 105 m / 75 m | come running |

* **Range** is the sound's noise value × 1.5 m, up to 150 m. Walls don't block it, and crouching muffles most sounds.
* **Who hears:** awake zombies with nothing to chase. The farther away they heard it, the rougher their guess of where it came from. A footstep won't pull one away from a gunshot it's already following.
* **Quiet kills stay quiet.** While you're crouched and nothing is after you, a bow, a blade or a silenced gun draws only the nearest two zombies that hear it, with a rough guess of where you are, and no herd forms behind them. Keep shooting and more come. A zombie you wound without it seeing you searches for you instead of knowing where you are, and if one finds you, you have about four seconds to finish it before the others follow. Tune it with `<Stealth>`.
* **Quiet perks and gear count.** Anything that cuts your noise (From the Shadows, Agility, quiet armor) shortens how far every sound carries.
* **Gunfire wakes sleepers.** Loud sounds (guns, chainsaws, explosions, the loudest doors) wake sleeping zombies within half their range, so a gunshot wakes everything asleep within 25–75 m, and they come to look. Quieter sounds leave sleepers to the game's own stealth.
* **Groups move together.** When one zombie of a street group comes for you, the rest of that group follows.
* **Herds snowball, Project Zomboid style.** An idle zombie that sees another going somewhere (chasing you, heading for a noise, wandering) within 14 m falls in behind it and joins its group. A zombie chasing you pulls in the ones it passes, so a fight downtown turns into a herd.
* **Towns learn.** Each town starts dumb and learns from the zombies you kill there: five stages, the second at about 30 kills and the top at about 400. Higher stages chase faster, by day too. It remembers whether you use guns, melee or stealth, the nearest town picks some of it up, word of you reaches every other town and the open country, and towns left alone slowly forget. Tune it with `<Hive>`; `athive` in the console shows what each town knows.
* **They fight back.** A town that knows guns sends zombies that zigzag or run for cover when you aim at them or hit them. One that knows melee sidesteps your blade and waits to rush you three at a time. From the first stage on, some swing round to your sides. Tune it with `<Tactics>`.
* **They pile up, World War Z style.** Enough zombies at a wall or under a platform they can't reach run in, heap up against it and climb over each other and over the top, on blood moons too. It takes at least 6 for 3 m, 10 for 4 m, 21 for 6 m and 36 for 8 m, the most they can get up. Kill the ones holding it up and the heap sinks; knock them down with a blast and it comes apart. With 12 or more after you they all run, by day too. Tune it with `<Piles>`; `atpile 25` in the console sends 25 at you to try it.
* **They hunt.** A town that knows stealth searches around the bodies you leave, and well-taught zombies follow your trail. Cross water, drive off or keep your lead to lose them. Tune it with `<Hunt>`.
* **They call for help.** Press a learned town hard and the next town sends zombies. You're told how many, from where and how long you have, and they leave that town's own count. Tune it with `<Reinforcements>`.
* **Bosses.** Every town and city has one holding a district, and three more roam with an escort. These come in ten kinds, each in places that suit it (a Warden on a military base, a Matron among houses) and with its own shape and light, so you know which one it is before it reaches you. Their district can't be reclaimed while they live. Kill one and it stays dead until the next blood moon, and its town loses two stages. Each blood moon puts a new boss somewhere else for every dead one, except in towns you've reclaimed completely; they show up once the night is over (`comeBack="false"` keeps them dead). Tune it with `<Bosses>`; `atboss` lists them, and `atboss spawn <kind>` puts one near you to try.

  | Boss | What it does | How to beat it |
  |---|---|---|
  | **Warden** | Armoured in front | Get behind it, or blow the armour off |
  | **Caller** | Keeps away and screams for help | Thin the streets first, or lure them off |
  | **Stalker** | Follows your trail, runs when hurt | Leave it nowhere to run |
  | **Butcher** | Charges in a straight line | Let it hit a wall: it's stunned and soft |
  | **Matron** | Mends zombies and raises the dead | Kill her first, away from bodies |
  | **Furnace** | Burns anyone close | Water, rain, or wait for its fire to sink |
  | **Shade** | Hardly hurt in the dark | Keep a light on it, or come by day |
  | **Brood** | Crawlers burst out as it's hurt | Set it on fire first |
  | **Conductor** | Shocks everyone near | Back off or get behind a wall, then hit it while it's spent. A stun baton overloads it |
  | **Quarryman** | Throws boulders, bullets hardly mark it | Get close with a pickaxe |

  Six more belong to no town. One lives deep in each biome, far from any district, and you hear which way its tracks lead as you come into its land. The sixth is out there only on a blood moon. It doesn't come to your base: it's somewhere 400 m or more away, marked on everyone's map, and you go to it.

  | Boss | Where | What it does | How to beat it |
  |---|---|---|---|
  | **Hollow** | Pine forest | Roots take hold where you stand | Move when the ground stirs. Axes and fire hurt it most |
  | **Ashen** | Burnt forest | Blinds you with ash, and twice falls apart into heaps | Break the heap that glows before it rises |
  | **Buried** | Desert | Comes at you under the sand | Stand on rock or road, or throw it up with an explosion |
  | **Rime** | Snow | Its ice turns your blows, its breath slows you | Burn the ice off, then hit it before it freezes over |
  | **Halflife** | Wasteland | Leaves pools that burn you and heal it | Draw it away from them |
  | **Red Harvest** | Blood moons, from the second on | Feeds on zombies that die near it, and is hard to hurt in a crowd | Draw it off alone. Killing it ends the night |

* **Some come for you, because of what you did.** Overdo one of these and a boss sets out after you, wherever you are. Each counts over the last few game days, for each player:

  | You've been… | Limit | Who comes | What it does |
  |---|---|---|---|
  | **Hunting**: animals killed, not zombie ones | 6 in 2 days | **Minotaur**, the great boar | Lowers its horns and charges in a straight line, and calls the wolves in. Step aside, or put a tree or a wall behind you |
  | **Logging**: trees felled | 60 in 2 days | **Hollow** | As in the pine forest |
  | **Mining**: blocks dug out underground | 400 in 2 days | **Buried** | Comes through the ground: get on rock or a floor |
  | **Burning**: zombies killed by fire | 20 in 2 days | **Ashen** | Rises from the ash you made |
  | **Leaving bodies** around your base | 15 lying there | **Matron** | Comes to raise them. Burn or bury them and the count falls |
  | **Shooting** in one town | 75 seconds of gunfire in 6 hours | **Caller** | Answers, and brings the streets |

  You get a proper warning, never a surprise. At half the limit you're told something has noticed. At 80% you're told plainly what to stop and how close you are ("Ease off the hunting: 5 animals in 2 days. At 6, something comes for you"). Even at the limit it doesn't set out until 3 minutes after that plain warning. Then it starts 400 m away and walks to you, about 4 minutes, and you're told which way it's coming from. At 250 m it's on your map, with how to beat it. Stop at the plain warning and nothing comes: the count falls as the days pass (bodies as you clear them, gunfire within hours). Afterwards that tally starts again from nothing, and nothing more comes for it until the next blood moon. Each player has at most one after them, and at most two are out on the server. One that's sent isn't saved, and gives up after a game day, or if you die. The Minotaur has its own bag (a compound crossbow, and the Minotaur's Horn: you run a little faster). `atboss` shows your tallies; `atboss provoke hunting` (or any of them) puts one at its limit to try. Tune it all in `<Provoked>`.

* **Bosses are a real fight.** They have 9,000 to 22,500 health (city ones 1.6x, roamers 1.3x), hit twice as hard, run by day and tear through walls. No gun melts one: a boss can only be worn down about 0.5% of its health a second, or 1.8% while its weak point is open, so knowing its weakness is the fast way. Shots from beyond 20 m do less and less. At two thirds and one third of its health it roars: hardly anything hurts it for 4 seconds, **Terror** slows you and spoils your aim, the neighbourhood comes running, and it's faster and stronger from then on. Just being near one fills you with **Dread**. Run from it and it heals: get 45 m away, or lose it, for 8 seconds and it's back to full within a minute and a half. Tune it with `<Bosses health toughness damage heal>`.
* **Some bosses fight from a distance.** The Caller spits bile, the Furnace lobs fireballs, the Conductor calls down lightning, the Rime throws lances of ice, the Halflife spits globs that leave a burning pool, the Ashen hurls blinding embers, the Matron throws her own ribs, the Red Harvest a whole fan of them, and the Quarryman still throws boulders. You can see and hear each one winding up, and a wall stops it. The Hollow's roots reach 20 m. The Warden, Stalker, Butcher, Shade, Brood and Buried have to reach you. Standing on a roof doesn't help: they shoot twice as often at what they can't reach. `<Bosses ranged>`
* **Traders are no refuge.** With a boss within 60 m of a trader's walls, or hunting within 120 m, the trader shuts, and a few seconds later everyone inside is put out. It opens again half a minute after the boss is dead or gone. `<Bosses shutTraders>`
* **Bosses stay on your map.** Once anyone comes within 250 m of one, it's marked on everyone's map until it's dead, for players who join later too. A roaming boss's marker follows it while someone is near and then stays where it was last seen. `<Bosses showAll="true"/>` marks every boss from the start.
* **Survivors' notes.** Desks, filing cabinets, mailboxes, police cars and the bags zombies drop sometimes hold a note about a living boss nearby: where it is, how to kill it and what it carries. Read it and the place is marked on everyone's map until that boss is dead. Keep it and you can read it again, or hand it to a friend. Every boss has a note on it about another. Turn them off with `<Bosses notes="false"/>`; `atboss note` drops one to try.
* **Bosses are worth hunting.** Each kind always carries the same top-tier weapon or tool (quality 5, or 6 from a biome boss and the Red Harvest), so you can go after the one you want; the warning as you come near names it. With it come legendary parts and a **trophy**: use it for a small bonus you keep for good, through death too (the Shade's Eye makes you quieter, the Rime's Heart keeps the cold out). Roaming, city, biome and blood moon bosses leave a second bag.
* **They roam.** Street groups wander across town a long shuffle at a time, keeping roughly to one direction and staying in the streets. A street you cleared fills back up from next door, and crowds turn up where you didn't leave them.
* **They lose interest.** A zombie that loses you walks to where it last had you, looks around for up to a minute, then goes back to wandering. One that came to look at a noise and found nothing wanders around the spot for a while, then drifts off: a street group roams on, and anyone else walks back to where it came from. Sleepers a fight woke may follow a herd to the noise, but never join it, so they always head back into their building.
* **They stay where you left them.** Walk away and each street zombie's spot is remembered by its area (saved with the world). Come back and it's there again, so the crowd you led to the gas station is still at the gas station.
* **Herds move between towns.** Every 25 minutes or so, part of a crowded town near you (20–30 zombies) sets off for a town on your far side, and you hear it go: *"A herd is moving, off to the northeast: about 25 of them."* Out of sight it travels as part of each area's count, one 80 m area every 100 s. When it gets within 140 m of you, it comes out as one group walking on toward where it was going, and it stays there. A street you cleared can fill up, and the way home can be cut off for a while. At most two move at once, and they never cross reclaimed ground. Tune it with `<MovingHerds>`.
* **Buildings spill.** Heat from loud noise within 30 m of a building adds up and fades, halving every 30 seconds of quiet: a gunshot is about 0.5–1, a felled tree about 0.6, an explosion about 5. At 4 (a handful of shots in a fight), one of its unopened rooms wakes and its sleepers come out toward the noise. The room chosen is always at least 20 m from every player and out of sight, never an open-air street tile, and each building wakes at most once a minute.
* **Neighbourhoods drain toward the noise.** Noise and smells build heat in each 80 m area, on the same scale as above. Every 25 heat pulls one unspawned zombie in from areas within 160 m, up to three every 30 seconds. Cleared suburbs next to downtown slowly fill back up.
* **Bodies pile up.** Every zombie you kill leaves a body. After about six game hours the bodies start to rot, and the smell draws zombies in from the neighbourhood like noise does (each rotting body adds 0.15 heat every 30 s while you're near), so the street you mowed down yesterday fills back up. Standing within 30 m of 15 or more rotting bodies gives you the **Stench** (stamina comes back 25% slower) and a small chance of dysentery. A **molotov** or any fire burns up to 30 bodies within 5 m, other explosions break the ones they reach, and reclaiming a district buries its dead. The dead also stay where they fell as corpse blocks (not in land claims or trader areas). They rot to bones after about a game day and are gone half a day later, and once they're bones the smell is gone too. At most 20 lie in any 80 m area: past that the oldest go first. Before then you can butcher them, break them with a few blade hits, or burn or blow them up. Tune it with `<Bodies>`.

* **Noisemakers send them somewhere else.** Throw one where you want the crowd to go, or drop it to set it down, then go the other way. **Firecrackers** (2 paper, 2 gunpowder, makes two) pop for 8 seconds, two seconds after they land, and carry about 100 m: zombies come running and herds follow. A **wind-up alarm clock** (a mechanical part, a spring, 4 scrap iron) waits 15 seconds after it comes to rest, then rings for 45 seconds and carries about 75 m. You can pick it up again afterwards. Both are known from the start and made by hand. A dropped stack of more than one does nothing, so they never all go off by mistake. Turn them off with `<Noisemakers enabled="false"/>`.

Sneaking through a city works; a shotgun downtown calls the block. Tune it all with `<Hearing>`, `<Roaming>`, `<LivingWorld spill=…>` and `<FiniteWorld migration=…>` in `settings.xml`.

### A living world

* **The slow siege.** Every day a few zombies drift from the region toward your bedroll: one a day at first, one more each week, up to eight. It stops when the region runs dry, so clearing your surroundings is real defence. **Fortifications** around your bedroll cut it by up to 75%.
* **The last ones standing are the worst.** As an area empties, its remaining zombies more often come back feral, then radiated.
* **Day and night, and weather.** By day most of a town's zombies keep to the buildings; at night they fill the streets. Heavy rain or snow drives them back indoors. It's the same finite population, it just moves.
* **City ambience follows the census.** The more zombies remain nearby, the more often you hear them in the distance, from the direction of the densest district. Reclaimed ground goes quiet.
* **Optional arrivals** *(off by default)*: for very long games, a trickle of zombies arrives from beyond the map, never into reclaimed districts.

## <img src="assets/icons/crate.svg" width="32" align="center"> Every crate final

* **Loot never respawns**, whatever *Loot Respawn Days* is set to. Your own storage is never touched.
* **Loot is fixed by place.** What a container rolls depends on where it is, not your level:

  | Place | Loot |
  |---|---|
  | Wilderness / rural | basic gear, quality 1–3 |
  | Residential | tier 1, quality 3–4 |
  | Commercial / industrial | tier 1–2, quality 4–5 |
  | Downtown | tier 2–3, quality 5–6 |
  | Military | tier 2–3, quality 6 |

  The POI's difficulty skulls set where in the range a building falls, and harder biomes add more (wasteland most). A downtown crate rolls the same on day 2 or day 90; getting there alive is the cost. Quest rewards and traders still scale with your level.
* **Locked doors can be picked.** A door a building was placed with locked (one you'd otherwise have to break) gets **Pick lock** when you hold the interact key, like a safe: it takes a lockpick, picks can break along the way (progress is kept), and Lock Picking makes it faster and cheaper. Doors left open but locked can be picked too, so you can close them. Doors other players placed can be picked only inside your own land claim, and trader doors never.
* **×2 XP per zombie kill** offsets the smaller population, and zombies drop their themed loot bags (soldier, nurse, lab, utility…) more often.
* Traders, quests and crafting stay renewable.

## <img src="assets/icons/practice.svg" width="32" align="center"> Learn by doing

There are **no skill points**: perks and attributes can't be bought, only practised. Points from any source are cleared, the intro quest gives XP instead, and the Forgetting Elixir can't undo what you've learned.

* **Weapons and tools teach themselves.** Pistol kills train *Gunslinger*, mining trains *Miner 69'er* and *Mother Lode*, and so on. This comes from the items' own tags, so modded items tagged like vanilla work automatically.
* **Everything else is a rule**: selling → Better Barter, looting → Lucky Looter, cooking → Master Chef, sneak kills → Hidden Strike, sprinting → Cardio, jumping → Parkour, getting hit → Pain Tolerance and your armor's perk, lockpicking, healing, driving, carrying a full pack, planting… Every vanilla perk has a route.
* **No attribute gates on perks.** You get good at what you do.
* **See it in the game.** In the skills window every perk, attribute and crafting skill has a practice bar and its percentage toward the next level. The info panel shows practice XP against what's needed, and the header shows how much of the county you've reclaimed.
* **Practice feed.** While you train, a quiet line at the left edge of the screen shows the skill, what you just gained and how close you are to the next level (`Machine Gunner  +480 · 63%`). Repeated gains add up on one line, up to four lines show at once, and they fade a few seconds later. A level up turns its line gold. Set it up or turn it off with `<XPFeed>` in `skills.xml`.
* **Learning together:** practising near party members gives +25% skill XP each, for up to three partners.
* **Revenant death** *(on by default)*: you keep everything you've learned, but you come back with nothing. What you carried (backpack, toolbelt and what you wore) gets up as a zombie and **hunts you across the map**: kill it and it all drops as a backpack. The further you'd come, the tougher it is, up to 2x health and 1.5x damage, and Feral from 100 perk ranks and attribute levels. There's only ever one: die again and it takes that pack too, but it's a quarter weaker each time, keeps its wounds, and leaves you alone for 3 minutes after you respawn. You wake on your bedroll; without one, beside the base's rest area; without that, just outside the nearest trader you've found; failing that, somewhere in the pine forest. `atrevenant` lists revenants.
* **Starter kit:** a new character wakes in primitive armor with a stone axe, wooden club, bow and 40 arrows, a bedroll, a cooking pot, bandages, food, water and wood. Change it or turn it off with `<StarterKit>` in `settings.xml`.
* **An easier start on food:** hunger and thirst come half as fast at first and are back to normal after 6 hours of play (`<EarlyHunger>`). Simple cooking feeds you more: charred meat, boiled eggs, baked potatoes, corn and corn bread give 15 instead of 10, grilled and boiled meat 20. Bigger meals are unchanged.
* **Death costs practice** *(optional, off)*: dying loses 20% of the practice banked toward each next level. Levels are never lost.
* **Semi-hardcore: new person** *(optional, off)*: you come back as someone new. Level, perks, attributes, crafting skills, books and blueprints all start over, but you keep everything you carry.
* **Hardcore: one life** *(optional, off)*: as above, and everything you carry is lost too. Only your base remains.
* **Learning gear speeds practice.** Player level gives nothing here, so gear that vanilla gives "XP gain" adds practice XP instead: the **Nerd helmet** +5–35% to every skill (by quality), the **Treasure Hunter** helmet mod +5–30%, **Grandpa's Learnin' Elixir** +20%, and the **Scavenger helmet** +10–60% while salvaging. The tooltips show it as *Practice XP*. Tune or add sources with `<Learning>` in `skills.xml`.
* **The Nerd outfit** (and Photographic Memory) gives a chance to learn a **second blueprint** when you read a magazine, 5–50% by quality.
* **Books** arrive with experience: every 25k XP in a series' perks gives you the next volume, and the series bonus still applies. Books you find still work.

### Attributes follow your activity

| Attribute | Grows from | Gives (level 1 → 10) |
|---|---|---|
| **Strength** | mining, chopping, clubs and sledgehammers, carrying a full pack | heavy-melee damage, mining speed, harvest yield, carry capacity |
| **Perception** | any firearm or bow, looting, salvaging | headshot damage and dismemberment with all guns and bows, loot stage, scavenging speed |
| **Fortitude** | taking hits, fists, long runs | **+90 max health**, natural healing |
| **Agility** | sprinting, jumping, sneaking, knives and spears | **+90 max stamina**, stamina regen, run speed, quieter movement |
| **Intellect** | crafting, trading, quests, repairing, electrics and robotics | crafting speed, better trader prices, quest rewards |

Vanilla's +1 health and stamina per player level is removed; these replace it.

## <img src="assets/icons/blueprint.svg" width="32" align="center"> Magazines are blueprints

* **Reading a magazine teaches the next blueprint** of that skill, in vanilla order (stone/pipe → iron → steel → …). It doesn't raise the skill.
* **Crafting and fighting raise the skill**, which sets crafting **quality**. A fresh Desert Vulture blueprint crafts at low quality until you've practised. For skills without quality (food, medicine, seeds, traps, workstations, vehicles), the level makes those recipes up to 50% faster, and food, medicine and seeds give an extra serving, dose or seed at higher levels.
* Starter blueprints (stone tools, pipe weapons, primitive armor) are known from the start. 138 blueprints span 24 skills, and armor is split by tier.
* **Blueprint copies:** craft one from paper and glue. It holds your most advanced blueprint of that skill, and whoever reads it learns exactly that one. Good for trading: party members and land claim allies who are online learn each other's blueprints by themselves (`<Team sharedBlueprints>`).
* Magazines and copies that would teach you nothing **can't be read and aren't used up**, so you can sell them. Traders stock every magazine.
* The skill window shows which blueprints you know and what quality your level gives.

### Crafting the uncraftable

* **Reverse engineering:** scrapping something you can't make yet may teach you its recipe. The chance is 15% + 5% per quality level + 2% per Intellect level, up to 60% (items without quality count as quality 1). It works for every learnable recipe: weapons, tools, armor, grenades, pipe bombs, dynamite and more. Things you already know, like molotovs, have nothing to teach.
* **New recipes for things vanilla never lets you make** (in a finite world they'd run out for good):
  * known from the start: beakers, acid, headlights, sewing kits
  * learned by taking one apart: small engines, solar cells, insulated armor liners, night vision, clothing
  * learned by using them: painkillers and vitamins

### Electric appliances

Once you have power, your base can stop burning wood. Each appliance is a workstation with no fuel slot that runs only while it has power. **Wire the appliance itself** to a generator, battery bank or solar bank, the same way you'd wire a light. Each one comes with a small plug, put next to it when you place it, and that's where the wire goes. (The game lets a block be a workstation or a powered block, not both, so the plug carries the power.) The plug goes when you pick the appliance up, and comes back if it gets broken. An **Appliance Outlet** still works too: it powers every appliance placed against it.

| Appliance | Does what | Draw | Speed |
|---|---|---|---|
| **Electric Stove** | everything the campfire cooks, with a quality 6 pot and grill built in | 30 W | 1.5× |
| **Electric Forge** | smelts and crafts like the forge, and takes its tools | 60 W | 2× |
| **Electric Chemistry Station** | everything the chemistry station brews | 40 W | 1.5× |

* **No fire, smoke or heat.** Cooking and smelting add nothing to the heat that calls screamers, and the stove won't burn you.
* **Power is real.** A plug or outlet draws what the appliances touching it need (1 W with none), so a generator's fuel and a battery's charge go down. When the power drops, crafting and smelting stop, even with the window open, and the station says why when you look at it. A generator engine gives 100 W, a solar cell 30 W, a car battery 50 W.
* **Getting them:** the outlet and the three appliances are one Electrician blueprint, the last one Electrician magazines teach. They can't be learned by reverse engineering or salvaged from POI stoves.
* Draw and speed are the `AttritionWatts` and `AttritionSpeed` properties of each block in `Config/blocks.xml`.

### Plumbing

A sink in your base, plumbed to your dew collectors and water tanks. Both are always known: no blueprint, no power.

| Block | What it does | Recipe |
|---|---|---|
| **Plumbed Sink** | Build it inside a land claim. It draws the water the claim's dew collectors and tanks hold: **Drink** (a tap), or **Fill jars** with every empty jar you carry | 6 forged iron, 2 metal pipes (workbench) |
| **Water Tank** | Holds 100 jars' worth of water. It pulls the water the claim's dew collectors make; the sink drinks it down first | 30 scrap polymers, 4 forged iron, 1 metal pipe (workbench) |

* **Water comes from the Water Tanks and dew collectors in the same base** (its land claim and the ones joined to it)**.** The sink holds no water of its own. It drinks the tanks down first, then takes from the collectors. Each collector you add makes it refill faster, and each tank lets it store more.
* **With a tank, collectors need no jars.** A dew collector in the same claim as a tank with room pipes its water straight into the tank, at its usual pace and with its own mods (the Water Filter still makes it clean). It only goes back to filling jars when every tank is full. The tank also takes any jars of water the collectors already hold, up to 100 jars' worth, and gives them back the empty jars. Clean and murky water are kept apart. A tank isn't a crate: it holds a water level, not items, and breaking it spills the water. Look at it, or use **Check**, to see the level.
* **Clean first.** It gives boiled water from collectors that have their Water Filter, then murky water, which can give you dysentery.
* **No jar is lost.** The empty jar from a drink, and the empties you swap in with Fill jars, go back into the collectors' jar slots, so they keep making water.
* **Look at the sink** to see how much clean and murky water its collectors hold, or why it's dry: it isn't in a land claim, the claim has no dew collectors, or they haven't made any water yet. Collectors someone has open are skipped.
* **Pick up** is in the hold-E menu, so a tap always drinks.

### Living off the land

* **Barricade boards.** Nail boards across a window or doorway (two for a door) to hole up in one building in the middle of town. They're made by hand in seconds (6 wood, 4 nails), placed in one go, as tough as a wooden block, and taken down again with the interact key so you can carry them to the next building. They count toward the fortifications that slow the siege.
* **Nature grows back.** Loot and zombies are finite, but felled trees, harvested stumps, mined boulders and picked wild plants regrow after a few days (trees 5, rocks 10, plants 3), outside POIs and land claims and never in front of you. Build anywhere in the space a tree would grow into and it never comes back.
* **Nothing essential is loot-only:** stumps yield beeswax (and honey) for building an apiary, beeswax can also be made from honey, sham sandwiches are craftable (antibiotics need them), and scrapping quality-6 gear can recover a Legendary Part.
* **Food pressure:** with finite loot, the land has to feed you. Crops and wild plants yield 50% more.
* **A cure is always within reach:** herbal antibiotics are known from the start (campfire and cooking pot), and every trader always has antibiotics for sale.
* **Motor tools run without fuel:** the chainsaw and auger never use up gas, so they don't need gas cans.
* **Repairs matter:** salvaging yields 25% more parts, and a repair-kit recipe makes two.
* **Bigger stacks:** stackable items without quality stack ×4 (resources 24,000, blocks 2,000, food and medicine 40). This uses the game's own Stack Size Multiplier, and your sandbox choice wins if you set one.
* **Craft from storage:** inside your own land claim or an ally's, the storage boxes in the whole base count toward crafting. Claims of yours and your allies' that overlap or are within 10 blocks of each other are one base. The recipe list, ingredient counts, max-craft and the craft itself all see them, and ingredients come from your inventory first, then the boxes. Locked boxes you can't open are skipped. It works in multiplayer too: the server takes the items for clients.
* **Pick up your crates:** crates you or an ally placed in your base can be taken (hold the interact key, then **Take**). Whatever is inside moves into the base's other crates first, yours before your allies'; if it won't all fit, the crate stays put. It works the same for players who joined a server.
* **Merged claim storage** *(on by default)*: opening any crate in your claim shows every crate in the claim as one scrolling storage, sized by their total slots (up to 900; crates holding items come first). Items stay in their own crates, so breaking one drops only its contents. Turn it off with `<ClaimStorage merged="false"/>`. Single player and hosts. Every action is logged to `Attrition_storage.log` in your save folder, with an item audit each time you close the window.

## <img src="assets/icons/census.svg" width="32" align="center"> Census and reclaiming

* `atcensus [radius]` lists zombies left around you by district, with the nearest areas.
* **Population map:** as you scout, districts get map markers. A red skull means dense, orange means moderate, and a green house means reclaimed. Walking into a dense or reclaimed district shows a hint.
* **Count a town before you go in.** Aim down your sights at a district and the hint bar tells you roughly how many zombies are in its streets: *"Downtown, 140 m: a horde, about 85 in the streets."* A gun with a scope reads out to 300 m and gives a number; iron sights read out to 150 m and give only a rough size (a few, a dozen or so, a crowd, a horde). A district you've glassed goes on the population map as if you'd walked through it, so you can map a city from a rooftop. Off with `<Census scouting="false">`.
* Clearing every zombie in a building puts a **Cleared** marker on your map.
* These markers show only their icon, so they don't bury the map's names: hover one to see what it is. Facility markers and your own waypoints keep their labels (`<Census quietLabels>`).
* Clearing a district's streets and all its buildings **reclaims** it: you get a one-time XP reward, a map marker, and a **permanent loot-stage bonus** there.
* **Reclaimed ground is safe.** The siege, noise and arrivals never bring zombies into it, which makes it the natural place for a base.
* **Trader goodwill:** each reclaimed district near a trader cuts their prices and raises what they pay you by 2%, up to 20%.
* **Reclaim contracts:** every trader visit pays a finished contract or hands you a new one: reclaim the nearest unreclaimed district (marked on your map) for 300–1,500 dukes and XP.
* **Scout's notes** turn up among books. Reading one marks unreclaimed districts within 2 km on your map, with a population estimate.
* **Reclaim the county.** `atgoal` tracks every district on the map (328 on Navezgane), with milestones for your first district, 10/25/50/75/90%, every military site, and the county itself. Reclaiming it shows your full record.
* **New Game+.** Reclaim half the county to unlock the next run. Your next character in a **new world** starts with nothing (no items, levels or recipes) but learns 25% faster per run, up to 3x. You can keep playing the old world. The run count is kept for each player outside the save, in `Attrition/legacy.xml` in the game's user data folder (`<NewGamePlus>` in settings.xml).
* **One map for everyone:** districts anyone has scouted and buildings anyone has cleared show up on every player's map, and they're still there when you come back (`<Census shareMap>`).

## <img src="assets/icons/costume.svg" width="32" align="center"> Costumes and the katana

<p align="center"><img src="assets/png/costumes.jpg" alt="Attrition's 28 costumes" width="100%"></p>

There are 28 costumes to earn. Each arrives as a costume box: hold it and use it, and the costume is in your wardrobe for good. Put it on from the **Cosmetics** screen in your character window. Costumes show over your armor or over empty slots, and don't change your stats.

| Costumes | How you earn them |
|---|---|
| **Twelve from the bosses** | fight the boss and be there when it dies |
| **Five for the biomes** | help reclaim 3 districts in that biome |
| **Last Retainer** (a dead samurai) | kill 50 zombies in one blood moon without dying |
| **Threadbare** (an open-back sweater) | help reclaim 15 districts |
| **Nine more** | districts, trader contracts, blood moons and the county coming back |

You help reclaim a district by being within 200 m of its centre when it's reclaimed. Counting starts when you first play with this version. What each costume takes is in `Costumes/rewards.xml`.

**The katana** swings like the machete, with the same perks and mods. It reaches further and cuts deeper, but it's slower, more tiring, wears out sooner and is poor at chopping wood. Craft it at a workbench from Blades level 45, find it with the other steel melee weapons, or buy it from traders.

## Playing together

Your team is your party plus your land claim allies.

| | |
|---|---|
| **Downed, not dead** | With a teammate within 60 m, a killing blow puts you down instead. You can crawl but not fight, and you have 30 seconds; every hit you take while down costs 3 of them. A teammate who crouches beside you for 5 seconds gets you up with 30% health. Go down again within 2 minutes, or with nobody near, and you die (`<Downed>`). |
| **Teammate markers** | When a teammate goes down or dies, the rest of the team is told what got them. Someone who's down is marked on the map and compass until they're up or dead (`<Team markers>`). |
| **Boss loot for everyone** | Every player who fought a boss gets their own bag of its loot (`<Team bossLootEach>`). |
| **Party revenants** | A revenant goes for whoever of its owner's team is nearest (`<Team partyRevenants>`). |
| **Shared contracts** | A trader contract one party member takes is the whole party's, and each of them is paid (`<Team sharedContracts>`). |
| **Base alarm** | When a boss or a crowd of 12 reaches a land claim while none of its owner and allies is there, they're told how far away and which way (`<BaseAlarm>`). |
| **Shared blueprints** | Party members and land claim allies who are online learn each other's blueprints by themselves. Off with the preset that takes your skills when you die (`<Team sharedBlueprints>`). |
| **Version check** | A player who joins with a different Attrition version, `settings.xml` or `skills.xml` from the server's is told in chat what to fix (`<Team versionCheck>`). |

Blood moons already split by group: players more than 80 m apart each get their own horde, sized for how many are together. Admins can type `atstatus` in the server console to see everyone's version and state, the bosses, districts, revenants and contracts.

### Your base

| | |
|---|---|
| **Base modules** | Build your base in a land claim. Craft a module's core, put it in a room you build round it, and set it up and upgrade it with parts you hand in. The better the room (enclosed, floored, a bed, a light, a sink), the higher the module can go. Plates, half blocks, ramps, bars and windows count as walls; poles, railings and arches don't. If a module isn't working, look at its core: it says what the room lacks and where it's open. Land claims of yours and your allies' within 10 blocks of each other are one base. The first core of each kind inside a land claim counts. Every core, and the town board, is crafted from the backpack under its own **Base** tab. |
| **Substation** | Power with no wires. Modules that need power draw first; what's left powers everything in its land claim that takes power and isn't wired to anything. 100 to 1000 W. |
| **Water tower** | Makes water by the hour and holds it (murky, then clean once it has power). Its tap fills jars, and the plumbed sinks in its land claim draw from it. |
| **Med station** | Heals everyone at the base. |
| **Rest area** | A bed for the whole team: anyone who dies with no bedroll of their own wakes beside it, as soon as it's down in a land claim. Time at the base leaves you rested when you head out. It counts as one of its room's beds. |
| **Workshop** | Mends your gear once each time you come home. |
| **Intel desk** | The town board shows which towns a boss holds, then which boss, then the roaming ones too. |
| **Kitchen** | Campfires and stoves at the base cook faster, and time at home sends you out well fed (food and water last longer). The core is one of its room's sinks. |
| **Climate control** | Keeps you warm, then cool too, at the base: the snow's cold and the desert's heat wear off there. |
| **Air purifier** | Clears the burnt forest's smoke and the desert's dust at the base, storms included, then the wasteland's radiation. |
| **Bathroom** | Washes off the Stench, then cures dysentery, then slows an infection by half, at the base. The core is the room's toilet. |
| **Garage** | Vehicles parked at the base with nobody in them are mended, and from level 2 their tanks are filled from gas cans in the base's storage crates. |
| **Greenhouse** | Crops in its room grow faster: 25%, 50%, then twice as fast. |
| **Watchtower** | Calls out to everyone a boss or a crowd coming near the base (100, 150, then 250 m), and which way. From level 2 it says on a blood moon which way the horde comes from; at level 3 it spots roaming bosses twice as far out. |
| **Secure case** | Nothing goes in the case itself. What's in the last toolbelt slots (the 0 key, then 9, 8...), the ones with a green border, stays with you when you die: two slots with the case set up, up to four as you upgrade it. |
| **Town board** | Craft it and put it up at home: the map's biggest towns, each with its tier (1 to 5), distance and direction from the board. Mark one and it's on your compass. Every board town is on your map, coloured by tier (`<TownBoard towns>`). |

Some levels need **power or water**: climate control and the air purifier run on the substation, the clean water tower needs power, and the kitchen, bathroom and med station's better levels use water from the tower. A module that can't get what a level needs runs at the best level it can, and its core says what's missing. The costs, room needs and supplies are all in `camp_upgrades.xml`.

Admins can change the board's towns from the console with `attowns` (see below).

## <img src="assets/icons/presets.svg" width="32" align="center"> Difficulty presets

| Preset | Zombies | Learning | Loot bonuses | Kill XP |
|---|---|---|---|---|
| **Scavenger** | 60% | ×1.5 | ×1.25 | ×1.25 |
| **Survivor** *(default)* | 100% | ×1 | ×1 | ×1 |
| **Last Stand** | 150% | ×0.75 | ×0.8 | ×0.75 |
| **Custom** | your numbers | | | |

Set it in `settings.xml` with `<Preset value="LastStand"/>`. Every individual number is also in the config files.

---

## Install

1. Download `Attrition-x.y.z.zip` from [Releases](https://github.com/stevencnix/Attrition/releases) and extract it into your game's `Mods` folder, so you end up with `7 Days To Die/Mods/Attrition/ModInfo.xml`.
   Or clone it there: `cd "7 Days To Die/Mods" && git clone https://github.com/stevencnix/Attrition.git`
2. Launch **with EAC off**, because the mod includes a DLL (`Attrition.dll`).
3. Start a **new game** for the intended experience.

**Multiplayer:** install it on the server **and every client**. Skill progression runs on each player's own game, as vanilla progression does. Use the same version and the same `settings.xml` and `skills.xml` everywhere: each player's game works out their own hits. A player whose files differ from the server's is told in chat when they join. A boss's damage limit is shared by everyone fighting it, and rises by half for each extra player within 60 m.

**Existing saves** work. Recipes you'd already unlocked become known blueprints, and areas you've visited keep their state until old timers run out. Visited areas also keep their zombie counts, so when an update raises the counts, only areas you haven't been to yet get the new numbers.

## Configuration

| File | What's in it |
|---|---|
| `settings.xml` | preset, endgame and goodwill, evolution, arrivals, playtest log, finite hordes and migration, packed streets and roaming, hearing, living world (spill, siege), day/night and weather, regrowth, trader quests, census, population map and reclaiming, sleeper multipliers, military POI list, loot rules, kill XP, alive cap, debug log |
| `skills.xml` | learn-by-doing costs, attribute map, blueprint and crafting XP, rules, activities, masteries, book series, practice feed |
| `Costumes/rewards.xml` | what each costume takes to earn |
| `Config/spawning.xml` | outdoor zombie counts per district (`maxcount`) |
| `Config/entitygroups.xml` | military, rural and straggler mixes (raise `none` to make a place emptier) |
| `Config/progression.xml` | attribute bonuses, perk gates removed |
| `Config/XUi_InGame/windows.xml` | position of the practice feed on the HUD (`windowAttritionXP`) |
| `Config/Localization.csv` | every message, item name and attribute description (translations welcome) |

Out-of-range values are flagged in the game log at startup.

**Playtest log:** every in-game day Attrition adds a row to `Attrition_playtest.csv` in your save folder: kills, skill XP, attributes, perks, blueprints, the population around you, county progress and blood moon size. Send it along with feedback and balance can be tuned from real numbers.

### Console commands

| Command | Shows |
|---|---|
| `atskills` / `atskills all` | XP banked toward each perk, attribute and crafting skill; known and next blueprints |
| `atcensus [radius]` | zombies left nearby by district, reclaimed districts |
| `atbalance` | this session's pacing: kills and skill XP per hour, what you're training, the area you stand in |
| `atgoal` | progress toward reclaiming the county, milestones, world statistics |
| `atrevenant` / `atrevenant call` | revenants and how far away they are; `call` brings yours to the edge of spawn range (testing) |
| `atboss` / `atboss spawn <kind>` / `atboss provoke <why>` | living bosses, nearest first, and your tallies toward a provoked boss; `spawn` puts one near you to try, `provoke` puts a tally at its limit |
| `atstatus` | server: every player's Attrition version, whether their settings match, and their state; bosses, districts, revenants and contracts |
| `attowns …` | the town board and the base: `auto [towns]`, `town <name> [x z] <radius> <tier>`, `remove <town>`, `base [level <module> <n>]`; with no arguments, the towns. Without x z it uses where you stand (`atraid` still works) |
| `atperf` | on your own game: what Attrition costs each frame, and what's in memory. Run it when you join and again once the game slows down; both go in the log |
| `atsettings [Element] [attr] value` | list or change any setting in game (saved to settings.xml) |
| `atdebug …` | tuning helpers: `xp <name> <amount>`, `area [n]`, `blueprint <skill>`, `reset` (see `help atdebug`) |

## Compatibility

Attrition rewrites how zombies spawn, how loot respawns, and how progression works, so it doesn't mix with mods that replace the same systems.

* **Not compatible:** large overhauls such as Darkness Falls, Undead Legacy, Rebirth, Ravenhearst, War3zuk and Afterlife. Attrition warns in the game log if it sees one.
* **Partly compatible:** mods that add **biome spawn lines** (`spawning.xml`). Their zombies keep vanilla respawn timers; set their `respawndelay` to `50000` to make them finite. The same applies to mods that change **progression** or **skill points**.
* **Fine:** UI mods, weapon and item packs (new items learn by their tags automatically), POI and map packs, and quality-of-life mods.
* **Load order:** Attrition should load after mods whose spawns or progression it should override.

## Build from source

The download already contains a built `Attrition.dll`. Rebuild it yourself if a game update breaks it, or after changing the code. The zip includes everything you need: the source and a build script for each system.

The git repository doesn't include `Attrition.dll`: if you clone it instead of downloading a release, build it once with the steps below before you play.

1. **Install the .NET SDK** (version 6 or newer, once).
   * Windows: `winget install Microsoft.DotNet.SDK.8`, or download it from [dotnet.microsoft.com](https://dotnet.microsoft.com/download).
   * Linux: `sudo dnf install dotnet-sdk-8.0` (Fedora), `sudo apt install dotnet-sdk-8.0` (Ubuntu/Debian), `sudo pacman -S dotnet-sdk` (Arch).
2. **Put the mod in the game's `Mods` folder** as usual (`7 Days To Die/Mods/Attrition`).
3. **Run the build script** in the `Attrition` folder:
   * Windows: double-click `build.cmd`.
   * Linux: `./build.sh` in a terminal.

The script finds the game by itself. It checks the folder the mod is in first, then every Steam library, including other drives and Flatpak Steam. It works for the game and for the dedicated server. If the game is somewhere else, give the folder that holds `7DaysToDie.exe` (or `7DaysToDieServer.exe`):

```
build.cmd "D:\Games\7 Days To Die"
./build.sh "/path/to/7 Days To Die"
```

The first build needs internet once, to download a small .NET package. The new `Attrition.dll` is written next to `ModInfo.xml`; restart the game to load it.

For developers: `dotnet build Source -c Release` does the same thing (`-p:GamePath=...` or the `ATTRITION_GAME` environment variable sets the game folder). `scripts/package.sh` builds the release zip into `dist/`. Costumes are described in `scripts/costumes/costumes.json`; `scripts/costumes/gen_costumes.py` turns that into the game's files.

## Status

**Alpha.** Smoke-tested on a V 3.4.0 dedicated server: it loads cleanly, every XML patch applies, and all commands register. The main systems have been played in single player. Zombie piles, the bosses' ranged attacks and traders shutting have only run on a test server so far, and multiplayer hasn't been tried with real players yet. The pacing numbers (XP costs, counts, bonuses) are first estimates. Bug reports and balance feedback are very welcome in [Issues](https://github.com/stevencnix/Attrition/issues).

<p align="center"><sub>Attrition is a fan-made mod and is not affiliated with The Fun Pimps.</sub></p>
