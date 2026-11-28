using HarmonyLib;

namespace Attrition
{
    /// <summary>
    /// In learn-by-doing mode skill points can't buy anything: perks and attributes only grow by
    /// practice. Any points a player has are cleared (MovementTracker), the buy buttons are hidden and blocked, the one quest that grants skill points gives
    /// XP instead (Config/quests.xml), and the Forgetting Elixir, which would wipe practiced perks and
    /// refund points that can't be spent, can't be drunk.
    /// Setting SkillPointsFromLevels true in skills.xml restores vanilla buying.
    /// </summary>
    public static class NoSkillPoints
    {
        public static bool Active => SkillConfig.Enabled && !SkillConfig.SkillPointsFromLevels;

        /// <summary>Buying is blocked unless the player has legacy points to spend (Legacy).</summary>
        public static bool Blocks(EntityPlayer p) => Active && Legacy.Points(p) <= 0;

        public const string Elixir = "drinkJarGrandpasForgettingElixir";

        public static void Explain(EntityPlayerLocal p) =>
            GameManager.ShowTooltip(p, Loc.Get("attritionNoBuying", "Skills aren't bought here. They grow as you practise them."));
    }

    [HarmonyPatch(typeof(XUiC_SkillPerkLevel), nameof(XUiC_SkillPerkLevel.btnBuy_OnPress))]
    public static class Patch_NoBuyPerk
    {
        public static bool Prefix(XUiC_SkillPerkLevel __instance, bool __runOriginal)
        {
            if (!__runOriginal || !NoSkillPoints.Blocks(__instance.xui?.playerUI?.entityPlayer)) return __runOriginal;
            NoSkillPoints.Explain(__instance.xui?.playerUI?.entityPlayer);
            return false;
        }
    }

    [HarmonyPatch(typeof(XUiC_SkillAttributeLevel), nameof(XUiC_SkillAttributeLevel.btnBuy_OnPress))]
    public static class Patch_NoBuyAttribute
    {
        public static bool Prefix(XUiC_SkillAttributeLevel __instance, bool __runOriginal)
        {
            if (!__runOriginal || !NoSkillPoints.Blocks(__instance.xui?.playerUI?.entityPlayer)) return __runOriginal;
            NoSkillPoints.Explain(__instance.xui?.playerUI?.entityPlayer);
            return false;
        }
    }

    [HarmonyPatch(typeof(XUiC_SkillPerkLevel), nameof(XUiC_SkillPerkLevel.GetBindingValueInternal))]
    public static class Patch_HideBuyPerk
    {
        public static void Postfix(XUiC_SkillPerkLevel __instance, ref string _value, string _bindingName)
        {
            if (_bindingName == "buyvisible" && NoSkillPoints.Blocks(__instance.xui?.playerUI?.entityPlayer)) _value = "false";
        }
    }

    [HarmonyPatch(typeof(XUiC_SkillAttributeLevel), nameof(XUiC_SkillAttributeLevel.GetBindingValueInternal))]
    public static class Patch_HideBuyAttribute
    {
        public static void Postfix(XUiC_SkillAttributeLevel __instance, ref string _value, string _bindingName)
        {
            if (_bindingName == "buyvisible" && NoSkillPoints.Blocks(__instance.xui?.playerUI?.entityPlayer)) _value = "false";
        }
    }

    [HarmonyPatch(typeof(ItemActionEat), nameof(ItemActionEat.ExecuteAction))]
    public static class Patch_NoElixirHeld
    {
        [HarmonyPriority(Priority.High)]
        public static bool Prefix(ItemActionData _actionData, bool _bReleased)
        {
            if (!NoSkillPoints.Active || !(_actionData?.invData?.holdingEntity is EntityPlayerLocal p)) return true;
            if (_actionData.invData.itemValue?.ItemClass?.Name != NoSkillPoints.Elixir) return true;
            if (_bReleased) GameManager.ShowTooltip(p, Loc.Get("attritionNoElixir", "What you've learned by doing can't be forgotten."));
            return false;
        }
    }

    [HarmonyPatch(typeof(ItemActionEat), nameof(ItemActionEat.ExecuteInstantAction))]
    public static class Patch_NoElixirInstant
    {
        [HarmonyPriority(Priority.High)]
        public static bool Prefix(EntityAlive ent, ItemStack stack, ref bool __result)
        {
            if (!NoSkillPoints.Active || !(ent is EntityPlayerLocal p) || stack?.itemValue?.ItemClass?.Name != NoSkillPoints.Elixir) return true;
            GameManager.ShowTooltip(p, Loc.Get("attritionNoElixir", "What you've learned by doing can't be forgotten."));
            __result = false;
            return false;
        }
    }
}
