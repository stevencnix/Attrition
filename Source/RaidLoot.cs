using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// The secure pouch: with the base's secure case set up, the last slots of your toolbelt (the 0 key, then 9, 8...)
    /// stay with you when you die, one more for each level of the case.
    /// </summary>
    public static class RaidLoot
    {
        // ------------------------------------------------------------ the secure pouch (this player's game)

        public static int PouchSlots()
        {
            int l = CampBase.Working(CampBase.Case);
            CampWorkshop.Def d = CampWorkshop.DefOf(CampBase.Case);
            if (l > 0 && d != null && d.Value.Count > 0) return Mathf.Max(1, Mathf.RoundToInt(d.Value[Mathf.Min(l, d.Value.Count) - 1]));
            return CampBase.BasePouch;
        }

        private static readonly List<(int slot, ItemStack stack)> kept = new List<(int, ItemStack)>();
        private static float giveBackAt = -1f;

        /// <summary>Client, as you die: the pouch's slots are lifted out before the backpack is dropped.</summary>
        public static void Keep(EntityPlayerLocal p)
        {
            if (p == null || Settings.NewPerson) return; // a new person starts from nothing
            int bar = ToolbeltConfig.CurrentConfig?.SlotsPerBar ?? 10;
            int n = Mathf.Clamp(PouchSlots(), 0, bar);
            for (int k = 0; k < n; k++)
            {
                int i = bar - 1 - k;
                if (i < 0 || i >= p.inventory.SlotCount) continue;
                ItemStack s = p.inventory.GetItemStack(i);
                if (s == null || s.IsEmpty()) continue;
                kept.Add((i, s.Clone()));
                p.inventory.SetItem(i, ItemStack.Empty.Clone());
            }
            if (kept.Count > 0) giveBackAt = 0f;
        }

        /// <summary>Client, every frame: once you're alive again, the pouch goes back where it was.</summary>
        public static void OnUpdate(ref ModEvents.SGameUpdateData _d)
        {
            if (kept.Count == 0) return;
            EntityPlayerLocal p = GameManager.Instance?.World?.GetPrimaryPlayer();
            if (p == null || p.IsDead() || !p.Spawned) { giveBackAt = 0f; return; }
            if (giveBackAt <= 0f) { giveBackAt = Time.time + 2f; return; }
            if (Time.time < giveBackAt) return;
            foreach (var (slot, stack) in kept)
            {
                ItemStack here = p.inventory.GetItemStack(slot);
                if (here == null || here.IsEmpty()) { p.inventory.SetItem(slot, stack); continue; }
                ItemStack rest = stack.Clone();
                if (!p.bag.AddItem(rest) && rest.count > 0) GameManager.Instance.ItemDropServer(rest, p.GetPosition(), Vector3.zero, p.entityId);
            }
            GameManager.ShowTooltip(p, Loc.Get("attritionPouchKept", "Your secure pouch came through: what was in it is back on your toolbelt."), string.Empty, "");
            kept.Clear();
            giveBackAt = -1f;
        }
    }

    /// <summary>The secure pouch is emptied out of the toolbelt before the death drop, and given back on respawn.</summary>
    [HarmonyPatch(typeof(EntityPlayerLocal), nameof(EntityPlayerLocal.dropBackpack))]
    [HarmonyPriority(Priority.First)]
    public static class Patch_SecurePouch
    {
        public static void Prefix(EntityPlayerLocal __instance, bool _isDying) { if (_isDying) RaidLoot.Keep(__instance); }
    }
}
