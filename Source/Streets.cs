using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Packed streets. Vanilla only spawns open-world zombies into the 80 m areas touching a box 40 m
    /// around each player, a few at a time, so a city fills in around you instead of being full when
    /// you arrive. Here every town area (downtown, commercial, residential, military, country town) within
    /// StreetsRadius of a player is filled with its own counted zombies, nearest areas first, in loose
    /// groups of 1 to StreetsGroupMax that stand about and roam slowly across town (Roaming). Nothing is created: each zombie is
    /// booked on its area's spawn line exactly as vanilla books one, so a kill lowers the count for
    /// good and a despawn puts it back. The day/night and weather street share still apply (CanSpawn).
    /// Hearing does the gathering: a gunshot pulls every group in range, and the crowd that forms
    /// follows you. Server side only.
    /// </summary>
    public static class Streets
    {
        private class Group
        {
            public long Area;
            public Rect Bounds;
            public Vector3 Anchor;
            public int Left;
            public float NextDrift, Created;
            public Vector2 Heading = Random.insideUnitCircle.normalized;
            public readonly List<int> Members = new List<int>();
        }

        private const int MinDistance = 40;   // never closer than this to a player
        private const float HiddenWithin = 60f; // nor in a player's view this close
        private static readonly Dictionary<long, Group> forming = new Dictionary<long, Group>(); // area -> group still being placed
        private static readonly List<Group> groups = new List<Group>();
        private static readonly Dictionary<int, Group> memberOf = new Dictionary<int, Group>(); // entity id -> its group
        private static float spawnTimer, driftTimer, recountTimer;
        private static readonly Dictionary<long, int> live = new Dictionary<long, int>();      // (area chunk key, line) -> zombies in the world
        private static readonly HashSet<long> overBefore = new HashSet<long>(), overNow = new HashSet<long>();
        private static readonly List<KeyValuePair<int, int>> fixes = new List<KeyValuePair<int, int>>();

        private static long LineKey(long chunkKey, int idHash) => chunkKey * 31 + idHash;

        /// <summary>
        /// Each area line counts how many of its zombies are out right now, saved with the chunk. The
        /// game only lowers it when a zombie leaves while its home chunk is loaded, and only puts it
        /// right when the area respawns, which in a finite world is never. Every leak (a zombie that
        /// roamed off, a chunk that unloaded first, a crash) used to keep a place on the street taken
        /// for good, until whole districts showed a trickle. Here the areas near players are recounted
        /// against the zombies really in the world; a line still over after two checks (20 s, so a
        /// spawn in flight isn't mistaken for a leak) is set to what's there.
        /// </summary>
        private static void Recount(World w)
        {
            live.Clear();
            foreach (Entity e in w.Entities.list)
            {
                if (!(e is EntityEnemy z) || z.IsDead() || z.GetSpawnerSource() != EnumSpawnerSource.Biome) continue;
                long k = LineKey(z.GetSpawnerSourceChunkKey(), z.GetSpawnerSourceBiomeIdHash());
                live.TryGetValue(k, out int n);
                live[k] = n + 1;
            }
            overNow.Clear();
            var seen = new HashSet<long>();
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (p == null || !p.Spawned) continue;
                foreach (ChunkAreaBiomeSpawnData sd in Population.AreasNear(w, p.position, Settings.StreetsRadius + 80f))
                {
                    if (sd?.chunk == null || !seen.Add(sd.chunk.Key)) continue;
                    fixes.Clear();
                    foreach (var kv in Population.Lines(w, sd))
                    {
                        long k = LineKey(sd.chunk.Key, kv.Key);
                        live.TryGetValue(k, out int n);
                        if (kv.Value.count <= n) continue;
                        if (overBefore.Contains(k)) fixes.Add(new KeyValuePair<int, int>(kv.Key, n));
                        else overNow.Add(k);
                    }
                    foreach (var f in fixes)
                    {
                        sd.entitesSpawned.TryGetValue(f.Key, out var v);
                        if (Settings.Debug) Log.Out($"[Attrition] Streets: area {sd.area.x},{sd.area.y} counted {v.count} out but {f.Value} are, freed {v.count - f.Value} (of {v.maxCount} left)");
                        sd.SetCounts(f.Key, f.Value, v.maxCount);
                        sd.chunk.isModified = true;
                    }
                }
            }
            overBefore.Clear();
            foreach (long k in overNow) overBefore.Add(k);
        }

        private static int playerIndex, lastClassId = -1;

        public static void Tick(World w, float dt)
        {
            if (!Settings.Streets || w == null) return;
            driftTimer += dt;
            if (driftTimer >= 5f) { driftTimer = 0f; Drift(w); }
            recountTimer += dt;
            if (recountTimer >= 10f) { recountTimer = 0f; Recount(w); }

            spawnTimer += dt;
            if (spawnTimer < 1f / Settings.StreetsPerSecond) return;
            spawnTimer = 0f;
            if (w.aiDirector?.BloodMoonComponent != null && w.aiDirector.BloodMoonComponent.BloodMoonActive) return;
            if (!AIDirector.CanSpawn()) return;
            int cap = GamePrefs.GetInt(EnumGamePrefs.MaxSpawnedZombies);
            if (GameStats.GetInt(EnumGameStats.EnemyCount) >= Mathf.FloorToInt(cap * (1f - Settings.StreetsReserve))) return; // room for sleepers

            List<EntityPlayer> players = w.GetPlayers();
            if (players.Count == 0) return;
            playerIndex = (playerIndex + 1) % players.Count; // take turns between players
            EntityPlayer p = players[playerIndex];
            if (p == null || !p.Spawned || p.IsDead()) return;
            foreach (ChunkAreaBiomeSpawnData sd in Population.AreasNear(w, p.position, Settings.StreetsRadius))
            {
                if (sd?.chunk == null || !IsStreet(w, sd)) continue;
                if (SpawnIn(w, sd)) return; // one per round, nearest area with room first
            }
        }

        public static bool IsStreet(World w, ChunkAreaBiomeSpawnData sd)
        {
            Zone z = Population.ZoneOf(w, sd);
            if (!Zones.IsTown(z, sd.poiTags) && z != Zone.Rural) return false; // farms get their few ahead of time too
            return !Population.HasFlag(sd, Population.ReclaimedKey);
        }

        private static bool SpawnIn(World w, ChunkAreaBiomeSpawnData sd)
        {
            Population.EnsureInit(w, sd);
            if (!Population.CanSpawnAny(w, sd)) return false;

            long key = Population.KeyOf(sd);
            if (Settings.Remember && Spots.Count(sd) > 0)
            {
                if (SpawnAtSpot(w, sd, key)) return true;
                if (Spots.Count(sd) > Population.Available(w, sd)) Spots.Trim(sd, Population.Available(w, sd));
            }
            forming.TryGetValue(key, out Group g);
            Vector3 pos = Vector3.zero;
            bool placed = g != null && g.Left > 0 && NextTo(w, g.Anchor, out pos);
            if (!placed)
            {
                if (!OpenSpot(w, sd, out pos)) return false;
                g = new Group { Area = key, Bounds = sd.area, Anchor = pos, Left = GroupSize(), Created = Time.time, NextDrift = Time.time + Random.Range(20f, 60f) };
                forming[key] = g;
                groups.Add(g);
                if (Settings.Debug)
                {
                    EntityPlayer near = w.GetClosestPlayer(pos, -1f, false);
                    float d = near != null ? (near.position - pos).magnitude : -1f;
                    Log.Out($"[Attrition] Streets: group of {g.Left} at {pos.x:0},{pos.y:0},{pos.z:0} ({d:0} m from nearest player), area {sd.area.x},{sd.area.y}");
                }
            }

            if (!Population.ReserveSpawnable(w, sd, out int idHash, out string group)) return false;
            int initial = Settings.Evolution ? Population.Initial(w, sd) : 0;
            Evolution.Depletion = initial > 0 ? Mathf.Clamp01(1f - (float)Population.Remaining(w, sd) / initial) : 0f;
            int classId;
            try { classId = EntityGroups.GetRandomFromGroup(group, ref lastClassId); }
            finally { Evolution.Depletion = 0f; }
            if (classId == 0 || !EntityClass.list.ContainsKey(classId)) { sd.DecCount(idHash, false); return false; }

            Entity e = EntityFactory.CreateEntity(classId, pos, new Vector3(0f, Random.Range(0f, 360f), 0f));
            if (e == null) { sd.DecCount(idHash, false); return false; }
            e.SetSpawnerSource(EnumSpawnerSource.Biome, sd.chunk.Key, idHash);
            w.SpawnEntityInWorld(e);
            g.Members.Add(e.entityId);
            memberOf[e.entityId] = g;
            g.Left--;
            if (g.Left <= 0) forming.Remove(key);
            return true;
        }

        /// <summary>A Rancher (it throws insect swarms) remembered from before they were kept to the desert, or that wandered out of it.</summary>
        public static bool OutOfPlace(int classId, string group) =>
            EntityClass.list.TryGetValue(classId, out EntityClass ec) && ec.entityClassName.StartsWith("zombieRancher", System.StringComparison.Ordinal)
            && group.IndexOf("Desert", System.StringComparison.Ordinal) < 0;

        /// <summary>
        /// The area remembers where zombies were when you walked away (Spots): put one back there, as
        /// the same kind of zombie, with whoever came back next to it. False if no spot is usable now.
        /// </summary>
        private static bool SpawnAtSpot(World w, ChunkAreaBiomeSpawnData sd, long key)
        {
            if (!Spots.TakeUsable(w, sd, p => FarFromPlayers(w, p) && InReach(w, p) && !Seen(w, p), out Vector3 pos, out int classId, out int slot)) return false;
            if (!Population.ReserveSpawnable(w, sd, out int idHash, out string group)) return false;
            if (!EntityClass.list.ContainsKey(classId) || OutOfPlace(classId, group)) classId = EntityGroups.GetRandomFromGroup(group, ref lastClassId);
            if (classId == 0 || !EntityClass.list.ContainsKey(classId)) { sd.DecCount(idHash, false); return false; }
            Entity e = EntityFactory.CreateEntity(classId, pos, new Vector3(0f, Random.Range(0f, 360f), 0f));
            if (e == null) { sd.DecCount(idHash, false); return false; }
            Spots.Clear(sd, slot);
            e.SetSpawnerSource(EnumSpawnerSource.Biome, sd.chunk.Key, idHash);
            w.SpawnEntityInWorld(e);

            Group g = null;
            foreach (Group o in groups)
                if (o.Area == key && Time.time - o.Created < 120f && (o.Anchor - pos).sqrMagnitude < 100f) { g = o; break; }
            if (g == null)
            {
                g = new Group { Area = key, Bounds = sd.area, Anchor = pos, Left = 0, Created = Time.time, NextDrift = Time.time + Random.Range(20f, 60f) };
                groups.Add(g);
            }
            g.Members.Add(e.entityId);
            memberOf[e.entityId] = g;
            if (Settings.Debug) Log.Out($"[Attrition] Streets: back at {pos.x:0},{pos.y:0},{pos.z:0} ({Spots.Count(sd)} spots left), area {sd.area.x},{sd.area.y}");
            return true;
        }

        /// <summary>
        /// Within StreetsRadius of a player. An area counts as near when its centre is, but its far
        /// corner can be 170 m out, and vanilla despawns a biome zombie past 128 m within seconds.
        /// </summary>
        private static bool InReach(World w, Vector3 pos)
        {
            float r2 = Settings.StreetsRadius * Settings.StreetsRadius;
            foreach (EntityPlayer p in w.GetPlayers())
                if (p != null && (p.position - pos).sqrMagnitude <= r2) return true;
            return false;
        }

        private static bool FarFromPlayers(World w, Vector3 pos)
        {
            foreach (EntityPlayer p in w.GetPlayers())
                if (p != null && (p.position - pos).sqrMagnitude < MinDistance * MinDistance) return false;
            return true;
        }

        public static bool InGroup(int entityId) => memberOf.ContainsKey(entityId);

        /// <summary>A zombie fell in behind another: it joins the other's group, which is how a herd grows.</summary>
        public static bool Join(int followerId, int leaderId, int max)
        {
            if (!memberOf.TryGetValue(leaderId, out Group lead) || lead.Members.Count >= max) return false;
            if (memberOf.TryGetValue(followerId, out Group old))
            {
                if (old == lead) return false;
                old.Members.Remove(followerId);
            }
            lead.Members.Add(followerId);
            memberOf[followerId] = lead;
            return true;
        }

        /// <summary>Mostly ones and twos, now and then a knot of five or six.</summary>
        private static int GroupSize() =>
            Mathf.Clamp(1 + Mathf.FloorToInt(-Mathf.Log(Mathf.Max(1e-4f, Random.value)) * 1.6f), 1, Settings.StreetsGroupMax);

        private static bool OpenSpot(World w, ChunkAreaBiomeSpawnData sd, out Vector3 pos)
        {
            for (int i = 0; i < 4; i++)
                if (w.GetRandomSpawnPositionInAreaMinMaxToPlayers(sd.area, MinDistance, 0, true, out pos, out _) && InReach(w, pos) && !Seen(w, pos))
                    return true;
            pos = Vector3.zero;
            return false;
        }

        private static bool NextTo(World w, Vector3 anchor, out Vector3 pos)
        {
            for (int i = 0; i < 3; i++)
                if (w.GetRandomSpawnPositionMinMaxToPosition(anchor, 1, 5, MinDistance, true, out pos, -1, true, 10) && InReach(w, pos) && !Seen(w, pos))
                    return true;
            pos = Vector3.zero;
            return false;
        }

        private static bool Seen(World w, Vector3 pos)
        {
            float r2 = HiddenWithin * HiddenWithin;
            foreach (EntityPlayer p in w.GetPlayers())
                if (p != null && (p.position - pos).sqrMagnitude < r2 && p.IsInViewCone(pos)) return true;
            return false;
        }

        /// <summary>
        /// Groups stand about and now and then shuffle a little way down the street. When one of a group
        /// goes for a player, the rest of it follows.
        /// </summary>
        private static void Drift(World w)
        {
            float now = Time.time;
            for (int gi = groups.Count - 1; gi >= 0; gi--)
            {
                Group g = groups[gi];
                EntityPlayer prey = null;
                EntityAlive chaser = null;
                Vector3 sum = Vector3.zero;
                int n = 0;
                for (int i = g.Members.Count - 1; i >= 0; i--)
                {
                    EntityAlive z = w.GetEntity(g.Members[i]) as EntityAlive;
                    if (z == null || z.IsDead() || z.IsDespawned) { memberOf.Remove(g.Members[i]); g.Members.RemoveAt(i); continue; }
                    if (prey == null && z.GetAttackTarget() is EntityPlayer ep && Stealth.Rallies(z)) { prey = ep; chaser = z; }
                    sum += z.position; n++;
                }
                if (n == 0)
                {
                    if (g.Left <= 0 || now - g.Created > 30f)
                    {
                        if (forming.TryGetValue(g.Area, out Group f) && f == g) forming.Remove(g.Area);
                        groups.RemoveAt(gi);
                    }
                    continue;
                }
                Vector3 centre = sum / n;

                if (prey != null)
                {
                    // Follow the one that went for you, not you: they find you only if they see or hear
                    // you once they get there, so a sneak kill on one doesn't hand the group your position.
                    Vector3 toward = chaser.position + (prey.position - chaser.position).normalized * 4f;
                    foreach (int id in g.Members)
                        if (w.GetEntity(id) is EntityAlive z && z.GetAttackTarget() == null && !Stealth.Alone(z) && (z.position - centre).sqrMagnitude < 900f)
                            z.SetInvestigatePosition(toward + new Vector3(Random.Range(-3f, 3f), 0f, Random.Range(-3f, 3f)), 400, false);
                    g.NextDrift = now + 30f;
                    continue;
                }

                if (now < g.NextDrift) continue;
                g.NextDrift = now + Random.Range(40f, 120f);
                if (Random.value < 0.35f) continue; // stay put this time

                Vector3 spot = Settings.Roam ? RoamTo(w, g, centre) : Shuffle(w, g, centre);
                foreach (int id in g.Members)
                {
                    if (!(w.GetEntity(id) is EntityAlive z) || z.GetAttackTarget() != null || z.HasInvestigatePosition) continue;
                    z.SetInvestigatePosition(spot + new Vector3(Random.Range(-3f, 3f), 0f, Random.Range(-3f, 3f)), 1200, false);
                }
            }
        }

        /// <summary>
        /// Zomboid-style wandering: the group keeps roughly the way it was going, a long shuffle at a
        /// time, so over an hour it crosses town. It turns away from wilderness, reclaimed districts and
        /// ground that isn't loaded, so the crowds stay in the streets.
        /// </summary>
        private static Vector3 RoamTo(World w, Group g, Vector3 centre)
        {
            float turn = Random.Range(-40f, 40f);
            for (int i = 0; i < 4; i++)
            {
                Vector2 h = Rotate(g.Heading, turn + i * 90f);
                float d = Random.Range(Settings.RoamStep * 0.5f, Settings.RoamStep);
                float x = centre.x + h.x * d, zz = centre.z + h.y * d;
                ChunkAreaBiomeSpawnData sd = Population.AreaAt(w, new Vector3(x, 0f, zz));
                if (sd?.chunk == null || !IsStreet(w, sd)) continue;
                if (w.GetChunkFromWorldPos(Mathf.FloorToInt(x), 0, Mathf.FloorToInt(zz)) == null) continue;
                g.Heading = h;
                return new Vector3(x, w.GetHeight(Mathf.FloorToInt(x), Mathf.FloorToInt(zz)) + 1f, zz);
            }
            g.Heading = -g.Heading;
            return Shuffle(w, g, centre);
        }

        private static Vector3 Shuffle(World w, Group g, Vector3 centre)
        {
            float x = centre.x + Random.Range(-18f, 18f), zz = centre.z + Random.Range(-18f, 18f);
            if (!Settings.Roam) // keep to its own area
            {
                Rect b = g.Bounds;
                x = Mathf.Clamp(x, b.xMin - 16f, b.xMax + 16f);
                zz = Mathf.Clamp(zz, b.yMin - 16f, b.yMax + 16f);
            }
            return new Vector3(x, w.GetHeight(Mathf.FloorToInt(x), Mathf.FloorToInt(zz)) + 1f, zz);
        }

        private static Vector2 Rotate(Vector2 v, float degrees)
        {
            float r = degrees * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        /// <summary>
        /// Zomboid: a loud noise calls in the zombies of the areas around it that aren't on screen
        /// (in buildings by day, or simply not loaded yet), any district including farms and the
        /// wilderness. Up to want of them come out of sight, within reach of a player, and head for
        /// the noise (running if run). Each is booked on its own area's line, so nothing is created:
        /// an area that's been cleared sends nobody. Returns how many came.
        /// </summary>
        public static int CallIn(World w, Vector3 noise, float radius, int want, int ticks, bool run)
        {
            if (want <= 0 || w == null) return 0;
            if (w.aiDirector?.BloodMoonComponent != null && w.aiDirector.BloodMoonComponent.BloodMoonActive) return 0;
            int cap = GamePrefs.GetInt(EnumGamePrefs.MaxSpawnedZombies);
            int room = Mathf.FloorToInt(cap * (1f - Settings.StreetsReserve)) - GameStats.GetInt(EnumGameStats.EnemyCount);
            want = Mathf.Min(want, room);
            int came = 0;
            foreach (ChunkAreaBiomeSpawnData sd in Population.AreasNear(w, noise, radius))
            {
                if (came >= want) break;
                if (sd?.chunk == null || Settings.ReclaimedSafe && Population.HasFlag(sd, Population.ReclaimedKey)) continue;
                Population.EnsureInit(w, sd);
                if (Population.Available(w, sd) <= 0) continue;
                long key = Population.KeyOf(sd);
                Group g = null;
                for (int tries = 0; came < want && tries < want + 2; tries++)
                {
                    Vector3 pos;
                    bool placed = g != null && NextTo(w, g.Anchor, out pos) || OpenSpot(w, sd, out pos);
                    if (!placed) break;
                    if (!Population.Reserve(w, sd, out int idHash, out string group)) break;
                    int classId = EntityGroups.GetRandomFromGroup(group, ref lastClassId);
                    if (classId == 0 || !EntityClass.list.ContainsKey(classId)) { sd.DecCount(idHash, false); break; }
                    Entity e = EntityFactory.CreateEntity(classId, pos, new Vector3(0f, Random.Range(0f, 360f), 0f));
                    if (e == null) { sd.DecCount(idHash, false); break; }
                    e.SetSpawnerSource(EnumSpawnerSource.Biome, sd.chunk.Key, idHash);
                    w.SpawnEntityInWorld(e);
                    if (g == null)
                    {
                        g = new Group { Area = key, Bounds = sd.area, Anchor = pos, Left = 0, Created = Time.time, NextDrift = Time.time + Random.Range(40f, 90f) };
                        groups.Add(g);
                    }
                    g.Members.Add(e.entityId);
                    memberOf[e.entityId] = g;
                    if (e is EntityAlive z)
                    {
                        float err = (pos - noise).magnitude * 0.15f;
                        Vector3 spot = noise + new Vector3(Random.Range(-err, err), 0f, Random.Range(-err, err));
                        z.SetInvestigatePosition(spot, ticks, run);
                        Herds.Heard(z, spot, pos);
                    }
                    came++;
                }
            }
            return came;
        }

        /// <summary>
        /// A herd on the move reached a player: up to want of the area's own zombies come out of sight as
        /// one group and walk on toward target, where they stay (Herds: home = target). Booked on the
        /// area's line like any street zombie. Returns how many came.
        /// </summary>
        public static int SendHerd(World w, ChunkAreaBiomeSpawnData sd, Vector3 target, int want)
        {
            if (want <= 0 || w == null || sd?.chunk == null) return 0;
            if (w.aiDirector?.BloodMoonComponent != null && w.aiDirector.BloodMoonComponent.BloodMoonActive) return 0;
            int cap = GamePrefs.GetInt(EnumGamePrefs.MaxSpawnedZombies);
            want = Mathf.Min(want, Mathf.FloorToInt(cap * (1f - Settings.StreetsReserve)) - GameStats.GetInt(EnumGameStats.EnemyCount));
            Population.EnsureInit(w, sd);
            long key = Population.KeyOf(sd);
            Group g = null;
            int came = 0;
            for (int tries = 0; came < want && tries < want + 4; tries++)
            {
                Vector3 pos;
                bool placed = g != null && NextTo(w, g.Anchor, out pos) || OpenSpot(w, sd, out pos);
                if (!placed) continue;
                if (!Population.Reserve(w, sd, out int idHash, out string group)) break;
                int classId = EntityGroups.GetRandomFromGroup(group, ref lastClassId);
                if (classId == 0 || !EntityClass.list.ContainsKey(classId)) { sd.DecCount(idHash, false); break; }
                Entity e = EntityFactory.CreateEntity(classId, pos, new Vector3(0f, Random.Range(0f, 360f), 0f));
                if (e == null) { sd.DecCount(idHash, false); break; }
                e.SetSpawnerSource(EnumSpawnerSource.Biome, sd.chunk.Key, idHash);
                w.SpawnEntityInWorld(e);
                if (g == null)
                {
                    g = new Group { Area = key, Bounds = sd.area, Anchor = pos, Left = 0, Created = Time.time, NextDrift = Time.time + 240f };
                    groups.Add(g);
                }
                g.Members.Add(e.entityId);
                memberOf[e.entityId] = g;
                if (e is EntityAlive z)
                {
                    Vector3 spot = target + new Vector3(Random.Range(-8f, 8f), 0f, Random.Range(-8f, 8f));
                    z.SetInvestigatePosition(spot, 3600, false);
                    Herds.Heard(z, spot, spot);
                }
                came++;
            }
            return came;
        }

        public static void Reset()
        {
            forming.Clear();
            groups.Clear();
            memberOf.Clear();
            live.Clear(); overBefore.Clear(); overNow.Clear(); fixes.Clear();
            spawnTimer = driftTimer = recountTimer = 0f;
            playerIndex = 0;
        }
    }

    /// <summary>
    /// Open-world zombies stay loaded while a player is within StreetsRadius (vanilla lets them go
    /// after about 90 s with nobody within 80 m), so a filled street stays filled as you cross it.
    /// </summary>
    [HarmonyPatch(typeof(EntityAlive), nameof(EntityAlive.CheckDespawn))]
    public static class Patch_StreetsStayLoaded
    {
        public static void Prefix(EntityAlive __instance)
        {
            if (!Settings.Streets || __instance.isEntityRemote || __instance.despawnDelayCounter != 19) return; // only on vanilla's check tick
            if (!(__instance is EntityEnemy) || !Zones.IsZombie(__instance) || __instance.GetSpawnerSource() != EnumSpawnerSource.Biome) return; // animals despawn as usual
            if (__instance.world.GetClosestPlayer(__instance, Settings.StreetsRadius, false) != null)
                __instance.ticksNoPlayerAdjacent = 0;
        }
    }
}
