using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Survivors evolve. As an area's population falls, the ones left are the hardest: each biome
    /// spawn has a chance to come back as the feral (and later radiated) version of itself.
    /// chance = evolveMax x depletion^2, where depletion = share of the area's starting population gone.
    /// </summary>
    public static class Evolution
    {
        [System.ThreadStatic] public static float Depletion;

        public static int Upgrade(int classId, float depletion)
        {
            if (!Settings.Evolution || depletion <= 0f || !EntityClass.list.TryGetValue(classId, out EntityClass ec)) return classId;
            float chance = Settings.EvolveMax * depletion * depletion;
            if (Random.value >= chance) return classId;

            string name = ec.entityClassName;
            string baseName = name.Replace("Feral", "").Replace("Radiated", "").Replace("Charged", "").Replace("Infernal", "");
            bool wantRadiated = name.Contains("Feral") || depletion > 0.75f && Random.value < 0.5f;
            string target = wantRadiated ? baseName + "Radiated" : baseName + "Feral";
            if (name == target) return classId;
            int id = EntityClass.FromString(target);
            return EntityClass.list.ContainsKey(id) ? id : classId;
        }
    }

    [HarmonyPatch(typeof(SpawnManagerBiomes), nameof(SpawnManagerBiomes.SpawnUpdate))]
    public static class Patch_EvolveContext
    {
        public static void Prefix(SpawnManagerBiomes __instance, ChunkAreaBiomeSpawnData _spawnData)
        {
            Evolution.Depletion = 0f;
            if (!Settings.Evolution || _spawnData == null || !_spawnData.checkedPOITags) return;
            World w = __instance.world;
            int initial = Population.Initial(w, _spawnData);
            if (initial <= 0) return;
            Evolution.Depletion = Mathf.Clamp01(1f - (float)Population.Remaining(w, _spawnData) / initial);
        }

        public static void Finalizer() => Evolution.Depletion = 0f;
    }

    [HarmonyPatch(typeof(EntityGroups), nameof(EntityGroups.GetRandomFromGroup))]
    public static class Patch_EvolveRoll
    {
        public static void Postfix(ref int __result)
        {
            if (Evolution.Depletion > 0f && __result != 0) __result = Evolution.Upgrade(__result, Evolution.Depletion);
        }
    }

    /// <summary>
    /// Optional slow arrival from beyond the map (off by default). Each day, arrivalsPerDay zombies
    /// join the populated areas farthest from each player (never reclaimed ones), so the world is
    /// never quite empty in very long games.
    /// </summary>
    public static class Arrivals
    {
        private static int lastDay = -1;

        public static void Tick(World w)
        {
            if (!Settings.Arrivals) return;
            int day = GameUtils.WorldTimeToDays(w.worldTime);
            if (lastDay < 0) { lastDay = day; return; }
            if (day <= lastDay) return;
            int days = day - lastDay;
            lastDay = day;
            foreach (EntityPlayer p in w.GetPlayers())
            {
                var areas = Population.AreasNear(w, p.position, 300f);
                areas.Reverse(); // farthest first
                int want = Settings.ArrivalsPerDay * days, given = 0;
                foreach (var sd in areas)
                {
                    for (int k = 0; k < 2 && given < want && Population.Give(w, sd); k++) given++; // spread out, two per area
                    if (given >= want) break;
                }
                if (given > 0 && Settings.Debug) Log.Out($"[Attrition] {given} zombies arrived from beyond the map near {p.EntityName}");
            }
        }

        public static void Reset() => lastDay = -1;
    }

    /// <summary>Count kills for the world record.</summary>
    [HarmonyPatch(typeof(SpawnManagerBiomes), nameof(SpawnManagerBiomes.OnEntityUnloaded))]
    public static class Hook_WorldKills
    {
        public static void Postfix(SpawnManagerBiomes __instance, Entity entity, EnumRemoveEntityReason _reason)
        {
            if (!BloodMoonDraws.Unloaded(__instance.world, entity, _reason)) return; // sent away by the game, not killed
            if (_reason == EnumRemoveEntityReason.Killed && entity is EntityAlive ea && Zones.IsZombie(ea)) Registry.ZombiesKilled++;
        }
    }
}
