using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;

namespace Attrition
{
    /// <summary>
    /// Magazines are blueprints. Vanilla unlocks a crafting skill's recipes at fixed skill levels
    /// (RecipeTagUnlocked passives). We take those unlocks out of the skills and turn each one into a
    /// blueprint. Reading a magazine teaches the next blueprint of its skill, in vanilla order.
    /// The skill level (earned by crafting and fighting) still sets crafting quality, as vanilla.
    ///
    /// A recipe counts as unlocked when the player cvar named after it is above 0, the same way
    /// vanilla schematics work. So blueprints persist with the player and need no extra save data.
    /// </summary>
    public static class Blueprints
    {
        public class Blueprint
        {
            public int Level;           // vanilla unlock level, used for order and starter detection
            public string[] Recipes;    // recipe names to unlock
        }

        private static readonly Dictionary<string, List<Blueprint>> bySkill = new Dictionary<string, List<Blueprint>>();
        private static EntityPlayerLocal starterGrantedFor;

        public static bool Active => SkillConfig.Enabled && SkillConfig.BlueprintsEnabled;

        /// <summary>Called on game start, after progression.xml and recipes.xml are loaded.</summary>
        public static void Init()
        {
            starterGrantedFor = null;
            if (!Active || Progression.ProgressionClasses == null) return;

            List<Recipe> recipes = CraftingManager.GetAllRecipes();
            int total = 0;

            foreach (ProgressionClass pc in Progression.ProgressionClasses.Values)
            {
                if (!pc.IsCrafting || pc.Effects?.EffectGroups == null) continue;

                var found = new List<Blueprint>();
                foreach (MinEffectGroup group in pc.Effects.EffectGroups)
                {
                    if (group.PassiveEffects == null) continue;
                    for (int i = group.PassiveEffects.Count - 1; i >= 0; i--)
                    {
                        PassiveEffect pe = group.PassiveEffects[i];
                        if (pe.Type != PassiveEffects.RecipeTagUnlocked) continue;

                        var names = new HashSet<string>();
                        foreach (string tag in pe.Tags.GetTagNames())
                        {
                            FastTags<TagGroup.Global> t = FastTags<TagGroup.Global>.Parse(tag);
                            foreach (Recipe r in recipes)
                            {
                                if (r.GetName() == tag || (r.IsLearnable && r.tags.Test_AnySet(t))) names.Add(r.GetName());
                            }
                        }
                        int level = pe.Levels != null && pe.Levels.Length > 0 ? (int)pe.Levels[0] : 1;
                        if (names.Count > 0) found.Add(new Blueprint { Level = level, Recipes = names.ToArray() });
                        group.PassiveEffects.RemoveAt(i); // the level no longer unlocks it
                    }
                }

                // Effects already stripped (same XML instance, second game start) -> keep the earlier list.
                if (found.Count > 0)
                {
                    bySkill[pc.Name] = SplitByDisplay(pc, found).OrderBy(b => b.Level).ToList();
                }
                if (bySkill.TryGetValue(pc.Name, out var list)) total += list.Count;
            }

            Log.Out($"[Attrition] Blueprints: {total} across {bySkill.Count} crafting skills");
        }

        /// <summary>
        /// Vanilla sometimes unlocks a whole tier band with one level (all T2-T4 armor at 11).
        /// The skill's display entries (what the skill window lists) are finer, so use them as
        /// blueprints where they exist. Anything they don't cover stays grouped as vanilla had it.
        /// </summary>
        private static List<Blueprint> SplitByDisplay(ProgressionClass pc, List<Blueprint> passive)
        {
            var levelOf = new Dictionary<string, int>();
            foreach (Blueprint b in passive)
                foreach (string r in b.Recipes)
                    levelOf[r] = levelOf.TryGetValue(r, out int l) ? Math.Min(l, b.Level) : b.Level;

            var result = new List<Blueprint>();
            var covered = new HashSet<string>();
            if (pc.DisplayDataList != null)
            {
                foreach (ProgressionClass.DisplayData dd in pc.DisplayDataList)
                {
                    var names = new HashSet<string>();
                    AddNames(names, dd.ItemName);
                    if (dd.UnlockDataList != null)
                        foreach (var ud in dd.UnlockDataList)
                        {
                            AddNames(names, ud.ItemName);
                            if (ud.RecipeList != null) foreach (string r in ud.RecipeList) AddNames(names, r);
                        }
                    names.IntersectWith(levelOf.Keys);
                    names.ExceptWith(covered);
                    if (names.Count == 0) continue;
                    covered.UnionWith(names);
                    result.Add(new Blueprint { Level = names.Min(n => levelOf[n]), Recipes = names.ToArray() });
                }
            }
            foreach (Blueprint b in passive)
            {
                string[] rest = b.Recipes.Where(r => !covered.Contains(r)).ToArray();
                if (rest.Length > 0) result.Add(new Blueprint { Level = b.Level, Recipes = rest });
            }
            // Use whichever grouping is finer (armor: display entries; food: vanilla's own unlocks).
            return result.Count > passive.Count ? result : passive;
        }

