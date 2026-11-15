using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Containers never refill. Vanilla refills a touched, empty, world-placed container once
    /// LootRespawnDays have passed since it was last touched. We keep its touched time at "now",
    /// so that never happens. Quest resets rebuild the POI and still give fresh loot.
    /// The game's own setting is never changed, so other saves are unaffected.
    /// </summary>
    [HarmonyPatch(typeof(TEFeatureStorage), nameof(TEFeatureStorage.UpdateTick))]
    public static class Patch_LootNoRespawn
    {
        public static void Prefix(TEFeatureStorage __instance, World _world)
        {
            if (!Settings.NeverRespawnLoot || _world == null) return;
            ItemStackGrid grid = __instance.itemGrid;
            if (grid == null || !grid.Touched || grid.PlayerOwned || __instance.Parent.PlayerPlaced) return;
            grid.WorldTimeTouched = _world.worldTime;
        }
    }

    /// <summary>
    /// Risk = reward. The loot stage gets a bonus based on the district of the POI the player is in,
    /// (An optional per-day bonus exists but is off: rewarding waiting made waiting the best play.)
    /// The loot stage is rolled when a container is first opened.
    /// </summary>
    [HarmonyPatch(typeof(EntityPlayer), nameof(EntityPlayer.GetLootStage))]
    public static class Patch_LootStageByZone
    {
        public static void Postfix(EntityPlayer __instance, ref int __result)
        {
            Zone zone = Zones.Classify(__instance.prefab?.prefab);
            Settings.LootZone lz = Settings.LootFor(zone);

            float add = __instance.Progression.Level * lz.Mod + lz.Bonus;

            World world = GameManager.Instance?.World;
            if (world != null && Settings.LootStagePerDay > 0f)
            {
                float days = GameUtils.WorldTimeToDays(world.worldTime);
                add += Mathf.Min(days * Settings.LootStagePerDay, Settings.LootStageDayCap);
            }

            if (Settings.ReclaimedLootBonus != 0f && Census.IsReclaimedAt(world, __instance.position))
                add += Settings.ReclaimedLootBonus;

            if (add == 0f) return;

            int result = __result + Mathf.FloorToInt(add * EntityPlayer.GlobalLootStageModifier);

            // Respect the biome progression cap, as vanilla does.
            BiomeDefinition biome = __instance.biomeStandingOn;
            if (biome != null && GameStats.GetBool(EnumGameStats.BiomeProgression) && biome.LootStageMax != -1)
            {
                int cap = Mathf.FloorToInt(EffectManager.GetValue(PassiveEffects.LootStageMax, null, biome.LootStageMax, __instance));
                result = Mathf.Min(result, Mathf.FloorToInt(cap * EntityPlayer.GlobalLootStageModifier));
            }

            __result = Mathf.Max(1, result);
        }
    }

    /// <summary>More XP per zombie kill, because zombies are finite. Only entities tagged "zombie".</summary>
    [HarmonyPatch(typeof(EntityPlayer), nameof(EntityPlayer.AddKillXP))]
    public static class Patch_KillXP
    {
        public static void Prefix(EntityAlive killedEntity, ref float xpModifier)
        {
            if (Settings.ZombieKillXPMultiplier != 1f && Zones.IsZombie(killedEntity))
            {
                xpModifier *= Settings.ZombieKillXPMultiplier;
            }
        }
    }

    /// <summary>Same multiplier for XP shared with party members.</summary>
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.SharedKillServer))]
    public static class Patch_SharedKillXP
    {
        public static void Prefix(GameManager __instance, int _entityID, ref float _xpModifier)
        {
            if (Settings.ZombieKillXPMultiplier == 1f) return;
            if (__instance.World?.GetEntity(_entityID) is EntityAlive ea && Zones.IsZombie(ea))
            {
                _xpModifier *= Settings.ZombieKillXPMultiplier;
            }
        }
    }
}
