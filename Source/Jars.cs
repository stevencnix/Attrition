using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Jars are never destroyed. Drinking always gives the empty jar back (items.xml turns off the jar
    /// refund chance), and crafting gives back every jar its ingredients used, less the jars that stay in
    /// the result: boiled water into tea keeps its jar, boiled water into stew, glue or antibiotics returns
    /// an empty one. A jar ingredient is the empty jar itself or anything that leaves one when drunk.
    /// </summary>
    public static class Jars
    {
        public const string Empty = "drinkJarEmpty";
        private static readonly Dictionary<Recipe, int> perCraft = new Dictionary<Recipe, int>();
        private static readonly Dictionary<int, bool> isJar = new Dictionary<int, bool>();

        public static bool IsJar(ItemClass ic)
        {
            if (ic == null) return false;
            if (isJar.TryGetValue(ic.Id, out bool j)) return j;
            j = ic.Name == Empty;
            if (!j && ic.Actions != null)
                foreach (ItemAction a in ic.Actions)
                    if (a is ItemActionEat eat && eat.CreateItem == Empty && eat.CreateItemCount > 0) { j = true; break; }
            isJar[ic.Id] = j;
            return j;
        }

        /// <summary>Empty jars to give back each time this recipe completes once.</summary>
        public static int Returned(Recipe r)
        {
            if (r == null || r.IsScrap || r.ingredients == null) return 0;
            if (perCraft.TryGetValue(r, out int n)) return n;
            n = 0;
            foreach (ItemStack ing in r.ingredients)
                if (ing != null && IsJar(ing.itemValue?.ItemClass)) n += ing.count;
            if (IsJar(ItemClass.GetForId(r.itemValueType))) n -= r.count;
            n = Mathf.Max(0, n);
            perCraft[r] = n;
            return n;
        }

        public static ItemValue EmptyJar() => ItemClass.GetItem(Empty);

        public static void Clear() { perCraft.Clear(); isJar.Clear(); }
    }

    /// <summary>
    /// Crafting in the open window (backpack, or a workstation while you're at it). Each completion lowers
    /// recipeCount by one inside Update, so the drop in recipeCount is the number of crafts that finished.
    /// Cancelling happens outside Update and returns the ingredients themselves.
    /// </summary>
    [HarmonyPatch(typeof(XUiC_RecipeStack), nameof(XUiC_RecipeStack.Update))]
    public static class Patch_JarsCraftWindow
    {
        public struct State { public Recipe Recipe; public int Count; }

        public static void Prefix(XUiC_RecipeStack __instance, out State __state)
        {
            bool repair = __instance.originalItem != null && !__instance.originalItem.IsEmpty();
            __state = new State { Recipe = repair ? null : __instance.recipe, Count = __instance.recipeCount };
        }

        public static void Postfix(XUiC_RecipeStack __instance, State __state)
        {
            if (__state.Recipe == null) return;
            int left = __instance.recipe == __state.Recipe ? __instance.recipeCount : __instance.recipe == null ? 0 : __state.Count;
            int done = __state.Count - left;
            if (done <= 0) return;
            int jars = Jars.Returned(__state.Recipe) * done;
            if (jars <= 0) return;

            var stack = new ItemStack(Jars.EmptyJar(), jars);
            XUiC_WorkstationOutputGrid outGrid = __instance.windowGroup?.Controller?.GetChildByType<XUiC_WorkstationOutputGrid>();
            if (outGrid != null)
            {
                ItemStack[] slots = outGrid.GetSlots();
                for (int i = 0; i < slots.Length && stack.count > 0; i++)
                {
                    if (slots[i].IsEmpty()) { slots[i] = stack.Clone(); stack.count = 0; }
                    else if (slots[i].itemValue.type == stack.itemValue.type)
                    {
                        int room = Mathf.Min(stack.count, slots[i].itemValue.ItemClass.Stacknumber.Value - slots[i].count);
                        if (room > 0) { slots[i].count += room; stack.count -= room; }
                    }
                }
                outGrid.SetSlots(slots);
                outGrid.UpdateData(slots);
                outGrid.IsDirty = true;
            }
            if (stack.count > 0 && __instance.xui?.PlayerInventory?.AddItem(stack) != true && stack.count > 0)
            {
                EntityPlayerLocal p = __instance.xui?.playerUI?.entityPlayer;
                if (p != null) GameManager.Instance.ItemDropServer(stack, p.position, Vector3.zero, p.entityId);
            }
        }
    }

    /// <summary>Workstations crafting on their own (nobody at them): the jars go into the station's output.</summary>
    [HarmonyPatch(typeof(TileEntityWorkstation), nameof(TileEntityWorkstation.HandleRecipeQueue))]
    public static class Patch_JarsWorkstation
    {
        public static bool Inside;
        public static void Prefix() => Inside = true;
        public static void Finalizer() => Inside = false;
    }

    [HarmonyPatch(typeof(TileEntityWorkstation), nameof(TileEntityWorkstation.AddCraftComplete))]
    public static class Patch_JarsWorkstationDone
    {
        public static void Postfix(TileEntityWorkstation __instance)
        {
            if (!Patch_JarsWorkstation.Inside || __instance.queue == null || __instance.queue.Length == 0) return;
            Recipe r = __instance.queue[__instance.queue.Length - 1]?.Recipe; // the item being crafted (its count drops after this call)
            int jars = Jars.Returned(r);
            if (jars <= 0) return;
            var stack = new ItemStack(Jars.EmptyJar(), jars);
            if (ItemStack.AddToItemStackArray(__instance.output, stack) == -1)
            {
                Vector3 pos = __instance.ToWorldCenterPos();
                pos.y += 0.9f;
                GameManager.Instance.ItemDropServer(stack, pos, Vector3.zero);
            }
            __instance.SetModified();
        }
    }
}
