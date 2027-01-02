using System;
using System.Collections.Generic;
using System.Linq;

namespace Attrition
{
    /// <summary>What the current vanilla XP award is about. Set by the hooks around the award.</summary>
    public static class SkillContext
    {
        public static EntityAlive Victim;
        /// <summary>Its class, for a client whose game has already let go of the body. 0: none.</summary>
        public static int VictimClass;

        public static bool Killed => Victim != null || VictimClass != 0;

        public static bool VictimHas(FastTags<TagGroup.Global> tags) =>
            Victim != null ? Victim.HasAnyTags(tags) : EntityClass.list.TryGetValue(VictimClass, out EntityClass ec) && ec.Tags.Test_AnySet(tags);

        public static void Clear() { Victim = null; VictimClass = 0; }
    }

    /// <summary>
    /// Learn by doing. XP goes into banks stored as player cvars ("_lh_..." cvars are saved with the
    /// player and not network-synced; progression is owned by the local client, as in vanilla).
    /// A full bank raises the perk, attribute or crafting skill by one.
    /// </summary>
    public static class SkillEngine
    {
        private const string Bank = "_lh_";
        private const string BookBank = "_lh_book_";

        private class ItemRoute
        {
            public List<string> Perks = new List<string>();
            public string Crafting;
        }

        private static readonly Dictionary<ItemClass, ItemRoute> routes = new Dictionary<ItemClass, ItemRoute>();
        private static Dictionary<string, List<BookSeries>> seriesByPerk;
        private static Dictionary<string, List<string>> booksByGroup;
        private static Dictionary<string, string> bookItemName;

        public static void OnGameStart()
        {
            routes.Clear();
            seriesByPerk = new Dictionary<string, List<BookSeries>>();
            foreach (BookSeries s in SkillConfig.Books)
                foreach (string perk in s.Perks)
                {
                    if (!seriesByPerk.TryGetValue(perk, out var l)) seriesByPerk[perk] = l = new List<BookSeries>();
                    l.Add(s);
                }

            booksByGroup = new Dictionary<string, List<string>>();
            if (Progression.ProgressionClasses != null)
            {
                foreach (ProgressionClass pc in Progression.ProgressionClasses.Values)
                {
                    if (!pc.IsBook || pc.ParentName == null) continue;
                    if (!booksByGroup.TryGetValue(pc.ParentName, out var l)) booksByGroup[pc.ParentName] = l = new List<string>();
                    l.Add(pc.Name);
                }
            }

            bookItemName = new Dictionary<string, string>();
            foreach (ItemClass ic in ItemClass.list)
            {
                if (ic?.Properties == null) continue;
                if (ic.Properties.Values.TryGetValue("Unlocks", out string unlocks) && !string.IsNullOrEmpty(unlocks)
                    && !bookItemName.ContainsKey(unlocks))
                {
                    bookItemName[unlocks] = ic.GetLocalizedItemName();
                }
            }

            SkillConfig.Validate();
        }

        // ------------------------------------------------------------------ vanilla XP routing

