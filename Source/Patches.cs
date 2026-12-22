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
        public static void Prefix(SpawnManagerBiomes __instance, ChunkAreaBiomeSpawnData _spawnData)
        {
            if (_spawnData == null || _spawnData.checkedPOITags) return;
            Population.EnsureTags(__instance.world, _spawnData);
            if (Settings.Debug && _spawnData.checkedPOITags && _spawnData.poiTags.Test_AnySet(Zones.MilitaryTag))
            {
                Log.Out($"[Attrition] Spawn area {_spawnData.area.x},{_spawnData.area.y} tagged military");
            }
        }
    }

    /// <summary>
    /// Extraction: the game's own open-world spawner keeps to a raid's share too (Extraction.RaidFull), as Streets
    /// does: a town's packed count is for survival, a raid drops you in the middle of it.
    /// </summary>
    [HarmonyPatch(typeof(SpawnManagerBiomes), nameof(SpawnManagerBiomes.SpawnUpdate))]
    public static class Patch_RaidShare
    {
        public static void Prefix(SpawnManagerBiomes __instance, ref bool _isSpawnEnemy, ChunkAreaBiomeSpawnData _spawnData)
        {
            if (!_isSpawnEnemy || _spawnData == null || !Extraction.On) return;
            Vector3 mid = new Vector3(_spawnData.area.center.x, 0f, _spawnData.area.center.y);
            if (Extraction.RaidFull(__instance.world, mid)) _isSpawnEnemy = false;
        }
    }

    /// <summary>Difficulty preset: scale an area's starting population (zombie lines only, not animals).</summary>
    [HarmonyPatch(typeof(ChunkAreaBiomeSpawnData), nameof(ChunkAreaBiomeSpawnData.ResetRespawn))]
    public static class Patch_Density
    {
        public static void Prefix(int _idHash, World _world, ChunkAreaBiomeSpawnData __instance, ref int _maxCount)
        {
            if (Settings.DensityMultiplier == 1f || _maxCount <= 0) return;
            BiomeSpawnEntityGroupData g = Population.GroupsFor(_world, __instance)?.Find(_idHash);
            if (g != null && Population.IsZombieGroup(g.entityGroupName)) _maxCount = Population.Density(_maxCount);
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

    /// <summary>No random wandering hordes. Blood moons are left alone.</summary>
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
