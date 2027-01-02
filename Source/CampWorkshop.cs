using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// The base modules (CampBase): their costs and levels from camp_upgrades.xml, what's been handed in
    /// (shared by the whole server, saved with the world), where each counted core stands, the window at a core, and
    /// what every player is told.
    /// </summary>
    public static class CampWorkshop
    {
        public class Def
        {
            public string Kind, Block, Broken, Is; // Is: the furniture group the core itself counts as in its room
            public readonly List<string> Names = new List<string>();          // per level, from 1
            public readonly List<List<(string item, int n)>> Costs = new List<List<(string, int)>>();
            public bool Module => true;
            public readonly List<float> Value = new List<float>(), Value2 = new List<float>(); // a module's numbers per level
            public readonly List<CampBase.Need> Needs = new List<CampBase.Need>(); // what each level asks of its room
            public readonly List<int> Watts = new List<int>();     // per level: power it draws from the substation
            public readonly List<float> Water = new List<float>(); // per level: jars an in-game hour from the water tower
            public readonly List<bool> Clean = new List<bool>();   // per level (water tower): clean water
            public int WattsAt(int level) => level <= 0 || Watts.Count == 0 ? 0 : Watts[Mathf.Min(level, Watts.Count) - 1];
            public float WaterAt(int level) => level <= 0 || Water.Count == 0 ? 0f : Water[Mathf.Min(level, Water.Count) - 1];
            public int Max => Names.Count;
            public string Name(int level) => level <= 0 ? Broken : Names[Mathf.Min(level, Max) - 1];
        }

        public static readonly List<Def> Defs = new List<Def>();

        // Server state (saved).
        public static readonly Dictionary<string, int> Levels = new Dictionary<string, int>();
        public static readonly Dictionary<string, Dictionary<string, int>> Handed = new Dictionary<string, Dictionary<string, int>>();
        public static readonly Dictionary<string, (Vector3i at, int rot)> Placed = new Dictionary<string, (Vector3i, int)>();

        private static bool loaded;
        private static void Ensure() { if (!loaded && ItemClass.list != null) { loaded = true; LoadDefs(); } }
        public static Def DefOf(string kind) { Ensure(); return Defs.FirstOrDefault(d => d.Kind == kind); }
        public static Def DefOfBlock(Block b) { Ensure(); return b == null ? null : Defs.FirstOrDefault(d => d.Block == b.GetBlockName()); }
        public static int Level(string kind) => View.Kinds.TryGetValue(kind ?? "", out KindView k) ? k.Level : 0;

        // ------------------------------------------------------------ costs file

        public static void LoadDefs()
        {
            Defs.Clear();
            string file = Path.Combine(AttritionMod.ModPath ?? "", "camp_upgrades.xml");
            try
            {
                XElement root = File.Exists(file) ? XElement.Load(file) : null;
                if (root == null) { Log.Warning("[Attrition] Base: camp_upgrades.xml is missing; the base has no modules"); return; }
                CampBase.LoadGroups(root);
                foreach (XElement s in root.Elements("module"))
                {
                    var d = new Def { Kind = (string)s.Attribute("kind"), Block = (string)s.Attribute("block"), Broken = (string)s.Attribute("broken") ?? "Not set up", Is = (string)s.Attribute("is") };
                    foreach (XElement l in s.Elements("level"))
                    {
                        d.Names.Add((string)l.Attribute("name") ?? d.Kind);
                        d.Value.Add(float.TryParse((string)l.Attribute("value") ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture, out float v1) ? v1 : 0f);
                        d.Value2.Add(float.TryParse((string)l.Attribute("value2") ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture, out float v2) ? v2 : 0f);
                        d.Needs.Add(CampBase.ParseNeed(l));
                        XElement sup = l.Element("supply");
                        d.Watts.Add((int?)sup?.Attribute("watts") ?? 0);
                        d.Water.Add(float.TryParse((string)sup?.Attribute("water") ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture, out float wa) ? wa : 0f);
                        d.Clean.Add((string)l.Attribute("clean") == "true");
                        var cost = new List<(string, int)>();
                        foreach (XElement c in l.Elements("cost"))
                            if (ItemClass.GetItem((string)c.Attribute("item")).type != 0 && int.TryParse((string)c.Attribute("count"), out int n)) cost.Add(((string)c.Attribute("item"), n));
                            else Log.Warning($"[Attrition] Base: camp_upgrades.xml: unknown item {(string)c.Attribute("item")} for {d.Kind}");
                        d.Costs.Add(cost);
                    }
                    if (!string.IsNullOrEmpty(d.Kind) && d.Max > 0) Defs.Add(d);
                }
            }
            catch (Exception e) { Log.Error("[Attrition] Base: could not read camp_upgrades.xml: " + e.Message); }
        }

        // ------------------------------------------------------------ save

        public static void Clear()
        {
            Levels.Clear(); Handed.Clear(); Placed.Clear(); CampBase.Clear(); BaseSupply.Clear();
            View = new CampView(); Dirty = true;
        }

        /// <summary>The base's modules: the &lt;base&gt; element of the save.</summary>
        public static void Load(XElement ws)
        {
            Clear();
            if (ws == null) return;
            Ensure();
            XElement water = ws.Element("water");
            if (water != null) BaseSupply.LoadWater(water);
            foreach (XElement s in ws.Elements("station"))
            {
                string k = (string)s.Attribute("kind");
                if (k == null || DefOf(k) == null) continue;
                Levels[k] = (int?)s.Attribute("level") ?? 0;
                CampBase.RoomLevel[k] = (int?)s.Attribute("room") ?? 0;
                int[] p = ((string)s.Attribute("at") ?? "").Split(',').Select(v => int.TryParse(v, out int i) ? i : 0).ToArray();
                if (p.Length == 3) Placed[k] = (new Vector3i(p[0], p[1], p[2]), (int?)s.Attribute("rot") ?? 0);
                var h = new Dictionary<string, int>();
                foreach (XElement g in s.Elements("gave")) h[(string)g.Attribute("item")] = (int?)g.Attribute("n") ?? 0;
                Handed[k] = h;
            }
        }

        public static XElement Save()
        {
            Ensure();
            var ws = new XElement("base", BaseSupply.SaveWater());
            foreach (Def d in Defs)
            {
                var s = new XElement("station", new XAttribute("kind", d.Kind), new XAttribute("level", Levels.TryGetValue(d.Kind, out int l) ? l : 0),
                    new XAttribute("room", CampBase.RoomLevel.TryGetValue(d.Kind, out int rl) ? rl : 0));
                if (Placed.TryGetValue(d.Kind, out var pl)) { s.Add(new XAttribute("at", $"{pl.at.x},{pl.at.y},{pl.at.z}")); s.Add(new XAttribute("rot", pl.rot)); }
                if (Handed.TryGetValue(d.Kind, out var h)) foreach (var kv in h) s.Add(new XElement("gave", new XAttribute("item", kv.Key), new XAttribute("n", kv.Value)));
                ws.Add(s);
            }
            return ws;
        }

        /// <summary>A whole block to stand on (a dedicated server has no meshes to tell, so by shape name): ground, or a cube, not a plate, half block or furniture.</summary>
        internal static bool FullBlock(BlockValue b)
        {
            if (b.isair || b.ischild) return false;
            if (b.Block.shape.IsTerrain()) return true;
            if (b.Block.shape is BlockShapeModelEntity) return false;
            string n = b.Block.GetBlockName() ?? "";
            int i = n.IndexOf(':');
            if (i < 0) return true;
            string shape = n.Substring(i + 1);
            return shape.StartsWith("cube", StringComparison.Ordinal) && shape.IndexOf("Half", StringComparison.Ordinal) < 0 && shape.IndexOf("Quarter", StringComparison.Ordinal) < 0
                && shape.IndexOf("Wedge", StringComparison.Ordinal) < 0 && shape.IndexOf("Corner", StringComparison.Ordinal) < 0 && shape.IndexOf("Ramp", StringComparison.Ordinal) < 0;
        }

        /// <summary>Admin: attowns base [level &lt;kind&gt; &lt;n&gt;].</summary>
        public static string Admin(World w, List<string> a)
        {
            Ensure();
            if (a.Count >= 4 && a[1] == "level" && DefOf(a[2]) is Def d && int.TryParse(a[3], out int n))
            {
                Levels[d.Kind] = Mathf.Clamp(n, 0, d.Max);
                if (Handed.TryGetValue(d.Kind, out var h)) h.Clear();
                HomeBase.SaveNow(); Push();
                return $"{d.Kind} is now level {Levels[d.Kind]} ({d.Name(Levels[d.Kind])})";
            }
            var lines = new List<string> { $"base: {CampBase.HomeClaims().Count} land claims are home" };
            foreach (Def x in Defs)
                lines.Add($"  {x.Kind}: level {(Levels.TryGetValue(x.Kind, out int l) ? l : 0)} of {x.Max}, room allows {(CampBase.RoomLevel.TryGetValue(x.Kind, out int r) ? r : 0)}"
                    + (Placed.TryGetValue(x.Kind, out var pl) ? $", core at {pl.at}" : " (no core down)"));
            lines.Add("attowns base level <" + string.Join("|", Defs.Select(x => x.Kind)) + "> <n>");
            return string.Join("\n", lines);
        }

        // ------------------------------------------------------------ handing in

        /// <summary>Server: a player hands in materials toward a module's next level.</summary>
        public static void HandIn(World w, EntityPlayer p, string kind, List<(string item, int n)> gave)
        {
            Def d = DefOf(kind);
            if (d == null || p == null) return;
            int lvl = Levels.TryGetValue(kind, out int l) ? l : 0;
            if (lvl >= d.Max) return;
            if (!Handed.TryGetValue(kind, out var h)) Handed[kind] = h = new Dictionary<string, int>();
            var cost = d.Costs[lvl];
            var took = new List<string>();
            foreach (var g in gave)
            {
                var c = cost.FirstOrDefault(x => x.item == g.item);
                if (c.item == null || g.n <= 0) continue;
                int have = h.TryGetValue(g.item, out int v) ? v : 0;
                int add = Mathf.Min(g.n, c.n - have);
                if (add <= 0) continue;
                h[g.item] = have + add;
                took.Add($"{add} {ItemClass.GetItem(g.item).ItemClass.GetLocalizedItemName()}");
            }
            if (took.Count == 0) return;
            Log.Out($"[Attrition] Base: {p.EntityName} handed in {string.Join(", ", took)} for the {kind}");
            if (cost.All(c => (h.TryGetValue(c.item, out int v) ? v : 0) >= c.n))
            {
                Levels[kind] = lvl + 1;
                h.Clear();
                string msg = lvl == 0
                    ? string.Format(Loc.Get("attritionCampRepaired", "[60ff60]Base:[-] {0} set up the {1}."), p.EntityName, d.Name(1))
                    : string.Format(Loc.Get("attritionCampUpgraded", "[60ff60]Base:[-] {0} upgraded it to {1}."), p.EntityName, d.Name(lvl + 1));
                Team.Chat(w.Players.list.Cast<EntityPlayer>(), msg);
                Log.Out($"[Attrition] Base: the {kind} is now level {lvl + 1}");
            }
            HomeBase.SaveNow();
            Push();
        }

        public static void ServerTick(World w, float dt)
        {
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            CampBase.ServerTick(w, dt);
        }

        // ------------------------------------------------------------ what everyone is told

        public class KindView
        {
            public string Kind, Title, Next, Info = "", Why = ""; // Why: what keeps it below the level it's built to
            public int Level, Max, Room = 99, Works; // Works: the level it runs at (room, power and water allowing)
            public Vector3i At;
            public bool Placed;
            public readonly List<(string item, int need, int have)> Items = new List<(string, int, int)>();
        }

        public class CampView
        {
            public readonly Dictionary<string, KindView> Kinds = new Dictionary<string, KindView>();
            public List<Vector3i> Homes = new List<Vector3i>(); // the land claims that are home
            public int Output, Draw;        // the substation's watts, and what's drawn
            public int Clean, Murky, Holds; // the water tower's jars, and what it holds
        }

        public static CampView View = new CampView();
        public static bool Dirty;

        public static CampView Make()
        {
            Ensure();
            var v = new CampView { Homes = CampBase.HomeClaims(), Output = BaseSupply.Output, Draw = BaseSupply.Drawn,
                Clean = Mathf.FloorToInt(BaseSupply.Clean), Murky = Mathf.FloorToInt(BaseSupply.Murky), Holds = BaseSupply.Capacity() };
            foreach (Def d in Defs)
            {
                int l = Mathf.Clamp(Levels.TryGetValue(d.Kind, out int x) ? x : 0, 0, d.Max);
                var k = new KindView { Kind = d.Kind, Level = l, Max = d.Max, Title = d.Name(l), Next = l < d.Max ? d.Name(l + 1) : "" };
                if (Placed.TryGetValue(d.Kind, out var at)) { k.At = at.at; k.Placed = true; }
                k.Room = CampBase.RoomLevel.TryGetValue(d.Kind, out int rl) ? rl : 0;
                k.Works = CampBase.Working(d.Kind);
                CampBase.RoomNote.TryGetValue(d.Kind, out string note);
                BaseSupply.Notes.TryGetValue(d.Kind, out string sn);
                k.Info = CampBase.Info(d, l, k.Works) + (string.IsNullOrEmpty(note) ? "" : "\n" + note) + (string.IsNullOrEmpty(sn) ? "" : "\n" + sn);
                if (k.Works < l) k.Why = k.Room < l && note != null ? note : sn ?? "";
                if (l < d.Max)
                {
                    Handed.TryGetValue(d.Kind, out var h);
                    foreach (var c in d.Costs[l]) k.Items.Add((c.item, c.n, h != null && h.TryGetValue(c.item, out int g) ? g : 0));
                }
                v.Kinds[d.Kind] = k;
            }
            return v;
        }

        /// <summary>Server: tell everyone (or one player who just joined).</summary>
        public static void Push(ClientInfo to = null)
        {
            CampView v = Make();
            if (!GameManager.IsDedicatedServer && to == null) { View = v; Dirty = true; }
            var pkg = NetPackageManager.GetPackage<NetPackageAttritionCamp>().Setup(v);
            if (to != null) to.SendPackage(pkg);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(pkg, _onlyClientsAttachedToAnEntity: true);
        }

        // ------------------------------------------------------------ the blocks (client side)

        public const string UpgradeCmd = "attrition_upgrade", RepairCmd = "attrition_baseRepair";

        public static string ActivationText(Block b, string normal, Vector3i pos)
        {
            Def d = DefOfBlock(b);
            if (d == null) return normal;
            KindView k = View.Kinds.TryGetValue(d.Kind, out KindView kv) ? kv : null;
            if (k != null && k.Placed && k.At != pos) return normal + "\n" + string.Format(Loc.Get("attritionBaseOther", "Not in use: the base's {0} is the one at {1}, {2}."), d.Name(1), k.At.x, k.At.z);
            if (k == null || !k.Placed) return normal + "\n" + Loc.Get("attritionBaseOnlyClaim", "Works only inside a land claim: that claim is then home.");
            int work = k.Works;
            string line = k.Level <= 0 ? string.Format(Loc.Get("attritionBaseNotBuilt", "{0}\n[E] Set it up"), normal)
                : string.Format(Loc.Get("attritionBaseWorking", "{0}\nWorking at level {1} of {2}"), k.Title, work, k.Max);
            if (k.Level > 0 && k.Why.Length > 0) line += "\n[ff8040]" + k.Why + "[-]";
            if (d.Kind == CampBase.Shop && work > 0) line += "\n" + Loc.Get("attritionBaseRepairHint", "[E] Mend your gear");
            string supply = BaseSupply.Line(d.Kind);
            if (supply.Length > 0) line += "\n" + supply;
            return line + "\n" + Loc.Get("attritionCampUpgradeHint", "Hold E: upgrade");
        }

        public static BlockActivationCommand[] Commands(Block b)
        {
            Def d = DefOfBlock(b);
            var up = new BlockActivationCommand(UpgradeCmd, "wrench", true);
            if (d != null && d.Kind == BaseSupply.Tower && CampBase.Working(d.Kind) > 0)
                return new[] { new BlockActivationCommand(Plumbing.DrinkCmd, "water", true), new BlockActivationCommand(Plumbing.FillCmd, "water", true), up };
            if (d != null && d.Kind == CampBase.Shop && CampBase.Working(d.Kind) > 0) return new[] { new BlockActivationCommand(RepairCmd, "tool", true), up };
            return new[] { up };
        }

        public static bool Activated(Block b, string cmd, EntityPlayerLocal player, WorldBase w = null, Vector3i pos = default)
        {
            Def d = DefOfBlock(b);
            if (d == null || player == null) return false;
            if (w != null && (cmd == Plumbing.DrinkCmd || cmd == Plumbing.FillCmd)) { Plumbing.Use(cmd, w, pos, player); return true; }
            if (cmd == RepairCmd) { CampBase.AskRepair(player); return true; }
            XUiC_CampUpgrade.Kind = d.Kind;
            player.PlayerUI.windowManager.Open(XUiC_CampUpgrade.Group, true);
            return true;
        }

    }

    /// <summary>A base module's core: set up and upgrade it here.</summary>
    public class BlockAttritionCampUtility : Block
    {
        public override string GetActivationText(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) =>
            CampWorkshop.ActivationText(this, GetLocalizedBlockName(), _blockPos);
        public override bool HasBlockActivationCommands(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) => true;
        public override BlockActivationCommand[] GetBlockActivationCommands(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) =>
            CampWorkshop.Commands(this);
        public override bool OnBlockActivated(string _commandName, WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player) =>
            CampWorkshop.Activated(this, _commandName, _player, _world, _blockPos);
        public override bool OnBlockActivated(WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player)
        {
            // a plain press: the workshop's repair once it works, else the upgrade window
            BlockActivationCommand[] cmds = CampWorkshop.Commands(this);
            return CampWorkshop.Activated(this, cmds[0].text, _player, _world, _blockPos);
        }

        public override void OnBlockAdded(WorldBase _world, Chunk _chunk, Vector3i _blockPos, BlockValue _blockValue, PlatformUserIdentifierAbs _addedByPlayer)
        {
            base.OnBlockAdded(_world, _chunk, _blockPos, _blockValue, _addedByPlayer);
            if (!_blockValue.ischild && _world is World w && SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) CampBase.Added(w, _blockPos, this);
        }

        public override void OnBlockRemoved(WorldBase _world, Chunk _chunk, Vector3i _blockPos, BlockValue _blockValue)
        {
            base.OnBlockRemoved(_world, _chunk, _blockPos, _blockValue);
            if (!_blockValue.ischild && SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) CampBase.Removed(_blockPos, this);
        }
    }

    /// <summary>The repair / upgrade window (Config/XUi_InGame: attritionCampUpgrade).</summary>
    public class XUiC_CampUpgrade : XUiController
    {
        public const string Group = "attritionCampUpgrade";
        public static string Kind;
        private string note = "";
        private float refresh;

        public override void Init()
        {
            base.Init();
            XUiController b = GetChildById("btnHandIn");
            if (b != null) b.OnPress += (_s, _m) => HandIn();
            XUiController c = GetChildById("btnClose");
            if (c != null) c.OnPress += (_s, _m) => xui.playerUI.windowManager.Close(Group);
        }

        public override void OnOpen() { base.OnOpen(); note = ""; RefreshBindingsSelfAndChildren(); }

        public override void Update(float _dt)
        {
            base.Update(_dt);
            refresh += _dt;
            if (!CampWorkshop.Dirty && refresh < 0.5f) return;
            CampWorkshop.Dirty = false; refresh = 0f;
            RefreshBindingsSelfAndChildren();
        }

        private static int Have(EntityPlayerLocal p, ItemValue iv) => p.bag.GetItemCount(iv) + p.inventory.GetItemCount(iv);

        private void HandIn()
        {
            EntityPlayerLocal p = xui.playerUI.entityPlayer;
            if (p == null || Kind == null || !CampWorkshop.View.Kinds.TryGetValue(Kind, out var k)) return;
            if (k.Level >= k.Max) { note = Loc.Get("attritionCampMaxed", "Fully upgraded."); RefreshBindingsSelfAndChildren(); return; }
            var gave = new List<(string, int)>();
            foreach (var it in k.Items)
            {
                ItemValue iv = ItemClass.GetItem(it.item);
                int want = Mathf.Min(it.need - it.have, Have(p, iv));
                if (want <= 0) continue;
                int left = want;
                left -= p.bag.DecItem(iv, left);
                if (left > 0) left -= p.inventory.DecItem(iv, left);
                if (want - left > 0) gave.Add((it.item, want - left));
            }
            note = gave.Count == 0 ? Loc.Get("attritionCampNothing", "You're not carrying anything it still needs.") : Loc.Get("attritionCampThanks", "Handed in.");
            if (gave.Count > 0) CampNet.SendHandIn(p, Kind, gave);
            RefreshBindingsSelfAndChildren();
        }

        public override bool GetBindingValueInternal(ref string _value, string _bindingName)
        {
            CampWorkshop.KindView k = Kind != null && CampWorkshop.View.Kinds.TryGetValue(Kind, out var kv) ? kv : null;
            EntityPlayerLocal p = xui?.playerUI?.entityPlayer;
            switch (_bindingName)
            {
                case "title": _value = k?.Title ?? ""; return true;
                case "level":
                    if (k == null) { _value = ""; return true; }
                    _value = !string.IsNullOrEmpty(k.Info) ? k.Info : string.Format(Loc.Get("attritionCampLevelLine", "Level {0} of {1}"), k.Level, k.Max);
                    return true;
                case "next":
                    _value = k == null ? "" : k.Level >= k.Max ? Loc.Get("attritionCampMaxed", "Fully upgraded.")
                        : string.Format(k.Level == 0 ? Loc.Get("attritionCampRepairTo", "To set it up ({0}) the base needs:") : Loc.Get("attritionCampUpgradeTo", "Next: {0}. The base needs:"), k.Next);
                    return true;
                case "items":
                    if (k == null || p == null) { _value = ""; return true; }
                    _value = string.Join("\n", k.Items.Select(it =>
                    {
                        ItemValue iv = ItemClass.GetItem(it.item);
                        string name = iv.ItemClass?.GetLocalizedItemName() ?? it.item;
                        string col = it.have >= it.need ? "80ff80" : "ffffff";
                        string line = string.Format(Loc.Get("attritionCampItemLine", "[{0}]{1}: {2} / {3}[-]   (you carry {4})"), col, name, it.have, it.need, Have(p, iv));
                        return line;
                    }));
                    return true;
                case "note": _value = note ?? ""; return true;
            }
            return base.GetBindingValueInternal(ref _value, _bindingName);
        }
    }

    public static class CampNet
    {
        public static void SendHandIn(EntityPlayerLocal p, string kind, List<(string, int)> gave)
        {
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) CampWorkshop.HandIn(GameManager.Instance.World, p, kind, gave);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(NetPackageManager.GetPackage<NetPackageAttritionCampHandIn>().Setup(p.entityId, kind, gave));
        }
    }

    /// <summary>Player to server: materials handed in at a base module.</summary>
    [Preserve]
    public class NetPackageAttritionCampHandIn : NetPackage
    {
        private int entityId;
        private string kind = "";
        private List<(string, int)> gave = new List<(string, int)>();

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToServer;

        public NetPackageAttritionCampHandIn Setup(int id, string k, List<(string, int)> g) { entityId = id; kind = k; gave = g; return this; }

        public override void read(PooledBinaryReader br)
        {
            entityId = br.ReadInt32(); kind = br.ReadString();
            int n = Mathf.Clamp(br.ReadInt32(), 0, 32);
            gave = new List<(string, int)>();
            for (int i = 0; i < n; i++) gave.Add((br.ReadString(), br.ReadInt32()));
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            BinaryWriter w = bw;
            w.Write(entityId); w.Write(kind ?? "");
            w.Write(gave.Count);
            foreach (var g in gave) { w.Write(g.Item1 ?? ""); w.Write(g.Item2); }
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world == null || !ValidEntityIdForSender(entityId) || !(_world.GetEntity(entityId) is EntityPlayer p)) return;
            CampWorkshop.HandIn(_world, p, kind, gave);
        }
    }

    /// <summary>Server to players: the modules' levels, what the next ones need, and which land claims are home.</summary>
    [Preserve]
    public class NetPackageAttritionCamp : NetPackage
    {
        private CampWorkshop.CampView v = new CampWorkshop.CampView();

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionCamp Setup(CampWorkshop.CampView view) { v = view; return this; }

        public override void read(PooledBinaryReader br)
        {
            v = new CampWorkshop.CampView();
            v.Output = br.ReadInt32(); v.Draw = br.ReadInt32(); v.Clean = br.ReadInt32(); v.Murky = br.ReadInt32(); v.Holds = br.ReadInt32();
            int hn = Mathf.Clamp(br.ReadInt32(), 0, 256);
            for (int i = 0; i < hn; i++) v.Homes.Add(new Vector3i(br.ReadInt32(), br.ReadInt32(), br.ReadInt32()));
            int n = Mathf.Clamp(br.ReadInt32(), 0, 32);
            for (int i = 0; i < n; i++)
            {
                var k = new CampWorkshop.KindView { Kind = br.ReadString(), Title = br.ReadString(), Next = br.ReadString(), Level = br.ReadInt32(), Max = br.ReadInt32(),
                    Info = br.ReadString(), Why = br.ReadString(), Room = br.ReadInt32(), Works = br.ReadInt32(), Placed = br.ReadBoolean(), At = new Vector3i(br.ReadInt32(), br.ReadInt32(), br.ReadInt32()) };
                int m = Mathf.Clamp(br.ReadInt32(), 0, 32);
                for (int j = 0; j < m; j++) k.Items.Add((br.ReadString(), br.ReadInt32(), br.ReadInt32()));
                v.Kinds[k.Kind] = k;
            }
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            BinaryWriter w = bw;
            w.Write(v.Output); w.Write(v.Draw); w.Write(v.Clean); w.Write(v.Murky); w.Write(v.Holds);
            w.Write(v.Homes.Count);
            foreach (Vector3i h in v.Homes) { w.Write(h.x); w.Write(h.y); w.Write(h.z); }
            w.Write(v.Kinds.Count);
            foreach (var k in v.Kinds.Values)
            {
                w.Write(k.Kind ?? ""); w.Write(k.Title ?? ""); w.Write(k.Next ?? ""); w.Write(k.Level); w.Write(k.Max);
                w.Write(k.Info ?? ""); w.Write(k.Why ?? ""); w.Write(k.Room); w.Write(k.Works); w.Write(k.Placed); w.Write(k.At.x); w.Write(k.At.y); w.Write(k.At.z);
                w.Write(k.Items.Count);
                foreach (var it in k.Items) { w.Write(it.item ?? ""); w.Write(it.need); w.Write(it.have); }
            }
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            CampWorkshop.View = v; CampWorkshop.Dirty = true;
        }
    }
}
