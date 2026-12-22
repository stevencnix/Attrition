using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEngine;

namespace Attrition
{
    /// <summary>Values from settings.xml in the mod folder. Defaults match the shipped file.</summary>
    public static class Settings
    {
        public static bool NeverRespawnSleepers = true;
        public static bool DisableWanderingHordes = true;
        public static int MaxAliveZombies = 240;
        public static bool Debug;

        // Finite world
        public static bool FiniteBloodMoons = true, FiniteScreamers = true, Migration = true;
        public static float BloodMoonDrawRadius = 250f, ScreamerDrawRadius = 150f, MigrationRadius = 160f;
        public static float MigrationHeatPerZombie = 25f;
        public static int MigrationMaxPerTick = 3;

        // Endgame, evolution, arrivals, goodwill, sync, factions, log
        public static bool ReclaimedSafe = true, Evolution = true, Arrivals = false, PlaytestLog = true;
        public static float GoalPercent = 100f, EvolveMax = 0.6f, SyncRadius = 300f;
        public static int ArrivalsPerDay = 3;
        public static float GoodwillPerDistrict = 0.02f, GoodwillRadius = 400f, GoodwillMax = 0.2f;

        // Research, day/night, death, learning together, ambience
        public static bool ReverseEngineering = true, Ambience = true;
        public static float ReverseBase = 0.15f, ReversePerQuality = 0.05f, ReversePerIntellect = 0.02f, ReverseMax = 0.6f;
        public static HashSet<string> UseTeaches = new HashSet<string> { "drugPainkillers", "drugVitamins" };
        public static float UseTeachChance = 0.15f;
        public static float DayShare = 0.4f, DeathPenalty = 0.2f, LearnTogether = 0.25f, LearnTogetherRadius = 20f;
        public static int AmbienceMin = 15;

        public static bool CraftFromStorage = true, MergedClaimStorage = true, StorageLog = true;
        public static bool CratePickup = true;
        public static float CratePickupSeconds = 2f;
        public static bool DoorLockpick = true;
        public static float DoorLockpickSeconds = 10f, DoorLockpickBreakChance = 0.5f;
        public static float StackMultiplier = 4f;
        public static bool HerbalAntibioticsKnown = true;
        public static string DeathMode = "revenant"; // practice | newPerson | revenant | oneLife
        public static bool OneLife => DeathMode == "oneLife";
        public static bool Revenant => DeathMode == "revenant";
        public static bool NewPerson => DeathMode == "newPerson" || DeathMode == "oneLife";

        // Revenant death: you keep what you knew, but what you carried walks off on a zombie that hunts you.
        public static string RevenantMale = "zombieJoe", RevenantFemale = "zombieArlene";
        public static int RevenantFeralAt = 100, RevenantRadiatedAt = 0; // 0 = never
        public static float RevenantHealthPerRank = 0.02f, RevenantMaxHealth = 2f, RevenantDamagePerRank = 0.005f, RevenantMaxDamage = 1.5f;
        public static float RevenantSpeed = 0.6f, RevenantSpawnRange = 70f;
        public static float RevenantWeakenPerDeath = 0.25f, RevenantGrace = 180f;

        // New Game+: reclaim this share of the county to unlock a faster run on a new map.
        public static bool NewGamePlus = true;
        public static float NgGoalPercent = 50f, NgXpPerRun = 0.25f, NgMaxXp = 3f;
        public static bool Regrowth = true, ContractsEnabled = true, ScoutNotes = true, CraftFromStorageClients = true, GrowLights = true;
        public static readonly HashSet<string> GrowRooms = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "bombshelter_10" };
        public static float StormShare = 0.5f, FortMax = 0.75f;
        public static int FortRadius = 12, FortBlocks = 400, ContractRadius = 1500;
        public static float ContractPayMultiplier = 1f;
        public static float RegrowTreeDays = 5f, RegrowRockDays = 10f, RegrowPlantDays = 3f, LegendaryScrapChance = 0.1f;

