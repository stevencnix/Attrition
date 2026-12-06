using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Reverse engineering: scrapping an item whose recipe you don't know may teach it.
    /// Chance = base + perQuality x item quality + perIntellect x Intellect level (capped).
    /// Works for every learnable recipe, vanilla or Attrition's (engines, solar cells, armor mods...).
    /// Learning by use: taking a listed medicine may teach its formula.
    /// </summary>
    public static class Research
    {
        private static readonly FastTags<TagGroup.Global> MagazineOnly = FastTags<TagGroup.Global>.Parse("attritionMagazineOnly");

        public static bool KnowsRecipe(EntityPlayer p, Recipe r) => r == null || !r.IsLearnable || r.IsUnlocked(p);

        public static void OnScrapped(EntityPlayerLocal p, ItemValue scrapped)
        {
            if (p == null || scrapped == null || scrapped.IsEmpty()) return;

            // Legendary parts: top-quality gear sometimes yields one when taken apart.
            if (Settings.LegendaryScrapChance > 0f && scrapped.HasQuality && scrapped.Quality >= 6 && Random.value < Settings.LegendaryScrapChance)
            {
                ItemClass lp = ItemClass.GetItemClass("resourceLegendaryParts");
                if (lp != null)
                {
                    var stack = new ItemStack(new ItemValue(lp.Id), 1);
                    if (!p.PlayerUI.xui.PlayerInventory.AddItem(stack)) GameManager.Instance.ItemDropServer(stack, p.GetPosition(), Vector3.zero, p.entityId);
                    GameManager.ShowTooltip(p, Loc.Get("attritionLegendaryScrap", "Something exceptional was built into it: you recover a Legendary Part."));
                }
            }

            if (!Settings.ReverseEngineering) return;
            string name = scrapped.ItemClass?.Name;
            Recipe r = name != null ? CraftingManager.GetRecipe(name) : null;
            if (r == null || !r.IsLearnable || KnowsRecipe(p, r) || r.tags.Test_AnySet(MagazineOnly)) return; // appliances, plumbing: magazines only

            int intellect = p.Progression.GetProgressionValue("attIntellect")?.Level ?? 1;
            float chance = Mathf.Min(Settings.ReverseMax,
                Settings.ReverseBase + Settings.ReversePerQuality * Mathf.Max(1, (int)scrapped.Quality) + Settings.ReversePerIntellect * intellect);
            if (Random.value >= chance)
            {
                GameManager.ShowTooltip(p, Loc.Format("attritionReverseFail", "You take the {0} apart, but can't work out how it was made.", scrapped.ItemClass.GetLocalizedItemName()));
                return;
            }
            Teach(p, r);
            GameManager.ShowTooltip(p, Loc.Format("attritionReverseLearned", "Taking it apart, you work out how to make it: {0}", scrapped.ItemClass.GetLocalizedItemName()));
        }

        public static void OnConsumed(EntityPlayerLocal p, ItemValue iv)
        {
            if (!Settings.ReverseEngineering || p == null || iv == null || iv.IsEmpty()) return;
            string name = iv.ItemClass?.Name;
            if (name == null || !Settings.UseTeaches.Contains(name)) return;
            Recipe r = CraftingManager.GetRecipe(name);
            if (r == null || KnowsRecipe(p, r) || Random.value >= Settings.UseTeachChance) return;
            Teach(p, r);
            GameManager.ShowTooltip(p, Loc.Format("attritionFormulaLearned", "You recognise what's in it. You can make {0} now.", iv.ItemClass.GetLocalizedItemName()));
        }

        private static void Teach(EntityPlayerLocal p, Recipe r)
        {
            p.Buffs.SetCustomVar(r.GetName(), 1f);
            p.bPlayerStatsChanged = true;
            Stats.Touch();
        }
    }

    /// <summary>Scrapping from the player's queue: the scrapped item is the recipe's ingredient.</summary>
    [HarmonyPatch(typeof(XUiC_RecipeStack), nameof(XUiC_RecipeStack.giveExp))]
    public static class Hook_ScrapUI
    {
        public static void Prefix(XUiC_RecipeStack __instance)
        {
            Recipe r = __instance.recipe;
            if (r == null || !r.IsScrap || r.ingredients == null || r.ingredients.Count == 0) return;
            Research.OnScrapped(__instance.xui?.playerUI?.entityPlayer, r.ingredients[0].itemValue);
        }
    }

    /// <summary>Scrapping finished in a workstation (only the item name is known).</summary>
    [HarmonyPatch(typeof(EntityPlayerLocal), nameof(EntityPlayerLocal.GiveExp))]
    public static class Hook_ScrapStation
    {
        public static void Prefix(EntityPlayerLocal __instance, CraftCompleteData data)
        {
            if (data == null || string.IsNullOrEmpty(data.ItemScrapped)) return;
            ItemClass ic = ItemClass.GetItemClass(data.ItemScrapped);
            if (ic != null) Research.OnScrapped(__instance, new ItemValue(ic.Id));
        }
    }

    [HarmonyPatch(typeof(ItemActionEat), nameof(ItemActionEat.consume))]
    public static class Hook_UseTeaches
    {
        public static void Prefix(ItemActionData _actionData)
        {
            if (_actionData is ItemActionEat.MyInventoryData d && d.bEatingStarted && _actionData.invData.holdingEntity is EntityPlayerLocal p)
                Research.OnConsumed(p, _actionData.invData.itemStack.itemValue);
        }
    }

    [HarmonyPatch(typeof(ItemActionEat), nameof(ItemActionEat.ExecuteInstantAction))]
    public static class Hook_UseTeachesInstant
    {
        [HarmonyPriority(Priority.Low)]
        public static void Prefix(EntityAlive ent, ItemStack stack)
        {
            if (ent is EntityPlayerLocal p && stack != null) Research.OnConsumed(p, stack.itemValue);
        }
    }
}
