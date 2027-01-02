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

        /// <summary>The keys of the last n toolbelt slots, in order: "9 and 0" for two.</summary>
        public static string SlotKeys(int n)
        {
            int bar = ToolbeltConfig.CurrentConfig?.SlotsPerBar ?? 10;
            var keys = new List<string>();
            for (int i = Mathf.Max(0, bar - n); i < bar; i++) keys.Add(((i + 1) % 10).ToString());
            if (keys.Count < 2) return string.Concat(keys);
            return string.Format(Loc.Get("attritionListAnd", "{0} and {1}"), string.Join(", ", keys.GetRange(0, keys.Count - 1)), keys[keys.Count - 1]);
        }

        private static int slots, told; // as of the last look; what the player last heard
        private static float lookAt;
        private static EntityPlayerLocal whose;

        /// <summary>Client: is this toolbelt slot part of the pouch?</summary>
        public static bool InPouch(int slot)
        {
            if (slots <= 0) return false;
            int bar = ToolbeltConfig.CurrentConfig?.SlotsPerBar ?? 10;
            return slot < bar && slot >= bar - slots;
        }

        /// <summary>Client, each second: how big the pouch is now, and say so when it has changed.</summary>
        private static void Look(EntityPlayerLocal p)
        {
            if (p != whose) { whose = p; told = 0; lookAt = 0f; }
            if (p == null) { slots = 0; return; }
            if (Time.time < lookAt) return;
            lookAt = Time.time + 1f;
            slots = Settings.NewPerson ? 0 : Mathf.Clamp(PouchSlots(), 0, ToolbeltConfig.CurrentConfig?.SlotsPerBar ?? 10);
            if (slots == told || !p.Spawned || p.IsDead()) return;
            bool gone = slots == 0;
            told = slots;
            GameManager.ShowTooltip(p, gone
                ? Loc.Get("attritionPouchGone", "The secure case has stopped working: nothing on your toolbelt is kept when you die.")
                : Loc.Format("attritionPouchNow", "Your secure pouch is toolbelt slots {0}, the ones with a green border. What's in them stays with you when you die.", SlotKeys(slots)));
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
            EntityPlayerLocal p = GameManager.Instance?.World?.GetPrimaryPlayer();
            Look(p);
            if (!tell) return;
            if (p == null) { tell = false; return; }
            if (p.IsDead() || !p.Spawned) return;
            tell = false;
            GameManager.ShowTooltip(p, Loc.Get("attritionPouchKept", "Your secure pouch came through: what was in it is back on your toolbelt."), string.Empty, "");
        }
    }

    /// <summary>The pouch's slots have a green border on the toolbelt.</summary>
    [HarmonyPatch(typeof(XUiC_ItemStack), nameof(XUiC_ItemStack.updateBorderColor))]
    public static class Patch_PouchBorder
    {
        private static readonly Color32 Green = new Color32(70, 200, 90, 255);

        // Instead of the game's own grey, not after it: two colours in turn would redraw the slot every frame.
        public static bool Prefix(XUiC_ItemStack __instance)
        {
            if (__instance.StackLocation != XUiC_ItemStack.StackLocationTypes.ToolBelt || !RaidLoot.InPouch(__instance.SlotNumber)) return true;
            if (__instance.IsDragAndDrop || __instance.IsSelected || __instance.isOver || __instance.IsHolding) return true;
            __instance.SelectionBorderColor = Green;
            return false;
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
