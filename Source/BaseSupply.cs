using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// The base's power and water (camp_upgrades.xml &lt;supply&gt;). The substation gives the base watts, no wires: the
    /// modules draw first, in the file's order, and what's left powers everything in its land claim that takes power and
    /// isn't wired to anything. The water tower makes water by the in-game hour and holds it; modules that need water use
    /// it while anyone is at home, the plumbed sinks in its land claim draw from it (Plumbing), and it has a tap.
    /// A module that can't get what a level needs works at the highest level it can. Server; players are told (CampView).
    /// </summary>
    public static class BaseSupply
    {
        public const string Substation = "substation", Tower = "watertower";

        // Server state.
        public static readonly Dictionary<string, int> Works = new Dictionary<string, int>();     // the level each module runs at
        public static readonly Dictionary<string, string> Notes = new Dictionary<string, string>(); // why one runs lower than it's built
        public static int Output, Drawn;   // watts
        public static float Clean, Murky;  // jars in the tower (saved)
        private static float lastHour = -1f;

        public static void Clear() { Works.Clear(); Notes.Clear(); Output = Drawn = 0; Clean = Murky = 0f; lastHour = -1f; wireless.Clear(); }

        public static void LoadWater(XElement e)
        {
            float F(string a) => float.TryParse((string)e.Attribute(a) ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0f;
            Clean = Mathf.Max(0f, F("clean")); Murky = Mathf.Max(0f, F("murky"));
        }

        public static XElement SaveWater() => new XElement("water",
            new XAttribute("clean", Clean.ToString("0.##", CultureInfo.InvariantCulture)), new XAttribute("murky", Murky.ToString("0.##", CultureInfo.InvariantCulture)));

        public static bool CleanAt(int level)
        {
            CampWorkshop.Def d = CampWorkshop.DefOf(Tower);
            return d != null && level > 0 && d.Clean.Count > 0 && d.Clean[Mathf.Min(level, d.Clean.Count) - 1];
        }

        /// <summary>Jars the tower holds at the level it runs at (server).</summary>
        public static int Capacity() => Mathf.RoundToInt(CampBase.Value(Tower, Works.TryGetValue(Tower, out int l) ? l : 0));

        // ------------------------------------------------------------ the tick

        /// <summary>Server, every few seconds: what each module runs at, the tower's water, the wireless power. True if players should be told.</summary>
        public static bool Tick(World w, bool anyoneHome)
        {
            var before = Works.ToDictionary(kv => kv.Key, kv => kv.Value);
            var notesBefore = Notes.ToDictionary(kv => kv.Key, kv => kv.Value);
            int outBefore = Output, drawBefore = Drawn, jarsBefore = Mathf.FloorToInt(Clean) * 1000 + Mathf.FloorToInt(Murky);

            float hour = w.worldTime / 1000f;
            float hours = lastHour < 0f || hour < lastHour ? 0f : Mathf.Min(hour - lastHour, 2f);
            lastHour = hour;

            Works.Clear(); Notes.Clear();
            Output = Mathf.RoundToInt(CampBase.Value(Substation, CampBase.Built(Substation)));
            Works[Substation] = CampBase.Built(Substation);
            int budget = Output;
            float waterUse = 0f;
            foreach (CampWorkshop.Def d in CampWorkshop.Defs)
            {
                if (d.Kind == Substation) continue;
                int built = CampBase.Built(d.Kind), lvl = built;
                bool dry = Clean + Murky < 1f;
                while (lvl > 0 && (d.WattsAt(lvl) > budget || (d.WaterAt(lvl) > 0f && dry))) lvl--;
                Works[d.Kind] = lvl;
                budget -= d.WattsAt(lvl);
                if (lvl > 0) waterUse += d.WaterAt(lvl);
                if (lvl < built)
                {
                    int next = lvl + 1;
                    Notes[d.Kind] = d.WattsAt(next) > budget + d.WattsAt(lvl)
                        ? string.Format(Loc.Get("attritionBaseNeedsPower", "Needs {0} W from the base's substation to run at level {1} ({2} W spare)."), d.WattsAt(next), next, Mathf.Max(0, budget + d.WattsAt(lvl)))
                        : string.Format(Loc.Get("attritionBaseNeedsWater", "Needs water from the base's water tower to run at level {0}."), next);
                }
                if (d.Kind == Tower)
                {
                    // the tower fills before anything takes from it
                    int tl = lvl;
                    float holds = CampBase.Value(Tower, tl), make = CampBase.Value(Tower, tl, true) * hours;
                    if (tl > 0 && make > 0f)
                    {
                        if (CleanAt(tl)) Clean = Mathf.Min(Mathf.Max(0f, holds - Murky), Clean + make);
                        else Murky = Mathf.Min(Mathf.Max(0f, holds - Clean), Murky + make);
                    }
                }
            }
            if (anyoneHome && waterUse > 0f) Use(waterUse * hours);
            Drawn = Output - Mathf.Max(0, budget);
            Wireless(w, ref budget);
            Drawn = Output - Mathf.Max(0, budget);

            return !Works.OrderBy(kv => kv.Key).SequenceEqual(before.OrderBy(kv => kv.Key)) || !Notes.OrderBy(kv => kv.Key).SequenceEqual(notesBefore.OrderBy(kv => kv.Key))
                || outBefore != Output || drawBefore != Drawn || jarsBefore != Mathf.FloorToInt(Clean) * 1000 + Mathf.FloorToInt(Murky);
        }

        /// <summary>Server: the modules drink: murky water first (they don't mind), then clean.</summary>
        private static void Use(float jars)
        {
            float m = Mathf.Min(Murky, jars);
            Murky -= m; jars -= m;
            Clean = Mathf.Max(0f, Clean - jars);
        }

        // ------------------------------------------------------------ wireless power

        private static readonly Dictionary<PowerItem, bool> wireless = new Dictionary<PowerItem, bool>();

        /// <summary>What the modules leave goes to everything in the substation's land claim that takes power and isn't wired to anything, oldest first.</summary>
        private static void Wireless(World w, ref int budget)
        {
            if (!PowerManager.HasInstance) return;
            Vector3i? claim = CampWorkshop.Placed.TryGetValue(Substation, out var pl) && Works.TryGetValue(Substation, out int sl) && sl > 0 ? Plumbing.ClaimAt(pl.at) : null;
            int half = GameStats.GetInt(EnumGameStats.LandClaimSize) / 2;
            var seen = new HashSet<PowerItem>();
            if (claim.HasValue)
                foreach (PowerItem item in PowerManager.Instance.Circuits.ToList())
                {
                    if (item == null || item is PowerSource || item.Parent != null) continue;
                    if (Mathf.Abs(item.Position.x - claim.Value.x) > half || Mathf.Abs(item.Position.z - claim.Value.z) > half) continue;
                    seen.Add(item);
                    ushort p = (ushort)Mathf.Clamp(budget, 0, ushort.MaxValue);
                    ushort start = p;
                    item.HandlePowerReceived(ref p);
                    budget -= start - p;
                    bool on = item.IsPowered;
                    if (!wireless.TryGetValue(item, out bool was) || was != on) { item.HandlePowerUpdate(on); wireless[item] = on; }
                }
            foreach (PowerItem gone in wireless.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                if (gone.Parent == null) { ushort none = 0; gone.HandlePowerReceived(ref none); gone.HandlePowerUpdate(false); }
                wireless.Remove(gone);
            }
        }

        // ------------------------------------------------------------ the tower as a store for the sinks (Plumbing)

        /// <summary>The tower's claim, if it runs (server: its core; players: as the server last said).</summary>
        public static Vector3i? TowerClaim()
        {
            if (!(CampWorkshop.View.Kinds.TryGetValue(Tower, out var k) && k.Placed) && !CampWorkshop.Placed.ContainsKey(Tower)) return null;
            if (CampBase.Working(Tower) <= 0) return null;
            Vector3i at = CampWorkshop.Placed.TryGetValue(Tower, out var pl) ? pl.at : k.At;
            return Plumbing.ClaimAt(at);
        }

        private static bool IsServer => SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer;
        public static int Jars(bool clean) => IsServer ? Mathf.FloorToInt(clean ? Clean : Murky) : clean ? CampWorkshop.View.Clean : CampWorkshop.View.Murky;

        /// <summary>Take jars of water out of the tower: the server's count, or a player's copy until the server's next word.</summary>
        public static void Take(bool clean, int n)
        {
            if (n <= 0) return;
            if (IsServer)
            {
                if (clean) Clean = Mathf.Max(0f, Clean - n); else Murky = Mathf.Max(0f, Murky - n);
                CampWorkshop.Push();
            }
            else if (clean) CampWorkshop.View.Clean = Mathf.Max(0, CampWorkshop.View.Clean - n);
            else CampWorkshop.View.Murky = Mathf.Max(0, CampWorkshop.View.Murky - n);
        }

        // ------------------------------------------------------------ words

        /// <summary>A line for a core: the substation's load, the tower's water.</summary>
        public static string Line(string kind)
        {
            var v = CampWorkshop.View;
            if (kind == Substation && CampBase.Working(kind) > 0) return string.Format(Loc.Get("attritionBasePowerLine", "{0} W of {1} W in use"), v.Draw, v.Output);
            if (kind == Tower && CampBase.Working(kind) > 0) return string.Format(Loc.Get("attritionBaseWaterLine", "{0} jars of clean water, {1} murky (holds {2})"), v.Clean, v.Murky, v.Holds);
            return "";
        }
    }

    // ------------------------------------------------------------ the kitchen: campfires and stoves at the base cook faster

    public static class BaseKitchen
    {
        private static readonly string[] Words = { "campfire", "stove", "grill", "oven" };

        public static float Speed(World w, Vector3i pos)
        {
            int l = CampBase.Working(CampBase.Kitchen);
            if (l <= 0 || w == null) return 1f;
            string n = w.GetBlock(pos).Block?.GetBlockName() ?? "";
            if (!Words.Any(x => n.IndexOf(x, System.StringComparison.OrdinalIgnoreCase) >= 0)) return 1f;
            if (!CampBase.AtHome(pos.ToVector3())) return 1f;
            return Mathf.Max(1f, CampBase.Value(CampBase.Kitchen, l));
        }
    }

    /// <summary>A closed station's clock, scaled (as Patch_ApplianceTick does for appliances).</summary>
    [HarmonyPatch(typeof(TileEntityWorkstation), nameof(TileEntityWorkstation.UpdateTick))]
    public static class Patch_KitchenTick
    {
        public static void Prefix(TileEntityWorkstation __instance, World world)
        {
            if (world == null) return;
            float speed = BaseKitchen.Speed(world, __instance.ToWorldPos());
            if (speed <= 1f) return;
            ulong now = GameTimer.Instance.ticks;
            if (__instance.lastTickTime >= now) return;
            ulong scaled = (ulong)((now - __instance.lastTickTime) * speed);
            __instance.lastTickTime = scaled < now ? now - scaled : 0UL;
        }
    }

    /// <summary>The open window's queue, at the kitchen's speed.</summary>
    [HarmonyPatch(typeof(XUiC_RecipeStack), nameof(XUiC_RecipeStack.Update))]
    public static class Patch_KitchenWindowSpeed
    {
        public static void Prefix(XUiC_RecipeStack __instance, ref float _dt)
        {
            if (!(__instance.windowGroup?.Controller is XUiC_WorkstationWindowGroup wg)) return;
            TileEntityWorkstation te = wg.WorkstationData?.TileEntity;
            if (te == null) return;
            float speed = BaseKitchen.Speed(GameManager.Instance?.World, te.ToWorldPos());
            if (speed > 1f) _dt *= speed;
        }
    }
}
