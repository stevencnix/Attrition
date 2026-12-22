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
    /// Extraction camp's base: the players build it themselves in the build yard, shared by everyone on the server.
    /// Its modules (camp_upgrades.xml &lt;module&gt;) are rooms the players build around a core block they craft:
    /// * med station: heals everyone in camp;
    /// * rest area: time in camp leaves you rested for your next raid;
    /// * workshop: repairs your gear once after every raid;
    /// * intel desk: shorter waits before a zone can be raided again;
    /// * base plans (no room): how high the base may be built and how deep it may be dug.
    /// A module's level is what's been handed in at its core, but only as far as the room around it has what that
    /// level needs (walls and a roof, floor space, beds, lights...). Break the room and the module drops back.
    /// </summary>
    public static class CampBase
    {
        public const string Med = "medstation", Rest = "restarea", Shop = "workshop", Intel = "inteldesk", Plans = "baseplans", Case = "securecase";
        public const int Reach = 14, Up = 8, Down = 3; // how far a room is looked for from its core

        /// <summary>What a level asks of the room round the core.</summary>
        public class Need
        {
            public bool Enclosed;
            public int Floor;
            public readonly List<(string group, int n)> Has = new List<(string, int)>();
        }

        /// <summary>Kinds of furniture, by words in their block names.</summary>
        public static readonly Dictionary<string, (string title, string[] words)> Groups = new Dictionary<string, (string, string[])>();
        public static int BaseUp = 8, BaseDown = 4; // build height and depth before any base plans
        public static int BasePouch = 1;            // secure pouch slots before any secure case

        // Server state, worked out every few seconds (not saved) and told to everyone in the camp view.
        public static readonly Dictionary<string, int> RoomLevel = new Dictionary<string, int>();
        public static readonly Dictionary<string, string> RoomNote = new Dictionary<string, string>();

        private static readonly Dictionary<int, float> inCamp = new Dictionary<int, float>();   // player: seconds in camp since their last raid
        private static readonly HashSet<string> repaired = new HashSet<string>();               // players who've had their repair since their last raid
        private static float tick, scanTick = 999f;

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
            if (b != null) { BaseUp = (int?)b.Attribute("up") ?? BaseUp; BaseDown = (int?)b.Attribute("down") ?? BaseDown; BasePouch = (int?)b.Attribute("pouch") ?? BasePouch; }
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

        public static void Clear() { RoomLevel.Clear(); RoomNote.Clear(); inCamp.Clear(); repaired.Clear(); home.Clear(); }

        // ------------------------------------------------------------ levels

        private static CampWorkshop.Def Def(string kind) => CampWorkshop.DefOf(kind);

        /// <summary>The level a module works at: what's been handed in, as far as its room allows. Server and clients.</summary>
        public static int Working(string kind)
        {
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
                return Mathf.Min(CampWorkshop.Levels.TryGetValue(kind, out int l) ? l : 0, RoomLevel.TryGetValue(kind, out int r) ? r : 0);
            if (CampWorkshop.View.Kinds.TryGetValue(kind, out var k)) return Mathf.Min(k.Level, k.Room);
            return 0;
        }

        private static float Value(string kind, int level, bool second = false)
        {
            CampWorkshop.Def d = Def(kind);
            if (d == null || level <= 0) return 0f;
            var list = second ? d.Value2 : d.Value;
            return list.Count == 0 ? 0f : list[Mathf.Min(level, list.Count) - 1];
        }

        /// <summary>How far above and below the camp's ground the base may go.</summary>
        public static int HeightCap() { int l = Working(Plans); return l > 0 ? Mathf.RoundToInt(Value(Plans, l)) : BaseUp; }
        public static int DepthCap() { int l = Working(Plans); return l > 0 ? Mathf.RoundToInt(Value(Plans, l, true)) : BaseDown; }

        /// <summary>
        /// Server: what the intel desk knows of each district's boss, onto the districts: level 1 that a boss holds it,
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
                        if (r.Dead || r.Test || (r.Roams && l < 3) || !z.Has(r.Pos)) continue;
                        know = l >= 2 ? Bosses.Name(r.Kind) : "?";
                        break;
                    }
                if (z.Boss != know) { z.Boss = know; changed = true; }
            }
            return changed;
        }

        // ------------------------------------------------------------ the core blocks

        /// <summary>Server: a core block was put down (or the camp loaded one). The first in the yard is the one that counts.</summary>
        public static void Added(World w, Vector3i at, Block b)
        {
            CampWorkshop.Def d = CampWorkshop.DefOfBlock(b);
            if (d == null || !d.Module || !Extraction.On || !InYard(at)) return;
            if (CampWorkshop.Placed.TryGetValue(d.Kind, out var pl) && pl.at != at && w.GetBlock(pl.at).Block == b) return;
            CampWorkshop.Placed[d.Kind] = (at, 0);
            Log.Out($"[Attrition] Extraction: base {d.Kind} at {at}");
            scanTick = 999f; tick = 999f;
            Extraction.SaveNow();
        }

        public static void Removed(Vector3i at, Block b)
        {
            CampWorkshop.Def d = CampWorkshop.DefOfBlock(b);
            if (d == null || !d.Module) return;
            if (CampWorkshop.Placed.TryGetValue(d.Kind, out var pl) && pl.at == at) { CampWorkshop.Placed.Remove(d.Kind); RoomLevel[d.Kind] = 0; scanTick = 50f; CampWorkshop.Push(); } // another of its kind in the yard takes over soon
        }

        public static bool InYard(Vector3i at) => Extraction.HasCamp && Extraction.Walls.width > 0 && Extraction.InCamp(at.ToVector3()) && InYardRect(at);
        private static bool InYardRect(Vector3i at) { RectInt r = Extraction.BuildArea; return r.width > 0 && at.x >= r.xMin && at.x < r.xMax && at.z >= r.yMin && at.z < r.yMax; }

        /// <summary>Server: a core that went missing from the books (taken down and put back elsewhere): found again in the yard.</summary>
        private static void Scan(World w)
        {
            var wanted = CampWorkshop.Defs.Where(d => d.Module && !CampWorkshop.Placed.ContainsKey(d.Kind)).ToDictionary(d => d.Block, d => d);
            if (wanted.Count == 0) return;
            RectInt r = Extraction.BuildArea;
            int level = Extraction.Level;
            for (int x = r.xMin; x < r.xMax; x++)
                for (int z = r.yMin; z < r.yMax; z++)
                {
                    if (w.GetChunkFromWorldPos(new Vector3i(x, level, z)) == null) continue;
                    for (int y = level - DepthCap() - 1; y <= level + HeightCap() + 1; y++)
                    {
                        BlockValue b = w.GetBlock(x, y, z);
                        if (b.isair || b.ischild) continue;
                        if (wanted.TryGetValue(b.Block.GetBlockName(), out var d)) { Added(w, new Vector3i(x, y, z), b.Block); wanted.Remove(d.Block); if (wanted.Count == 0) return; }
                    }
                }
        }

        // ------------------------------------------------------------ rooms

        private static bool Door(Block b)
        {
            string n = b.GetBlockName() ?? "";
            if (n.StartsWith("cnt", StringComparison.Ordinal) || n.IndexOf("cabinet", StringComparison.OrdinalIgnoreCase) >= 0) return false; // a cabinet's door isn't a room's
            return n.IndexOf("door", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("hatch", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("gate", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("shutter", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>A wall, floor or roof: a whole block (ground, a cube of any material) or a door.</summary>
        private static bool Solid(BlockValue b)
        {
            if (b.isair) return false;
            if (b.ischild) return Door(b.Block);
            return CampWorkshop.FullBlock(b) || Door(b.Block);
        }

        public class Room
        {
            public bool Enclosed;
            public int Floor;
            public Vector3i Leak; // where it was found open
            public readonly Dictionary<string, int> Counts = new Dictionary<string, int>();
        }

        /// <summary>The room a core stands in: every open cell reachable from it without going through a wall. Open to the sky or too big: not enclosed.</summary>
        public static Room Look(World w, Vector3i core, string ownBlock)
        {
            var room = new Room { Enclosed = true };
            var seen = new HashSet<Vector3i> { core };
            var q = new Queue<Vector3i>();
            q.Enqueue(core);
            var floor = new HashSet<long>();
            Vector3i[] dirs = { new Vector3i(1, 0, 0), new Vector3i(-1, 0, 0), new Vector3i(0, 0, 1), new Vector3i(0, 0, -1), new Vector3i(0, 1, 0), new Vector3i(0, -1, 0) };
            while (q.Count > 0)
            {
                Vector3i c = q.Dequeue();
                BlockValue b = w.GetBlock(c);
                if (!b.isair && !b.ischild && b.Block.GetBlockName() != ownBlock) Count(room, b.Block.GetBlockName());
                if (Solid(w.GetBlock(c + Vector3i.down))) floor.Add(((long)c.x << 32) ^ (uint)c.z);
                foreach (Vector3i d in dirs)
                {
                    Vector3i n = c + d;
                    if (seen.Contains(n)) continue;
                    if (Math.Abs(n.x - core.x) > Reach || Math.Abs(n.z - core.z) > Reach || n.y - core.y > Up || core.y - n.y > Down)
                    {
                        if (!Solid(w.GetBlock(n))) { room.Enclosed = false; room.Leak = n; return room; }
                        continue;
                    }
                    if (Solid(w.GetBlock(n))) continue;
                    seen.Add(n);
                    q.Enqueue(n);
                }
            }
            room.Floor = floor.Count;
            return room;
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
            if (need.Enclosed && !room.Enclosed) { miss.Add(Loc.Get("attritionBaseNeedEnclosed", "walls, a roof and a closed door all round")); return miss; }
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
                if (!CampWorkshop.Placed.TryGetValue(d.Kind, out var pl) || w.GetChunkFromWorldPos(pl.at) == null)
                {
                    RoomLevel[d.Kind] = 0;
                    RoomNote[d.Kind] = Loc.Get("attritionBaseNoCore", "Its core isn't in the base yard.");
                    continue;
                }
                if (w.GetBlock(pl.at).Block.GetBlockName() != d.Block) { CampWorkshop.Placed.Remove(d.Kind); RoomLevel[d.Kind] = 0; continue; }
                bool needsRoom = d.Needs.Any(n => n.Enclosed || n.Floor > 0 || n.Has.Count > 0);
                Room room = needsRoom ? Look(w, pl.at, d.Block) : new Room { Enclosed = true };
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
            if (!Extraction.On || !Extraction.CampBuilt) return;
            tick += dt; scanTick += dt;
            if (tick < 5f) return;
            float step = Mathf.Min(tick, 30f);
            tick = 0f;
            if (scanTick >= 60f) { scanTick = 0f; Scan(w); }
            var before = RoomLevel.ToDictionary(kv => kv.Key, kv => kv.Value);
            var notes = RoomNote.ToDictionary(kv => kv.Key, kv => kv.Value);
            Rooms(w);
            if (RoomLevel.Any(kv => !before.TryGetValue(kv.Key, out int v) || v != kv.Value) || RoomNote.Any(kv => !notes.TryGetValue(kv.Key, out string s) || s != kv.Value))
                CampWorkshop.Push();

            int med = Mathf.Min(CampWorkshop.Levels.TryGetValue(Med, out int ml) ? ml : 0, RoomLevel.TryGetValue(Med, out int mr) ? mr : 0);
            foreach (EntityPlayer p in w.Players.list)
            {
                if (p == null || p.IsDead()) continue;
                if (!Extraction.InCamp(p.position))
                {
                    if (home.Remove(p.entityId)) LeftCamp(p, Registry.PlayerId(p));
                    continue;
                }
                home.Add(p.entityId);
                inCamp[p.entityId] = (inCamp.TryGetValue(p.entityId, out float t) ? t : 0f) + step;
                if (med > 0) p.Buffs.AddBuff("buffAttritionBaseMed" + Mathf.Min(med, 3));
            }
        }

        private static readonly HashSet<int> home = new HashSet<int>(); // in camp at the last look

        /// <summary>Server: a player heads out of camp: rested if they spent long enough in it and the base has a rest area; their repair is ready again.</summary>
        public static void LeftCamp(EntityPlayer p, string pid)
        {
            if (p == null) return;
            int rest = Mathf.Min(CampWorkshop.Levels.TryGetValue(Rest, out int rl) ? rl : 0, RoomLevel.TryGetValue(Rest, out int rr) ? rr : 0);
            float needs = Mathf.Max(0f, Value(Rest, rest, true));
            if (rest > 0 && inCamp.TryGetValue(p.entityId, out float t) && t >= needs) p.Buffs.AddBuff("buffAttritionRested" + Mathf.Min(rest, 3));
            inCamp[p.entityId] = 0f;
            if (pid != null) repaired.Remove(pid);
        }

        /// <summary>Server: a player asks the workshop for their repair.</summary>
        public static void Repair(World w, EntityPlayer p)
        {
            if (p == null || !Extraction.InCamp(p.position)) return;
            int lvl = Mathf.Min(CampWorkshop.Levels.TryGetValue(Shop, out int sl) ? sl : 0, RoomLevel.TryGetValue(Shop, out int sr) ? sr : 0);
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
            if (why == "used") { GameManager.ShowTooltip(p, Loc.Get("attritionBaseShopUsed", "You've had your repair. The workshop has time for you again after your next raid."), string.Empty, "ui_denied"); return; }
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
        public static string Info(CampWorkshop.Def d, int level, int room)
        {
            int work = Mathf.Min(level, room);
            string what;
            switch (d.Kind)
            {
                case Med: what = work > 0 ? string.Format(Loc.Get("attritionBaseMedLine", "Heals everyone in camp by {0} health a minute."), Mathf.RoundToInt(Value(Med, work) * 60f)) : ""; break;
                case Rest: what = work > 0 ? string.Format(Loc.Get("attritionBaseRestLine", "{0} minutes in camp and you head out rested."), Mathf.RoundToInt(Value(Rest, work, true) / 60f)) : ""; break;
                case Shop: what = work > 0 ? string.Format(Loc.Get("attritionBaseShopLine", "Mends your belt and what you wear by {0}%, once each time you come home."), Mathf.RoundToInt(Value(Shop, work) * 100f)) : ""; break;
                case Intel: what = work <= 0 ? "" : work == 1 ? Loc.Get("attritionBaseIntelLine1", "The district board shows which towns a boss holds.")
                    : work == 2 ? Loc.Get("attritionBaseIntelLine2", "The district board names the boss in each town.")
                    : Loc.Get("attritionBaseIntelLine3", "The district board names every boss, the roaming ones too."); break;
                case Case: what = string.Format(Loc.Get("attritionBaseCaseLine", "If you die, you keep the last {0} slots of your toolbelt."), work > 0 ? Mathf.RoundToInt(Value(Case, work)) : BasePouch); break;
                case Plans: what = string.Format(Loc.Get("attritionBasePlansLine", "The base may go {0} blocks up and {1} down."), work > 0 ? Mathf.RoundToInt(Value(Plans, work)) : BaseUp, work > 0 ? Mathf.RoundToInt(Value(Plans, work, true)) : BaseDown); break;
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