        // Living world
        public static bool Spill = true, Siege = true;
        public static float SpillHeat = 4f, SiegeRadius = 400f;
        public static int SiegeBase = 1, SiegePerWeek = 1, SiegeMax = 8;
        public static bool Streets = true;
        public static float StreetsRadius = 110f, StreetsPerSecond = 4f, StreetsReserve = 0.15f;
        public static int StreetsGroupMax = 8;
        public static bool Herding = true, Roam = true, Search = true, Remember = true;
        public static float HerdRange = 14f, HerdChance = 0.5f, RoamStep = 30f, SearchTime = 60f;
        public static int RememberMax = 40;
        public static bool Hearing = true;
        public static float HearingPerNoise = 1.5f, HearingMax = 150f, HearingRunAt = 40f, HearingWakeSleepers = 0.5f;
        public static int HearingCallIn = 12;
        public static bool Stealth = true;
        public static int StealthInvestigators = 2;
        public static float StealthReact = 4f;
        public static bool Hive = true;
        public static float HiveFirst = 30f, HiveTop = 400f, HiveSpread = 0.25f, HiveWord = 0.1f, HiveForget = 0.03f, HiveSpeed = 1f;
        public static bool Hunt = true, Reinforce = true;
        public static float ReinforcePressure = 40f, ReinforceEveryMinutes = 20f;
        public static int ReinforceMax = 50;
        public static bool Bosses = true, BossesWild = true, BossesMoon = true, BossesNotes = true, BossesRanged = true, BossesTraders = true;
        public static int BossesRoaming = 3;
        public static float BossesHealth = 1f, BossesArmour = 1500f, BossesToughness = 1f, BossesDamage = 2f, BossesHeal = 1f;
        public static bool Piles = true;
        public static float PilesHeight = 8f;
        public static int PilesRush = 12;
        public static bool Tactics = true;
        public static int TacticsMax = 30;
        public static bool Noisemakers = true;
        public static bool Bodies = true, BodiesCorpses = true;
        public static float BodiesCorpseDays = 2f, BodiesBonesDays = 1f;
        public static float BodiesRotHours = 6f, BodiesHalfLifeDays = 2f, BodiesSmell = 0.15f, BodiesSickPerBody = 0.0004f;
        public static int BodiesStenchAt = 15, BodiesBurnPerFire = 30;
        public static bool MovingHerds = true;
        public static float MovingHerdsEveryMinutes = 25f;
        public static int MovingHerdsMax = 2, MovingHerdsMinSize = 20, MovingHerdsMaxSize = 30;

        // Quests
        public static bool QuestDrawFromPopulation = true;
        public static float QuestDrawRadius = 150f, QuestPreferUncleared = 0.75f;
        public static int QuestMinPerVolume = 1;

        // What a new character starts with, besides the game's own things
        public static bool StarterKit = true;
        public static int StarterQuality = 2;
        public static string StarterWear = "armorPrimitiveHelmet,armorPrimitiveOutfit,armorPrimitiveGloves,armorPrimitiveBoots";
        public static string StarterItems = "meleeToolRepairT0StoneAxe,meleeWpnClubT0WoodenClub,gunBowT0PrimitiveBow,ammoArrowStone=40," +
            "bedrollBlockVariantHelper,medicalFirstAidBandage=3,toolCookingPot,drinkJarBoiledWater=4,foodCanChili=3,resourceWood=100";

        // Hunger and thirst of a new character: this share less, fading out over these hours of play
        public static float EarlyHungerLess = 0.5f, EarlyHungerHours = 6f;

        // Playing together
        public static bool VersionCheck = true, TeamMarkers = true, BossLootEach = true, PartyRevenants = true, SharedContracts = true;
        public static bool Downed = true;
        public static float DownedSeconds = 30f, DownedHitCost = 3f, ReviveSeconds = 5f, ReviveHealth = 0.3f, DownedAgain = 120f, DownedMateRange = 60f;
        public static bool BaseAlarms = true;
        public static bool Extraction = false, ExfilHome = true, ResetTerrain = false, Sealed = false;
        public static int RaidZones = 8, BuildArea = 50;
        public static int ExfilPay = 500;                  // Dukes the pilot wants at a pay exfil
        public static float ExfilChance = 0.5f;            // how often a chance exfil is running
        public static float RaidTime = 45f, RaidTimeTier = 5f; // minutes a raid lasts in a tier 1 zone, and how many fewer each tier up (0 = no clock)
        public static float CampRadius = 60f, RaidCountdown = 10f, ExfilSeconds = 10f, EdgeGrace = 10f, EdgeDamage = 5f, AwayGrace = 300f, ZoneCooldown = 1800f;
        public static int RaidZombies = 10, RaidZombiesTier = 8; // open-world zombies near a raider: in a tier 1 zone, and how many more each tier up
        public static float DropGrace = 60f, DropClear = 25f;     // seconds after a drop with none brought in; metres a drop lands from any building
        public static int AlarmHorde = 12;
        public static float AlarmCooldown = 600f;

        // Census
        public static bool Census = true, ClearedMarkers = true, PopulationMap = true, QuietMapLabels = true, ShareMap = true;
        public static float ScoutRadius = 200f;
        public static bool Scouting = true;
        public static int DenseThreshold = 60, ModerateThreshold = 20;
        public static int ReclaimXP = 1500;
        public static float ReclaimedLootBonus = 10f;

        // Difficulty preset
        public static string Preset = "Survivor";
        public static float DensityMultiplier = 1f;
        public static float PresetSkillScale = 1f;   // applied to skills.xml Scale
        public static float PresetLootScale = 1f;    // applied to location loot-stage bonuses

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
        public static bool LootByPlace = true;
        public static float LootLevelWeight = 0f;
        private static readonly Dictionary<Zone, Vector2> placeRanges = new Dictionary<Zone, Vector2>
        {
            { Zone.Wilderness, new Vector2(5, 35) }, { Zone.Rural, new Vector2(15, 45) }, { Zone.Residential, new Vector2(35, 75) },
            { Zone.Commercial, new Vector2(60, 110) }, { Zone.Downtown, new Vector2(90, 150) }, { Zone.Military, new Vector2(130, 190) },
        };
        public static Vector2 PlaceRange(Zone z) => placeRanges.TryGetValue(z, out Vector2 r) ? r : placeRanges[Zone.Wilderness];
        public static float LootStagePerDay = 0f; // off: a bonus for waiting makes waiting the best play
        public static float LootStageDayCap = 40f;