        public static void OnVanillaXP(EntityPlayerLocal p, int exp, Progression.XPTypes type, ItemValue usedItem)
        {
            // Crafting is handled by OnCraft with its own, much larger, XP amount.
            if (exp <= 0 || type == Progression.XPTypes.Debug || type == Progression.XPTypes.Party ||
                type == Progression.XPTypes.Crafting) return;

            Stats.Source = type.ToString();
            ItemClass item = null;
            switch (type)
            {
                case Progression.XPTypes.Kill:
                    item = Valid(usedItem) ?? (SkillContext.Killed ? Valid(p.inventory.holdingItemItemValue) : null);
                    break;
                case Progression.XPTypes.Harvesting:
                case Progression.XPTypes.Upgrading:
                case Progression.XPTypes.Repairing:
                    item = Valid(p.inventory.holdingItemItemValue);
                    break;
            }

            float scale = SkillConfig.Scale * Social.Factor(p) * Legacy.XPFactor(p)
                * Learning.Factor(p, type, Valid(p.inventory?.holdingItemItemValue));

            // Automatic routing by the item's own tags.
            float auto = exp * SkillConfig.XPTypeScale(type) * scale;
            ItemRoute route = item != null ? RouteFor(item) : null;
            if (auto > 0f && route != null)
            {
                foreach (string perk in route.Perks) AddXP(p, perk, auto);
                // Fighting with (or working with) the item also trains its crafting skill.
                if (route.Crafting != null) AddXP(p, route.Crafting, auto * SkillConfig.FightScale);
            }

            // Rules.
            string crafting = route?.Crafting;
            bool crouched = p.IsCrouching;
            foreach (SkillRule r in SkillConfig.Rules)
            {
                if (r.XPTypes != null && !r.XPTypes.Contains(type)) continue;
                if (r.Context == "crouched" && !crouched) continue;
                if (r.Crafting != null && (crafting == null || !r.Crafting.Contains(crafting))) continue;
                if (!r.Tags.IsEmpty)
                {
                    if (item == null) continue;
                    bool ok = r.AllTags ? item.ItemTags.Test_AllSet(r.Tags) : item.ItemTags.Test_AnySet(r.Tags);
                    if (!ok) continue;
                }
                if (!r.Victim.IsEmpty && !SkillContext.VictimHas(r.Victim)) continue;

                foreach (Grant g in r.Give) AddXP(p, g.Name, exp * g.Scale * scale);
            }
        }

        // ------------------------------------------------------------------ crafting

        /// <summary>
        /// A craft finished. XP = recipe craft XP x craftScale, reduced the more often this recipe has
        /// been made (1 / (1 + diminish x times made), never below minFactor).
        /// Trains the item's crafting skill, plus Crafting rules (Master Chef, Physician ...).
        /// </summary>
        public static void OnCraft(EntityPlayerLocal p, ItemClass item, int craftExp, int count, int timesMadeBefore)
        {
            if (!SkillConfig.Enabled || p == null || item == null || craftExp <= 0 || count <= 0) return;

            float mult = 0f;
            int n = Math.Min(count, 1000);
            for (int i = 0; i < n; i++)
                mult += Math.Max(SkillConfig.CraftMinFactor, 1f / (1f + SkillConfig.CraftDiminish * (timesMadeBefore + i)));
            Stats.Source = "Crafting";
            float xp = craftExp * SkillConfig.CraftScale * mult * SkillConfig.Scale * Social.Factor(p) * Legacy.XPFactor(p)
                * Learning.Factor(p, Progression.XPTypes.Crafting, null);
            if (xp <= 0f) return;

            ItemRoute route = RouteFor(item);
            if (route.Crafting != null) AddXP(p, route.Crafting, xp);
            if (SkillConfig.AttributeMap.TryGetValue("craft", out var craftAtts))
                foreach (Grant g in craftAtts) AddXP(p, g.Name, xp * g.Scale * SkillConfig.AttributeShare);

            foreach (SkillRule r in SkillConfig.Rules)
            {
                if (r.XPTypes == null || !r.XPTypes.Contains(Progression.XPTypes.Crafting)) continue;
                if (r.Context != null) continue;
                if (r.Crafting != null && (route.Crafting == null || !r.Crafting.Contains(route.Crafting))) continue;
                if (!r.Tags.IsEmpty && !(r.AllTags ? item.ItemTags.Test_AllSet(r.Tags) : item.ItemTags.Test_AnySet(r.Tags))) continue;
                foreach (Grant g in r.Give) AddXP(p, g.Name, xp * g.Scale);
            }
        }

        // ------------------------------------------------------------------ activities

        /// <summary>An activity happened "amount" times (meters, seconds, points of damage, uses).</summary>
        public static void Activity(EntityPlayerLocal p, string name, float amount, ItemValue item = null)
        {
            if (p == null || amount <= 0f || !SkillConfig.Enabled) return;
            Stats.Source = name;
            float learning = Learning.Factor(p, null, Valid(p.inventory?.holdingItemItemValue));
            foreach (SkillActivity a in SkillConfig.Activities)
            {
                if (a.Name != name) continue;

                float times = 1f;
                if (!a.Tags.IsEmpty)
                {
                    if (name == "damageTaken")
                    {
                        times = CountEquipped(p, a.Tags);   // once per armor piece with the tag
                        if (times <= 0f) continue;
                    }
                    else
                    {
                        ItemClass ic = Valid(item);
                        if (ic == null || !ic.ItemTags.Test_AnySet(a.Tags)) continue;
                    }
                }
                else if (name == "consume" && Valid(item) == null)
                {
                    continue;
                }

                foreach (Grant g in a.Give) AddXP(p, g.Name, amount * times * g.Scale * SkillConfig.Scale * Social.Factor(p) * Legacy.XPFactor(p) * learning);
            }
        }

