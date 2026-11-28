using System;
using System.IO;
using System.Xml.Linq;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// What one character leaves the next (client side, like all progression).
    /// * Legacy points: a revenant death (settings.xml DeathMode revenant) gives one point per
    ///   RanksPerLegacyPoint perk ranks and attribute levels lost. Each buys one rank or level with the
    ///   skills window's buy buttons, which are shown only while you have points.
    /// * New Game+: reclaiming NgGoalPercent of the county unlocks the next run. The highest run
    ///   unlocked is kept per player outside the save (user data folder, Attrition/legacy.xml); a new
    ///   character takes it, and learns NgXpPerRun faster per run, up to NgMaxXp.
    /// </summary>
    public static class Legacy
    {
        public const string PointsCvar = "_lh_legacyPoints";
        public const string RunCvar = "_lh_ngRun";
        /// <summary>Ranks lost at the last death. Sent to the server, which sizes the revenant by it.</summary>
        public const string PowerCvar = "attritionRevenantPower";

        private static int unlocked = -1;
        private static float checkTimer;

        private static string FilePath => Path.Combine(GameIO.GetUserGameDataDir(), "Attrition", "legacy.xml");

        public static int Points(EntityPlayer p) => p?.Buffs == null ? 0 : Mathf.Max(0, Mathf.RoundToInt(p.Buffs.GetCustomVar(PointsCvar)));

        public static void SetPoints(EntityPlayer p, int n) => p.Buffs.SetCustomVar(PointsCvar, Mathf.Max(0, n), _netSync: false);

        public static int Run(EntityPlayer p) => p?.Buffs == null ? 1 : Mathf.Max(1, Mathf.RoundToInt(p.Buffs.GetCustomVar(RunCvar)));

        /// <summary>Skill XP multiplier for this character's run.</summary>
        public static float XPFactor(EntityPlayer p) =>
            !Settings.NewGamePlus || p == null ? 1f : Mathf.Min(Settings.NgMaxXp, 1f + Settings.NgXpPerRun * (Run(p) - 1));

        /// <summary>Perk ranks and attribute levels above where a new character starts.</summary>
        public static int Ranks(EntityPlayer p)
        {
            if (p?.Progression == null || Progression.ProgressionClasses == null) return 0;
            int n = 0;
            foreach (ProgressionClass pc in Progression.ProgressionClasses.Values)
            {
                if (!(pc.IsPerk || pc.IsAttribute)) continue;
                ProgressionValue pv = p.Progression.GetProgressionValue(pc.Name);
                if (pv == null) continue;
                int start = pc.IsAttribute ? Mathf.Max(1, pc.MinLevel) : Mathf.Max(0, pc.MinLevel);
                n += Mathf.Max(0, pv.Level - start);
            }
            return n;
        }

        /// <summary>
        /// Revenant death, before anything is reset or dropped: tell the server how strong the revenant
        /// is, and bank the legacy points.
        /// </summary>
        public static void OnRevenantDeath(EntityPlayerLocal p)
        {
            int ranks = Ranks(p);
            p.Buffs.SetCustomVar(PowerCvar, ranks, _netSync: false);
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
                p.Buffs.SetCustomVarNetwork(PowerCvar, ranks);
            int gained = ranks / Settings.RanksPerLegacyPoint;
            SetPoints(p, Points(p) + gained);
            Log.Out($"[Attrition] Revenant death: {ranks} ranks lost, {gained} legacy points (now {Points(p)})");
        }

        public static string DeathText(EntityPlayerLocal p) =>
            Loc.Format("attritionRevenantDeath",
                "You wake up as someone new. What you carried got up and walked away, and it's coming for you. Kill it to get your gear back. Legacy points to spend in the skills window: {0}.",
                Points(p));

        /// <summary>Client tick (MovementTracker): give a new character its run, and watch for the NG+ goal.</summary>
        public static void Tick(EntityPlayerLocal p, float dt)
        {
            if (p.Buffs.GetCustomVar(RunCvar) <= 0f)
            {
                int run = Mathf.Max(1, Unlocked());
                p.Buffs.SetCustomVar(RunCvar, run, _netSync: false);
                if (run > 1)
                    GameManager.ShowTooltip(p, Loc.Format("attritionNgStart", "New Game+ run {0}: you learn {1:0.##}x faster.", run, XPFactor(p)));
                Log.Out($"[Attrition] New Game+: this character is on run {run} (skill XP x{XPFactor(p):0.##})");
            }

            checkTimer += dt;
            if (checkTimer < 10f) return;
            checkTimer = 0f;
            if (!Settings.NewGamePlus || AreaCache.CountyTotal <= 0) return;
            float pct = 100f * AreaCache.CountyReclaimed / AreaCache.CountyTotal;
            if (pct < Settings.NgGoalPercent) return;
            int next = Run(p) + 1;
            if (Unlocked() >= next) return;
            SaveUnlocked(next);
            float xp = Mathf.Min(Settings.NgMaxXp, 1f + Settings.NgXpPerRun * (next - 1));
            string text = Loc.Format("attritionNgUnlocked",
                "New Game+ unlocked: {0:0}% of the county is reclaimed. Start a new world and your next character begins with nothing, but learns {1:0.##}x faster (run {2}). You can keep playing this one.",
                pct, xp, next);
            GameManager.ShowTooltip(p, text, "quest_master_complete");
            if (p.PlayerUI?.xui != null)
                XUiC_MessageBoxWindowGroup.ShowOk(p.PlayerUI.xui, Loc.Get("attritionNgTitle", "New Game+ unlocked"), text, "", null, false, true);
            Log.Out($"[Attrition] New Game+: run {next} unlocked");
        }

        public static int Unlocked()
        {
            if (unlocked >= 0) return unlocked;
            unlocked = 1;
            try
            {
                if (File.Exists(FilePath))
                    unlocked = Math.Max(1, (int?)XDocument.Load(FilePath).Root?.Attribute("unlocked") ?? 1);
            }
            catch (Exception e) { Log.Warning("[Attrition] Could not read " + FilePath + ": " + e.Message); }
            return unlocked;
        }

        public static void SaveUnlocked(int run)
        {
            unlocked = run;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                new XDocument(new XElement("AttritionLegacy", new XAttribute("unlocked", run))).Save(FilePath);
            }
            catch (Exception e) { Log.Warning("[Attrition] Could not save " + FilePath + ": " + e.Message); }
        }

        public static string Tooltip(EntityPlayerLocal p, ProgressionValue skill, int level, string fallback)
        {
            int pts = Points(p);
            if (pts <= 0 || skill?.ProgressionClass == null || !(skill.ProgressionClass.IsPerk || skill.ProgressionClass.IsAttribute)) return fallback;
            if (skill.Level + 1 != level || level > skill.CalculatedMaxLevel(p)) return fallback;
            return Loc.Format("attritionLegacyCost", "1 legacy point ({0} left)", pts);
        }

        /// <summary>Buy one level with a legacy point (vanilla's buy, minus skill points). True if bought.</summary>
        public static bool Buy(XUi xui, ProgressionValue skill, int level)
        {
            EntityPlayerLocal p = xui?.playerUI?.entityPlayer;
            if (p == null || skill?.ProgressionClass == null || Points(p) <= 0) return false;
            if (!(skill.ProgressionClass.IsPerk || skill.ProgressionClass.IsAttribute)) return false;
            if (skill.Level + 1 != level || skill.CalculatedMaxLevel(p) < level || !skill.CanPurchase(p, level)) return false;
            skill.Level++;
            SetPoints(p, Points(p) - 1);
            if (skill.ProgressionClass.IsPerk)
            {
                p.MinEventContext.ProgressionValue = skill;
                p.FireEvent(MinEventTypes.onPerkLevelChanged);
            }
            xui.Recipes?.RefreshTrackedRecipe();
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
                SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(
                    NetPackageManager.GetPackage<NetPackageEntitySetSkillLevelServer>().Setup(p.entityId, skill.Name, skill.Level));
            p.Progression.bProgressionStatsChanged = true;
            p.bPlayerStatsChanged = true;
            Audio.Manager.PlayInsidePlayerHead("ui_skill_purchase");
            return true;
        }
    }

    // Buy buttons spend legacy points when there are any (NoSkillPoints blocks them otherwise).
    [HarmonyPatch(typeof(XUiC_SkillPerkLevel), nameof(XUiC_SkillPerkLevel.btnBuy_OnPress))]
    public static class Patch_LegacyBuyPerk
    {
        [HarmonyPriority(Priority.High)]
        public static bool Prefix(XUiC_SkillPerkLevel __instance)
        {
            if (Legacy.Points(__instance.xui?.playerUI?.entityPlayer) <= 0) return true;
            if (Legacy.Buy(__instance.xui, __instance.CurrentSkill, __instance.level))
            {
                __instance.WindowGroup.Controller.RefreshBindingsSelfAndChildren();
                __instance.WindowGroup.Controller.SetAllChildrenDirty();
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(XUiC_SkillAttributeLevel), nameof(XUiC_SkillAttributeLevel.btnBuy_OnPress))]
    public static class Patch_LegacyBuyAttribute
    {
        [HarmonyPriority(Priority.High)]
        public static bool Prefix(XUiC_SkillAttributeLevel __instance)
        {
            if (Legacy.Points(__instance.xui?.playerUI?.entityPlayer) <= 0) return true;
            if (Legacy.Buy(__instance.xui, __instance.CurrentSkill, __instance.level))
            {
                __instance.WindowGroup.Controller.RefreshBindingsSelfAndChildren();
                __instance.WindowGroup.Controller.SetAllChildrenDirty();
            }
            return false;
        }
    }

    // While there are legacy points, a buyable level's tooltip shows the point cost instead of skill points.
    [HarmonyPatch(typeof(XUiC_SkillPerkLevel), nameof(XUiC_SkillPerkLevel.GetBindingValueInternal))]
    public static class Patch_LegacyTooltipPerk
    {
        public static void Postfix(XUiC_SkillPerkLevel __instance, ref string _value, string _bindingName)
        {
            if (_bindingName == "buytooltip") _value = Legacy.Tooltip(__instance.xui?.playerUI?.entityPlayer, __instance.CurrentSkill, __instance.level, _value);
        }
    }

    [HarmonyPatch(typeof(XUiC_SkillAttributeLevel), nameof(XUiC_SkillAttributeLevel.GetBindingValueInternal))]
    public static class Patch_LegacyTooltipAttribute
    {
        public static void Postfix(XUiC_SkillAttributeLevel __instance, ref string _value, string _bindingName)
        {
            if (_bindingName == "buytooltip") _value = Legacy.Tooltip(__instance.xui?.playerUI?.entityPlayer, __instance.CurrentSkill, __instance.level, _value);
        }
    }
}