        public static LootZone LootMilitary = new LootZone(0.5f, 25f);
        public static LootZone LootDowntown = new LootZone(0.5f, 20f);
        public static LootZone LootCommercial = new LootZone(0.25f, 10f);
        public static LootZone LootResidential = new LootZone(0f, 0f);
        public static LootZone LootRural = new LootZone(0f, 0f);
        public static LootZone LootWilderness = new LootZone(0f, 0f);
        public static LootZone LootDefault = new LootZone(0f, 0f);

        // Values the preset scales, as read before scaling: a reload (atsettings) starts from these again.
        private static float baseKillXP = ZombieKillXPMultiplier;
        private static LootZone[] baseLoot;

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
                XElement eg = root.Element("Endgame");
                if (eg != null)
                {
                    GoalPercent = Mathf.Clamp(Float(eg, "goalPercent", GoalPercent), 1f, 100f);
                    ReclaimedSafe = AttrBool(eg, "reclaimedSafe", ReclaimedSafe);
                    GoodwillPerDistrict = Float(eg, "goodwillPerDistrict", GoodwillPerDistrict);
                    GoodwillRadius = Float(eg, "goodwillRadius", GoodwillRadius);
                    GoodwillMax = Mathf.Clamp01(Float(eg, "goodwillMax", GoodwillMax));
                }
                XElement ev = root.Element("Evolution");
                if (ev != null) { Evolution = AttrBool(ev, "enabled", Evolution); EvolveMax = Mathf.Clamp01(Float(ev, "max", EvolveMax)); }
                XElement ar = root.Element("Arrivals");
                if (ar != null) { Arrivals = AttrBool(ar, "enabled", Arrivals); ArrivalsPerDay = (int)Float(ar, "perDay", ArrivalsPerDay); }
                PlaytestLog = Bool(root, "PlaytestLog", PlaytestLog);
                XElement re = root.Element("ReverseEngineering");
                if (re != null)
                {
                    ReverseEngineering = AttrBool(re, "enabled", ReverseEngineering);
                    ReverseBase = Float(re, "base", ReverseBase);
                    ReversePerQuality = Float(re, "perQuality", ReversePerQuality);
                    ReversePerIntellect = Float(re, "perIntellect", ReversePerIntellect);
                    ReverseMax = Mathf.Clamp01(Float(re, "max", ReverseMax));
                    UseTeachChance = Mathf.Clamp01(Float(re, "useChance", UseTeachChance));
                    string[] ut = List(re, "useTeaches", null);
                    if (ut != null) UseTeaches = new HashSet<string>(ut);
                }
                CraftFromStorage = Bool(root, "CraftFromStorage", CraftFromStorage);
                XElement inf = root.Element("Infection");
                if (inf != null)
                {
                    HerbalAntibioticsKnown = AttrBool(inf, "herbalAntibioticsKnown", HerbalAntibioticsKnown);
                }
                StormShare = Mathf.Clamp01(Float(root.Element("Weather"), "stormShare", StormShare));
                XElement fo = root.Element("Fortification");
                if (fo != null) { FortRadius = (int)Float(fo, "radius", FortRadius); FortBlocks = (int)Float(fo, "blocks", FortBlocks); FortMax = Mathf.Clamp01(Float(fo, "max", FortMax)); }
                if (Bool(root, "OneLife", false)) DeathMode = "oneLife"; // pre-0.11.1 setting
                string dm = (string)root.Element("DeathMode")?.Attribute("value");
                if (!string.IsNullOrEmpty(dm))
                {
                    dm = dm.Trim().ToLowerInvariant();
                    DeathMode = dm == "newperson" || dm == "semihardcore" ? "newPerson" : dm == "onelife" || dm == "hardcore" ? "oneLife" : dm == "revenant" ? "revenant" : "practice";
                }
                XElement rv = root.Element("Revenant");
                if (rv != null)
                {
                    RevenantMale = (string)rv.Attribute("male") ?? RevenantMale;
                    RevenantFemale = (string)rv.Attribute("female") ?? RevenantFemale;
                    RevenantFeralAt = (int)Float(rv, "feralAt", RevenantFeralAt);
                    RevenantRadiatedAt = (int)Float(rv, "radiatedAt", RevenantRadiatedAt);
                    RevenantHealthPerRank = Float(rv, "healthPerRank", RevenantHealthPerRank);
                    RevenantMaxHealth = Math.Max(1f, Float(rv, "maxHealth", RevenantMaxHealth));
                    RevenantDamagePerRank = Float(rv, "damagePerRank", RevenantDamagePerRank);
                    RevenantMaxDamage = Math.Max(1f, Float(rv, "maxDamage", RevenantMaxDamage));
                    RevenantSpeed = Mathf.Clamp(Float(rv, "speed", RevenantSpeed), 0f, 10f);
                    RevenantSpawnRange = Mathf.Clamp(Float(rv, "spawnRange", RevenantSpawnRange), 30f, 110f);
                    RevenantWeakenPerDeath = Mathf.Clamp01(Float(rv, "weakenPerDeath", RevenantWeakenPerDeath));
                    RevenantGrace = Mathf.Max(0f, Float(rv, "grace", RevenantGrace));
                }
                XElement ng = root.Element("NewGamePlus");
                if (ng != null)
                {
                    NewGamePlus = AttrBool(ng, "enabled", NewGamePlus);
                    NgGoalPercent = Mathf.Clamp(Float(ng, "goalPercent", NgGoalPercent), 1f, 100f);
                    NgXpPerRun = Float(ng, "xpPerRun", NgXpPerRun);
                    NgMaxXp = Math.Max(1f, Float(ng, "maxXp", NgMaxXp));
                }
                XElement ct = root.Element("Contracts");
                if (ct != null) { ContractsEnabled = AttrBool(ct, "enabled", ContractsEnabled); ContractRadius = (int)Float(ct, "radius", ContractRadius); ContractPayMultiplier = Float(ct, "pay", ContractPayMultiplier); }
                ScoutNotes = Bool(root, "ScoutNotes", ScoutNotes);
                GrowLights = Bool(root, "GrowLights", GrowLights);
                string rooms = (string)root.Element("GrowLights")?.Attribute("rooms");
                if (rooms != null)
                {
                    GrowRooms.Clear();
                    foreach (string r in rooms.Split(',')) if (r.Trim().Length > 0) GrowRooms.Add(r.Trim());
                }
                XElement cp = root.Element("CratePickup");
                if (cp != null)
                {
                    CratePickup = AttrBool(cp, "enabled", CratePickup);
                    CratePickupSeconds = Mathf.Clamp(Float(cp, "seconds", CratePickupSeconds), 0.5f, 30f);
                }
                XElement dl = root.Element("DoorLockpick");
                if (dl != null)
                {
                    DoorLockpick = AttrBool(dl, "enabled", DoorLockpick);
                    DoorLockpickSeconds = Mathf.Clamp(Float(dl, "seconds", DoorLockpickSeconds), 1f, 120f);
                    DoorLockpickBreakChance = Mathf.Clamp(Float(dl, "breakChance", DoorLockpickBreakChance), 0f, 0.95f);
                }
                XElement cfsEl = root.Element("CraftFromStorage");
                if (cfsEl != null) CraftFromStorageClients = AttrBool(cfsEl, "clients", CraftFromStorageClients);
                XElement rg = root.Element("Regrowth");
                if (rg != null)
                {
                    Regrowth = AttrBool(rg, "enabled", Regrowth);
                    RegrowTreeDays = Float(rg, "treeDays", RegrowTreeDays);
                    RegrowRockDays = Float(rg, "rockDays", RegrowRockDays);
                    RegrowPlantDays = Float(rg, "plantDays", RegrowPlantDays);
                }
                XElement lg = root.Element("LegendaryScrap");
                if (lg != null) LegendaryScrapChance = Mathf.Clamp01(Float(lg, "chance", LegendaryScrapChance));
                XElement sm = root.Element("StackMultiplier");
                if (sm != null) StackMultiplier = Mathf.Clamp(Float(sm, "value", StackMultiplier), 0f, 100f);
                XElement cs = root.Element("ClaimStorage");
                if (cs != null) { MergedClaimStorage = AttrBool(cs, "merged", MergedClaimStorage); StorageLog = AttrBool(cs, "log", StorageLog); }
                XElement dn = root.Element("DayNight");
                if (dn != null) DayShare = Mathf.Clamp01(Float(dn, "dayShare", DayShare));
                XElement dp = root.Element("DeathPenalty");
                if (dp != null) DeathPenalty = Mathf.Clamp01(Float(dp, "practiceLost", DeathPenalty));
                XElement lt = root.Element("LearnTogether");
                if (lt != null) { LearnTogether = Float(lt, "bonusPerPartner", LearnTogether); LearnTogetherRadius = Float(lt, "radius", LearnTogetherRadius); }
                XElement am = root.Element("Ambience");
                if (am != null) { Ambience = AttrBool(am, "enabled", Ambience); AmbienceMin = (int)Float(am, "minZombies", AmbienceMin); }
                XElement lw = root.Element("LivingWorld");
                if (lw != null)
                {
                    Spill = AttrBool(lw, "spill", Spill);
                    SpillHeat = Math.Max(0.5f, Float(lw, "spillHeat", SpillHeat));
                    Siege = AttrBool(lw, "siege", Siege);
                    SiegeRadius = Float(lw, "siegeRadius", SiegeRadius);
                    SiegeBase = (int)Float(lw, "siegeBase", SiegeBase);
                    SiegePerWeek = (int)Float(lw, "siegePerWeek", SiegePerWeek);
                    SiegeMax = (int)Float(lw, "siegeMax", SiegeMax);
                }
                XElement he = root.Element("Hearing");
                if (he != null)
                {
                    Hearing = AttrBool(he, "enabled", Hearing);
                    HearingPerNoise = Float(he, "metresPerNoise", HearingPerNoise);
                    HearingMax = Float(he, "maxRange", HearingMax);
                    HearingRunAt = Float(he, "runAt", HearingRunAt);
                    HearingWakeSleepers = Mathf.Clamp01(Float(he, "wakeSleepers", HearingWakeSleepers));
                    HearingCallIn = Mathf.Max(0, (int)Float(he, "callIn", HearingCallIn));
                }
                XElement sh = root.Element("Stealth");
                if (sh != null)
                {
                    Stealth = AttrBool(sh, "enabled", Stealth);
                    StealthInvestigators = Mathf.Max(0, (int)Float(sh, "investigators", StealthInvestigators));
                    StealthReact = Mathf.Max(0f, Float(sh, "reactSeconds", StealthReact));
                }
                XElement hv = root.Element("Hive");
                if (hv != null)
                {
                    Hive = AttrBool(hv, "enabled", Hive);
                    HiveFirst = Mathf.Max(1f, Float(hv, "firstStage", HiveFirst));
                    HiveTop = Mathf.Max(HiveFirst + 1f, Float(hv, "topStage", HiveTop));
                    HiveSpread = Mathf.Clamp01(Float(hv, "spread", HiveSpread));
                    HiveWord = Mathf.Clamp01(Float(hv, "word", HiveWord));
                    HiveForget = Mathf.Clamp01(Float(hv, "forgetPerDay", HiveForget));
                    HiveSpeed = Mathf.Clamp01(Float(hv, "speed", HiveSpeed));
                }
                XElement hu = root.Element("Hunt");
                if (hu != null) Hunt = AttrBool(hu, "enabled", Hunt);
                XElement rf = root.Element("Reinforcements");
                if (rf != null)
                {
                    Reinforce = AttrBool(rf, "enabled", Reinforce);
                    ReinforcePressure = Mathf.Max(1f, Float(rf, "pressure", ReinforcePressure));
                    ReinforceEveryMinutes = Mathf.Max(1f, Float(rf, "everyMinutes", ReinforceEveryMinutes));
                    ReinforceMax = Mathf.Clamp((int)Float(rf, "maxSize", ReinforceMax), 5, 100);
                }
                XElement bs = root.Element("Bosses");
                if (bs != null)
                {
                    Bosses = AttrBool(bs, "enabled", Bosses);
                    BossesWild = AttrBool(bs, "biomes", BossesWild);
                    BossesMoon = AttrBool(bs, "bloodMoon", BossesMoon);
                    BossesRanged = AttrBool(bs, "ranged", BossesRanged);
                    BossesTraders = AttrBool(bs, "shutTraders", BossesTraders);
                    BossesNotes = AttrBool(bs, "notes", BossesNotes);
                    BossesRoaming = Mathf.Clamp((int)Float(bs, "roaming", BossesRoaming), 0, 20);
                    BossesHealth = Mathf.Max(0.1f, Float(bs, "health", BossesHealth));
                    BossesHeal = Mathf.Clamp(Float(bs, "heal", BossesHeal), 0f, 20f);
                    BossesToughness = Mathf.Clamp(Float(bs, "toughness", BossesToughness), 0.1f, 10f);
                    BossesDamage = Mathf.Clamp(Float(bs, "damage", BossesDamage), 0.1f, 10f);
                    BossesArmour = Mathf.Max(1f, Float(bs, "armour", BossesArmour));
                }
                XElement pl = root.Element("Piles");
                if (pl != null)
                {
                    Piles = AttrBool(pl, "enabled", Piles);
                    PilesHeight = Mathf.Clamp(Float(pl, "maxHeight", PilesHeight), 2f, 12f);
                    PilesRush = Mathf.Max(0, (int)Float(pl, "rush", PilesRush));
                }
                XElement tc = root.Element("Tactics");
                if (tc != null)
                {
                    Tactics = AttrBool(tc, "enabled", Tactics);
                    TacticsMax = Mathf.Max(0, (int)Float(tc, "maxZombies", TacticsMax));
                }
                XElement nm = root.Element("Noisemakers");
                if (nm != null) Noisemakers = AttrBool(nm, "enabled", Noisemakers);
                XElement bo = root.Element("Bodies");
                if (bo != null)
                {
                    Bodies = AttrBool(bo, "enabled", Bodies);
                    BodiesCorpses = AttrBool(bo, "corpses", BodiesCorpses);
                    BodiesCorpseDays = Mathf.Clamp(Float(bo, "corpseDays", BodiesCorpseDays), 0.05f, 20f);
                    BodiesBonesDays = Mathf.Clamp(Float(bo, "bonesDays", BodiesBonesDays), 0.05f, 20f);
                    BodiesRotHours = Mathf.Max(0.1f, Float(bo, "rotHours", BodiesRotHours));
                    BodiesHalfLifeDays = Mathf.Max(0.1f, Float(bo, "halfLifeDays", BodiesHalfLifeDays));
                    BodiesSmell = Mathf.Max(0f, Float(bo, "smell", BodiesSmell));
                    BodiesStenchAt = Mathf.Max(1, (int)Float(bo, "stenchAt", BodiesStenchAt));
                    BodiesSickPerBody = Mathf.Max(0f, Float(bo, "sickPerBody", BodiesSickPerBody));
                    BodiesBurnPerFire = Mathf.Max(0, (int)Float(bo, "burnPerFire", BodiesBurnPerFire));
                }
                XElement mh = root.Element("MovingHerds");
                if (mh != null)
                {
                    MovingHerds = AttrBool(mh, "enabled", MovingHerds);
                    MovingHerdsEveryMinutes = Mathf.Max(1f, Float(mh, "everyMinutes", MovingHerdsEveryMinutes));
                    MovingHerdsMax = Mathf.Max(0, (int)Float(mh, "max", MovingHerdsMax));
                    MovingHerdsMinSize = Mathf.Max(2, (int)Float(mh, "minSize", MovingHerdsMinSize));
                    MovingHerdsMaxSize = Mathf.Max(MovingHerdsMinSize / 2, (int)Float(mh, "maxSize", MovingHerdsMaxSize));
                }
                XElement st = root.Element("Streets");
                if (st != null)
                {
                    Streets = AttrBool(st, "enabled", Streets);
                    StreetsRadius = Mathf.Clamp(Float(st, "radius", StreetsRadius), 50f, 125f); // vanilla unloads biome zombies past 130 m
                    StreetsPerSecond = Mathf.Clamp(Float(st, "perSecond", StreetsPerSecond), 0.5f, 20f);
                    StreetsGroupMax = Math.Max(1, (int)Float(st, "groupMax", StreetsGroupMax));
                    StreetsReserve = Mathf.Clamp(Float(st, "reserve", StreetsReserve), 0f, 0.8f);
                }
                XElement ro = root.Element("Roaming");
                if (ro != null)
                {
                    Herding = AttrBool(ro, "herd", Herding);
                    HerdRange = Mathf.Clamp(Float(ro, "herdRange", HerdRange), 3f, 40f);
                    HerdChance = Mathf.Clamp01(Float(ro, "herdChance", HerdChance));
                    Roam = AttrBool(ro, "roam", Roam);
                    RoamStep = Mathf.Clamp(Float(ro, "roamStep", RoamStep), 5f, 60f);
                    Search = AttrBool(ro, "search", Search);
                    SearchTime = Mathf.Clamp(Float(ro, "searchTime", SearchTime), 5f, 600f);
                    Remember = AttrBool(ro, "remember", Remember);
                    RememberMax = Mathf.Clamp((int)Float(ro, "rememberMax", RememberMax), 0, 64);
                }
                XElement q = root.Element("Quests");
                if (q != null)
                {
                    QuestDrawFromPopulation = AttrBool(q, "drawFromPopulation", QuestDrawFromPopulation);
                    QuestDrawRadius = Float(q, "radius", QuestDrawRadius);
                    QuestMinPerVolume = (int)Float(q, "minPerVolume", QuestMinPerVolume);
                    QuestPreferUncleared = Mathf.Clamp01(Float(q, "preferUncleared", QuestPreferUncleared));
                }
                XElement kit = root.Element("StarterKit");
                if (kit != null)
                {
                    StarterKit = AttrBool(kit, "enabled", StarterKit);
                    StarterQuality = Mathf.Clamp((int)Float(kit, "quality", StarterQuality), 1, 6);
                    StarterWear = (string)kit.Attribute("wear") ?? StarterWear;
                    StarterItems = (string)kit.Attribute("items") ?? StarterItems;
                }
                XElement team = root.Element("Team");
                if (team != null)
                {
                    VersionCheck = AttrBool(team, "versionCheck", VersionCheck);
                    TeamMarkers = AttrBool(team, "markers", TeamMarkers);
                    BossLootEach = AttrBool(team, "bossLootEach", BossLootEach);
                    PartyRevenants = AttrBool(team, "partyRevenants", PartyRevenants);
                    SharedContracts = AttrBool(team, "sharedContracts", SharedContracts);
                }
                XElement down = root.Element("Downed");
                if (down != null)
                {
                    Downed = AttrBool(down, "enabled", Downed);
                    DownedSeconds = Mathf.Max(5f, Float(down, "seconds", DownedSeconds));
                    DownedHitCost = Mathf.Max(0f, Float(down, "hitCost", DownedHitCost));
                    ReviveSeconds = Mathf.Max(1f, Float(down, "revive", ReviveSeconds));
                    ReviveHealth = Mathf.Clamp(Float(down, "health", ReviveHealth), 0.05f, 1f);
                    DownedAgain = Mathf.Max(0f, Float(down, "again", DownedAgain));
                    DownedMateRange = Mathf.Max(5f, Float(down, "mateRange", DownedMateRange));
                }
                XElement alarm = root.Element("BaseAlarm");
                if (alarm != null)
                {
                    BaseAlarms = AttrBool(alarm, "enabled", BaseAlarms);
                    AlarmHorde = Mathf.Max(1, Mathf.RoundToInt(Float(alarm, "horde", AlarmHorde)));
                    AlarmCooldown = Mathf.Max(30f, Float(alarm, "cooldown", AlarmCooldown));
                }
                XElement ex = root.Element("Extraction");
                if (ex != null)
                {
                    Extraction = AttrBool(ex, "enabled", Extraction);
                    CampRadius = Mathf.Max(30f, Float(ex, "campRadius", CampRadius));
                    RaidCountdown = Mathf.Max(3f, Float(ex, "countdown", RaidCountdown));
                    ExfilSeconds = Mathf.Max(1f, Float(ex, "exfilSeconds", ExfilSeconds));
                    ExfilHome = AttrBool(ex, "exfilHome", ExfilHome);
                    EdgeGrace = Float(ex, "edgeGrace", EdgeGrace);
                    EdgeDamage = Float(ex, "edgeDamage", EdgeDamage);
                    AwayGrace = Mathf.Max(30f, Float(ex, "awayGrace", AwayGrace));
                    ZoneCooldown = Float(ex, "cooldown", ZoneCooldown);
                    RaidTime = Mathf.Max(0f, Float(ex, "raidTime", RaidTime));
                    RaidTimeTier = Mathf.Max(0f, Float(ex, "raidTimeTier", RaidTimeTier));
                    ExfilPay = Mathf.Max(0, Mathf.RoundToInt(Float(ex, "exfilPay", ExfilPay)));
                    ExfilChance = Mathf.Clamp01(Float(ex, "exfilChance", ExfilChance));
                    RaidZombies = Mathf.Max(0, Mathf.RoundToInt(Float(ex, "raidZombies", RaidZombies)));
                    RaidZombiesTier = Mathf.Max(0, Mathf.RoundToInt(Float(ex, "raidZombiesTier", RaidZombiesTier)));
                    DropGrace = Mathf.Max(0f, Float(ex, "dropGrace", DropGrace));
                    DropClear = Mathf.Clamp(Float(ex, "dropClear", DropClear), 0f, 60f);
                    ResetTerrain = AttrBool(ex, "resetTerrain", ResetTerrain);
                    RaidZones = Mathf.Clamp(Mathf.RoundToInt(Float(ex, "zones", RaidZones)), 1, 30);
                    Sealed = AttrBool(ex, "sealed", Sealed);
                    BuildArea = Mathf.Clamp(Mathf.RoundToInt(Float(ex, "buildYard", BuildArea)), 0, 100);
                }
                XElement eh = root.Element("EarlyHunger");
                if (eh != null)
                {
                    EarlyHungerLess = Mathf.Clamp(Float(eh, "less", EarlyHungerLess), 0f, 0.9f);
                    EarlyHungerHours = Float(eh, "hours", EarlyHungerHours);
                }
                XElement cen = root.Element("Census");
                if (cen != null)
                {
                    Census = AttrBool(cen, "enabled", Census);
                    ClearedMarkers = AttrBool(cen, "markers", ClearedMarkers);
                    PopulationMap = AttrBool(cen, "populationMap", PopulationMap);
                    QuietMapLabels = AttrBool(cen, "quietLabels", QuietMapLabels);
                    ShareMap = AttrBool(cen, "shareMap", ShareMap);
                    ScoutRadius = Float(cen, "scoutRadius", ScoutRadius);
                    Scouting = AttrBool(cen, "scouting", Scouting);
                    DenseThreshold = (int)Float(cen, "dense", DenseThreshold);
                    ModerateThreshold = (int)Float(cen, "moderate", ModerateThreshold);
                    SyncRadius = Math.Max(ScoutRadius, Float(cen, "syncRadius", SyncRadius));
                    ReclaimXP = (int)Float(cen, "reclaimXP", ReclaimXP);
                    ReclaimedLootBonus = Float(cen, "reclaimedLootBonus", ReclaimedLootBonus);
                }