        public static float PackMuleFill()
        {
            foreach (SkillActivity a in SkillConfig.Activities)
                if (a.Name == "loadedSecond") return a.PackMuleFill;
            return 2f; // never
        }

        // ------------------------------------------------------------------ core

        public static void AddXP(EntityPlayerLocal p, string name, float xp, bool propagate = true)
        {
            if (xp <= 0f || p?.Progression == null || Progression.ProgressionClasses == null) return;
            if (seriesByPerk == null) OnGameStart();
            if (!Progression.ProgressionClasses.TryGetValue(name, out ProgressionClass pc)) return;
            ProgressionValue pv = p.Progression.GetProgressionValue(name);
            if (pv == null) return;
            if (pc.Type != ProgressionType.Attribute) Stats.AddXP(name, xp);
            if (addDepth == 0 && pv.Level < pc.MaxLevel) XPFeed.Gain(pc, pv, xp); // only what the action trains, not the shares it passes on
            addDepth++;
            try { AddXPInner(p, name, xp, propagate, pc, pv); }
            finally { addDepth--; }
        }

        private static int addDepth;

        private static void AddXPInner(EntityPlayerLocal p, string name, float xp, bool propagate, ProgressionClass pc, ProgressionValue pv)
        {
            switch (pc.Type)
            {
                case ProgressionType.Perk:
                    LevelUp(p, pc, pv, xp, lvl => SkillConfig.Cost(pc, lvl), gated: true);
                    if (propagate)
                    {
                        if (SkillConfig.AttributeMap.TryGetValue(name, out var atts))
                        {
                            foreach (Grant g in atts) AddXP(p, g.Name, xp * g.Scale * SkillConfig.AttributeShare);
                        }
                        else
                        {
                            ProgressionClass att = AttributeOf(pc);
                            if (att != null) AddXP(p, att.Name, xp * SkillConfig.AttributeShare);
                        }
                    }
                    BookProgress(p, name, xp);
                    break;

                case ProgressionType.Attribute:
                    LevelUp(p, pc, pv, xp, lvl => SkillConfig.Cost(pc, lvl), gated: false);
                    if (SkillConfig.Masteries.TryGetValue(name, out var masteries))
                        foreach (Grant g in masteries) AddXP(p, g.Name, xp * g.Scale, propagate: false);
                    break;

                case ProgressionType.Crafting:
                    LevelUp(p, pc, pv, xp, lvl => SkillConfig.Cost(pc, lvl), gated: false);
                    break;
            }
        }

        /// <summary>costOf(n) = XP needed to go from level n-1 to level n.</summary>
        private static void LevelUp(EntityPlayerLocal p, ProgressionClass pc, ProgressionValue pv, float xp, Func<int, int> costOf, bool gated)
        {
            string cvar = Bank + pc.Name;
            if (pv.Level >= pc.MaxLevel)
            {
                p.Buffs.SetCustomVar(cvar, 0f, _netSync: false);
                return;
            }

            float bank = p.Buffs.GetCustomVar(cvar) + xp;
            int oldLevel = pv.Level;

            while (pv.Level < pc.MaxLevel)
            {
                int next = pv.Level + 1;
                int cost = Math.Max(1, costOf(next));
                if (bank < cost) break;
                if (gated && pv.CalculatedMaxLevel(p) < next)
                {
                    bank = cost;   // banked and waiting for the attribute requirement
                    break;
                }
                pv.Level = next;
                bank -= cost;
            }
            if (pv.Level >= pc.MaxLevel) bank = 0f;
            p.Buffs.SetCustomVar(cvar, bank, _netSync: false);

            if (pv.Level != oldLevel) OnLevelChanged(p, pc, pv, oldLevel);
        }

