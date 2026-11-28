using System;
using System.IO;
using System.Xml.Linq;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// What one character leaves the next (client side, like all progression).
    /// * Revenant power: a revenant death (settings.xml DeathMode revenant) tells the server how far
    ///   the character had come, which sizes the revenant.
    /// * New Game+: reclaiming NgGoalPercent of the county unlocks the next run. The highest run
    ///   unlocked is kept per player outside the save (user data folder, Attrition/legacy.xml); a new
    ///   character takes it, and learns NgXpPerRun faster per run, up to NgMaxXp.
    /// </summary>
    public static class Legacy
    {
        public const string RunCvar = "_lh_ngRun";
        /// <summary>Perk ranks and attribute levels at the last death. Sent to the server, which sizes the revenant by it.</summary>
        public const string PowerCvar = "attritionRevenantPower";

        private static int unlocked = -1;
        private static float checkTimer;

        private static string FilePath => Path.Combine(GameIO.GetUserGameDataDir(), "Attrition", "legacy.xml");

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

        /// <summary>Revenant death, before the drop: tell the server how strong the revenant is.</summary>
        public static void OnRevenantDeath(EntityPlayerLocal p)
        {
            int ranks = Ranks(p);
            p.Buffs.SetCustomVar(PowerCvar, ranks, _netSync: false);
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
                p.Buffs.SetCustomVarNetwork(PowerCvar, ranks);
            Log.Out($"[Attrition] Revenant death: power {ranks} (perk ranks and attribute levels)");
        }

        public static string DeathText() =>
            Loc.Get("attritionRevenantDeath",
                "You come back with nothing. What you carried got up and walked away, and it's coming for you. Kill it to get your gear back.");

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
    }
}