        private static void AddNames(HashSet<string> set, string csv)
        {
            if (string.IsNullOrEmpty(csv)) return;
            foreach (string s in csv.Split(','))
            {
                string t = s.Trim();
                if (t.Length > 0) set.Add(t);
            }
        }

        /// <summary>Give the tier-1 blueprints (what vanilla unlocks at skill level 1) once per player session.</summary>
        public static void GrantStarter(EntityPlayerLocal p)
        {
            if (!Active || p == null || starterGrantedFor == p || !SkillConfig.StarterBlueprints) return;
            if (bySkill.Count == 0) return; // not initialised yet; try again next frame
            starterGrantedFor = p;

            // Existing saves: once per player, keep every recipe the old level system had already unlocked.
            bool migrate = p.Buffs.GetCustomVar("_lh_bpmigrated") <= 0f;
            foreach (var kv in bySkill)
            {
                int level = migrate ? (p.Progression.GetProgressionValue(kv.Key)?.Level ?? 0) : 0;
                foreach (Blueprint b in kv.Value)
                    if (b.Level <= 1 || (migrate && b.Level <= level)) Learn(p, b);
            }
            if (migrate) p.Buffs.SetCustomVar("_lh_bpmigrated", 1f, _netSync: false);
        }

        public static bool Knows(EntityPlayer p, Blueprint b) => b.Recipes.All(r => p.GetCVar(r) > 0f);

        public static bool KnowsAll(EntityPlayer p, string skill) =>
            bySkill.TryGetValue(skill, out var list) && list.All(b => Knows(p, b));

        /// <summary>Teach the next unknown blueprint of a skill. Returns it, or null if all are known.</summary>
        public static Blueprint LearnNext(EntityPlayerLocal p, string skill)
        {
            if (!bySkill.TryGetValue(skill, out var list)) return null;
            foreach (Blueprint b in list)
            {
                if (Knows(p, b)) continue;
                Learn(p, b);
                return b;
            }
            return null;
        }

        private static void Learn(EntityPlayerLocal p, Blueprint b)
        {
            foreach (string r in b.Recipes)
                if (p.GetCVar(r) <= 0f) p.Buffs.SetCustomVar(r, 1f);
        }

        public static string Describe(Blueprint b)
        {
            return string.Join(", ", b.Recipes.Select(r =>
            {
                ItemClass ic = ItemClass.GetItemClass(r);
                return ic != null ? ic.GetLocalizedItemName() : r;
            }));
        }

        public static IEnumerable<string> Report(EntityPlayerLocal p)
        {
            foreach (var kv in bySkill.OrderBy(k => k.Key))
            {
                int known = kv.Value.Count(b => Knows(p, b));
                Blueprint next = kv.Value.FirstOrDefault(b => !Knows(p, b));
                yield return $"Blueprint {kv.Key,-28} {known}/{kv.Value.Count}" + (next != null ? $"  next: {Describe(next)}" : "  all known");
            }
        }
    }

    /// <summary>The "already known" marker on magazines means "you know all of this skill's blueprints".</summary>
    [HarmonyPatch(typeof(XUiM_ItemStack), nameof(XUiM_ItemStack.CheckKnown))]
    public static class Hook_MagazineKnown
    {
        public static void Postfix(EntityPlayerLocal player, ItemClass itemClass, ref bool __result)
        {
            if (!Blueprints.Active || player == null || string.IsNullOrEmpty(itemClass?.Unlocks)) return;
            if (Progression.ProgressionClasses == null ||
                !Progression.ProgressionClasses.TryGetValue(itemClass.Unlocks, out ProgressionClass pc) || !pc.IsCrafting)
                return;
            __result = Blueprints.KnowsAll(player, pc.Name);
        }
    }

    /// <summary>
    /// Magazine reads (and the nerd outfit's bonus read) arrive as AddProgressionLevel level=1 on a
    /// crafting skill. Teach a blueprint instead of a level. Other uses (level 100 debug items, perks,
    /// books) run as vanilla.
    /// </summary>
    [HarmonyPatch(typeof(MinEventActionAddProgressionLevel), nameof(MinEventActionAddProgressionLevel.Execute))]
    public static class Hook_MagazineBlueprint
    {
        public static bool Prefix(MinEventActionAddProgressionLevel __instance)
        {
            if (!Blueprints.Active || __instance.level != 1 || __instance.targets == null) return true;
            if (Progression.ProgressionClasses == null ||
                !Progression.ProgressionClasses.TryGetValue(__instance.progressionName ?? "", out ProgressionClass pc) ||
                !pc.IsCrafting)
                return true;

            foreach (EntityAlive t in __instance.targets)
            {
                if (!(t is EntityPlayerLocal p)) continue;
                Blueprints.Blueprint b = Blueprints.LearnNext(p, pc.Name);
                string skill = SkillEngine.DisplayName(pc);
                GameManager.ShowTooltip(p, b != null
                    ? $"Blueprint learned ({skill}): {Blueprints.Describe(b)}"
                    : $"You already know every {skill} blueprint.");
                p.bPlayerStatsChanged = true;
            }
            return false;
        }
    }
}
