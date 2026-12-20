using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    public enum Lesson { Guns, Melee, Stealth }

    /// <summary>
    /// Towns learn. Every town (districts that touch each other) has a hive that starts dumb and learns from
    /// each zombie killed there: how many (its stage, 0 Dumb to 4 Hive) and how (guns, melee, stealth). The
    /// nearest other town picks up a share (spread) and every other town a smaller one (word), and open
    /// country knows what the word is. Kills in a short time build pressure, which
    /// fades in minutes. Left alone, a town slowly forgets, down to half of the most it ever knew.
    /// A higher stage makes its zombies faster; other systems ask Stage and Skill.
    /// An existing save starts from the kills already made, estimated from how far each area near you has
    /// emptied and never more than the world's kill count. Server side, saved in Attrition_world.xml.
    /// </summary>
    public static class Hive
    {
        public class Town
        {
            public int Id;
            public long Anchor;                  // any district of it, to find it again after a load
            public readonly List<long> Districts = new List<long>();
            public Vector3 Center;
            public float Kills, Peak, Pressure;
            public readonly float[] Lessons = new float[3];
            public int Announced;
            public bool City;                    // has a downtown
            public bool Real => Districts.Count >= 8; // a town, not a lone farm or checkpoint
        }

        public const int Top = 4;
        private const float NeighbourWithin = 2000f, OutskirtsWithin = 400f, PressureHalfLife = 180f;
        private static readonly float[] SpeedFloor = { 0f, 0.15f, 0.35f, 0.6f, 0.85f };
        private static readonly int CountedKey = "attrition.hivecounted".GetHashCode();

        public static readonly List<Town> Towns = new List<Town>();
        private static readonly Dictionary<long, Town> byArea = new Dictionary<long, Town>(); // null = open country
        private static float seedBudget; // kills made before the hive existed, not yet placed
        private static float timer, saveTimer;
        private static int lastDay = -1;
        private static bool dirty;

        // ---- Towns ----

        private static Vector3 CenterOf(long key) =>
            new Vector3((int)(key >> 32) * 16 + 40f, 0f, (int)(uint)key * 16 + 40f);

        /// <summary>Group the county's districts into towns: those that touch, corners included.</summary>
        private static void Build()
        {
            Towns.Clear(); byArea.Clear();
            var left = new HashSet<long>(Registry.Districts.Keys);
            var queue = new Queue<long>();
            foreach (long start in Registry.Districts.Keys.OrderBy(k => k))
            {
                if (!left.Remove(start)) continue;
                var t = new Town { Id = Towns.Count + 1, Anchor = start };
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    long k = queue.Dequeue();
                    t.Districts.Add(k);
                    t.Center += CenterOf(k);
                    if (Registry.Districts[k] == Zone.Downtown) t.City = true;
                    int x = (int)(k >> 32), z = (int)(uint)k;
                    for (int dx = -5; dx <= 5; dx += 5)
                        for (int dz = -5; dz <= 5; dz += 5)
                        {
                            long n = Population.Key(x + dx, z + dz);
                            if (left.Remove(n)) queue.Enqueue(n);
                        }
                }
                t.Center /= t.Districts.Count;
                Towns.Add(t);
                foreach (long k in t.Districts) byArea[k] = t;
            }
        }

        /// <summary>The town here, or the one whose outskirts these are. Null in open country.</summary>
        public static Town At(Vector3 pos)
        {
            if (!Settings.Hive || Towns.Count == 0) return null;
            long key = Population.KeyAt(pos);
            if (byArea.TryGetValue(key, out Town t)) return t;
            Vector3 c = CenterOf(key);
            float best = OutskirtsWithin * OutskirtsWithin;
            foreach (Town o in Towns)
                foreach (long k in o.Districts)
                {
                    float d = (CenterOf(k) - c).sqrMagnitude;
                    if (d < best) { best = d; t = o; }
                }
            return byArea[key] = t;
        }

        /// <summary>The nearest other real town.</summary>
        public static Town Nearest(Town of, float within)
        {
            Town found = null;
            float best = within * within;
            foreach (Town o in Towns)
            {
                if (o == of || !o.Real) continue;
                float d = (o.Center - of.Center).sqrMagnitude;
                if (d < best) { best = d; found = o; }
            }
            return found;
        }

        // ---- What it knows ----

        /// <summary>0 Dumb, 1 Wary, 2 Cunning, 3 Coordinated, 4 Hive.</summary>
        public static int Stage(Town t) => StageOf(t == null ? Abroad : t.Kills, 1f);

        /// <summary>What zombies that belong to no town have heard of you.</summary>
        private static float Abroad => Settings.Hive ? Registry.ZombiesKilled * Settings.HiveWord : 0f;

        /// <summary>How well it knows this way of fighting, 0-4, never beyond its stage.</summary>
        public static int Skill(Town t, Lesson l) => t == null ? Stage(t) : Mathf.Min(Stage(t), StageOf(t.Lessons[(int)l], 0.4f));

        public static int Stage(Vector3 pos) => Stage(At(pos));
        public static int Skill(Vector3 pos, Lesson l) => Skill(At(pos), l);

        private static float Threshold(int stage) // first at HiveFirst, top at HiveTop, growing steps between
        {
            if (stage <= 0) return 0f;
            float f = (stage - 1) / (float)(Top - 1);
            return Mathf.Lerp(Settings.HiveFirst, Settings.HiveTop, Mathf.Pow(f, 1.3f));
        }

        private static int StageOf(float points, float scale)
        {
            for (int s = Top; s > 0; s--) if (points >= Threshold(s) * scale) return s;
            return 0;
        }

        public static void OnKilled(ref ModEvents.SEntityKilledData data)
        {
            if (!Settings.Hive || !Registry.Loaded || !(data.KilledEntitiy is EntityEnemy z) || !Zones.IsZombie(z)) return;
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            EntityPlayer p = data.KillingEntity as EntityPlayer;
            if (p == null && z.world.GetClosestPlayer(z.position, 60f, false) == null) return; // nobody's doing
            Town t = At(z.position);
            if (t == null) return;
            Lesson? how = p != null ? How(p) : (Lesson?)null;
            t.Pressure += 1f;
            Learn(t, 1f, how);
            Town n = Nearest(t, NeighbourWithin);
            foreach (Town o in Towns)
            {
                float share = o == n ? Mathf.Max(Settings.HiveSpread, Settings.HiveWord) : Settings.HiveWord;
                if (o != t && o.Real && share > 0f) Learn(o, share, how);
            }
        }

        private static Lesson? How(EntityPlayer p)
        {
            if (Stealth.Hidden(p)) return Lesson.Stealth;
            ItemClass held = p.inventory?.holdingItem;
            if (held == null) return null;
            if (held.HasAnyTags(rangedTag)) return Lesson.Guns;
            return held.HasAnyTags(meleeTag) ? Lesson.Melee : (Lesson?)null;
        }

        private static readonly FastTags<TagGroup.Global> rangedTag = FastTags<TagGroup.Global>.Parse("ranged");
        private static readonly FastTags<TagGroup.Global> meleeTag = FastTags<TagGroup.Global>.Parse("melee");

        private static void Learn(Town t, float points, Lesson? how)
        {
            t.Kills += points;
            t.Peak = Mathf.Max(t.Peak, t.Kills);
            if (how.HasValue) t.Lessons[(int)how.Value] += points;
            dirty = true;
            Announce(t);
        }

        /// <summary>Tell players in or near a town that it has moved up a stage (once per stage).</summary>
        private static void Announce(Town t)
        {
            int s = Stage(t);
            if (s <= t.Announced) return;
            t.Announced = s;
            World w = GameManager.Instance?.World;
            if (w == null) return;
            string[] text =
            {
                "", "The dead here are getting wary of you.", "The dead here are learning how you fight.",
                "The dead here have started working together.", "The dead here think as one. They know you."
            };
            foreach (EntityPlayer p in w.GetPlayers())
                if (p != null && At(p.position) == t) GameManager.ShowTooltipMP(p, Loc.Get("attritionHiveStage" + s, text[s]));
            if (Settings.Debug) Log.Out($"[Attrition] Hive: town {t.Id} is now stage {s} ({t.Kills:0} kills)");
        }

        /// <summary>Forget this many stages (a boss fell).</summary>
        public static void Drop(Town t, int stages)
        {
            if (t == null) return;
            float to = Threshold(Mathf.Max(0, Stage(t) - stages));
            float keep = t.Kills > 0f ? Mathf.Min(1f, to / t.Kills) : 1f;
            t.Kills *= keep; t.Peak = t.Kills;
            for (int i = 0; i < 3; i++) t.Lessons[i] *= keep;
            t.Announced = Stage(t);
            dirty = true;
        }

        public static void Set(Town t, int stage, Lesson? only)
        {
            t.Kills = t.Peak = Threshold(stage);
            for (int i = 0; i < 3; i++) t.Lessons[i] = only == null || (int)only.Value == i ? Threshold(stage) * 0.4f : 0f;
            t.Announced = Stage(t);
            dirty = true;
        }

        // ---- Time ----

        public static void Tick(World w, float dt)
        {
            if (!Settings.Hive || !Registry.Loaded) return;
            timer += dt;
            if (timer < 5f) return;
            float fade = Mathf.Pow(0.5f, timer / PressureHalfLife);
            saveTimer += timer;
            timer = 0f;
            foreach (Town t in Towns) t.Pressure = t.Pressure < 0.1f ? 0f : t.Pressure * fade;

            int day = GameUtils.WorldTimeToDays(w.worldTime);
            if (lastDay >= 0 && day > lastDay && Settings.HiveForget > 0f)
            {
                float keep = Mathf.Pow(1f - Settings.HiveForget, day - lastDay);
                foreach (Town t in Towns)
                {
                    if (t.Kills <= 0f || t.Pressure > 0f) continue;
                    float to = Mathf.Max(t.Peak * 0.5f, t.Kills * keep), k = to / t.Kills;
                    if (k >= 1f) continue;
                    t.Kills = to;
                    for (int i = 0; i < 3; i++) t.Lessons[i] *= k;
                    dirty = true;
                }
            }
            lastDay = day;

            if (seedBudget > 0f) Seed(w);
            if (dirty && saveTimer >= 300f) { saveTimer = 0f; dirty = false; Registry.Save(); }
        }

        /// <summary>A save from before the hive: each area counts its missing zombies once, as you come near it.</summary>
        private static void Seed(World w)
        {
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (p == null || !p.Spawned) continue;
                foreach (ChunkAreaBiomeSpawnData sd in Population.AreasNear(w, p.position, 200f))
                {
                    if (sd?.chunk == null || Population.HasFlag(sd, CountedKey)) continue;
                    if (!byArea.TryGetValue(Population.KeyOf(sd), out Town t) || t == null) continue;
                    Population.EnsureInit(w, sd);
                    float gone = Mathf.Min(seedBudget, Population.Initial(w, sd) - Population.Remaining(w, sd));
                    Population.SetFlag(sd, CountedKey);
                    if (gone <= 0f) continue;
                    seedBudget -= gone;
                    t.Kills += gone;
                    t.Peak = Mathf.Max(t.Peak, t.Kills);
                    for (int i = 0; i < 3; i++) t.Lessons[i] += gone / 3f; // how isn't on record
                    dirty = true;
                    Announce(t);
                    if (seedBudget <= 0f) return;
                }
            }
        }

        // ---- Save ----

        public static XElement Save() => new XElement("Hive", new XAttribute("word", 1), new XAttribute("seed", Mathf.RoundToInt(seedBudget)),
            Towns.Where(t => t.Peak > 0f).Select(t => new XElement("T", new XAttribute("k", t.Anchor),
                new XAttribute("kills", t.Kills), new XAttribute("peak", t.Peak), new XAttribute("said", t.Announced),
                new XAttribute("guns", t.Lessons[0]), new XAttribute("melee", t.Lessons[1]), new XAttribute("stealth", t.Lessons[2]))));

        /// <summary>After the registry has its districts. el null = a world from before the hive (or a new one).</summary>
        public static void Load(XElement el)
        {
            timer = saveTimer = 0f; lastDay = -1; dirty = false;
            Build();
            seedBudget = el != null ? (float?)el.Attribute("seed") ?? 0f : Registry.ZombiesKilled;
            if (el != null) Read(el);
            if (el?.Attribute("word") != null) return;
            // Kills from before word got round: every town hears of them now, once.
            float heard = Registry.ZombiesKilled * Settings.HiveWord;
            if (heard <= 0f) return;
            foreach (Town t in Towns)
            {
                if (!t.Real) continue;
                t.Kills += heard;
                t.Peak = Mathf.Max(t.Peak, t.Kills);
                for (int i = 0; i < 3; i++) t.Lessons[i] += heard / 3f;
            }
            dirty = true;
            Log.Out($"[Attrition] Hive: word of {Registry.ZombiesKilled} kills has reached every town");
        }

        private static void Read(XElement el)
        {
            foreach (XElement e in el.Elements("T"))
            {
                if (!byArea.TryGetValue((long?)e.Attribute("k") ?? 0, out Town t) || t == null) continue;
                t.Kills += (float?)e.Attribute("kills") ?? 0f;
                t.Peak += (float?)e.Attribute("peak") ?? 0f;
                t.Announced = Mathf.Max(t.Announced, (int?)e.Attribute("said") ?? 0);
                t.Lessons[0] += (float?)e.Attribute("guns") ?? 0f;
                t.Lessons[1] += (float?)e.Attribute("melee") ?? 0f;
                t.Lessons[2] += (float?)e.Attribute("stealth") ?? 0f;
            }
        }

        public static void Clear() { Towns.Clear(); byArea.Clear(); seedBudget = 0f; }

        /// <summary>The least share of its run this zombie chases at.</summary>
        public static float Pace(EntityAlive z) => SpeedFloor[Stage(z.position)] * Settings.HiveSpeed;

        public static string Describe(Town t) =>
            $"{(t.City ? "City" : t.Real ? "Town" : "Site")} {t.Id} ({t.Districts.Count} districts, around {t.Center.x:0},{t.Center.z:0}): stage {Stage(t)} of {Top}, {t.Kills:0} kills learned; " +
            $"guns {Skill(t, Lesson.Guns)}, melee {Skill(t, Lesson.Melee)}, stealth {Skill(t, Lesson.Stealth)}; pressure {t.Pressure:0}";
    }

    /// <summary>A town that has learned chases faster, by day too. Blood moons keep their own speed.</summary>
    [HarmonyPatch(typeof(EntityHuman), nameof(EntityHuman.GetMoveSpeedAggro))]
    public static class Patch_HiveSpeed
    {
        public static void Postfix(EntityHuman __instance, ref float __result)
        {
            if (__instance.IsBloodMoon && !Bosses.Is(__instance) || __instance.isEntityRemote || !Zones.IsZombie(__instance)) return;
            float pace = Bosses.Is(__instance) ? 0.9f : Settings.Hive ? Hive.Pace(__instance) : 0f; // a boss runs, day or night
            if (pace < 0.95f && Piles.Rushes(__instance)) pace = 0.95f;
            if (pace <= 0f) return;
            float speed = Mathf.Lerp(__instance.moveSpeedAggro, __instance.moveSpeedAggroMax, pace);
            speed = EffectManager.GetValue(PassiveEffects.RunSpeed, null, speed, __instance);
            if (speed > __result) __result = speed;
        }
    }

    /// <summary>Console: athive [set stage [guns|melee|stealth]]</summary>
    public class ConsoleCmdAtHive : ConsoleCmdAbstract
    {
        public override string[] getCommands() => new[] { "athive" };
        public override string getDescription() => "Attrition: what the towns have learned (athive), or set the one you're in (athive set 0-4 [guns|melee|stealth])";

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            var c = SingletonMonoBehaviour<SdtdConsole>.Instance;
            World w = GameManager.Instance?.World;
            if (w == null || !Registry.Loaded) { c.Output("No world loaded here. Run this on the server."); return; }
            EntityPlayer p = _senderInfo.RemoteClientInfo != null
                ? w.GetEntity(_senderInfo.RemoteClientInfo.entityId) as EntityPlayer
                : w.GetPrimaryPlayer();
            Hive.Town here = p != null ? Hive.At(p.position) : null;
            if (_params.Count >= 2 && _params[0].Equals("set", StringComparison.OrdinalIgnoreCase))
            {
                if (here == null) { c.Output("You aren't in a town."); return; }
                if (!int.TryParse(_params[1], out int stage) || stage < 0 || stage > Hive.Top) { c.Output("Stage is 0 to 4."); return; }
                Lesson? only = null;
                if (_params.Count >= 3)
                {
                    if (!Enum.TryParse(_params[2], true, out Lesson l)) { c.Output("Lessons: guns, melee, stealth."); return; }
                    only = l;
                }
                Hive.Set(here, stage, only);
            }
            c.Output(here != null ? "Here: " + Hive.Describe(here) : $"You're in open country. The zombies here are at stage {Hive.Stage((Hive.Town)null)} of {Hive.Top}, from what they've heard.");
            foreach (Hive.Town t in Hive.Towns.Where(t => t != here && t.Kills > 0f).OrderByDescending(t => t.Kills).Take(10)) c.Output("  " + Hive.Describe(t));
        }
    }
}
