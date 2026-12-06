using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    public enum FacilityKind : byte { None, Substation, ElectricCo, WaterTower, Waterworks }

    /// <summary>One utility building on the map, as the server keeps it and clients see it.</summary>
    public class Facility
    {
        public int Id;
        public FacilityKind Kind;
        public Vector3i Min, Size;
        public float Fuel, Condition;   // fuel units (a gas can is 1); 0..1
        public bool Found, Repaired;
        public float Owed;              // server: zombies owed by the trickle (batches)
        public float Reach;             // metres, worked out per world (Facilities.UpdateCoverage); 0 = the spec's
        public bool WasRunning;         // server: to notice it going offline

        public Vector3 Center => new Vector3(Min.x + Size.x * 0.5f, Min.y, Min.z + Size.z * 0.5f);
        public bool Power => Kind == FacilityKind.Substation || Kind == FacilityKind.ElectricCo;
        /// <summary>
        /// Power plants run on their fuel; pumps (water towers, waterworks) run on electricity: the town grid
        /// until the power cuts, then a running substation or electric company that reaches them.
        /// </summary>
        public bool Running => Repaired && Condition > 0f && (Power ? Fuel > 0f : Utilities.PowerAt(Center));
        public FacilitySpec Spec => Facilities.Spec(Kind);

        public bool Inside(Vector3i p, int margin) =>
            p.x >= Min.x - margin && p.x <= Min.x + Size.x + margin && p.z >= Min.z - margin && p.z <= Min.z + Size.z + margin &&
            p.y >= Min.y - margin && p.y <= Min.y + Size.y + margin;

        public float ReachM => Reach > 0f ? Reach : Spec.Reach;
        public bool Reaches(Vector3 p) => new Vector2(p.x - Center.x, p.z - Center.z).sqrMagnitude <= ReachM * ReachM;
    }

    /// <summary>What a kind of facility gives and costs (settings.xml &lt;Facility kind=...&gt;).</summary>
    public class FacilitySpec
    {
        public float Reach, Tank, BurnPerDay, LoadPerDay; // LoadPerDay: a pump's draw on the plant that powers it
        public List<KeyValuePair<string, int>> Parts = new List<KeyValuePair<string, int>>();

        public static List<KeyValuePair<string, int>> ParseParts(string s)
        {
            var list = new List<KeyValuePair<string, int>>();
            foreach (string part in s.Split(','))
            {
                string[] kv = part.Split(':');
                if (kv.Length == 2 && int.TryParse(kv[1].Trim(), out int n) && n > 0) list.Add(new KeyValuePair<string, int>(kv[0].Trim(), n));
            }
            return list;
        }
    }

    /// <summary>
    /// Utility facilities (settings.xml &lt;Facilities&gt;): every substation, electric company, water tower and
    /// waterworks on the map. Fix its machinery (control panels, breaker boxes, pipe valves inside it) with parts
    /// and pour in gas, and while it runs it puts power or water back on within its reach after the cut. It
    /// burns gas and wears down each day (only once its utility is cut), and draws a steady trickle of the
    /// local dead: every few in-game hours a few come from the areas around it, booked on their own areas'
    /// lines like the siege. Server keeps the state (Attrition_world.xml); clients get it with the area sync.
    /// </summary>
    public static class Facilities
    {
        public static readonly Dictionary<int, Facility> All = new Dictionary<int, Facility>();
        public const string GasCan = "ammoGasCan";
        private static ulong lastTime;
        private static float timer;
        public static float SyncNow; // set to make the next area sync go out at once

        public static FacilityKind KindOf(string prefab)
        {
            if (prefab.EndsWith("_signs")) return FacilityKind.None; // the sign overlay of a facility, not one itself
            if (prefab.StartsWith("utility_substation_")) return FacilityKind.Substation;
            if (prefab.StartsWith("utility_electric_co_")) return FacilityKind.ElectricCo;
            if (prefab.StartsWith("water_tower_")) return FacilityKind.WaterTower;
            if (prefab.StartsWith("utility_waterworks_")) return FacilityKind.Waterworks;
            return FacilityKind.None;
        }

        public static FacilitySpec Spec(FacilityKind k) => Settings.FacilitySpecs.TryGetValue(k, out FacilitySpec s) ? s : Settings.FacilitySpecs[FacilityKind.Substation];

        public static string Name(FacilityKind k) => k switch
        {
            FacilityKind.Substation => Loc.Get("attritionFacSubstation", "Substation"),
            FacilityKind.ElectricCo => Loc.Get("attritionFacElectricCo", "Electric company"),
            FacilityKind.WaterTower => Loc.Get("attritionFacWaterTower", "Water tower"),
            _ => Loc.Get("attritionFacWaterworks", "Waterworks"),
        };

        // ---- coverage (both sides) ----

        public static bool HasPower => All.Values.Any(f => f.Power);
        public static bool HasWater => All.Values.Any(f => !f.Power);

        private static string coverageKey;

        /// <summary>
        /// Server: make the whole map reachable. Every spot on the map is given to its nearest power facility and
        /// its nearest water facility, and each facility's reach grows to its farthest spot (never below its
        /// settings.xml reach). So with every facility running, power and water are on everywhere, whatever the
        /// map generated, and every pump has a plant in reach. Worked out again only when something it uses changes.
        /// </summary>
        public static void UpdateCoverage(World w)
        {
            if (All.Count == 0 || w == null) return;
            Vector3i min = Vector3i.zero, max = Vector3i.zero;
            bool ok = Settings.FacilityCoverAll && w.GetWorldExtent(out min, out max) && max.x > min.x && max.z > min.z;
            string key = $"{ok}|{min}|{max}|{All.Count}|" + string.Join(",", Settings.FacilitySpecs.Select(kv => kv.Key + ":" + kv.Value.Reach));
            if (key == coverageKey) return;
            coverageKey = key;
            foreach (Facility f in All.Values) f.Reach = 0f;
            if (!ok) return;

            const int step = 64;
            var need = new Dictionary<int, float>();
            Facility[] power = All.Values.Where(f => f.Power).ToArray(), water = All.Values.Where(f => !f.Power).ToArray();
            void nearest(Facility[] set, float x, float z)
            {
                Facility best = null;
                float bestD = float.MaxValue;
                foreach (Facility f in set)
                {
                    float dx = f.Center.x - x, dz = f.Center.z - z, d = dx * dx + dz * dz;
                    if (d < bestD) { bestD = d; best = f; }
                }
                if (best == null) return;
                float dist = Mathf.Sqrt(bestD);
                if (!need.TryGetValue(best.Id, out float n) || dist > n) need[best.Id] = dist;
            }
            for (int x = min.x; x <= max.x + step - 1; x += step)
                for (int z = min.z; z <= max.z + step - 1; z += step)
                {
                    float px = Mathf.Min(x, max.x), pz = Mathf.Min(z, max.z);
                    nearest(power, px, pz);
                    nearest(water, px, pz);
                }
            foreach (Facility f in All.Values)
                if (need.TryGetValue(f.Id, out float n)) f.Reach = Mathf.Max(f.Spec.Reach, Mathf.Ceil(n + step)); // + step: spots between samples
            Log.Out($"[Attrition] Facilities: whole map covered ({max.x - min.x + 1}x{max.z - min.z + 1} m): " +
                    string.Join(", ", All.Values.OrderBy(f => f.Kind).ThenByDescending(f => f.ReachM).Select(f => $"{Name(f.Kind)} {f.Id} {f.ReachM / 1000f:0.0} km")) +
                    (power.Length == 0 ? ". No power plants on this map: the power never cuts." : "") +
                    (water.Length == 0 ? ". No water towers or waterworks on this map: the water never cuts." : ""));
            SyncNow = 1f;
        }

        public static bool PowerAt(Vector3 p)
        {
            if (!Settings.Facilities) return false;
            foreach (Facility f in All.Values) if (f.Power && f.Running && f.Reaches(p)) return true;
            return false;
        }

        public static bool WaterAt(Vector3 p)
        {
            if (!Settings.Facilities) return false;
            foreach (Facility f in All.Values) if (!f.Power && f.Running && f.Reaches(p)) return true;
            return false;
        }

        /// <summary>The running power plant that carries a pump once the grid is down: the nearest one in reach.</summary>
        public static Facility Supplier(Facility pump)
        {
            if (pump.Power || Utilities.GridOn) return null;
            Facility best = null;
            float bestD = float.MaxValue;
            foreach (Facility f in All.Values)
            {
                if (!f.Power || !f.Running || !f.Reaches(pump.Center)) continue;
                float d = (f.Center - pump.Center).sqrMagnitude;
                if (d < bestD) { bestD = d; best = f; }
            }
            return best;
        }

        /// <summary>What a power plant burns a day: its own need plus the running pumps it powers (after the water cut).</summary>
        public static float BurnPerDay(Facility plant)
        {
            float burn = plant.Spec.BurnPerDay;
            if (!plant.Power || Utilities.WaterOffDay <= 0 || Utilities.Today < Utilities.WaterOffDay) return burn;
            foreach (Facility f in All.Values)
                if (!f.Power && f.Running && Supplier(f) == plant) burn += f.Spec.LoadPerDay;
            return burn;
        }

        /// <summary>The facility whose building holds this block, if any.</summary>
        public static Facility At(Vector3i pos)
        {
            foreach (Facility f in All.Values) if (f.Inside(pos, 2)) return f;
            return null;
        }

        private static readonly Dictionary<int, bool> machinery = new Dictionary<int, bool>();

        /// <summary>Control panels, breaker boxes and pipe valves: what you fix. Only counts inside a facility.</summary>
        public static bool IsMachinery(Block b)
        {
            if (b == null) return false;
            if (machinery.TryGetValue(b.blockID, out bool m)) return m;
            string n = b.GetBlockName();
            m = n.StartsWith("controlPanel") || n.StartsWith("breakerBox") || n == "metalPipeValve";
            machinery[b.blockID] = m;
            return m;
        }

        // ---- save ----

        public static void Load(XElement el)
        {
            All.Clear();
            machinery.Clear();
            lastTime = 0;
            if (el == null) return;
            lastTime = (ulong?)el.Attribute("t") ?? 0;
            foreach (XElement f in el.Elements("F"))
            {
                var fac = new Facility
                {
                    Id = (int)f.Attribute("id"), Kind = (FacilityKind)(int)f.Attribute("k"),
                    Min = new Vector3i((int)f.Attribute("x"), (int)f.Attribute("y"), (int)f.Attribute("z")),
                    Size = new Vector3i((int)f.Attribute("sx"), (int)f.Attribute("sy"), (int)f.Attribute("sz")),
                    Fuel = (float?)f.Attribute("fuel") ?? 0f, Condition = (float?)f.Attribute("cond") ?? 0f,
                    Found = f.Attribute("found") != null, Repaired = f.Attribute("rep") != null, Owed = (float?)f.Attribute("owed") ?? 0f,
                };
                All[fac.Id] = fac;
            }
        }

        public static XElement Save() => new XElement("Facilities", new XAttribute("t", lastTime),
            All.Values.Select(f => new XElement("F",
                new XAttribute("id", f.Id), new XAttribute("k", (int)f.Kind),
                new XAttribute("x", f.Min.x), new XAttribute("y", f.Min.y), new XAttribute("z", f.Min.z),
                new XAttribute("sx", f.Size.x), new XAttribute("sy", f.Size.y), new XAttribute("sz", f.Size.z),
                new XAttribute("fuel", f.Fuel.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)),
                new XAttribute("cond", f.Condition.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)),
                f.Found ? new XAttribute("found", 1) : null, f.Repaired ? new XAttribute("rep", 1) : null,
                f.Owed > 0f ? new XAttribute("owed", f.Owed.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)) : null)));

        /// <summary>Server, once per world: find every utility building on the map.</summary>
        public static void EnsureScanned(World w)
        {
            if (All.Count > 0) { UpdateCoverage(w); return; }
            DynamicPrefabDecorator dec = w.ChunkCache?.ChunkProvider?.GetDynamicPrefabDecorator();
            if (dec == null) return;
            foreach (PrefabInstance pi in dec.allPrefabs)
            {
                if (pi?.prefab == null) continue;
                FacilityKind k = KindOf(pi.prefab.PrefabName);
                if (k == FacilityKind.None) continue;
                All[pi.id] = new Facility { Id = pi.id, Kind = k, Min = pi.boundingBoxPosition, Size = pi.boundingBoxSize };
            }
            Log.Out($"[Attrition] Facilities: {All.Count} on the map ({string.Join(", ", All.Values.GroupBy(f => f.Kind).Select(g => g.Count() + " " + g.Key))})");
            UpdateCoverage(w);
        }

        // ---- server: fuel, wear, trickle, discovery ----

        public static void Tick(World w, float dt)
        {
            if (!Settings.Facilities || !Settings.Utilities || !Registry.Loaded) return;
            timer += dt;
            if (timer < 5f) return;
            timer = 0f;
            UpdateCoverage(w); // settings.xml reloaded with other reaches: work it out again
            ulong now = w.worldTime;
            if (lastTime == 0 || now < lastTime) { lastTime = now; return; }
            float days = (now - lastTime) / 24000f;
            lastTime = now;
            int today = GameUtils.WorldTimeToDays(now);
            bool changed = false;
            List<EntityPlayer> players = w.GetPlayers();

            var burns = new Dictionary<int, float>(); // worked out before anything burns, so pumps count against this tick's plants
            foreach (Facility f in All.Values) if (f.Power) burns[f.Id] = BurnPerDay(f);
            foreach (Facility f in All.Values)
            {
                Vector3 c = f.Center;
                if (!f.Found)
                    foreach (EntityPlayer p in players)
                        if (f.Inside(new Vector3i(p.position), 30)) { f.Found = true; changed = true; break; }

                bool cut = today >= (f.Power ? Utilities.PowerOffDay : Utilities.WaterOffDay);
                if (f.Running && cut) // until its utility is cut the town still supplies it: the plant idles
                {
                    if (f.Power) f.Fuel = Mathf.Max(0f, f.Fuel - burns[f.Id] * days);
                    f.Condition = Mathf.Max(0f, f.Condition - Settings.FacilityWearPerDay * days);
                    changed = true;
                }
                bool running = f.Running;
                if (f.WasRunning && !running && cut)
                {
                    string why = f.Condition <= 0f ? Loc.Get("attritionFacWorn", "worn out")
                        : f.Power ? Loc.Get("attritionFacNoFuel", "out of fuel") : Loc.Get("attritionFacNoPower", "no power");
                    Tell(w, f, Loc.Format("attritionFacOffline", "The {0} has gone offline: {1}.", Name(f.Kind).ToLowerInvariant(), why));
                    changed = true;
                }
                f.WasRunning = running;
                if (!running || !cut) continue;

                // The trickle: a batch every trickleHours, from the areas around it.
                f.Owed = Mathf.Min(f.Owed + days * 24f / Settings.FacilityTrickleHours, 3f);
                while (f.Owed >= 1f)
                {
                    int n = Random.Range(Settings.FacilityTrickleMin, Settings.FacilityTrickleMax + 1);
                    bool near = players.Any(p => (p.position - c).magnitude < 150f);
                    int came;
                    if (near) came = Streets.CallIn(w, c, Settings.FacilityTrickleRadius, n, 1200, false); // they walk in
                    else
                    {
                        ChunkAreaBiomeSpawnData target = Population.AreaAt(w, c);
                        if (target == null) break; // not loaded: keep owing
                        came = Siege.Drift(w, target, c, n);  // waiting there when you come back
                    }
                    f.Owed -= 1f;
                    if (came > 0 && Settings.Debug) Log.Out($"[Attrition] Facility {f.Kind} {f.Id}: {came} zombies drawn ({(near ? "walking in" : "moved to its area")})");
                }
                changed = true;
            }
            if (changed) SyncNow = 1f;
        }

        private static void Tell(World w, Facility f, string text)
        {
            foreach (EntityPlayer p in w.GetPlayers())
                if (f.Reaches(p.position) || (p.position - f.Center).magnitude < 200f) GameManager.ShowTooltipMP(p, text, "ui_denied");
            Log.Out("[Attrition] " + text);
        }

        /// <summary>Server: a player repaired or fuelled a facility.</summary>
        public static void Apply(World w, EntityPlayer p, int id, byte action, int count, int itemType)
        {
            if (!All.TryGetValue(id, out Facility f) || !f.Inside(new Vector3i(p.position), 12)) return; // must be at it
            bool was = f.Running;
            if (action == ActionRepair) { f.Repaired = true; f.Condition = 1f; f.Found = true; }
            else if (action == ActionRefuel && f.Power)
            {
                float per = FuelValue(ItemClass.GetForId(itemType)?.Name);
                f.Fuel = Mathf.Min(f.Spec.Tank, f.Fuel + per * Mathf.Max(0, count));
            }
            if (!was && f.Running)
                Tell(w, f, Loc.Format("attritionFacOnline", "The {0} is running. {1} is back on within {2:0.#} km, and the noise carries.",
                    Name(f.Kind).ToLowerInvariant(), f.Power ? Loc.Get("attritionPower", "Power") : Loc.Get("attritionWater", "Water"), f.ReachM / 1000f));
            else if (action == ActionRepair && !f.Power && !f.Running)
                GameManager.ShowTooltipMP(p, Loc.Get("attritionFacPumpNoPower", "Repaired, but the pumps have no power. Get a substation or electric company running nearby."), "ui_denied");
            f.WasRunning = f.Running;
            SyncNow = 1f;
            Registry.Save();
        }

        /// <summary>Fuel units one item of this name adds to a power plant's tank (0 = not a fuel).</summary>
        public static float FuelValue(string item)
        {
            if (item == null) return 0f;
            foreach (var kv in Settings.FacilityFuels) if (kv.Key == item) return kv.Value;
            return 0f;
        }

        public const byte ActionRepair = 1, ActionRefuel = 2;

        // ---- client: at the machinery ----

        public const string RepairCmd = "attritionFacRepair", RefuelCmd = "attritionFacRefuel";

        /// <summary>Parts a repair costs now: the full list the first time, a share of it after wear.</summary>
        public static List<KeyValuePair<string, int>> Cost(Facility f)
        {
            float share = f.Repaired ? Settings.FacilityRerepairShare : 1f;
            return f.Spec.Parts.Select(kv => new KeyValuePair<string, int>(kv.Key, Mathf.Max(1, Mathf.CeilToInt(kv.Value * share)))).ToList();
        }

        public static string Status(Facility f)
        {
            string head = Name(f.Kind);
            if (!f.Repaired) return Loc.Format("attritionFacBroken", "{0}: broken. Repair it with {1}.", head, PartsText(Cost(f)));
            string state = f.Running ? Loc.Get("attritionFacRunning", "running") : Loc.Get("attritionFacOff", "offline");
            if (!f.Power)
                return f.Running || f.Condition <= 0f
                    ? Loc.Format("attritionFacPumpStatus", "{0}: {1}. Condition {2:0}%.", head, state, f.Condition * 100f)
                      + (Supplier(f) is Facility sup ? " " + Loc.Format("attritionFacPumpFed", "Powered by the {0}, which burns {1:0} more a day for it.", Name(sup.Kind).ToLowerInvariant(), f.Spec.LoadPerDay) : "")
                    : Loc.Format("attritionFacPumpNoPowerStatus", "{0}: no power. Condition {1:0}%. The pumps need the grid, or a substation or electric company running nearby.", head, f.Condition * 100f);
            float burn = BurnPerDay(f);
            string s = Loc.Format("attritionFacStatus", "{0}: {1}. Fuel {2:0}/{3:0} (about {4:0.#} days), condition {5:0}%.",
                head, state, f.Fuel, f.Spec.Tank, f.Fuel / Mathf.Max(0.01f, burn), f.Condition * 100f);
            if (burn > f.Spec.BurnPerDay + 0.01f) s += " " + Loc.Format("attritionFacPumpLoad", "Pumps add {0:0} a day.", burn - f.Spec.BurnPerDay);
            return s;
        }

        public static string PartsText(List<KeyValuePair<string, int>> parts) =>
            string.Join(", ", parts.Select(kv => $"{kv.Value} {ItemClass.GetItemClass(kv.Key)?.GetLocalizedItemName() ?? kv.Key}"));

        public static void Use(string cmd, WorldBase w, Vector3i pos, EntityPlayerLocal p)
        {
            Facility f = At(pos);
            if (f == null) return;
            var inv = p.PlayerUI.xui.PlayerInventory;
            if (cmd == RefuelCmd)
            {
                if (!f.Power) return;
                float space = f.Spec.Tank - f.Fuel;
                if (space < 0.01f) { GameManager.ShowTooltip(p, Loc.Get("attritionFacFull", "The tank is full.")); return; }
                // The fuel in your hand, else the cheapest you carry (the list in settings runs dearest first).
                ItemClass held = p.inventory.holdingItemItemValue?.ItemClass;
                var order = new List<KeyValuePair<string, float>>();
                if (held != null && FuelValue(held.Name) > 0f) order.Add(new KeyValuePair<string, float>(held.Name, FuelValue(held.Name)));
                else for (int i = Settings.FacilityFuels.Count - 1; i >= 0; i--) order.Add(Settings.FacilityFuels[i]);
                foreach (var kv in order)
                {
                    ItemValue item = ItemClass.GetItem(kv.Key);
                    int have = item == null || item.IsEmpty() ? 0 : inv.GetItemCount(item);
                    if (have <= 0) continue;
                    int n = Mathf.Min(have, Mathf.Max(1, Mathf.FloorToInt(space / kv.Value)));
                    inv.RemoveItem(new ItemStack(item, n));
                    Audio.Manager.BroadcastPlayByLocalPlayer(pos.ToVector3() + Vector3.one * 0.5f, kv.Key == GasCan ? "gas_refill" : "campfire_open");
                    Send(f.Id, ActionRefuel, n, item.type);
                    GameManager.ShowTooltip(p, Loc.Format("attritionFacFuelled", "Fed it {0} {1}: about {2:0.#} more days of running.",
                        n, item.ItemClass.GetLocalizedItemName(), n * kv.Value / Mathf.Max(0.01f, BurnPerDay(f))));
                    return;
                }
                GameManager.ShowTooltip(p, Loc.Format("attritionFacNeedFuel", "It burns {0}.", FuelsText()), string.Empty, "ui_denied");
                return;
            }
            if (cmd != RepairCmd) return;
            if (f.Repaired && f.Condition >= 0.999f) { GameManager.ShowTooltip(p, Loc.Get("attritionFacFine", "It doesn't need repairs.")); return; }
            var cost = Cost(f);
            foreach (var kv in cost)
                if (inv.GetItemCount(ItemClass.GetItem(kv.Key)) < kv.Value)
                {
                    GameManager.ShowTooltip(p, Loc.Format("attritionFacNeedParts", "To repair it you need {0}.", PartsText(cost)), string.Empty, "ui_denied");
                    return;
                }
            var data = new TimerEventData { Data = new object[] { f.Id, p } };
            data.FullTimeFinishEvent += RepairDone;
            XUiC_Timer.OpenTimer(p.PlayerUI.xui, Settings.FacilityRepairSeconds, data);
            Audio.Manager.BroadcastPlayByLocalPlayer(pos.ToVector3() + Vector3.one * 0.5f, "repair_block");
        }

        private static void RepairDone(TimerEventData td)
        {
            var a = (object[])td.Data;
            if (!(a[1] is EntityPlayerLocal p) || !All.TryGetValue((int)a[0], out Facility f)) return;
            var inv = p.PlayerUI.xui.PlayerInventory;
            var cost = Cost(f);
            foreach (var kv in cost) if (inv.GetItemCount(ItemClass.GetItem(kv.Key)) < kv.Value) return; // dropped something meanwhile
            foreach (var kv in cost) inv.RemoveItem(new ItemStack(ItemClass.GetItem(kv.Key), kv.Value));
            Send(f.Id, ActionRepair, 0, 0);
            SkillEngine.Activity(p, "repair", 5f);
            if (f.Power && f.Fuel <= 0f) GameManager.ShowTooltip(p, Loc.Format("attritionFacRepairedNoFuel", "Repaired. It needs fuel to run: {0}.", FuelsText()));
        }

        private static void Send(int id, byte action, int count, int itemType)
        {
            World w = GameManager.Instance.World;
            EntityPlayerLocal p = w?.GetPrimaryPlayer();
            if (p == null) return;
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) Apply(w, p, id, action, count, itemType);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(
                NetPackageManager.GetPackage<NetPackageAttritionFacility>().Setup(p.entityId, id, action, count, itemType));
        }

        public static string FuelsText() =>
            string.Join(", ", Settings.FacilityFuels.Select(kv => ItemClass.GetItemClass(kv.Key)?.GetLocalizedItemName() ?? kv.Key));

        // ---- sync (in NetPackageAttritionAreas) ----

        public static void Write(System.IO.BinaryWriter w)
        {
            w.Write((int)All.Count);
            foreach (Facility f in All.Values)
            {
                w.Write(f.Id); w.Write((byte)f.Kind);
                w.Write(f.Min.x); w.Write(f.Min.y); w.Write(f.Min.z);
                w.Write((short)f.Size.x); w.Write((short)f.Size.y); w.Write((short)f.Size.z);
                w.Write(f.Fuel); w.Write(f.Condition);
                w.Write((byte)((f.Found ? 1 : 0) | (f.Repaired ? 2 : 0)));
                w.Write(f.Reach);
            }
        }

        public static List<Facility> Read(System.IO.BinaryReader r)
        {
            int n = r.ReadInt32();
            var list = new List<Facility>(n);
            for (int i = 0; i < n; i++)
            {
                var f = new Facility { Id = r.ReadInt32(), Kind = (FacilityKind)r.ReadByte() };
                f.Min = new Vector3i(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
                f.Size = new Vector3i(r.ReadInt16(), r.ReadInt16(), r.ReadInt16());
                f.Fuel = r.ReadSingle(); f.Condition = r.ReadSingle();
                byte flags = r.ReadByte();
                f.Found = (flags & 1) != 0; f.Repaired = (flags & 2) != 0;
                f.Reach = r.ReadSingle();
                list.Add(f);
            }
            return list;
        }

        /// <summary>Client: take the server's list.</summary>
        public static void Set(List<Facility> list)
        {
            All.Clear();
            foreach (Facility f in list) All[f.Id] = f;
        }

        // ---- map (local player) ----

        private static readonly Dictionary<int, KeyValuePair<string, NavObject>> marks = new Dictionary<int, KeyValuePair<string, NavObject>>();
        private static float mapTimer;
        private static World mapWorld;

        public static void OnUpdate(ref ModEvents.SGameUpdateData _data)
        {
            World w = GameManager.Instance?.World;
            if (w != mapWorld) { marks.Clear(); mapWorld = w; }
            if (w?.GetPrimaryPlayer() == null || !Settings.Facilities) return;
            mapTimer += Time.deltaTime;
            if (mapTimer < 2f) return;
            mapTimer = 0f;
            foreach (Facility f in All.Values)
            {
                if (!f.Found) continue;
                string cls = (f.Power ? "attrition_power" : "attrition_water") + (f.Running ? "_on" : "_off");
                if (marks.TryGetValue(f.Id, out var m) && m.Key == cls) continue;
                if (m.Value != null) NavObjectManager.Instance.UnRegisterNavObject(m.Value);
                NavObject nav = NavObjectManager.Instance.RegisterNavObject(cls, f.Center, "", hiddenOnCompass: true);
                if (nav != null) nav.name = Name(f.Kind) + (f.Running ? "" : " (" + Loc.Get("attritionFacOff", "offline") + ")");
                marks[f.Id] = new KeyValuePair<string, NavObject>(cls, nav);
            }
        }
    }

    /// <summary>Client to server: "I repaired / fuelled this facility".</summary>
    [Preserve]
    public class NetPackageAttritionFacility : NetPackage
    {
        private int entityId, id, count, itemType;
        private byte action;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToServer;

        public NetPackageAttritionFacility Setup(int entity, int facility, byte act, int n, int item) { entityId = entity; id = facility; action = act; count = n; itemType = item; return this; }

        public override void read(PooledBinaryReader br) { entityId = br.ReadInt32(); id = br.ReadInt32(); action = br.ReadByte(); count = br.ReadInt32(); itemType = br.ReadInt32(); }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            System.IO.BinaryWriter w = bw;
            w.Write(entityId); w.Write(id); w.Write(action); w.Write(count); w.Write(itemType);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world == null || !ValidEntityIdForSender(entityId) || !(_world.GetEntity(entityId) is EntityPlayer p)) return;
            Facilities.Apply(_world, p, id, action, Mathf.Clamp(count, 0, 100000), itemType);
        }
    }

    // The machinery: control panels, breaker boxes and valves are plain blocks.
    [HarmonyPatch(typeof(Block), nameof(Block.HasBlockActivationCommands))]
    public static class Patch_MachineryHas
    {
        public static void Postfix(BlockValue _blockValue, Vector3i _blockPos, ref bool __result)
        {
            if (!__result && Settings.Facilities && Settings.Utilities && Facilities.IsMachinery(_blockValue.Block) && Facilities.At(_blockPos) != null) __result = true;
        }
    }

    [HarmonyPatch(typeof(Block), nameof(Block.GetBlockActivationCommands))]
    public static class Patch_MachineryCommands
    {
        public static void Postfix(BlockValue _blockValue, Vector3i _blockPos, ref BlockActivationCommand[] __result)
        {
            if (!Settings.Facilities || !Settings.Utilities || !Facilities.IsMachinery(_blockValue.Block)) return;
            Facility f = Facilities.At(_blockPos);
            if (f == null) return;
            __result = Utilities.Append(__result, f.Power
                ? new[] { new BlockActivationCommand(Facilities.RepairCmd, "wrench", true), new BlockActivationCommand(Facilities.RefuelCmd, "fuel", true) }
                : new[] { new BlockActivationCommand(Facilities.RepairCmd, "wrench", true) });
        }
    }

    [HarmonyPatch(typeof(Block), nameof(Block.GetActivationText))]
    public static class Patch_MachineryText
    {
        public static void Postfix(BlockValue _blockValue, Vector3i _blockPos, ref string __result)
        {
            if (__result != null || !Settings.Facilities || !Settings.Utilities || !Facilities.IsMachinery(_blockValue.Block)) return;
            Facility f = Facilities.At(_blockPos);
            if (f != null) __result = "{0} " + Facilities.Status(f).Replace("{", "{{").Replace("}", "}}");
        }
    }

    [HarmonyPatch(typeof(Block), nameof(Block.OnBlockActivated), typeof(string), typeof(WorldBase), typeof(Vector3i), typeof(BlockValue), typeof(EntityPlayerLocal))]
    public static class Patch_MachineryUse
    {
        public static bool Prefix(string _commandName, WorldBase _world, Vector3i _blockPos, EntityPlayerLocal _player, ref bool __result)
        {
            if (_commandName != Facilities.RepairCmd && _commandName != Facilities.RefuelCmd) return true;
            Facilities.Use(_commandName, _world, _blockPos, _player);
            __result = true;
            return false;
        }
    }

    /// <summary>Console: atfacilities [fix id]. Every utility facility, its state and distance; "fix" repairs and fills one (testing).</summary>
    public class ConsoleCmdAtFacilities : ConsoleCmdAbstract
    {
        public override string[] getCommands() => new[] { "atfacilities" };
        public override string getDescription() => "Attrition: utility facilities on the map and their state; 'atfacilities fix <id>' repairs and fuels one";

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            var c = SingletonMonoBehaviour<SdtdConsole>.Instance;
            World w = GameManager.Instance?.World;
            if (w == null || !Registry.Loaded) { c.Output("No world loaded (or not the server)."); return; }
            if (_params.Count == 2 && _params[0] == "fix" && int.TryParse(_params[1], out int id) && Facilities.All.TryGetValue(id, out Facility ff))
            {
                ff.Repaired = ff.Found = true; ff.Condition = 1f; ff.Fuel = ff.Power ? ff.Spec.Tank : 0f; ff.WasRunning = ff.Running;
                Facilities.SyncNow = 1f;
                Registry.Save();
                c.Output($"Fixed and fuelled {Facilities.Name(ff.Kind)} {id}.");
            }
            Vector3 me = w.GetPrimaryPlayer()?.position ?? Vector3.zero;
            if (Facilities.All.Count == 0) c.Output("No utility facilities on this map.");
            foreach (Facility f in Facilities.All.Values.OrderBy(f => (f.Center - me).magnitude))
                c.Output($"{f.Id,6}  {Facilities.Name(f.Kind),-17} {(f.Center - me).magnitude,6:0} m  {(f.Found ? "found" : "unfound")}  {Facilities.Status(f)}");
        }
    }
}
