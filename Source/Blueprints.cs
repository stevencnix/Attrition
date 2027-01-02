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
            // A cure for infection is always within reach.
            if (Settings.HerbalAntibioticsKnown && p.GetCVar("drugHerbalAntibiotics") <= 0f) p.Buffs.SetCustomVar("drugHerbalAntibiotics", 1f);
            foreach (string skill in bySkill.Keys) BlueprintCopies.UpdateCopyRecipe(p, skill);
        }

        /// <summary>One-life mode: forget every blueprint; the starter set is granted again.</summary>
        public static void ForgetAll(EntityPlayerLocal p)
        {
            foreach (var list in bySkill.Values)
                foreach (Blueprint b in list)
                    foreach (string r in b.Recipes) if (p.GetCVar(r) > 0f) p.Buffs.SetCustomVar(r, 0f);
            foreach (string skill in bySkill.Keys) p.Buffs.SetCustomVar(BlueprintCopies.Prefix + skill, 0f);
            starterGrantedFor = null;
        }

        public static bool Knows(EntityPlayer p, Blueprint b) => b.Recipes.All(r => p.GetCVar(r) > 0f);

        public static Blueprint Get(string skill, int index) =>
            bySkill.TryGetValue(skill, out var list) && index >= 0 && index < list.Count ? list[index] : null;

        /// <summary>Index of the player's most advanced known non-starter blueprint, or -1.</summary>
        public static int BestCopyable(EntityPlayer p, string skill)
        {
            if (!bySkill.TryGetValue(skill, out var list)) return -1;
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i].Level > 1 && Knows(p, list[i])) return i;
            return -1;
        }

        public static void LearnSpecific(EntityPlayerLocal p, string skill, Blueprint b)
        {
            Learn(p, b);
            BlueprintCopies.UpdateCopyRecipe(p, skill);
        }

        /// <summary>Is the skill-window entry's item covered by a known blueprint?</summary>
        public static bool EntryKnown(EntityPlayer p, ProgressionClass.DisplayData dd)
        {
            var names = new HashSet<string>();
            AddNames(names, dd.ItemName);
            if (dd.UnlockDataList != null)
                foreach (var ud in dd.UnlockDataList)
                {
                    AddNames(names, ud.ItemName);
                    if (ud.RecipeList != null) foreach (string r in ud.RecipeList) AddNames(names, r);
                }
            foreach (string n in names)
                if (p.GetCVar(n) > 0f) return true;
            return false;
        }

        public static int KnownCount(EntityPlayer p)
        {
            int n = 0;
            foreach (var list in bySkill.Values) foreach (Blueprint b in list) if (Knows(p, b)) n++;
            return n;
        }

        // ---- sharing with the team (BlueprintShare) ----

        /// <summary>Every blueprint beyond the starter ones this player knows, as skill#number: the same on every game with the same files.</summary>
        public static List<string> KnownKeys(EntityPlayer p)
        {
            var keys = new List<string>();
            foreach (var kv in bySkill)
                for (int i = 0; i < kv.Value.Count; i++)
                    if (kv.Value[i].Level > 1 && Knows(p, kv.Value[i])) keys.Add(kv.Key + "#" + i);
            return keys;
        }

        /// <summary>Learn these. Returns the ones that were new.</summary>
        public static List<Blueprint> LearnKeys(EntityPlayerLocal p, IEnumerable<string> keys)
        {
            var learned = new List<Blueprint>();
            foreach (string key in keys)
            {
                int cut = key.LastIndexOf('#');
                if (cut <= 0 || !int.TryParse(key.Substring(cut + 1), out int i)) continue;
                string skill = key.Substring(0, cut);
                Blueprint b = Get(skill, i);
                if (b == null || Knows(p, b)) continue;
                LearnSpecific(p, skill, b);
                learned.Add(b);
            }
            if (learned.Count > 0) p.bPlayerStatsChanged = true;
            return learned;
        }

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
                BlueprintCopies.UpdateCopyRecipe(p, skill);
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
    /// Magazine reads (and the bonus read from the Nerd outfit or Photographic Memory) arrive as
    /// AddProgressionLevel level=1 on a crafting skill. Teach a blueprint instead of a level. Other uses
    /// (level 100 debug items, perks, books) run as vanilla.
    /// The bonus read fires in the same frame as the read, for the same skill: it teaches a second
    /// blueprint and says so alongside the first, and says nothing when there's nothing left to learn.
    /// </summary>
    [HarmonyPatch(typeof(MinEventActionAddProgressionLevel), nameof(MinEventActionAddProgressionLevel.Execute))]
    public static class Hook_MagazineBlueprint
    {
        private static int lastFrame = -1;
        private static string lastSkill, lastLearned;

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
                bool bonus = UnityEngine.Time.frameCount == lastFrame && lastSkill == pc.Name;
                Blueprints.Blueprint b = Blueprints.LearnNext(p, pc.Name);
                string skill = SkillEngine.DisplayName(pc);
                if (bonus)
                {
                    if (b != null)
                        GameManager.ShowTooltip(p, lastLearned != null
                            ? Loc.Format("attritionBlueprintsLearnedBonus", "Blueprints learned ({0}): {1}, and a bonus one: {2}", skill, lastLearned, Blueprints.Describe(b))
                            : Loc.Format("attritionBlueprintBonus", "Bonus blueprint ({0}): {1}", skill, Blueprints.Describe(b)));
                }
                else
                {
                    GameManager.ShowTooltip(p, b != null
                        ? Loc.Format("attritionBlueprintLearned", "Blueprint learned ({0}): {1}", skill, Blueprints.Describe(b))
                        : Loc.Format("attritionAllBlueprintsKnown", "You already know every {0} blueprint.", skill));
                    lastFrame = UnityEngine.Time.frameCount;
                    lastSkill = pc.Name;
                    lastLearned = b != null ? Blueprints.Describe(b) : null;
                }
                p.bPlayerStatsChanged = true;
            }
            return false;
        }
    }
}

