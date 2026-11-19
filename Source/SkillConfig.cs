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
        public static int[] PerkCost = { 4000, 12000, 30000, 60000, 110000 };
        public static int[] AttributeCost = { 5000, 10000, 15000, 25000, 35000, 50000, 70000, 90000, 120000 };
        public static float AttributeShare = 1f;
        // perk (or "craft") -> attributes it trains
        public static readonly Dictionary<string, List<Grant>> AttributeMap = new Dictionary<string, List<Grant>>();
        public static float CraftBase = 400f, CraftPerLevel = 40f;
        public static bool BlueprintsEnabled = true, StarterBlueprints = true;
        public static float CraftScale = 25f, CraftDiminish = 0.05f, CraftMinFactor = 0.2f, FightScale = 0.5f;
        public static readonly Dictionary<Progression.XPTypes, float> XPScale = new Dictionary<Progression.XPTypes, float>();
        public static readonly List<SkillRule> Rules = new List<SkillRule>();
        public static readonly List<SkillActivity> Activities = new List<SkillActivity>();
        public static readonly Dictionary<string, List<Grant>> Masteries = new Dictionary<string, List<Grant>>(); // attribute -> mastery perks
        public static readonly List<BookSeries> Books = new List<BookSeries>();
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
                PerkCost = Ints(root.Element("PerkCost"), PerkCost);
                AttributeCost = Ints(root.Element("AttributeCost"), AttributeCost);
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
                CraftBase = Float(cc, "base", CraftBase);
                CraftPerLevel = Float(cc, "perLevel", CraftPerLevel);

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
                if (PerkCost.Any(c => c <= 0) || AttributeCost.Any(c => c <= 0)) Log.Warning("[Attrition] skills.xml: costs must be above 0.");
                if (CraftMinFactor <= 0f) Log.Warning("[Attrition] skills.xml: minFactor 0 lets repeated crafting give nothing.");
                Log.Out($"[Attrition] Skills: enabled={Enabled}, skillPointsFromLevels={SkillPointsFromLevels}, " +
                        $"{Rules.Count} rules, {Activities.Count} activities, {Books.Count} book series");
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
                .Concat(Books.SelectMany(b => b.Perks));
            foreach (string n in names.Distinct())
            {
                if (!all.ContainsKey(n)) Log.Warning($"[Attrition] skills.xml: unknown progression '{n}'");
            }
        }

        public static float XPTypeScale(Progression.XPTypes t) => XPScale.TryGetValue(t, out float s) ? s : 0f;

        public static int PerkRankCost(int rank)
        {
            if (PerkCost.Length == 0) return 10000;
            return PerkCost[Math.Min(Math.Max(rank, 1), PerkCost.Length) - 1];
        }

        public static int AttributeLevelCost(int level)
        {
            if (AttributeCost.Length == 0) return 20000;
            return AttributeCost[Math.Min(Math.Max(level - 1, 1), AttributeCost.Length) - 1];
        }

        public static float CraftingLevelCost(int currentLevel) => CraftBase + CraftPerLevel * currentLevel;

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
