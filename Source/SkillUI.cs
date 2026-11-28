using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Learn-by-doing in the existing skills window, no new windows:
    /// * every perk, attribute and crafting row shows a practice bar and "NN%" toward the next level
    ///   (in place of the skill point cost),
    /// * the perk/attribute info panel shows "practice XP / needed" in place of the buy cost,
    /// * the "skill points available" readout shows county progress (skill points no longer exist).
    /// </summary>
    public static class SkillUI
    {
        public static bool Active => SkillConfig.Enabled;

        public static bool Shows(ProgressionValue pv) =>
            pv?.ProgressionClass != null && (pv.ProgressionClass.IsPerk || pv.ProgressionClass.IsAttribute || pv.ProgressionClass.IsCrafting);
    }

    [HarmonyPatch(typeof(XUiC_SkillEntry), nameof(XUiC_SkillEntry.GetBindingValueInternal))]
    public static class Patch_SkillRow
    {
        public static void Postfix(XUiC_SkillEntry __instance, ref string value, string bindingName)
        {
            if (!SkillUI.Active) return;
            ProgressionValue pv = __instance.currentSkill;
            if (!SkillUI.Shows(pv)) return;
            EntityPlayerLocal p = __instance.xui?.playerUI?.entityPlayer;
            bool has = SkillEngine.Progress(p, pv, out float bank, out int cost);
            float frac = has && cost > 0 ? Mathf.Clamp01(bank / cost) : 1f;
            switch (bindingName)
            {
                case "skillpercentshouldshow": value = has.ToString(); break;
                case "skillpercentthislevel": value = frac.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture); break;
                case "canpurchase": value = has.ToString(); break;
                case "cannotpurchase": value = (!has).ToString(); break; // check mark at max level
                case "grouppointcost": value = has ? $"{frac * 100f:0}%" : ""; break;
            }
        }
    }

    [HarmonyPatch(typeof(XUiC_SkillPerkInfoWindow), nameof(XUiC_SkillPerkInfoWindow.GetBindingValueInternal))]
    public static class Patch_PerkInfo
    {
        public static void Postfix(XUiC_SkillPerkInfoWindow __instance, ref string _value, string _bindingName)
        {
            if (_bindingName == "buycost" && SkillUI.Active)
                _value = Text(__instance.xui?.playerUI?.entityPlayer, __instance.CurrentSkill, _value);
        }

        public static string Text(EntityPlayerLocal p, ProgressionValue pv, string fallback)
        {
            if (!SkillUI.Shows(pv)) return fallback;
            if (!SkillEngine.Progress(p, pv, out float bank, out int cost)) return Loc.Get("attritionUiMastered", "Mastered");
            return Loc.Format("attritionUiPractice", "Practice {0:0} / {1} XP", bank, cost);
        }
    }

    [HarmonyPatch(typeof(XUiC_SkillAttributeInfoWindow), nameof(XUiC_SkillAttributeInfoWindow.GetBindingValueInternal))]
    public static class Patch_AttributeInfo
    {
        public static void Postfix(XUiC_SkillAttributeInfoWindow __instance, ref string _value, string _bindingName)
        {
            if (_bindingName == "buycost" && SkillUI.Active)
                _value = Patch_PerkInfo.Text(__instance.xui?.playerUI?.entityPlayer, __instance.CurrentSkill, _value);
        }
    }

    [HarmonyPatch(typeof(XUiC_SkillListWindow), nameof(XUiC_SkillListWindow.GetBindingValueInternal))]
    public static class Patch_SkillPointsLabel
    {
        public static void Postfix(XUiC_SkillListWindow __instance, ref string value, string bindingName)
        {
            if (bindingName != "skillpointsavailable" || !SkillUI.Active || SkillConfig.SkillPointsFromLevels) return;
            int legacy = Legacy.Points(__instance.xui?.playerUI?.entityPlayer);
            string county = "";
            if (AreaCache.CountyTotal > 0)
            {
                float pct = 100f * AreaCache.CountyReclaimed / AreaCache.CountyTotal;
                county = Loc.Format("attritionUiCounty", "County reclaimed: {0:0}% ({1}/{2})", pct, AreaCache.CountyReclaimed, AreaCache.CountyTotal);
            }
            if (legacy > 0)
                value = Loc.Format("attritionUiLegacy", "Legacy points: {0}", legacy) + (county.Length > 0 ? "   " + county : "");
            else if (county.Length > 0)
                value = county;
        }
    }
}
