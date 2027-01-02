using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>Saved by number: add new ones at the end.</summary>
    public enum BossKind { Warden, Caller, Stalker, Butcher, Matron, Furnace, Shade, Brood, Conductor, Quarryman, Hollow, Ashen, Buried, Rime, Halflife, Harvest, Minotaur }

    /// <summary>
    /// Bosses. Every real town and city has one that holds a district there, which can't be reclaimed while
    /// it lives; a few more roam from district to district with an escort. Like a revenant, a boss nobody is
    /// near is only a record (Attrition_world.xml); it's put in the world as you come close, with the health
    /// it had. Killed is dead until the next blood moon, when Return puts a new one somewhere else (Bosses, comeBack),
    /// and the town it died in forgets two stages of what it learned.
    ///   Warden: armoured in front (85% off) until explosives break it. Get behind it.
    ///   Caller: keeps away from you and screams for the district every 20 s while it sees you.
    ///   Stalker: follows your trail, and twice in a fight it runs to heal. If it has nowhere to run, it stays.
    ///   Seven more are in BossMoves; one for each biome and the blood moon's are in BossWilds.
    ///   Some come for you because of what you did (Provoked): the Minotaur only so, the others as well as where they live.
    /// BossPlaces deals the towns' and roamers' kinds out: each where it suits, every one before any comes twice.
    /// What each is carrying is in Prizes here and in Config/loot.xml.
    /// Server side, except what a hit does, which counts wherever the hit is worked out.
    /// </summary>
    public static class Bosses
    {
        public class Record
        {
            public int Id;
            public BossKind Kind;
            public bool Roams, City, Dead, Test; // Test: put there from the console, never saved
            public bool Old;         // dead, and another has taken its place: kept to take its marker off the map of whoever was away
            public bool Moon;        // tonight's: not saved either
            public bool Sent;        // Provoked: after one player, For, for what they did, Cause. Not saved
            public int For = -1;
            public Provoked.Why Cause;
            public ulong GiveUpAt;
            public bool Wild => !Test && !Sent && BossWilds.Is(Kind); // holds a biome, not a district
            public int Misses;       // how often there was no room for it
            public bool Noted;       // somebody has a note on it, saying it's at NotePos
            public Vector3 NotePos;
            public bool Marked;      // it's on the map of whoever came near, at MarkPos
            public Vector3 MarkPos;
            public long Home;        // its district (a roamer's: where it's heading)
            public Vector3 Pos;
            public float Health = 1f;
            // Runtime
            public int EntityId = -1, BoostTries, Fled;
            public bool Ready, Bar, Walked;
            public readonly HashSet<int> Helpers = new HashSet<int>(); // players who fought it this time
            public float Full, NextCall, FleeUntil, NextTrail, Blast;
            public int Phase, Burst, Raised, Rage; // Rage: 0 hasn't seen you, 1 fighting, 2 enraged, 3 desperate
            public float Fought, FightFrom;
            public bool Heals;
            public int Prey = -1;    // who it's after, and when it last saw them or was hurt
            public float Saw;
            public float NextMove, PhaseEnd, NextOverload, FightAt;
            public Vector3 Way;
            public bool Hit, Alight;
            public readonly List<int> Young = new List<int>(); // what it raised or hatched
        }

        private const string Buff = "buffAttritionBoss", Broken = "buffAttritionArmorBroken";
        private const float SpawnWithin = 90f, GoneBeyond = 130f, WarnWithin = 250f, RoamPace = 0.8f;
        private static readonly string[] ClassNames = System.Enum.GetNames(typeof(BossKind)).Select(k => "attritionBoss" + k).ToArray();
        public static readonly List<Record> All = new List<Record>();
        private static readonly Dictionary<int, Record> live = new Dictionary<int, Record>();
        private static readonly Dictionary<long, float> warned = new Dictionary<long, float>(); // player and boss -> when
        private static float timer;

        // ---- Who and where ----

        public static bool Is(Entity e) => e != null && live.ContainsKey(e.entityId);

        /// <summary>What kind of boss this is, by its class: works on clients too.</summary>
        public static bool KindOf(EntityAlive e, out BossKind kind)
        {
            int i = EntityClass.list.TryGetValue(e.entityClass, out EntityClass ec) ? System.Array.IndexOf(ClassNames, ec.entityClassName) : -1;
            kind = (BossKind)Mathf.Max(0, i);
            return i >= 0;
        }

        /// <summary>A living boss holds this district: it can't be reclaimed yet.</summary>
        public static bool Holds(long key)
        {
            if (!Settings.Bosses) return false;
            foreach (Record r in All) if (!r.Dead && !r.Roams && !r.Wild && !r.Moon && !r.Sent && r.Home == key) return true;
            return false;
        }

        public static string Name(Record r) => Name(r.Kind);
        public static string Name(BossKind kind) => Localization.Get(ClassNames[(int)kind]);
        public static string Prize(BossKind kind) => Localization.Get(Prizes[kind]);

        /// <summary>One for each town, then the roamers. Towns already reclaimed are left alone.</summary>
        private static void Populate()
        {
            int id = 1;
            foreach (Hive.Town t in Hive.Towns)
            {
                if (!t.Real) continue;
                Zone[] order = { Zone.Downtown, Zone.Military, Zone.Commercial, Zone.Residential, Zone.Rural };
                long[] free = t.Districts.Where(k => !Registry.Reclaimed.Contains(k)).ToArray();
                if (free.Length == 0) continue;
                Zone best = order.First(z => z == Zone.Rural || free.Any(k => Registry.Districts[k] == z));
                long[] from = free.Where(k => Registry.Districts[k] == best).ToArray();
                if (from.Length == 0) from = free;
                long home = from[Random.Range(0, from.Length)];
                All.Add(new Record { Id = id, City = t.City, Home = home, Pos = Contracts.CenterOf(home) });
                id++;
            }
            for (int i = 0; i < Settings.BossesRoaming; i++)
                if (Pick(Vector3.zero, float.MaxValue, out long at))
                    All.Add(new Record { Id = id++, Roams = true, Home = at, Pos = Contracts.CenterOf(at) });
            Deal();
            Log.Out($"[Attrition] Bosses: {All.Count(r => !r.Roams)} hold towns, {All.Count(r => r.Roams)} roam");
        }

        /// <summary>Who is who and where, for those nobody has hurt yet. BossPlaces decides; a town's boss may move within it.
        /// only: just these, and everyone else stays who they are.</summary>
        private static void Deal(List<Record> only = null)
        {
            bool Dealt(Record r) => !r.Wild && !r.Sent && !r.Test && !r.Moon && !r.Old;
            bool Stays(Record r) => only != null ? !only.Contains(r) && !r.Dead : r.Dead || r.Health < 1f || r.Noted;
            var open = new Dictionary<BossPlaces.Spot, KeyValuePair<Record, long[]>>();
            foreach (Record r in All)
            {
                if (!Dealt(r) || (only != null ? !only.Contains(r) : Stays(r))) continue;
                Hive.Town town = r.Roams ? null : Hive.Towns.FirstOrDefault(t => t.Districts.Contains(r.Home));
                long[] free = town == null ? new[] { r.Home } : town.Districts.Where(k => Registry.Districts.ContainsKey(k) && !Registry.Reclaimed.Contains(k)).ToArray();
                var spot = new BossPlaces.Spot { Roams = r.Roams, Now = Registry.Districts.TryGetValue(r.Home, out Zone z) ? z : Zone.Default };
                foreach (long k in free) if (Registry.Districts.TryGetValue(k, out Zone has)) spot.Can.Add(has);
                open[spot] = new KeyValuePair<Record, long[]>(r, free);
            }
            BossPlaces.Deal(open.Keys.ToList(), All.Where(r => Dealt(r) && Stays(r)).Select(r => r.Kind), new System.Random());
            foreach (var o in open)
            {
                Record r = o.Value.Key;
                r.Kind = o.Key.Kind;
                if (r.Roams || BossPlaces.Suits(r.Kind, o.Key.Now)) continue;
                long[] better = o.Value.Value.Where(k => Registry.Districts.TryGetValue(k, out Zone z) && BossPlaces.Suits(r.Kind, z)).ToArray();
                if (better.Length == 0) continue;
                r.Home = better[Random.Range(0, better.Length)];
                r.Pos = Contracts.CenterOf(r.Home);
            }
        }

        /// <summary>They come back with the blood moon, if there are any.</summary>
        public static bool ComeBack => Settings.BossesComeBack && AIDirectorBloodMoonComponent.BloodMoonFrequency > 0;

        /// <summary>One no other has. 900 is the Red Harvest's, and from 1000 on they're from the console.</summary>
        public static int NextId()
        {
            int id = 1;
            while (id == 900 || All.Any(r => r.Id == id)) id++;
            return id;
        }

        /// <summary>A blood moon has begun: for every dead boss there's a new one. A town's holds another district there, unless
        /// the whole town is reclaimed; a biome's lives somewhere else in it. Returns how many.</summary>
        public static int Return()
        {
            if (!Settings.BossesComeBack) return 0;
            var back = new List<Record>();
            int before = All.Count(r => !r.Dead);
            foreach (Record r in All.Where(r => r.Dead && !r.Old && !r.Test && !r.Moon && !r.Sent).ToList())
            {
                if (r.Wild) { if (Settings.BossesWild) r.Old = true; continue; } // Populate sees to these
                long home;
                if (r.Roams) { if (!Pick(Vector3.zero, float.MaxValue, out home)) continue; }
                else
                {
                    long[] free = Hive.Towns.FirstOrDefault(t => t.Districts.Contains(r.Home))?.Districts.Where(k => Registry.Districts.ContainsKey(k) && !Registry.Reclaimed.Contains(k)).ToArray();
                    if (free == null || free.Length == 0) continue;
                    home = free[Random.Range(0, free.Length)];
                }
                r.Old = true;
                var fresh = new Record { Id = NextId(), Roams = r.Roams, City = r.City, Home = home, Pos = Contracts.CenterOf(home) };
                All.Add(fresh);
                back.Add(fresh);
            }
            if (back.Count > 0) Deal(back);
            BossWilds.Populate(All);
            // Only those somebody may still have on their map, and not for ever.
            All.RemoveAll(r => r.Old && !r.Noted && !r.Marked);
            List<Record> old = All.Where(r => r.Old).ToList();
            for (int i = 0; i < old.Count - 100; i++) All.Remove(old[i]);
            warned.Clear();
            int n = All.Count(r => !r.Dead) - before;
            Log.Out($"[Attrition] Bosses: the blood moon brought {n} back");
            return n;
        }

        private static bool Pick(Vector3 near, float within, out long key)
        {
            long[] can = Registry.Districts.Keys.Where(k => !Registry.Reclaimed.Contains(k) && (within == float.MaxValue || (Contracts.CenterOf(k) - near).magnitude < within)).ToArray();
            key = can.Length > 0 ? can[Random.Range(0, can.Length)] : 0;
            return can.Length > 0;
        }

        // ---- What they carry ----

        /// <summary>The one thing a boss of this kind always has on it, as its bag in Config/loot.xml says too.</summary>
        private static readonly Dictionary<BossKind, string> Prizes = new Dictionary<BossKind, string>
        {
            [BossKind.Warden] = "gunMGT3M60", [BossKind.Caller] = "gunRifleT3SniperRifle", [BossKind.Stalker] = "gunBowT3CompoundBow",
            [BossKind.Butcher] = "meleeWpnBladeT3Machete", [BossKind.Matron] = "gunHandgunT3SMG5", [BossKind.Furnace] = "gunExplosivesT3RocketLauncher",
            [BossKind.Shade] = "gunHandgunT3DesertVulture", [BossKind.Brood] = "gunShotgunT3AutoShotgun", [BossKind.Conductor] = "meleeWpnBatonT2StunBaton",
            [BossKind.Quarryman] = "meleeWpnSledgeT3SteelSledgehammer", [BossKind.Hollow] = "meleeToolAxeT3Chainsaw", [BossKind.Ashen] = "meleeWpnClubT3SteelClub",
            [BossKind.Buried] = "meleeToolPickT3Auger", [BossKind.Rime] = "meleeWpnSpearT3SteelSpear", [BossKind.Halflife] = "gunBotT3JunkDrone",
            [BossKind.Harvest] = "meleeWpnKnucklesT3SteelKnuckles", [BossKind.Minotaur] = "gunBowT3CompoundCrossbow",
        };

        /// <summary>The ones that are harder to find or to kill have a second bag.</summary>
        private static void Spoils(World w, Vector3 at) => Bag(w, "attritionBossSpoils", at + new Vector3(0.7f, 1f, 0.7f));

        private static void Bag(World w, string cls, Vector3 at)
        {
            int id = EntityClass.FromString(cls);
            if (!EntityClass.list.ContainsKey(id) || !(EntityFactory.CreateEntity(id, at, Vector3.zero) is EntityLootContainer bag)) return;
            w.SpawnEntityInWorld(bag);
        }

        /// <summary>Everyone who fought it gets a bag of their own: the boss drops one, here are the rest.</summary>
        private static void ShareSpoils(World w, Record r, Vector3 at, bool spoils)
        {
            if (!Settings.BossLootEach) return;
            int more = r.Helpers.Count(id => w.GetEntity(id) is EntityPlayer) - 1;
            for (int i = 1; i <= more; i++)
            {
                Vector3 by = at + Quaternion.Euler(0f, i * 360f / (more + 1), 0f) * Vector3.forward * 1.5f + Vector3.up;
                Bag(w, "attritionBossBag" + r.Kind, by);
                if (spoils) Bag(w, "attritionBossSpoils", by + new Vector3(0.5f, 0.3f, 0.5f));
            }
            if (more > 0)
            {
                foreach (int id in r.Helpers)
                    if (w.GetEntity(id) is EntityPlayer p) GameManager.ShowTooltipMP(p, Loc.Get("attritionBossLootEach", "There's a bag for each of you who fought it."));
                Log.Out($"[Attrition] {Name(r)}: {more} more bag(s) for {r.Helpers.Count} fighters");
            }
            r.Helpers.Clear();
        }

        /// <summary>A zombie has died: one of them cares.</summary>
        public static void Died(EntityAlive e)
        {
            foreach (Record r in live.Values)
                if (r.Kind == BossKind.Harvest && r.EntityId != e.entityId) { BossWilds.Fed(e, r); return; }
        }

        // ---- Every second ----

        public static void Tick(World w, float dt)
        {
            if (!Settings.Bosses || !Registry.Loaded) return;
            timer += dt;
            if (timer < 1f) return;
            float step = timer;
            timer = 0f;
            BossWilds.Pools(w);
            BossTraders.Tick(w, All);
            BossWilds.Moon(w, All);
            bool moon = w.aiDirector?.BloodMoonComponent != null && w.aiDirector.BloodMoonComponent.BloodMoonActive;
            BossMap.Dead(w, All);
            foreach (Record r in All.ToArray())
            {
                if (r.Dead) continue;
                if (!r.Test && !r.Moon && (!r.Wild || Settings.BossesWild)) BossMap.Near(w, r, WarnWithin);
                if (r.EntityId != -1) { Live(w, r); continue; }
                if (r.Sent && !Provoked.Walk(w, r, step)) { Provoked.Over(w, r, false); continue; }
                if (r.Wild && !Settings.BossesWild) continue;
                if (r.Health < 1f) r.Health = Mathf.Min(1f, r.Health + step * Settings.BossesHeal / BossMight.FullHeal); // out of sight it heals as fast
                if (r.Roams) Walk(r, step);
                EntityPlayer p = Closest(w, r.Pos, out float d);
                if (p == null) continue;
                if (r.Wild) BossWilds.Rumour(w, r, warned);
                if (d < WarnWithin) Warn(w, r);
                if (d >= (r.Sent ? Provoked.SpawnWithin : SpawnWithin) || moon && !r.Moon || Spawn(w, r) || !r.Wild && !r.Moon || d > 60f || ++r.Misses % 20 != 0) continue;
                BossWilds.Shift(r); // you're close, and there's still no room for it there
            }
        }

        private static EntityPlayer Closest(World w, Vector3 pos, out float dist)
        {
            EntityPlayer found = null;
            dist = float.MaxValue;
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (p == null || !p.Spawned || p.IsDead()) continue;
                float d = new Vector2(p.position.x - pos.x, p.position.z - pos.z).magnitude;
                if (d < dist) { dist = d; found = p; }
            }
            return found;
        }

        private static void Walk(Record r, float step)
        {
            Vector3 to = Contracts.CenterOf(r.Home) - r.Pos;
            to.y = 0f;
            float d = to.magnitude;
            if (d < 20f || Registry.Reclaimed.Contains(r.Home))
            {
                if (r.Noted) { if (Pick(r.NotePos, 300f, out long by)) r.Home = by; return; } // there's a note saying it's here
                if (Pick(r.Pos, 800f, out long next) || Pick(r.Pos, float.MaxValue, out next)) r.Home = next;
                return;
            }
            r.Pos += to / d * Mathf.Min(d, RoamPace * step);
        }

        /// <summary>How to beat this kind, in a line or two.</summary>
        public static string Hint(BossKind kind) => kind switch
        {
            BossKind.Warden => Loc.Get("attritionBossHintWarden", "Its front is armoured. Get behind it, or blow the armour off."),
            BossKind.Caller => Loc.Get("attritionBossHintCaller", "It screams for help. Thin the streets or lure them off first."),
            BossKind.Stalker => Loc.Get("attritionBossHintStalker", "It follows your trail and runs when it's hurt. Leave it nowhere to run."),
            BossKind.Butcher => Loc.Get("attritionBossHintButcher", "It charges in a straight line. Put a wall behind you, and step aside."),
            BossKind.Matron => Loc.Get("attritionBossHintMatron", "It raises the dead and mends the rest. Kill it first, away from bodies."),
            BossKind.Furnace => Loc.Get("attritionBossHintFurnace", "It burns whoever is close. Fight it in water or rain, or wait for its fire to sink."),
            BossKind.Shade => Loc.Get("attritionBossHintShade", "In the dark you can hardly hurt it. Keep a light on it, or come by day."),
            BossKind.Brood => Loc.Get("attritionBossHintBrood", "It's full of crawlers. Set it on fire before you cut it open."),
            BossKind.Conductor => Loc.Get("attritionBossHintConductor", "When it lights up, get away or behind a wall. Then it's spent. A shock overloads it."),
            BossKind.Quarryman => Loc.Get("attritionBossHintQuarryman", "Bullets hardly mark it. Get in under the boulders and bring a pickaxe."),
            BossKind.Hollow => Loc.Get("attritionBossHintHollow", "When the ground stirs, move: its roots take hold where you stand. Axes and fire hurt it most."),
            BossKind.Ashen => Loc.Get("attritionBossHintAshen", "It falls apart when it's hurt. Break the heap that glows before it rises."),
            BossKind.Buried => Loc.Get("attritionBossHintBuried", "It comes at you under the sand. Stand on rock or road, or throw it up with an explosion."),
            BossKind.Rime => Loc.Get("attritionBossHintRime", "Its ice turns your blows. Burn it off, then hit it before it freezes over."),
            BossKind.Minotaur => Loc.Get("attritionBossHintMinotaur", "It lowers its horns, then charges in a straight line, and calls the wolves in. Step aside, or put a tree or a wall behind you."),
            BossKind.Harvest => Loc.Get("attritionBossHintHarvest", "It feeds on zombies that die near it, and a crowd shields it. Draw it off alone, then kill it and the night ends."),
            _ => Loc.Get("attritionBossHintHalflife", "The pools it leaves burn you and heal it. Draw it away from them."),
        };

        private static void Warn(World w, Record r)
        {
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (p == null || !p.Spawned) continue;
                Vector3 to = r.Pos - p.position;
                to.y = 0f;
                if (to.magnitude > WarnWithin) continue;
                long key = ((long)p.entityId << 32) | (uint)r.Id;
                if (warned.TryGetValue(key, out float t) && Time.time - t < 1200f) continue;
                warned[key] = Time.time;
                GameManager.ShowTooltipMP(p, Loc.Format("attritionBossNear", "{0} is near, to the {1}. It's on your map. {2}", Name(r), MovingHerds.Direction(to), Hint(r.Kind)));
                GameManager.ShowTooltipMP(p, Loc.Format("attritionBossPrize", "It carries: {0}.", Prize(r.Kind)));
            }
        }

        private static bool Spawn(World w, Record r)
        {
            int classId = EntityClass.FromString(ClassNames[(int)r.Kind]);
            if (!EntityClass.list.ContainsKey(classId)) return false;
            Vector3 at = r.Pos;
            at.y = w.GetHeight(Mathf.FloorToInt(at.x), Mathf.FloorToInt(at.z)) + 1f;
            if (!w.IsChunkAreaLoaded(at)) return false;
            int room = r.Sent ? 15 : 35; // a sent one comes out where it can see you
            if (!w.GetRandomSpawnPositionMinMaxToPosition(at, 0, room, room, true, out Vector3 pos, -1, true, 20)) return false;
            if (!(EntityFactory.CreateEntity(classId, pos, new Vector3(0f, Random.Range(0f, 360f), 0f)) is EntityAlive e)) return false;
            e.SetSpawnerSource(EnumSpawnerSource.Dynamic); // the record is the boss, not the chunk
            w.SpawnEntityInWorld(e);
            e.ResetDespawnTime();
            float more = Settings.BossesHealth * (r.City ? 1.6f : r.Roams || r.Moon || r.Sent ? 1.3f : 1f);
            r.Full = e.GetMaxHealth() * more;
            e.Buffs.SetCustomVar("attritionBossHP", more - 1f);
            e.Buffs.SetCustomVar("attritionBossDmg", Settings.BossesDamage - 1f);
            e.Buffs.AddBuff(Buff);
            r.EntityId = e.entityId;
            r.Ready = r.Bar = false;
            r.BoostTries = r.Fled = 0;
            r.Blast = r.FleeUntil = r.NextMove = r.PhaseEnd = r.NextOverload = 0f;
            r.Phase = r.Raised = r.Rage = 0;
            r.Fought = Time.time;
            r.Heals = false;
            r.Prey = -1;
            r.Burst = Mathf.Clamp(Mathf.FloorToInt((1f - r.Health) * 4f), 0, 3); // what came out before doesn't come again
            r.FightAt = Time.time;
            r.Young.Clear();
            r.NextCall = Time.time + 6f;
            live[e.entityId] = r;
            ChunkAreaBiomeSpawnData sd = Population.AreaAt(w, pos);
            int escort = r.Roams && !r.Test && sd != null && Settings.Streets ? Streets.SendHerd(w, sd, pos, 8) : 0;
            if (Settings.Debug) Log.Out($"[Attrition] Boss {r.Id} {r.Kind} up at {pos.ToCultureInvariantString()}, {r.Full * r.Health:0} of {r.Full:0} health, escort {escort}");
            return true;
        }

        private static void Live(World w, Record r)
        {
            if (!(w.GetEntity(r.EntityId) is EntityAlive e))
            {
                if (Settings.Debug) Log.Out($"[Attrition] Boss {r.Id} {r.Kind}: gone from the world");
                Away(r);
                return;
            }
            if (e.IsDead()) { Killed(w, r, e); return; }
            e.ResetDespawnTime(); // the game lets go of what's 48 m off and hasn't seen anybody; this puts it away itself, below
            float now = Time.time;
            EntityPlayer prey = Keep(w, r, e, now);
            if (!r.Ready)
            {
                if (e.GetMaxHealth() < r.Full * 0.87f && ++r.BoostTries <= 10) return; // its buff hasn't raised the maximum yet (no two are born quite alike)
                e.Health = Mathf.Max(1, Mathf.RoundToInt(e.GetMaxHealth() * r.Health));
                r.Ready = true;
            }
            if (e.Health < r.Health * e.GetMaxHealth() - 1f) r.Saw = now; // hurt
            r.Health = Mathf.Clamp01((float)e.Health / Mathf.Max(1, e.GetMaxHealth()));
            if (r.Roams || r.Moon || r.Sent) r.Pos = e.position;
            EntityPlayer p = Closest(w, e.position, out float d);
            if (p == null || d > (r.Sent ? Provoked.GoneBeyond : GoneBeyond))
            {
                if (Settings.Debug) Log.Out($"[Attrition] Boss {r.Id} {r.Kind}: nobody within {(r.Sent ? Provoked.GoneBeyond : GoneBeyond):0} m, put away");
                Away(r);
                w.RemoveEntity(e.entityId, EnumRemoveEntityReason.Despawned);
                return;
            }
            if (!r.Bar && prey != null) // the fight is on: show its health bar
            {
                r.Bar = true;
                GameEventManager.Current.SetupBossGroup(prey, e, new List<EntityAlive>(), BossGroup.BossGroupTypes.Standard, "ui_game_symbol_twitch_boss_bar_shield");
            }
            if (r.Kind == BossKind.Caller && prey != null && now >= r.NextCall && e.CanSee(prey))
            {
                r.NextCall = now + 20f;
                e.PlayOneShot("zombiefemalescoutalert");
                Hearing.Alert(w, e.position, 80f, "the Caller");
            }
            BossMight.Tick(w, r, e, prey, now);
            BossMoves.Tick(w, r, e, prey, now);
            BossWilds.Tick(w, r, e, prey, now);
            if (r.Sent) Provoked.Chase(w, r, e, prey, now);
            if (r.Kind == BossKind.Stalker) Stalk(r, e, prey, p, d, now);
            else if (!r.Sent && prey == null && !e.HasInvestigatePosition && Random.value < 0.04f) // paces its ground
            {
                Vector3 c = r.Roams ? e.position + (Contracts.CenterOf(r.Home) - e.position).normalized * 25f : r.Pos;
                e.SetInvestigatePosition(new Vector3(c.x + Random.Range(-15f, 15f), e.position.y, c.z + Random.Range(-15f, 15f)), 900, false);
            }
        }

        /// <summary>The game makes it forget whoever it can't see, such as somebody on the roof above it. A boss doesn't let go so easily.</summary>
        private static EntityPlayer Keep(World w, Record r, EntityAlive e, float now)
        {
            EntityAlive target = e.GetAttackTarget();
            if (target is EntityPlayer prey)
            {
                if (r.Prey != prey.entityId || e.CanSee(prey)) r.Saw = now;
                r.Prey = prey.entityId;
                if (Holds(e)) e.SetAttackTarget(prey, 200);
                return prey;
            }
            if (target != null || r.Prey == -1) return null;
            if (!Holds(e)) { r.Prey = -1; return null; }
            EntityPlayer p = (EntityPlayer)w.GetEntity(r.Prey);
            e.SetAttackTarget(p, 200);
            return p;
        }

        /// <summary>It still knows where its prey is.</summary>
        public static bool Holds(EntityAlive e) =>
            live.TryGetValue(e.entityId, out Record r) && r.Prey != -1 && Time.time - r.Saw < 20f && !e.IsDead()
            && e.world.GetEntity(r.Prey) is EntityPlayer p && p.Spawned && !p.IsDead() && (p.position - e.position).magnitude < 45f;

        private static void Stalk(Record r, EntityAlive e, EntityPlayer prey, EntityPlayer near, float dist, float now)
        {
            if (r.FleeUntil > 0f)
            {
                if (now < r.FleeUntil) return;
                r.FleeUntil = 0f;
                e.Health = Mathf.Min(e.GetMaxHealth(), e.Health + Mathf.RoundToInt(e.GetMaxHealth() * 0.1f));
                r.NextTrail = now + 15f;
                return;
            }
            if (prey != null && r.Fled < 2 && r.Health < (r.Fled == 0 ? 0.6f : 0.25f)) { r.Fled++; r.FleeUntil = now + 12f; return; }
            if (prey != null || now < r.NextTrail) return;
            r.NextTrail = now + 8f;
            if (Hunt.Trail(near, 25f, out Vector3 step)) e.SetInvestigatePosition(step, 400, false);
        }

        /// <summary>The night is over and it goes with it.</summary>
        public static void Leave(World w, Record r)
        {
            int id = r.EntityId;
            if (id == -1) return;
            Away(r);
            w.RemoveEntity(id, EnumRemoveEntityReason.Despawned);
        }

        private static void Away(Record r)
        {
            BossWilds.Away(GameManager.Instance.World, r);
            live.Remove(r.EntityId);
            r.EntityId = -1;
            if (r.Test) r.Dead = true; // gone is gone
        }

        private static void Killed(World w, Record r, EntityAlive e)
        {
            Away(r);
            r.Dead = true;
            BossMoves.Died(w, r, e);
            if (r.Test) return;
            CostumeRewards.OnBossKilled(w, r);
            bool spoils = r.Roams || r.City || r.Wild || r.Moon || r.Sent;
            if (spoils) Spoils(w, e.position);
            ShareSpoils(w, r, e.position, spoils);
            if (r.Sent)
            {
                Log.Out($"[Attrition] Boss {r.Id} {r.Kind}, sent for {r.Cause}, killed");
                Provoked.Over(w, r, true);
                Registry.Save();
                return;
            }
            if (r.Moon)
            {
                foreach (EntityPlayer p in w.GetPlayers())
                    if (p != null) GameManager.ShowTooltipMP(p, Loc.Get("attritionBossDeadMoon", "The Red Harvest is dead, and the night with it."), "quest_master_complete");
                Log.Out("[Attrition] The Red Harvest is dead: the blood moon ends early");
                All.Remove(r);
                BossMap.Tell(false, e.position);
                BossWilds.EndMoon(w);
                Registry.Save();
                return;
            }
            if (r.Noted) BossMap.TellDead(r.Kind, r.NotePos);
            if (r.Marked) BossMap.TellDead(r.Kind, r.MarkPos);
            Hive.Town t = Hive.At(e.position);
            Hive.Drop(t, 2);
            string text = ComeBack
                ? t != null
                    ? Loc.Format("attritionBossDeadTownMoon", "{0} is dead, until the next blood moon. The zombies here have lost their edge.", Name(r))
                    : Loc.Format("attritionBossDeadUntilMoon", "{0} is dead, until the next blood moon.", Name(r))
                : t != null
                ? Loc.Format("attritionBossDeadTown", "{0} is dead, and it isn't coming back. The zombies here have lost their edge.", Name(r))
                : Loc.Format("attritionBossDead", "{0} is dead, and it isn't coming back.", Name(r));
            foreach (EntityPlayer p in w.GetPlayers())
                if (p != null && (p.position - e.position).magnitude < 200f) GameManager.ShowTooltipMP(p, text, "quest_master_complete");
            Log.Out($"[Attrition] Boss {r.Id} {r.Kind} killed, {(r.FightFrom > 0f ? Time.time - r.FightFrom : 0f):0} s after it first saw you; {r.Full:0} health");
            if (!r.Roams && !r.Wild) Census.Check(w, Population.AreaAt(w, Contracts.CenterOf(r.Home))); // its district may be the last thing it held
            Registry.Save();
        }

        // ---- In a fight ----

        /// <summary>Called as its chase updates: the Caller and the Matron back off, a hurt Stalker runs. True if it is one of
        /// ours. skip: the game's own chase is not to run this time.</summary>
        public static bool Think(EAIApproachAndAttackTarget task, out bool skip)
        {
            skip = false;
            EntityAlive e = task.theEntity;
            if (e == null || !live.TryGetValue(e.entityId, out Record r)) return false;
            if (BossMoves.Think(task, r, e) || BossWilds.Think(task, r, e)) { skip = true; return true; }
            if (task.relocateTicks > 0 || task.entityTarget == null || task.isTargetToEat || !e.CanNavigatePath()) return true;
            Vector3 away = e.position - task.entityTarget.position;
            away.y = 0f;
            if (StandOff(task, e, r, away, out skip)) return true;
            bool run = r.Kind == BossKind.Caller && away.magnitude < 16f || r.Kind == BossKind.Matron && away.magnitude < 12f || r.FleeUntil > Time.time;
            if (!run || away.sqrMagnitude < 0.01f) return true;
            away.Normalize();
            foreach (float turn in new[] { 0f, 35f, -35f, 70f, -70f })
                if (Tactics.Go(task, e.world, e.position + Quaternion.Euler(0f, turn, 0f) * away * (r.FleeUntil > 0f ? 14f : 7f), 40)) return true;
            return true; // cornered: it fights
        }

        /// <summary>Up where it can't reach you, one that shoots backs off to where it sees you, for a while; then it comes for the walls again.</summary>
        private static bool StandOff(EAIApproachAndAttackTarget task, EntityAlive e, Record r, Vector3 away, out bool stay)
        {
            stay = false;
            if (!Settings.BossesRanged || !BossShots.Shoots(r.Kind) || !(task.entityTarget is EntityPlayer p) || p.position.y - e.position.y < 3f) return false;
            if (Mathf.Repeat(Time.time + e.entityId * 7f, 30f) > 17f) return false;
            float far = away.magnitude;
            if (far > 26f) return false;
            if (far > 10f && e.CanSee(p))
            {
                e.navigator.clearPath();
                e.moveHelper.Stop();
                e.RotateTo(p, 30f, 30f);
                return stay = true;
            }
            away = far > 0.1f ? away / far : e.GetForwardVector();
            foreach (float turn in new[] { 0f, 30f, -30f, 60f, -60f, 100f, -100f })
                if (Tactics.Go(task, e.world, e.position + Quaternion.Euler(0f, turn, 0f) * away * 8f, 40)) return true;
            return false; // no room to
        }

        /// <summary>What a hit does to a boss. Works by its class and buffs, so a client's own hits count too.</summary>
        public static int Armour(EntityAlive e, DamageSource s, int strength)
        {
            if (strength <= 0 || s == null || !Settings.Bosses || !KindOf(e, out BossKind kind)) return strength;
            return BossMight.Endure(e, s, Weak(e, s, strength), IsOpen(e, kind));
        }

        private static bool IsOpen(EntityAlive e, BossKind kind) =>
            e.Buffs.HasBuff(BossMoves.Open) || kind == BossKind.Warden && e.Buffs.HasBuff(Broken) || kind == BossKind.Rime && !e.Buffs.HasBuff(BossWilds.Iced);

        /// <summary>Server: a hit from another player's game, already worked out there by Armour.</summary>
        public static void FromAfar(EntityAlive e, ref DamageResponse hit)
        {
            if (Settings.Bosses && Is(e) && KindOf(e, out BossKind kind) && e.world.GetEntity(hit.Source?.getEntityId() ?? -1) is EntityPlayer) BossMight.Share(e, ref hit, IsOpen(e, kind));
        }

        /// <summary>How its kind takes it.</summary>
        private static int Weak(EntityAlive e, DamageSource s, int strength)
        {
            if (strength <= 0 || s == null || !Settings.Bosses || !KindOf(e, out BossKind kind)) return strength;
            if (kind >= BossKind.Hollow && kind <= BossKind.Harvest) return BossWilds.Hurt(e, kind, s, strength, live.TryGetValue(e.entityId, out Record wild) ? wild : null);
            if (kind != BossKind.Warden) return BossMoves.Hurt(e, kind, s, strength);
            if (e.Buffs.HasBuff(Broken)) return strength;
            if (s.GetDamageType() == EnumDamageTypes.Heat)
            {
                if (live.TryGetValue(e.entityId, out Record r) && (r.Blast += strength) >= Settings.BossesArmour)
                {
                    e.Buffs.AddBuff(Broken);
                    foreach (EntityPlayer p in e.world.GetPlayers())
                        if (p != null && (p.position - e.position).magnitude < 80f) GameManager.ShowTooltipMP(p, Loc.Get("attritionBossArmour", "The Warden's armour is broken."));
                }
                return strength;
            }
            Entity from = e.world.GetEntity(s.getEntityId());
            if (from == null) return strength;
            Vector3 to = from.position - e.position;
            to.y = 0f;
            Vector3 face = e.GetForwardVector();
            face.y = 0f;
            return Vector3.Angle(face, to) < 75f ? Mathf.Max(1, Mathf.RoundToInt(strength * 0.15f)) : strength;
        }

        // ---- Save ----

        public static XElement Save()
        {
            XElement el = List();
            BossWilds.SaveMoon(el);
            return el;
        }

        private static XElement List() => new XElement("Bosses", new XAttribute("kinds", BossPlaces.Kinds), new XAttribute("places", 1), All.Where(r => !r.Test && !r.Moon && !r.Sent).Select(r => new XElement("B",
            new XAttribute("id", r.Id), new XAttribute("kind", (int)r.Kind), new XAttribute("home", r.Home),
            new XAttribute("x", r.Pos.x.ToString("0", CultureInfo.InvariantCulture)), new XAttribute("z", r.Pos.z.ToString("0", CultureInfo.InvariantCulture)),
            new XAttribute("health", r.Health), r.Roams ? new XAttribute("roams", 1) : null, r.City ? new XAttribute("city", 1) : null, r.Dead ? new XAttribute("dead", 1) : null, r.Old ? new XAttribute("old", 1) : null,
            r.Noted ? new XAttribute("nx", r.NotePos.x.ToString("0", CultureInfo.InvariantCulture)) : null, r.Noted ? new XAttribute("nz", r.NotePos.z.ToString("0", CultureInfo.InvariantCulture)) : null,
            r.Marked ? new XAttribute("mx", r.MarkPos.x.ToString("0", CultureInfo.InvariantCulture)) : null, r.Marked ? new XAttribute("mz", r.MarkPos.z.ToString("0", CultureInfo.InvariantCulture)) : null)));

        /// <summary>They were dealt again on loading: to be saved, so it happens once.</summary>
        public static bool Dealt { get; private set; }

        /// <summary>After the towns are known. el null: a world that hasn't got its bosses yet.</summary>
        public static void Load(XElement el)
        {
            Clear();
            BossWilds.LoadMoon(el);
            if (el == null)
            {
                if (!Settings.Bosses || !Settings.Hive) return;
                Populate();
                BossWilds.Populate(All);
                return;
            }
            foreach (XElement b in el.Elements("B").Where(b => (int)b.Attribute("kind") < ClassNames.Length))
                All.Add(new Record
                {
                    Id = (int)b.Attribute("id"), Kind = (BossKind)(int)b.Attribute("kind"), Home = (long)b.Attribute("home"),
                    Pos = new Vector3((float)b.Attribute("x"), 0f, (float)b.Attribute("z")), Health = (float?)b.Attribute("health") ?? 1f,
                    Roams = b.Attribute("roams") != null, City = b.Attribute("city") != null, Dead = b.Attribute("dead") != null, Old = b.Attribute("old") != null,
                    Noted = b.Attribute("nx") != null, NotePos = new Vector3((float?)b.Attribute("nx") ?? 0f, 0f, (float?)b.Attribute("nz") ?? 0f),
                    Marked = b.Attribute("mx") != null, MarkPos = new Vector3((float?)b.Attribute("mx") ?? 0f, 0f, (float?)b.Attribute("mz") ?? 0f),
                });
            if (Settings.Bosses && Settings.Hive && BossWilds.Populate(All)) Dealt = true;
            if (((int?)el.Attribute("kinds") ?? 3) >= BossPlaces.Kinds && el.Attribute("places") != null) return;
            Deal(); // from before there were as many kinds, or before they had places of their own
            Dealt = true;
            Log.Out($"[Attrition] Bosses: {BossPlaces.Kinds} kinds, each where it suits; those nobody has hurt were dealt again");
        }

        /// <summary>One to try, near this player: for the console. It isn't saved and changes no town.</summary>
        public static bool Try(World w, EntityPlayer p, BossKind kind)
        {
            Vector3 ahead = p.GetForwardVector();
            ahead.y = 0f;
            var r = new Record { Id = 1000 + All.Count, Kind = kind, Roams = true, Test = true, Pos = p.position + ahead.normalized * 30f, Home = Population.KeyAt(p.position) };
            for (int i = 0; i < 10 && r.EntityId == -1; i++) Spawn(w, r);
            if (r.EntityId == -1) return false;
            All.Add(r);
            return true;
        }

        public static void Clear() { BossWilds.Clear(); BossMap.Clear(); BossMight.Clear(); BossShots.Clear(); BossTraders.Clear(); Dealt = false; All.Clear(); live.Clear(); warned.Clear(); timer = 0f; }

        public static IEnumerable<string> Report(EntityPlayer p)
        {
            yield return $"Bosses: {All.Count(r => !r.Dead)} alive, {All.Count(r => r.Dead && !r.Test && !r.Old)} dead";
            foreach (Record r in All.Where(r => !r.Dead).OrderBy(r => p != null ? (r.Pos - p.position).sqrMagnitude : r.Id))
                yield return $"  #{r.Id} {r.Kind}{(r.Test ? ", test" : r.Moon ? ", blood moon" : r.Sent ? $", sent for {r.Cause}" : r.Wild ? ", wild" : r.Roams ? ", roaming" : r.City ? ", city" : ", town")} at {r.Pos.x:0},{r.Pos.z:0}" +
                    (p != null ? $", {new Vector2(r.Pos.x - p.position.x, r.Pos.z - p.position.z).magnitude:0} m {MovingHerds.Direction(r.Pos - p.position)}" : "") +
                    $", health {r.Health * 100f:0}%{(r.EntityId != -1 ? ", in the world" : "")}";
        }
    }

    [HarmonyPatch(typeof(EntityHuman), nameof(EntityHuman.DamageEntity))]
    public static class Patch_BossArmour
    {
        public static void Prefix(EntityHuman __instance, DamageSource _damageSource, ref int _strength) =>
            _strength = Bosses.Armour(__instance, _damageSource, _strength);
    }

    [HarmonyPatch(typeof(EntityAlive), nameof(EntityAlive.SetAttackTarget))]
    public static class Patch_BossKeeps
    {
        public static bool Prefix(EntityAlive __instance, EntityAlive _attackTarget) => _attackTarget != null || __instance.isEntityRemote || !Bosses.Holds(__instance);
    }

    /// <summary>The game only comes here with a hit another player's game has sent.</summary>
    [HarmonyPatch(typeof(EntityAlive), nameof(EntityAlive.ProcessDamageResponse))]
    public static class Patch_BossSharedLimit
    {
        public static void Prefix(EntityAlive __instance, ref DamageResponse _dmResponse)
        {
            if (!__instance.isEntityRemote && !__instance.world.IsRemote()) Bosses.FromAfar(__instance, ref _dmResponse);
        }
    }

    [HarmonyPatch(typeof(EntityHuman), nameof(EntityHuman.OnEntityDeath))]
    public static class Patch_BossFed
    {
        public static void Postfix(EntityHuman __instance)
        {
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) Bosses.Died(__instance);
        }
    }

    /// <summary>The game's boss bar makes a boss without a target attack again every 5 s. Ours has to find you.</summary>
    [HarmonyPatch(typeof(BossGroup), nameof(BossGroup.HandleAttackTrigger))]
    public static class Patch_BossBarOnly
    {
        public static bool Prefix(BossGroup __instance) => !Bosses.Is(__instance.BossEntity);
    }

    /// <summary>Console: atboss, atboss spawn (kind)</summary>
    public class ConsoleCmdAtBoss : ConsoleCmdAbstract
    {
        public override string[] getCommands() => new[] { "atboss" };
        public override string getDescription() => "Attrition: list the living bosses, nearest first; atboss spawn <kind> puts one near you to try; atboss note; atboss moon; atboss provoke <why>";
        public override string getHelp() => "atboss: list the living bosses, nearest first\natboss note: drops a boss note at your feet\natboss moon: sends out the Red Harvest without waiting for a blood moon, or calls it back\natboss provoke <why>: puts your tally for that at its limit (Hunting, Logging, Mining, Burning, Gunfire)\natboss spawn <kind>: one near you, not saved. Kinds: " + string.Join(", ", System.Enum.GetNames(typeof(BossKind)));

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            var c = SingletonMonoBehaviour<SdtdConsole>.Instance;
            World w = GameManager.Instance?.World;
            if (w == null || !Registry.Loaded) { c.Output("No world loaded here. Run this on the server."); return; }
            EntityPlayer p = _senderInfo.RemoteClientInfo != null
                ? w.GetEntity(_senderInfo.RemoteClientInfo.entityId) as EntityPlayer
                : w.GetPrimaryPlayer();
            if (_params.Count > 0 && _params[0].Equals("spawn", System.StringComparison.OrdinalIgnoreCase))
            {
                if (p == null) { c.Output("Only for a player in the world."); return; }
                if (_params.Count < 2 || int.TryParse(_params[1], out int _) || !System.Enum.TryParse(_params[1], true, out BossKind kind)) { c.Output(getHelp()); return; }
                if (!Settings.Bosses) { c.Output("Bosses are off in settings.xml."); return; }
                c.Output(Bosses.Try(w, p, kind) ? $"A {kind} is near you." : "No room for one here. Try somewhere more open.");
                return;
            }
            if (_params.Count > 0 && _params[0].Equals("note", System.StringComparison.OrdinalIgnoreCase))
            {
                ItemValue v = p != null ? BossNotes.Write(p) : null;
                if (v != null) GameManager.Instance.ItemDropServer(new ItemStack(v, 1), p.position + Vector3.up, Vector3.zero);
                c.Output(v != null ? "A note is at your feet." : "No living boss to write about, or notes are off in settings.xml.");
                return;
            }
            if (_params.Count > 0 && _params[0].Equals("moon", System.StringComparison.OrdinalIgnoreCase)) { c.Output(BossWilds.Force()); return; }
            if (_params.Count > 1 && _params[0].Equals("provoke", System.StringComparison.OrdinalIgnoreCase))
            {
                c.Output(p == null ? "Only for a player in the world." : !Settings.Provoked ? "Provoked is off in settings.xml." : Provoked.Force(w, p, _params[1]));
                return;
            }
            foreach (string line in Bosses.Report(p)) c.Output(line);
            if (p != null && Settings.Provoked)
            {
                c.Output("What you've done that something might come for:");
                foreach (string line in Provoked.Report(w, p)) c.Output(line);
            }
        }
    }
}
