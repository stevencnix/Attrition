using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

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
        private static bool tell;

        /// <summary>Client, as you die: the pouch's slots are lifted out while the backpack is dropped.</summary>
        public static void Keep(EntityPlayerLocal p)
        {
            kept.Clear();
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
        }

        /// <summary>It's dropped: the pouch goes straight back, so the game saves it with you even if you quit before you're up.</summary>
        public static void GiveBack(EntityPlayerLocal p)
        {
            if (kept.Count == 0) return;
            foreach (var (slot, stack) in kept)
            {
                ItemStack here = p.inventory.GetItemStack(slot); // what you were crafting may have been handed back into it
                if (here != null && !here.IsEmpty())
                {
                    ItemStack move = here.Clone();
                    if (!p.bag.AddItem(move)) GameManager.Instance.ItemDropServer(move, p.GetPosition(), Vector3.zero, p.entityId);
                }
                p.inventory.SetItem(slot, stack);
            }
            kept.Clear();
            tell = true;
        }

        /// <summary>Client, every frame: once you're alive again, say so.</summary>
        public static void OnUpdate(ref ModEvents.SGameUpdateData _d)
        {
            if (!tell) return;
            EntityPlayerLocal p = GameManager.Instance?.World?.GetPrimaryPlayer();
            if (p == null) { tell = false; return; }
            if (p.IsDead() || !p.Spawned) return;
            tell = false;
            GameManager.ShowTooltip(p, Loc.Get("attritionPouchKept", "Your secure pouch came through: what was in it is back on your toolbelt."), string.Empty, "");
        }
    }

    /// <summary>The secure pouch is out of the toolbelt during the death drop, and back right after it.</summary>
    [HarmonyPatch(typeof(EntityPlayerLocal), nameof(EntityPlayerLocal.dropBackpack))]
    [HarmonyPriority(Priority.First)]
    public static class Patch_SecurePouch
    {
        public static void Prefix(EntityPlayerLocal __instance, bool _isDying) { if (_isDying) RaidLoot.Keep(__instance); }
        public static void Finalizer(EntityPlayerLocal __instance) => RaidLoot.GiveBack(__instance);
    }
}