                Preset = (string)root.Element("Preset")?.Attribute("value") ?? Preset;
                DensityMultiplier = root.Element("Preset")?.Attribute("density") != null ? Float(root.Element("Preset"), "density", 1f) : -1f;

                NeverRespawnLoot = Bool(root, "NeverRespawnLoot", NeverRespawnLoot);
                ZombieKillXPMultiplier = FloatValue(root, "ZombieKillXPMultiplier", baseKillXP);
                baseKillXP = ZombieKillXPMultiplier;

                XElement lbp = root.Element("LootByPlace");
                if (lbp != null)
                {
                    LootByPlace = AttrBool(lbp, "enabled", LootByPlace);
                    LootLevelWeight = Float(lbp, "levelWeight", LootLevelWeight);
                    foreach (XElement z in lbp.Elements())
                        if (Enum.TryParse(z.Name.LocalName, out Zone zone))
                            placeRanges[zone] = new Vector2(Float(z, "min", PlaceRange(zone).x), Math.Max(Float(z, "min", 0), Float(z, "max", PlaceRange(zone).y)));
                }
                if (baseLoot != null)
                {
                    LootMilitary = baseLoot[0]; LootDowntown = baseLoot[1]; LootCommercial = baseLoot[2];
                    LootResidential = baseLoot[3]; LootRural = baseLoot[4]; LootWilderness = baseLoot[5];
                }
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
                baseLoot = new[] { LootMilitary, LootDowntown, LootCommercial, LootResidential, LootRural, LootWilderness };
                ApplyPreset();
                Validate();
                Log.Out($"[Attrition] Preset {Preset}: density x{DensityMultiplier}, skills x{PresetSkillScale}, loot bonus x{PresetLootScale}, kill XP x{ZombieKillXPMultiplier}");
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

