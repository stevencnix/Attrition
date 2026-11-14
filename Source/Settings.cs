using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Attrition
{
    /// <summary>Values from settings.xml in the mod folder. Defaults match the shipped file.</summary>
    public static class Settings
    {
        public static bool NeverRespawnSleepers = true;
        public static bool DisableWanderingHordes = true;
        public static int MaxAliveZombies = 120;
        public static bool Debug;

        // Finite world
        public static bool FiniteBloodMoons = true, FiniteScreamers = true, Migration = true;
        public static float BloodMoonDrawRadius = 250f, ScreamerDrawRadius = 150f, MigrationRadius = 160f;
        public static float MigrationHeatPerZombie = 25f;
        public static int MigrationMaxPerTick = 3;

        // Census
        public static bool Census = true, ClearedMarkers = true;
        public static int ReclaimXP = 1500;
        public static float ReclaimedLootBonus = 10f;

        // Difficulty preset
        public static string Preset = "Survivor";
        public static float DensityMultiplier = 1f;

        public static float MulMilitary = 1.5f;
        public static float MulDowntown = 2.0f;
        public static float MulCommercial = 1.5f;
        public static float MulResidential = 1.0f;
        public static float MulRural = 0.6f;
        public static float MulWilderness = 0.5f;

        public static string[] MilitaryThemes = { "siteMilitary", "checkpoint" };
        public static string[] MilitaryPrefixes = { "army_camp", "base_military", "bunker", "installation_red_mesa", "roadside_checkpoint" };

        public static string MilitarySleeperGroup = "GroupZomSoldier";
        public static HashSet<string> MilitaryReplaceGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "GroupGenericZombie", "ZomUtilityWorker", "ZomBusinessman", "ZomJanitorOnly", "GroupZomBadass"
        };

        // Loot
        public struct LootZone
        {
            public float Mod, Bonus;
            public LootZone(float mod, float bonus) { Mod = mod; Bonus = bonus; }
        }

        public static bool NeverRespawnLoot = true;
        public static float ZombieKillXPMultiplier = 2f;
        public static float LootStagePerDay = 0.5f;
        public static float LootStageDayCap = 40f;

        public static LootZone LootMilitary = new LootZone(0.5f, 25f);
        public static LootZone LootDowntown = new LootZone(0.5f, 20f);
        public static LootZone LootCommercial = new LootZone(0.25f, 10f);
        public static LootZone LootResidential = new LootZone(0f, 0f);
        public static LootZone LootRural = new LootZone(0f, 0f);
        public static LootZone LootWilderness = new LootZone(0f, 0f);
        public static LootZone LootDefault = new LootZone(0f, 0f);

        public static LootZone LootFor(Zone zone)
        {
            switch (zone)
            {
                case Zone.Military: return LootMilitary;
                case Zone.Downtown: return LootDowntown;
                case Zone.Commercial: return LootCommercial;
                case Zone.Residential: return LootResidential;
                case Zone.Rural: return LootRural;
                case Zone.Wilderness: return LootWilderness;
                default: return LootDefault;
            }
        }

        public static void Load(string modPath)
        {
            string file = Path.Combine(modPath, "settings.xml");
            if (!File.Exists(file))
            {
                Log.Warning("[Attrition] settings.xml not found, using defaults");
                return;
            }

            try
            {
                XElement root = XDocument.Load(file).Root;
                NeverRespawnSleepers = Bool(root, "NeverRespawnSleepers", NeverRespawnSleepers);
                DisableWanderingHordes = Bool(root, "DisableWanderingHordes", DisableWanderingHordes);
                MaxAliveZombies = Int(root, "MaxAliveZombies", MaxAliveZombies);
                Debug = Bool(root, "Debug", Debug);

                XElement mul = root.Element("SleeperMultiplier");
                if (mul != null)
                {
                    MulMilitary = Float(mul, "military", MulMilitary);
                    MulDowntown = Float(mul, "downtown", MulDowntown);
                    MulCommercial = Float(mul, "commercial", MulCommercial);
                    MulResidential = Float(mul, "residential", MulResidential);
                    MulRural = Float(mul, "rural", MulRural);
                    MulWilderness = Float(mul, "wilderness", MulWilderness);
                }

                XElement mil = root.Element("Military");
                if (mil != null)
                {
                    MilitaryThemes = List(mil, "themes", MilitaryThemes);
                    MilitaryPrefixes = List(mil, "prefixes", MilitaryPrefixes);
                }

                XElement ms = root.Element("MilitarySleepers");
                if (ms != null)
                {
                    MilitarySleeperGroup = (string)ms.Attribute("group") ?? MilitarySleeperGroup;
                    string[] replace = List(ms, "replace", null);
                    if (replace != null)
                    {
                        MilitaryReplaceGroups = new HashSet<string>(replace, StringComparer.OrdinalIgnoreCase);
                    }
                }

                XElement fw = root.Element("FiniteWorld");
                if (fw != null)
                {
                    FiniteBloodMoons = AttrBool(fw, "bloodMoons", FiniteBloodMoons);
                    BloodMoonDrawRadius = Float(fw, "bloodMoonRadius", BloodMoonDrawRadius);
                    FiniteScreamers = AttrBool(fw, "screamers", FiniteScreamers);
                    ScreamerDrawRadius = Float(fw, "screamerRadius", ScreamerDrawRadius);
                    Migration = AttrBool(fw, "migration", Migration);
                    MigrationRadius = Float(fw, "migrationRadius", MigrationRadius);
                    MigrationHeatPerZombie = Math.Max(1f, Float(fw, "heatPerZombie", MigrationHeatPerZombie));
                    MigrationMaxPerTick = (int)Float(fw, "maxPerTick", MigrationMaxPerTick);
                }
                XElement cen = root.Element("Census");
                if (cen != null)
                {
                    Census = AttrBool(cen, "enabled", Census);
                    ClearedMarkers = AttrBool(cen, "markers", ClearedMarkers);
                    ReclaimXP = (int)Float(cen, "reclaimXP", ReclaimXP);
                    ReclaimedLootBonus = Float(cen, "reclaimedLootBonus", ReclaimedLootBonus);
                }

                NeverRespawnLoot = Bool(root, "NeverRespawnLoot", NeverRespawnLoot);
                ZombieKillXPMultiplier = FloatValue(root, "ZombieKillXPMultiplier", ZombieKillXPMultiplier);

                XElement ls = root.Element("LootStage");
                if (ls != null)
                {
                    LootStagePerDay = Float(ls, "perDay", LootStagePerDay);
                    LootStageDayCap = Float(ls, "dayCap", LootStageDayCap);
                    LootMilitary = ReadZone(ls, "Military", LootMilitary);
                    LootDowntown = ReadZone(ls, "Downtown", LootDowntown);
                    LootCommercial = ReadZone(ls, "Commercial", LootCommercial);
                    LootResidential = ReadZone(ls, "Residential", LootResidential);
                    LootRural = ReadZone(ls, "Rural", LootRural);
                    LootWilderness = ReadZone(ls, "Wilderness", LootWilderness);
                }

                Log.Out($"[Attrition] Loot: NeverRespawnLoot={NeverRespawnLoot}, ZombieKillXP x{ZombieKillXPMultiplier}, " +
                        $"lootstage +{LootStagePerDay}/day (cap {LootStageDayCap}), downtown {LootDowntown.Mod}/{LootDowntown.Bonus}, " +
                        $"military {LootMilitary.Mod}/{LootMilitary.Bonus}");
                Log.Out($"[Attrition] Settings loaded: NeverRespawnSleepers={NeverRespawnSleepers}, " +
                        $"DisableWanderingHordes={DisableWanderingHordes}, MaxAliveZombies={MaxAliveZombies}, " +
                        $"multipliers mil={MulMilitary} dt={MulDowntown} com={MulCommercial} res={MulResidential} " +
                        $"rur={MulRural} wild={MulWilderness}");
            }
            catch (Exception e)
            {
                Log.Error("[Attrition] Failed to read settings.xml, using defaults: " + e.Message);
            }
        }

        private static bool AttrBool(XElement el, string attr, bool def) =>
            bool.TryParse((string)el.Attribute(attr), out bool v) ? v : def;

        private static string Value(XElement root, string name) => (string)root.Element(name)?.Attribute("value");

        private static bool Bool(XElement root, string name, bool def) =>
            bool.TryParse(Value(root, name), out bool v) ? v : def;

        private static int Int(XElement root, string name, int def) =>
            int.TryParse(Value(root, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : def;

        private static float Float(XElement el, string attr, float def) =>
            float.TryParse((string)el.Attribute(attr), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? Math.Max(0f, v) : def;

        private static float FloatValue(XElement root, string name, float def) =>
            float.TryParse(Value(root, name), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? Math.Max(0f, v) : def;

        // Zone loot modifiers may be negative (to make a district poorer), so no clamp here.
        private static LootZone ReadZone(XElement parent, string name, LootZone def)
        {
            XElement el = parent.Element(name);
            if (el == null) return def;
            float mod = float.TryParse((string)el.Attribute("mod"), NumberStyles.Float, CultureInfo.InvariantCulture, out float m) ? m : def.Mod;
            float bonus = float.TryParse((string)el.Attribute("bonus"), NumberStyles.Float, CultureInfo.InvariantCulture, out float b) ? b : def.Bonus;
            return new LootZone(mod, bonus);
        }

        private static string[] List(XElement el, string attr, string[] def)
        {
            string s = (string)el.Attribute(attr);
            if (s == null) return def;
            return s.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
        }
    }
}
