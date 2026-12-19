using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Attrition
{
    /// <summary>
    /// Zomboid-style street zombies, on top of Streets and Hearing. Every 2 s, for the awake zombies
    /// around each player:
    ///   Herding: an idle zombie that sees another one going somewhere (chasing, heading for a noise,
    ///     roaming) within herdRange falls in behind it and joins its group, so two walkers become a
    ///     crowd and a crowd becomes a herd.
    ///   Search: a zombie that loses you walks to where it last had you and mills about there for
    ///     searchTime seconds before it goes back to roaming.
    ///   Curiosity: a zombie that heard something (Hearing, Spill) goes to look, wanders around the
    ///     spot for a while, then loses interest: a street group goes back to roaming, and anyone
    ///     else walks back to where it came from (a woken sleeper to its building; sleepers follow
    ///     herds but never join a street group, since their room owns them).
    ///   Rebooking: a zombie that walks into another area moves to that area's count, so a herd that
    ///     crosses town really takes its zombies with it (kills, census and reclaiming stay right).
    /// Roaming itself (groups wandering across town) is in Streets; remembered spots are in Spots.
    /// Server side only.
    /// </summary>
    public static class Herds
    {
        private class SearchState
        {
            public Vector3 Spot;
            public float Until, Next;
            public int Left;
        }

        private const float ScanEvery = 2f;
        private const int HerdJoinMax = 40; // a group stops growing here (zombies still follow)
        private static readonly Dictionary<int, Vector3> chasing = new Dictionary<int, Vector3>(); // id -> where its player last was
        private static readonly Dictionary<int, SearchState> searching = new Dictionary<int, SearchState>();

        private class Interest
        {
            public Vector3 Spot, Home;
            public float Started, Next;
            public int Phase, Left; // 0 going to look, 1 looking around, 2 walking home
        }

        private const float GoingMax = 180f; // a zombie that hasn't got there by now starts looking where it is
        private static readonly Dictionary<int, Interest> curious = new Dictionary<int, Interest>();

        /// <summary>
        /// A zombie was sent to look at a sound. home = where it was when it heard it (kept from an
        /// earlier sound if it was already curious, so it still goes back to where it really came from).
        /// </summary>
        public static void Heard(EntityAlive z, Vector3 spot, Vector3 home)
        {
            if (z == null || !Settings.Search) return;
            float now = Time.time;
            if (curious.TryGetValue(z.entityId, out Interest i)) { i.Spot = spot; i.Phase = 0; i.Started = now; return; }
            curious[z.entityId] = new Interest { Spot = spot, Home = home, Started = now };
        }

        /// <summary>True while curiosity is driving this zombie (looking around or walking home: it neither herds nor leads).</summary>
        private static bool UpdateCurious(EntityEnemy z, float now)
        {
            if (!curious.TryGetValue(z.entityId, out Interest i)) return false;
            if (z.GetAttackTarget() != null) { curious.Remove(z.entityId); return false; } // found someone: the chase (and Search) takes over
            switch (i.Phase)
            {
                case 0:
                    if (z.HasInvestigatePosition && now - i.Started < GoingMax) return false; // on its way: others may fall in behind it
                    i.Phase = 1; i.Left = Random.Range(2, 5); i.Next = now;
                    return true;
                case 1:
                    if (now < i.Next) return true;
                    if (i.Left > 0)
                    {
                        Vector3 look = i.Spot + Jitter(10f);
                        look.y = i.Spot.y;
                        z.SetInvestigatePosition(look, 300, false);
                        i.Left--;
                        i.Next = now + Random.Range(10f, 20f);
                        return true;
                    }
                    // Lost interest. A street group's member rejoins its group's roaming (Streets.Drift).
                    if (Streets.InGroup(z.entityId) || (i.Home - z.position).sqrMagnitude < 25f) { curious.Remove(z.entityId); return false; }
                    z.SetInvestigatePosition(i.Home + Jitter(2f), 2400, false);
                    i.Phase = 2; i.Next = now + 120f;
                    return true;
                default:
                    if (z.HasInvestigatePosition && now < i.Next) return true;
                    curious.Remove(z.entityId);
                    return false;
            }
        }
        private static readonly Dictionary<int, EntityEnemy> scan = new Dictionary<int, EntityEnemy>();
        private static readonly List<EntityEnemy> movers = new List<EntityEnemy>(), idle = new List<EntityEnemy>();
        private static readonly List<Entity> buf = new List<Entity>();
        private static readonly List<int> stale = new List<int>();
        private static float timer, reportTimer;
        private static int joined, followed, rebooked, searches;

        public static void Tick(World w, float dt)
        {
            if (!Settings.Streets || w == null) return;
            timer += dt;
            if (timer < ScanEvery) return;
            timer = 0f;

            Scan(w);
            bool bloodMoon = w.aiDirector?.BloodMoonComponent != null && w.aiDirector.BloodMoonComponent.BloodMoonActive;
            float now = Time.time;
            movers.Clear(); idle.Clear();
            foreach (EntityEnemy z in scan.Values)
            {
                if (Settings.Roam) Rebook(w, z);
                if (bloodMoon) continue; // the night's own AI runs the show
                if (Bosses.Is(z)) { if (z.GetAttackTarget() != null || z.HasInvestigatePosition) movers.Add(z); continue; } // others follow a boss, it follows nobody
                if (Hunt.Drives(w, z, now)) { searching.Remove(z.entityId); curious.Remove(z.entityId); continue; }
                if (Settings.Search && UpdateSearch(w, z, now)) { curious.Remove(z.entityId); continue; }
                if (UpdateCurious(z, now)) continue;
                if (z.GetAttackTarget() == null ? Stealth.Alone(z) : !Stealth.Rallies(z)) continue; // nobody falls in behind it (yet)
                if (z.GetAttackTarget() != null || (z.HasInvestigatePosition && (z.InvestigatePosition - z.position).sqrMagnitude > 16f)) movers.Add(z);
                else if (!z.HasInvestigatePosition) idle.Add(z);
            }
            int awake = scan.Count, moving = movers.Count;
            if (Settings.Herding && !bloodMoon) Herd();
            Forget();
            reportTimer += ScanEvery;
            if (Settings.Debug && reportTimer >= 30f)
            {
                Log.Out($"[Attrition] Herds: {awake} awake zombies near players, {moving} moving; last 30 s: {followed} fell in behind another ({joined} joined its group), {searches} started searching, {rebooked} moved to another area's count");
                reportTimer = 0f; joined = followed = rebooked = searches = 0;
            }
        }

        private static void Scan(World w)
        {
            scan.Clear();
            float r = Settings.StreetsRadius;
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (p == null || !p.Spawned) continue;
                buf.Clear();
                w.GetEntitiesInBounds(typeof(EntityEnemy), new Bounds(p.position, new Vector3(r * 2f, 120f, r * 2f)), buf);
                foreach (Entity e in buf)
                    if (e is EntityEnemy z && !z.isEntityRemote && !z.IsDead() && !z.IsSleeping && !z.IsDespawned && Zones.IsZombie(z))
                        scan[z.entityId] = z;
            }
            buf.Clear();
        }

        /// <summary>
        /// Lost you: go to where it last had you, then look around. True while the search is driving
        /// this zombie (it neither herds nor counts as a leader).
        /// </summary>
        private static bool UpdateSearch(World w, EntityEnemy z, float now)
        {
            int id = z.entityId;
            if (z.GetAttackTarget() is EntityPlayer prey)
            {
                chasing[id] = prey.position;
                searching.Remove(id);
                return false;
            }
            if (chasing.TryGetValue(id, out Vector3 last))
            {
                chasing.Remove(id);
                if (z.GetAttackTarget() != null) return false;
                z.SetInvestigatePosition(last + Jitter(2f), 400, true);
                searches++;
                searching[id] = new SearchState { Spot = last, Until = now + Settings.SearchTime, Next = now + 4f, Left = Random.Range(2, 5) };
                return true;
            }
            if (!searching.TryGetValue(id, out SearchState s)) return false;
            if (z.GetAttackTarget() != null || now > s.Until) { searching.Remove(id); return false; }
            if (z.HasInvestigatePosition || now < s.Next) return true;
            if (Hunt.Crosses(z, z.position)) return true; // your trail: Hunt takes it from here
            if (s.Left <= 0) { searching.Remove(id); return false; }
            Vector3 look = s.Spot + Jitter(8f);
            look.y = s.Spot.y;
            z.SetInvestigatePosition(look, 300, false);
            s.Left--;
            s.Next = now + Random.Range(8f, 15f);
            return true;
        }

        /// <summary>Idle zombies fall in behind a zombie they can see going somewhere.</summary>
        private static void Herd()
        {
            float r2 = Settings.HerdRange * Settings.HerdRange;
            foreach (EntityEnemy f in idle)
            {
                if (Random.value >= Settings.HerdChance) continue;
                EntityEnemy lead = null;
                float best = r2;
                foreach (EntityEnemy m in movers)
                {
                    float d2 = (m.position - f.position).sqrMagnitude;
                    if (d2 >= best) continue;
                    if (d2 > 36f && !f.IsInViewCone(m.position)) continue; // close enough to hear it shuffle, or in view
                    lead = m; best = d2;
                }
                if (lead == null) continue;

                EntityAlive target = lead.GetAttackTarget();
                // Tagging along behind a zombie that is after you isn't the same as knowing where you
                // are: followers stay unalerted (so sneak attacks still work on them) until they see or
                // hear you themselves. Following one to a gunshot does put them on edge.
                bool alert = target == null && lead.isInvestigateAlert;
                Vector3 goal;
                if (target != null)
                {
                    // Follow the zombie, not the player: a point a little past it, the way it is going.
                    Vector3 dir = target.position - lead.position;
                    goal = lead.position + dir.normalized * Mathf.Min(dir.magnitude, 10f);
                }
                else goal = lead.InvestigatePosition;
                Vector3 home = f.position;
                f.SetInvestigatePosition(goal + Jitter(3f), 600, alert);
                followed++;
                // A building's sleeper tags along but never joins a street group: its room owns it, so once
                // it loses interest it goes home instead of roaming off with the herd.
                if (!f.IsSleeper && Streets.Join(f.entityId, lead.entityId, HerdJoinMax)) joined++;
                else Heard(f, goal, home);
            }
        }

        /// <summary>
        /// A biome zombie standing well inside another area than the one it is counted in moves to that
        /// area's count (vanilla would put it back in the old area when it despawns).
        /// </summary>
        public static void Rebook(World w, EntityAlive z)
        {
            if (z.GetSpawnerSource() != EnumSpawnerSource.Biome) return;
            ChunkAreaBiomeSpawnData here = Population.AreaAt(w, z.position);
            if (here?.chunk == null || here.chunk.Key == z.GetSpawnerSourceChunkKey()) return;
            Rect a = here.area;
            if (z.position.x < a.xMin + 4f || z.position.x > a.xMax - 4f || z.position.z < a.yMin + 4f || z.position.z > a.yMax - 4f) return; // not just over the line
            ChunkAreaBiomeSpawnData old = (w.GetChunkSync(z.GetSpawnerSourceChunkKey()) as Chunk)?.GetChunkBiomeSpawnData();
            if (old == null || !Population.Arrive(w, here, out int idHash)) return;
            old.DecCount(z.GetSpawnerSourceBiomeIdHash(), true); // it left: one fewer there for good
            z.SetSpawnerSource(EnumSpawnerSource.Biome, here.chunk.Key, idHash);
            rebooked++;
        }

        private static void Forget()
        {
            stale.Clear();
            foreach (int id in chasing.Keys) if (!scan.ContainsKey(id)) stale.Add(id);
            foreach (int id in searching.Keys) if (!scan.ContainsKey(id)) stale.Add(id);
            foreach (int id in curious.Keys) if (!scan.ContainsKey(id)) stale.Add(id);
            foreach (int id in stale) { chasing.Remove(id); searching.Remove(id); curious.Remove(id); }
            stale.Clear();
            scan.Clear();
        }

        private static Vector3 Jitter(float r)
        {
            Vector2 v = Random.insideUnitCircle * r;
            return new Vector3(v.x, 0f, v.y);
        }

        public static void Reset()
        {
            chasing.Clear(); searching.Clear(); curious.Clear(); scan.Clear();
            movers.Clear(); idle.Clear();
            timer = 0f;
        }
    }

    /// <summary>
    /// Where the street zombies were when you walked away. When a counted street zombie despawns
    /// (no player near), its spot and kind are written into its area's own spawn record, saved with
    /// the chunk, up to rememberMax per area. When Streets fills the area again it puts zombies back
    /// on those spots first, so the crowd you led to the gas station is still at the gas station.
    /// Each spot is one pseudo entry: key "attrition.spot{i}", count 1, delayWorldTime packs
    /// entity class (32 bits) | y (9 bits) | x and z within the area (7 bits each).
    /// </summary>
    public static class Spots
    {
        private const int Slots = 64;
        private static readonly int[] keys = MakeKeys();

        private static int[] MakeKeys()
        {
            var k = new int[Slots];
            for (int i = 0; i < Slots; i++) k[i] = ("attrition.spot" + i).GetHashCode();
            return k;
        }

        public static int Count(ChunkAreaBiomeSpawnData sd)
        {
            int n = 0;
            for (int i = 0; i < Slots; i++) if (sd.entitesSpawned.ContainsKey(keys[i])) n++;
            return n;
        }

        public static bool Record(ChunkAreaBiomeSpawnData sd, Vector3 pos, int classId)
        {
            if (Count(sd) >= Settings.RememberMax) return false;
            for (int i = 0; i < Slots; i++)
            {
                if (sd.entitesSpawned.ContainsKey(keys[i])) continue;
                ulong lx = (ulong)Mathf.Clamp(Mathf.FloorToInt(pos.x - sd.area.x), 0, 79);
                ulong lz = (ulong)Mathf.Clamp(Mathf.FloorToInt(pos.z - sd.area.y), 0, 79);
                ulong y = (ulong)Mathf.Clamp(Mathf.FloorToInt(pos.y + 0.5f), 0, 511);
                ulong packed = ((ulong)(uint)classId << 32) | (y << 14) | (lx << 7) | lz;
                sd.entitesSpawned[keys[i]] = new ChunkAreaBiomeSpawnData.CountsAndTime(1, 0, packed);
                sd.chunk.isModified = true;
                return true;
            }
            return false;
        }

        /// <summary>The first remembered spot with open ground near it that passes ok (out of sight, not near a player).</summary>
        public static bool TakeUsable(World w, ChunkAreaBiomeSpawnData sd, Func<Vector3, bool> ok, out Vector3 pos, out int classId, out int slot)
        {
            for (int i = 0; i < Slots; i++)
            {
                if (!sd.entitesSpawned.TryGetValue(keys[i], out var v)) continue;
                ulong p = v.delayWorldTime;
                Vector3 spot = new Vector3(sd.area.x + (p >> 7 & 127) + 0.5f, (p >> 14 & 511), sd.area.y + (p & 127) + 0.5f);
                if (!ok(spot)) continue;
                if (!w.GetRandomSpawnPositionMinMaxToPosition(spot, 0, 2, 40, true, out pos, -1, true, 10) || !ok(pos)) continue;
                classId = (int)(uint)(p >> 32);
                slot = i;
                return true;
            }
            pos = Vector3.zero; classId = 0; slot = -1;
            return false;
        }

        public static void Clear(ChunkAreaBiomeSpawnData sd, int slot)
        {
            if (slot < 0 || slot >= Slots) return;
            if (sd.entitesSpawned.Remove(keys[slot])) sd.chunk.isModified = true;
        }

        /// <summary>Drop spots beyond n (zombies that were since drawn elsewhere or spawned by the game).</summary>
        public static void Trim(ChunkAreaBiomeSpawnData sd, int n)
        {
            int kept = 0;
            for (int i = 0; i < Slots; i++)
            {
                if (!sd.entitesSpawned.ContainsKey(keys[i])) continue;
                if (++kept > n) Clear(sd, i);
            }
        }
    }

    /// <summary>A counted street zombie despawned because you walked away: remember where it stood.</summary>
    [HarmonyPatch(typeof(SpawnManagerBiomes), nameof(SpawnManagerBiomes.OnEntityUnloaded))]
    public static class Hook_RememberSpot
    {
        public static void Prefix(SpawnManagerBiomes __instance, Entity entity, EnumRemoveEntityReason _reason)
        {
            if (!Settings.Streets || !Settings.Remember || _reason != EnumRemoveEntityReason.Despawned) return;
            if (entity.GetSpawnerSource() != EnumSpawnerSource.Biome || !(entity is EntityEnemy z) || z.IsDead() || !Zones.IsZombie(z)) return;
            if (z.ticksExisted < 20 * 60) return; // gone within a minute of arriving: it never really stood anywhere
            World w = __instance.world;
            ChunkAreaBiomeSpawnData sd = (w?.GetChunkSync(entity.GetSpawnerSourceChunkKey()) as Chunk)?.GetChunkBiomeSpawnData();
            if (sd == null || !sd.area.Contains(new Vector2(z.position.x, z.position.z)) || !Streets.IsStreet(w, sd)) return;
            Spots.Record(sd, z.position, z.entityClass);
        }
    }
}
