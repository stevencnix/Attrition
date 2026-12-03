using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Attrition
{
    public struct Grant
    {
        public string Name;
        public float Scale;
    }

    public class SkillRule
    {
        public HashSet<Progression.XPTypes> XPTypes;   // null = any
        public FastTags<TagGroup.Global> Tags;          // empty = any
        public bool AllTags;
        public HashSet<string> Crafting;                // null = any
        public FastTags<TagGroup.Global> Victim;        // empty = any
        public string Context;                          // null = any
        public List<Grant> Give;
    }

    public class SkillActivity
    {
        public string Name;
        public FastTags<TagGroup.Global> Tags;
        public List<Grant> Give;
        public float PackMuleFill = 0.8f;
    }

    /// <summary>Gear or a buff that speeds practice (skills.xml &lt;Learning&gt;).</summary>
    public class LearningSource
    {
        public string Item;                              // worn item or installed mod, or
        public string Buff;                              // an active buff
        public float[] Bonus;                            // by quality 1-6; one value = any quality
        public HashSet<Progression.XPTypes> XPTypes;     // null = all practice
        public FastTags<TagGroup.Global> Holding;        // empty = whatever you hold
    }

    public class BookSeries
    {
        public string Group;
        public HashSet<string> Perks;
    }

    /// <summary>Contents of skills.xml.</summary>
    public static class SkillConfig
    {
        public static bool Enabled = true;
        public static bool SkillPointsFromLevels = false;
        public static bool Notify = true;
        public static bool Feed = true;
        public static int FeedRows = 4;
        public static float FeedSeconds = 4f;
        public static float Scale = 1f;
        // Cost curves: XP to reach level n = first x n^power (attributes and crafting: x (n-1)^power),
        // times the skill's pace. A fixed list (legacy value="a,b,c") wins over the curve when given.
        public static int[] PerkCost = new int[0], AttributeCost = new int[0];
        public static float PerkFirst = 3000f, PerkPower = 2.1f, AttFirst = 4000f, AttPower = 1.7f, CraftFirst = 60f, CraftPower = 1.25f;
        public static bool CraftLinear;
        public static readonly Dictionary<string, float> Pace = new Dictionary<string, float>();
        public static float AttributeShare = 1f;
        // perk (or "craft") -> attributes it trains
        public static readonly Dictionary<string, List<Grant>> AttributeMap = new Dictionary<string, List<Grant>>();
        public static float CraftBase = 400f, CraftPerLevel = 40f; // legacy linear crafting cost
        public static bool BlueprintsEnabled = true, StarterBlueprints = true;
        public static float CraftScale = 25f, CraftDiminish = 0.05f, CraftMinFactor = 0.2f, FightScale = 0.5f;
        public static readonly Dictionary<Progression.XPTypes, float> XPScale = new Dictionary<Progression.XPTypes, float>();
        public static readonly List<SkillRule> Rules = new List<SkillRule>();
        public static readonly List<SkillActivity> Activities = new List<SkillActivity>();
        public static readonly Dictionary<string, List<Grant>> Masteries = new Dictionary<string, List<Grant>>(); // attribute -> mastery perks
        public static readonly List<BookSeries> Books = new List<BookSeries>();
        public static readonly List<LearningSource> Learning = new List<LearningSource>();
        public static float BookEvery = 25000f;

        public static void Load(string modPath)
        {
            string file = Path.Combine(modPath, "skills.xml");
            if (!File.Exists(file))
            {
                Log.Warning("[Attrition] skills.xml not found, learn-by-doing disabled");
                Enabled = false;
                return;
            }

            try
            {
                XElement root = XDocument.Load(file).Root;
                Enabled = Bool(root, "Enabled", true);
                SkillPointsFromLevels = Bool(root, "SkillPointsFromLevels", false);
                Notify = Bool(root, "Notify", true);
                XElement feed = root.Element("XPFeed");
                if (feed != null)
                {
                    Feed = !bool.TryParse((string)feed.Attribute("enabled"), out bool fe) || fe;
                    FeedRows = Math.Max(1, Math.Min(6, (int)Math.Round(Float(feed, "rows", FeedRows))));
                    FeedSeconds = Math.Max(1f, Math.Min(30f, Float(feed, "seconds", FeedSeconds)));
                }
                Scale = Float(root.Element("Scale"), "value", 1f);
                XElement pcEl = root.Element("PerkCost"), acEl = root.Element("AttributeCost");
                PerkCost = pcEl?.Attribute("value") != null ? Ints(pcEl, PerkCost) : new int[0];
                AttributeCost = acEl?.Attribute("value") != null ? Ints(acEl, AttributeCost) : new int[0];
                PerkFirst = Float(pcEl, "first", PerkFirst); PerkPower = Float(pcEl, "power", PerkPower);
                AttFirst = Float(acEl, "first", AttFirst); AttPower = Float(acEl, "power", AttPower);
                Pace.Clear();
                foreach (XElement e in root.Elements("Pace"))
                {
                    float v = Float(e, "value", 1f);
                    if (v <= 0f) { Log.Warning("[Attrition] skills.xml: Pace value must be above 0."); continue; }
                    foreach (string n in Split((string)e.Attribute("skills") ?? "")) Pace[n] = v;
                }
                AttributeShare = Float(root.Element("AttributeShare"), "value", 1f);
                XElement amap = root.Element("AttributeMap");
                if (amap != null)
                {
                    foreach (XElement a in amap.Elements("Attribute"))
                    {
                        string att = (string)a.Attribute("name");
                        if (string.IsNullOrEmpty(att)) continue;
                        foreach (Grant g in Grants((string)a.Attribute("from")))
                        {
                            if (!AttributeMap.TryGetValue(g.Name, out var l)) AttributeMap[g.Name] = l = new List<Grant>();
                            l.Add(new Grant { Name = att, Scale = g.Scale });
                        }
                    }
                }
                XElement cc = root.Element("CraftingCost");
                CraftLinear = cc?.Attribute("base") != null || cc?.Attribute("perLevel") != null;
                CraftBase = Float(cc, "base", CraftBase);
                CraftPerLevel = Float(cc, "perLevel", CraftPerLevel);
                CraftFirst = Float(cc, "first", CraftFirst); CraftPower = Float(cc, "power", CraftPower);

                XElement bp = root.Element("Blueprints");
                BlueprintsEnabled = bp == null || (string)bp.Attribute("enabled") != "false";
                StarterBlueprints = bp == null || (string)bp.Attribute("starter") != "false";
                XElement cx = root.Element("CraftingSkillXP");
                CraftScale = Float(cx, "craftScale", CraftScale);
                CraftDiminish = Float(cx, "diminish", CraftDiminish);
                CraftMinFactor = Float(cx, "minFactor", CraftMinFactor);
                FightScale = Float(cx, "fightScale", FightScale);

                foreach (XElement e in root.Elements("XPType"))
                {
                    if (Enum.TryParse((string)e.Attribute("name"), true, out Progression.XPTypes t))
                        XPScale[t] = Float(e, "scale", 1f);
                }

                foreach (XElement e in root.Elements("Rule"))
                {
                    var r = new SkillRule
                    {
                        Tags = TagsOf(e, "tags"),
                        AllTags = (string)e.Attribute("all") == "true",
                        Victim = TagsOf(e, "victim"),
                        Context = (string)e.Attribute("context"),
                        Give = Grants((string)e.Attribute("give")),
                    };
                    string xp = (string)e.Attribute("xp");
                    if (!string.IsNullOrEmpty(xp))
                    {
                        r.XPTypes = new HashSet<Progression.XPTypes>();
                        foreach (string s in Split(xp))
                            if (Enum.TryParse(s, true, out Progression.XPTypes t)) r.XPTypes.Add(t);
                    }
                    string crafting = (string)e.Attribute("crafting");
                    if (!string.IsNullOrEmpty(crafting)) r.Crafting = new HashSet<string>(Split(crafting));
                    Rules.Add(r);
                }

                foreach (XElement e in root.Elements("Activity"))
                {
                    Activities.Add(new SkillActivity
                    {
                        Name = (string)e.Attribute("name"),
                        Tags = TagsOf(e, "tags"),
                        Give = Grants((string)e.Attribute("give")),
                        PackMuleFill = Float(e, "packMuleFill", 0.8f),
                    });
                }

                foreach (XElement e in root.Elements("Mastery"))
                {
                    string att = (string)e.Attribute("attribute");
                    if (att == null) continue;
                    if (!Masteries.TryGetValue(att, out var list)) Masteries[att] = list = new List<Grant>();
                    list.Add(new Grant { Name = (string)e.Attribute("perk"), Scale = Float(e, "share", 0.2f) });
                }

                Learning.Clear();
                foreach (XElement e in root.Elements("Learning"))
                {
                    var l = new LearningSource
                    {
                        Item = (string)e.Attribute("item"),
                        Buff = (string)e.Attribute("buff"),
                        Bonus = Split((string)e.Attribute("bonus") ?? "")
                            .Select(v => float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0f).ToArray(),
                        Holding = TagsOf(e, "holding"),
                    };
                    string xp = (string)e.Attribute("xp");
                    if (!string.IsNullOrEmpty(xp))
                    {
                        l.XPTypes = new HashSet<Progression.XPTypes>();
                        foreach (string s in Split(xp))
                            if (Enum.TryParse(s, true, out Progression.XPTypes t)) l.XPTypes.Add(t);
                    }
                    if ((l.Item == null) == (l.Buff == null) || l.Bonus.Length == 0)
                        Log.Warning("[Attrition] skills.xml: a <Learning> needs item or buff, and bonus.");
                    else
                        Learning.Add(l);
                }

                XElement books = root.Element("Books");
                if (books != null)
                {
                    BookEvery = Math.Max(1f, Float(books, "every", BookEvery));
                    foreach (XElement e in books.Elements("Book"))
                    {
                        Books.Add(new BookSeries
                        {
                            Group = (string)e.Attribute("group"),
                            Perks = new HashSet<string>(Split((string)e.Attribute("perks") ?? "")),
                        });
                    }
                }

                Scale *= Settings.PresetSkillScale;
                if (Scale <= 0f) Log.Warning("[Attrition] skills.xml: Scale is 0, nothing can be learned.");
                if (PerkCost.Any(c => c <= 0) || AttributeCost.Any(c => c <= 0) || PerkFirst <= 0f || AttFirst <= 0f || CraftFirst <= 0f) Log.Warning("[Attrition] skills.xml: costs must be above 0.");
                if (CraftMinFactor <= 0f) Log.Warning("[Attrition] skills.xml: minFactor 0 lets repeated crafting give nothing.");
                Log.Out($"[Attrition] Skills: enabled={Enabled}, skillPointsFromLevels={SkillPointsFromLevels}, " +
                        $"{Rules.Count} rules, {Activities.Count} activities, {Books.Count} book series, {Learning.Count} learning sources");
            }
            catch (Exception ex)
            {
                Log.Error("[Attrition] Failed to read skills.xml, learn-by-doing disabled: " + ex.Message);
                Enabled = false;
            }
        }

        /// <summary>Warn about names in skills.xml that don't exist in progression.xml (after the game loads it).</summary>
        public static void Validate()
        {
            var all = Progression.ProgressionClasses;
            if (all == null) return;
            IEnumerable<string> names = Rules.SelectMany(r => r.Give.Select(g => g.Name))
                .Concat(Activities.SelectMany(a => a.Give.Select(g => g.Name)))
                .Concat(AttributeMap.Keys.Where(k => k != "craft"))
                .Concat(AttributeMap.Values.SelectMany(l => l.Select(g => g.Name)))
                .Concat(Masteries.Keys)
                .Concat(Masteries.Values.SelectMany(l => l.Select(g => g.Name)))
                .Concat(Books.Select(b => b.Group))
                .Concat(Books.SelectMany(b => b.Perks))
                .Concat(Pace.Keys);
            foreach (string n in names.Distinct())
            {
                if (!all.ContainsKey(n)) Log.Warning($"[Attrition] skills.xml: unknown progression '{n}'");
            }
            foreach (LearningSource l in Learning)
            {
                if (l.Item != null && ItemClass.GetItemClass(l.Item, true) == null)
                    Log.Warning($"[Attrition] skills.xml: <Learning> unknown item '{l.Item}'");
                if (l.Buff != null && BuffManager.GetBuff(l.Buff) == null)
                    Log.Warning($"[Attrition] skills.xml: <Learning> unknown buff '{l.Buff}'");
            }
        }

        public static float XPTypeScale(Progression.XPTypes t) => XPScale.TryGetValue(t, out float s) ? s : 0f;

        public static float PaceOf(string name) => Pace.TryGetValue(name, out float v) ? v : 1f;

        /// <summary>
        /// XP to go from level n-1 to level n of this perk, attribute or crafting skill: its type's curve
        /// (cheap first steps, each later one dearer) times its pace (how fast that skill's XP comes in
        /// while you're doing it, so a rank takes about as long to earn whatever the skill).
        /// </summary>
        public static int Cost(ProgressionClass pc, int n)
        {
            float c;
            if (pc.IsPerk)
                c = PerkCost.Length > 0 ? PerkCost[Math.Min(Math.Max(n, 1), PerkCost.Length) - 1]
                                        : PerkFirst * (float)Math.Pow(Math.Max(n, 1), PerkPower);
            else if (pc.IsAttribute)
                c = AttributeCost.Length > 0 ? AttributeCost[Math.Min(Math.Max(n - 1, 1), AttributeCost.Length) - 1]
                                             : AttFirst * (float)Math.Pow(Math.Max(n - 1, 1), AttPower);
            else if (pc.IsCrafting)
                c = CraftLinear ? CraftBase + CraftPerLevel * (n - 1)
                                : CraftFirst * (float)Math.Pow(Math.Max(n - 1, 1), CraftPower);
            else return 10000;
            return Math.Max(1, (int)Math.Round(c * PaceOf(pc.Name) / 10f) * 10);
        }

        // --- parsing helpers ---
        private static IEnumerable<string> Split(string s) =>
            s.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0);

        private static FastTags<TagGroup.Global> TagsOf(XElement e, string attr)
        {
            string s = (string)e.Attribute(attr);
            return string.IsNullOrEmpty(s) ? FastTags<TagGroup.Global>.none : FastTags<TagGroup.Global>.Parse(s);
        }

        private static List<Grant> Grants(string s)
        {
            var list = new List<Grant>();
            if (string.IsNullOrEmpty(s)) return list;
            foreach (string part in Split(s))
            {
                string[] kv = part.Split(':');
                float scale = 1f;
                if (kv.Length > 1) float.TryParse(kv[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out scale);
                list.Add(new Grant { Name = kv[0].Trim(), Scale = scale });
            }
            return list;
        }

        private static bool Bool(XElement root, string name, bool def) =>
            bool.TryParse((string)root.Element(name)?.Attribute("value"), out bool v) ? v : def;

        private static float Float(XElement e, string attr, float def) =>
            e != null && float.TryParse((string)e.Attribute(attr), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : def;

        private static int[] Ints(XElement e, int[] def)
        {
            string s = (string)e?.Attribute("value");
            if (string.IsNullOrEmpty(s)) return def;
            try { return Split(s).Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray(); }
            catch { return def; }
        }
    }
}