namespace Attrition
{
    /// <summary>
    /// Blueprint copies and read rules.
    /// * attritionCopy_[skill]: crafted from paper and glue. When made, it records the crafter's most
    ///   advanced blueprint of that skill (item metadata). Reading it teaches exactly that blueprint.
    /// * The copy recipe unlocks (recipe cvar) once you know a blueprint beyond the starter tier.
    /// * Reading is blocked, and the item kept, when it would teach you nothing: a magazine whose
    ///   blueprints you all know, or a copy you already know. So spares can be sold or traded.
    /// </summary>
    public static class BlueprintCopies
    {
        public const string Prefix = "attritionCopy_";
        private const string MetaSkill = "atSkill";
        private const string MetaIndex = "atBlueprint";

        public static string SkillOf(ItemClass ic) =>
            ic != null && ic.Name.StartsWith(Prefix, System.StringComparison.Ordinal) ? ic.Name.Substring(Prefix.Length) : null;

        /// <summary>Called whenever a player learns blueprints: unlock the copy recipe if there is something to copy.</summary>
        public static void UpdateCopyRecipe(EntityPlayerLocal p, string skill)
        {
            if (Blueprints.BestCopyable(p, skill) >= 0 && p.GetCVar(Prefix + skill) <= 0f)
                p.Buffs.SetCustomVar(Prefix + skill, 1f);
        }

        /// <summary>Stamp a freshly crafted copy with the crafter's best blueprint.</summary>
        public static void Stamp(EntityPlayerLocal crafter, ItemValue iv)
        {
            string skill = SkillOf(iv?.ItemClass);
            if (skill == null || crafter == null) return;
            int idx = Blueprints.BestCopyable(crafter, skill);
            if (idx < 0) return;
            iv.SetMetadata(MetaSkill, skill);
            iv.SetMetadata(MetaIndex, idx);
        }

        public static Blueprints.Blueprint Read(ItemValue iv, out string skill)
        {
            skill = null;
            if (iv == null || !iv.TryGetMetadata(MetaSkill, out string s) || !iv.TryGetMetadata(MetaIndex, out int idx)) return null;
            skill = s;
            return Blueprints.Get(s, idx);
        }

        /// <summary>Why reading this item would be pointless, or null if it should be read.</summary>
        public static string BlockReason(EntityPlayerLocal p, ItemValue iv)
        {
            if (!Blueprints.Active || p == null || iv == null || iv.IsEmpty()) return null;
            ItemClass ic = iv.ItemClass;

            if (SkillOf(ic) != null)
            {
                Blueprints.Blueprint b = Read(iv, out _);
                if (b == null) return Loc.Get("attritionCopyBlank", "This copy is blank.");
                if (Blueprints.Knows(p, b)) return Loc.Format("attritionCopyKnown", "You already know this blueprint: {0}", Blueprints.Describe(b));
                return null;
            }

            if (!string.IsNullOrEmpty(ic?.Unlocks) && Progression.ProgressionClasses != null &&
                Progression.ProgressionClasses.TryGetValue(ic.Unlocks, out ProgressionClass pc) && pc.IsCrafting &&
                Blueprints.KnowsAll(p, pc.Name))
            {
                return Loc.Format("attritionMagazineKnown", "You already know every {0} blueprint. Sell or trade this one.", SkillEngine.DisplayName(pc));
            }
            return null;
        }

