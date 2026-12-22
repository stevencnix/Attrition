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
    /// Extraction camp's utilities, in the strip beside the build yard: the game's own substation (its building and
    /// transformer yard, cut from the vanilla POI) and a water tower. Both stand broken at first. Players repair and
    /// upgrade them by handing in materials (shared by the whole server, saved with the camp) at the substation's
    /// electrical box and at the tap at the foot of the tower.
    /// * The substation powers everything in the compound that uses power, with no wires (more watts each level).
    /// * The water tower fills with water over time: murky once repaired, then clean, then a bigger tank that refills faster.
    ///   At its tap players drink or fill their empty jars.
    /// Costs, names and numbers are in camp_upgrades.xml.
    /// </summary>
    public static class CampWorkshop
    {
        public const string Substation = "substation", WaterTower = "watertower";
        public const int LayoutVersion = 5; // 1: cabin and workbenches; 2: substation and water tower; 3: their lots flattened (they floated); 4: lots kept, sloped down to the camp; 5: smooth slopes

        public class Def
        {
            public string Kind, Prefab, Block, Swap, Broken;
            public readonly List<string> Names = new List<string>();          // per level, from 1
            public readonly List<int> Watts = new List<int>();                // substation output per level
            public readonly List<bool> Clean = new List<bool>();              // water tower: clean water at this level
            public readonly List<int> Capacity = new List<int>();             // water tower: jars it holds
            public readonly List<float> Refill = new List<float>();           // water tower: jars an in-game hour
            public readonly List<List<(string item, int n)>> Costs = new List<List<(string, int)>>();
            public bool Module;                                               // a base module the players build a room for (CampBase)
            public readonly List<float> Value = new List<float>(), Value2 = new List<float>(); // a module's numbers per level
            public readonly List<CampBase.Need> Needs = new List<CampBase.Need>(); // what each level asks of its room
            public readonly List<HashSet<string>> Fir = new List<HashSet<string>>(); // per level: items that must be found in raid
            public int Max => Names.Count;
            public string Name(int level) => level <= 0 ? Broken : Names[Mathf.Min(level, Max) - 1];
        }

        public static readonly List<Def> Defs = new List<Def>();

        // Server state (saved).
        public static readonly Dictionary<string, int> Levels = new Dictionary<string, int>();
        public static readonly Dictionary<string, Dictionary<string, int>> Handed = new Dictionary<string, Dictionary<string, int>>();
        public static readonly Dictionary<string, (Vector3i at, int rot)> Placed = new Dictionary<string, (Vector3i, int)>();
        public static bool Built;
        public static RectInt CabinRect; // an old world's workshop cabin, still to take away
        public static float Water;       // jars of water in the tower

        // Power (server works it out, everyone is told).
        public static int Output, Draw;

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
                if (root == null) { Log.Warning("[Attrition] Extraction: camp_upgrades.xml is missing; the camp's utilities can't be repaired"); return; }
                CampBase.LoadGroups(root);
                foreach (XElement s in root.Elements("site").Concat(root.Elements("module")))
                {
                    var d = new Def
                    {
                        Kind = (string)s.Attribute("kind"), Prefab = (string)s.Attribute("prefab"), Block = (string)s.Attribute("block"),
                        Swap = (string)s.Attribute("swap"), Broken = (string)s.Attribute("broken") ?? "Broken", Module = s.Name.LocalName == "module",
                    };
                    foreach (XElement l in s.Elements("level"))
                    {
                        d.Names.Add((string)l.Attribute("name") ?? d.Kind);
                        d.Watts.Add(int.TryParse((string)l.Attribute("watts") ?? "0", out int wt) ? wt : 0);
                        d.Clean.Add((string)l.Attribute("water") == "clean");
                        d.Capacity.Add(int.TryParse((string)l.Attribute("capacity") ?? "0", out int cap) ? cap : 0);
                        d.Refill.Add(float.TryParse((string)l.Attribute("refill") ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture, out float rf) ? rf : 0f);
                        d.Value.Add(float.TryParse((string)l.Attribute("value") ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture, out float v1) ? v1 : 0f);
                        d.Value2.Add(float.TryParse((string)l.Attribute("value2") ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture, out float v2) ? v2 : 0f);
                        d.Needs.Add(CampBase.ParseNeed(l));
                        var cost = new List<(string, int)>();
                        d.Fir.Add(new HashSet<string>(l.Elements("cost").Where(c => (string)c.Attribute("fir") == "true").Select(c => (string)c.Attribute("item"))));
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
            Levels.Clear(); Handed.Clear(); Placed.Clear(); Built = false; CabinRect = default; Water = 0f;
            Output = Draw = 0; wireless.Clear(); lastHour = -1f; CampBase.Clear(); RaidLoot.Clear(); RaidCamp.Looks = 0;
            View = new CampView(); Dirty = true;
        }

        public static void Load(XElement camp)
        {
            Clear();
            if (camp == null) return;
            XElement ws = camp.Element("workshop");
            if (ws == null) return;
            Built = (string)ws.Attribute("built") == "true";
            if (((int?)ws.Attribute("v") ?? 1) < LayoutVersion) Built = false; // the old cabin and workbenches: cleared, and the utilities built
            RaidCamp.Looks = (int?)ws.Attribute("looks") ?? 0;
            RaidLoot.Load(ws);
            Water = float.TryParse((string)ws.Attribute("water") ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture, out float wv) ? wv : 0f;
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
            var ws = new XElement("workshop", new XAttribute("built", Built ? "true" : "false"), new XAttribute("v", Built ? LayoutVersion : 1), new XAttribute("looks", RaidCamp.Looks),
                new XAttribute("water", Water.ToString("0.##", CultureInfo.InvariantCulture)),
                new XAttribute("cabin", $"{CabinRect.x},{CabinRect.y},{CabinRect.width},{CabinRect.height}"));
            foreach (Def d in Defs)
            {
                var s = new XElement("station", new XAttribute("kind", d.Kind), new XAttribute("level", Levels.TryGetValue(d.Kind, out int l) ? l : 0));
                if (Placed.TryGetValue(d.Kind, out var pl)) { s.Add(new XAttribute("at", $"{pl.at.x},{pl.at.y},{pl.at.z}")); s.Add(new XAttribute("rot", pl.rot)); }
                if (Handed.TryGetValue(d.Kind, out var h)) foreach (var kv in h) s.Add(new XElement("gave", new XAttribute("item", kv.Key), new XAttribute("n", kv.Value)));
                ws.Add(s);
            }
            RaidLoot.Save(ws);
            return ws;
        }

        // ------------------------------------------------------------ building it

        /// <summary>Server: once the camp is built, the substation and water tower go up in the strip beside the build yard (once).</summary>
        public static void TryBuild(World w)
        {
            Ensure();
            if (Built || !Extraction.CampBuilt || Extraction.Workshop.width < 20 || Defs.Count == 0) return;
            RectInt r = Extraction.Workshop;
            RectInt all = CabinRect.width > 0 ? Union(r, CabinRect) : r;
            for (int cx = World.toChunkXZ(all.xMin - 4); cx <= World.toChunkXZ(all.xMax + 4); cx++)
                for (int cz = World.toChunkXZ(all.yMin - 4); cz <= World.toChunkXZ(all.yMax + 4); cz++)
                    if (!(w.GetChunkSync(cx, cz) is Chunk c) || c.NeedsDecoration) return;
            bool physics = GameManager.bPhysicsActive;
            GameManager.bPhysicsActive = false;
            try { Build(w); }
            catch (Exception e) { Log.Error("[Attrition] Extraction: building the camp's utilities: " + e); }
            finally
            {
                var si = new StabilityInitializer(w);
                var chunks = new List<Chunk>();
                for (int cx = World.toChunkXZ(all.xMin - 4); cx <= World.toChunkXZ(all.xMax + 4); cx++)
                    for (int cz = World.toChunkXZ(all.yMin - 4); cz <= World.toChunkXZ(all.yMax + 4); cz++)
                        if (w.GetChunkSync(cx, cz) is Chunk c) chunks.Add(c);
                foreach (Chunk c in chunks) c.ResetStability();
                foreach (Chunk c in chunks) si.DistributeStability(c);
                GameManager.bPhysicsActive = physics;
            }
            Built = true;
            Extraction.SaveNow();
            Push();
        }

        private static RectInt Union(RectInt a, RectInt b)
        {
            int x0 = Mathf.Min(a.xMin, b.xMin), z0 = Mathf.Min(a.yMin, b.yMin);
            return new RectInt(x0, z0, Mathf.Max(a.xMax, b.xMax) - x0, Mathf.Max(a.yMax, b.yMax) - z0);
        }

        private static void Build(World w)
        {
            GameManager gm = GameManager.Instance;
            RectInt r = Extraction.Workshop;
            int level = Extraction.Level;

            // Clear the strip: an older version's cabin and workbenches, anything left standing. Nobody can build here.
            if (CabinRect.width > 0) RemoveCabin(w, level);
            var clear = new List<BlockChangeInfo>();
            BlockValue dirt = Block.GetBlockValue("terrDirt"), grass = Block.GetBlockValue("terrForestGround");
            if (grass.isair) grass = dirt;
            for (int x = r.xMin; x < r.xMax; x++)
                for (int z = r.yMin; z < r.yMax; z++)
                {
                    for (int y = level + 1; y <= level + 30; y++)
                    {
                        BlockValue b = w.GetBlock(x, y, z);
                        if (!b.isair && !b.ischild) clear.Add(new BlockChangeInfo(new Vector3i(x, y, z), BlockValue.Air, MarchingCubes.DensityAir));
                    }
                    for (int y = level - 3; y <= level; y++) // the camp's own ground under it, whole
                    {
                        BlockValue b = w.GetBlock(x, y, z);
                        if (b.isair || !b.Block.shape.IsTerrain()) clear.Add(new BlockChangeInfo(new Vector3i(x, y, z), y == level ? grass : dirt, MarchingCubes.DensityTerrain));
                    }
                }
            var utilities = Placed.Where(kv => DefOf(kv.Key) is Def ud && !ud.Module).ToList(); // the base's own module cores stay
            foreach (var kv in utilities) clear.Add(new BlockChangeInfo(kv.Value.at, BlockValue.Air, MarchingCubes.DensityAir));
            if (clear.Count > 0) gm.SetBlocksRPC(clear);
            foreach (var kv in utilities) Placed.Remove(kv.Key);

            // The pieces: the substation at the back of the strip, the water tower in front (side by side if the strip is shallow).
            var pieces = new List<(Def d, Prefab p, Vector3i local)>();
            foreach (Def d in Defs.Where(x => !x.Module))
            {
                Prefab p = Cut(d.Prefab, d.Swap, d.Block, out Vector3i local);
                if (p == null) { Log.Warning($"[Attrition] Extraction: couldn't cut {d.Prefab} for the {d.Kind}"); continue; }
                pieces.Add((d, p, local));
            }
            const int Gap = 4;
            int depth = pieces.Sum(x => x.p.size.z) + Gap * (pieces.Count - 1);
            bool stacked = depth <= r.height;
            int along = r.yMax - Mathf.Clamp((r.height - depth) / 2, 0, SlopeRun * 3);
            int wide = pieces.Sum(x => x.p.size.x) + Gap * (pieces.Count - 1);
            int across = r.xMin + Mathf.Max(0, (r.width - wide) / 2);
            var lots = new List<(RectInt rect, int[,] top)>();
            foreach (var (d, p, local) in pieces)
            {
                int x0, z0;
                if (stacked) { x0 = r.xMin + (r.width - p.size.x) / 2; z0 = along - p.size.z; along = z0 - Gap; }
                else { x0 = across; z0 = r.yMax - Mathf.Clamp((r.height - p.size.z) / 2, 0, SlopeRun * 3) - p.size.z; across += p.size.x + Gap; }
                var origin = new Vector3i(x0, level + 1 + p.yOffset, z0);
                p.CopyIntoRPC(gm, origin, true);
                lots.Add((new RectInt(x0, z0, p.size.x, p.size.z), Tops(p, origin.y)));
                Log.Out($"[Attrition] Extraction: {d.Kind} ({d.Prefab}, {p.size.x} x {p.size.z}) put up at {origin}");

                Vector3i at;
                int rot = 0;
                if (local.x >= 0)
                {
                    at = origin + local;
                    rot = w.GetBlock(at).rotation;
                }
                else
                {
                    // no block of its own to take over: the tap (or box) goes on the ground at the foot of it
                    BlockValue bv = Block.GetBlockValue(d.Block);
                    if (bv.isair || !Spot(w, level, new RectInt(x0, z0, p.size.x, p.size.z), out at)) { Log.Warning($"[Attrition] Extraction: no room for the {d.Kind}'s {d.Block}"); continue; }
                    w.SetBlockRPC(at, bv);
                }
                Placed[d.Kind] = (at, rot);
                Log.Out($"[Attrition] Extraction: {d.Kind}'s {d.Block} at {at}");
            }
            Slopes(w, r, level, lots);
        }

        private const int SlopeRun = 3; // blocks out for each block down

        /// <summary>Where each column's ground is in a pasted piece (world y), or int.MinValue where it has none.</summary>
        private static int[,] Tops(Prefab p, int y0)
        {
            var t = new int[p.size.x, p.size.z];
            for (int x = 0; x < p.size.x; x++)
                for (int z = 0; z < p.size.z; z++)
                {
                    t[x, z] = int.MinValue;
                    for (int y = p.size.y - 1; y >= 0; y--)
                    {
                        BlockValue b = p.GetBlock(x, y, z);
                        if (!b.isair && b.Block.shape.IsTerrain()) { t[x, z] = y0 + y; break; }
                    }
                }
            return t;
        }

        /// <summary>
        /// The lots keep their own ground (the buildings stand on it), so they rise above the camp's: round each one the
        /// ground comes down in an easy, smooth slope, a block for every SlopeRun out, to the camp's (CampGround: part-solid
        /// at the surface, so it isn't steps of rock). Only in the strip, and only where nothing is built.
        /// </summary>
        private static void Slopes(World w, RectInt r, int level, List<(RectInt rect, int[,] top)> lots)
        {
            var changes = new List<BlockChangeInfo>();
            var gone = new List<BlockChangeInfo>();
            BlockValue dirt = Block.GetBlockValue("terrDirt");
            // the ground as it stands, lots and all: every drop in it (a lot's edge, a step in a prefab's own ground) gets a slope
            var top = new float[r.width, r.height];
            for (int x = 0; x < r.width; x++)
                for (int z = 0; z < r.height; z++) top[x, z] = CampGround.Surface(w, r.xMin + x, r.yMin + z, level + 20, level - 10);
            int reach = SlopeRun * 4, n = 0;
            for (int x = 0; x < r.width; x++)
                for (int z = 0; z < r.height; z++)
                {
                    float own = top[x, z];
                    float target = own;
                    for (int dx = -reach; dx <= reach; dx++)
                        for (int dz = -reach; dz <= reach; dz++)
                        {
                            int cx = x + dx, cz = z + dz;
                            if (cx < 0 || cz < 0 || cx >= r.width || cz >= r.height) continue;
                            float h = top[cx, cz];
                            if (h <= own) continue;
                            target = Mathf.Max(target, h - Mathf.Sqrt(dx * dx + dz * dz) / SlopeRun);
                        }
                    if (target <= own + 0.05f) continue;
                    int wx = r.xMin + x, wz = r.yMin + z;
                    int t = CampGround.Top(w, wx, wz, level + 20, level - 10);
                    BlockValue surface = w.GetBlock(wx, t, wz);
                    if (surface.isair || !surface.Block.shape.IsTerrain()) surface = dirt;
                    if (CampGround.Column(changes, gone, w, wx, wz, target, t - 1, Mathf.CeilToInt(target) + 3, surface, dirt)) n++;
                }
            if (gone.Count > 0) GameManager.Instance.SetBlocksRPC(gone);
            if (changes.Count > 0) GameManager.Instance.SetBlocksRPC(changes);
            Log.Out($"[Attrition] Extraction: {n} columns of slope round the camp utilities");
        }

        /// <summary>
        /// The built part of a vanilla POI: the biggest connected group of ground columns with something standing on them,
        /// and 2 blocks round it, with its loot, sleepers and spawners taken out. If swap names a block in it, the first one
        /// becomes our own block (turned the same way), and local is where; else local.x is -1.
        /// </summary>
        private static Prefab Cut(string name, string swap, string ours, out Vector3i local)
        {
            local = new Vector3i(-1, -1, -1);
            var pf = new Prefab();
            if (string.IsNullOrEmpty(name) || !pf.Load(name)) return null;
            Vector3i s = pf.size;
            int gy = -pf.yOffset;
            var built = new bool[s.x, s.z];
            for (int x = 0; x < s.x; x++)
                for (int z = 0; z < s.z; z++)
                    for (int y = gy + 1; y < s.y && !built[x, z]; y++)
                    {
                        BlockValue b = pf.GetBlock(x, y, z);
                        built[x, z] = !b.isair && !b.Block.shape.IsTerrain() && !(b.Block is BlockPlant) && !(b.Block is BlockModelTree);
                    }
            var seen = new bool[s.x, s.z];
            RectInt best = default; int bestN = 0;
            for (int x = 0; x < s.x; x++)
                for (int z = 0; z < s.z; z++)
                {
                    if (!built[x, z] || seen[x, z]) continue;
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
                                if (nx < 0 || nz < 0 || nx >= s.x || nz >= s.z || seen[nx, nz] || !built[nx, nz]) continue;
                                seen[nx, nz] = true; q.Enqueue(new Vector2Int(nx, nz));
                            }
                    }
                    if (n > bestN) { bestN = n; best = new RectInt(x0, z0, x1 - x0 + 1, z1 - z0 + 1); }
                }
            if (bestN == 0) return null;
            var crop = new RectInt(Mathf.Max(0, best.x - 2), Mathf.Max(0, best.y - 2), 0, 0);
            crop.width = Mathf.Min(s.x, best.xMax + 2) - crop.x; crop.height = Mathf.Min(s.z, best.yMax + 2) - crop.y;

            BlockValue mine = string.IsNullOrEmpty(ours) ? BlockValue.Air : Block.GetBlockValue(ours);
            var piece = new Prefab(new Vector3i(crop.width, s.y, crop.height)) { yOffset = pf.yOffset }; // its own ground, the buildings' foundation, kept
            for (int x = 0; x < crop.width; x++)
                for (int z = 0; z < crop.height; z++)
                    for (int y = 0; y < s.y; y++)
                    {
                        int ox = x + crop.x, oz = z + crop.y;
                        BlockValue b = pf.GetBlock(ox, y, oz);
                        string bn = b.isair ? "" : b.Block.GetBlockName() ?? "";
                        bool door = bn.IndexOf("door", StringComparison.OrdinalIgnoreCase) >= 0 || bn.IndexOf("hatch", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!door && (b.Block is BlockCompositeTileEntity || bn.Contains("LootHelper") || b.Block is BlockSleeper || b.Block is BlockSpawnEntity)) b = BlockValue.Air;
                        if (local.x < 0 && !b.ischild && !mine.isair && bn == swap)
                        {
                            BlockValue m = mine;
                            m.rotation = b.rotation;
                            b = m;
                            local = new Vector3i(x, y, z); // from the piece's corner, where it's pasted
                        }
                        piece.SetBlock(x, y, z, b);
                        piece.SetDensity(x, y, z, pf.GetDensity(ox, y, oz));
                        piece.SetTexture(x, y, z, pf.GetTexture(ox, y, oz));
                    }
            // trees and plants with nothing under them
            for (int x = 0; x < crop.width; x++)
                for (int z = 0; z < crop.height; z++)
                    for (int y = 1; y < s.y; y++)
                    {
                        BlockValue b = piece.GetBlock(x, y, z);
                        if (b.isair || b.ischild || !(b.Block is BlockModelTree || b.Block is BlockPlant)) continue;
                        if (piece.GetBlock(x, y - 1, z).isair) { piece.SetBlock(x, y, z, BlockValue.Air); piece.SetDensity(x, y, z, MarchingCubes.DensityAir); }
                    }
            return piece;
        }

        /// <summary>A free cell on whole ground in rect, nearest its middle, with room above it.</summary>
        private static bool Spot(World w, int level, RectInt rect, out Vector3i at)
        {
            at = Vector3i.zero;
            float best = float.MaxValue;
            for (int x = rect.xMin; x < rect.xMax; x++)
                for (int z = rect.yMin; z < rect.yMax; z++)
                    for (int y = level + 1; y <= level + 2; y++)
                    {
                        var c = new Vector3i(x, y, z);
                        if (!w.GetBlock(c).isair || !w.GetBlock(c + Vector3i.up).isair || !FullBlock(w.GetBlock(c + Vector3i.down))) continue;
                        int open = 0;
                        foreach (var d in new[] { Vector3i.forward, Vector3i.back, Vector3i.left, Vector3i.right })
                            if (w.GetBlock(c + d).isair && w.GetBlock(c + d + Vector3i.up).isair) open++;
                        if (open < 2) continue;
                        float score = Vector2.Distance(new Vector2(x, z), rect.center) + (y - level);
                        if (score < best) { best = score; at = c; }
                    }
            return best < float.MaxValue;
        }

        /// <summary>
        /// Server: takes away the cabin an older version stood the workshop in.
        /// Above the camp's ground it's cleared to air; its foundations below are filled with the ground beside it.
        /// </summary>
        private static void RemoveCabin(World w, int level)
        {
            RectInt cr = CabinRect;
            var changes = new List<BlockChangeInfo>();
            for (int x = cr.xMin - 1; x <= cr.xMax; x++)
                for (int z = cr.yMin - 1; z <= cr.yMax; z++)
                {
                    for (int y = level + 1; y <= level + 24; y++)
                        if (!w.GetBlock(x, y, z).isair) changes.Add(new BlockChangeInfo(new Vector3i(x, y, z), BlockValue.Air, MarchingCubes.DensityAir));
                    for (int y = level - 4; y <= level; y++)
                    {
                        BlockValue here = w.GetBlock(x, y, z);
                        if (!here.isair && here.Block.shape.IsTerrain()) continue;
                        BlockValue ground = w.GetBlock(cr.xMin - 3, y, (int)cr.center.y);
                        if (ground.isair || !ground.Block.shape.IsTerrain()) ground = Block.GetBlockValue("terrDirt");
                        changes.Add(new BlockChangeInfo(new Vector3i(x, y, z), ground, MarchingCubes.DensityTerrain));
                    }
                }
            if (changes.Count > 0) GameManager.Instance.SetBlocksRPC(changes);
            Log.Out($"[Attrition] Extraction: took away the old workshop cabin at {cr} ({changes.Count} blocks)");
            CabinRect = default;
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

        /// <summary>Admin: atraid workshop [rebuild | level &lt;kind&gt; &lt;n&gt; | water &lt;jars&gt;].</summary>
        public static string Admin(World w, List<string> a)
        {
            Ensure();
            if (a.Count >= 2 && a[1] == "rebuild") { Built = false; TryBuild(w); return Built ? "camp utilities built again" : "the camp isn't built or its ground isn't loaded yet"; }
            if (a.Count >= 4 && a[1] == "level" && DefOf(a[2]) is Def d && int.TryParse(a[3], out int n))
            {
                Levels[d.Kind] = Mathf.Clamp(n, 0, d.Max);
                if (Handed.TryGetValue(d.Kind, out var h)) h.Clear();
                Extraction.SaveNow(); Power(w); Push();
                return $"{d.Kind} is now level {Levels[d.Kind]} ({d.Name(Levels[d.Kind])})";
            }
            if (a.Count >= 3 && a[1] == "water" && float.TryParse(a[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float jars))
            {
                Water = Mathf.Clamp(jars, 0f, TowerCapacity());
                Push();
                return $"the water tower holds {Water:0.#} jars";
            }
            var lines = new List<string> { $"camp utilities built {Built}, power {Draw} of {Output} W, water {Water:0.#} of {TowerCapacity()} jars ({(TowerClean() ? "clean" : "murky")}, {TowerRefill():0.#} an hour)" };
            foreach (Def x in Defs)
                lines.Add($"  {x.Kind}: level {(Levels.TryGetValue(x.Kind, out int l) ? l : 0)} of {x.Max}" + (Placed.TryGetValue(x.Kind, out var pl) ? $" at {pl.at}" : " (not placed)"));
            lines.Add($"  wireless: {wireless.Count} things, {wireless.Count(kv => kv.Value)} powered");
            lines.Add("atraid workshop rebuild | atraid workshop level <" + string.Join("|", Defs.Select(x => x.Kind)) + "> <n> | atraid workshop water <jars>");
            return string.Join("\n", lines);
        }

        // ------------------------------------------------------------ handing in

        /// <summary>Server: a player hands in materials toward a site's next level.</summary>
        public static void HandIn(World w, EntityPlayer p, string kind, List<(string item, int n)> gave)
        {
            Def d = DefOf(kind);
            if (d == null || p == null || !Extraction.InCamp(p.position)) return;
            int lvl = Levels.TryGetValue(kind, out int l) ? l : 0;
            if (lvl >= d.Max) return;
            if (!Handed.TryGetValue(kind, out var h)) Handed[kind] = h = new Dictionary<string, int>();
            var cost = d.Costs[lvl];
            var fir = lvl < d.Fir.Count ? d.Fir[lvl] : null;
            string pid = Registry.PlayerId(p);
            var took = new List<string>();
            foreach (var g in gave)
            {
                var c = cost.FirstOrDefault(x => x.item == g.item);
                if (c.item == null || g.n <= 0) continue;
                int have = h.TryGetValue(g.item, out int v) ? v : 0;
                int add = Mathf.Min(g.n, c.n - have);
                if (fir != null && fir.Contains(g.item)) { add = Mathf.Min(add, RaidLoot.Has(pid, g.item)); RaidLoot.Use(pid, g.item, Mathf.Max(0, add)); }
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
                string msg = lvl == 0
                    ? string.Format(Loc.Get("attritionCampRepaired", "[60ff60]Camp:[-] {0} repaired the {1}."), p.EntityName, d.Name(1))
                    : string.Format(Loc.Get("attritionCampUpgraded", "[60ff60]Camp:[-] {0} upgraded it to {1}."), p.EntityName, d.Name(lvl + 1));
                Team.Chat(w.Players.list.Cast<EntityPlayer>(), msg);
                Log.Out($"[Attrition] Extraction: the {kind} is now level {lvl + 1}");
            }
            Extraction.SaveNow();
            Power(w);
            Push();
            if (fir != null && fir.Count > 0) RaidLoot.Push(p);
        }

        // ------------------------------------------------------------ wireless power

        private static readonly Dictionary<PowerItem, bool> wireless = new Dictionary<PowerItem, bool>();
        private static float powerTick, pushTick, lastHour = -1f;
        private static int widenTick;

        /// <summary>Server, every second: the substation's output goes to everything with power needs in the compound that isn't wired to something else, oldest first.</summary>
        private static void Power(World w)
        {
            Def sd = DefOf(Substation);
            int sl = Levels.TryGetValue(Substation, out int v) ? v : 0;
            int budget = sd != null && sl > 0 ? sd.Watts[Mathf.Min(sl, sd.Max) - 1] : 0;
            Output = budget;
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

        // ------------------------------------------------------------ the water tower

        private static int TowerLevel() => Levels.TryGetValue(WaterTower, out int l) ? l : 0;
        private static Def TowerDef() => DefOf(WaterTower);
        public static int TowerCapacity() { Def d = TowerDef(); int l = TowerLevel(); return d == null || l <= 0 ? 0 : d.Capacity[Mathf.Min(l, d.Max) - 1]; }
        public static float TowerRefill() { Def d = TowerDef(); int l = TowerLevel(); return d == null || l <= 0 ? 0f : d.Refill[Mathf.Min(l, d.Max) - 1]; }
        public static bool TowerClean() { Def d = TowerDef(); int l = TowerLevel(); return d != null && l > 0 && d.Clean[Mathf.Min(l, d.Max) - 1]; }

        /// <summary>Server: the tower fills by the in-game hour, up to what it holds.</summary>
        private static void Refill(World w)
        {
            float hour = w.worldTime / 1000f;
            if (lastHour < 0f || hour < lastHour) { lastHour = hour; return; }
            float add = (hour - lastHour) * TowerRefill();
            lastHour = hour;
            Water = Mathf.Min(TowerCapacity(), Water + add);
        }

        /// <summary>Server: someone took jars of water from the tower.</summary>
        public static void TakeWater(World w, EntityPlayer p, int n)
        {
            if (p == null || n <= 0 || !Extraction.InCamp(p.position)) return;
            Water = Mathf.Max(0f, Water - n);
            Push();
        }

        public static void ServerTick(World w, float dt)
        {
            if (!Extraction.On || !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            TryBuild(w);
            CampBase.ServerTick(w, dt);
            powerTick += dt;
            if (powerTick >= 1f && ++widenTick % 5 == 0) { RaidCamp.WidenPieces(w); RaidCamp.Gates(w); RaidCamp.WallDensity(w); RaidCamp.Ramps(w); CampLooks.Roads(w); CampLooks.Wall(w); CampLooks.Unlock(w); CampLooks.Outside(w); CampLooks.TreesOut(w); if (widenTick % 60 == 0) RaidCamp.FloatingTrees(w); }
            if (powerTick >= 1f)
            {
                powerTick = 0f;
                int o = Output, dr = Draw, jars = Mathf.FloorToInt(Water);
                Power(w);
                Refill(w);
                pushTick += 1f;
                if (o != Output || dr != Draw || jars != Mathf.FloorToInt(Water) || pushTick >= 10f) { pushTick = 0f; Push(); }
            }
        }

        // ------------------------------------------------------------ what everyone is told

        public class KindView
        {
            public string Kind, Title, Next, Info = "";
            public int Level, Max, Room = 99;
            public Vector3i At;
            public bool Placed;
            public readonly List<(string item, int need, int have, bool fir)> Items = new List<(string, int, int, bool)>();
        }

        public class CampView
        {
            public readonly Dictionary<string, KindView> Kinds = new Dictionary<string, KindView>();
            public int Output, Draw, Water, Capacity;
            public float Refill;
            public bool Clean;
        }

        public static CampView View = new CampView();
        public static bool Dirty;

        public static CampView Make()
        {
            Ensure();
            var v = new CampView { Output = Output, Draw = Draw, Water = Mathf.FloorToInt(Water), Capacity = TowerCapacity(), Refill = TowerRefill(), Clean = TowerClean() };
            foreach (Def d in Defs)
            {
                int l = Mathf.Clamp(Levels.TryGetValue(d.Kind, out int x) ? x : 0, 0, d.Max);
                var k = new KindView { Kind = d.Kind, Level = l, Max = d.Max, Title = d.Name(l), Next = l < d.Max ? d.Name(l + 1) : "" };
                if (Placed.TryGetValue(d.Kind, out var at)) { k.At = at.at; k.Placed = true; }
                if (d.Module)
                {
                    k.Room = CampBase.RoomLevel.TryGetValue(d.Kind, out int rl) ? rl : 0;
                    k.Info = CampBase.Info(d, l, k.Room) + (CampBase.RoomNote.TryGetValue(d.Kind, out string note) && note.Length > 0 ? "\n" + note : "");
                }
                if (l < d.Max)
                {
                    Handed.TryGetValue(d.Kind, out var h);
                    foreach (var c in d.Costs[l]) k.Items.Add((c.item, c.n, h != null && h.TryGetValue(c.item, out int g) ? g : 0, l < d.Fir.Count && d.Fir[l].Contains(c.item)));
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

        // ------------------------------------------------------------ the blocks (client side)

        public const string UpgradeCmd = "attrition_upgrade", DrinkCmd = "attrition_towerDrink", FillCmd = "attrition_towerFill", RepairCmd = "attrition_baseRepair";

        public static string ActivationText(Block b, string normal, Vector3i pos)
        {
            Def d = DefOfBlock(b);
            if (d == null || !Extraction.On) return normal;
            KindView k = View.Kinds.TryGetValue(d.Kind, out KindView kv) ? kv : null;
            if (d.Module)
            {
                if (!CampBase.InYard(pos)) return normal + "\n" + Loc.Get("attritionBaseOnlyYard", "Only works in the camp's build yard.");
                if (k != null && k.Placed && k.At != pos) return normal + "\n" + string.Format(Loc.Get("attritionBaseOther", "Not in use: the base's {0} is the one at {1}, {2}."), d.Name(1), k.At.x, k.At.z);
                int work = k == null ? 0 : Mathf.Min(k.Level, k.Room);
                string line = k == null || k.Level <= 0 ? string.Format(Loc.Get("attritionBaseNotBuilt", "{0}\n[E] Set it up"), normal)
                    : string.Format(Loc.Get("attritionBaseWorking", "{0}\nWorking at level {1} of {2}"), k.Title, work, k.Max);
                if (d.Kind == CampBase.Shop && work > 0) line += "\n" + Loc.Get("attritionBaseRepairHint", "[E] Mend your gear");
                return line + "\n" + Loc.Get("attritionCampUpgradeHint", "Hold E: upgrade");
            }
            int l = k?.Level ?? 0;
            if (l <= 0) return string.Format(Loc.Get("attritionCampBroken", "{0}\n[E] Repair"), d.Broken);
            string text = k?.Title ?? d.Name(l);
            if (d.Kind == Substation)
                text += "\n" + string.Format(Loc.Get("attritionCampPowerLine", "{0} W of {1} W in use"), View.Draw, View.Output);
            if (d.Kind == WaterTower)
                text += "\n" + string.Format(Loc.Get("attritionCampWaterLine", "{0} of {1} jars of {2} water"), View.Water, View.Capacity,
                    View.Clean ? Loc.Get("attritionCampClean", "clean") : Loc.Get("attritionCampMurky", "murky"));
            return l < d.Max ? text + "\n" + Loc.Get("attritionCampUpgradeHint", "Hold E: upgrade") : text;
        }

        public static BlockActivationCommand[] Commands(Block b)
        {
            Def d = DefOfBlock(b);
            var up = new BlockActivationCommand(UpgradeCmd, "wrench", true);
            if (d != null && d.Kind == CampBase.Shop && CampBase.Working(d.Kind) > 0) return new[] { new BlockActivationCommand(RepairCmd, "tool", true), up };
            if (d == null || d.Kind != WaterTower || Level(d.Kind) <= 0) return new[] { up };
            return new[] { new BlockActivationCommand(DrinkCmd, "water", true), new BlockActivationCommand(FillCmd, "water", true), up };
        }

        public static bool Activated(Block b, string cmd, EntityPlayerLocal player)
        {
            Def d = DefOfBlock(b);
            if (d == null || !Extraction.On || player == null) return false;
            if (cmd == DrinkCmd || cmd == FillCmd) { UseTower(cmd, player); return true; }
            if (cmd == RepairCmd) { CampBase.AskRepair(player); return true; }
            XUiC_CampUpgrade.Kind = d.Kind;
            player.PlayerUI.windowManager.Open(XUiC_CampUpgrade.Group, true);
            return true;
        }

        private static void UseTower(string cmd, EntityPlayerLocal p)
        {
            if (View.Water <= 0) { GameManager.ShowTooltip(p, Loc.Get("attritionCampTowerEmpty", "The water tower is empty. It fills up again over time."), string.Empty, "ui_denied"); return; }
            ItemValue water = ItemClass.GetItem(View.Clean ? Plumbing.CleanWater : Plumbing.DirtyWater);
            int n;
            if (cmd == DrinkCmd)
            {
                // a jar's own drink effects (thirst, and murky water's dysentery chance), without the jar
                p.MinEventContext.ItemValue = water;
                water.FireEvent(MinEventTypes.onSelfPrimaryActionEnd, p.MinEventContext);
                Audio.Manager.BroadcastPlayByLocalPlayer(p.GetPosition(), "player_drinking");
                n = 1;
            }
            else
            {
                var inv = p.PlayerUI.xui.PlayerInventory;
                ItemValue empty = Jars.EmptyJar();
                int have = inv.GetItemCount(empty);
                if (have <= 0) { GameManager.ShowTooltip(p, Loc.Get("attritionNeedJar", "You need an empty jar."), string.Empty, "ui_denied"); return; }
                n = Mathf.Min(have, View.Water);
                inv.RemoveItem(new ItemStack(empty, n));
                var full = new ItemStack(water, n);
                if (!inv.AddItem(full) && full.count > 0) GameManager.Instance.ItemDropServer(full, p.GetPosition(), Vector3.zero, p.entityId);
                Audio.Manager.BroadcastPlayByLocalPlayer(p.GetPosition(), "bucketfill_water");
            }
            View.Water -= n; Dirty = true; // so a second use before the server's word can't count it again
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) TakeWater(GameManager.Instance.World, p, n);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(NetPackageManager.GetPackage<NetPackageAttritionCampWater>().Setup(p.entityId, n));
        }
    }

    /// <summary>The substation's electrical box and the water tower's tap: the camp's repair and upgrade points.</summary>
    public class BlockAttritionCampUtility : Block
    {
        public override string GetActivationText(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) =>
            CampWorkshop.ActivationText(this, GetLocalizedBlockName(), _blockPos);
        public override bool HasBlockActivationCommands(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) => true;
        public override BlockActivationCommand[] GetBlockActivationCommands(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) =>
            CampWorkshop.Commands(this);
        public override bool OnBlockActivated(string _commandName, WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player) =>
            CampWorkshop.Activated(this, _commandName, _player);
        public override bool OnBlockActivated(WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player)
        {
            // a plain press: repair while it's broken, else the tower's first use (drink), else the upgrade window
            BlockActivationCommand[] cmds = CampWorkshop.Commands(this);
            return CampWorkshop.Activated(this, CampWorkshop.Level(CampWorkshop.DefOfBlock(this)?.Kind) > 0 ? cmds[0].text : CampWorkshop.UpgradeCmd, _player);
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
                if (it.fir) want = Mathf.Min(want, RaidLoot.MineOf(it.item)); // only found-in-raid ones count: keep the rest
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
            CampWorkshop.CampView v = CampWorkshop.View;
            EntityPlayerLocal p = xui?.playerUI?.entityPlayer;
            switch (_bindingName)
            {
                case "title": _value = k?.Title ?? ""; return true;
                case "level":
                    if (k == null) { _value = ""; return true; }
                    if (!string.IsNullOrEmpty(k.Info))
                        _value = k.Info;
                    else if (k.Kind == CampWorkshop.Substation)
                        _value = string.Format(Loc.Get("attritionCampSubLine", "Level {0} of {1}. Gives {2} W, {3} W in use. Powers everything in the camp, no wires."), k.Level, k.Max, v.Output, v.Draw);
                    else if (k.Kind == CampWorkshop.WaterTower && k.Level > 0)
                        _value = string.Format(Loc.Get("attritionCampTowerLine", "Level {0} of {1}. Holds {2} of {3} jars of {4} water, and fills by {5} jars an hour."), k.Level, k.Max, v.Water, v.Capacity,
                            v.Clean ? Loc.Get("attritionCampClean", "clean") : Loc.Get("attritionCampMurky", "murky"), v.Refill.ToString("0.#", CultureInfo.InvariantCulture));
                    else
                        _value = string.Format(Loc.Get("attritionCampLevelLine", "Level {0} of {1}"), k.Level, k.Max);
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
                        string line = string.Format(Loc.Get("attritionCampItemLine", "[{0}]{1}: {2} / {3}[-]   (you carry {4})"), col, name, it.have, it.need, Have(p, iv));
                        if (it.fir) line += string.Format(Loc.Get("attritionCampItemFir", "  [ffd060]found in raid only: you have {0}[-]"), RaidLoot.MineOf(it.item));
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

    /// <summary>Player to server: materials handed in at a camp site.</summary>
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

    /// <summary>Player to server: jars of water taken from the camp's water tower.</summary>
    [Preserve]
    public class NetPackageAttritionCampWater : NetPackage
    {
        private int entityId, jars;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToServer;

        public NetPackageAttritionCampWater Setup(int id, int n) { entityId = id; jars = n; return this; }

        public override void read(PooledBinaryReader br) { entityId = br.ReadInt32(); jars = Mathf.Clamp(br.ReadInt32(), 0, 1000); }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            BinaryWriter w = bw;
            w.Write(entityId); w.Write(jars);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world == null || !ValidEntityIdForSender(entityId) || !(_world.GetEntity(entityId) is EntityPlayer p)) return;
            CampWorkshop.TakeWater(_world, p, jars);
        }
    }

    /// <summary>Server to players: the sites' levels, what the next ones need, the power and the water.</summary>
    [Preserve]
    public class NetPackageAttritionCamp : NetPackage
    {
        private CampWorkshop.CampView v = new CampWorkshop.CampView();

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionCamp Setup(CampWorkshop.CampView view) { v = view; return this; }

        public override void read(PooledBinaryReader br)
        {
            v = new CampWorkshop.CampView
            {
                Output = br.ReadInt32(), Draw = br.ReadInt32(), Water = br.ReadInt32(), Capacity = br.ReadInt32(), Refill = br.ReadSingle(), Clean = br.ReadBoolean(),
            };
            int n = Mathf.Clamp(br.ReadInt32(), 0, 32);
            for (int i = 0; i < n; i++)
            {
                var k = new CampWorkshop.KindView { Kind = br.ReadString(), Title = br.ReadString(), Next = br.ReadString(), Level = br.ReadInt32(), Max = br.ReadInt32(),
                    Info = br.ReadString(), Room = br.ReadInt32(), Placed = br.ReadBoolean(), At = new Vector3i(br.ReadInt32(), br.ReadInt32(), br.ReadInt32()) };
                int m = Mathf.Clamp(br.ReadInt32(), 0, 32);
                for (int j = 0; j < m; j++) k.Items.Add((br.ReadString(), br.ReadInt32(), br.ReadInt32(), br.ReadBoolean()));
                v.Kinds[k.Kind] = k;
            }
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            BinaryWriter w = bw;
            w.Write(v.Output); w.Write(v.Draw); w.Write(v.Water); w.Write(v.Capacity); w.Write(v.Refill); w.Write(v.Clean);
            w.Write(v.Kinds.Count);
            foreach (var k in v.Kinds.Values)
            {
                w.Write(k.Kind ?? ""); w.Write(k.Title ?? ""); w.Write(k.Next ?? ""); w.Write(k.Level); w.Write(k.Max);
                w.Write(k.Info ?? ""); w.Write(k.Room); w.Write(k.Placed); w.Write(k.At.x); w.Write(k.At.y); w.Write(k.At.z);
                w.Write(k.Items.Count);
                foreach (var it in k.Items) { w.Write(it.item ?? ""); w.Write(it.need); w.Write(it.have); w.Write(it.fir); }
            }
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            CampWorkshop.View = v; CampWorkshop.Dirty = true;
        }
    }
}
