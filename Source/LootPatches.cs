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

    /// <summary>Set while a container (crate, safe, zombie loot bag...) is being opened and rolled.</summary>
    [HarmonyPatch(typeof(LootManager), nameof(LootManager.LootContainerOpened))]
    public static class LootContext
    {
        public static int Depth;
        public static void Prefix() => Depth++;
        public static void Finalizer() { if (Depth > 0) Depth--; }
    }

    /// <summary>
    /// Loot fixed by place. When a container is opened, its loot stage comes from where it is, not
    /// from your level: each district has a range (settings.xml LootByPlace), the POI's difficulty
    /// (0-5 skulls) picks the point in that range, then the biome's vanilla bonus, the reclaimed bonus
    /// and the container's own bonus are added, and loot perks (Lucky Looter, Perception) still apply.
    /// A downtown crate rolls the same on day 2 or day 90; getting there alive is the cost.
    /// Quest rewards, traders and loot bundles keep vanilla's level-based loot stage.
    /// </summary>
    [HarmonyPatch(typeof(EntityPlayer), nameof(EntityPlayer.GetLootStage))]
    public static class Patch_LootStageByPlace
    {
        public static void Postfix(EntityPlayer __instance, float containerMod, float containerBonus, ref int __result)
        {
            World world = GameManager.Instance?.World;
            if (Settings.LootByPlace && LootContext.Depth > 0)
            {
                __result = PlaceStage(__instance, world, containerMod, containerBonus);
                return;
            }
            if (Settings.LootByPlace) return; // other uses (quests, traders, bundles): vanilla

            // Legacy mode (LootByPlace off): level-based loot plus a district bonus.
            Zone zone = Zones.Classify(__instance.prefab?.prefab);
            Settings.LootZone lz = Settings.LootFor(zone);
            float add = __instance.Progression.Level * lz.Mod + lz.Bonus;
            if (world != null && Settings.LootStagePerDay > 0f)
                add += Mathf.Min(GameUtils.WorldTimeToDays(world.worldTime) * Settings.LootStagePerDay, Settings.LootStageDayCap);
            if (Settings.ReclaimedLootBonus != 0f && Census.IsReclaimedAt(world, __instance.position)) add += Settings.ReclaimedLootBonus;
            if (add == 0f) return;
            __result = Cap(__instance, __result + Mathf.FloorToInt(add * EntityPlayer.GlobalLootStageModifier));
        }

        public static int PlaceStage(EntityPlayer p, World world, float containerMod, float containerBonus)
        {
            Prefab prefab = p.prefab?.prefab;
            Zone zone = prefab != null ? Zones.Classify(prefab) : Zone.Default;
            if ((zone == Zone.Default || prefab == null) && world != null && SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
            {
                ChunkAreaBiomeSpawnData sd = Population.AreaAt(world, p.position);
                if (sd != null) zone = Population.ZoneOf(world, sd);
            }
            if (zone == Zone.Default) zone = Zone.Wilderness;

            Vector2 range = Settings.PlaceRange(zone);
            float tier = prefab != null ? Mathf.Clamp01(prefab.DifficultyTier / 5f) : 0f;
            float stage = Mathf.Lerp(range.x, range.y, tier);

            BiomeDefinition biome = p.biomeStandingOn;
            if (biome != null) stage += biome.LootStageBonus * EntityPlayer.BiomeLootStageModifier;
            if (Settings.ReclaimedLootBonus != 0f && Census.IsReclaimedAt(world, p.position)) stage += Settings.ReclaimedLootBonus;
            if (Settings.LootLevelWeight > 0f) stage += p.Progression.Level * Settings.LootLevelWeight;

            stage = stage * (1f + containerMod) + containerBonus;
            stage = EffectManager.GetValue(PassiveEffects.LootStage, null, stage, p); // Lucky Looter, Perception
            int result = Mathf.FloorToInt(stage * EntityPlayer.GlobalLootStageModifier);
            if (Settings.Debug) Log.Out($"[Attrition] Loot by place: {zone}, tier {prefab?.DifficultyTier ?? 0}, biome {biome?.m_sBiomeName} -> stage {result}");
            return Cap(p, result);
        }

        /// <summary>Respect the biome progression cap, as vanilla does.</summary>
        private static int Cap(EntityPlayer p, int result)
        {
            BiomeDefinition biome = p.biomeStandingOn;
            if (biome != null && GameStats.GetBool(EnumGameStats.BiomeProgression) && biome.LootStageMax != -1)
            {
                int cap = Mathf.FloorToInt(EffectManager.GetValue(PassiveEffects.LootStageMax, null, biome.LootStageMax, p));
                result = Mathf.Min(result, Mathf.FloorToInt(cap * EntityPlayer.GlobalLootStageModifier));
            }
            return Mathf.Max(1, result);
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
