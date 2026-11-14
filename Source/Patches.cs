using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Open-world spawning: vanilla tags each 80m spawn area with the Tags of the POIs inside it, once,
    /// the first time the area spawns. We do that same step first and add a virtual "military" tag
    /// when a military POI is in the area, so spawning.xml can use tags="military".
    /// </summary>
    [HarmonyPatch(typeof(SpawnManagerBiomes), nameof(SpawnManagerBiomes.SpawnUpdate))]
    public static class Patch_BiomeAreaTags
    {
        private static readonly List<PrefabInstance> pis = new List<PrefabInstance>();

        public static void Prefix(SpawnManagerBiomes __instance, ChunkAreaBiomeSpawnData _spawnData)
        {
            if (_spawnData == null || _spawnData.checkedPOITags || _spawnData.chunk == null) return;

            World world = __instance.world;
            BiomeDefinition biome = world?.Biomes.GetBiome(_spawnData.biomeId);
            if (biome == null) return;
            BiomeSpawnEntityGroupList groups = BiomeSpawningClass.list[biome.m_sBiomeName];
            if (groups == null) return;

            FastTags<TagGroup.Poi> tags = FastTags<TagGroup.Poi>.none;
            bool military = false;
            Vector3i wp = _spawnData.chunk.GetWorldPos();
            pis.Clear();
            world.GetPOIsAtXZ(wp.x + 16, wp.x + 80 - 16, wp.z + 16, wp.z + 80 - 16, pis);
            for (int i = 0; i < pis.Count; i++)
            {
                Prefab prefab = pis[i].prefab;
                if (prefab == null) continue;
                tags |= prefab.Tags;
                if (Zones.IsMilitary(prefab)) military = true;
            }
            pis.Clear();
            if (military) tags |= Zones.MilitaryTag;

            // Same rule as vanilla for which spawn lines are enabled in this area.
            bool isEmpty = tags.IsEmpty;
            int flags = 0;
            for (int k = 0; k < groups.list.Count && k < 32; k++)
            {
                BiomeSpawnEntityGroupData g = groups.list[k];
                if ((g.POITags.IsEmpty || g.POITags.Test_AnySet(tags)) &&
                    (isEmpty || g.noPOITags.IsEmpty || !g.noPOITags.Test_AnySet(tags)))
                {
                    flags |= 1 << k;
                }
            }

            _spawnData.poiTags = tags;
            _spawnData.groupsEnabledFlags = flags;
            _spawnData.checkedPOITags = true;

            if (Settings.Debug && military)
            {
                Log.Out($"[Attrition] Spawn area {wp.x},{wp.z} tagged military");
            }
        }
    }

    /// <summary>
    /// Sleepers inside buildings: when a volume is about to populate, swap generic groups for military
    /// ones in military POIs, then scale the count by district.
    /// </summary>
    [HarmonyPatch(typeof(SleeperVolume), nameof(SleeperVolume.UpdatePlayerTouched))]
    public static class Patch_SleeperPopulate
    {
        public static void Prefix(SleeperVolume __instance, World _world, out bool __state)
        {
            // Volumes cleared under an older timer (existing saves) become permanent too.
            if (Settings.NeverRespawnSleepers && __instance.wasCleared && __instance.respawnTime != ulong.MaxValue)
            {
                __instance.respawnTime = ulong.MaxValue;
            }

            // Same early-out as vanilla. __state is true only when the volume will populate now.
            __state = !(__instance.isSpawned || (_world.worldTime < __instance.respawnTime && __instance.wasCleared));
            if (!__state) return;

            Prefab prefab = __instance.prefabInstance?.prefab;
            if (prefab != null && Zones.IsMilitary(prefab) && __instance.groupName != null &&
                Settings.MilitaryReplaceGroups.Contains(__instance.groupName) &&
                GameStageGroup.TryGet(Settings.MilitarySleeperGroup) != null)
            {
                if (Settings.Debug)
                {
                    Log.Out($"[Attrition] {prefab.PrefabName} {__instance.BoxMin}: {__instance.groupName} -> {Settings.MilitarySleeperGroup}");
                }
                __instance.groupName = Settings.MilitarySleeperGroup;
            }
        }

        public static void Postfix(SleeperVolume __instance, bool __state)
        {
            if (!__state || __instance.groupCountList == null) return;

            Prefab prefab = __instance.prefabInstance?.prefab;
            if (prefab == null) return;

            Zone zone = Zones.Classify(prefab);
            float mul = Zones.SleeperMultiplier(zone);
            if (Mathf.Approximately(mul, 1f)) return;

            var list = __instance.groupCountList;
            for (int i = 0; i < list.Count; i++)
            {
                SleeperVolume.GroupCount gc = list[i];
                if (gc.count <= 0) continue;
                int scaled = Mathf.RoundToInt(gc.count * mul);
                if (mul > 0f && scaled < 1) scaled = 1;
                if (Settings.Debug)
                {
                    Log.Out($"[Attrition] {prefab.PrefabName} {__instance.BoxMin} zone {zone} x{mul}: {gc.groupName} {gc.count} -> {scaled}");
                }
                gc.count = scaled;
                list[i] = gc;
            }
        }
    }

    /// <summary>A cleared sleeper volume never respawns. Quest resets still repopulate it (Reset()).</summary>
    [HarmonyPatch(typeof(SleeperVolume), nameof(SleeperVolume.ClearedUpdate))]
    public static class Patch_SleeperNoRespawn
    {
        public static void Postfix(SleeperVolume __instance)
        {
            if (Settings.NeverRespawnSleepers && __instance.wasCleared)
            {
                __instance.respawnTime = ulong.MaxValue;
            }
        }
    }

    /// <summary>No random wandering hordes. Bandits and blood moons are left alone.</summary>
    [HarmonyPatch(typeof(AIDirectorWanderingHordeComponent), nameof(AIDirectorWanderingHordeComponent.StartSpawning))]
    public static class Patch_NoWanderingHordes
    {
        public static bool Prefix(AIDirectorWanderingHordeComponent __instance, AIWanderingHordeSpawner.SpawnType _spawnType)
        {
            if (!Settings.DisableWanderingHordes || _spawnType != AIWanderingHordeSpawner.SpawnType.Horde) return true;
            __instance.ChooseNextTime(_spawnType);
            return false;
        }
    }
}
