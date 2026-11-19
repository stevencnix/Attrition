using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Packed streets. Vanilla only spawns open-world zombies into the 80 m areas touching a box 40 m
    /// around each player, a few at a time, so a city fills in around you instead of being full when
    /// you arrive. Here every town area (downtown, commercial, residential, military) within
    /// StreetsRadius of a player is filled with its own counted zombies, nearest areas first, in loose
    /// groups of 1 to StreetsGroupMax that stand about and drift. Nothing is created: each zombie is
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
            public readonly List<int> Members = new List<int>();
        }

        private const int MinDistance = 40;   // never closer than this to a player
        private const float HiddenWithin = 60f; // nor in a player's view this close
        private static readonly Dictionary<long, Group> forming = new Dictionary<long, Group>(); // area -> group still being placed
        private static readonly List<Group> groups = new List<Group>();
        private static float spawnTimer, driftTimer;
        private static int playerIndex, lastClassId = -1;

        public static void Tick(World w, float dt)
        {
            if (!Settings.Streets || w == null) return;
            driftTimer += dt;
            if (driftTimer >= 5f) { driftTimer = 0f; Drift(w); }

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

        private static bool IsStreet(World w, ChunkAreaBiomeSpawnData sd)
        {
            Zone z = Population.ZoneOf(w, sd);
            if (z != Zone.Downtown && z != Zone.Commercial && z != Zone.Residential && z != Zone.Military) return false;
            return !Population.HasFlag(sd, Population.ReclaimedKey);
        }

        private static bool SpawnIn(World w, ChunkAreaBiomeSpawnData sd)
        {
            Population.EnsureInit(w, sd);
            if (!Population.CanSpawnAny(w, sd)) return false;

            long key = Population.KeyOf(sd);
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
            g.Left--;
            if (g.Left <= 0) forming.Remove(key);
            return true;
        }

        /// <summary>Mostly ones and twos, now and then a knot of five or six.</summary>
        private static int GroupSize() =>
            Mathf.Clamp(1 + Mathf.FloorToInt(-Mathf.Log(Mathf.Max(1e-4f, Random.value)) * 1.6f), 1, Settings.StreetsGroupMax);

        private static bool OpenSpot(World w, ChunkAreaBiomeSpawnData sd, out Vector3 pos)
        {
            for (int i = 0; i < 4; i++)
                if (w.GetRandomSpawnPositionInAreaMinMaxToPlayers(sd.area, MinDistance, 0, true, out pos, out _) && !Seen(w, pos))
                    return true;
            pos = Vector3.zero;
            return false;
        }

        private static bool NextTo(World w, Vector3 anchor, out Vector3 pos)
        {
            for (int i = 0; i < 3; i++)
                if (w.GetRandomSpawnPositionMinMaxToPosition(anchor, 1, 5, MinDistance, true, out pos, -1, true, 10) && !Seen(w, pos))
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
                Vector3 sum = Vector3.zero;
                int n = 0;
                for (int i = g.Members.Count - 1; i >= 0; i--)
                {
                    EntityAlive z = w.GetEntity(g.Members[i]) as EntityAlive;
                    if (z == null || z.IsDead() || z.IsDespawned) { g.Members.RemoveAt(i); continue; }
                    if (prey == null && z.GetAttackTarget() is EntityPlayer ep) prey = ep;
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
                    foreach (int id in g.Members)
                        if (w.GetEntity(id) is EntityAlive z && z.GetAttackTarget() == null && (z.position - centre).sqrMagnitude < 900f)
                            z.SetInvestigatePosition(prey.position, 400, false);
                    g.NextDrift = now + 30f;
                    continue;
                }

                if (now < g.NextDrift) continue;
                g.NextDrift = now + Random.Range(40f, 120f);
                if (Random.value < 0.35f) continue; // stay put this time

                Rect b = g.Bounds;
                float x = Mathf.Clamp(centre.x + Random.Range(-18f, 18f), b.xMin - 16f, b.xMax + 16f);
                float zz = Mathf.Clamp(centre.z + Random.Range(-18f, 18f), b.yMin - 16f, b.yMax + 16f);
                Vector3 spot = new Vector3(x, w.GetHeight(Mathf.FloorToInt(x), Mathf.FloorToInt(zz)) + 1f, zz);
                foreach (int id in g.Members)
                {
                    if (!(w.GetEntity(id) is EntityAlive z) || z.GetAttackTarget() != null || z.HasInvestigatePosition) continue;
                    z.SetInvestigatePosition(spot + new Vector3(Random.Range(-3f, 3f), 0f, Random.Range(-3f, 3f)), 1200, false);
                }
            }
        }

        public static void Reset()
        {
            forming.Clear();
            groups.Clear();
            spawnTimer = driftTimer = 0f;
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
            if (!(__instance is EntityEnemy) || __instance.GetSpawnerSource() != EnumSpawnerSource.Biome) return;
            if (__instance.world.GetClosestPlayer(__instance, Settings.StreetsRadius, false) != null)
                __instance.ticksNoPlayerAdjacent = 0;
        }
    }
}
