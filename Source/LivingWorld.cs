using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Buildings spill into the street. Loud noise (a handful of gunshots or an explosion) right next to
    /// a building wakes one of its unopened rooms; those sleepers spawn awake and head for the noise,
    /// look around, and in time wander back inside (Herds.Heard). They are the building's own counted
    /// occupants, not new zombies. The building's noise heat fades: it halves every 30 s of quiet, so
    /// only a fight wakes a room, not a few shots spread over days.
    /// </summary>
    public static class Spill
    {
        private const float HalfLife = 30f;
        private static readonly Dictionary<int, float> loudness = new Dictionary<int, float>();
        private static readonly Dictionary<int, float> heardAt = new Dictionary<int, float>();
        private static readonly Dictionary<int, float> cooldown = new Dictionary<int, float>();
        private static readonly Dictionary<SleeperVolume, Vector3> pending = new Dictionary<SleeperVolume, Vector3>();
        private static readonly List<PrefabInstance> pis = new List<PrefabInstance>();

        public static void OnNoise(World w, Vector3 pos, float value)
        {
            if (!Settings.Spill || value <= 0f) return;
            pis.Clear();
            int x = Mathf.FloorToInt(pos.x), z = Mathf.FloorToInt(pos.z);
            w.GetPOIsAtXZ(x - 30, x + 30, z - 30, z + 30, pis);
            foreach (PrefabInstance pi in pis)
            {
                if (pi.sleeperVolumes.Count == 0) continue;
                float now = Time.time;
                float l = value;
                if (loudness.TryGetValue(pi.id, out float v) && heardAt.TryGetValue(pi.id, out float t))
                    l += v * Mathf.Pow(0.5f, (now - t) / HalfLife);
                heardAt[pi.id] = now;
                if (l < Settings.SpillHeat) { loudness[pi.id] = l; continue; }
                loudness[pi.id] = 0f;
                if (cooldown.TryGetValue(pi.id, out float until) && Time.time < until) continue;
                cooldown[pi.id] = Time.time + 60f;
                Wake(w, pi, pos);
            }
            pis.Clear();
        }

        private static void Wake(World w, PrefabInstance pi, Vector3 noisePos)
        {
            EntityPlayer player = w.GetClosestPlayer(noisePos, 80f, false);
            if (player == null) return;
            // Street tiles (rwg_tile_*) have their "rooms" out in the open: waking one spawns zombies in plain sight.
            if (pi.prefab?.PrefabName != null && pi.prefab.PrefabName.StartsWith("rwg_tile_")) return;
            SleeperVolume best = null;
            float bestD = float.MaxValue;
            foreach (SleeperVolume v in pi.sleeperVolumes)
            {
                if (v.wasCleared || v.isSpawned || v.isSpawning || pending.ContainsKey(v)) continue;
                Vector3 c = (v.BoxMin.ToVector3() + v.BoxMax.ToVector3()) * 0.5f;
                if (NearOrSeen(w, c)) continue; // sleepers appear in place: never next to a player or in view
                float d = (c - noisePos).sqrMagnitude;
                if (d < bestD) { bestD = d; best = v; }
            }
            if (best == null) return;
            pending[best] = noisePos;
            best.playerTouchedToUpdate = player; // the volume populates on its next tick
            if (Settings.Debug) Log.Out($"[Attrition] Noise wakes {pi.prefab.PrefabName} room {best.BoxMin}");
        }

        /// <summary>A room within 20 m of a player, or within 40 m and in their view.</summary>
        private static bool NearOrSeen(World w, Vector3 c)
        {
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (p == null || p.IsDead()) continue;
                float d2 = (p.position - c).sqrMagnitude;
                if (d2 < 400f || d2 < 1600f && p.IsInViewCone(c)) return true;
            }
            return false;
        }

        public static bool TryGetTarget(SleeperVolume v, out Vector3 target) => pending.TryGetValue(v, out target);

        public static void Done(SleeperVolume v) => pending.Remove(v);

        public static void Clear() { loudness.Clear(); heardAt.Clear(); cooldown.Clear(); pending.Clear(); }
    }

    [HarmonyPatch(typeof(SleeperVolume), nameof(SleeperVolume.AddEnemyToWorld))]
    public static class Patch_SpillWake
    {
        public static void Postfix(SleeperVolume __instance, EntityAlive zombie)
        {
            if (zombie == null || !Spill.TryGetTarget(__instance, out Vector3 target)) return;
            zombie.ConditionalTriggerSleeperWakeUp();
            Vector3 home = zombie.position; // its room: where it goes back to once it loses interest
            zombie.SetInvestigatePosition(target, 6000);
            Herds.Heard(zombie, target, home);
        }
    }

    [HarmonyPatch(typeof(SleeperVolume), nameof(SleeperVolume.UpdateSpawn))]
    public static class Patch_SpillDone
    {
        public static void Postfix(SleeperVolume __instance)
        {
            if (!__instance.isSpawning) Spill.Done(__instance);
        }
    }

    /// <summary>
    /// The slow siege. Once per in-game day, zombies drift from the surrounding region into the areas
    /// around each player's bedroll: siegeBase + siegePerWeek x weeks survived per day, up to siegeMax.
    /// Drawn only from existing population, so a depleted region stops sending. If the base isn't
    /// loaded (you're away), the drift is owed and arrives when you return.
    /// </summary>
    public static class Siege
    {
        private static int lastDay = -1;
        private static float timer;
        private static readonly Dictionary<int, int> owed = new Dictionary<int, int>();

        public static void Tick(World w, float dt)
        {
            if (!Settings.Siege) return;
            timer += dt;
            if (timer < 5f) return; // a day's drift can wait a few seconds; owed bases are checked this often
            timer = 0f;
            int day = GameUtils.WorldTimeToDays(w.worldTime);
            if (lastDay < 0) { lastDay = day; return; }

            bool newDay = day > lastDay;
            if (newDay)
            {
                int perDay = Mathf.Min(Settings.SiegeMax, Settings.SiegeBase + Settings.SiegePerWeek * (day / 7));
                var list = GameManager.Instance.GetPersistentPlayerList()?.Players;
                if (list != null)
                    foreach (var ppd in list.Values)
                        if (ppd.HasBedrollPos)
                            owed[ppd.EntityId] = Mathf.Min((owed.TryGetValue(ppd.EntityId, out int o) ? o : 0) + perDay * (day - lastDay), Settings.SiegeMax * 7);
                lastDay = day;
            }
            if (owed.Count == 0) return;

            var done = new List<int>();
            foreach (var kv in new List<KeyValuePair<int, int>>(owed))
            {
                PersistentPlayerData ppd = GameManager.Instance.GetPersistentPlayerList()?.GetPlayerDataFromEntityID(kv.Key);
                if (ppd == null || !ppd.HasBedrollPos) { done.Add(kv.Key); continue; }
                Vector3 home = ppd.BedrollPos.ToVector3();
                ChunkAreaBiomeSpawnData target = Population.AreaAt(w, home);
                if (target == null) continue; // base not loaded: keep owing
                float fort = Fortification(w, ppd.BedrollPos);
                int want = Mathf.RoundToInt(kv.Value * (1f - fort));
                int moved = want > 0 ? Drift(w, target, home, want) : 0;
                if (fort > 0f && Settings.Debug) Log.Out($"[Attrition] Siege at {ppd.BedrollPos}: fortifications cut it by {fort * 100f:0}% ({kv.Value} -> {want})");
                if (moved > 0 && Settings.Debug) Log.Out($"[Attrition] Siege: {moved} zombies drifted toward base at {ppd.BedrollPos}");
                if (moved > 0)
                {
                    EntityPlayer p = w.GetEntity(kv.Key) as EntityPlayer;
                    if (p != null && (p.position - home).magnitude < 150f)
                        GameManager.ShowTooltipMP(p, Loc.Get("attritionSiege", "Something is drawn to your camp. More of them are out there tonight."));
                }
                done.Add(kv.Key); // whatever couldn't be supplied is lost: the region is empty
            }
            foreach (int id in done) owed.Remove(id);
        }

        private static int Drift(World w, ChunkAreaBiomeSpawnData target, Vector3 home, int want)
        {
            int moved = 0;
            var sources = Population.AreasNear(w, home, Settings.SiegeRadius);
            sources.Sort((a, b) => Population.Available(w, b).CompareTo(Population.Available(w, a)));
            foreach (var src in sources)
            {
                if (src == target) continue;
                Population.EnsureInit(w, src);
                while (moved < want && Population.Available(w, src) > 0 && Population.Take(w, src))
                {
                    if (!Population.Give(w, target)) { Population.Give(w, src); return moved; }
                    moved++;
                }
                if (moved >= want) break;
            }
            return moved;
        }

        /// <summary>
        /// Barricades slow the siege: built blocks within fortRadius of the bedroll (walls, floors, spikes,
        /// fences, doors, barricade boards...; not terrain or nature) cut the daily drift, up to fortMax at fortBlocks blocks.
        /// </summary>
        public static float Fortification(World w, Vector3i bed)
        {
            if (Settings.FortBlocks <= 0) return 0f;
            int r = Settings.FortRadius, n = 0;
            for (int x = -r; x <= r; x++)
                for (int z = -r; z <= r; z++)
                    for (int y = -2; y <= 8; y++)
                    {
                        BlockValue b = w.GetBlock(bed + new Vector3i(x, y, z));
                        if (b.isair) continue;
                        Block blk = b.Block;
                        if (blk == null || blk.shape != null && blk.shape.IsTerrain()) continue;
                        bool barricade = blk.GetBlockName() == "attritionBarricade"; // a plate, so a decoration, but it's what fortifying is
                        if (!barricade && (blk.IsDecoration || blk.IsTerrainDecoration || Regrowth.KindOf(blk) != Regrowth.Kind.None)) continue;
                        n++;
                    }
            return Mathf.Min(Settings.FortMax, (float)n / Settings.FortBlocks * Settings.FortMax);
        }

        public static void Reset() { lastDay = -1; timer = 0f; owed.Clear(); }
    }
}
