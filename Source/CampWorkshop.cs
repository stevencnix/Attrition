using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// Extraction camp's workshop: a vanilla cabin in the workshop strip with a workbench, forge, chemistry station,
    /// cement mixer and grill, all broken at first, and a substation beside it. Players repair and upgrade them by
    /// handing in materials (shared by the whole server, saved with the camp). Upgraded stations craft faster;
    /// the electric level needs the substation, which powers everything in the compound without wires.
    /// Costs, names and speeds are in camp_upgrades.xml.
    /// </summary>
    public static class CampWorkshop
    {
        public const string Cabin = "cabin_01";
        public const string Substation = "substation";

        public class Def
        {
            public string Kind, Block, Broken;
            public readonly List<string> Names = new List<string>();          // per level, from 1
            public readonly List<float> Speed = new List<float>();            // craft time multiplier per level
            public readonly List<int> Watts = new List<int>();                // substation output per level
            public readonly List<bool> Electric = new List<bool>();
            public readonly List<List<(string item, int n)>> Costs = new List<List<(string, int)>>();
            public readonly List<string[]> Tools = new List<string[]>();      // tools put in its slots at a level (slot order)
            public readonly List<string> LevelBlock = new List<string>();     // the block it becomes at a level (the electric stove...), or null
            /// <summary>The block the station is at a level: the last level's own block up to it, else the broken station's.</summary>
            public string BlockFor(int level)
            {
                for (int l = Mathf.Min(level, Max); l >= 1; l--) if (!string.IsNullOrEmpty(LevelBlock[l - 1])) return LevelBlock[l - 1];
                return Block;
            }
            public bool Has(string block) => block == Block || LevelBlock.Contains(block);
            /// <summary>True for a block that is an electric level's own block (no fuel: it runs on the substation or not at all).</summary>
            public bool ElectricBlock(string block) { for (int i = 0; i < Max; i++) if (Electric[i] && LevelBlock[i] == block) return true; return false; }
            public int Max => Names.Count;
            public string Name(int level) => level <= 0 ? Broken : Names[Mathf.Min(level, Max) - 1];
        }

        public static readonly List<Def> Defs = new List<Def>();
        public static int ElectricDraw = 30;

        // Server state (saved).
        public static readonly Dictionary<string, int> Levels = new Dictionary<string, int>();
        public static readonly Dictionary<string, Dictionary<string, int>> Handed = new Dictionary<string, Dictionary<string, int>>();
        public static readonly Dictionary<string, (Vector3i at, int rot)> Placed = new Dictionary<string, (Vector3i, int)>();
        public static bool Built;
        public static RectInt CabinRect;

        // Power (server works it out, everyone is told).
        public static int Output, Draw;
        public static readonly HashSet<string> ElectricRunning = new HashSet<string>();

        private static bool loaded;
        private static void Ensure() { if (!loaded && ItemClass.list != null) { loaded = true; LoadDefs(); } }
        public static Def DefOf(string kind) { Ensure(); return Defs.FirstOrDefault(d => d.Kind == kind); }
        public static Def DefOfBlock(Block b) { Ensure(); return b == null ? null : Defs.FirstOrDefault(d => d.Has(b.GetBlockName())); }
        public static int Level(string kind) => View.Kinds.TryGetValue(kind ?? "", out KindView k) ? k.Level : 0;

        // ------------------------------------------------------------ costs file

        public static void LoadDefs()
        {
            Defs.Clear();
            string file = Path.Combine(AttritionMod.ModPath ?? "", "camp_upgrades.xml");
            try
            {
                XElement root = File.Exists(file) ? XElement.Load(file) : null;
                if (root == null) { Log.Warning("[Attrition] Extraction: camp_upgrades.xml is missing; the workshop can't be upgraded"); return; }
                int.TryParse((string)root.Attribute("electricDraw") ?? "30", out ElectricDraw);
                foreach (XElement s in root.Elements("station"))
                {
                    var d = new Def { Kind = (string)s.Attribute("kind"), Block = (string)s.Attribute("block"), Broken = (string)s.Attribute("broken") ?? "Broken" };
                    foreach (XElement l in s.Elements("level"))
                    {
                        d.Names.Add((string)l.Attribute("name") ?? d.Kind);
                        d.Speed.Add(float.TryParse((string)l.Attribute("speed") ?? "1", NumberStyles.Float, CultureInfo.InvariantCulture, out float sp) ? sp : 1f);
                        d.Watts.Add(int.TryParse((string)l.Attribute("watts") ?? "0", out int wt) ? wt : 0);
                        d.Electric.Add((string)l.Attribute("electric") == "true");
                        d.Tools.Add(((string)l.Attribute("tools") ?? "").Split(new[] { ',' }, StringSplitOptions.None));
                        string lb = (string)l.Attribute("block");
                        if (!string.IsNullOrEmpty(lb) && Block.GetBlockValue(lb).isair) { Log.Warning($"[Attrition] Extraction: camp_upgrades.xml: unknown block {lb} for {d.Kind}"); lb = null; }
                        d.LevelBlock.Add(lb);
                        var cost = new List<(string, int)>();
                        foreach (XElement c in l.Elements("cost"))
                            if (ItemClass.GetItem((string)c.Attribute("item")).type != 0 && int.TryParse((string)c.Attribute("count"), out int n)) cost.Add(((string)c.Attribute("item"), n));
                            else Log.Warning($"[Attrition] Extraction: camp_upgrades.xml: unknown item {(string)c.Attribute("item")} for {d.Kind}");
                        d.Costs.Add(cost);
                    }
                    if (!string.IsNullOrEmpty(d.Kind) && d.Max > 0) Defs.Add(d);
                }
            }
            catch (Exception e) { Log.Error("[Attrition] Extraction: could not read camp_upgrades.xml: " + e.Message); }
        }

        // ------------------------------------------------------------ save

        public static void Clear()
        {
            Levels.Clear(); Handed.Clear(); Placed.Clear(); Built = false; CabinRect = default;
            Output = Draw = 0; ElectricRunning.Clear(); wireless.Clear();
            View = new CampView(); Dirty = true;
        }

        public static void Load(XElement camp)
        {
            Clear();
            if (camp == null) return;
            XElement ws = camp.Element("workshop");
            if (ws == null) return;
            Built = (string)ws.Attribute("built") == "true";
            int[] r = ((string)ws.Attribute("cabin") ?? "0,0,0,0").Split(',').Select(v => int.TryParse(v, out int i) ? i : 0).ToArray();
            if (r.Length == 4) CabinRect = new RectInt(r[0], r[1], r[2], r[3]);
            foreach (XElement s in ws.Elements("station"))
            {
                string k = (string)s.Attribute("kind");
                if (k == null) continue;
                Levels[k] = (int?)s.Attribute("level") ?? 0;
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
            var ws = new XElement("workshop", new XAttribute("built", Built ? "true" : "false"),
                new XAttribute("cabin", $"{CabinRect.x},{CabinRect.y},{CabinRect.width},{CabinRect.height}"));
            foreach (Def d in Defs)
            {
                var s = new XElement("station", new XAttribute("kind", d.Kind), new XAttribute("level", Levels.TryGetValue(d.Kind, out int l) ? l : 0));
                if (Placed.TryGetValue(d.Kind, out var pl)) { s.Add(new XAttribute("at", $"{pl.at.x},{pl.at.y},{pl.at.z}")); s.Add(new XAttribute("rot", pl.rot)); }
                if (Handed.TryGetValue(d.Kind, out var h)) foreach (var kv in h) s.Add(new XElement("gave", new XAttribute("item", kv.Key), new XAttribute("n", kv.Value)));
                ws.Add(s);
            }
            return ws;
        }

        // ------------------------------------------------------------ building it

        /// <summary>Server: once the camp is built, the cabin, its stations and the substation go in (once).</summary>
        public static void TryBuild(World w)
        {
            Ensure();
            if (Built || !Extraction.CampBuilt || Extraction.Workshop.width < 20 || Defs.Count == 0) return;
            RectInt r = Extraction.Workshop;
            for (int cx = World.toChunkXZ(r.xMin - 4); cx <= World.toChunkXZ(r.xMax + 4); cx++)
                for (int cz = World.toChunkXZ(r.yMin - 4); cz <= World.toChunkXZ(r.yMax + 4); cz++)
                    if (!(w.GetChunkSync(cx, cz) is Chunk c) || c.NeedsDecoration) return;
            bool physics = GameManager.bPhysicsActive;
            GameManager.bPhysicsActive = false;
            try { Build(w); }
            catch (Exception e) { Log.Error("[Attrition] Extraction: building the workshop: " + e); }
            finally
            {
                var si = new StabilityInitializer(w);
                var chunks = new List<Chunk>();
                for (int cx = World.toChunkXZ(r.xMin - 4); cx <= World.toChunkXZ(r.xMax + 4); cx++)
                    for (int cz = World.toChunkXZ(r.yMin - 4); cz <= World.toChunkXZ(r.yMax + 4); cz++)
                        if (w.GetChunkSync(cx, cz) is Chunk c) chunks.Add(c);
                foreach (Chunk c in chunks) c.ResetStability();
                foreach (Chunk c in chunks) si.DistributeStability(c);
                GameManager.bPhysicsActive = physics;
            }
            Built = true;
            Extraction.SaveNow();
            Push();
        }

        private static void Build(World w)
        {
            GameManager gm = GameManager.Instance;
            RectInt r = Extraction.Workshop;
            int level = Extraction.Level;

            // The cabin: the main building of a vanilla cabin, its loot and loose furniture taken out.
            Prefab piece = CabinPiece(out int cabinYOffset);
            if (piece != null)
            {
                int cw = piece.size.x, ch = piece.size.z;
                int x0 = r.x + Mathf.Max(1, (r.width - cw) / 2 - 5), z0 = r.y + Mathf.Max(1, (r.height - ch) / 2);
                // clear what's standing there first (old fences, anything players left)
                var clear = new List<BlockChangeInfo>();
                for (int x = x0 - 1; x <= x0 + cw; x++)
                    for (int z = z0 - 1; z <= z0 + ch; z++)
                        for (int y = level + 1; y <= level + piece.size.y + 2; y++)
                            if (!w.GetBlock(x, y, z).isair) clear.Add(new BlockChangeInfo(new Vector3i(x, y, z), BlockValue.Air, MarchingCubes.DensityAir));
                if (clear.Count > 0) gm.SetBlocksRPC(clear);
                piece.CopyIntoRPC(gm, new Vector3i(x0, level + 1 + cabinYOffset, z0), true);
                CabinRect = new RectInt(x0, z0, cw, ch);
                Log.Out($"[Attrition] Extraction: workshop cabin ({cw} x {ch}) placed at {x0},{level + 1 + cabinYOffset},{z0}");
            }
            else CabinRect = new RectInt(r.x + r.width / 2 - 6, r.y + r.height / 2 - 5, 12, 10);

            // The stations: inside the cabin if they fit, else in front of it; the substation beside it.
            string BlockNow(Def d) => d.BlockFor(Levels.TryGetValue(d.Kind, out int lv) ? lv : 0);
            foreach (Def d in Defs.OrderByDescending(d => Block.GetBlockValue(BlockNow(d)).Block?.isMultiBlock == true ? Block.GetBlockValue(BlockNow(d)).Block.multiBlockPos.Length : 1))
            {
                BlockValue bv = Block.GetBlockValue(BlockNow(d));
                if (bv.isair) { Log.Warning("[Attrition] Extraction: no block " + BlockNow(d)); continue; }
                bool inside = d.Kind != Substation;
                if (!Spot(w, bv, level, inside, out Vector3i at, out int rot) && !(inside && Spot(w, bv, level, false, out at, out rot)))
                {
                    Log.Warning($"[Attrition] Extraction: no room in the workshop for the {d.Kind}");
                    continue;
                }
                bv.rotation = (byte)rot;
                w.SetBlockRPC(at, bv);
                Placed[d.Kind] = (at, rot);
                Log.Out($"[Attrition] Extraction: workshop {d.Kind} at {at} turned {rot}");
            }
            foreach (Def d in Defs) GiveTools(w, d.Kind, Levels.TryGetValue(d.Kind, out int l) ? l : 0);
        }

        private static Prefab CabinPiece(out int yOffset)
        {
            yOffset = 0;
            var pf = new Prefab();
            if (!pf.Load(Cabin)) { Log.Warning("[Attrition] Extraction: can't load " + Cabin); return null; }
            Vector3i s = pf.size;
            int gy = -pf.yOffset;
            yOffset = pf.yOffset;
            // The biggest connected group of columns standing 4+ blocks above the ground: the cabin itself.
            var tall = new bool[s.x, s.z];
            for (int x = 0; x < s.x; x++)
                for (int z = 0; z < s.z; z++)
                {
                    int n = 0;
                    for (int y = gy + 1; y < s.y; y++) { BlockValue b = pf.GetBlock(x, y, z); if (!b.isair && !b.Block.shape.IsTerrain() && !(b.Block is BlockPlant)) n++; }
                    tall[x, z] = n >= 4;
                }
            var seen = new bool[s.x, s.z];
            RectInt best = default; int bestN = 0;
            for (int x = 0; x < s.x; x++)
                for (int z = 0; z < s.z; z++)
                {
                    if (!tall[x, z] || seen[x, z]) continue;
                    var q = new Queue<Vector2Int>(); q.Enqueue(new Vector2Int(x, z)); seen[x, z] = true;
                    int x0 = x, x1 = x, z0 = z, z1 = z, n = 0;
                    while (q.Count > 0)
                    {
                        Vector2Int p = q.Dequeue(); n++;
                        x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x); z0 = Mathf.Min(z0, p.y); z1 = Mathf.Max(z1, p.y);
                        for (int dx = -1; dx <= 1; dx++)
                            for (int dz = -1; dz <= 1; dz++)
                            {
                                int nx = p.x + dx, nz = p.y + dz;
                                if (nx < 0 || nz < 0 || nx >= s.x || nz >= s.z || seen[nx, nz] || !tall[nx, nz]) continue;
                                seen[nx, nz] = true; q.Enqueue(new Vector2Int(nx, nz));
                            }
                    }
                    if (n > bestN) { bestN = n; best = new RectInt(x0, z0, x1 - x0 + 1, z1 - z0 + 1); }
                }
            if (bestN == 0) return null;
            RectInt crop = new RectInt(Mathf.Max(0, best.x - 2), Mathf.Max(0, best.y - 2), 0, 0);
            crop.width = Mathf.Min(s.x, best.xMax + 2) - crop.x; crop.height = Mathf.Min(s.z, best.yMax + 2) - crop.y;

            var piece = new Prefab(new Vector3i(crop.width, s.y, crop.height)) { yOffset = pf.yOffset };
            for (int x = 0; x < crop.width; x++)
                for (int z = 0; z < crop.height; z++)
                {
                    int ox = x + crop.x, oz = z + crop.y;
                    // the first free cell above the ground or floor here, and whether there's a roof over it
                    int floor = -1;
                    for (int y = gy + 1; y < s.y - 2; y++) if (Free(pf.GetBlock(ox, y, oz)) && !Free(pf.GetBlock(ox, y - 1, oz))) { floor = y; break; }
                    bool roof = false;
                    if (floor > 0) for (int y = floor + 2; y < Mathf.Min(s.y, floor + 9) && !roof; y++) roof = !Free(pf.GetBlock(ox, y, oz));
                    for (int y = 0; y < s.y; y++)
                    {
                        BlockValue b = pf.GetBlock(ox, y, oz);
                        string bn = b.isair ? "" : b.Block.GetBlockName() ?? "";
                        bool door = bn.IndexOf("door", StringComparison.OrdinalIgnoreCase) >= 0 || bn.IndexOf("hatch", StringComparison.OrdinalIgnoreCase) >= 0;
                        bool loot = !door && (b.Block is BlockCompositeTileEntity || bn.Contains("LootHelper") || b.Block is BlockSleeper || b.Block is BlockSpawnEntity);
                        bool furniture = roof && y >= floor && y <= floor + 2 && b.Block.shape is BlockShapeModelEntity && !door && !b.ischild;
                        if (b.ischild && roof && y >= floor && y <= floor + 2) furniture = true;
                        if (loot || furniture) b = BlockValue.Air;
                        piece.SetBlock(x, y, z, b);
                        piece.SetDensity(x, y, z, pf.GetDensity(ox, y, oz));
                        piece.SetTexture(x, y, z, pf.GetTexture(ox, y, oz));
                    }
                }
            return piece;
        }

        private static bool Free(BlockValue b) => b.isair || b.Block is BlockPlant;

        /// <summary>A whole block to stand a station on (a dedicated server has no meshes to tell, so by shape name): ground, or a cube, not a plate, half block or furniture.</summary>
        private static bool FullBlock(BlockValue b)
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

        /// <summary>A place for a station: its whole footprint free with floor under it, inside the cabin (under a roof, its back to a wall) or out in the workshop strip.</summary>
        private static bool Spot(World w, BlockValue bv, int level, bool inside, out Vector3i at, out int rot)
        {
            at = Vector3i.zero; rot = 0;
            Block b = bv.Block;
            RectInt area = inside ? CabinRect : Extraction.Workshop;
            float best = float.MaxValue;
            Vector2 mid = inside ? CabinRect.center : new Vector2(CabinRect.xMax + 4, CabinRect.center.y);
            Vector3i[] dirs = { new Vector3i(0, 0, -1), new Vector3i(-1, 0, 0), new Vector3i(0, 0, 1), new Vector3i(1, 0, 0) }; // facing, by rotation
            for (int x = area.xMin + 1; x < area.xMax - 1; x++)
                for (int z = area.yMin + 1; z < area.yMax - 1; z++)
                    for (int y = level + 1; y <= level + (inside ? 4 : 1); y++)
                        for (int r = 0; r < 4; r++)
                        {
                            var cells = new List<Vector3i> { new Vector3i(x, y, z) };
                            if (b.isMultiBlock)
                                for (int i = 0; i < b.multiBlockPos.Length; i++) cells.Add(new Vector3i(x, y, z) + b.multiBlockPos.Get(i, bv.type, r));
                            bool ok = true; int wallBehind = 0, openFront = 0;
                            foreach (Vector3i c in cells.Distinct())
                            {
                                if (!w.GetBlock(c).isair || !w.GetBlock(c + Vector3i.up).isair) { ok = false; break; }
                                if (!inside && (c.x < Extraction.Workshop.xMin || c.x >= Extraction.Workshop.xMax || c.z < Extraction.Workshop.yMin || c.z >= Extraction.Workshop.yMax || CabinRect.Contains(new Vector2Int(c.x, c.z)) && c.x >= CabinRect.xMin - 1)) { ok = false; break; }
                                if (c.y == y) { BlockValue under = w.GetBlock(c + Vector3i.down); if (!FullBlock(under)) { ok = false; break; } }
                                if (inside)
                                {
                                    bool roof = false;
                                    for (int up = 2; up <= 7 && !roof; up++) roof = !w.GetBlock(c + new Vector3i(0, up, 0)).isair;
                                    if (!roof) { ok = false; break; }
                                }
                                if (!w.GetBlock(c - dirs[r]).isair) wallBehind++;
                                if (w.GetBlock(c + dirs[r]).isair && w.GetBlock(c + dirs[r] + Vector3i.up).isair) openFront++;
                            }
                            if (!ok || openFront == 0) continue;
                            // stations already placed: keep a cell clear round them
                            if (Placed.Values.Any(p => Mathf.Abs(p.at.x - x) < 3 + (b.isMultiBlock ? 1 : 0) && Mathf.Abs(p.at.z - z) < 3 && Mathf.Abs(p.at.y - y) < 3)) continue;
                            float score = Vector2.Distance(new Vector2(x, z), mid) * (inside ? 0.3f : 1f) - wallBehind * 3f - openFront + (y - level) * 0.5f;
                            if (score < best) { best = score; at = new Vector3i(x, y, z); rot = r; }
                        }
            return best < float.MaxValue;
        }

        /// <summary>Server: the tools a station's level comes with (the grill and pot in the kitchen, the anvil in the forge...), put in their slots.</summary>
        private static void GiveTools(World w, string kind, int level)
        {
            Def d = DefOf(kind);
            if (d == null || level <= 0 || !Placed.TryGetValue(kind, out var pl)) return;
            if (!(w.GetTileEntity(pl.at) is TileEntityWorkstation te) || te.Tools == null) return;
            if (Appliances.Get(w.GetBlock(pl.at).Block).Tools != null) return; // the electric stove: pot and grill built in
            string[] names = d.Tools[level - 1];
            ItemStack[] tools = ItemStack.Clone(te.Tools);
            bool changed = false;
            for (int i = 0; i < names.Length && i < tools.Length; i++)
            {
                if (string.IsNullOrEmpty(names[i]) || !tools[i].IsEmpty()) continue;
                ItemValue iv = ItemClass.GetItem(names[i].Trim());
                if (iv.type == 0) continue;
                tools[i] = new ItemStack(iv, 1); changed = true;
            }
            if (changed) te.Tools = tools;
        }

        // ------------------------------------------------------------ changing the station's block

        private static readonly Dictionary<Vector3i, List<ItemStack>> carry = new Dictionary<Vector3i, List<ItemStack>>();

        /// <summary>
        /// Server: a station whose level has its own block (the grill that becomes the electric stove, the forge that
        /// becomes the electric forge) is swapped for it, turned the same way. What was in it goes into the new one
        /// where it fits (output, input, queue, tools), the rest is dropped beside it. Waits while someone has it open.
        /// </summary>
        public static void Swap(World w)
        {
            if (!Built) return;
            foreach (Def d in Defs)
            {
                if (!Placed.TryGetValue(d.Kind, out var pl) || w.GetChunkFromWorldPos(pl.at) == null) continue;
                BlockValue cur = w.GetBlock(pl.at);
                string want = d.BlockFor(Levels.TryGetValue(d.Kind, out int l) ? l : 0);
                string have = cur.Block?.GetBlockName();
                if (have == want || (!cur.isair && !d.Has(have))) continue;
                BlockValue nb = Block.GetBlockValue(want);
                if (nb.isair) continue;
                var te = w.GetTileEntity(pl.at) as TileEntityWorkstation;
                if (te != null && te.IsUserAccessing()) continue;

                var items = new List<ItemStack>();
                RecipeQueueItem[] queue = null;
                if (te != null)
                {
                    bool builtInTools = Appliances.Get(nb.Block).Tools != null; // the stove has the pot and grill built in: its given tools go
                    foreach (var arr in new[] { te.Output, te.Input, te.Fuel, builtInTools ? null : te.Tools })
                        if (arr != null) foreach (ItemStack st in arr) if (st != null && !st.IsEmpty()) items.Add(st.Clone());
                    if (te.hasRecipeInQueue()) queue = te.Queue;
                }
                nb.rotation = (byte)pl.rot;
                w.SetBlockRPC(pl.at, nb);
                Log.Out($"[Attrition] Extraction: workshop {d.Kind} is now {want}");
                if (items.Count > 0) carry[pl.at] = items;
                if (queue != null && w.GetTileEntity(pl.at) is TileEntityWorkstation nt && nt.Queue != null && nt.Queue.Length == queue.Length) { nt.Queue = queue; nt.setModified(); }
            }
            foreach (Vector3i at in carry.Keys.ToList())
            {
                if (!(w.GetTileEntity(at) is TileEntityWorkstation nt)) continue;
                List<ItemStack> left = carry[at];
                carry.Remove(at);
                ItemStack[] output = nt.Output != null ? ItemStack.Clone(nt.Output) : new ItemStack[0];
                ItemStack[] tools = nt.Tools != null ? ItemStack.Clone(nt.Tools) : new ItemStack[0];
                ItemStack[] input = nt.Input != null ? ItemStack.Clone(nt.Input) : new ItemStack[0];
                int rawSlots = input.Length - (nt.materialNames?.Length ?? 0);
                foreach (ItemStack st in left.ToList())
                {
                    ItemClass ic = st.itemValue.ItemClass;
                    bool tool = ic != null && ic.GetItemName().StartsWith("tool"); // bellows, anvil, crucible...
                    ItemStack[] into = tool ? tools : output;
                    int n = tool ? tools.Length : output.Length;
                    for (int i = 0; i < n; i++) if (into[i].IsEmpty()) { into[i] = st; left.Remove(st); break; }
                }
                foreach (ItemStack st in left.ToList()) // raw ore the forge hadn't melted yet
                    for (int i = 0; i < rawSlots; i++) if (input[i].IsEmpty()) { input[i] = st; left.Remove(st); break; }
                if (nt.Output != null) nt.Output = output;
                if (nt.Tools != null && nt.Tools.Length > 0) nt.Tools = tools;
                if (nt.Input != null) nt.Input = input;
                foreach (ItemStack st in left)
                    GameManager.Instance.ItemDropServer(st, at.ToVector3() + new Vector3(0.5f, 1.5f, 0.5f), Vector3.zero, -1, 3600f);
                nt.setModified();
            }
        }

        /// <summary>Admin: atraid workshop [rebuild | level &lt;kind&gt; &lt;n&gt;].</summary>
        public static string Admin(World w, List<string> a)
        {
            Ensure();
            if (a.Count >= 2 && a[1] == "rebuild") { Built = false; Placed.Clear(); TryBuild(w); return Built ? "workshop built again" : "workshop: the camp isn't built or its ground isn't loaded yet"; }
            if (a.Count >= 4 && a[1] == "level" && DefOf(a[2]) is Def d && int.TryParse(a[3], out int n))
            {
                Levels[d.Kind] = Mathf.Clamp(n, 0, d.Max);
                if (Handed.TryGetValue(d.Kind, out var h)) h.Clear();
                Swap(w);
                for (int l = 1; l <= Levels[d.Kind]; l++) GiveTools(w, d.Kind, l);
                Extraction.SaveNow(); Power(w); Push();
                return $"{d.Kind} is now level {Levels[d.Kind]} ({d.Name(Levels[d.Kind])})";
            }
            var lines = new List<string> { $"workshop built {Built}, cabin {CabinRect}, power {Draw} of {Output} W, electric running: {string.Join(" ", ElectricRunning)}" };
            foreach (Def x in Defs)
                lines.Add($"  {x.Kind}: level {(Levels.TryGetValue(x.Kind, out int l) ? l : 0)} of {x.Max}" + (Placed.TryGetValue(x.Kind, out var pl) ? $" at {pl.at}" : " (not placed)"));
            lines.Add($"  wireless: {wireless.Count} things, {wireless.Count(kv => kv.Value)} powered");
            lines.Add("atraid workshop rebuild | atraid workshop level <" + string.Join("|", Defs.Select(x => x.Kind)) + "> <n>");
            return string.Join("\n", lines);
        }

        // ------------------------------------------------------------ handing in

        /// <summary>Server: a player hands in materials toward a station's next level.</summary>
        public static void HandIn(World w, EntityPlayer p, string kind, List<(string item, int n)> gave)
        {
            Def d = DefOf(kind);
            if (d == null || p == null || !Extraction.InCamp(p.position)) return;
            int lvl = Levels.TryGetValue(kind, out int l) ? l : 0;
            if (lvl >= d.Max) return;
            if (Locked(d, lvl) != null) return;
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
            Log.Out($"[Attrition] Extraction: {p.EntityName} handed in {string.Join(", ", took)} for the {kind}");
            if (cost.All(c => (h.TryGetValue(c.item, out int v) ? v : 0) >= c.n))
            {
                Levels[kind] = lvl + 1;
                h.Clear();
                Swap(w);
                GiveTools(w, kind, lvl + 1);
                string msg = lvl == 0
                    ? string.Format(Loc.Get("attritionCampRepaired", "[60ff60]Camp:[-] {0} repaired the {1}."), p.EntityName, d.Name(1))
                    : string.Format(Loc.Get("attritionCampUpgraded", "[60ff60]Camp:[-] {0} upgraded it to {1}."), p.EntityName, d.Name(lvl + 1));
                Team.Chat(w.Players.list.Cast<EntityPlayer>(), msg);
                Log.Out($"[Attrition] Extraction: the {kind} is now level {lvl + 1}");
            }
            Extraction.SaveNow();
            Power(w);
            Push();
        }

        /// <summary>Why the next level can't be worked on yet, or null.</summary>
        private static string Locked(Def d, int lvl)
        {
            if (lvl < d.Max && d.Electric[lvl] && (!Levels.TryGetValue(Substation, out int s) || s <= 0))
                return Loc.Get("attritionCampNeedsPower", "The electric upgrade needs the substation repaired first.");
            return null;
        }

        // ------------------------------------------------------------ wireless power

        private static readonly Dictionary<PowerItem, bool> wireless = new Dictionary<PowerItem, bool>();
        private static float powerTick, pushTick;

        /// <summary>Server, every second: the substation's output goes first to electric stations, then to everything with power needs in the compound that isn't wired to something else, oldest first.</summary>
        private static void Power(World w)
        {
            Def sd = DefOf(Substation);
            int sl = Levels.TryGetValue(Substation, out int v) ? v : 0;
            int budget = sd != null && sl > 0 ? sd.Watts[Mathf.Min(sl, sd.Max) - 1] : 0;
            Output = budget;
            ElectricRunning.Clear();
            foreach (Def d in Defs)
            {
                int l = Levels.TryGetValue(d.Kind, out int x) ? x : 0;
                if (d.Kind == Substation || l <= 0 || !d.Electric[Mathf.Min(l, d.Max) - 1]) continue;
                if (budget >= ElectricDraw) { budget -= ElectricDraw; ElectricRunning.Add(d.Kind); }
            }
            if (PowerManager.HasInstance && Extraction.Walls.width > 0)
            {
                RectInt walls = Extraction.Walls;
                var seen = new HashSet<PowerItem>();
                foreach (PowerItem item in PowerManager.Instance.Circuits.ToList())
                {
                    if (item == null || item is PowerSource || item.Parent != null) continue;
                    if (!walls.Contains(new Vector2Int(item.Position.x, item.Position.z))) continue;
                    seen.Add(item);
                    ushort p = (ushort)Mathf.Clamp(budget, 0, ushort.MaxValue);
                    ushort before = p;
                    item.HandlePowerReceived(ref p);
                    budget -= before - p;
                    bool on = item.IsPowered;
                    if (!wireless.TryGetValue(item, out bool was) || was != on) { item.HandlePowerUpdate(on); wireless[item] = on; }
                }
                foreach (PowerItem gone in wireless.Keys.Where(k => !seen.Contains(k)).ToList()) wireless.Remove(gone);
            }
            Draw = Output - Mathf.Max(0, budget);
        }

        public static void ServerTick(World w, float dt)
        {
            if (!Extraction.On || !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            TryBuild(w);
            powerTick += dt;
            if (powerTick >= 1f)
            {
                powerTick = 0f;
                int o = Output, dr = Draw, er = ElectricRunning.Count;
                Swap(w);
                Power(w);
                pushTick += 1f;
                if (o != Output || dr != Draw || er != ElectricRunning.Count || pushTick >= 10f) { pushTick = 0f; Push(); }
            }
        }

        // ------------------------------------------------------------ what everyone is told

        public class KindView
        {
            public string Kind, Title, Next, Locked;
            public int Level, Max;
            public float Speed = 1f;
            public bool Electric, Running;
            public readonly List<(string item, int need, int have)> Items = new List<(string, int, int)>();
        }

        public class CampView
        {
            public readonly Dictionary<string, KindView> Kinds = new Dictionary<string, KindView>();
            public int Output, Draw;
        }

        public static CampView View = new CampView();
        public static bool Dirty;

        public static CampView Make()
        {
            Ensure();
            var v = new CampView { Output = Output, Draw = Draw };
            foreach (Def d in Defs)
            {
                int l = Mathf.Clamp(Levels.TryGetValue(d.Kind, out int x) ? x : 0, 0, d.Max);
                var k = new KindView
                {
                    Kind = d.Kind, Level = l, Max = d.Max, Title = d.Name(l), Next = l < d.Max ? d.Name(l + 1) : "",
                    Locked = Locked(d, l) ?? "", Speed = l > 0 ? d.Speed[l - 1] : 1f,
                    Electric = l > 0 && d.Electric[l - 1], Running = ElectricRunning.Contains(d.Kind),
                };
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
            if (!Extraction.On) return;
            CampView v = Make();
            if (!GameManager.IsDedicatedServer && to == null) { View = v; Dirty = true; }
            var pkg = NetPackageManager.GetPackage<NetPackageAttritionCamp>().Setup(v);
            if (to != null) to.SendPackage(pkg);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(pkg, _onlyClientsAttachedToAnEntity: true);
        }

        // ------------------------------------------------------------ the station blocks

        /// <summary>The station the local player last opened (to make crafting there faster).</summary>
        public static string OpenKind;
        public static Vector3 OpenAt;

        public static string ActivationText(Block b, BlockValue bv, string normal)
        {
            Def d = DefOfBlock(b);
            if (d == null || !Extraction.On) return normal;
            KindView k = View.Kinds.TryGetValue(d.Kind, out KindView kv) ? kv : null;
            int l = k?.Level ?? 0;
            if (l <= 0) return string.Format(Loc.Get("attritionCampBroken", "{0}\n[E] Repair"), d.Broken);
            string text = (k?.Title ?? d.Name(l)) + (normal.Contains("\n") ? normal.Substring(normal.IndexOf('\n')) : "");
            return l < d.Max ? text + "\n" + Loc.Get("attritionCampUpgradeHint", "Hold E: upgrade") : text;
        }

        public static BlockActivationCommand[] Commands(Block b, BlockActivationCommand[] normal)
        {
            Def d = DefOfBlock(b);
            if (d == null || !Extraction.On) return normal;
            var up = new BlockActivationCommand("attrition_upgrade", "wrench", true);
            if (Level(d.Kind) <= 0 || normal == null) return new[] { up };
            var list = normal.Where(c => c.text != "take").ToList();
            list.Add(up);
            return list.ToArray();
        }

        /// <summary>True when the press was ours (the upgrade window); false to let the station open as normal.</summary>
        public static bool Activated(Block b, string cmd, Vector3i pos, EntityPlayerLocal player)
        {
            Def d = DefOfBlock(b);
            if (d == null || !Extraction.On) return false;
            if (cmd == "attrition_upgrade" || Level(d.Kind) <= 0 || d.Kind == Substation)
            {
                XUiC_CampUpgrade.Kind = d.Kind;
                player.PlayerUI.windowManager.Open(XUiC_CampUpgrade.Group, true);
                return true;
            }
            OpenKind = d.Kind; OpenAt = pos.ToVector3();
            return false;
        }

        /// <summary>Client: how much faster the station the player is crafting at works.</summary>
        public static float SpeedHere(EntityPlayer p)
        {
            if (OpenKind == null || p == null || !Extraction.On || (p.position - OpenAt).sqrMagnitude > 64f) return 1f;
            if (!View.Kinds.TryGetValue(OpenKind, out KindView k) || k.Level <= 0) return 1f;
            if (k.Electric && !k.Running && k.Level > 1 && !(DefOf(OpenKind)?.ElectricBlock(DefOf(OpenKind).BlockFor(k.Level)) ?? false))
            {
                Def d = DefOf(OpenKind);
                return d != null && k.Level >= 2 ? d.Speed[k.Level - 2] : 1f; // no power: works like the level below
            }
            return k.Speed;
        }
    }

    public class BlockAttritionCampWorkstation : BlockWorkstation
    {
        public override string GetActivationText(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) =>
            CampWorkshop.ActivationText(this, _blockValue, base.GetActivationText(_world, _blockValue, _blockPos, _entityFocusing));
        public override BlockActivationCommand[] GetBlockActivationCommands(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) =>
            CampWorkshop.Commands(this, base.GetBlockActivationCommands(_world, _blockValue, _blockPos, _entityFocusing));
        public override bool OnBlockActivated(string _commandName, WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player) =>
            CampWorkshop.Activated(this, _commandName, _blockPos, _player) || base.OnBlockActivated(_commandName, _world, _blockPos, _blockValue, _player);
        public override bool OnBlockActivated(WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player) =>
            CampWorkshop.Activated(this, "open", _blockPos, _player) || base.OnBlockActivated(_world, _blockPos, _blockValue, _player);
    }

    public class BlockAttritionCampForge : BlockForge
    {
        public override string GetActivationText(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) =>
            CampWorkshop.ActivationText(this, _blockValue, base.GetActivationText(_world, _blockValue, _blockPos, _entityFocusing));
        public override BlockActivationCommand[] GetBlockActivationCommands(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) =>
            CampWorkshop.Commands(this, base.GetBlockActivationCommands(_world, _blockValue, _blockPos, _entityFocusing));
        public override bool OnBlockActivated(string _commandName, WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player) =>
            CampWorkshop.Activated(this, _commandName, _blockPos, _player) || base.OnBlockActivated(_commandName, _world, _blockPos, _blockValue, _player);
        public override bool OnBlockActivated(WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player) =>
            CampWorkshop.Activated(this, "open", _blockPos, _player) || base.OnBlockActivated(_world, _blockPos, _blockValue, _player);
    }

    public class BlockAttritionCampFire : BlockCampfire
    {
        public override string GetActivationText(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) =>
            CampWorkshop.ActivationText(this, _blockValue, base.GetActivationText(_world, _blockValue, _blockPos, _entityFocusing));
        public override BlockActivationCommand[] GetBlockActivationCommands(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) =>
            CampWorkshop.Commands(this, base.GetBlockActivationCommands(_world, _blockValue, _blockPos, _entityFocusing));
        public override bool OnBlockActivated(string _commandName, WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player) =>
            CampWorkshop.Activated(this, _commandName, _blockPos, _player) || base.OnBlockActivated(_commandName, _world, _blockPos, _blockValue, _player);
        public override bool OnBlockActivated(WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player) =>
            CampWorkshop.Activated(this, "open", _blockPos, _player) || base.OnBlockActivated(_world, _blockPos, _blockValue, _player);
    }

    /// <summary>The substation: no power wiring of its own; the camp's wireless power comes from it (CampWorkshop.Power).</summary>
    public class BlockAttritionCampSubstation : Block
    {
        public override string GetActivationText(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing)
        {
            string t = CampWorkshop.ActivationText(this, _blockValue, GetLocalizedBlockName());
            if (CampWorkshop.Level(CampWorkshop.Substation) > 0)
                t += "\n" + string.Format(Loc.Get("attritionCampPowerLine", "{0} W of {1} W in use"), CampWorkshop.View.Draw, CampWorkshop.View.Output);
            return t;
        }
        public override bool HasBlockActivationCommands(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) => true;
        public override BlockActivationCommand[] GetBlockActivationCommands(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) =>
            new[] { new BlockActivationCommand("attrition_upgrade", "wrench", true) };
        public override bool OnBlockActivated(string _commandName, WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player) =>
            CampWorkshop.Activated(this, "attrition_upgrade", _blockPos, _player);
        public override bool OnBlockActivated(WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player) =>
            CampWorkshop.Activated(this, "attrition_upgrade", _blockPos, _player);
    }

    /// <summary>Upgraded camp stations craft faster.</summary>
    [HarmonyPatch(typeof(XUiM_Recipes), nameof(XUiM_Recipes.GetRecipeCraftTime))]
    public static class Patch_CampCraftTime
    {
        public static void Postfix(XUi xui, ref float __result)
        {
            float s = CampWorkshop.SpeedHere(xui?.playerUI?.entityPlayer);
            if (s < 1f) __result *= s;
        }
    }

    /// <summary>
    /// Electric stations. The electric stove, forge and chemistry station have no fuel: they run while the substation
    /// has power for them and stand still without it (their clock is held, as for the mod's own appliances). An
    /// electric level that keeps its fuelled station needs no fuel while powered.
    /// </summary>
    [HarmonyPatch(typeof(TileEntityWorkstation), nameof(TileEntityWorkstation.UpdateTick))]
    public static class Patch_CampElectricFuel
    {
        public static void Prefix(TileEntityWorkstation __instance, World world)
        {
            if (!Extraction.On || world == null) return;
            Block b = world.GetBlock(__instance.ToWorldPos()).Block;
            CampWorkshop.Def d = CampWorkshop.DefOfBlock(b);
            if (d == null) return;
            bool on = CampWorkshop.ElectricRunning.Contains(d.Kind);
            if (d.ElectricBlock(b.GetBlockName()))
            {
                bool working = on && Appliances.HasWork(__instance);
                if (working != __instance.isBurning) __instance.IsBurning = working;
                if (!on) __instance.lastTickTime = GameTimer.Instance.ticks;
                return;
            }
            if (!on) return;
            if (__instance.currentBurnTimeLeft < 30f) __instance.currentBurnTimeLeft = 30f;
            if (__instance.hasRecipeInQueue() || !__instance.InputIsEmpty()) __instance.isBurning = true;
        }
    }

    /// <summary>With the window open the window crafts the queue: halt it while an electric station has no power.</summary>
    [HarmonyPatch(typeof(XUiC_WorkstationWindowGroup), nameof(XUiC_WorkstationWindowGroup.Update))]
    public static class Patch_CampElectricWindow
    {
        public static void Postfix(XUiC_WorkstationWindowGroup __instance)
        {
            TileEntityWorkstation te = __instance.WorkstationData?.TileEntity;
            World w = GameManager.Instance?.World;
            if (!Extraction.On || te == null || w == null || __instance.craftingQueue == null) return;
            Block b = w.GetBlock(te.ToWorldPos()).Block;
            CampWorkshop.Def d = CampWorkshop.DefOfBlock(b);
            if (d == null || !d.ElectricBlock(b.GetBlockName()) || CampWorkshop.ElectricRunning.Contains(d.Kind)) return;
            if (__instance.craftingQueue.IsCrafting()) __instance.craftingQueue.HaltCrafting();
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
            if (!string.IsNullOrEmpty(k.Locked)) { note = k.Locked; RefreshBindingsSelfAndChildren(); return; }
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
                    string speed = k.Level > 0 && k.Speed < 1f ? string.Format(Loc.Get("attritionCampFaster", ", crafts {0}% faster"), Mathf.RoundToInt((1f - k.Speed) * 100f)) : "";
                    string elec = k.Electric ? (k.Running ? Loc.Get("attritionCampPowered", ", powered: no fuel needed") : Loc.Get("attritionCampUnpowered", ", [ff8040]no power: stopped until the substation has power for it[-]")) : "";
                    _value = k.Kind == CampWorkshop.Substation
                        ? string.Format(Loc.Get("attritionCampSubLine", "Level {0} of {1}. Gives {2} W, {3} W in use. Powers everything in the camp, no wires."), k.Level, k.Max, CampWorkshop.View.Output, CampWorkshop.View.Draw)
                        : string.Format(Loc.Get("attritionCampLevelLine", "Level {0} of {1}"), k.Level, k.Max) + speed + elec;
                    return true;
                case "next":
                    _value = k == null ? "" : k.Level >= k.Max ? Loc.Get("attritionCampMaxed", "Fully upgraded.")
                        : string.Format(k.Level == 0 ? Loc.Get("attritionCampRepairTo", "To repair it ({0}) the camp needs:") : Loc.Get("attritionCampUpgradeTo", "Next: {0}. The camp needs:"), k.Next);
                    return true;
                case "items":
                    if (k == null || p == null) { _value = ""; return true; }
                    _value = string.Join("\n", k.Items.Select(it =>
                    {
                        ItemValue iv = ItemClass.GetItem(it.item);
                        string name = iv.ItemClass?.GetLocalizedItemName() ?? it.item;
                        string col = it.have >= it.need ? "80ff80" : "ffffff";
                        return string.Format(Loc.Get("attritionCampItemLine", "[{0}]{1}: {2} / {3}[-]   (you carry {4})"), col, name, it.have, it.need, Have(p, iv));
                    }));
                    return true;
                case "note": _value = !string.IsNullOrEmpty(note) ? note : k?.Locked ?? ""; return true;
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

    /// <summary>Player to server: materials handed in at a camp station.</summary>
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

    /// <summary>Server to players: the workshop's levels, what the next ones need, and the power.</summary>
    [Preserve]
    public class NetPackageAttritionCamp : NetPackage
    {
        private CampWorkshop.CampView v = new CampWorkshop.CampView();

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionCamp Setup(CampWorkshop.CampView view) { v = view; return this; }

        public override void read(PooledBinaryReader br)
        {
            v = new CampWorkshop.CampView { Output = br.ReadInt32(), Draw = br.ReadInt32() };
            int n = Mathf.Clamp(br.ReadInt32(), 0, 32);
            for (int i = 0; i < n; i++)
            {
                var k = new CampWorkshop.KindView
                {
                    Kind = br.ReadString(), Title = br.ReadString(), Next = br.ReadString(), Locked = br.ReadString(),
                    Level = br.ReadInt32(), Max = br.ReadInt32(), Speed = br.ReadSingle(), Electric = br.ReadBoolean(), Running = br.ReadBoolean(),
                };
                int m = Mathf.Clamp(br.ReadInt32(), 0, 32);
                for (int j = 0; j < m; j++) k.Items.Add((br.ReadString(), br.ReadInt32(), br.ReadInt32()));
                v.Kinds[k.Kind] = k;
            }
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            BinaryWriter w = bw;
            w.Write(v.Output); w.Write(v.Draw);
            w.Write(v.Kinds.Count);
            foreach (var k in v.Kinds.Values)
            {
                w.Write(k.Kind ?? ""); w.Write(k.Title ?? ""); w.Write(k.Next ?? ""); w.Write(k.Locked ?? "");
                w.Write(k.Level); w.Write(k.Max); w.Write(k.Speed); w.Write(k.Electric); w.Write(k.Running);
                w.Write(k.Items.Count);
                foreach (var it in k.Items) { w.Write(it.item ?? ""); w.Write(it.need); w.Write(it.have); }
            }
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            CampWorkshop.View = v; CampWorkshop.Dirty = true;
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
            {
                CampWorkshop.ElectricRunning.Clear();
                foreach (var k in v.Kinds.Values) if (k.Running) CampWorkshop.ElectricRunning.Add(k.Kind);
            }
        }
    }
}