        /// <summary>
        /// Difficulty presets. Scavenger: fewer zombies, faster learning, richer loot.
        /// Survivor: as configured. Last Stand: more zombies, slower learning, poorer loot.
        /// Custom: nothing changed. A "density" attribute on Preset overrides the preset's density.
        /// </summary>
        private static void ApplyPreset()
        {
            float density, skills, loot, killXP;
            switch ((Preset ?? "").Trim().ToLowerInvariant())
            {
                case "scavenger": density = 0.6f; skills = 1.5f; loot = 1.25f; killXP = 1.25f; break;
                case "laststand":
                case "last stand": density = 1.5f; skills = 0.75f; loot = 0.8f; killXP = 0.75f; break;
                case "custom": density = 1f; skills = 1f; loot = 1f; killXP = 1f; break;
                default: Preset = "Survivor"; density = 1f; skills = 1f; loot = 1f; killXP = 1f; break;
            }
            if (DensityMultiplier < 0f) DensityMultiplier = density;
            PresetSkillScale = skills;
            PresetLootScale = loot;
            ZombieKillXPMultiplier *= killXP;
            LootMilitary = Scale(LootMilitary, loot); LootDowntown = Scale(LootDowntown, loot);
            LootCommercial = Scale(LootCommercial, loot); LootResidential = Scale(LootResidential, loot);
            LootRural = Scale(LootRural, loot); LootWilderness = Scale(LootWilderness, loot);
        }

