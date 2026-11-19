using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// A small practice feed at the left edge of the HUD: each skill you train shows one quiet line,
    /// "Machine Gunner +480", with a thin bar and percent toward its next level. Repeated gains to the
    /// same skill add to its line instead of stacking new ones; lines fade a few seconds after the last
    /// gain. A level reached turns the line gold. Only the skill the action trains is shown, not the
    /// attribute share it passes on. Client side (local player only).
    /// </summary>
    public static class XPFeed
    {
        private class Entry
        {
            public string Name, Label;
            public ProgressionValue Value;
            public float Gained, Last;
            public int StartLevel;
        }

        private static readonly List<Entry> entries = new List<Entry>(); // oldest first
        public static bool Changed;

        public static bool Any => entries.Count > 0;

        public static void Gain(ProgressionClass pc, ProgressionValue pv, float xp)
        {
            if (!SkillConfig.Feed || xp <= 0f) return;
            float now = Time.time;
            Entry e = entries.Find(x => x.Name == pc.Name);
            if (e != null && now - e.Last > SkillConfig.FeedSeconds + 1f) { entries.Remove(e); e = null; } // faded: start fresh
            if (e == null)
            {
                e = new Entry { Name = pc.Name, Label = SkillEngine.DisplayName(pc), Value = pv, StartLevel = pv.Level };
                entries.Add(e);
                while (entries.Count > SkillConfig.FeedRows) entries.RemoveAt(0);
            }
            else
            {
                entries.Remove(e); // most recent goes to the bottom
                entries.Add(e);
            }
            e.Gained += xp;
            e.Last = now;
            Changed = true;
        }

        /// <summary>Drop lines that have faded out. True if anything is still showing.</summary>
        public static bool Prune()
        {
            float now = Time.time;
            int before = entries.Count;
            entries.RemoveAll(e => now - e.Last > Life(e));
            if (entries.Count != before) Changed = true;
            return entries.Count > 0;
        }

        private static bool LeveledUp(Entry e) => e.Value != null && e.Value.Level > e.StartLevel;

        private static float Life(Entry e) => (LeveledUp(e) ? 2f * SkillConfig.FeedSeconds : SkillConfig.FeedSeconds) + 1f;

        private static float Alpha(Entry e)
        {
            float left = Life(e) - (Time.time - e.Last);
            return Mathf.Clamp01(left); // last second fades out
        }

        /// <summary>Bindings for row i (0 = top). Rows fill from the bottom, newest last.</summary>
        public static string Binding(int row, string field, EntityPlayer p)
        {
            int idx = entries.Count - SkillConfig.FeedRows + row;
            Entry e = idx >= 0 && idx < entries.Count ? entries[idx] : null;
            if (field == "vis") return (e != null).ToString();
            if (e == null) return field == "fill" ? "0" : "";

            CultureInfo inv = CultureInfo.InvariantCulture;
            int a = Mathf.RoundToInt(Alpha(e) * 255f);
            bool up = LeveledUp(e);
            switch (field)
            {
                case "text":
                    string gain = e.Gained >= 10f ? e.Gained.ToString("0", inv) : e.Gained.ToString("0.#", inv);
                    return $"{e.Label}  +{gain}";
                case "pct":
                    if (up) return Loc.Format("attritionFeedLevel", "Level {0}", e.Value.Level);
                    return SkillEngine.Progress(p, e.Value, out float bank, out int cost) && cost > 0
                        ? $"{Mathf.FloorToInt(100f * Mathf.Clamp01(bank / cost))}%"
                        : Loc.Get("attritionUiMastered", "Mastered");
                case "fill":
                    if (!SkillEngine.Progress(p, e.Value, out float b, out int c) || c <= 0) return "1";
                    return Mathf.Clamp01(b / c).ToString("0.000", inv);
                case "color": return up ? $"255,214,90,{a}" : $"235,235,235,{a}";
                case "barcolor": return up ? $"255,200,60,{a}" : $"120,190,255,{a * 3 / 4}";
                case "bgcolor": return $"0,0,0,{a * 2 / 5}";
                case "trackcolor": return $"255,255,255,{a / 6}";
            }
            return "";
        }

        public static void Clear() { entries.Clear(); Changed = true; }
    }

    /// <summary>HUD controller for the practice feed (Config/XUi_InGame/windows.xml, windowAttritionXP).</summary>
    public class XUiC_XPFeed : XUiController
    {
        private bool showing;

        public override void Update(float _dt)
        {
            base.Update(_dt);
            bool any = XPFeed.Prune();
            // While lines are up, refresh every frame for the fade; once empty, one last refresh clears them.
            if (any || showing || XPFeed.Changed)
            {
                XPFeed.Changed = false;
                showing = any;
                RefreshBindingsSelfAndChildren();
            }
        }

        public override bool GetBindingValueInternal(ref string _value, string _bindingName)
        {
            // xp<row><field>, e.g. xp0text, xp3fill
            if (_bindingName != null && _bindingName.Length > 3 && _bindingName[0] == 'x' && _bindingName[1] == 'p' && char.IsDigit(_bindingName[2]))
            {
                _value = XPFeed.Binding(_bindingName[2] - '0', _bindingName.Substring(3), xui?.playerUI?.entityPlayer);
                return true;
            }
            return base.GetBindingValueInternal(ref _value, _bindingName);
        }
    }
}
