using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Attrition
{
    /// <summary>One trader's main building, cut out of their vanilla compound and placed in the camp.</summary>
    public class CampPiece
    {
        public string Trader;     // entity class, e.g. npcTraderBob
        public string Prefab;     // e.g. trader_bob
        public RectInt Crop;      // the part of the prefab taken (prefab x, z)
        public int YOffset;
        public Vector3i At;       // world position of the cut piece's corner, layer 0
        public bool Pasted;
        public Vector3 Middle => new Vector3(At.x + Crop.width / 2f, At.y - YOffset + 1f, At.z + Crop.height / 2f);
    }

    /// <summary>
    /// The extraction camp: one walled compound, made once on a world. Across the north the five traders' own
    /// buildings, cut out of their vanilla compounds; a plaza with the raid board; and behind a low fence the players'
    /// section: a build yard (the only place in camp anyone can build) and a strip where the camp's
    /// substation and water tower stand. The wall can't be broken, and everything in camp but the build yard is protected like a
    /// trader's compound.
    /// </summary>
    public static class RaidCamp
    {
        public const string WallBlock = "attritionCampWall", FenceBlock = "attritionFenceWall", PoleBlock = "attritionFencePole", Lantern = "lanternDecorLightYellow";
        public static readonly string[] Order = { "trader_rekt", "trader_joel", "trader_bob", "trader_hugh", "trader_jen" };
        private const int Gap = 6, Margin = 6, Plaza = 24;
        internal const int WallHigh = 6;

        private static bool Clearable(BlockValue b) => b.isair || b.Block is BlockPlant || b.Block.IsTerrainDecoration;

        /// <summary>Top of the solid ground (or floor) at a column, under grass, bushes and trees.</summary>
        public static int Ground(World w, int x, int z)
        {
            int y = w.GetHeight(x, z);
            while (y > 1 && Clearable(w.GetBlock(x, y, z))) y--;
            return y;
        }

        private static RectInt Grow(RectInt r, int by) => new RectInt(r.x - by, r.y - by, r.width + 2 * by, r.height + 2 * by);

        // ------------------------------------------------------------ cutting the buildings out

        private static readonly Dictionary<string, (Prefab pf, RectInt crop, string trader)> cut = new Dictionary<string, (Prefab, RectInt, string)>();

        /// <summary>
        /// The trader's main building in a vanilla trader compound: the connected tall part round the trader's spawn
        /// block, plus a few metres for steps and porches, inside the compound's own wall.
        /// </summary>
        public static bool Cut(string name, out Prefab pf, out RectInt crop, out string trader)
        {
            if (cut.TryGetValue(name, out var c)) { pf = c.pf; crop = c.crop; trader = c.trader; return pf != null; }
            pf = new Prefab(); crop = default; trader = null;
            if (!pf.Load(name)) { cut[name] = (null, default, null); pf = null; Log.Warning("[Attrition] Extraction: can't load the prefab " + name); return false; }
            Vector3i s = pf.size;
            int gy = -pf.yOffset;
            var tall = new bool[s.x, s.z];
            int sx = -1, sz = -1;
            for (int x = 0; x < s.x; x++)
                for (int z = 0; z < s.z; z++)
                {
                    int top = -1;
                    for (int y = s.y - 1; y >= 0; y--)
                    {
                        BlockValue b = pf.GetBlock(x, y, z);
                        if (b.Block is BlockSpawnEntity) { sx = x; sz = z; }
                        if (top < 0 && !b.isair && !(b.Block is BlockPlant)) top = y;
                    }
                    tall[x, z] = x >= 3 && z >= 3 && x < s.x - 3 && z < s.z - 3 && top - gy >= 7; // the building's walls and roof, not the compound's wall
                }
            if (sx < 0) { Log.Warning($"[Attrition] Extraction: no trader in {name}"); cut[name] = (null, default, null); pf = null; return false; }
            // Start from the tall column nearest the trader.
            Vector2Int start = new Vector2Int(-1, -1);
            float best = float.MaxValue;
            for (int x = 0; x < s.x; x++)
                for (int z = 0; z < s.z; z++)
                    if (tall[x, z]) { float d = (x - sx) * (x - sx) + (z - sz) * (z - sz); if (d < best) { best = d; start = new Vector2Int(x, z); } }
            int x0 = sx, z0 = sz, x1 = sx, z1 = sz;
            if (start.x >= 0)
            {
                var seen = new bool[s.x, s.z];
                var q = new Queue<Vector2Int>();
                q.Enqueue(start); seen[start.x, start.y] = true;
                while (q.Count > 0)
                {
                    Vector2Int p = q.Dequeue();
                    x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x); z0 = Mathf.Min(z0, p.y); z1 = Mathf.Max(z1, p.y);
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            int nx = p.x + dx, nz = p.y + dz;
                            if (nx < 0 || nz < 0 || nx >= s.x || nz >= s.z || seen[nx, nz] || !tall[nx, nz]) continue;
                            seen[nx, nz] = true; q.Enqueue(new Vector2Int(nx, nz));
                        }
                }
            }
            x0 = Mathf.Max(3, x0 - 3); z0 = Mathf.Max(3, z0 - 3); x1 = Mathf.Min(s.x - 4, x1 + 3); z1 = Mathf.Min(s.z - 4, z1 + 3);
            // never much more than the building: keep it round the trader if something tall joined on
            if (x1 - x0 > 40) { x0 = Mathf.Clamp(sx - 20, 3, s.x - 44); x1 = x0 + 40; }
            if (z1 - z0 > 40) { z0 = Mathf.Clamp(sz - 20, 3, s.z - 44); z1 = z0 + 40; }
            // and the stairs, ramps and ladders up to it that start just outside (Joel's front steps): one look round the
            // building, up to 4 blocks out on the plaza side (south, where the steps are) and 2 on the others, so it never
            // reaches into the next building or the compound's own walkways
            {
                int bx0 = x0, bz0 = z0, bx1 = x1, bz1 = z1;
                for (int x = Mathf.Max(0, bx0 - 2); x <= Mathf.Min(s.x - 1, bx1 + 2); x++)
                    for (int z = Mathf.Max(0, bz0 - 4); z <= Mathf.Min(s.z - 1, bz1 + 2); z++)
                    {
                        if (x >= bx0 && x <= bx1 && z >= bz0 && z <= bz1) continue;
                        bool climb = false;
                        for (int y = gy + 1; y < s.y && !climb; y++)
                        {
                            BlockValue b = pf.GetBlock(x, y, z);
                            if (b.isair) continue;
                            string bn = b.Block.GetBlockName() ?? "";
                            climb = bn.IndexOf("stair", StringComparison.OrdinalIgnoreCase) >= 0 || bn.IndexOf("ramp", StringComparison.OrdinalIgnoreCase) >= 0
                                || bn.IndexOf("ladder", StringComparison.OrdinalIgnoreCase) >= 0;
                        }
                        if (!climb) continue;
                        x0 = Mathf.Min(x0, x); x1 = Mathf.Max(x1, x); z0 = Mathf.Min(z0, z); z1 = Mathf.Max(z1, z);
                    }
            }
            // A stairway or ramp that leaves the building is followed to its foot: Joel's deck comes down on a switchback of
            // ramps and landings, cut short at its first landing before. Every walkway column (stairs, ramps, ladders,
            // platforms) joined to one inside the cut is taken, up to Follow blocks out; then the posts and rails beside
            // them. The compound's own wall isn't a walkway, so it's never crossed.
            {
                const int Follow = 6;
                Prefab src = pf;
                int bx0 = x0, bz0 = z0, bx1 = x1, bz1 = z1;
                bool Has(int x, int z, Func<string, bool> f)
                {
                    if (x < 0 || z < 0 || x >= s.x || z >= s.z) return false;
                    for (int y = gy + 1; y < s.y; y++)
                    {
                        BlockValue b = src.GetBlock(x, y, z);
                        if (!b.isair && f(b.Block.GetBlockName() ?? "")) return true;
                    }
                    return false;
                }
                bool Walk(string n) => n.IndexOf("stair", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("ramp", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("ladder", StringComparison.OrdinalIgnoreCase) >= 0;
                bool Landing(string n) => n.StartsWith("banditPlatform", StringComparison.OrdinalIgnoreCase); // only where a ramp or stair meets it, else the compound's walkways would lead on and on
                bool Rail(string n) => n.IndexOf("pole", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("rail", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("plate", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("slope", StringComparison.OrdinalIgnoreCase) >= 0;
                bool In(int x, int z) => x >= bx0 && x <= bx1 && z >= bz0 && z <= bz1;
                var walk = new HashSet<Vector2Int>();
                var q = new Queue<Vector2Int>();
                for (int x = bx0; x <= bx1; x++)
                    for (int z = bz0; z <= bz1; z++)
                        if ((x == bx0 || x == bx1 || z == bz0 || z == bz1) && Has(x, z, Walk)) { var v = new Vector2Int(x, z); walk.Add(v); q.Enqueue(v); }
                var dirs = new[] { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };
                while (q.Count > 0)
                {
                    Vector2Int v = q.Dequeue();
                    foreach (Vector2Int d in dirs)
                    {
                        Vector2Int n = v + d;
                        if (In(n.x, n.y) || walk.Contains(n)) continue;
                        int out_ = Mathf.Max(Mathf.Max(bx0 - n.x, n.x - bx1), Mathf.Max(bz0 - n.y, n.y - bz1));
                        if (out_ > Follow || !(Has(n.x, n.y, Walk) || Has(v.x, v.y, Walk) && Has(n.x, n.y, Landing))) continue;
                        walk.Add(n); q.Enqueue(n);
                    }
                }
                var take = new HashSet<Vector2Int>(walk.Where(v => !In(v.x, v.y)));
                foreach (Vector2Int v in walk.ToList())
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            var n = new Vector2Int(v.x + dx, v.y + dz);
                            if (!In(n.x, n.y) && !walk.Contains(n) && Has(n.x, n.y, Rail)) take.Add(n);
                        }
                foreach (Vector2Int v in take) { x0 = Mathf.Min(x0, v.x); x1 = Mathf.Max(x1, v.x); z0 = Mathf.Min(z0, v.y); z1 = Mathf.Max(z1, v.y); }
                x0 = Mathf.Max(0, x0); z0 = Mathf.Max(0, z0); x1 = Mathf.Min(s.x - 1, x1); z1 = Mathf.Min(s.z - 1, z1);
            }
            // Never cut a block that's several blocks big (a bandit platform is 3 x 3): if the edge goes through one, all of it.
            for (int pass = 0; pass < 4; pass++)
            {
                int nx0 = x0, nz0 = z0, nx1 = x1, nz1 = z1;
                for (int x = Mathf.Max(0, x0 - 3); x <= Mathf.Min(s.x - 1, x1 + 3); x++)
                    for (int z = Mathf.Max(0, z0 - 3); z <= Mathf.Min(s.z - 1, z1 + 3); z++)
                    {
                        if (x > x0 + 3 && x < x1 - 3 && z > z0 + 3 && z < z1 - 3) continue; // only near the edge
                        bool inside = x >= x0 && x <= x1 && z >= z0 && z <= z1;
                        for (int y = 0; y < s.y; y++)
                        {
                            BlockValue b = pf.GetBlock(x, y, z);
                            if (b.isair || !b.ischild) continue;
                            int rx = x + b.parent.x, rz = z + b.parent.z;
                            bool rootInside = rx >= x0 && rx <= x1 && rz >= z0 && rz <= z1;
                            if (inside == rootInside) continue;
                            nx0 = Mathf.Min(nx0, Mathf.Min(x, rx)); nx1 = Mathf.Max(nx1, Mathf.Max(x, rx));
                            nz0 = Mathf.Min(nz0, Mathf.Min(z, rz)); nz1 = Mathf.Max(nz1, Mathf.Max(z, rz));
                        }
                    }
                if (nx0 == x0 && nz0 == z0 && nx1 == x1 && nz1 == z1) break;
                x0 = Mathf.Max(0, nx0); z0 = Mathf.Max(0, nz0); x1 = Mathf.Min(s.x - 1, nx1); z1 = Mathf.Min(s.z - 1, nz1);
            }
            crop = new RectInt(x0, z0, x1 - x0 + 1, z1 - z0 + 1);
            string who = "npcTrader" + char.ToUpperInvariant(name[7]) + name.Substring(8);
            trader = EntityClass.list.ContainsKey(EntityClass.FromString(who)) ? who : null;
            cut[name] = (pf, crop, trader);
            return true;
        }

        /// <summary>
        /// Server, on a camp built before the cut took in a building's outside stairs: adds just the strips the wider cut
        /// has (the stairs), round the building where it stands. The building itself and the yard are left alone.
        /// </summary>
        public static void WidenPieces(World w)
        {
            if (!Extraction.CampBuilt) return;
            foreach (CampPiece p in Extraction.Pieces)
            {
                if (p.Prefab == null || !Cut(p.Prefab, out Prefab pf, out RectInt crop, out _)) continue;
                RectInt old = p.Crop;
                if (old.width == 0 || crop.Equals(old) || crop.xMin > old.xMin || crop.yMin > old.yMin || crop.xMax < old.xMax || crop.yMax < old.yMax) continue;
                // never up to a neighbour (2 blocks clear) or the wall (3 clear), whatever the cut would take
                RectInt walls = Extraction.Walls;
                int wx0 = p.At.x - (old.x - crop.x), wz0 = p.At.z - (old.y - crop.y);
                int lx0 = walls.xMin + 3, lz0 = walls.yMin + 3, lx1 = walls.xMax - 4, lz1 = walls.yMax - 4;
                foreach (CampPiece o in Extraction.Pieces)
                {
                    if (o == p || !o.Pasted) continue;
                    bool zOver = o.At.z <= p.At.z + old.height + 8 && o.At.z + o.Crop.height >= p.At.z - 8;
                    bool xOver = o.At.x <= p.At.x + old.width + 8 && o.At.x + o.Crop.width >= p.At.x - 8;
                    if (zOver && o.At.x + o.Crop.width <= p.At.x) lx0 = Mathf.Max(lx0, o.At.x + o.Crop.width + 2);
                    if (zOver && o.At.x >= p.At.x + old.width) lx1 = Mathf.Min(lx1, o.At.x - 3);
                    if (xOver && o.At.z + o.Crop.height <= p.At.z) lz0 = Mathf.Max(lz0, o.At.z + o.Crop.height + 2);
                    if (xOver && o.At.z >= p.At.z + old.height) lz1 = Mathf.Min(lz1, o.At.z - 3);
                }
                int cx0 = Mathf.Max(wx0, lx0) - wx0, cz0 = Mathf.Max(wz0, lz0) - wz0; // how much of the cut's west and south to drop
                int cx1 = Mathf.Max(0, wx0 + crop.width - 1 - lx1), cz1 = Mathf.Max(0, wz0 + crop.height - 1 - lz1);
                crop = new RectInt(crop.x + cx0, crop.y + cz0, crop.width - cx0 - cx1, crop.height - cz0 - cz1);
                if (crop.xMin > old.xMin || crop.yMin > old.yMin || crop.xMax < old.xMax || crop.yMax < old.yMax || crop.Equals(old)) continue;
                Vector3i at = p.At + new Vector3i(crop.x - old.x, 0, crop.y - old.y);
                bool loaded = true;
                for (int cx = World.toChunkXZ(at.x); cx <= World.toChunkXZ(at.x + crop.width) && loaded; cx++)
                    for (int cz = World.toChunkXZ(at.z); cz <= World.toChunkXZ(at.z + crop.height) && loaded; cz++)
                        loaded = w.GetChunkSync(cx, cz) is Chunk c && !c.NeedsDecoration;
                if (!loaded) continue;
                var bands = new List<RectInt>
                {
                    new RectInt(crop.xMin, crop.yMin, old.xMin - crop.xMin, crop.height),                 // west
                    new RectInt(old.xMax, crop.yMin, crop.xMax - old.xMax, crop.height),                  // east
                    new RectInt(old.xMin, crop.yMin, old.width, old.yMin - crop.yMin),                    // south
                    new RectInt(old.xMin, old.yMax, old.width, crop.yMax - old.yMax),                     // north
                };
                bool physics = GameManager.bPhysicsActive;
                GameManager.bPhysicsActive = false;
                try
                {
                    foreach (RectInt b in bands)
                    {
                        if (b.width <= 0 || b.height <= 0) continue;
                        Piece(pf, b).CopyIntoRPC(GameManager.Instance, at + new Vector3i(b.x - crop.x, 0, b.y - crop.y), true);
                    }
                }
                finally { GameManager.bPhysicsActive = physics; }
                Log.Out($"[Attrition] Extraction: {p.Prefab}: added its outside stairs ({old.width} x {old.height} -> {crop.width} x {crop.height})");
                p.Crop = crop; p.At = at;
                Extraction.SaveNow();
            }
        }

        /// <summary>
        /// Server, every minute: a tree, bush or rock in the camp with nothing under it (left over the ground the camp was
        /// levelled to) is taken away. Ones standing on ground or on a building are left alone.
        /// </summary>
        public static void FloatingTrees(World w)
        {
            if (!Extraction.CampBuilt || Extraction.Walls.width == 0) return;
            RectInt r = Grow(Extraction.Walls, 2);
            int level = Extraction.Level, gone = 0;
            var air = new List<BlockChangeInfo>();
            for (int x = r.xMin; x < r.xMax; x++)
                for (int z = r.yMin; z < r.yMax; z++)
                {
                    if (!(w.GetChunkFromWorldPos(x, level, z) is Chunk c) || c.NeedsDecoration) continue;
                    for (int y = level - 2; y <= level + 30; y++)
                    {
                        BlockValue b = w.GetBlock(x, y, z);
                        if (b.isair || b.ischild) continue;
                        if (!(b.Block is BlockModelTree) && !(b.Block is BlockPlant) && Regrowth.KindOf(b.Block) == Regrowth.Kind.None) continue;
                        BlockValue under = w.GetBlock(x, y - 1, z);
                        if (!under.isair && !(under.Block is BlockPlant)) continue;
                        air.Add(new BlockChangeInfo(new Vector3i(x, y, z), BlockValue.Air, MarchingCubes.DensityAir));
                        gone++;
                    }
                }
            if (air.Count == 0) return;
            GameManager.Instance.SetBlocksRPC(air);
            Log.Out($"[Attrition] Extraction: took away {gone} floating trees and plants in the camp");
        }

        public const string GateBlock = "attritionCampGate";
        internal const int GateWide = 5, GateHigh = 5;

        /// <summary>The middle of the gate in the west wall (west) or east wall, at the camp's centre line.</summary>
        public static Vector3i GateAt(bool west)
        {
            RectInt r = Extraction.Walls;
            return new Vector3i(west ? r.xMin : r.xMax - 1, Extraction.Level + 1, r.yMin + r.height / 2);
        }

        /// <summary>
        /// Server: keep the wall whole. A tree can grow into it (a dead tree in one camp's west wall left a slit you could
        /// see through): whatever stands in the wall goes, tree and all, and the wall is put back. And the wall above the
        /// ground had ground's density in camps built before 0.12.5, so the rock and earth outside showed through its face:
        /// set to air's. Only loaded stretches; safe to call again and again.
        /// </summary>
        public static void WallDensity(World w)
        {
            if (!Extraction.CampBuilt || Extraction.Walls.width == 0) return;
            int level = Extraction.Level;
            BlockValue wall = Block.GetBlockValue(WallBlock);
            var fix = new List<BlockChangeInfo>();
            var gone = new List<BlockChangeInfo>();
            Vector3i gw = GateAt(true), ge = GateAt(false);
            foreach (Vector2Int c in Perimeter(Extraction.Walls))
                for (int y = level + 1; y <= level + WallHigh; y++)
                {
                    var at = new Vector3i(c.x, y, c.y);
                    if (w.GetChunkFromWorldPos(at) == null) break;
                    if ((c.x == gw.x || c.x == ge.x) && Mathf.Abs(c.y - gw.z) <= GateWide / 2 && y < gw.y + GateHigh) continue; // the gate
                    BlockValue b = w.GetBlock(at);
                    string name = b.Block.GetBlockName();
                    if (name == WallBlock || name == CampLooks.Pillar || name == CampLooks.Foot) { if (w.GetDensity(c.x, y, c.y) < 0) fix.Add(new BlockChangeInfo(at, b, MarchingCubes.DensityAir)); continue; }
                    if (name == GateBlock || wall.isair) continue;
                    if (b.ischild) gone.Add(new BlockChangeInfo(at + b.parent, BlockValue.Air, MarchingCubes.DensityAir));
                    else if (!b.isair) gone.Add(new BlockChangeInfo(at, BlockValue.Air, MarchingCubes.DensityAir));
                    fix.Add(new BlockChangeInfo(at, wall, MarchingCubes.DensityAir));
                }
            if (gone.Count > 0) GameManager.Instance.SetBlocksRPC(gone);
            if (fix.Count > 0) { GameManager.Instance.SetBlocksRPC(fix); Log.Out($"[Attrition] Extraction: mended {fix.Count} wall blocks ({gone.Count} things growing in it taken out)"); }
        }

        public const int LooksVersion = 6; // 1: ramps up to the gates; 2: roads and plaza; 3: the wall dressed; 4: trader doors unlocked; 5: the ground outside the wall blended; 6: no trees in the trader buildings (CampLooks)
        public static int Looks;            // how far an existing camp's looks have come (saved with the workshop)
        private static bool rampsCleared;

        /// <summary>
        /// Server, once: the ground outside each gate ramps smoothly up (or down) to the camp's, so the gate isn't left on
        /// a ledge. Runs when both gates' ground is loaded.
        /// </summary>
        public static void Ramps(World w)
        {
            if (Looks >= 1 || !Extraction.CampBuilt || Extraction.Walls.width == 0) return;
            const int Run = 10, Half = 3, Edge = 3;
            foreach (bool west in new[] { true, false })
            {
                Vector3i g = GateAt(west);
                int sx = west ? -1 : 1;
                for (int d = 0; d <= Run + 2; d++)
                    foreach (int dz in new[] { -Half - Edge, Half + Edge })
                        if (w.GetChunkFromWorldPos(new Vector3i(g.x + sx * d, g.y, g.z + dz)) == null) return;
            }
            int level = Extraction.Level;
            BlockValue gravel = Block.GetBlockValue("terrGravel"), dirt = Block.GetBlockValue("terrDirt");
            var changes = new List<BlockChangeInfo>();
            var gone = new List<BlockChangeInfo>();
            int skipped = 0;
            var cols = new List<Vector2Int>();
            foreach (bool west in new[] { true, false })
                for (int dz = -Half - Edge; dz <= Half + Edge; dz++)
                    for (int d = 1; d <= Run; d++) cols.Add(new Vector2Int(GateAt(west).x + (west ? -d : d), GateAt(west).z + dz));
            if (!rampsCleared) { CampGround.Clear(w, cols, level - 20, level + 25); rampsCleared = true; return; } // the game takes rocks out a moment later: shape the ground next time round
            foreach (bool west in new[] { true, false })
            {
                Vector3i g = GateAt(west);
                int sx = west ? -1 : 1;
                for (int dz = -Half - Edge; dz <= Half + Edge; dz++)
                {
                    int z = g.z + dz;
                    float end = CampGround.Surface(w, g.x + sx * (Run + 1), z, level + 20, level - 20); // the ground the ramp meets
                    float side = Mathf.Abs(dz) <= Half ? 1f : 1f - (Mathf.Abs(dz) - Half) / (float)(Edge + 1);
                    for (int d = 1; d <= Run; d++)
                    {
                        int x = g.x + sx * d;
                        int here = CampGround.Top(w, x, z, level + 20, level - 20);
                        float now = CampGround.Surface(w, x, z, level + 20, level - 20);
                        float ramp = Mathf.Lerp(level + 0.5f, end, CampGround.Smooth((d - 2) / (float)(Run - 1)));
                        float h = Mathf.Lerp(now, ramp, side);
                        BlockValue top = Mathf.Abs(dz) <= Half - 1 ? gravel : w.GetBlock(x, here, z);
                        if (top.isair || !top.Block.shape.IsTerrain()) top = dirt;
                        int lo = Mathf.Min(here, Mathf.FloorToInt(h)) - 2, hi = Mathf.Max(here, Mathf.CeilToInt(h)) + 4;
                        if (!CampGround.Column(changes, gone, w, x, z, h, lo, hi, top, dirt)) skipped++;
                    }
                }
            }
            if (gone.Count > 0) GameManager.Instance.SetBlocksRPC(gone);
            if (changes.Count > 0) GameManager.Instance.SetBlocksRPC(changes);
            Looks = 1;
            Extraction.SaveNow();
            Log.Out($"[Attrition] Extraction: ramps up to the gates ({changes.Count} blocks, {skipped} columns left alone)");
        }

        /// <summary>
        /// Server: a gate in the middle of the west wall and of the east wall. Cut into a wall that doesn't have one yet
        /// (a camp built before there were gates too), so it's safe to call again and again.
        /// </summary>
        public static void Gates(World w)
        {
            if (!Extraction.CampBuilt || Extraction.Walls.width == 0) return;
            BlockValue gate = Block.GetBlockValue(GateBlock);
            if (gate.isair) return;
            foreach (bool west in new[] { true, false })
            {
                Vector3i at = GateAt(west);
                if (w.GetChunkFromWorldPos(at) == null) continue;
                if (w.GetBlock(at).Block.GetBlockName() != WallBlock) continue; // done (or no wall here)
                var clear = new List<BlockChangeInfo>();
                for (int dz = -GateWide / 2; dz <= GateWide / 2; dz++)
                    for (int y = at.y; y < at.y + GateHigh; y++)
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            var c = new Vector3i(at.x + dx, y, at.z + dz);
                            BlockValue b = w.GetBlock(c);
                            if (dx == 0 || !b.isair && !b.Block.shape.IsTerrain()) clear.Add(new BlockChangeInfo(c, BlockValue.Air, MarchingCubes.DensityAir));
                        }
                GameManager.Instance.SetBlocksRPC(clear);
                gate.rotation = (byte)(west ? 1 : 3);
                w.SetBlockRPC(at, gate);
                Log.Out($"[Attrition] Extraction: gate in the {(west ? "west" : "east")} wall at {at}");
            }
        }

        /// <summary>A new prefab of just the cut part, with paint, terrain shape, water and containers.</summary>
        private static Prefab Piece(Prefab pf, RectInt crop)
        {
            var p = new Prefab(new Vector3i(crop.width, pf.size.y, crop.height)) { yOffset = pf.yOffset };
            for (int x = 0; x < crop.width; x++)
                for (int z = 0; z < crop.height; z++)
                    for (int y = 0; y < pf.size.y; y++)
                    {
                        int ox = x + crop.x, oz = z + crop.y;
                        p.SetBlock(x, y, z, pf.GetBlock(ox, y, oz));
                        p.SetDensity(x, y, z, pf.GetDensity(ox, y, oz));
                        p.SetTexture(x, y, z, pf.GetTexture(ox, y, oz));
                        WaterValue wv = pf.GetWater(ox, y, oz);
                        if (wv.HasMass()) p.SetWater(x, y, z, wv);
                    }
            var off = new Vector3i(crop.x, 0, crop.y);
            foreach (var kv in pf.tileEntities)
            {
                Vector3i k = kv.Key - off;
                if (k.x < 0 || k.z < 0 || k.x >= crop.width || k.z >= crop.height) continue;
                TileEntity te = kv.Value.Clone();
                te.localChunkPos = k;
                p.tileEntities[k] = te;
            }
            return p;
        }

        // ------------------------------------------------------------ choosing the site

        /// <summary>
        /// Server, when a world's layout is made: the compound's size from the buildings, and the flattest open forest
        /// ground for it near the middle of the map. Sets the camp; false if the buildings can't be had.
        /// </summary>
        public static bool Choose(World w, out string why)
        {
            why = "";
            var pieces = new List<CampPiece>();
            foreach (string n in Order)
                if (Cut(n, out Prefab pf, out RectInt crop, out string trader) && trader != null)
                    pieces.Add(new CampPiece { Prefab = n, Trader = trader, Crop = crop, YOffset = pf.yOffset });
            if (pieces.Count == 0) { why = "the trader buildings couldn't be loaded"; return false; }

            int row = pieces.Max(p => p.Crop.height);
            int width = pieces.Sum(p => p.Crop.width) + Gap * (pieces.Count - 1) + 2 * Margin;
            int players = Mathf.Max(30, Settings.BuildArea);
            int depth = Margin + players + Plaza + row + Margin;

            DynamicPrefabDecorator dec = GameManager.Instance.GetDynamicPrefabDecorator();
            var avoid = dec?.allPrefabs.Select(pi => Grow(new RectInt(pi.boundingBoxPosition.x, pi.boundingBoxPosition.z, pi.boundingBoxSize.x, pi.boundingBoxSize.z), 10)).ToList() ?? new List<RectInt>();
            HeightMap hm = (w.ChunkCache?.ChunkProvider as ChunkProviderGenerateWorldFromRaw)?.heightMap;
            IBiomeProvider bp = w.ChunkCache?.ChunkProvider?.GetBiomeProvider();
            w.GetWorldExtent(out Vector3i min, out Vector3i max);
            int half = Mathf.Max(256, Mathf.Min(max.x - min.x, max.z - min.z) / 2 - Mathf.Max(width, depth) - 64);
            Vector2Int mid = new Vector2Int((min.x + max.x) / 2, (min.z + max.z) / 2);

            RectInt site = default;
            float bestScore = float.MaxValue;
            for (int x = mid.x - half; x <= mid.x + half - width; x += 32)
                for (int z = mid.y - half; z <= mid.y + half - depth; z += 32)
                {
                    var r = new RectInt(x, z, width, depth);
                    if (avoid.Any(a => a.Overlaps(r))) continue;
                    float score = (r.center - (Vector2)mid).magnitude / 25f;
                    int forest = 0, n = 0;
                    float lo = float.MaxValue, hi = float.MinValue;
                    for (int sx = r.xMin; sx <= r.xMax; sx += 12)
                        for (int sz = r.yMin; sz <= r.yMax; sz += 12)
                        {
                            n++;
                            if (bp?.GetBiomeAt(sx, sz)?.m_BiomeType == BiomeDefinition.BiomeType.PineForest) forest++;
                            if (hm != null) { float h = hm.GetAt(sx - min.x, sz - min.z); lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h); }
                        }
                    if (bp != null && forest < n) score += 400f + (n - forest) * 20f; // the camp is all in the forest if it can be
                    if (hm != null) { score += (hi - lo) * 12f; if (hi - lo > 20f) continue; }
                    if (score < bestScore) { bestScore = score; site = r; }
                }
            if (site.width == 0) { why = "no open ground big enough"; return false; }

            // Lay the compound out in the site: buildings along the north wall, plaza, players to the south.
            int cx = site.x + Margin;
            foreach (CampPiece p in pieces)
            {
                p.At = new Vector3i(cx, 0, site.yMax - Margin - p.Crop.height);
                cx += p.Crop.width + Gap;
            }
            int south = site.y + Margin;
            int yardWidth = Mathf.RoundToInt((site.width - 2 * Margin) * 0.6f);
            Extraction.Pieces.Clear(); Extraction.Pieces.AddRange(pieces);
            Extraction.Walls = site;
            Extraction.BuildArea = new RectInt(site.x + Margin, south, yardWidth, players);
            Extraction.Workshop = new RectInt(site.x + Margin + yardWidth + 4, south, site.width - 2 * Margin - yardWidth - 4, players);
            Extraction.BoardAt = new Vector3i(site.x + site.width / 2, 0, south + players + Plaza / 2);
            Extraction.BoardPlaced = false;
            Extraction.Level = 0;
            Extraction.CampPlanned = true;
            Extraction.CampBuilt = false;
            Extraction.HasCamp = true;
            Extraction.Camp = new Vector3(site.center.x, 0f, site.center.y);
            Extraction.CampRadius = new Vector2(site.width, site.height).magnitude / 2f;
            Extraction.Compound = new BoundsInt();
            why = $"walled compound {site.width} x {site.height} m at {site.x},{site.y} with {pieces.Count} trader buildings";
            return true;
        }

        // ------------------------------------------------------------ building it

        private static ChunkManager.ChunkObserver watch;
        private static bool building;

        /// <summary>Server: while the camp is still to be built and someone is near it, keep all its ground loaded.</summary>
        public static void Watch(World w, bool needed)
        {
            if (!needed)
            {
                if (watch != null) { w.m_ChunkManager.RemoveChunkObserver(watch); watch = null; }
                return;
            }
            if (watch != null || !Extraction.HasCamp) return;
            RectInt r = Extraction.Walls;
            int reach = Mathf.Max(r.width, r.height) / 2 + 32;
            watch = w.m_ChunkManager.AddChunkObserver(new Vector3(r.center.x, 60f, r.center.y), false, Mathf.CeilToInt(reach / 16f) + 1, -1);
            Log.Out("[Attrition] Extraction: loading the camp's ground to build it");
        }

        public static void Forget() { watch = null; building = false; }

        /// <summary>Every chunk of the area loaded and finished by the world generator (trees and all).</summary>
        private static bool Loaded(World w, RectInt r)
        {
            foreach (Chunk c in Chunks(w, r)) if (c == null || c.NeedsDecoration) return false;
            return true;
        }

        private static IEnumerable<Chunk> Chunks(World w, RectInt r)
        {
            for (int cx = World.toChunkXZ(r.xMin); cx <= World.toChunkXZ(r.xMax); cx++)
                for (int cz = World.toChunkXZ(r.yMin); cz <= World.toChunkXZ(r.yMax); cz++)
                    yield return w.GetChunkSync(cx, cz) as Chunk;
        }

        /// <summary>Server: build the compound once its ground is loaded. True once it's built.</summary>
        public static bool Tick(World w)
        {
            if (Extraction.CampBuilt) { Watch(w, false); return true; }
            Watch(w, true);
            if (building || !Loaded(w, Grow(Extraction.Walls, 20))) return false;
            building = true;
            GameManager.Instance.StartCoroutine(Build(w));
            return false;
        }

        private static IEnumerator Build(World w)
        {
            // Block-support physics off while it goes up (pasted bottom to top, a building would fall apart before
            // its walls were in); support is worked out afterwards the way the world generator does it.
            bool physics = GameManager.bPhysicsActive;
            GameManager.bPhysicsActive = false;
            try { yield return BuildSteps(w); }
            finally
            {
                var si = new StabilityInitializer(w);
                foreach (Chunk c in Chunks(w, Grow(Extraction.Walls, 4)))
                    if (c != null) { c.ResetStability(); }
                foreach (Chunk c in Chunks(w, Grow(Extraction.Walls, 4)))
                    if (c != null) si.DistributeStability(c);
                GameManager.bPhysicsActive = physics;
                building = false;
            }
            Extraction.CampBuilt = true;
            Extraction.SaveNow();
            Extraction.CampReady(w);
        }

        private static IEnumerator BuildSteps(World w)
        {
            GameManager gm = GameManager.Instance;
            RectInt r = Extraction.Walls;
            Log.Out($"[Attrition] Extraction: building the camp at {r.x},{r.y} ({r.width} x {r.height} m)");

            // The level: the middle height of the ground.
            var hs = new List<int>();
            for (int x = r.xMin; x < r.xMax; x += 4)
                for (int z = r.yMin; z < r.yMax; z += 4)
                    hs.Add(Ground(w, x, z));
            hs.Sort();
            int level = Extraction.Level > 0 ? Extraction.Level : hs[hs.Count / 2]; // a rebuild keeps the level it had
            Extraction.Level = level;

            BlockValue dirt = Block.GetBlockValue("terrDirt"), top = Block.GetBlockValue("terrForestGround");
            if (top.isair) top = dirt;

            // Level the ground: cut down to it, fill up to it, no trees, no water.
            RectInt flat = Grow(r, 2);
            for (int x = flat.xMin; x < flat.xMax; x++)
            {
                var changes = new List<BlockChangeInfo>();
                NetPackageWaterSet water = NetPackageManager.GetPackage<NetPackageWaterSet>();
                bool wet = false;
                for (int z = flat.yMin; z < flat.yMax; z++)
                {
                    int h = w.GetHeight(x, z);
                    for (int y = level + 1; y <= Mathf.Max(h, level + 1) + 1; y++)
                    {
                        if (!w.GetBlock(x, y, z).isair) changes.Add(new BlockChangeInfo(new Vector3i(x, y, z), BlockValue.Air, MarchingCubes.DensityAir));
                        if (w.GetWater(x, y, z).HasMass()) { water.AddChange(x, y, z, WaterValue.Empty); wet = true; }
                    }
                    for (int y = level - 4; y <= level; y++)
                    {
                        BlockValue b = w.GetBlock(x, y, z);
                        bool terrain = !b.isair && b.Block.shape.IsTerrain();
                        if (y == level || !terrain) changes.Add(new BlockChangeInfo(new Vector3i(x, y, z), y == level ? top : dirt, MarchingCubes.DensityTerrain));
                    }
                }
                gm.SetBlocksRPC(changes);
                if (wet) gm.SetWaterRPC(water);
                if (x % 4 == 0) yield return null;
            }
            yield return null;

            // The traders' buildings.
            foreach (CampPiece p in Extraction.Pieces)
            {
                if (!Cut(p.Prefab, out Prefab pf, out RectInt crop, out _)) continue;
                Prefab piece = Piece(pf, crop);
                p.At = new Vector3i(p.At.x, level + 1 + pf.yOffset, p.At.z);
                piece.CopyIntoRPC(gm, p.At, true);
                p.Pasted = true;
                Log.Out($"[Attrition] Extraction: {p.Prefab} building ({crop.width} x {crop.height}) placed at {p.At}");
                yield return null;
            }

            // The wall, with lanterns along the top.
            BlockValue wall = Block.GetBlockValue(WallBlock), fence = Block.GetBlockValue(FenceBlock), pole = Block.GetBlockValue(PoleBlock), lamp = Block.GetBlockValue(Lantern);
            var ring = new List<BlockChangeInfo>();
            int i = 0;
            foreach (Vector2Int c in Perimeter(r))
            {
                for (int y = level - 3; y <= level + WallHigh; y++) ring.Add(new BlockChangeInfo(new Vector3i(c.x, y, c.y), wall, y <= level ? MarchingCubes.DensityTerrain : MarchingCubes.DensityAir)); // ground density above it shows rock through the wall
                if (++i % 10 == 0 && !lamp.isair) ring.Add(new BlockChangeInfo(new Vector3i(c.x, level + WallHigh + 1, c.y), lamp, MarchingCubes.DensityAir));
            }
            gm.SetBlocksRPC(ring);
            yield return null;

            // A low fence between the plaza and the players' section, open in the middle.
            var line = new List<BlockChangeInfo>();
            int fz = Extraction.BuildArea.yMax + 1, mx = r.x + r.width / 2;
            for (int x = r.xMin + 1; x < r.xMax - 1; x++)
            {
                if (Mathf.Abs(x - mx) <= 4) continue;
                line.Add(new BlockChangeInfo(new Vector3i(x, level + 1, fz), fence, MarchingCubes.DensityAir));
                line.Add(new BlockChangeInfo(new Vector3i(x, level + 2, fz), pole, MarchingCubes.DensityAir));
                if ((x - r.xMin) % 8 == 0 || Mathf.Abs(x - mx) == 5)
                {
                    line.Add(new BlockChangeInfo(new Vector3i(x, level + 3, fz), pole, MarchingCubes.DensityAir));
                    if (!lamp.isair) line.Add(new BlockChangeInfo(new Vector3i(x, level + 4, fz), lamp, MarchingCubes.DensityAir));
                }
            }
            // and one between the build yard and the workshop strip
            int wx = Extraction.Workshop.xMin - 2;
            for (int z = Extraction.BuildArea.yMin; z < Extraction.BuildArea.yMax; z++)
            {
                if (Mathf.Abs(z - (int)Extraction.BuildArea.center.y) <= 3) continue;
                line.Add(new BlockChangeInfo(new Vector3i(wx, level + 1, z), fence, MarchingCubes.DensityAir));
                line.Add(new BlockChangeInfo(new Vector3i(wx, level + 2, z), pole, MarchingCubes.DensityAir));
            }
            gm.SetBlocksRPC(line);
            yield return null;

            // The raid board in the plaza, in a vanilla structure so it's seen across the camp.
            PlaceBoard(w, Extraction.BoardStyle, Extraction.BoardTurn, level);

            Log.Out($"[Attrition] Extraction: camp built at level {level}: {Extraction.Pieces.Count(p => p.Pasted)} trader buildings, wall {r.width} x {r.height}, board at {Extraction.BoardAt}");
        }

        /// <summary>The structures the raid board can stand in (atraid boardstyle). Any other prefab name works too.</summary>
        public static readonly Dictionary<string, string> Styles = new Dictionary<string, string>
        {
            ["busstop"] = "part_bus_stop_04", ["busstop2"] = "part_bus_stop_03", ["departure"] = "part_departure_sign_01",
            ["coffee"] = "part_coffee_stand", ["campsite"] = "part_campsite_01", ["stand"] = "",
        };

        /// <summary>
        /// Server: (re)place the raid board in the middle of the plaza: the chosen vanilla structure (turned a quarter
        /// turn at a time), and the board itself under its roof or in front of it. Takes down what was there before.
        /// </summary>
        public static string PlaceBoard(World w, string style, int turn, int level)
        {
            GameManager gm = GameManager.Instance;
            bool physics = GameManager.bPhysicsActive;
            GameManager.bPhysicsActive = false;
            try
            {
                // Take down the old one: the board, its stand, and the structure it was in.
                var clear = new List<BlockChangeInfo>();
                BoundsInt old = Extraction.BoardPart;
                if (old.size.x > 0)
                    for (int x = old.xMin; x < old.xMax; x++)
                        for (int y = old.yMin; y < old.yMax; y++)
                            for (int z = old.zMin; z < old.zMax; z++)
                                if (y > level && !w.GetBlock(x, y, z).isair) clear.Add(new BlockChangeInfo(new Vector3i(x, y, z), BlockValue.Air, MarchingCubes.DensityAir));
                if (Extraction.BoardPlaced)
                    for (int x = -3; x <= 3; x++)
                        for (int y = -3; y <= 3; y++)
                        {
                            Vector3i q = Extraction.BoardAt + new Vector3i(x, y, 0);
                            string n = w.GetBlock(q).Block.GetBlockName();
                            if (n == BlockAttritionRaidBoard.Name || n == RaidLayout.PostBlock) clear.Add(new BlockChangeInfo(q, BlockValue.Air, MarchingCubes.DensityAir));
                        }
                if (clear.Count > 0) gm.SetBlocksRPC(clear);

                int cx = Extraction.Walls.width > 0 ? Extraction.Walls.x + Extraction.Walls.width / 2 : Extraction.BoardAt.x;
                int cz = Extraction.Walls.width > 0 ? Extraction.BuildArea.yMax + Plaza / 2 + 1 : Extraction.BoardAt.z;
                string name = Styles.TryGetValue(style ?? "", out string n2) ? n2 : style;
                Vector3i spot;
                var pf = new Prefab();
                if (!string.IsNullOrEmpty(name) && pf.Load(name))
                {
                    if (turn % 4 != 0) pf.RotateY(false, turn % 4);
                    var at = new Vector3i(cx - pf.size.x / 2, level + 1 + pf.yOffset, cz - pf.size.z / 2);
                    pf.CopyIntoRPC(gm, at, true);
                    Extraction.BoardPart = new BoundsInt(at.x, at.y, at.z, pf.size.x, pf.size.y, pf.size.z);
                    spot = Spot(w, Extraction.BoardPart, level);
                    BlockValue post2 = Block.GetBlockValue(RaidLayout.PostBlock);
                    var legs = new List<BlockChangeInfo>();
                    for (int y = spot.y - 1; y > level && w.GetBlock(spot.x, y, spot.z).isair; y--)
                    {
                        legs.Add(new BlockChangeInfo(new Vector3i(spot.x, y, spot.z), post2, MarchingCubes.DensityAir));
                        legs.Add(new BlockChangeInfo(new Vector3i(spot.x - 1, y, spot.z), post2, MarchingCubes.DensityAir));
                    }
                    if (legs.Count > 0) gm.SetBlocksRPC(legs);
                }
                else
                {
                    // No structure: the board on a post stand.
                    Extraction.BoardPart = new BoundsInt();
                    Vector3i g = new Vector3i(cx, level, cz);
                    BlockValue post = Block.GetBlockValue(RaidLayout.PostBlock);
                    var stand = new List<BlockChangeInfo>();
                    for (int y = 1; y <= 3; y++)
                    {
                        stand.Add(new BlockChangeInfo(new Vector3i(g.x - 2, g.y + y, g.z), post, MarchingCubes.DensityAir));
                        stand.Add(new BlockChangeInfo(new Vector3i(g.x + 1, g.y + y, g.z), post, MarchingCubes.DensityAir));
                    }
                    stand.Add(new BlockChangeInfo(g + Vector3i.up, post, MarchingCubes.DensityAir));
                    stand.Add(new BlockChangeInfo(g + new Vector3i(-1, 1, 0), post, MarchingCubes.DensityAir));
                    gm.SetBlocksRPC(stand);
                    spot = g + new Vector3i(0, 2, 0);
                    name = "post stand";
                }
                BlockValue board = Block.GetBlockValue(BlockAttritionRaidBoard.Name);
                board.rotation = (byte)(turn % 4);
                w.SetBlockRPC(spot, board);
                Extraction.BoardAt = spot;
                Extraction.BoardPlaced = true;
                Extraction.BoardStyle = style; Extraction.BoardTurn = turn % 4;
                var si = new StabilityInitializer(w);
                RectInt area = new RectInt(cx - 12, cz - 12, 24, 24);
                foreach (Chunk c in Chunks(w, area)) c?.ResetStability();
                foreach (Chunk c in Chunks(w, area)) if (c != null) si.DistributeStability(c);
                return $"raid board in {name} at {spot}";
            }
            finally { GameManager.bPhysicsActive = physics; }
        }

        /// <summary>
        /// Where the board goes in a structure: two cells side by side at eye height with a free cell under each
        /// (its posts) and floor under those, under the structure's roof if it has one, nearest its middle.
        /// </summary>
        private static Vector3i Spot(World w, BoundsInt b, int level)
        {
            Vector3 mid = new Vector3(b.center.x, 0f, b.center.z);
            Vector3i best = new Vector3i(Mathf.RoundToInt(b.center.x), level + 2, b.zMin - 2);
            float bestScore = float.MaxValue;
            bool Air(int x, int y, int z) => w.GetBlock(x, y, z).isair;
            for (int x = b.xMin - 2; x <= b.xMax + 2; x++)
                for (int z = b.zMin - 2; z <= b.zMax + 2; z++)
                    for (int y = level + 2; y <= level + 4; y++)
                    {
                        if (!Air(x, y, z) || !Air(x - 1, y, z) || !Air(x, y - 1, z) || !Air(x - 1, y - 1, z)) continue;
                        if (Air(x, y - 2, z) || Air(x - 1, y - 2, z)) continue; // posts stand on a floor
                        if (!Air(x, y + 1, z) || !Air(x - 1, y + 1, z)) continue; // head room for the board
                        bool roof = false;
                        for (int up = 2; up <= 5 && !roof; up++) roof = !Air(x, y + up, z);
                        float score = Extraction.Flat(new Vector3(x, 0, z) - mid) + (roof ? 0f : 30f);
                        if (score < bestScore) { bestScore = score; best = new Vector3i(x, y, z); }
                    }
            return best;
        }

        public static IEnumerable<Vector2Int> Perimeter(RectInt r)
        {
            for (int x = r.xMin; x < r.xMax; x++) { yield return new Vector2Int(x, r.yMin); yield return new Vector2Int(x, r.yMax - 1); }
            for (int z = r.yMin + 1; z < r.yMax - 1; z++) { yield return new Vector2Int(r.xMin, z); yield return new Vector2Int(r.xMax - 1, z); }
        }

        // ------------------------------------------------------------ rules

        /// <summary>Inside the camp's wall (or its circle, for camps without one).</summary>
        public static bool Inside(Vector3 p)
        {
            RectInt r = Extraction.Walls;
            return r.width > 0 ? p.x >= r.xMin && p.x < r.xMax && p.z >= r.yMin && p.z < r.yMax : Extraction.Flat(p - Extraction.Camp) <= Extraction.CampRadius;
        }

        /// <summary>In camp, only the build yard can be built in.</summary>
        public static bool MayBuild(Vector3i at)
        {
            if (!Extraction.InCamp(at.ToVector3())) return true;
            RectInt r = Extraction.BuildArea;
            if (r.width == 0) return true;
            if (!(at.x >= r.xMin && at.x < r.xMax && at.z >= r.yMin && at.z < r.yMax)) return false;
            // the base's plans: how high it may be built and how deep dug
            int level = Extraction.Level;
            return level <= 0 || (at.y <= level + CampBase.HeightCap() && at.y > level - CampBase.DepthCap());
        }

        /// <summary>Protected like a trader's compound: in a walled camp but not in its build yard.</summary>
        public static bool Protected(Vector3i at) => Extraction.On && Extraction.HasCamp && Extraction.Walls.width > 0 && Extraction.InCamp(at.ToVector3()) && !MayBuild(at);
    }

    /// <summary>The camp outside the build yard can't be damaged or built on (the game's own trader protection).</summary>
    [HarmonyLib.HarmonyPatch(typeof(World), nameof(World.IsWithinTraderArea), new[] { typeof(Vector3i) })]
    public static class Patch_CampProtected
    {
        public static void Postfix(Vector3i _worldBlockPos, ref bool __result)
        {
            if (!__result && RaidCamp.Protected(_worldBlockPos)) __result = true;
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(World), nameof(World.IsWithinTraderArea), new[] { typeof(Vector3i), typeof(Vector3i) })]
    public static class Patch_CampProtectedBox
    {
        public static void Postfix(Vector3i _minPos, Vector3i _maxPos, ref bool __result)
        {
            if (__result || !Extraction.On || Extraction.Walls.width == 0) return;
            if (RaidCamp.Protected(_minPos) || RaidCamp.Protected(_maxPos) || RaidCamp.Protected(new Vector3i(_minPos.x, _minPos.y, _maxPos.z)) || RaidCamp.Protected(new Vector3i(_maxPos.x, _minPos.y, _minPos.z)))
                __result = true;
        }
    }
}
