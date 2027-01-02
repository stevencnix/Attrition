using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Bosses that come for you because of what you did. Every player has a tally for each of these, counted over
    /// the last few game days (settings.xml, Provoked):
    ///   Hunting: animals killed, not zombie ones. The Minotaur comes.
    ///   Logging: trees felled. The Hollow comes.
    ///   Mining:  blocks dug out underground. The Buried comes up through your tunnels.
    ///   Burning: zombies killed by fire. The Ashen rises from the ash.
    ///   Rotting: bodies lying around a base, as they lie now, not counted over days. The Matron comes to raise them.
    ///   Gunfire: seconds of gunfire in one town. The Caller answers.
    /// You're told at half the limit, told plainly with the numbers at 80%, and at the limit the boss sets out
    /// from a few hundred metres off: you hear from where and how far. It doesn't set out sooner than graceMinutes
    /// after the plain warning, and walks to you, so there are minutes between each warning and the fight.
    /// Afterwards that tally starts again from nothing, and nothing more comes for it until the next
    /// blood moon (untilMoon), or for cooldownDays if that's off or there are no blood moons.
    /// A sent boss is a Bosses.Record with Sent set; it isn't saved, and gives up after a day or if you die.
    /// Server side.
    /// </summary>
    public static class Provoked
    {
        public enum Why { Hunting, Logging, Mining, Burning, Rotting, Gunfire }

        public class Rule { public BossKind Kind; public bool On = true; public float Limit, Days; }

        /// <summary>Settings fills these from settings.xml.</summary>
        public static readonly Dictionary<Why, Rule> Rules = new Dictionary<Why, Rule>
        {
            [Why.Hunting] = new Rule { Kind = BossKind.Minotaur, Limit = 6, Days = 2 },
            [Why.Logging] = new Rule { Kind = BossKind.Hollow, Limit = 60, Days = 2 },
            [Why.Mining] = new Rule { Kind = BossKind.Buried, Limit = 400, Days = 2 },
            [Why.Burning] = new Rule { Kind = BossKind.Ashen, Limit = 20, Days = 2 },
            [Why.Rotting] = new Rule { Kind = BossKind.Matron, Limit = 15, Days = 0 },
            [Why.Gunfire] = new Rule { Kind = BossKind.Caller, Limit = 75, Days = 0.25f },
        };

        private const float StartFrom = 400f, StopAt = 30f, Pace = 1.5f, BaseReach = 40f;
        public const float SpawnWithin = 35f, GoneBeyond = 200f; // nearer than others come out, and it doesn't lose you as easily
        private const ulong Hour = 1000, Day = 24000;

        private class Bucket { public ulong Hour; public int Town; public float N; }
        private class Tally
        {
            public readonly List<Bucket> Seen = new List<Bucket>();
            public int Stage;          // 0, 1 told, 2 told plainly, 3 sent
            public float PlainAt;      // when it was told plainly (real time)
            public ulong CoolUntil;    // world time
        }
        private static readonly Dictionary<string, Dictionary<Why, Tally>> tallies = new Dictionary<string, Dictionary<Why, Tally>>();
        private static readonly Dictionary<int, float> lastShot = new Dictionary<int, float>();
        private static float timer;

        private static Tally Of(string id, Why why)
        {
            if (!tallies.TryGetValue(id, out var all)) tallies[id] = all = new Dictionary<Why, Tally>();
            if (!all.TryGetValue(why, out Tally t)) all[why] = t = new Tally();
            return t;
        }

        private static bool Active => Settings.Bosses && Settings.Provoked && Registry.Loaded;

        private const ulong NextMoon = ulong.MaxValue; // CoolUntil: until Rested
        private static bool ToMoon => Settings.ProvokedUntilMoon && AIDirectorBloodMoonComponent.BloodMoonFrequency > 0;
        private static bool Resting(World w, Tally t) => t.CoolUntil == NextMoon ? ToMoon : w.worldTime < t.CoolUntil;

        /// <summary>A blood moon has begun: every one of them can be provoked again.</summary>
        public static void Rested()
        {
            if (!Settings.ProvokedUntilMoon) return;
            foreach (var all in tallies.Values) foreach (Tally t in all.Values) t.CoolUntil = 0;
        }

        // ---- What players do ----

        /// <summary>Server: one more of this for that player.</summary>
        public static void Add(EntityPlayer p, Why why, float n = 1f, int town = 0)
        {
            if (!Active || p == null || !Rules[why].On) return;
            World w = p.world;
            Tally t = Of(Registry.PlayerId(p), why);
            if (Resting(w, t) || t.Stage == 3) return; // resting, or it's already on its way
            ulong hour = w.worldTime / Hour;
            Bucket b = t.Seen.LastOrDefault();
            if (b == null || b.Hour != hour || b.Town != town) t.Seen.Add(b = new Bucket { Hour = hour, Town = town });
            b.N += n;
        }

        /// <summary>Server, from ModEvents.EntityKilled: animals hunted, zombies burned.</summary>
        public static void OnKilled(ref ModEvents.SEntityKilledData data)
        {
            if (!Active || !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer || !(data.KilledEntitiy is EntityAlive e) || Bosses.Is(e)) return;
            EntityPlayer by = data.KillingEntity as EntityPlayer;
            if (e.HasAnyTags(animal) && !e.HasAnyTags(zombie))
            {
                if (by != null) Add(by, Why.Hunting);
                return;
            }
            if (!Zones.IsZombie(e) || !Burning(e)) return;
            if (by == null) by = Nearest(e.world, e.position, 40f);
            if (by != null) Add(by, Why.Burning);
        }

        private static readonly FastTags<TagGroup.Global> animal = FastTags<TagGroup.Global>.Parse("animal"), zombie = FastTags<TagGroup.Global>.Parse("zombie");
        private static readonly string[] fires = { "buffBurningZombie", "buffBurningMolotov", "buffBurningFlamingArrow", "buffBurningElement", "buffBurningEnvironment" };
        /// <summary>Its last hit was fire. Its buffs are gone by now, so they only count if they're still there.</summary>
        private static bool Burning(EntityAlive e) => e.lastDamageResponse.Source?.GetDamageType() == EnumDamageTypes.Heat || e.Buffs != null && fires.Any(e.Buffs.HasBuff);

        /// <summary>Server: a block has gone. A tree felled, or ground dug out under the surface, by whoever is next to it.</summary>
        public static void Removed(WorldBase world, Vector3i pos, BlockValue bv)
        {
            if (!Active || bv.ischild || !(world is World w) || !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            Block b = bv.Block;
            if (b is BlockModelTree && !b.GetBlockName().Contains("Planted") && !b.GetBlockName().Contains("Helper"))
            {
                EntityPlayer p = Nearest(w, pos.ToVector3Center(), 12f);
                if (p != null) Add(p, Why.Logging);
                return;
            }
            if (b.shape == null || !b.shape.IsTerrain() || pos.y > w.GetHeight(pos.x, pos.z) - 4) return;
            EntityPlayer digger = Nearest(w, pos.ToVector3Center(), 8f);
            if (digger != null && digger.position.y < pos.y + 4f) Add(digger, Why.Mining);
        }

        /// <summary>Server: a player made a loud sound. Gunfire in a town counts, a second at a time.</summary>
        public static void Noise(EntityPlayer p, Vector3 at, float volume)
        {
            if (!Active || p == null || volume < 35f || volume >= 120f) return; // guns, not tools or explosions
            if (lastShot.TryGetValue(p.entityId, out float t) && Time.time - t < 1f) return;
            lastShot[p.entityId] = Time.time;
            Hive.Town town = Hive.At(at);
            if (town != null && town.Real) Add(p, Why.Gunfire, 1f, town.Id + 1);
        }

        private static EntityPlayer Nearest(World w, Vector3 at, float within)
        {
            EntityPlayer best = null;
            float bd = within * within;
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (p == null || !p.Spawned || p.IsDead()) continue;
                float d = (p.position - at).sqrMagnitude;
                if (d <= bd) { bd = d; best = p; }
            }
            return best;
        }

        // ---- How far along each is ----

        /// <summary>How much of it this player has done in its window (bodies: lying around their base now).</summary>
        private static float Count(World w, EntityPlayer p, Why why, Tally t)
        {
            Rule rule = Rules[why];
            if (why == Why.Rotting) return BodiesAtBase(w, p);
            ulong from = w.worldTime > (ulong)(rule.Days * Day) ? (w.worldTime - (ulong)(rule.Days * Day)) / Hour : 0;
            t.Seen.RemoveAll(b => b.Hour < from);
            if (why != Why.Gunfire) return t.Seen.Sum(b => b.N);
            Hive.Town town = Hive.At(p.position);
            int here = town != null ? town.Id + 1 : 0;
            return here == 0 ? 0f : t.Seen.Where(b => b.Town == here).Sum(b => b.N);
        }

        /// <summary>Bodies within reach of the base this player is at, or 0 away from one.</summary>
        private static float BodiesAtBase(World w, EntityPlayer p)
        {
            if (!Settings.Bodies) return 0f;
            int half = GameStats.GetInt(EnumGameStats.LandClaimSize) / 2;
            foreach (Vector3i c in CampBase.HomeClaims())
            {
                Vector3 at = c.ToVector3Center();
                if (new Vector2(p.position.x - at.x, p.position.z - at.z).magnitude > half + 60f) continue;
                return Settings.BodiesCorpses ? Corpses.Near(w, at, half + BaseReach) : Fresh(w, at);
            }
            return 0f;
        }

        /// <summary>With corpses off, bodies are only a count for each 80 m area.</summary>
        private static float Fresh(World w, Vector3 at)
        {
            Bodies.Get(w, Population.AreaAt(w, at), out int fresh, out int rotting);
            return fresh + rotting;
        }

        // ---- Every few seconds ----

        public static void Tick(World w, float dt)
        {
            if (!Active) return;
            timer += dt;
            if (timer < 5f) return;
            timer = 0f;
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (p == null || !p.Spawned || p.IsDead()) continue;
                string id = Registry.PlayerId(p);
                foreach (var rule in Rules)
                {
                    if (!rule.Value.On) continue;
                    Tally t = Of(id, rule.Key);
                    if (t.Stage == 3 || Resting(w, t)) continue;
                    float n = Count(w, p, rule.Key, t), of = rule.Value.Limit;
                    // Falling back below it re-arms a warning, with room so it isn't said again for every one.
                    if (t.Stage >= 2 && n < of * 0.7f) t.Stage = 1;
                    if (t.Stage >= 1 && n < of * 0.4f) t.Stage = 0;
                    if (t.Stage < 1 && n >= of * 0.5f) { t.Stage = 1; Tell(p, Loc.Get("attritionProvoked" + rule.Key + "1", Hints[rule.Key][0])); }
                    if (t.Stage < 2 && n >= of * 0.8f)
                    {
                        t.Stage = 2;
                        t.PlainAt = Time.time;
                        Tell(p, Loc.Format("attritionProvoked" + rule.Key + "2", Hints[rule.Key][1], Mathf.FloorToInt(n), Days(rule.Value.Days), Mathf.CeilToInt(of)));
                    }
                    if (t.Stage == 2 && n >= of && Time.time - t.PlainAt >= Settings.ProvokedGraceMinutes * 60f && Send(w, p, rule.Key, rule.Value)) t.Stage = 3;
                }
            }
        }

        private static string Days(float d) => d >= 1f ? (Mathf.Approximately(d, 1f) ? "a day" : $"{d:0.#} days") : $"{d * 24f:0} hours";

        private static void Tell(EntityPlayer p, string text)
        {
            GameManager.ShowTooltipMP(p, text);
            Team.Chat(p, "[ff9040]" + text + "[-]");
            Log.Out($"[Attrition] Provoked, to {p.EntityName}: {text}");
        }

        /// <summary>It sets out for them. False if it can't yet: one is already after them, or too many are out.</summary>
        private static bool Send(World w, EntityPlayer p, Why why, Rule rule)
        {
            List<Bosses.Record> sent = Bosses.All.Where(r => r.Sent && !r.Dead).ToList();
            if (sent.Any(r => r.For == p.entityId) || sent.Count >= Settings.ProvokedMost) return false;
            Vector3 from = p.position + Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * StartFrom;
            var rec = new Bosses.Record
            {
                Id = Bosses.All.Count == 0 ? 1 : Bosses.All.Max(r => r.Id) + 1, Kind = rule.Kind, Sent = true, For = p.entityId, Cause = why,
                Pos = from, Home = Population.KeyAt(from), GiveUpAt = w.worldTime + Day,
            };
            Bosses.All.Add(rec);
            Vector3 to = from - p.position;
            to.y = 0f;
            Tell(p, Loc.Format("attritionProvoked" + why + "3", Hints[why][2], Bosses.Name(rule.Kind), MovingHerds.Direction(to), Mathf.RoundToInt(to.magnitude / 50f) * 50));
            GameManager.ShowTooltipMP(p, Bosses.Hint(rule.Kind));
            Log.Out($"[Attrition] Provoked: the {rule.Kind} is sent for {p.EntityName} ({why}), from {from.x:0},{from.z:0}");
            return true;
        }

        // ---- A sent one ----

        /// <summary>Out of sight it walks to them. False when it's over: they're gone or dead, or it has given up.</summary>
        public static bool Walk(World w, Bosses.Record r, float step)
        {
            if (!(w.GetEntity(r.For) is EntityPlayer p) || p.IsDead() || w.worldTime > r.GiveUpAt)
            {
                if (w.GetEntity(r.For) is EntityPlayer q && q.Spawned)
                    Tell(q, Loc.Format("attritionProvokedLost", "{0} has lost your trail, for now.", Bosses.Name(r)));
                return false;
            }
            Vector3 to = p.position - r.Pos;
            to.y = 0f;
            float d = to.magnitude;
            if (d > StopAt) r.Pos += to / d * Mathf.Min(d - StopAt, Pace * step);
            return true;
        }

        /// <summary>In the world it knows where they are and comes straight for them, and the Minotaur calls in the wolves.</summary>
        public static void Chase(World w, Bosses.Record r, EntityAlive e, EntityPlayer prey, float now)
        {
            e.ResetDespawnTime(); // the game lets go of what's 80 m from everyone; this one isn't lost, it's coming
            if (prey == null && now >= r.NextTrail && w.GetEntity(r.For) is EntityPlayer p && p.Spawned && !p.IsDead())
            {
                r.NextTrail = now + 3f;
                if ((p.position - e.position).magnitude < 90f) e.SetAttackTarget(p, 1200);
                else e.SetInvestigatePosition(p.position, 600, false);
            }
            if (r.Kind != BossKind.Minotaur || prey == null || now < r.NextCall) return;
            r.NextCall = now + 40f;
            r.Young.RemoveAll(id => !(w.GetEntity(id) is EntityAlive a) || a.IsDead());
            if (r.Young.Count >= 4) return;
            e.PlayOneShot(e.GetSoundAlert());
            int wolf = EntityClass.FromString(r.Rage >= 2 ? "animalDireWolf" : "animalWolf");
            for (int i = 0; i < 2; i++)
            {
                if (!w.GetRandomSpawnPositionMinMaxToPosition(e.position, 8, 25, 25, true, out Vector3 at, -1, true, 20)) continue;
                if (!(EntityFactory.CreateEntity(wolf, at) is EntityAlive a)) continue;
                a.SetSpawnerSource(EnumSpawnerSource.Dynamic);
                w.SpawnEntityInWorld(a);
                a.SetAttackTarget(prey, 1200);
                r.Young.Add(a.entityId);
            }
            Tell(prey, Loc.Get("attritionProvokedWolves", "The Minotaur bellows, and the wolves answer."));
        }

        /// <summary>It's over, killed or gone: that tally starts again, and rests.</summary>
        public static void Over(World w, Bosses.Record r, bool killed)
        {
            string id = null;
            if (w.GetEntity(r.For) is EntityPlayer p)
            {
                id = Registry.PlayerId(p);
                if (killed) Tell(p, ToMoon ? Loc.Format("attritionProvokedDeadMoon", "{0} is dead. Nothing more will come for that until the next blood moon.", Bosses.Name(r)) : Loc.Format("attritionProvokedDead", "{0} is dead. Nothing more will come for that for {1} days.", Bosses.Name(r), Settings.ProvokedCooldownDays));
            }
            Bosses.All.Remove(r);
            if (r.Marked) BossMap.TellDead(r.Kind, r.MarkPos); // off everyone's map
            if (id == null) foreach (var kv in tallies) if (kv.Value.TryGetValue(r.Cause, out Tally s) && s.Stage == 3) { id = kv.Key; break; }
            if (id == null) return;
            Tally t = Of(id, r.Cause);
            t.Seen.Clear();
            t.Stage = 0;
            t.CoolUntil = ToMoon ? NextMoon : w.worldTime + (ulong)(Settings.ProvokedCooldownDays * Day);
        }

        // ---- What each says ----

        /// <summary>Told at half, told plainly at 80% ({0} so far, {1} the window, {2} the limit), and sent ({0} who, {1} from where, {2} metres).</summary>
        private static readonly Dictionary<Why, string[]> Hints = new Dictionary<Why, string[]>
        {
            [Why.Hunting] = new[] { "The woods have gone quiet. All this hunting has been noticed.",
                "Ease off the hunting: {0} animals in {1}. At {2}, something comes for you.",
                "{0} has your scent from all that hunting. It's coming from the {1}, about {2} m out." },
            [Why.Logging] = new[] { "The trees creak as you pass. All this felling has woken something.",
                "Ease off the logging: {0} trees in {1}. At {2}, the forest sends something for you.",
                "{0} has come for the logger. It's coming from the {1}, about {2} m out." },
            [Why.Mining] = new[] { "The ground hums under your feet. Something down there has felt the digging.",
                "Ease off the digging: {0} blocks dug in {1}. At {2}, something comes up for you.",
                "{0} is coming through the ground for you, from the {1}, about {2} m out. Get on rock or a floor." },
            [Why.Burning] = new[] { "The ash you leave behind is warm, and it stirs.",
                "Ease off the fire: {0} zombies burned in {1}. At {2}, something rises from the ash for you.",
                "{0} has risen from the ash you made. It's coming from the {1}, about {2} m out." },
            [Why.Rotting] = new[] { "The bodies around your base draw more than flies.",
                "Clear the bodies around your base: there are {0}. At {2}, something comes to raise them. Burn them or bury them.",
                "{0} smells the dead around your base. It's coming from the {1}, about {2} m out." },
            [Why.Gunfire] = new[] { "This town has heard a lot of gunfire. Something is listening.",
                "Ease off the guns in this town: {0} s of gunfire in {1}. At {2}, something answers.",
                "{0} answers the gunfire. It's coming from the {1}, about {2} m out, and it brings the streets." },
        };

        // ---- Saved ----

        public static XElement Save() => new XElement("Provoked", tallies.Select(kv => new XElement("P", new XAttribute("id", kv.Key),
            kv.Value.Where(t => t.Value.Seen.Count > 0 || t.Value.CoolUntil > 0).Select(t => new XElement("W",
                new XAttribute("w", (int)t.Key), new XAttribute("cool", t.Value.CoolUntil),
                new XAttribute("b", string.Join(";", t.Value.Seen.Select(b => $"{b.Hour}:{b.Town}:{b.N.ToString(CultureInfo.InvariantCulture)}"))))))));

        public static void Load(XElement el)
        {
            tallies.Clear();
            lastShot.Clear();
            timer = 0f;
            if (el == null) return;
            foreach (XElement p in el.Elements("P"))
                foreach (XElement x in p.Elements("W"))
                {
                    Tally t = Of((string)p.Attribute("id"), (Why)(int)x.Attribute("w"));
                    t.CoolUntil = (ulong?)x.Attribute("cool") ?? 0;
                    foreach (string s in ((string)x.Attribute("b") ?? "").Split(';'))
                    {
                        string[] f = s.Split(':');
                        if (f.Length == 3 && ulong.TryParse(f[0], out ulong h) && int.TryParse(f[1], out int town) && float.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float n))
                            t.Seen.Add(new Bucket { Hour = h, Town = town, N = n });
                    }
                }
        }

        /// <summary>For atboss: where each of this player's tallies stands.</summary>
        public static IEnumerable<string> Report(World w, EntityPlayer p)
        {
            if (p == null) yield break;
            string id = Registry.PlayerId(p);
            foreach (var rule in Rules)
            {
                Tally t = Of(id, rule.Key);
                string state = !rule.Value.On ? "off" : t.Stage == 3 ? "sent" : Resting(w, t) ? t.CoolUntil == NextMoon ? "resting until the next blood moon" : $"resting {(t.CoolUntil - w.worldTime) / (float)Day:0.0} days" : $"{Count(w, p, rule.Key, t):0} of {rule.Value.Limit:0}";
                yield return $"  {rule.Key} ({rule.Value.Kind}): {state}";
            }
        }

        /// <summary>Console: atboss provoke &lt;why&gt; puts that tally at its limit, the plain warning given long enough ago.</summary>
        public static string Force(World w, EntityPlayer p, string what)
        {
            if (!System.Enum.TryParse(what, true, out Why why)) return "Kinds: " + string.Join(", ", System.Enum.GetNames(typeof(Why)));
            if (why == Why.Rotting) return "Rotting counts the bodies around your base as they lie: leave some there.";
            Tally t = Of(Registry.PlayerId(p), why);
            t.CoolUntil = 0;
            if (t.Stage == 3) return "One is already on its way.";
            Add(p, why, Rules[why].Limit, why == Why.Gunfire && Hive.At(p.position) is Hive.Town town ? town.Id + 1 : 0);
            return $"{why} is at its limit: the warnings come within 5 s, and it sets out {Settings.ProvokedGraceMinutes:0.#} minutes after the plain one.";
        }
    }

    [HarmonyPatch(typeof(Block), nameof(Block.OnBlockRemoved))]
    public static class Patch_ProvokedRemoved
    {
        public static void Postfix(WorldBase _world, Vector3i _blockPos, BlockValue _blockValue) => Provoked.Removed(_world, _blockPos, _blockValue);
    }

    [HarmonyPatch(typeof(AIDirector), nameof(AIDirector.NotifyNoise))]
    public static class Patch_ProvokedNoise
    {
        public static void Postfix(Entity instigator, Vector3 position, string clipName, float volumeScale)
        {
            if (instigator is EntityPlayer p && SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer && AIDirectorData.FindNoise(clipName, out AIDirectorData.Noise noise))
                Provoked.Noise(p, position, noise.volume * volumeScale);
        }
    }

    /// <summary>The Minotaur is an animal: its hits come through here, not EntityHuman's.</summary>
    [HarmonyPatch(typeof(EntityAlive), nameof(EntityAlive.DamageEntity))]
    public static class Patch_BossArmourAnimal
    {
        public static void Prefix(EntityAlive __instance, DamageSource _damageSource, ref int _strength)
        {
            if (__instance is EntityEnemyAnimal) _strength = Bosses.Armour(__instance, _damageSource, _strength);
        }
    }
}
