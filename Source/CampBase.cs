using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// The base: the players build it themselves, in a land claim, shared by everyone on the server.
    /// Its modules (camp_upgrades.xml &lt;module&gt;) are rooms the players build around a core block they craft; the
    /// first core of each kind put down in a land claim is the one that counts, and the claims that hold a core are home:
    /// * med station: heals everyone at home;
    /// * rest area: time at home leaves you rested when you head out;
    /// * workshop: mends your gear once each time you come home;
    /// * intel desk: the town board shows what it knows of the bosses;
    /// * secure case (no room): more toolbelt slots kept when you die.
    /// A module's level is what's been handed in at its core, but only as far as the room around it has what that
    /// level needs (walls and a roof, floor space, beds, lights...). Break the room and the module drops back.
    /// </summary>
    public static class CampBase
    {
        public const string Med = "medstation", Rest = "restarea", Shop = "workshop", Intel = "inteldesk", Case = "securecase",
            Kitchen = "kitchen", Climate = "climate", Air = "airpurifier", Bath = "bathroom",
            Garage = "garage", Greenhouse = "greenhouse", Watchtower = "watchtower";
        public const int Reach = 24, Up = 16, Down = 8; // how far a room is looked for from its core

        /// <summary>What a level asks of the room round the core.</summary>
        public class Need
        {
            public bool Enclosed;
            public int Floor;
            public readonly List<(string group, int n)> Has = new List<(string, int)>();
        }

        /// <summary>Kinds of furniture, by words in their block names.</summary>
        public static readonly Dictionary<string, (string title, string[] words)> Groups = new Dictionary<string, (string, string[])>();
        public static int BasePouch = 0; // secure pouch slots before any secure case

        // Server state, worked out every few seconds while the core's ground is loaded (saved, so a base nobody is at keeps
        // working) and told to everyone in the base view.
        public static readonly Dictionary<string, int> RoomLevel = new Dictionary<string, int>();
        public static readonly Dictionary<string, string> RoomNote = new Dictionary<string, string>();

        private static readonly Dictionary<int, float> atHome = new Dictionary<int, float>();   // player: seconds at home since they last went out
        private static readonly HashSet<string> repaired = new HashSet<string>();               // players who've had their repair since they last went out
        private static float tick;

        private static readonly List<string> order = new List<string>();

        public static void LoadGroups(XElement root)
        {
            Groups.Clear(); order.Clear();
            foreach (XElement g in root.Elements("group"))
            {
                string n = (string)g.Attribute("name");
                string[] words = ((string)g.Attribute("match") ?? "").Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
                if (string.IsNullOrEmpty(n) || words.Length == 0) continue;
                if (!Groups.ContainsKey(n)) order.Add(n);
                Groups[n] = ((string)g.Attribute("title") ?? n, words);
            }
            XElement b = root.Element("base");
            if (b != null) BasePouch = (int?)b.Attribute("pouch") ?? BasePouch;
        }

        public static Need ParseNeed(XElement level)
        {
            var n = new Need();
            XElement room = level.Element("room");
            if (room != null) { n.Enclosed = (string)room.Attribute("enclosed") != "false"; n.Floor = (int?)room.Attribute("floor") ?? 0; }
            foreach (XElement h in level.Elements("has"))
            {
                string g = (string)h.Attribute("group");
                if (g != null) n.Has.Add((g, (int?)h.Attribute("count") ?? 1));
            }
            return n;
        }

        public static void Clear() { RoomLevel.Clear(); RoomNote.Clear(); atHome.Clear(); repaired.Clear(); home.Clear(); homes = new List<Vector3i>(); homesAt = -99f; BaseMore.Clear(); }

        // ------------------------------------------------------------ levels

        private static CampWorkshop.Def Def(string kind) => CampWorkshop.DefOf(kind);

        /// <summary>What's been handed in, as far as its room allows (server).</summary>
        public static int Built(string kind) =>
            Mathf.Min(CampWorkshop.Levels.TryGetValue(kind, out int l) ? l : 0, RoomLevel.TryGetValue(kind, out int r) ? r : 0);

        /// <summary>The level a module works at: what's built, as far as the base's power and water allow (BaseSupply). Server and clients.</summary>
        public static int Working(string kind)
        {
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return BaseSupply.Works.TryGetValue(kind, out int w) ? w : 0;
            if (CampWorkshop.View.Kinds.TryGetValue(kind, out var k)) return k.Works;
            return 0;
        }

        internal static float Value(string kind, int level, bool second = false)
        {
            CampWorkshop.Def d = Def(kind);
            if (d == null || level <= 0) return 0f;
            var list = second ? d.Value2 : d.Value;
            return list.Count == 0 ? 0f : list[Mathf.Min(level, list.Count) - 1];
        }

        // ------------------------------------------------------------ home

        private static List<Vector3i> homes = new List<Vector3i>();
        private static float homesAt = -99f;

        /// <summary>Server: the land claims that hold a counted core, and every one joined to those. Players: as the server last said.</summary>
        public static List<Vector3i> HomeClaims()
        {
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return CampWorkshop.View.Homes;
            if (Time.time - homesAt < 1f) return homes; // asked about for every vehicle, campfire and player
            homesAt = Time.time;
            var list = new List<Vector3i>();
            foreach (var kv in CampWorkshop.Placed)
            {
                if (!(CampWorkshop.DefOf(kv.Key) is CampWorkshop.Def d) || !d.Module || (list.Count > 0 && Claims.In(list, kv.Value.at))) continue;
                foreach (Vector3i c in Claims.Base(kv.Value.at)) if (!list.Contains(c)) list.Add(c);
            }
            return homes = list;
        }

        /// <summary>Within a land claim that is part of the base.</summary>
        public static bool AtHome(Vector3 p) => Claims.In(HomeClaims(), World.worldToBlockPos(p));

        /// <summary>
        /// Server: what the intel desk knows of each board town's boss, onto the towns: level 1 that a boss holds it,
        /// 2 which boss, 3 the roaming bosses too, wherever they are now. True if anything changed.
        /// </summary>
        public static bool KnowBosses(List<RaidZone> zones)
        {
            int l = Working(Intel);
            bool changed = false;
            foreach (RaidZone z in zones)
            {
                string know = "";
                if (l > 0)
                    foreach (Bosses.Record r in Bosses.All)
                    {
                        if (r.Dead || r.Test || r.Sent || (r.Roams && l < 3) || !z.Has(r.Pos)) continue;
                        know = l >= 2 ? Bosses.Name(r.Kind) : "?";
                        break;
                    }
                if (z.Boss != know) { z.Boss = know; changed = true; }
            }
            return changed;
        }

        // ------------------------------------------------------------ the core blocks

        /// <summary>Server: a core block was put down. The first of its kind in a land claim is the one that counts.</summary>
        public static void Added(World w, Vector3i at, Block b)
        {
            CampWorkshop.Def d = CampWorkshop.DefOfBlock(b);
            if (d == null || !d.Module || Plumbing.ClaimAt(at) == null) return;
            if (CampWorkshop.Placed.TryGetValue(d.Kind, out var pl) && pl.at != at && w.GetBlock(pl.at).Block == b) return;
            CampWorkshop.Placed[d.Kind] = (at, 0);
            Log.Out($"[Attrition] Base: base {d.Kind} at {at}");
            tick = 999f;
            HomeBase.SaveNow();
        }

        public static void Removed(Vector3i at, Block b)
        {
            CampWorkshop.Def d = CampWorkshop.DefOfBlock(b);
            if (d == null || !d.Module) return;
            if (CampWorkshop.Placed.TryGetValue(d.Kind, out var pl) && pl.at == at) { CampWorkshop.Placed.Remove(d.Kind); RoomLevel[d.Kind] = 0; CampWorkshop.Push(); } // the next of its kind put down takes over
        }

        // ------------------------------------------------------------ rooms

        private static bool Door(Block b)
        {
            string n = b.GetBlockName() ?? "";
            if (n.StartsWith("cnt", StringComparison.Ordinal) || n.IndexOf("cabinet", StringComparison.OrdinalIgnoreCase) >= 0) return false; // a cabinet's door isn't a room's
            return n.IndexOf("door", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("hatch", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("gate", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("shutter", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Shapes you can walk, climb or reach through: never a wall, however the room is looked at.
        private static readonly string[] Open = { "pole", "pillar", "rail", "ladder", "arch", "catwalk", "fence", "pipe", "support", "frame", "1mHole", "bracket", "stair",
            "cubeQuarter", "cubeEighth", "cone", "sphere", "scaffold", "cross" };

        private static bool Has(string n, string word) => n.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>A wall, floor or roof: a whole block (ground, a cube of any material) or a door. loose: a plate, half block,
        /// ramp, wedge, bars or window will do as well.</summary>
        private static bool Solid(BlockValue b, bool loose)
        {
            if (b.isair) return false;
            if (Door(b.Block)) return true;
            if (!b.ischild && CampWorkshop.FullBlock(b)) return true;
            if (!loose || !b.Block.IsCollideMovement) return false;
            string n = b.Block.GetBlockName() ?? "";
            if (Has(n, "window") || Has(n, "glass")) return !n.StartsWith("cnt", StringComparison.Ordinal);
            if (b.Block.shape is BlockShapeModelEntity) return false; // furniture
            int i = n.IndexOf(':');
            string shape = i < 0 ? n : n.Substring(i + 1);
            return Has(shape, "plate") || !Open.Any(word => Has(shape, word));
        }

        public class Room
        {
            public bool Enclosed;
            public int Floor;
            public string Why = ""; // where it was found open
            public HashSet<Vector3i> Cells; // every open cell of it (when it's closed)
            public readonly Dictionary<string, int> Counts = new Dictionary<string, int>();
        }

        private static readonly Vector3i[] dirs = { new Vector3i(1, 0, 0), new Vector3i(-1, 0, 0), new Vector3i(0, 0, 1), new Vector3i(0, 0, -1), new Vector3i(0, 1, 0), new Vector3i(0, -1, 0) };

        /// <summary>The room a core stands in. First with only whole blocks as walls, so plates and half blocks inside a
        /// room stay part of it; if that's open, with anything that closes a gap. Null: part of it isn't loaded.</summary>
        public static Room Look(World w, Vector3i core, string ownBlock)
        {
            Room room = Look(w, core, ownBlock, false);
            return room == null || room.Enclosed ? room : Look(w, core, ownBlock, true);
        }

        /// <summary>Every open cell reachable from the core without going through a wall. Open to the sky or too big: not enclosed.</summary>
        private static Room Look(World w, Vector3i core, string ownBlock, bool loose)
        {
            var room = new Room { Enclosed = true };
            CampWorkshop.Def own = CampWorkshop.Defs.FirstOrDefault(x => x.Block == ownBlock);
            if (!string.IsNullOrEmpty(own?.Is)) room.Counts[own.Is] = 1; // the core is one itself: the rest area a bed, the bathroom a toilet
            var from = new Dictionary<Vector3i, Vector3i> { [core] = core }; // each cell, and the one it was reached from
            var q = new Queue<Vector3i>();
            q.Enqueue(core);
            var floor = new HashSet<long>();
            while (q.Count > 0)
            {
                Vector3i c = q.Dequeue();
                BlockValue b = w.GetBlock(c);
                if (!b.isair && !b.ischild && b.Block.GetBlockName() != ownBlock) Count(room, b.Block.GetBlockName());
                if (Solid(w.GetBlock(c + Vector3i.down), loose)) floor.Add(((long)c.x << 32) ^ (uint)c.z);
                foreach (Vector3i d in dirs)
                {
                    Vector3i n = c + d;
                    if (from.ContainsKey(n)) continue;
                    if ((d.x != 0 || d.z != 0) && w.GetChunkFromWorldPos(n) == null) return null;
                    if (Solid(w.GetBlock(n), loose)) continue;
                    if (Math.Abs(n.x - core.x) > Reach || Math.Abs(n.z - core.z) > Reach || n.y - core.y > Up || core.y - n.y > Down)
                    {
                        room.Enclosed = false;
                        room.Why = Leak(w, core, c, from, loose);
                        return room;
                    }
                    from[n] = c;
                    q.Enqueue(n);
                }
            }
            room.Floor = floor.Count;
            room.Cells = new HashSet<Vector3i>(from.Keys);
            return room;
        }

        /// <summary>Where the way out of a room first comes under the open sky, in words; or that the room is too big.</summary>
        private static string Leak(World w, Vector3i core, Vector3i end, Dictionary<Vector3i, Vector3i> from, bool loose)
        {
            Vector3i? gap = null, hole = null; // hole: where it first goes down below the core
            for (Vector3i c = end; ; c = from[c])
            {
                bool roof = false;
                for (int y = 1; y <= Up + Down && !roof; y++) roof = Solid(w.GetBlock(c + new Vector3i(0, y, 0)), loose);
                if (!roof) gap = c;
                if (c.y < core.y && from[c].y == core.y) hole = c;
                if (c == core) break;
            }
            if (gap == null && hole != null && core.y - end.y >= Down)
            {
                Vector3 down = (hole.Value - core).ToVector3();
                down.y = 0f;
                return down.magnitude < 1f ? Loc.Get("attritionBaseLeakUnder", "there's no floor under the core")
                    : string.Format(Loc.Get("attritionBaseLeakFloor", "the floor is open {0} m {1} of the core"), Mathf.RoundToInt(down.magnitude), MovingHerds.Direction(down));
            }
            if (gap == null) return string.Format(Loc.Get("attritionBaseTooBig", "it reaches more than {0} blocks from the core"), Reach);
            Vector3 to = (gap.Value - core).ToVector3();
            to.y = 0f;
            if (to.magnitude < 1f) return Loc.Get("attritionBaseLeakAbove", "there's no roof over the core");
            return string.Format(Loc.Get("attritionBaseLeak", "it's open {0} m {1} of the core"), Mathf.RoundToInt(to.magnitude), MovingHerds.Direction(to));
        }

        /// <summary>A thing counts once, for the first group (in camp_upgrades.xml's order) it fits: a desk lamp is a light, not a desk.</summary>
        private static void Count(Room room, string block)
        {
            foreach (string key in order)
                if (Groups[key].words.Any(word => block.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    room.Counts[key] = (room.Counts.TryGetValue(key, out int n) ? n : 0) + 1;
                    return;
                }
        }

        private static string Title(string group) => Groups.TryGetValue(group, out var g) ? g.title : group;

        /// <summary>What a level asks of a room that it hasn't got, in words; empty when it has it all.</summary>
        private static List<string> Missing(Need need, Room room)
        {
            var miss = new List<string>();
            if (need == null) return miss;
            if (need.Enclosed && !room.Enclosed) { miss.Add(Loc.Get("attritionBaseNeedEnclosed", "walls, a roof and a closed door all round") + (room.Why.Length > 0 ? " (" + room.Why + ")" : "")); return miss; }
            if (need.Floor > room.Floor) miss.Add(string.Format(Loc.Get("attritionBaseNeedFloor", "{0} blocks of floor (it has {1})"), need.Floor, room.Floor));
            foreach (var h in need.Has)
            {
                int have = room.Counts.TryGetValue(h.group, out int n) ? n : 0;
                if (have < h.n) miss.Add(string.Format(Loc.Get("attritionBaseNeedHas", "{0} {1} (it has {2})"), h.n, Title(h.group), have));
            }
            return miss;
        }

        /// <summary>Server: each placed module's room, looked at again.</summary>
        private static void Rooms(World w)
        {
            foreach (CampWorkshop.Def d in CampWorkshop.Defs.Where(x => x.Module))
            {
                if (!CampWorkshop.Placed.TryGetValue(d.Kind, out var pl))
                {
                    if (d.Kind == Greenhouse) BaseMore.GreenhouseCells = null;
                    RoomLevel[d.Kind] = 0;
                    RoomNote[d.Kind] = Loc.Get("attritionBaseNoCore", "Put its core down inside a land claim.");
                    continue;
                }
                if (w.GetChunkFromWorldPos(pl.at) == null) continue; // nobody near the base: it works as it was
                if (w.GetBlock(pl.at).Block.GetBlockName() != d.Block) { CampWorkshop.Placed.Remove(d.Kind); RoomLevel[d.Kind] = 0; continue; }
                if (Plumbing.ClaimAt(pl.at) == null)
                {
                    RoomLevel[d.Kind] = 0;
                    RoomNote[d.Kind] = Loc.Get("attritionBaseNoClaim", "Its land claim is gone: it works only inside one.");
                    continue;
                }
                bool needsRoom = d.Needs.Any(n => n.Enclosed || n.Floor > 0 || n.Has.Count > 0);
                Room room = needsRoom ? Look(w, pl.at, d.Block) : new Room { Enclosed = true };
                if (room == null) continue; // part of it isn't loaded: it works as it was
                if (d.Kind == Greenhouse) BaseMore.GreenhouseCells = room.Enclosed ? room.Cells : null;
                int lvl = 0;
                string note = "";
                for (int i = 0; i < d.Max; i++)
                {
                    List<string> miss = Missing(i < d.Needs.Count ? d.Needs[i] : null, room);
                    if (miss.Count > 0) { note = string.Format(Loc.Get("attritionBaseRoomNeeds", "For {0} the room needs: {1}."), d.Name(i + 1), string.Join(", ", miss)); break; }
                    lvl = i + 1;
                }
                if (lvl >= d.Max) note = needsRoom ? Loc.Get("attritionBaseRoomAll", "The room has everything every level needs.") : "";
                RoomLevel[d.Kind] = lvl;
                RoomNote[d.Kind] = note;
            }
        }

        // ------------------------------------------------------------ what the modules do

        public static void ServerTick(World w, float dt)
        {
            tick += dt;
            if (tick < 5f) return;
            float step = Mathf.Min(tick, 30f);
            tick = 0f;
            var before = RoomLevel.ToDictionary(kv => kv.Key, kv => kv.Value);
            var notes = RoomNote.ToDictionary(kv => kv.Key, kv => kv.Value);
            homesAt = -99f;
            Rooms(w);
            List<Vector3i> homes = HomeClaims();
            bool anyoneHome = w.Players.list.Any(p => p != null && !p.IsDead() && AtHome(p.position));
            bool supply = BaseSupply.Tick(w, anyoneHome);
            BaseMore.Tick(w, step);
            bool levels = RoomLevel.Any(kv => !before.TryGetValue(kv.Key, out int v) || v != kv.Value);
            if (levels) HomeBase.SaveNow();
            if (levels || supply || RoomNote.Any(kv => !notes.TryGetValue(kv.Key, out string s) || s != kv.Value) || !homes.SequenceEqual(lastHomes))
                CampWorkshop.Push();
            lastHomes = homes;

            int med = Working(Med), climate = Working(Climate), air = Working(Air), bath = Working(Bath);
            foreach (EntityPlayer p in w.Players.list)
            {
                if (p == null || p.IsDead()) continue;
                if (!AtHome(p.position))
                {
                    if (home.Remove(p.entityId)) LeftHome(p, Registry.PlayerId(p));
                    continue;
                }
                home.Add(p.entityId);
                atHome[p.entityId] = (atHome.TryGetValue(p.entityId, out float t) ? t : 0f) + step;
                if (med > 0) p.Buffs.AddBuff("buffAttritionBaseMed" + Mathf.Min(med, 3));
                if (climate > 0) p.Buffs.AddBuff("buffAttritionBaseClimate" + Mathf.Min(climate, 3));
                if (air > 0) p.Buffs.AddBuff("buffAttritionBaseAir" + Mathf.Min(air, 3));
                if (bath > 0) p.Buffs.AddBuff("buffAttritionBaseBath" + Mathf.Min(bath, 3));
            }
        }

        private static readonly HashSet<int> home = new HashSet<int>(); // at home at the last look
        private static List<Vector3i> lastHomes = new List<Vector3i>();

        /// <summary>Server: a player heads out: rested if they spent long enough at home and the base has a rest area; their repair is ready again.</summary>
        public static void LeftHome(EntityPlayer p, string pid)
        {
            if (p == null) return;
            int rest = Working(Rest), kitchen = Working(Kitchen);
            float t = atHome.TryGetValue(p.entityId, out float th) ? th : 0f;
            if (rest > 0 && t >= Mathf.Max(0f, Value(Rest, rest, true))) p.Buffs.AddBuff("buffAttritionRested" + Mathf.Min(rest, 3));
            if (kitchen > 0 && t >= Mathf.Max(0f, Value(Kitchen, kitchen, true))) p.Buffs.AddBuff("buffAttritionWellFed" + Mathf.Min(kitchen, 3));
            atHome[p.entityId] = 0f;
            if (pid != null) repaired.Remove(pid);
        }

        /// <summary>Server: a player asks the workshop for their repair.</summary>
        public static void Repair(World w, EntityPlayer p)
        {
            if (p == null || !AtHome(p.position)) return;
            int lvl = Working(Shop);
            string pid = Registry.PlayerId(p);
            float part = lvl > 0 ? Mathf.Clamp01(Value(Shop, lvl)) : 0f;
            string why = lvl <= 0 ? "none" : repaired.Contains(pid ?? "") ? "used" : "";
            if (why == "" && pid != null) repaired.Add(pid);
            var pkg = NetPackageManager.GetPackage<NetPackageAttritionBaseRepair>().Setup(p.entityId, why == "" ? part : 0f, why);
            if (p is EntityPlayerLocal) pkg.ProcessPackage(w, GameManager.Instance);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.Clients.ForEntityId(p.entityId)?.SendPackage(pkg);
        }

        /// <summary>Client: the workshop's answer: mend this share of every tool and weapon on the belt and every piece worn.</summary>
        public static void Mend(EntityPlayerLocal p, float part, string why)
        {
            if (p == null) return;
            if (why == "none") { GameManager.ShowTooltip(p, Loc.Get("attritionBaseShopNone", "The workshop isn't set up yet."), string.Empty, "ui_denied"); return; }
            if (why == "used") { GameManager.ShowTooltip(p, Loc.Get("attritionBaseShopUsed", "You've had your repair. The workshop has time for you again after you next head out."), string.Empty, "ui_denied"); return; }
            int n = 0;
            for (int i = 0; i < p.inventory.SlotCount; i++)
            {
                ItemStack s = p.inventory.GetItemStack(i);
                if (s == null || s.IsEmpty() || s.itemValue.MaxUseTimes <= 0 || s.itemValue.UseTimes <= 0f) continue;
                s = s.Clone();
                s.itemValue.UseTimes = Mathf.Max(0f, s.itemValue.UseTimes - s.itemValue.MaxUseTimes * part);
                p.inventory.SetItem(i, s);
                n++;
            }
            for (int i = 0; i < p.equipment.GetSlotCount(); i++)
            {
                ItemValue v = p.equipment.GetSlotItem(i);
                if (v == null || v.IsEmpty() || v.MaxUseTimes <= 0 || v.UseTimes <= 0f) continue;
                v = v.Clone();
                v.UseTimes = Mathf.Max(0f, v.UseTimes - v.MaxUseTimes * part);
                p.equipment.SetSlotItem(i, v);
                n++;
            }
            Audio.Manager.BroadcastPlayByLocalPlayer(p.GetPosition(), "craft_complete_item");
            GameManager.ShowTooltip(p, n == 0 ? Loc.Get("attritionBaseShopNothing", "Nothing on your belt or worn needs mending. Your repair is still yours.")
                : string.Format(Loc.Get("attritionBaseShopDone", "The workshop mended {0} things by {1}%."), n, Mathf.RoundToInt(part * 100f)), string.Empty, "");
            if (n == 0) SendForget(p);
        }

        private static void SendForget(EntityPlayerLocal p)
        {
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) Forget(GameManager.Instance.World, p);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(NetPackageManager.GetPackage<NetPackageAttritionBaseAsk>().Setup(p.entityId, true));
        }

        /// <summary>Server: the repair wasn't needed after all.</summary>
        public static void Forget(World w, EntityPlayer p) { string pid = Registry.PlayerId(p); if (pid != null) repaired.Remove(pid); }

        public static void AskRepair(EntityPlayerLocal p)
        {
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) Repair(GameManager.Instance.World, p);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(NetPackageManager.GetPackage<NetPackageAttritionBaseAsk>().Setup(p.entityId, false));
        }

        // ------------------------------------------------------------ words

        /// <summary>The module's state in the upgrade window and on its core.</summary>
        public static string Info(CampWorkshop.Def d, int level, int work)
        {
            string what;
            switch (d.Kind)
            {
                case Med: what = work > 0 ? string.Format(Loc.Get("attritionBaseMedLine", "Heals everyone at the base by {0} health a minute."), Mathf.RoundToInt(Value(Med, work) * 60f)) : ""; break;
                case Rest: what = work > 0 ? string.Format(Loc.Get("attritionBaseRestLine", "{0} minutes at the base and you head out rested."), Mathf.RoundToInt(Value(Rest, work, true) / 60f)) : ""; break;
                case Shop: what = work > 0 ? string.Format(Loc.Get("attritionBaseShopLine", "Mends your belt and what you wear by {0}%, once each time you come home."), Mathf.RoundToInt(Value(Shop, work) * 100f)) : ""; break;
                case Intel: what = work <= 0 ? "" : work == 1 ? Loc.Get("attritionBaseIntelLine1", "The town board shows which towns a boss holds.")
                    : work == 2 ? Loc.Get("attritionBaseIntelLine2", "The town board names the boss in each town.")
                    : Loc.Get("attritionBaseIntelLine3", "The town board names every boss, the roaming ones too."); break;
                case Case: what = (work > 0 ? Mathf.RoundToInt(Value(Case, work)) : BasePouch) <= 0
                    ? Loc.Get("attritionBaseCaseNone", "Nothing goes in the case itself. Once it works, the last slots of everyone's toolbelt are their secure pouch: what's in them stays with you when you die.")
                    : string.Format(Loc.Get("attritionBaseCaseLine", "Nothing goes in the case itself: toolbelt slots {0} (green border) are your secure pouch, and what's in them stays with you when you die."), RaidLoot.SlotKeys(work > 0 ? Mathf.RoundToInt(Value(Case, work)) : BasePouch)); break;
                case Kitchen: what = work > 0 ? string.Format(Loc.Get("attritionBaseKitchenLine", "Campfires and stoves at the base cook {0}% faster, and {1} minutes at home and you head out well fed."), Mathf.RoundToInt((Value(Kitchen, work) - 1f) * 100f), Mathf.RoundToInt(Value(Kitchen, work, true) / 60f)) : ""; break;
                case Climate: what = work <= 0 ? "" : work == 1 ? Loc.Get("attritionBaseClimateLine1", "Keeps you warm at the base, and the snow's cold wears off there.")
                    : work == 2 ? Loc.Get("attritionBaseClimateLine2", "Keeps you warm or cool at the base, and the snow's cold and the desert's heat wear off there.")
                    : Loc.Get("attritionBaseClimateLine3", "Keeps you warm or cool at the base, and the snow's cold and the desert's heat wear off fast there."); break;
                case Air: what = work <= 0 ? "" : work == 1 ? Loc.Get("attritionBaseAirLine1", "Clears the burnt forest's smoke and the desert's dust at the base, storms too.")
                    : work == 2 ? Loc.Get("attritionBaseAirLine2", "Clears smoke, dust and the wasteland's radiation at the base, storms too.")
                    : Loc.Get("attritionBaseAirLine3", "Clears smoke, dust and radiation at the base fast, storms too."); break;
                case Bath: what = work <= 0 ? "" : work == 1 ? Loc.Get("attritionBaseBathLine1", "Washes off the Stench at the base.")
                    : work == 2 ? Loc.Get("attritionBaseBathLine2", "Washes off the Stench and cures dysentery at the base.")
                    : Loc.Get("attritionBaseBathLine3", "Washes off the Stench, cures dysentery and slows an infection by half at the base."); break;
                case Garage: what = work > 0 ? string.Format(Loc.Get("attritionBaseGarageLine", "Mends vehicles parked at the base by {0}% a minute"), (Value(Garage, work) * 100f).ToString("0.#"))
                    + (Value(Garage, work, true) > 0f ? string.Format(Loc.Get("attritionBaseGarageFuel", ", and fills their tanks from gas cans in the base's crates ({0} a minute)."), Mathf.RoundToInt(Value(Garage, work, true))) : ".") : ""; break;
                case Greenhouse: what = work > 0 ? string.Format(Loc.Get("attritionBaseGreenhouseLine", "Crops in its room grow {0}% faster."), Mathf.RoundToInt((Value(Greenhouse, work) - 1f) * 100f)) : ""; break;
                case Watchtower: what = work <= 0 ? "" : string.Format(Loc.Get("attritionBaseWatchLine", "Calls out a boss or a crowd {0} m from the base."), Mathf.RoundToInt(Value(Watchtower, work)))
                    + (work >= 2 ? " " + Loc.Get("attritionBaseWatchLine2", "On a blood moon, says which way the horde comes from.") : "")
                    + (work >= 3 ? " " + string.Format(Loc.Get("attritionBaseWatchLine3", "Spots a roaming boss {0} m out."), Mathf.RoundToInt(Value(Watchtower, work) * 2f)) : ""); break;
                case BaseSupply.Substation: what = work > 0 ? string.Format(Loc.Get("attritionBaseSubLine", "Gives the base {0} W, no wires: its modules first, then everything that takes power in its land claim."), Mathf.RoundToInt(Value(BaseSupply.Substation, work))) : ""; break;
                case BaseSupply.Tower: what = work > 0 ? string.Format(Loc.Get("attritionBaseTowerLine", "Makes {0} jars of {1} water an hour and holds {2}. Sinks in its land claim draw from it."), Value(BaseSupply.Tower, work, true).ToString("0.#"), BaseSupply.CleanAt(work) ? Loc.Get("attritionWaterClean", "clean") : Loc.Get("attritionWaterMurky", "murky"), Mathf.RoundToInt(Value(BaseSupply.Tower, work))) : ""; break;
                default: what = ""; break;
            }
            string head = string.Format(Loc.Get("attritionBaseLevelLine", "Level {0} of {1}, working at {2}."), level, d.Max, work);
            return head + (what.Length > 0 ? " " + what : "");
        }

    }

    /// <summary>Player to server: the workshop's repair, or that it wasn't needed.</summary>
    [Preserve]
    public class NetPackageAttritionBaseAsk : NetPackage
    {
        private int entityId;
        private bool forget;
        public override NetPackageDirection PackageDirection => NetPackageDirection.ToServer;
        public NetPackageAttritionBaseAsk Setup(int id, bool f) { entityId = id; forget = f; return this; }
        public override void read(PooledBinaryReader br) { entityId = br.ReadInt32(); forget = br.ReadBoolean(); }
        public override void write(PooledBinaryWriter bw) { base.write(bw); BinaryWriter w = bw; w.Write(entityId); w.Write(forget); }
        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world == null || !ValidEntityIdForSender(entityId) || !(_world.GetEntity(entityId) is EntityPlayer p)) return;
            if (forget) CampBase.Forget(_world, p); else CampBase.Repair(_world, p);
        }
    }

    /// <summary>Server to a player: how much the workshop mends, or why it won't.</summary>
    [Preserve]
    public class NetPackageAttritionBaseRepair : NetPackage
    {
        private int entityId;
        private float part;
        private string why = "";
        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;
        public NetPackageAttritionBaseRepair Setup(int id, float p, string w) { entityId = id; part = p; why = w ?? ""; return this; }
        public override void read(PooledBinaryReader br) { entityId = br.ReadInt32(); part = br.ReadSingle(); why = br.ReadString(); }
        public override void write(PooledBinaryWriter bw) { base.write(bw); BinaryWriter w = bw; w.Write(entityId); w.Write(part); w.Write(why ?? ""); }
        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world?.GetEntity(entityId) is EntityPlayerLocal p) CampBase.Mend(p, part, why);
        }
    }
}