        private static LootZone Scale(LootZone z, float f) => new LootZone(z.Mod * f, z.Bonus * f);

        /// <summary>Warn about values that will misbehave.</summary>
        private static void Validate()
        {
            void Warn(string m) => Log.Warning("[Attrition] settings.xml: " + m);
            if (MaxAliveZombies > 300) Warn($"MaxAliveZombies {MaxAliveZombies} is very high and will cost a lot of CPU.");
            if (MaxAliveZombies > 0 && MaxAliveZombies < 40) Warn($"MaxAliveZombies {MaxAliveZombies} is low; cities will look empty.");
            if (DensityMultiplier > 3f) Warn($"density x{DensityMultiplier}: areas are capped at 255 zombies per spawn line.");
            if (BloodMoonDrawRadius < 80f) Warn("bloodMoonRadius under 80 m: blood moons will draw from a single area.");
            if (ScreamerDrawRadius < 80f) Warn("screamerRadius under 80 m: screamers will rarely find anyone to call.");
            if (MigrationRadius < 80f) Warn("migrationRadius under 80 m: noise can only pull from the same area.");
            if (ZombieKillXPMultiplier <= 0f) Warn("ZombieKillXPMultiplier is 0: zombie kills give no XP and train no skills.");
            if (MulDowntown < MulRural) Warn("downtown sleeper multiplier is below rural: cities will be emptier than farms.");
            if (LootStagePerDay > 5f) Warn($"LootStage perDay {LootStagePerDay} reaches top-tier loot within days.");
        }

        private static bool AttrBool(XElement el, string attr, bool def) =>
            bool.TryParse((string)el.Attribute(attr), out bool v) ? v : def;

        private static string Value(XElement root, string name) => (string)root.Element(name)?.Attribute("value");

        private static bool Bool(XElement root, string name, bool def) =>
            bool.TryParse(Value(root, name), out bool v) ? v : def;

        private static int Int(XElement root, string name, int def) =>
            int.TryParse(Value(root, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : def;

        private static float Float(XElement el, string attr, float def) =>
            el != null && float.TryParse((string)el.Attribute(attr), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? Math.Max(0f, v) : def;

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
