using System;
using HarmonyLib;

namespace Attrition
{
    /// <summary>
    /// What a new character starts with besides the game's own few things (settings.xml StarterKit):
    /// armour already worn, weapons and tools on the toolbelt, the rest in the backpack. Runs on the
    /// player's own game, only when a character enters a world for the first time.
    /// </summary>
    [HarmonyPatch(typeof(EntityPlayerLocal), nameof(EntityPlayerLocal.SetupStartingItems))]
    public static class StarterKit
    {
        public static void Postfix(EntityPlayerLocal __instance)
        {
            if (!Settings.StarterKit) return;
            Log.Out($"[Attrition] Starter kit: {Give(__instance)} kinds of item given to a new character");
        }

        public static int Give(EntityPlayer p)
        {
            int given = 0;
            foreach (string s in Settings.StarterWear.Split(','))
            {
                ItemStack stack = Make(s);
                if (stack == null) continue;
                if (stack.itemValue.ItemClass is ItemClassArmor armor && (int)armor.EquipSlot < p.equipment.GetSlotCount()
                    && (p.equipment.GetSlotItem((int)armor.EquipSlot)?.IsEmpty() ?? true))
                    p.equipment.SetSlotItem((int)armor.EquipSlot, stack.itemValue);
                else if (!p.bag.AddItem(stack)) continue;
                given++;
            }
            foreach (string s in Settings.StarterItems.Split(','))
            {
                ItemStack stack = Make(s);
                if (stack == null) continue;
                if ((stack.itemValue.HasQuality && p.inventory.AddItem(stack, 1, p.inventory.Length, out _)) || p.bag.AddItem(stack)) given++;
            }
            return given;
        }

        /// <summary>"name" or "name=count" as an item, or null if the game has no such item.</summary>
        public static ItemStack Make(string text)
        {
            string[] parts = text.Trim().Split('=');
            if (parts[0].Length == 0) return null;
            ItemValue found = ItemClass.GetItem(parts[0].Trim());
            if (found.IsEmpty() || found.ItemClass == null) { Log.Warning($"[Attrition] Starter kit: the game has no item '{parts[0]}'"); return null; }
            int count = parts.Length > 1 && int.TryParse(parts[1], out int n) ? Math.Max(1, n) : 1;
            ItemValue iv = found.HasQuality ? new ItemValue(found.type, Settings.StarterQuality, Settings.StarterQuality) : found.Clone();
            iv.Meta = iv.ItemClass.GetInitialMetadata(iv);
            return new ItemStack(iv, count);
        }
    }
}