        private static void OnLevelChanged(EntityPlayerLocal p, ProgressionClass pc, ProgressionValue pv, int oldLevel)
        {
            p.Progression.bProgressionStatsChanged = true;
            p.bPlayerStatsChanged = true;

            if (pc.IsCrafting && XUiM_Recipes.CraftingProgression)
            {
                // Same feedback as reading a magazine.
                p.PlayerUI.xui.CollectedItemList.AddCraftingSkillNotification(pv);
                pc.HandleCheckCrafting(p, oldLevel, pv.Level);
                return;
            }

            if (SkillConfig.Notify)
            {
                GameManager.ShowTooltip(p, Loc.Format("attritionImproved", "{0} improved to {1} by practice", DisplayName(pc), pv.Level), _showImmediately: false);
            }
            if (Settings.Debug) Log.Out($"[Attrition] {pc.Name} {oldLevel} -> {pv.Level}");
        }

        // ------------------------------------------------------------------ books

        private static void BookProgress(EntityPlayerLocal p, string perk, float xp)
        {
            if (seriesByPerk == null || !seriesByPerk.TryGetValue(perk, out var series)) return;
            foreach (BookSeries s in series)
            {
                string cvar = BookBank + s.Group;
                float bank = p.Buffs.GetCustomVar(cvar) + xp;
                while (bank >= SkillConfig.BookEvery)
                {
                    if (!GrantNextBook(p, s.Group)) { bank = 0f; break; }
                    bank -= SkillConfig.BookEvery;
                }
                p.Buffs.SetCustomVar(cvar, bank, _netSync: false);
            }
        }

        private static bool GrantNextBook(EntityPlayerLocal p, string group)
        {
            if (booksByGroup == null || !booksByGroup.TryGetValue(group, out var books)) return false;

            string complete = null;
            string granted = null;
            bool allRead = true;
            foreach (string b in books)
            {
                if (b.EndsWith("Complete", StringComparison.Ordinal)) { complete = b; continue; }
                ProgressionValue pv = p.Progression.GetProgressionValue(b);
                if (pv == null || pv.Level >= 1) continue;
                if (granted == null)
                {
                    pv.Level = 1;
                    granted = b;
                }
                else
                {
                    allRead = false;
                }
            }
            if (granted == null) return false;

            if (allRead && complete != null)
            {
                ProgressionValue cpv = p.Progression.GetProgressionValue(complete);
                if (cpv != null) cpv.Level = 1;
            }

            p.Progression.bProgressionStatsChanged = true;
            p.bPlayerStatsChanged = true;
            if (SkillConfig.Notify)
            {
                string name = bookItemName != null && bookItemName.TryGetValue(granted, out string n) ? n : granted;
                string extra = allRead && complete != null ? " " + Loc.Get("attritionSeriesComplete", "Series complete!") : "";
                GameManager.ShowTooltip(p, Loc.Format("attritionBookLearned", "Learned by experience: {0}.", name) + extra, _showImmediately: false);
            }
            if (Settings.Debug) Log.Out($"[Attrition] Book granted {granted} ({group})");
            return true;
        }

        // ------------------------------------------------------------------ helpers

        private static ItemClass Valid(ItemValue iv) => iv == null || iv.IsEmpty() ? null : iv.ItemClass;

        private static ItemRoute RouteFor(ItemClass ic)
        {
            if (routes.TryGetValue(ic, out ItemRoute r)) return r;
            r = new ItemRoute();
            var all = Progression.ProgressionClasses;
            foreach (string tag in ic.ItemTags.GetTagNames())
            {
                if (tag.StartsWith("perk", StringComparison.Ordinal) && all.TryGetValue(tag, out ProgressionClass pc) && pc.IsPerk)
                    r.Perks.Add(tag);
            }
            string unlocked = null;
            if (ic.Properties != null) ic.Properties.Values.TryGetValue(ItemClass.PropUnlockedBy, out unlocked);
            if (string.IsNullOrEmpty(unlocked) && ic.IsBlock())
            {
                // Blocks (traps, workstations, electrical) keep UnlockedBy and tags on the block.
                Block block = ic.GetBlock();
                block?.Properties?.Values.TryGetValue(ItemClass.PropUnlockedBy, out unlocked);
                if (block != null)
                    foreach (string tag in block.Tags.GetTagNames())
                        if (tag.StartsWith("perk", StringComparison.Ordinal) && !r.Perks.Contains(tag) &&
                            all.TryGetValue(tag, out ProgressionClass bpc) && bpc.IsPerk)
                            r.Perks.Add(tag);
            }
            if (!string.IsNullOrEmpty(unlocked))
            {
                foreach (string u in unlocked.Split(','))
                {
                    string name = u.Trim();
                    if (all.TryGetValue(name, out ProgressionClass pc) && pc.IsCrafting) { r.Crafting = name; break; }
                }
            }
            routes[ic] = r;
            return r;
        }

