using HarmonyLib;

namespace Attrition
{
    /// <summary>
    /// Vanilla bug: an arrow, bolt or thrown weapon still in flight works out its dismember chance
    /// from whatever its shooter is holding *now* (ItemInventoryData.item reads the live held slot).
    /// If the shooter died and dropped everything, or put the weapon away, before it landed, that
    /// slot is empty and the game throws a NullReferenceException on every physics tick until the
    /// projectile expires, and the hit never lands. With nothing in hand there is no weapon bonus,
    /// so the chance is simply 0.
    /// </summary>
    [HarmonyPatch(typeof(ItemAction), nameof(ItemAction.GetDismemberChance))]
    public static class Patch_DismemberChanceEmptyHands
    {
        public static bool Prefix(ItemActionData _actionData, ref float __result)
        {
            EntityAlive holder = _actionData?.invData?.holdingEntity;
            if (holder != null && holder.inventory != null && _actionData.invData.item != null) return true;
            __result = 0f;
            return false;
        }
    }
}
