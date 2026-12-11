using System;
using System.Collections.Generic;

namespace Attrition
{
    public enum Zone { Default, Military, Downtown, Commercial, Residential, Rural, Wilderness }

    /// <summary>Works out what kind of place a POI is from its prefab tags, theme tags and name.</summary>
    public static class Zones
    {
        private static FastTags<TagGroup.Poi> tDowntown, tCommercial, tResidential, tRural, tWilderness, tCountryTown;
        private static FastTags<TagGroup.Poi>[] militaryThemes;
        private static bool ready;

        /// <summary>The virtual POI tag used by spawning.xml ("tags=military").</summary>
        public static FastTags<TagGroup.Poi> MilitaryTag;

        private static readonly Dictionary<Prefab, bool> militaryCache = new Dictionary<Prefab, bool>();

        public static void Init()
        {
            tDowntown = FastTags<TagGroup.Poi>.Parse("downtown");
            tCommercial = FastTags<TagGroup.Poi>.Parse("commercial,industrial");
            tResidential = FastTags<TagGroup.Poi>.Parse("residential");
            tRural = FastTags<TagGroup.Poi>.Parse("countrytown,countryresidential,rural");
            tWilderness = FastTags<TagGroup.Poi>.Parse("wilderness");
            tCountryTown = FastTags<TagGroup.Poi>.Parse("countrytown,countryresidential");
            MilitaryTag = FastTags<TagGroup.Poi>.Parse("military");

            militaryThemes = new FastTags<TagGroup.Poi>[Settings.MilitaryThemes.Length];
            for (int i = 0; i < militaryThemes.Length; i++)
            {
                militaryThemes[i] = FastTags<TagGroup.Poi>.Parse(Settings.MilitaryThemes[i]);
            }
            ready = true;
        }

        public static bool IsMilitary(Prefab prefab)
        {
            if (prefab == null) return false;
            if (!ready) Init();
            if (militaryCache.TryGetValue(prefab, out bool cached)) return cached;

            bool result = false;
            FastTags<TagGroup.Poi> theme = prefab.ThemeTags;
            for (int i = 0; i < militaryThemes.Length && !result; i++)
            {
                if (theme.Test_AnySet(militaryThemes[i])) result = true;
            }

            string name = prefab.PrefabName;
            for (int i = 0; i < Settings.MilitaryPrefixes.Length && !result; i++)
            {
                if (name.StartsWith(Settings.MilitaryPrefixes[i], StringComparison.OrdinalIgnoreCase)) result = true;
            }

            militaryCache[prefab] = result;
            return result;
        }

        public static Zone Classify(Prefab prefab)
        {
            if (prefab == null) return Zone.Default;
            if (!ready) Init();
            if (IsMilitary(prefab)) return Zone.Military;

            FastTags<TagGroup.Poi> tags = prefab.Tags;
            if (tags.Test_AnySet(tDowntown)) return Zone.Downtown;
            if (tags.Test_AnySet(tCommercial)) return Zone.Commercial;
            if (tags.Test_AnySet(tResidential)) return Zone.Residential;
            if (tags.Test_AnySet(tRural)) return Zone.Rural;
            if (tags.Test_AnySet(tWilderness)) return Zone.Wilderness;
            return Zone.Default;
        }

        /// <summary>Zone of a spawn area from the combined tags of its POIs (plus the virtual military tag).</summary>
        public static Zone ClassifyTags(FastTags<TagGroup.Poi> tags)
        {
            if (!ready) Init();
            if (tags.Test_AnySet(MilitaryTag)) return Zone.Military;
            if (tags.Test_AnySet(tDowntown)) return Zone.Downtown;
            if (tags.Test_AnySet(tCommercial)) return Zone.Commercial;
            if (tags.Test_AnySet(tResidential)) return Zone.Residential;
            if (tags.Test_AnySet(tRural)) return Zone.Rural;
            return Zone.Wilderness;
        }

        /// <summary>
        /// Town streets: downtown, commercial, residential and military areas, and country towns (a rural
        /// area with a "countrytown" or "countryresidential" POI: the main street and the houses around it).
        /// Streets fills these; farms and the wilderness keep their stragglers.
        /// </summary>
        public static bool IsTown(Zone z, FastTags<TagGroup.Poi> tags)
        {
            if (z == Zone.Downtown || z == Zone.Commercial || z == Zone.Residential || z == Zone.Military) return true;
            if (!ready) Init();
            return z == Zone.Rural && tags.Test_AnySet(tCountryTown);
        }

        public static float SleeperMultiplier(Zone zone)
        {
            switch (zone)
            {
                case Zone.Military: return Settings.MulMilitary;
                case Zone.Downtown: return Settings.MulDowntown;
                case Zone.Commercial: return Settings.MulCommercial;
                case Zone.Residential: return Settings.MulResidential;
                case Zone.Rural: return Settings.MulRural;
                case Zone.Wilderness: return Settings.MulWilderness;
                default: return 1f;
            }
        }

        public static void ClearCache() => militaryCache.Clear();

        private static FastTags<TagGroup.Global> zombieTag = FastTags<TagGroup.Global>.Parse("zombie");

        public static bool IsZombie(EntityAlive e) => e != null && e.HasAnyTags(zombieTag);
    }
}