        private static ProgressionClass AttributeOf(ProgressionClass pc)
        {
            ProgressionClass cur = pc;
            for (int i = 0; i < 4 && cur != null; i++)
            {
                ProgressionClass parent = cur.Parent;
                if (parent == null || parent == cur) return null;
                if (parent.IsAttribute) return parent;
                cur = parent;
            }
            return null;
        }

        private static int CountEquipped(EntityPlayerLocal p, FastTags<TagGroup.Global> tags)
        {
            if (p.equipment == null) return 0;
            int n = 0;
            for (int i = 0; i < p.equipment.GetSlotCount(); i++)
            {
                ItemValue iv = p.equipment.GetSlotItem(i);
                ItemClass ic = Valid(iv);
                if (ic != null && ic.ItemTags.Test_AnySet(tags)) n++;
            }
            return n;
        }

        public static string DisplayName(ProgressionClass pc)
        {
            if (!string.IsNullOrEmpty(pc.NameKey))
            {
                string s = Localization.Get(pc.NameKey);
                if (!string.IsNullOrEmpty(s)) return s;
            }
            return pc.Name;
        }

        /// <summary>Practice progress toward the next level: banked XP and the cost of that level. False at max level.</summary>
        public static bool Progress(EntityPlayer p, ProgressionValue pv, out float bank, out int cost)
        {
            bank = 0f; cost = 0;
            ProgressionClass pc = pv?.ProgressionClass;
            if (pc == null || p == null || pv.Level >= pc.MaxLevel) return false;
            int next = pv.Level + 1;
            if (pc.IsPerk || pc.IsAttribute || pc.IsCrafting) cost = SkillConfig.Cost(pc, next);
            else return false;
            bank = p.Buffs.GetCustomVar(Bank + pc.Name);
            return true;
        }

        /// <summary>Lines for the atskills console command.</summary>
        public static IEnumerable<string> Report(EntityPlayerLocal p, bool all)
        {
            if (Progression.ProgressionClasses == null) yield break;
            foreach (ProgressionClass pc in Progression.ProgressionClasses.Values
                         .Where(c => c.IsAttribute || c.IsPerk || c.IsCrafting)
                         .OrderBy(c => c.Type).ThenBy(c => c.Name))
            {
                ProgressionValue pv = p.Progression.GetProgressionValue(pc.Name);
                if (pv == null || pc.MaxLevel <= 0) continue;
                float bank = p.Buffs.GetCustomVar(Bank + pc.Name);
                if (!all && bank <= 0f && pv.Level <= Math.Max(0, pc.MinLevel)) continue;
                int next = pv.Level + 1;
                string cost = pv.Level >= pc.MaxLevel ? "max"
                    : SkillConfig.Cost(pc, next).ToString();
                string gate = pc.IsPerk && pv.Level < pc.MaxLevel && pv.CalculatedMaxLevel(p) < next ? "  (needs attribute)" : "";
                yield return $"{pc.Type,-9} {pc.Name,-28} lvl {pv.Level}/{pc.MaxLevel}  xp {bank:0}/{cost}{gate}";
            }
            foreach (BookSeries s in SkillConfig.Books)
            {
                float bank = p.Buffs.GetCustomVar(BookBank + s.Group);
                if (all || bank > 0f) yield return $"Books     {s.Group,-28} next volume {bank:0}/{SkillConfig.BookEvery:0}";
            }
        }
    }
}
