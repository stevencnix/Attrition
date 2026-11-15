using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Trader quests reset their target building, which would refill it with brand-new zombies.
    /// Instead, the reset building is repopulated from the local population (it draws from nearby
    /// areas like a blood moon). Quests also prefer buildings you haven't cleared.
    /// </summary>
    public static class QuestRefill
    {
        /// <summary>respawnTime marker that survives save/load: "reset by a quest, draw from the pool".</summary>
        public const ulong Sentinel = ulong.MaxValue - 1;

        public static bool AllCleared(PrefabInstance pi) =>
            pi != null && pi.sleeperVolumes.Count > 0 && pi.sleeperVolumes.TrueForAll(v => v.wasCleared);

        /// <summary>Cap a quest-reset volume's sleepers to what the neighbourhood can supply, and take them.</summary>
        public static void Apply(World w, SleeperVolume v)
        {
            v.respawnTime = ulong.MaxValue;
            var list = v.groupCountList;
            if (list == null || list.Count == 0) return;

            int wanted = 0;
            foreach (var gc in list) wanted += gc.count;
            int floor = Mathf.Max(0, Settings.QuestMinPerVolume);

            var areas = Population.AreasNear(w, v.BoxMin.ToVector3(), Settings.QuestDrawRadius);
            int available = 0;
            foreach (var sd in areas) { Population.EnsureInit(w, sd); available += Population.Available(w, sd); }

            int allowed = Mathf.Max(Mathf.Min(wanted, available), Mathf.Min(floor, wanted));
            int toTake = Mathf.Min(allowed, available);
            for (int i = 0; i < toTake; i++)
                foreach (var sd in areas)
                    if (Population.Take(w, sd)) break;

            // Trim the group counts from the end down to the allowed total.
            int excess = wanted - allowed;
            for (int i = list.Count - 1; i >= 0 && excess > 0; i--)
            {
                var gc = list[i];
                int cut = Mathf.Min(gc.count, excess);
                gc.count -= cut;
                excess -= cut;
                list[i] = gc;
            }
            if (Settings.Debug) Log.Out($"[Attrition] Quest refill {v.BoxMin}: wanted {wanted}, nearby {available}, spawning {allowed}");
        }
    }

    /// <summary>A cleared volume being reset can only be a quest reset (time-based respawn is off).</summary>
    [HarmonyPatch(typeof(SleeperVolume), nameof(SleeperVolume.Reset))]
    public static class Patch_QuestReset
    {
        public static void Prefix(SleeperVolume __instance, out bool __state) => __state = __instance.wasCleared;

        public static void Postfix(SleeperVolume __instance, bool __state)
        {
            if (__state && Settings.QuestDrawFromPopulation) __instance.respawnTime = QuestRefill.Sentinel;
        }
    }

    /// <summary>Runs after Patch_SleeperPopulate's scaling, when the volume populates.</summary>
    [HarmonyPatch(typeof(SleeperVolume), nameof(SleeperVolume.UpdatePlayerTouched))]
    [HarmonyAfter("com.stevencnix.attrition")]
    public static class Patch_QuestRefillPopulate
    {
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(SleeperVolume __instance, World _world)
        {
            if (__instance.respawnTime == QuestRefill.Sentinel && __instance.isSpawning)
                QuestRefill.Apply(_world, __instance);
        }
    }

    /// <summary>Quests prefer buildings you haven't cleared (never to the point of offering none).</summary>
    [HarmonyPatch(typeof(DynamicPrefabDecorator), nameof(DynamicPrefabDecorator.ValidPrefabForQuest))]
    public static class Patch_QuestPreferUncleared
    {
        public static void Postfix(PrefabInstance prefab, ref bool __result)
        {
            if (!__result || Settings.QuestPreferUncleared <= 0f) return;
            if (QuestRefill.AllCleared(prefab) && Random.value < Settings.QuestPreferUncleared) __result = false;
        }
    }
}
