using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Bodies pile up. What counts is the corpse blocks you can see (Corpses): after rotHours game hours they
    /// rot, and when they're bones, burnt, butchered or gone, so is the smell. With corpses off there's only a
    /// count for each 80 m area, which rots away by half every halfLifeDays. While a player is near,
    /// an area's rotting bodies give off a smell that builds the same area heat noise does (Patch_NoiseMigration),
    /// so a street you mowed down draws zombies in from the neighbourhood. Standing among stenchAt or more
    /// rotting bodies gives the Stench (slower stamina regen) and a small chance of dysentery each tick.
    /// Fire burns them: a molotov's (or any fire) explosion burns up to burnPerFire bodies within 5 m.
    /// Reclaiming an area buries its dead.
    /// With corpses off, kept per area as a pseudo spawn entry saved with the chunk: count = fresh bodies, maxCount = rotting
    /// (each at most 255), delayWorldTime = when they were last aged. Server side.
    /// </summary>
    public static class Bodies
    {
        public static readonly int Key = "attrition.bodies".GetHashCode();
        public const int BlastBodies = 8;
        public const float StenchReach = 30f, FireReach = 5f;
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
            if (!Settings.Bodies || Settings.BodiesCorpses || !(data.KilledEntitiy is EntityEnemy z) || !Zones.IsZombie(z)) return;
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
            if (sd == null) return 0;
            if (Settings.BodiesCorpses)
            {
                List<Vector3i> go = Corpses.InArea(w, sd).OrderBy(b => b.Rotting ? 0 : b.Bones ? 2 : 1).Take(n).Select(b => b.Pos).ToList();
                Corpses.Clear(w, go);
                return go.Count;
            }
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
                int rotting;
                if (Settings.BodiesCorpses)
                {
                    if (sd.entitesSpawned.Remove(Key)) sd.chunk.isModified = true; // the old count outlived the bodies
                    rotting = Corpses.Trim(w, sd).Count(b => b.Rotting);
                }
                else Get(w, sd, out _, out rotting);
                if (rotting > 0 && Settings.BodiesSmell > 0f)
                    Patch_NoiseMigration.AddHeat(sd, rotting * Settings.BodiesSmell);
            }
            near.Clear();
        }

        private static void Stench(World w, EntityPlayer p)
        {
            int rotting;
            if (Settings.BodiesCorpses) rotting = Corpses.RottingNear(w, p.position, StenchReach);
            else
            {
                ChunkAreaBiomeSpawnData sd = Population.AreaAt(w, p.position);
                if (sd == null) return;
                Get(w, sd, out _, out rotting);
            }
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

    /// <summary>
    /// Vanilla removes a zombie's ragdoll 30 s after it dies and leaves nothing behind (its CorpseBlock
    /// property is no longer read). Leave a corpse block where it lay instead: saved with the chunk, so a
    /// street you cleared stays littered until they rot away (BlockAttritionCorpse). Butcher them for
    /// rotting flesh, nitrate and bone; blades, fire and explosions break them. Not inside land claims or trader areas, and not when the corpse was hacked
    /// apart (DeadBodyHitPoints used up).
    /// </summary>
    [HarmonyPatch(typeof(World), nameof(World.unloadEntity))]
    public static class Patch_BodiesCorpseBlock
    {
        private static readonly string[] Blocks = { "attritionCorpse1", "attritionCorpse2", "attritionCorpse3" };
        private static readonly Vector3i[] Around =
        {
            Vector3i.zero, new Vector3i(1, 0, 0), new Vector3i(-1, 0, 0), new Vector3i(0, 0, 1), new Vector3i(0, 0, -1),
            new Vector3i(1, 0, 1), new Vector3i(-1, 0, 1), new Vector3i(1, 0, -1), new Vector3i(-1, 0, -1),
        };

        public static void Prefix(World __instance, Entity _e, EnumRemoveEntityReason _reason)
        {
            if (!Settings.Bodies || !Settings.BodiesCorpses || _reason != EnumRemoveEntityReason.Killed) return;
            if (!(_e is EntityEnemy z) || z.isEntityRemote || !z.IsDead() || !Zones.IsZombie(z)) return;
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            int hp = EntityClass.list.TryGetValue(z.entityClass, out EntityClass ec) ? ec.DeadBodyHitPoints : 0;
            if (hp > 0 && z.DeathHealth <= -hp) return; // hacked apart
            try { Place(__instance, Where(z)); }
            catch (System.Exception ex) { if (Settings.Debug) Log.Warning($"[Attrition] Corpse block: {ex.Message}"); }
        }

        private static Vector3 Where(EntityAlive z)
        {
            Transform pelvis = z.emodel != null ? z.emodel.GetPelvisTransform() : null;
            return pelvis != null ? pelvis.position + Origin.position : z.position;
        }

        private static void Place(World w, Vector3 at)
        {
            Vector3i c = World.worldToBlockPos(at);
            if (!(w.GetChunkFromWorldPos(c) is Chunk) || w.IsWithinTraderArea(c) || Claimed(c)) return;
            foreach (Vector3i d in Around)
                for (int y = 1; y >= -2; y--)
                {
                    Vector3i pos = c + d + new Vector3i(0, y, 0);
                    if (pos.y < 1 || pos.y > 253 || !w.GetBlock(pos).isair || w.IsWater(pos)) continue;
                    BlockValue below = w.GetBlock(pos + Vector3i.down);
                    if (below.isair || below.Block?.shape == null || !below.Block.shape.IsSolidCube) continue;
                    BlockValue bv = Block.GetBlockValue(Blocks[Random.Range(0, Blocks.Length)]);
                    if (bv.isair) return;
                    bv.rotation = (byte)Random.Range(0, 4);
                    bv = BlockAttritionCorpse.Stamp(bv, w.worldTime);
                    w.SetBlockRPC(new BlockValueRef(pos.x, pos.y, pos.z), bv);
                    ChunkAreaBiomeSpawnData sd = Population.AreaAt(w, pos.ToVector3Center());
                    if (sd != null) Corpses.Trim(w, sd);
                    return;
                }
        }

        private static bool Claimed(Vector3i pos)
        {
            var players = GameManager.Instance.GetPersistentPlayerList()?.Players?.Values;
            if (players == null) return false;
            int half = GameStats.GetInt(EnumGameStats.LandClaimSize) / 2;
            return players.Where(p => p.LPBlocks != null).SelectMany(p => p.LPBlocks)
                .Any(lp => Mathf.Abs(lp.x - pos.x) <= half && Mathf.Abs(lp.z - pos.z) <= half);
        }
    }

    /// <summary>Fire burns bodies; other explosions destroy a few.</summary>
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.ExplosionServer))]
    public static class Patch_BodiesBurn
    {
        public static void Postfix(Vector3 _worldPos, ExplosionData _explosionData, ItemValue _itemValueExplosionSource)
        {
            if (!Settings.Bodies) return;
            World w = GameManager.Instance?.World;
            if (w == null || !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            bool fire = _explosionData.BuffActions != null && _explosionData.BuffActions.Exists(b => b != null && b.StartsWith("buffBurning"))
                || _itemValueExplosionSource?.ItemClass?.Name?.Contains("Molotov") == true;
            if (Settings.BodiesCorpses)
            {
                if (!fire) return; // a blast breaks the blocks it reaches by itself
                int burnt = Corpses.Burn(w, _worldPos, Bodies.FireReach, Settings.BodiesBurnPerFire);
                if (burnt == 0) return;
                Log.Out($"[Attrition] Fire burned {burnt} bodies at {_worldPos.x:0},{_worldPos.z:0}");
                foreach (EntityPlayer p in w.GetPlayers())
                    if (p != null && (p.position - _worldPos).magnitude < 60f)
                        GameManager.ShowTooltipMP(p, Loc.Format("attritionBurned", "Burned: {0} bodies.", burnt));
                return;
            }
            ChunkAreaBiomeSpawnData sd = Population.AreaAt(w, _worldPos);
            if (sd == null || !sd.entitesSpawned.ContainsKey(Bodies.Key)) return;
            int gone = Bodies.Remove(w, sd, fire ? Settings.BodiesBurnPerFire : Bodies.BlastBodies);
            if (Settings.Debug && gone > 0) Log.Out($"[Attrition] {(fire ? "Fire burned" : "Blast destroyed")} {gone} bodies in area {sd.area.x},{sd.area.y}");
        }
    }
}