        /// <summary>Teach the copy's blueprint (reading succeeded).</summary>
        public static void Teach(EntityPlayerLocal p, ItemValue iv)
        {
            Blueprints.Blueprint b = Read(iv, out string skill);
            if (b == null || Blueprints.Knows(p, b)) return;
            Blueprints.LearnSpecific(p, skill, b);
            GameManager.ShowTooltip(p, Loc.Format("attritionBlueprintLearned", "Blueprint learned ({0}): {1}",
                SkillEngine.DisplayName(Progression.ProgressionClasses[skill]), Blueprints.Describe(b)));
        }
    }

    // ---- read blocking and copy teaching (all on ItemActionEat, which magazines and copies use) ----

    [HarmonyPatch(typeof(ItemActionEat), nameof(ItemActionEat.ExecuteAction))]
    public static class Hook_ReadHeld
    {
        public static bool Prefix(ItemActionData _actionData, bool _bReleased)
        {
            if (!(_actionData?.invData?.holdingEntity is EntityPlayerLocal p)) return true;
            string why = BlueprintCopies.BlockReason(p, _actionData.invData.itemValue);
            if (why == null) return true;
            if (_bReleased) GameManager.ShowTooltip(p, why);
            return false;
        }
    }

    [HarmonyPatch(typeof(ItemActionEat), nameof(ItemActionEat.consume))]
    public static class Hook_ReadHeldDone
    {
        public static void Prefix(ItemActionData _actionData)
        {
            if (_actionData is ItemActionEat.MyInventoryData d && d.bEatingStarted &&
                _actionData.invData.holdingEntity is EntityPlayerLocal p)
                BlueprintCopies.Teach(p, _actionData.invData.itemStack.itemValue);
        }
    }

    [HarmonyPatch(typeof(ItemActionEat), nameof(ItemActionEat.ExecuteInstantAction))]
    public static class Hook_ReadInstant
    {
        public static bool Prefix(EntityAlive ent, ItemStack stack, ref bool __result)
        {
            if (!(ent is EntityPlayerLocal p) || stack == null) return true;
            string why = BlueprintCopies.BlockReason(p, stack.itemValue);
            if (why != null)
            {
                GameManager.ShowTooltip(p, why);
                __result = false;
                return false;
            }
            BlueprintCopies.Teach(p, stack.itemValue);
            return true;
        }
    }

    /// <summary>Stamp copies as they are crafted (the same ItemValue goes into the output stack).</summary>
    [HarmonyPatch(typeof(XUiC_RecipeStack), nameof(XUiC_RecipeStack.giveExp))]
    public static class Hook_StampCopy
    {
        public static void Prefix(XUiC_RecipeStack __instance, ItemValue _iv) =>
            BlueprintCopies.Stamp(__instance.xui?.playerUI?.entityPlayer, _iv);
    }

    /// <summary>Skill window: lock state follows known blueprints; quality still follows the skill level.</summary>
    [HarmonyPatch(typeof(XUiC_SkillCraftingInfoEntry), nameof(XUiC_SkillCraftingInfoEntry.GetBindingValueInternal))]
    public static class Hook_SkillWindow
    {
        public static void Postfix(XUiC_SkillCraftingInfoEntry __instance, ref string _value, string _bindingName)
        {
            if (!Blueprints.Active || __instance.data == null) return;
            EntityPlayerLocal p = __instance.xui?.playerUI?.entityPlayer;
            if (p == null) return;
            switch (_bindingName)
            {
                case "showlock": case "iconatlas": case "color_bg": case "color_fg": case "showquality": case "currentqualitytext": break;
                default: return; // not ours: skip the blueprint lookup
            }
            bool known = Blueprints.EntryKnown(p, __instance.data);
            switch (_bindingName)
            {
                case "showlock": _value = (!known).ToString(); break;
                case "iconatlas": _value = known ? "ItemIconAtlas" : "ItemIconAtlasGreyscale"; break;
                case "color_bg": _value = known ? __instance.color_bg_available : __instance.color_bg_locked; break;
                case "color_fg": _value = known ? __instance.color_lbl_available : __instance.color_lbl_locked; break;
                case "showquality": _value = (known && __instance.data.HasQuality).ToString(); break;
                case "currentqualitytext":
                    if (known)
                    {
                        int q = __instance.data.GetQualityLevel(p.Progression.GetProgressionValue(__instance.data.Owner.Name).Level);
                        _value = System.Math.Max(1, q).ToString();
                    }
                    break;
            }
        }
    }
}
