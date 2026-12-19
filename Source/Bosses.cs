using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>Saved by number: add new ones at the end.</summary>
    public enum BossKind { Warden, Caller, Stalker, Butcher, Matron, Furnace, Shade, Brood, Conductor, Quarryman }

    /// <summary>
    /// Bosses. Every real town and city has one that holds a district there, which can't be reclaimed while
    /// it lives; a few more roam from district to district with an escort. Like a revenant, a boss nobody is
    /// near is only a record (Attrition_world.xml); it's put in the world as you come close, with the health
    /// it had. Killed is dead for good, and the town it died in forgets two stages of what it learned.
    ///   Warden: armoured in front (85% off) until explosives break it. Get behind it.
    ///   Caller: keeps away from you and screams for the district every 20 s while it sees you.
    ///   Stalker: follows your trail, and twice in a fight it runs to heal. If it has nowhere to run, it stays.
    ///   The other seven are in BossMoves.
    /// BossPlaces deals the kinds out: each where it suits, every one before any comes twice.
    /// Server side, except what a hit does, which counts wherever the hit is worked out.
    /// </summary>
    public static class Bosses
    {
        public class Record
        {
            public int Id;
            public BossKind Kind;
            public bool Roams, City, Dead, Test; // Test: put there from the console, never saved
            public long Home;        // its district (a roamer's: where it's heading)
            public Vector3 Pos;
            public float Health = 1f;
            // Runtime
            public int EntityId = -1, BoostTries, Fled;
            public bool Ready, Bar, Walked;
            public float Full, NextCall, FleeUntil, NextTrail, Blast;
            public int Phase, Burst, Raised;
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
            foreach (Record r in All) if (!r.Dead && !r.Roams && r.Home == key) return true;
            return false;
        }

        public static string Name(Record r) => Localization.Get(ClassNames[(int)r.Kind]);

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

        /// <summary>Who is who and where, for those nobody has hurt yet. BossPlaces decides; a town's boss may move within it.</summary>
        private static void Deal()
        {
            var open = new Dictionary<BossPlaces.Spot, KeyValuePair<Record, long[]>>();
            foreach (Record r in All)
            {
                if (r.Dead || r.Health < 1f) continue;
                Hive.Town town = r.Roams ? null : Hive.Towns.FirstOrDefault(t => t.Districts.Contains(r.Home));
                long[] free = town == null ? new[] { r.Home } : town.Districts.Where(k => Registry.Districts.ContainsKey(k) && !Registry.Reclaimed.Contains(k)).ToArray();
                var spot = new BossPlaces.Spot { Roams = r.Roams, Now = Registry.Districts.TryGetValue(r.Home, out Zone z) ? z : Zone.Default };
                foreach (long k in free) if (Registry.Districts.TryGetValue(k, out Zone has)) spot.Can.Add(has);
                open[spot] = new KeyValuePair<Record, long[]>(r, free);
            }
            BossPlaces.Deal(open.Keys.ToList(), All.Where(r => r.Dead || r.Health < 1f).Select(r => r.Kind), new System.Random());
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

        private static bool Pick(Vector3 near, float within, out long key)
        {
            long[] can = Registry.Districts.Keys.Where(k => !Registry.Reclaimed.Contains(k) && (within == float.MaxValue || (Contracts.CenterOf(k) - near).magnitude < within)).ToArray();
            key = can.Length > 0 ? can[Random.Range(0, can.Length)] : 0;
            return can.Length > 0;
        }

        // ---- Every second ----

        public static void Tick(World w, float dt)
        {
            if (!Settings.Bosses || !Registry.Loaded) return;
            timer += dt;
            if (timer < 1f) return;
            float step = timer;
            timer = 0f;
            foreach (Record r in All)
            {
                if (r.Dead) continue;
                if (r.EntityId != -1) { Live(w, r); continue; }
                if (r.Health < 1f) r.Health = Mathf.Min(1f, r.Health + step / 1200f); // a full rest is 20 minutes
                if (r.Roams) Walk(r, step);
                EntityPlayer p = Closest(w, r.Pos, out float d);
                if (p == null) continue;
                if (d < WarnWithin) Warn(w, r);
                if (d < SpawnWithin && (w.aiDirector?.BloodMoonComponent == null || !w.aiDirector.BloodMoonComponent.BloodMoonActive)) Spawn(w, r);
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
                if (Pick(r.Pos, 800f, out long next) || Pick(r.Pos, float.MaxValue, out next)) r.Home = next;
                return;
            }
            r.Pos += to / d * Mathf.Min(d, RoamPace * step);
        }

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
                string hint = r.Kind switch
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
                    _ => Loc.Get("attritionBossHintQuarryman", "Bullets hardly mark it. Get in under the boulders and bring a pickaxe."),
                };
                GameManager.ShowTooltipMP(p, Loc.Format("attritionBossNear", "{0} is near, to the {1}. {2}", Name(r), MovingHerds.Direction(to), hint));
            }
        }

        private static void Spawn(World w, Record r)
        {
            int classId = EntityClass.FromString(ClassNames[(int)r.Kind]);
            if (!EntityClass.list.ContainsKey(classId)) return;
            Vector3 at = r.Pos;
            at.y = w.GetHeight(Mathf.FloorToInt(at.x), Mathf.FloorToInt(at.z)) + 1f;
            if (!w.IsChunkAreaLoaded(at)) return;
            if (!w.GetRandomSpawnPositionMinMaxToPosition(at, 0, 35, 35, true, out Vector3 pos, -1, true, 20)) return;
            if (!(EntityFactory.CreateEntity(classId, pos, new Vector3(0f, Random.Range(0f, 360f), 0f)) is EntityAlive e)) return;
            e.SetSpawnerSource(EnumSpawnerSource.Dynamic); // the record is the boss, not the chunk
            w.SpawnEntityInWorld(e);
            float more = Settings.BossesHealth * (r.City ? 1.6f : r.Roams ? 1.3f : 1f);
            r.Full = e.GetMaxHealth() * more;
            e.Buffs.SetCustomVar("attritionBossHP", more - 1f);
            e.Buffs.AddBuff(Buff);
            r.EntityId = e.entityId;
            r.Ready = r.Bar = false;
            r.BoostTries = r.Fled = 0;
            r.Blast = r.FleeUntil = r.NextMove = r.PhaseEnd = r.NextOverload = 0f;
            r.Phase = r.Raised = 0;
            r.Burst = Mathf.Clamp(Mathf.FloorToInt((1f - r.Health) * 4f), 0, 3); // what came out before doesn't come again
            r.FightAt = Time.time;
            r.Young.Clear();
            r.NextCall = Time.time + 6f;
            live[e.entityId] = r;
            ChunkAreaBiomeSpawnData sd = Population.AreaAt(w, pos);
            int escort = r.Roams && !r.Test && sd != null && Settings.Streets ? Streets.SendHerd(w, sd, pos, 8) : 0;
            if (Settings.Debug) Log.Out($"[Attrition] Boss {r.Id} {r.Kind} up at {pos.ToCultureInvariantString()}, {r.Full * r.Health:0} of {r.Full:0} health, escort {escort}");
        }

        private static void Live(World w, Record r)
        {
            if (!(w.GetEntity(r.EntityId) is EntityAlive e)) { Away(r); return; }
            if (e.IsDead()) { Killed(w, r, e); return; }
            if (!r.Ready)
            {
                if (e.GetMaxHealth() < r.Full - 1f && ++r.BoostTries <= 10) return; // its buff hasn't raised the maximum yet
                e.Health = Mathf.Max(1, Mathf.RoundToInt(e.GetMaxHealth() * r.Health));
                r.Ready = true;
            }
            r.Health = Mathf.Clamp01((float)e.Health / Mathf.Max(1, e.GetMaxHealth()));
            if (r.Roams) r.Pos = e.position;
            EntityPlayer p = Closest(w, e.position, out float d);
            if (p == null || d > GoneBeyond)
            {
                Away(r);
                w.RemoveEntity(e.entityId, EnumRemoveEntityReason.Despawned);
                return;
            }
            float now = Time.time;
            EntityPlayer prey = e.GetAttackTarget() as EntityPlayer;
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
            BossMoves.Tick(w, r, e, prey, now);
            if (r.Kind == BossKind.Stalker) Stalk(r, e, prey, p, d, now);
            else if (prey == null && !e.HasInvestigatePosition && Random.value < 0.04f) // paces its ground
            {
                Vector3 c = r.Roams ? e.position + (Contracts.CenterOf(r.Home) - e.position).normalized * 25f : r.Pos;
                e.SetInvestigatePosition(new Vector3(c.x + Random.Range(-15f, 15f), e.position.y, c.z + Random.Range(-15f, 15f)), 900, false);
            }
        }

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

        private static void Away(Record r)
        {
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
            Hive.Town t = Hive.At(e.position);
            Hive.Drop(t, 2);
            string text = t != null
                ? Loc.Format("attritionBossDeadTown", "{0} is dead, and it isn't coming back. The zombies here have lost their edge.", Name(r))
                : Loc.Format("attritionBossDead", "{0} is dead, and it isn't coming back.", Name(r));
            foreach (EntityPlayer p in w.GetPlayers())
                if (p != null && (p.position - e.position).magnitude < 200f) GameManager.ShowTooltipMP(p, text, "quest_master_complete");
            Log.Out($"[Attrition] Boss {r.Id} {r.Kind} killed");
            if (!r.Roams) Census.Check(w, Population.AreaAt(w, Contracts.CenterOf(r.Home))); // its district may be the last thing it held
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
            if (BossMoves.Think(task, r, e)) { skip = true; return true; }
            if (task.relocateTicks > 0 || task.entityTarget == null || task.isTargetToEat || !e.CanNavigatePath()) return true;
            Vector3 away = e.position - task.entityTarget.position;
            away.y = 0f;
            bool run = r.Kind == BossKind.Caller && away.magnitude < 16f || r.Kind == BossKind.Matron && away.magnitude < 12f || r.FleeUntil > Time.time;
            if (!run || away.sqrMagnitude < 0.01f) return true;
            away.Normalize();
            foreach (float turn in new[] { 0f, 35f, -35f, 70f, -70f })
                if (Tactics.Go(task, e.world, e.position + Quaternion.Euler(0f, turn, 0f) * away * (r.FleeUntil > 0f ? 14f : 7f), 40)) return true;
            return true; // cornered: it fights
        }

        /// <summary>What a hit does to a boss. Works by its class and buffs, so a client's own hits count too.</summary>
        public static int Armour(EntityAlive e, DamageSource s, int strength)
        {
            if (strength <= 0 || s == null || !Settings.Bosses || !KindOf(e, out BossKind kind)) return strength;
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

        public static XElement Save() => new XElement("Bosses", new XAttribute("kinds", ClassNames.Length), new XAttribute("places", 1), All.Where(r => !r.Test).Select(r => new XElement("B",
            new XAttribute("id", r.Id), new XAttribute("kind", (int)r.Kind), new XAttribute("home", r.Home),
            new XAttribute("x", r.Pos.x.ToString("0", CultureInfo.InvariantCulture)), new XAttribute("z", r.Pos.z.ToString("0", CultureInfo.InvariantCulture)),
            new XAttribute("health", r.Health), r.Roams ? new XAttribute("roams", 1) : null, r.City ? new XAttribute("city", 1) : null, r.Dead ? new XAttribute("dead", 1) : null)));

        /// <summary>They were dealt again on loading: to be saved, so it happens once.</summary>
        public static bool Dealt { get; private set; }

        /// <summary>After the towns are known. el null: a world that hasn't got its bosses yet.</summary>
        public static void Load(XElement el)
        {
            Clear();
            if (el == null) { if (Settings.Bosses && Settings.Hive) Populate(); return; }
            foreach (XElement b in el.Elements("B").Where(b => (int)b.Attribute("kind") < ClassNames.Length))
                All.Add(new Record
                {
                    Id = (int)b.Attribute("id"), Kind = (BossKind)(int)b.Attribute("kind"), Home = (long)b.Attribute("home"),
                    Pos = new Vector3((float)b.Attribute("x"), 0f, (float)b.Attribute("z")), Health = (float?)b.Attribute("health") ?? 1f,
                    Roams = b.Attribute("roams") != null, City = b.Attribute("city") != null, Dead = b.Attribute("dead") != null,
                });
            if (((int?)el.Attribute("kinds") ?? 3) >= ClassNames.Length && el.Attribute("places") != null) return;
            Deal(); // from before there were as many kinds, or before they had places of their own
            Dealt = true;
            Log.Out($"[Attrition] Bosses: {ClassNames.Length} kinds, each where it suits; those nobody has hurt were dealt again");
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

        public static void Clear() { Dealt = false; All.Clear(); live.Clear(); warned.Clear(); timer = 0f; }

        public static IEnumerable<string> Report(EntityPlayer p)
        {
            yield return $"Bosses: {All.Count(r => !r.Dead)} alive, {All.Count(r => r.Dead && !r.Test)} dead";
            foreach (Record r in All.Where(r => !r.Dead).OrderBy(r => p != null ? (r.Pos - p.position).sqrMagnitude : r.Id))
                yield return $"  #{r.Id} {r.Kind}{(r.Test ? ", test" : r.Roams ? ", roaming" : r.City ? ", city" : ", town")} at {r.Pos.x:0},{r.Pos.z:0}" +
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
        public override string getDescription() => "Attrition: list the living bosses, nearest first; atboss spawn <kind> puts one near you to try";
        public override string getHelp() => "atboss: list the living bosses, nearest first\natboss spawn <kind>: one near you, not saved. Kinds: " + string.Join(", ", System.Enum.GetNames(typeof(BossKind)));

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
            foreach (string line in Bosses.Report(p)) c.Output(line);
        }
    }
}
