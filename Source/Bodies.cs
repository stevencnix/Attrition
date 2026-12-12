using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Bodies pile up. Every zombie killed leaves a body in its 80 m area. After rotHours game hours a
    /// body starts to rot, and rotting bodies rot away by half every halfLifeDays. While a player is near,
    /// an area's rotting bodies give off a smell that builds the same area heat noise does (Patch_NoiseMigration),
    /// so a street you mowed down draws zombies in from the neighbourhood. Standing among stenchAt or more
    /// rotting bodies gives the Stench (slower stamina regen) and a small chance of dysentery each tick.
    /// Fire burns them: a molotov's (or any fire) explosion burns up to burnPerFire bodies of its area, any
    /// other explosion destroys a few. Reclaiming an area buries its dead.
    /// Kept per area as a pseudo spawn entry saved with the chunk: count = fresh bodies, maxCount = rotting
    /// (each at most 255), delayWorldTime = when they were last aged. Server side.
    /// </summary>
    public static class Bodies
    {
        public static readonly int Key = "attrition.bodies".GetHashCode();
        public const int BlastBodies = 8;
        private static readonly HashSet<ChunkAreaBiomeSpawnData> near = new HashSet<ChunkAreaBiomeSpawnData>();
        private static readonly Dictionary<int, float> warned = new Dictionary<int, float>();
        private static float timer;

        /// <summary>Fresh and rotting bodies of an area, aged to now.</summary>
        public static void Get(World w, ChunkAreaBiomeSpawnData sd, out int fresh, out int rotting)
        {
            fresh = rotting = 0;
            if (sd == null || !sd.entitesSpawned.TryGetValue(Key, out ChunkAreaBiomeSpawnData.CountsAndTime v)) return;
            fresh = v.count;
            rotting = v.maxCount;
            ulong now = w.worldTime;
            if (now <= v.delayWorldTime) return;
            float hours = (now - v.delayWorldTime) / 1000f; // 1000 world time = 1 game hour
            if (hours < 0.25f) return;
            int turned = fresh > 0 ? Mathf.Min(fresh, Mathf.FloorToInt(fresh * Mathf.Clamp01(hours / Mathf.Max(0.1f, Settings.BodiesRotHours)) + Random.value)) : 0;
            float keep = Mathf.Pow(0.5f, hours / (24f * Mathf.Max(0.1f, Settings.BodiesHalfLifeDays)));
            fresh -= turned;
            rotting = Mathf.Min(255, Mathf.FloorToInt(rotting * keep + Random.value) + turned);
            Set(sd, fresh, rotting, now);
        }

        private static void Set(ChunkAreaBiomeSpawnData sd, int fresh, int rotting, ulong now)
        {
            fresh = Mathf.Clamp(fresh, 0, 255);
            rotting = Mathf.Clamp(rotting, 0, 255);
            if (fresh == 0 && rotting == 0) { if (sd.entitesSpawned.Remove(Key)) sd.chunk.isModified = true; return; }
            sd.entitesSpawned[Key] = new ChunkAreaBiomeSpawnData.CountsAndTime(fresh, rotting, now);
            sd.chunk.isModified = true;
        }

        public static void OnKilled(ref ModEvents.SEntityKilledData data)
        {
            if (!Settings.Bodies || !(data.KilledEntitiy is EntityEnemy z) || !Zones.IsZombie(z)) return;
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            World w = z.world;
            ChunkAreaBiomeSpawnData sd = w != null ? Population.AreaAt(w, z.position) : null;
            if (sd == null) return;
            Get(w, sd, out int fresh, out int rotting);
            Set(sd, fresh + 1, rotting, w.worldTime);
        }

        /// <summary>Remove up to n bodies (rotting first) from the area. Returns how many went.</summary>
        public static int Remove(World w, ChunkAreaBiomeSpawnData sd, int n)
        {
            Get(w, sd, out int fresh, out int rotting);
            int r = Mathf.Min(n, rotting), f = Mathf.Min(n - r, fresh);
            if (r + f > 0) Set(sd, fresh - f, rotting - r, w.worldTime);
            return r + f;
        }

        public static void Tick(World w, float dt)
        {
            if (!Settings.Bodies) return;
            timer += dt;
            if (timer < 30f) return;
            timer = 0f;

            near.Clear();
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (p.IsDead()) continue;
                foreach (ChunkAreaBiomeSpawnData sd in Population.AreasNear(w, p.position, 120f)) near.Add(sd);
                Stench(w, p);
            }
            foreach (ChunkAreaBiomeSpawnData sd in near)
            {
                Get(w, sd, out _, out int rotting);
                if (rotting > 0 && Settings.BodiesSmell > 0f)
                    Patch_NoiseMigration.AddHeat(sd, rotting * Settings.BodiesSmell);
            }
            near.Clear();
        }

        private static void Stench(World w, EntityPlayer p)
        {
            ChunkAreaBiomeSpawnData sd = Population.AreaAt(w, p.position);
            if (sd == null) return;
            Get(w, sd, out _, out int rotting);
            if (rotting < Settings.BodiesStenchAt) return;
            p.Buffs.AddBuff("buffAttritionStench");
            if (!warned.TryGetValue(p.entityId, out float t) || Time.time - t > 600f)
            {
                warned[p.entityId] = Time.time;
                GameManager.ShowTooltipMP(p, Loc.Format("attritionStench",
                    "The stench of rot: about {0} bodies here. It draws them in and can make you sick. Burn them or move on.", rotting));
            }
            if (Random.value < rotting * Settings.BodiesSickPerBody && !p.Buffs.HasBuff("buffDysenteryMain"))
                p.Buffs.AddBuff("buffDysenteryCatchFood");
        }

        public static void Clear() { warned.Clear(); near.Clear(); timer = 0f; }
    }

    /// <summary>Fire burns bodies; other explosions destroy a few.</summary>
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.ExplosionServer))]
    public static class Patch_BodiesBurn
    {
        public static void Postfix(Vector3 _worldPos, ExplosionData _explosionData, ItemValue _itemValueExplosionSource)
        {
            if (!Settings.Bodies) return;
            World w = GameManager.Instance?.World;
            ChunkAreaBiomeSpawnData sd = w != null ? Population.AreaAt(w, _worldPos) : null;
            if (sd == null || !sd.entitesSpawned.ContainsKey(Bodies.Key)) return;
            bool fire = _explosionData.BuffActions != null && _explosionData.BuffActions.Exists(b => b != null && b.StartsWith("buffBurning"))
                || _itemValueExplosionSource?.ItemClass?.Name?.Contains("Molotov") == true;
            int gone = Bodies.Remove(w, sd, fire ? Settings.BodiesBurnPerFire : Bodies.BlastBodies);
            if (Settings.Debug && gone > 0) Log.Out($"[Attrition] {(fire ? "Fire burned" : "Blast destroyed")} {gone} bodies in area {sd.area.x},{sd.area.y}");
        }
    }
}
