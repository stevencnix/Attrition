using System;

namespace Attrition
{
    /// <summary>
    /// Learning gear. Vanilla's "XP gain" (Nerd helmet, Scavenger helmet, Treasure Hunter mod, Grandpa's
    /// Learnin' Elixir) only raises player level, which gives nothing here: no skill points, no health or
    /// stamina. skills.xml &lt;Learning&gt; turns them into practice XP instead, and Config/*.xml removes
    /// their vanilla PlayerExpGain so the tooltip number means one thing.
    /// </summary>
    public static class Learning
    {
        /// <summary>
        /// Practice multiplier for one gain: 1 + the bonuses of worn gear, installed mods and buffs that
        /// apply to it. type null (activities like sprinting) gets only bonuses with no xp filter.
        /// </summary>
        public static float Factor(EntityPlayerLocal p, Progression.XPTypes? type, ItemClass held)
        {
            if (p == null || SkillConfig.Learning.Count == 0) return 1f;
            float bonus = 0f;
            foreach (LearningSource l in SkillConfig.Learning)
            {
                if (l.XPTypes != null && (type == null || !l.XPTypes.Contains(type.Value))) continue;
                if (!l.Holding.IsEmpty && (held == null || !held.ItemTags.Test_AnySet(l.Holding))) continue;
                if (l.Buff != null)
                {
                    if (p.Buffs != null && p.Buffs.HasBuff(l.Buff)) bonus += l.Bonus[0];
                }
                else
                {
                    bonus += Worn(p, l);
                }
            }
            return 1f + Math.Max(0f, bonus);
        }

        /// <summary>The best bonus of this item worn, or installed as a mod in something worn.</summary>
        private static float Worn(EntityPlayerLocal p, LearningSource l)
        {
            if (p.equipment == null) return 0f;
            float best = 0f;
            for (int i = 0; i < p.equipment.GetSlotCount(); i++)
            {
                ItemValue iv = p.equipment.GetSlotItem(i);
                if (iv == null || iv.IsEmpty()) continue;
                if (iv.ItemClass?.Name == l.Item) best = Math.Max(best, At(l, iv.Quality));
                if (iv.modifications == null) continue;
                foreach (ItemValue mod in iv.modifications)
                {
                    if (mod != null && !mod.IsEmpty() && mod.ItemClass?.Name == l.Item)
                        best = Math.Max(best, At(l, mod.Quality));
                }
            }
            return best;
        }

        private static float At(LearningSource l, int quality) =>
            l.Bonus[Math.Max(0, Math.Min(l.Bonus.Length - 1, quality - 1))];
    }
}
