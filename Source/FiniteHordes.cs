using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Blood moons are drawn from the local population. Every horde zombie is taken from a nearby
    /// area that still has unspawned zombies; when the region is empty, the horde stops growing.
    /// Zombie types still follow vanilla's game stage. Bases next to cities face huge hordes; a cleared
    /// region faces almost none.
    /// </summary>
    [HarmonyPatch(typeof(AIDirectorBloodMoonParty), nameof(AIDirectorBloodMoonParty.SpawnZombie))]
    public static class Patch_FiniteBloodMoon
    {
        private static float nextNoticeTime;

        public static bool Prefix(World _world, EntityPlayer _target, ref bool __result, out ChunkAreaBiomeSpawnData __state)
        {
            __state = null;
            if (!Settings.FiniteBloodMoons || _target == null) return true;

            foreach (ChunkAreaBiomeSpawnData sd in Population.AreasNear(_world, _target.position, Settings.BloodMoonDrawRadius))
            {
                Population.EnsureInit(_world, sd);
                if (Population.Available(_world, sd) > 0) { __state = sd; return true; }
            }

            // Nobody left to come.
            __result = false;
            if (Time.time >= nextNoticeTime)
            {
                nextNoticeTime = Time.time + 120f;
                GameManager.ShowTooltipMP(_target, Loc.Get("attritionHordeThin", "The night is quiet. Nothing is left nearby to answer the blood moon."));
            }
            return false;
        }

        public static void Postfix(AIDirectorBloodMoonParty __instance, World _world, bool __result, ChunkAreaBiomeSpawnData __state)
        {
            if (__result && __state != null && Population.Take(_world, __state))
            {
                Registry.BloodMoonDrawn++;
                PlaytestLog.BloodMoonDrawnTonight++;
                var list = __instance.zombies;
                if (list.Count > 0) BloodMoonDraws.Drawn(list[list.Count - 1].zombie, __state);
            }
        }
    }

    /// <summary>
    /// The game sends blood moon zombies away by killing them: when nobody in the party is left to
    /// hunt (the player died), when one falls far behind, and when the night ends. Those were not put
    /// down by anyone, so they go back to the area they were drawn from. Only a drawn zombie that
    /// really dies leaves the population for good, and only then can its area count as clear.
    /// </summary>
    public static class BloodMoonDraws
    {
        private static readonly Dictionary<int, long> origin = new Dictionary<int, long>();    // entity id -> area chunk key
        private static readonly Dictionary<long, int> outstanding = new Dictionary<long, int>(); // area chunk key -> drawn, still out
        private static readonly HashSet<int> sentBack = new HashSet<int>();

        public static void Drawn(EntityEnemy z, ChunkAreaBiomeSpawnData sd)
        {
            if (z == null || sd?.chunk == null) return;
            long key = sd.chunk.Key;
            origin[z.entityId] = key;
            outstanding[key] = Outstanding(key) + 1;
        }

        /// <summary>Drawn zombies of this area that are still out on the blood moon.</summary>
        public static int Outstanding(ChunkAreaBiomeSpawnData sd) => sd?.chunk == null ? 0 : Outstanding(sd.chunk.Key);

        private static int Outstanding(long key) => outstanding.TryGetValue(key, out int n) ? n : 0;

        private static bool Release(int id, out long key)
        {
            if (!origin.TryGetValue(id, out key)) return false;
            origin.Remove(id);
            int n = Outstanding(key) - 1;
            if (n > 0) outstanding[key] = n; else outstanding.Remove(key);
            return true;
        }

        private static ChunkAreaBiomeSpawnData AreaOf(World w, long key) =>
            (w?.GetChunkSync(key) as Chunk)?.GetChunkBiomeSpawnData();

        /// <summary>The game killed a drawn zombie to get rid of it: put it back where it came from.</summary>
        public static void SentAway(World w, EntityAlive z)
        {
            if (z == null || !Release(z.entityId, out long key)) return;
            sentBack.Add(z.entityId);
            ChunkAreaBiomeSpawnData home = AreaOf(w, key);
            bool back = home != null && Population.Give(w, home);
            if (!back)
            {
                ChunkAreaBiomeSpawnData here = Population.AreaAt(w, z.position);
                back = here != null && Population.Give(w, here);
            }
            if (back) Registry.BloodMoonDrawn = Mathf.Max(0, Registry.BloodMoonDrawn - 1);
            if (Settings.Debug) Log.Out($"[Attrition] Blood moon zombie {z.entityId} sent away, {(back ? "returned to its area" : "no area to return to")}");
        }

        /// <summary>A zombie left the world. False if it was one the game sent away (not a kill).</summary>
        public static bool Unloaded(World w, Entity e, EnumRemoveEntityReason reason)
        {
            if (sentBack.Remove(e.entityId)) return false;
            if (reason == EnumRemoveEntityReason.Despawned && e is EntityAlive ea) { SentAway(w, ea); sentBack.Remove(e.entityId); return false; }
            if (reason == EnumRemoveEntityReason.Killed && Release(e.entityId, out long key)) Census.Check(w, AreaOf(w, key));
            else if (reason == EnumRemoveEntityReason.Unloaded) Release(e.entityId, out _);
            return true;
        }

        public static void Reset() { origin.Clear(); outstanding.Clear(); sentBack.Clear(); }
    }

    /// <summary>A party zombie with no one left to hunt (or far behind) is killed by the game: send it home instead.</summary>
    [HarmonyPatch(typeof(AIDirectorBloodMoonParty), nameof(AIDirectorBloodMoonParty.SeekTarget))]
    public static class Patch_BloodMoonSeekTarget
    {
        public static void Prefix(AIDirectorBloodMoonParty.ManagedZombie mz, out bool __state) =>
            __state = mz?.zombie != null && !mz.zombie.IsDead();

        public static void Postfix(AIDirectorBloodMoonParty.ManagedZombie mz, bool __state)
        {
            if (__state && mz.zombie != null && mz.zombie.IsDead()) BloodMoonDraws.SentAway(mz.zombie.world, mz.zombie);
        }
    }

    /// <summary>The night ended (or the party emptied): the game kills the party's zombies. Send them home.</summary>
    [HarmonyPatch(typeof(AIDirectorBloodMoonParty), nameof(AIDirectorBloodMoonParty.KillPartyZombies))]
    public static class Patch_BloodMoonKillParty
    {
        public static void Prefix(AIDirectorBloodMoonParty __instance, out List<EntityEnemy> __state)
        {
            __state = new List<EntityEnemy>();
            foreach (var mz in __instance.zombies)
                if (mz?.zombie != null && !mz.zombie.IsDead()) __state.Add(mz.zombie);
        }

        public static void Postfix(List<EntityEnemy> __state)
        {
            foreach (EntityEnemy z in __state)
                if (z != null && z.IsDead()) BloodMoonDraws.SentAway(z.world, z);
        }
    }

    /// <summary>
    /// Screamer and scout waves call zombies that already live nearby instead of creating new ones.
    /// A wave is never larger than the nearby unspawned population; with none left, nothing comes.
    /// </summary>
    [HarmonyPatch(typeof(AIScoutHordeSpawner), nameof(AIScoutHordeSpawner.SpawnUpdate))]
    public static class Patch_FiniteScouts
    {
        public struct State { public int Before; public List<ChunkAreaBiomeSpawnData> Areas; }

        public static bool Prefix(AIScoutHordeSpawner __instance, World world, ref bool __result, out State __state)
        {
            __state = new State { Before = __instance.hordeList.Count };
            if (!Settings.FiniteScreamers) return true;

            var areas = Population.AreasNear(world, __instance.startPos, Settings.ScreamerDrawRadius);
            int available = 0;
            foreach (var sd in areas) { Population.EnsureInit(world, sd); available += Population.Available(world, sd); }
            if (available <= 0)
            {
                __result = true; // wave "done": nothing to call
                return false;
            }
            __state.Areas = areas;
            return true;
        }

        public static void Postfix(AIScoutHordeSpawner __instance, World world, State __state)
        {
            if (__state.Areas == null) return;
            var list = __instance.hordeList;
            for (int i = __state.Before; i < list.Count; i++)
            {
                bool paid = false;
                foreach (var sd in __state.Areas)
                    if (Population.Take(world, sd)) { paid = true; break; }
                if (paid) continue;

                // More spawned than the area could supply: send the extras away again.
                for (int j = list.Count - 1; j >= i; j--)
                {
                    EntityEnemy z = list[j].Zombie;
                    if (z != null) world.RemoveEntity(z.entityId, EnumRemoveEntityReason.Despawned);
                    list.RemoveAt(j);
                }
                break;
            }
        }
    }

    /// <summary>
    /// Noise draws zombies in from the neighbourhood. Activity the AI director hears (gunfire,
    /// explosions, smells) builds heat per area; enough heat moves unspawned zombies from nearby
    /// areas into the noisy one, where they spawn as you stay. Nothing is created, only moved.
    /// </summary>
    [HarmonyPatch(typeof(AIDirector), nameof(AIDirector.NotifyActivity))]
    public static class Patch_NoiseMigration
    {
        private static readonly Dictionary<long, float> heat = new Dictionary<long, float>();
        private static readonly Dictionary<long, Vector3> heatPos = new Dictionary<long, Vector3>();
        private static float timer;

        public static void Postfix(AIDirector __instance, EnumAIDirectorChunkEvent type, Vector3i position, float value)
        {
            if (value <= 0f) return;
            if (__instance.BloodMoonComponent != null && __instance.BloodMoonComponent.BloodMoonActive) return;
            World w = __instance.World;
            if (w != null && type == EnumAIDirectorChunkEvent.Sound) Spill.OnNoise(w, position.ToVector3(), value);
            if (!Settings.Migration) return;
            ChunkAreaBiomeSpawnData sd = w != null ? Population.AreaAt(w, position.ToVector3()) : null;
            if (sd == null) return;
            long key = sd.chunk.Key;
            heat[key] = (heat.TryGetValue(key, out float h) ? h : 0f) + value;
            heatPos[key] = Population.Center(sd);
        }

        /// <summary>Heat from something other than a sound the AI director heard (rotting bodies).</summary>
        public static void AddHeat(ChunkAreaBiomeSpawnData sd, float value)
        {
            if (!Settings.Migration || sd?.chunk == null || value <= 0f) return;
            long key = sd.chunk.Key;
            heat[key] = (heat.TryGetValue(key, out float h) ? h : 0f) + value;
            heatPos[key] = Population.Center(sd);
        }

        /// <summary>Called every frame on the server.</summary>
        public static void Tick(World w, float dt)
        {
            if (!Settings.Migration || heat.Count == 0) return;
            timer += dt;
            if (timer < 30f) return;
            timer = 0f;

            var keys = new List<long>(heat.Keys);
            foreach (long key in keys)
            {
                float h = heat[key];
                int want = Mathf.Min(Settings.MigrationMaxPerTick, Mathf.FloorToInt(h / Settings.MigrationHeatPerZombie));
                if (want > 0)
                {
                    ChunkAreaBiomeSpawnData target = Population.AreaAt(w, heatPos[key]);
                    int moved = target != null ? Pull(w, target, want) : 0;
                    h -= moved > 0 ? moved * Settings.MigrationHeatPerZombie : 0f;
                    if (Settings.Debug && moved > 0) Log.Out($"[Attrition] Noise pulled {moved} zombies into area {target.area.x},{target.area.y}");
                }
                h *= 0.8f; // noise fades
                if (h < 1f) { heat.Remove(key); heatPos.Remove(key); }
                else heat[key] = h;
            }
        }

        private static int Pull(World w, ChunkAreaBiomeSpawnData target, int want)
        {
            int moved = 0;
            var sources = Population.AreasNear(w, Population.Center(target), Settings.MigrationRadius);
            // Densest neighbours give first.
            sources.Sort((a, b) => Population.Available(w, b).CompareTo(Population.Available(w, a)));
            foreach (var src in sources)
            {
                if (src == target) continue;
                Population.EnsureInit(w, src);
                while (moved < want && Population.Available(w, src) > 0)
                {
                    if (!Population.Take(w, src)) break;
                    if (!Population.Give(w, target)) { Population.Give(w, src); return moved; } // target can't hold zombies: put it back
                    moved++;
                }
                if (moved >= want) break;
            }
            return moved;
        }
    }
}
