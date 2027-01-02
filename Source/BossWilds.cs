using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// The six that belong to no town. One lives deep in each biome, away from every district, and once dead
    /// is gone until the next blood moon. The Red Harvest is out there only on a blood moon, from the second on: it doesn't come
    /// to you, it's on everyone's map, and killing it ends the night. Bosses calls this.
    ///   Hollow (pine forest): roots take hold where you stood. Keep moving. Axes and fire hurt it most.
    ///   Ashen (burnt forest): blinds with ash, and twice falls to heaps. Break the one that glows before it rises.
    ///   Buried (desert): comes at you under the sand. It can't on rock, road or floors, and an explosion throws it up.
    ///   Rime (snow): its ice turns most of what hits it, and freezes you. Fire melts it, for a while.
    ///   Halflife (wasteland): leaves pools that burn you and heal it. Draw it off them.
    ///   Harvest (blood moon): feeds on zombies that die near it, and is hard to hurt in a crowd.
    /// Server side but for Hurt, and the pools, which each game draws for itself.
    /// </summary>
    public static class BossWilds
    {
        public const string Under = "buffAttritionBossUnder", Iced = "buffAttritionBossIced";
        private const string Heap = "attritionAshHeap", LiveHeap = "attritionAshHeapLive";
        private static readonly FastTags<TagGroup.Global> axes = FastTags<TagGroup.Global>.Parse("axe,chainsaw");
        private static readonly FastTags<TagGroup.Global> ranged = FastTags<TagGroup.Global>.Parse("ranged");
        private static readonly List<Entity> near = new List<Entity>();

        private class Pool { public Vector3 Pos; public float Until; }
        private static readonly List<Pool> pools = new List<Pool>();

        // ---- Where they live ----

        private static readonly Dictionary<BossKind, BiomeDefinition.BiomeType> homes = new Dictionary<BossKind, BiomeDefinition.BiomeType>
        {
            [BossKind.Hollow] = BiomeDefinition.BiomeType.PineForest,
            [BossKind.Ashen] = BiomeDefinition.BiomeType.burnt_forest,
            [BossKind.Buried] = BiomeDefinition.BiomeType.Desert,
            [BossKind.Rime] = BiomeDefinition.BiomeType.Snow,
            [BossKind.Halflife] = BiomeDefinition.BiomeType.Wasteland,
        };

        public static bool Is(BossKind kind) => homes.ContainsKey(kind);

        /// <summary>One for every biome the map has, if it hasn't got its own yet. True if any were added.</summary>
        public static bool Populate(List<Bosses.Record> all)
        {
            World w = GameManager.Instance?.World;
            IBiomeProvider biomes = w?.ChunkCache?.ChunkProvider?.GetBiomeProvider();
            if (!Settings.BossesWild || biomes == null) return false;
            bool added = false;
            foreach (var home in homes)
            {
                if (all.Any(r => r.Kind == home.Key && !r.Test && !r.Sent && !r.Old)) continue;
                if (!Place(w, biomes, home.Value, out Vector3 at)) continue;
                all.Add(new Bosses.Record { Id = Bosses.NextId(), Kind = home.Key, Pos = at });
                added = true;
                Log.Out($"[Attrition] Boss: the {home.Key} lives at {at.x:0},{at.z:0}");
            }
            return added;
        }

        /// <summary>Well inside the biome and far from any district; nearer if the map has no such place.</summary>
        private static bool Place(World w, IBiomeProvider biomes, BiomeDefinition.BiomeType type, out Vector3 at)
        {
            at = Vector3.zero;
            if (!w.GetWorldExtent(out Vector3i min, out Vector3i max)) return false;
            Vector3[] towns = Registry.Districts.Keys.Select(Contracts.CenterOf).ToArray();
            bool Inside(float x, float z) => biomes.GetBiomeAt(Mathf.FloorToInt(x), Mathf.FloorToInt(z))?.m_BiomeType == type;
            float best = -1f;
            for (int i = 0; i < 6000; i++)
            {
                float x = Random.Range(min.x + 200f, max.x - 200f), z = Random.Range(min.z + 200f, max.z - 200f);
                if (!Inside(x, z)) continue;
                float deep = 0f;
                foreach (float d in new[] { 60f, 120f, 200f })
                {
                    if (!Inside(x + d, z) || !Inside(x - d, z) || !Inside(x, z + d) || !Inside(x, z - d)) break;
                    deep = d;
                }
                float away = 400f;
                foreach (Vector3 t in towns) away = Mathf.Min(away, new Vector2(t.x - x, t.z - z).magnitude);
                float score = deep * 2f + away + Random.Range(0f, 150f); // not the same spot on every map
                if (score <= best) continue;
                best = score;
                at = new Vector3(x, 0f, z);
            }
            return best >= 0f;
        }

        /// <summary>A lake, or a cliff: try a little further on.</summary>
        public static void Shift(Bosses.Record r)
        {
            World w = GameManager.Instance.World;
            IBiomeProvider biomes = w.ChunkCache?.ChunkProvider?.GetBiomeProvider();
            for (int i = 0; i < 12 && biomes != null; i++)
            {
                Vector2 d = Random.insideUnitCircle.normalized * Random.Range(40f, 80f);
                if (biomes.GetBiomeAt(Mathf.FloorToInt(r.Pos.x + d.x), Mathf.FloorToInt(r.Pos.z + d.y))?.m_BiomeType != (r.Moon ? biomes.GetBiomeAt(Mathf.FloorToInt(r.Pos.x), Mathf.FloorToInt(r.Pos.z))?.m_BiomeType : homes[r.Kind])) continue;
                r.Pos += new Vector3(d.x, 0f, d.y);
                return;
            }
        }

        /// <summary>Come into its biome and you hear of it, and which way to look.</summary>
        public static void Rumour(World w, Bosses.Record r, Dictionary<long, float> told)
        {
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (!Alive(p)) continue;
                long key = ((long)p.entityId << 32) | (uint)(r.Id + 100000);
                if (told.TryGetValue(key, out float t) && Time.time - t < 3600f) continue;
                if (w.GetBiome(Mathf.FloorToInt(p.position.x), Mathf.FloorToInt(p.position.z))?.m_BiomeType != homes[r.Kind]) continue;
                told[key] = Time.time;
                Vector3 to = r.Pos - p.position;
                to.y = 0f;
                if (to.magnitude < 250f) continue; // Bosses warns from here on
                GameManager.ShowTooltipMP(p, Loc.Format("attritionBossRumour", "{0} hunts this land. Its tracks lead {1}, about {2} m.", Bosses.Name(r), MovingHerds.Direction(to), Mathf.RoundToInt(to.magnitude / 100f) * 100));
            }
        }

        // ---- The blood moon ----

        private static int moons, moonDay, moonDone;
        private static float moonDue;

        public static void SaveMoon(System.Xml.Linq.XElement el)
        {
            el.SetAttributeValue("moons", moons);
            el.SetAttributeValue("moonDay", moonDay);
            el.SetAttributeValue("moonDone", moonDone);
        }

        public static void LoadMoon(System.Xml.Linq.XElement el)
        {
            World w = GameManager.Instance?.World;
            int day = w != null ? GameUtils.WorldTimeToDays(w.worldTime) : 0;
            // A world from before this has had its first if it's old enough.
            moons = (int?)el?.Attribute("moons") ?? (AIDirectorBloodMoonComponent.BloodMoonFrequency > 0 && day > AIDirectorBloodMoonComponent.BloodMoonFrequency + 1 ? 1 : 0);
            moonDay = (int?)el?.Attribute("moonDay") ?? 0;
            moonDone = (int?)el?.Attribute("moonDone") ?? 0;
            moonDue = 0f;
        }

        private static bool forced;
        private static float nextWord;

        /// <summary>For the console: out now, or back.</summary>
        public static string Force()
        {
            if (!Settings.Bosses || !Settings.BossesMoon) return "Bosses, or the blood moon's, are off in settings.xml.";
            forced = !forced;
            return forced ? "The Red Harvest is on its way out. Look at your map in a few seconds." : "The Red Harvest is called back.";
        }

        /// <summary>It's somewhere out there for as long as the night lasts, and everyone can see where.</summary>
        public static void Moon(World w, List<Bosses.Record> all)
        {
            AIDirectorBloodMoonComponent bm = w.aiDirector?.BloodMoonComponent;
            Bosses.Record r = all.Find(x => x.Moon && !x.Dead);
            if (bm != null && bm.BloodMoonActive && bm.bmDay != moonDay)
            {
                moonDay = bm.bmDay;
                moons++;
                moonDue = 0f;
                Provoked.Rested();
                if (Bosses.Return() > 0)
                    foreach (EntityPlayer q in w.GetPlayers())
                        if (Alive(q)) GameManager.ShowTooltipMP(q, Loc.Get("attritionBossReturn", "The blood moon has raised the bosses you put down. They'll be out there when it's over."));
                Registry.Save();
            }
            bool night = bm != null && bm.BloodMoonActive && Settings.BossesMoon;
            if (!night && !forced)
            {
                if (r == null) return;
                Bosses.Leave(w, r);
                all.Remove(r);
                BossMap.Tell(false, r.Pos);
                foreach (EntityPlayer q in w.GetPlayers())
                    if (Alive(q)) GameManager.ShowTooltipMP(q, Loc.Get("attritionBossMoonGone", "The Red Harvest is gone with the night. It'll be back with the next blood moon."));
                Log.Out("[Attrition] The Red Harvest left with the blood moon");
                return;
            }
            if (!forced && (moons < 2 || moonDone == moonDay)) return;
            if (r != null)
            {
                if (Time.time < nextWord) return;
                nextWord = Time.time + 3f;
                BossMap.Tell(true, r.Pos); // for those who join late, too
                return;
            }
            if (moonDue <= 0f) { moonDue = Time.time + (forced ? 3f : 20f); return; }
            if (Time.time < moonDue) return;
            moonDue = Time.time + 10f;
            if (!Somewhere(w, out Vector3 at)) return;
            all.Add(new Bosses.Record { Id = 900, Kind = BossKind.Harvest, Moon = true, Pos = at });
            nextWord = Time.time + 3f;
            BossMap.Tell(true, at);
            foreach (EntityPlayer q in w.GetPlayers())
            {
                if (!Alive(q)) continue;
                Vector3 to = at - q.position;
                to.y = 0f;
                GameManager.ShowTooltipMP(q, Loc.Format("attritionBossMoon", "The Red Harvest walks tonight, about {1} m {0}. It's on your map. Kill it and the night ends.", MovingHerds.Direction(to), Mathf.RoundToInt(to.magnitude / 50f) * 50), "quest_master_complete");
            }
            Log.Out($"[Attrition] The Red Harvest is at {at.x:0},{at.z:0}");
        }

        /// <summary>A way off from everyone, and nowhere near anybody's base.</summary>
        private static bool Somewhere(World w, out Vector3 at)
        {
            at = Vector3.zero;
            EntityPlayer[] who = w.GetPlayers().Where(Alive).ToArray();
            if (who.Length == 0 || !w.GetWorldExtent(out Vector3i min, out Vector3i max)) return false;
            List<Vector3i> claims = GameManager.Instance.GetPersistentPlayerList()?.Players?.Values.Where(p => p.LPBlocks != null).SelectMany(p => p.LPBlocks).ToList() ?? new List<Vector3i>();
            float best = float.MinValue;
            for (int i = 0; i < 200; i++)
            {
                Vector2 d = Random.insideUnitCircle.normalized * Random.Range(450f, 850f);
                Vector3 from = who[Random.Range(0, who.Length)].position;
                float x = from.x + d.x, z = from.z + d.y;
                if (x < min.x + 150f || x > max.x - 150f || z < min.z + 150f || z > max.z - 150f) continue;
                float free = 400f;
                foreach (EntityPlayer p in who) free = Mathf.Min(free, new Vector2(p.position.x - x, p.position.z - z).magnitude);
                foreach (Vector3i c in claims) free = Mathf.Min(free, new Vector2(c.x - x, c.z - z).magnitude);
                if (free <= best) continue;
                best = free;
                at = new Vector3(x, 0f, z);
                if (free >= 400f) break;
            }
            return best > float.MinValue;
        }

        /// <summary>It's dead: what's left of the horde drops, and the moon lets go until the next one.</summary>
        public static void EndMoon(World w)
        {
            forced = false;
            moonDone = moonDay;
            AIDirectorBloodMoonComponent bm = w.aiDirector?.BloodMoonComponent;
            if (bm == null || !bm.BloodMoonActive) return;
            foreach (AIDirectorBloodMoonParty party in bm.parties) party.KillPartyZombies();
            if (bm.bmDayNextOverride <= 0)
            {
                // Before midnight the night would begin again at once, so the next one is set first.
                int every = AIDirectorBloodMoonComponent.BloodMoonFrequency, range = AIDirectorBloodMoonComponent.BloodMoonRange;
                bm.bmDayLast = bm.bmDay;
                bm.SetDay(every > 0 ? bm.bmDay + every + Random.Range(0, range + 1) : 0);
            }
            bm.EndBloodMoon();
        }

        // ---- Every second ----

        public static void Tick(World w, Bosses.Record r, EntityAlive e, EntityPlayer prey, float now)
        {
            switch (r.Kind)
            {
                case BossKind.Hollow: Root(w, r, e, prey, now); break;
                case BossKind.Ashen: Crumble(w, r, e, prey, now); break;
                case BossKind.Buried:
                    if (prey == null && r.Phase == 1 && now >= r.PhaseEnd) Surface(w, r, e, null);
                    break;
                case BossKind.Rime: Freeze(w, r, e, prey, now); break;
                case BossKind.Halflife: Leak(w, r, e, prey, now); break;
                case BossKind.Harvest: Crowd(w, e); break;
            }
        }

        private static void Root(World w, Bosses.Record r, EntityAlive e, EntityPlayer prey, float now)
        {
            if (r.Phase == 1)
            {
                if (now < r.PhaseEnd) return;
                r.Phase = 0;
                r.NextMove = now + 11f;
                Burst(w, "blockdestroy_wood", r.Way, Color.white);
                Burst(w, "blockdestroy_earth", r.Way, Color.white);
                foreach (EntityPlayer p in w.GetPlayers())
                    if (Alive(p) && (p.position - r.Way).magnitude < 2.4f) p.Buffs.AddBuff("buffAttritionRooted", e.entityId);
                return;
            }
            if (prey == null || now < r.NextMove || !prey.onGround) return;
            float d = (prey.position - e.position).magnitude;
            if (d < 4f || d > 20f || !e.CanSee(prey)) return;
            r.Phase = 1;
            r.PhaseEnd = now + 1.4f; // the ground stirs: you have this long to be elsewhere
            r.Way = prey.position;
            e.PlayOneShot(e.GetSoundAlert());
            Burst(w, "blockdestroy_earth", r.Way, Color.white);
        }

        private static void Crumble(World w, Bosses.Record r, EntityAlive e, EntityPlayer prey, float now)
        {
            if (r.Phase == 1) // it's in one of the heaps
            {
                e.Buffs.AddBuff(Under);
                e.moveHelper.Stop();
                for (int i = r.Young.Count - 1; i >= 0; i--)
                {
                    var z = w.GetEntity(r.Young[i]) as EntityAlive;
                    if (z != null && !z.IsDead()) continue;
                    bool live = r.Young[i] == r.Raised;
                    r.Young.RemoveAt(i);
                    if (live) { Rise(w, r, e, z != null ? z.position : e.position, z != null); return; }
                    if (z != null) { Burst(w, "blockdestroy_stone", z.position + Vector3.up, Color.grey); Blind(w, e, z.position, 3.5f); }
                }
                if (now < r.PhaseEnd) return;
                Rise(w, r, e, w.GetEntity(r.Raised) is EntityAlive h ? h.position : e.position, false);
                return;
            }
            if (r.Ready && r.Burst < 2 && r.Health < (r.Burst == 0 ? 0.7f : 0.35f))
            {
                r.Burst++;
                int dead = EntityClass.FromString(Heap), lit = EntityClass.FromString(LiveHeap);
                r.Young.Clear();
                if (!BossMoves.Beside(w, r, e, lit, 3, 9, null)) return;
                r.Raised = r.Young[0];
                for (int i = 0; i < 4; i++) BossMoves.Beside(w, r, e, dead, 3, 10, null);
                r.Phase = 1;
                r.PhaseEnd = now + 14f;
                e.Buffs.AddBuff(Under);
                Burst(w, "blockdestroy_stone", e.position + Vector3.up, Color.grey);
                Blind(w, e, e.position, 5f);
                BossMoves.Tell(w, e, Loc.Get("attritionBossHeaps", "The Ashen has fallen apart. One heap still glows: break it before it rises."));
                return;
            }
            if (prey == null || now < r.NextMove || (prey.position - e.position).magnitude > 7f) return;
            r.NextMove = now + 16f;
            e.PlayOneShot(e.GetSoundAlert());
            Burst(w, "blockdestroy_stone", e.position + Vector3.up * 1.5f, Color.grey);
            Blind(w, e, e.position, 7f);
        }

        private static void Rise(World w, Bosses.Record r, EntityAlive e, Vector3 at, bool caught)
        {
            r.Phase = 0;
            r.NextMove = Time.time + 12f;
            Scatter(w, r);
            e.SetPosition(at);
            e.Buffs.RemoveBuff(Under);
            Burst(w, "blockdestroy_stone", at + Vector3.up, Color.grey);
            if (caught)
            {
                BossMoves.Stagger(e);
                BossMoves.Tell(w, e, Loc.Get("attritionBossHeapBroken", "You caught the Ashen half made. Hit it now."));
                return;
            }
            e.Health = Mathf.Min(e.GetMaxHealth(), e.Health + Mathf.RoundToInt(e.GetMaxHealth() * 0.12f));
            Blind(w, e, at, 6f);
        }

        private static void Scatter(World w, Bosses.Record r)
        {
            foreach (int id in r.Young) if (w.GetEntity(id) is EntityAlive z && !z.IsDead()) w.RemoveEntity(id, EnumRemoveEntityReason.Despawned);
            r.Young.Clear();
        }

        private static void Blind(World w, EntityAlive e, Vector3 at, float within)
        {
            foreach (EntityPlayer p in w.GetPlayers())
                if (Alive(p) && (p.position - at).magnitude < within) p.Buffs.AddBuff("buffAttritionAshBlind", e.entityId);
        }

        private static void Freeze(World w, Bosses.Record r, EntityAlive e, EntityPlayer prey, float now)
        {
            if (r.Phase == 1) // melted
            {
                if (now < r.PhaseEnd) return;
                r.Phase = 0;
                r.Blast = 0f;
                e.Buffs.AddBuff(Iced);
                Burst(w, "blockdestroy_snow", e.position + Vector3.up * 1.5f, Color.white);
                return;
            }
            if (!e.Buffs.HasBuff(Iced)) e.Buffs.AddBuff(Iced);
            if (BossMoves.OnFire(e)) r.Blast += 50f;
            if (r.Blast >= 150f)
            {
                r.Phase = 1;
                r.PhaseEnd = now + 18f;
                e.Buffs.RemoveBuff(Iced);
                Burst(w, "blockdestroy_glass", e.position + Vector3.up * 1.5f, Color.white);
                Burst(w, "blockdestroy_water", e.position + Vector3.up, Color.white);
                BossMoves.Tell(w, e, Loc.Get("attritionBossMelted", "The ice has come off the Rime. Hit it before it freezes over."));
                return;
            }
            if (prey == null || now < r.NextMove || (prey.position - e.position).magnitude > 7f || !e.CanSee(prey)) return;
            r.NextMove = now + 13f;
            e.PlayOneShot(e.GetSoundAlert());
            Burst(w, "blockdestroy_snow", e.position + Vector3.up * 1.5f, Color.white);
            foreach (EntityPlayer p in w.GetPlayers())
                if (Alive(p) && (p.position - e.position).magnitude < 7f) p.Buffs.AddBuff("buffAttritionFrozen", e.entityId);
        }

        private static void Leak(World w, Bosses.Record r, EntityAlive e, EntityPlayer prey, float now)
        {
            if (prey != null && now >= r.NextMove)
            {
                r.NextMove = now + 9f;
                if (!InPool(e.position, 4f))
                {
                    if (pools.Count >= 6) pools.RemoveAt(0);
                    pools.Add(new Pool { Pos = e.position, Until = now + 40f });
                    BossPool.Send(e.position, 40f);
                    Burst(w, "blockdestroy_water", e.position + Vector3.up * 0.3f, new Color(0.5f, 1f, 0.15f));
                }
            }
            if (InPool(e.position, 3.4f)) e.Health = Mathf.Min(e.GetMaxHealth(), e.Health + Mathf.Max(1, Mathf.RoundToInt(e.GetMaxHealth() * 0.012f)));
        }

        /// <summary>A pool where its spit came down.</summary>
        public static void Spill(Vector3 at)
        {
            if (!Physics.Raycast(at + Vector3.up * 0.3f - Origin.position, Vector3.down, out RaycastHit floor, 6f, BossShots.Solid)) return;
            at = floor.point + Origin.position;
            if (InPool(at, 3f)) return;
            pools.Add(new Pool { Pos = at, Until = Time.time + 18f });
            BossPool.Send(at, 18f);
        }

        private static bool InPool(Vector3 at, float within)
        {
            foreach (Pool p in pools) if (Mathf.Abs(p.Pos.y - at.y) < 2f && new Vector2(p.Pos.x - at.x, p.Pos.z - at.z).magnitude < within) return true;
            return false;
        }

        /// <summary>They burn on after it has moved off, or died. Called once a second, boss or no boss.</summary>
        public static void Pools(World w)
        {
            if (pools.Count == 0) return;
            pools.RemoveAll(p => Time.time > p.Until);
            foreach (EntityPlayer p in w.GetPlayers())
                if (Alive(p) && InPool(p.position, 3f)) p.Buffs.AddBuff("buffRadiationPool");
        }

        private static void Crowd(World w, EntityAlive e)
        {
            int n = 0;
            near.Clear();
            w.GetEntitiesInBounds(typeof(EntityEnemy), new Bounds(e.position, Vector3.one * 24f), near);
            foreach (Entity o in near) if (o != e && o is EntityEnemy z && !z.IsDead() && Zones.IsZombie(z)) n++;
            near.Clear();
            if (n >= 4) e.Buffs.AddBuff(BossMoves.Charged); else e.Buffs.RemoveBuff(BossMoves.Charged);
        }

        /// <summary>A zombie died. If the Red Harvest is close, it feeds.</summary>
        public static void Fed(EntityAlive dead, Bosses.Record r)
        {
            if (!(dead.world.GetEntity(r.EntityId) is EntityAlive e) || e.IsDead() || (dead.position - e.position).magnitude > 14f) return;
            e.Health = Mathf.Min(e.GetMaxHealth(), e.Health + Mathf.Max(1, Mathf.RoundToInt(e.GetMaxHealth() * 0.015f)));
        }

        // ---- As it chases: the Buried goes under ----

        private static float nextDust;

        /// <summary>True: the game's own chase is not to run.</summary>
        public static bool Think(EAIApproachAndAttackTarget task, Bosses.Record r, EntityAlive e)
        {
            if (r.Kind == BossKind.Ashen) return r.Phase == 1;
            if (r.Kind != BossKind.Buried || !(task.entityTarget is EntityPlayer p) || task.isTargetToEat) return false;
            float now = Time.time;
            Vector3 to = p.position - e.position;
            float rise = Mathf.Abs(to.y);
            to.y = 0f;
            if (r.Phase == 0)
            {
                if (now < r.NextMove || to.magnitude < 7f || to.magnitude > 32f || rise > 4f || e.Buffs.HasBuff(BossMoves.Open) || !Soft(e)) return false;
                r.Phase = 1;
                r.Hit = false;
                r.PhaseEnd = now + 9f;
                e.Buffs.AddBuff(Under);
                e.PlayOneShot(e.GetSoundAlert());
                Burst(e.world, "blockdestroy_earth", e.position + Vector3.up * 0.5f, Sand);
                return true;
            }
            if (r.Hit) { Surface(e.world, r, e, Loc.Get("attritionBossBlasted", "The blast has thrown the Buried up. Hit it now.")); return true; }
            if (!Soft(e)) { Surface(e.world, r, e, Loc.Get("attritionBossHardGround", "The Buried has run into hard ground. Hit it now.")); return true; }
            if (now >= r.PhaseEnd || to.magnitude < 2.6f) { Surface(e.world, r, e, null); return true; }
            if (now >= nextDust) { nextDust = now + 0.4f; Burst(e.world, "blockdestroy_earth", e.position, Sand); }
            return false;
        }

        private static readonly Color Sand = new Color(0.85f, 0.7f, 0.45f);

        /// <summary>why null: it meant to. Otherwise it was forced up, and is open to you.</summary>
        private static void Surface(World w, Bosses.Record r, EntityAlive e, string why)
        {
            r.Phase = 0;
            r.Hit = false;
            r.NextMove = Time.time + 17f;
            e.Buffs.RemoveBuff(Under);
            Burst(w, "blockdestroy_earth", e.position + Vector3.up * 0.5f, Sand);
            Burst(w, "blockdestroy_stone", e.position + Vector3.up, Sand);
            if (why != null) { BossMoves.Stagger(e); BossMoves.Tell(w, e, why); return; }
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (!Alive(p) || (p.position - e.position).magnitude > 3.4f) continue;
                p.Buffs.AddBuff("buffAttritionTrampled", e.entityId);
                p.Buffs.AddBuff("buffInjuryStunned01", e.entityId);
            }
        }

        /// <summary>Earth it can dig through: no road, rock, gravel or floor.</summary>
        private static bool Soft(EntityAlive e)
        {
            Vector3i at = World.worldToBlockPos(e.position + Vector3.up * 0.2f);
            for (int i = 0; i < 2; i++, at.y--)
            {
                BlockValue b = e.world.GetBlock(at);
                if (b.isair || b.Block == null) continue;
                if (!b.Block.shape.IsTerrain()) { if (i == 0 && !b.Block.IsCollideMovement) continue; return false; }
                string name = b.Block.GetBlockName();
                foreach (string hard in new[] { "Asphalt", "Stone", "Gravel", "Concrete", "Ore", "Rock" })
                    if (name.IndexOf(hard, System.StringComparison.OrdinalIgnoreCase) >= 0) return false;
                return true;
            }
            return false;
        }

        // ---- As it's hit ----

        /// <summary>What a hit does, worked out wherever it lands. r: its record, where there is one.</summary>
        public static int Hurt(EntityAlive e, BossKind kind, DamageSource s, int strength, Bosses.Record r)
        {
            bool open = e.Buffs.HasBuff(BossMoves.Open), heat = s.GetDamageType() == EnumDamageTypes.Heat;
            ItemClass with = s.ItemClass;
            float k = 1f;
            switch (kind)
            {
                case BossKind.Hollow: k = heat || with != null && with.HasAnyTags(axes) ? 1.75f : with != null && with.HasAnyTags(ranged) ? 0.5f : 0.8f; break;
                case BossKind.Ashen:
                    if (e.Buffs.HasBuff(Under)) return 0;
                    k = heat ? 0.2f : open ? 1.75f : 0.8f;
                    break;
                case BossKind.Buried:
                    if (e.Buffs.HasBuff(Under))
                    {
                        if (!heat) return 0;
                        if (r != null && strength >= 40) r.Hit = true; // a blast, not a burn
                        k = 0.5f;
                    }
                    else k = open ? 1.75f : 0.75f;
                    break;
                case BossKind.Rime:
                    if (!e.Buffs.HasBuff(Iced)) { k = 1.5f; break; }
                    if (heat && r != null) r.Blast += strength;
                    k = heat ? 0.5f : 0.2f;
                    break;
                case BossKind.Harvest: k = e.Buffs.HasBuff(BossMoves.Charged) ? 0.45f : 1f; break;
            }
            return Mathf.Max(1, Mathf.RoundToInt(strength * k));
        }

        // ---- Shared ----

        public static void Away(World w, Bosses.Record r)
        {
            if (r.Kind == BossKind.Ashen && w != null) Scatter(w, r);
        }

        public static void Clear() { pools.Clear(); moons = moonDay = moonDone = 0; moonDue = nextDust = nextWord = 0f; forced = false; }

        private static bool Alive(EntityPlayer p) => p != null && p.Spawned && !p.IsDead();

        /// <summary>One of the game's own effects for a block breaking: over in a moment, and it clears up after itself.</summary>
        public static void Burst(World w, string name, Vector3 at, Color color)
        {
            if (!ParticleEffect.IsAvailable(name) && !GameManager.IsDedicatedServer) return;
            GameManager.Instance.SpawnParticleEffectServer(new ParticleEffect(name, at, Quaternion.identity, 1f, color), -1, false, true);
        }
    }

    /// <summary>A pool the Halflife left, as each game draws it.</summary>
    public class BossPool : MonoBehaviour
    {
        private float born, lasts;
        private Light lamp;

        public static void Send(Vector3 at, float seconds)
        {
            SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(NetPackageManager.GetPackage<NetPackageAttritionPool>().Setup(at, seconds));
            Show(at, seconds);
        }

        public static void Show(Vector3 at, float seconds)
        {
            if (GameManager.IsDedicatedServer) return;
            try
            {
                GameObject go = BossLook.Puddle();
                if (go == null) return;
                go.transform.SetParent(ParticleEffect.RootT, false); // this moves when the world's origin does
                go.transform.position = at - Origin.position + Vector3.up * 0.04f;
                go.transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
                BossPool p = go.AddComponent<BossPool>();
                p.born = Time.time;
                p.lasts = seconds;
                var l = new GameObject("lamp");
                l.transform.SetParent(go.transform, false);
                l.transform.localPosition = Vector3.up * 0.7f;
                p.lamp = l.AddComponent<Light>();
                p.lamp.type = LightType.Point;
                p.lamp.shadows = LightShadows.None;
                p.lamp.range = 5f;
                p.lamp.color = new Color(0.55f, 1f, 0.2f);
                p.Update();
            }
            catch (System.Exception x) { Log.Warning($"[Attrition] Couldn't draw a pool: {x.Message}"); }
        }

        private void Update()
        {
            float t = Time.time - born, k = Mathf.Clamp01(Mathf.Min(t / 1.2f, (lasts - t) / 3f)); // spreads, then dries up
            if (t > lasts) { Destroy(gameObject); return; }
            transform.localScale = new Vector3(k, Mathf.Max(0.05f, k), k);
            if (lamp != null) lamp.intensity = 0.9f * k * (0.85f + 0.15f * Mathf.Sin(Time.time * 3f));
        }
    }

    [Preserve]
    public class NetPackageAttritionPool : NetPackage
    {
        private Vector3 at;
        private float seconds;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionPool Setup(Vector3 at, float seconds) { this.at = at; this.seconds = seconds; return this; }
        public override void read(PooledBinaryReader br) { at = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle()); seconds = br.ReadSingle(); }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            System.IO.BinaryWriter w = bw;
            w.Write((float)at.x); w.Write((float)at.y); w.Write((float)at.z); w.Write((float)seconds);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks) { if (_world != null) BossPool.Show(at, seconds); }
    }
}
