using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Extraction camp: making it look lived in. Roads of gravel from both gates meet in a paved plaza round the raid
    /// board; from it a street runs along the traders' fronts with a path to each, and a path goes through the build yard
    /// to the utilities. Only the ground's top is changed (its kind, not its shape), so players can still build on it.
    /// Done once for each camp (RaidCamp.Looks).
    /// </summary>
    public static class CampLooks
    {
        private const int RoadHalf = 2; // roads are 5 wide

        /// <summary>Server: lay the roads and plaza if this camp hasn't got them; when the whole camp is loaded.</summary>
        public static void Roads(World w)
        {
            if (RaidCamp.Looks < 1 || RaidCamp.Looks >= 2 || !Extraction.CampBuilt || Extraction.Walls.width == 0) return;
            RectInt r = Extraction.Walls;
            for (int x = r.xMin; x < r.xMax; x += 16)
                for (int z = r.yMin; z < r.yMax; z += 16)
                    if (w.GetChunkFromWorldPos(new Vector3i(x, Extraction.Level, z)) == null) return;

            BlockValue gravel = Block.GetBlockValue("terrGravel"), paving = Block.GetBlockValue("terrAsphalt");
            if (gravel.isair) return;
            if (paving.isair) paving = gravel;
            var paint = new Dictionary<Vector2Int, BlockValue>();
            void Area(int x0, int z0, int x1, int z1, BlockValue b)
            {
                for (int x = Mathf.Min(x0, x1); x <= Mathf.Max(x0, x1); x++)
                    for (int z = Mathf.Min(z0, z1); z <= Mathf.Max(z0, z1); z++)
                        if (x > r.xMin && x < r.xMax - 1 && z > r.yMin && z < r.yMax - 1) paint[new Vector2Int(x, z)] = b;
            }

            RectInt yard = Extraction.BuildArea, shop = Extraction.Workshop;
            Vector3i gw = RaidCamp.GateAt(true), ge = RaidCamp.GateAt(false);
            int mainZ = gw.z;
            Vector3i board = Extraction.BoardAt;
            var pieces = Extraction.Pieces.Where(p => p.Pasted).Select(p => new RectInt(p.At.x, p.At.z, p.Crop.width, p.Crop.height)).ToList();
            int front = pieces.Count > 0 ? pieces.Min(p => p.yMin) : r.yMax - 20; // the traders' fronts

            // The main road, gate to gate.
            Area(gw.x + 1, mainZ - RoadHalf, ge.x - 1, mainZ + RoadHalf, gravel);
            // The plaza round the board, from the main road up toward the traders.
            int plazaTop = Mathf.Min(board.z + 8, front - 5);
            Area(board.x - 10, mainZ - RoadHalf, board.x + 10, plazaTop, paving);
            // The traders' street, and a path from it to each building.
            int streetZ = front - 3;
            if (pieces.Count > 0)
            {
                Area(Mathf.Max(r.xMin + 1, pieces.Min(p => p.xMin) - 2), streetZ - 1, Mathf.Min(r.xMax - 2, pieces.Max(p => p.xMax) + 1), streetZ + 1, gravel);
                foreach (RectInt p in pieces) Area((int)p.center.x - 1, streetZ, (int)p.center.x + 1, p.yMin + 1, gravel);
            }
            // The plaza up to the street.
            Area(board.x - RoadHalf, plazaTop, board.x + RoadHalf, streetZ, gravel);
            // Through the gap in the yard's fence and across the yard to the gap into the utilities strip.
            if (yard.width > 0 && shop.width > 0)
            {
                int midX = r.x + r.width / 2, gapZ = (int)yard.center.y;
                Area(midX - 1, yard.yMax + 1, midX + 1, gapZ - 1, gravel);
                Area(midX - 1, gapZ - 1, shop.xMin + 4, gapZ + 1, gravel);
            }

            var changes = new List<BlockChangeInfo>();
            var gone = new List<BlockChangeInfo>();
            int n = 0;
            // The yard's fence ran right up to the walls, across the gates' southern edge: it stops short of them now.
            int fz = yard.yMax + 1;
            foreach (int x in Enumerable.Range(r.xMin + 1, 5).Concat(Enumerable.Range(r.xMax - 6, 5)))
                for (int y = Extraction.Level + 1; y <= Extraction.Level + 4; y++)
                {
                    string name = w.GetBlock(x, y, fz).Block.GetBlockName();
                    if (name == RaidCamp.FenceBlock || name == RaidCamp.PoleBlock || name == RaidCamp.Lantern)
                        gone.Add(new BlockChangeInfo(new Vector3i(x, y, fz), BlockValue.Air, MarchingCubes.DensityAir));
                }
            foreach (var kv in paint)
                if (Paint(w, kv.Key.x, kv.Key.y, kv.Value, changes, gone)) n++;
            if (gone.Count > 0) GameManager.Instance.SetBlocksRPC(gone);
            if (changes.Count > 0) GameManager.Instance.SetBlocksRPC(changes);
            RaidCamp.Looks = 2;
            Extraction.SaveNow();
            Log.Out($"[Attrition] Extraction: roads and plaza laid ({n} of {paint.Count} columns)");
        }

        /// <summary>
        /// The ground's top in a column becomes b, its shape kept; grass and plants on it go. Not where something is built
        /// on it, or there's no ground near the camp's level.
        /// </summary>
        private static bool Paint(World w, int x, int z, BlockValue b, List<BlockChangeInfo> changes, List<BlockChangeInfo> gone)
        {
            int level = Extraction.Level;
            int t = CampGround.Top(w, x, z, level + 6, level - 6);
            if (t < level - 6) return false;
            for (int y = t + 1; y <= t + 3; y++)
            {
                BlockValue above = w.GetBlock(x, y, z);
                if (above.isair) continue;
                if (!CampGround.Soft(above)) return false;
                var at = new Vector3i(x, y, z);
                gone.Add(new BlockChangeInfo(above.ischild ? at + above.parent : at, BlockValue.Air, MarchingCubes.DensityAir));
            }
            for (int y = t - 1; y <= t; y++)
            {
                BlockValue cur = w.GetBlock(x, y, z);
                if (cur.isair || !cur.Block.shape.IsTerrain()) continue;
                changes.Add(new BlockChangeInfo(new Vector3i(x, y, z), b, w.GetDensity(x, y, z)));
            }
            return true;
        }

        public const string Pillar = "attritionCampWallPillar", Foot = "attritionCampWallBase", Wire = "attritionCampWire", Ladder = "attritionCampLadder";
        private const int PillarEvery = 8;

        /// <summary>
        /// Server, once: the wall dressed. A pillar every PillarEvery blocks (a block higher, standing out a block inside,
        /// a lamp on top, in place of the old lamps along the top), a band of concrete blocks along its foot, barbed wire
        /// along its top, and a bastion each side of each gate, a ladder up its inner face, to look out over the wall from.
        /// </summary>
        public static void Wall(World w)
        {
            if (RaidCamp.Looks < 2 || RaidCamp.Looks >= 3 || !Extraction.CampBuilt || Extraction.Walls.width == 0) return;
            RectInt r = Extraction.Walls;
            for (int x = r.xMin; x < r.xMax; x += 16)
                for (int z = r.yMin; z < r.yMax; z += 16)
                    if (w.GetChunkFromWorldPos(new Vector3i(x, Extraction.Level, z)) == null) return;
            BlockValue pillar = Block.GetBlockValue(Pillar), foot = Block.GetBlockValue(Foot), wire = Block.GetBlockValue(Wire),
                ladder = Block.GetBlockValue(Ladder), lamp = Block.GetBlockValue(RaidCamp.Lantern), pole = Block.GetBlockValue(RaidCamp.PoleBlock);
            if (pillar.isair || foot.isair || wire.isair || ladder.isair) return;
            int level = Extraction.Level, top = level + RaidCamp.WallHigh;
            var gone = new List<BlockChangeInfo>();
            var set = new List<BlockChangeInfo>();
            void Put(int x, int y, int z, BlockValue b) => set.Add(new BlockChangeInfo(new Vector3i(x, y, z), b, MarchingCubes.DensityAir));
            bool Free(int x, int y, int z) => CampGround.Soft(w.GetBlock(x, y, z)) && !w.GetBlock(x, y, z).Block.shape.IsTerrain();

            // The bastions: 3 x 3, a block in from the wall, either side of each gate.
            var bastions = new List<RectInt>();
            int gz = RaidCamp.GateAt(true).z, off = RaidCamp.GateWide / 2 + 2;
            foreach (bool west in new[] { true, false })
                foreach (int side in new[] { -1, 1 })
                {
                    int bx = west ? r.xMin + 1 : r.xMax - 4;
                    int bz = side < 0 ? gz - off - 2 : gz + off;
                    bastions.Add(new RectInt(bx, bz, 3, 3));
                }
            bool NearBastion(int x, int z) => bastions.Any(b => x >= b.xMin - 1 && x <= b.xMax && z >= b.yMin - 1 && z <= b.yMax);
            bool AtGate(Vector2Int c) => (c.x == r.xMin || c.x == r.xMax - 1) && Mathf.Abs(c.y - gz) <= RaidCamp.GateWide / 2 + 1;

            int pillars = 0;
            foreach (Vector2Int c in RaidCamp.Perimeter(r))
            {
                bool ns = c.y == r.yMin || c.y == r.yMax - 1; // the north and south walls run along x
                bool corner = (c.x == r.xMin || c.x == r.xMax - 1) && ns;
                int along = ns ? c.x - r.xMin : c.y - r.yMin;
                // the old lamps along the top go
                if (w.GetBlock(c.x, top + 1, c.y).Block.GetBlockName() == RaidCamp.Lantern) gone.Add(new BlockChangeInfo(new Vector3i(c.x, top + 1, c.y), BlockValue.Air, MarchingCubes.DensityAir));
                if (AtGate(c)) continue;
                if (w.GetBlock(c.x, level + 1, c.y).Block.GetBlockName() == RaidCamp.WallBlock) Put(c.x, level + 1, c.y, foot);
                bool isPillar = corner || along % PillarEvery == 0 && !NearBastion(c.x, c.y);
                if (isPillar)
                {
                    for (int y = level + 2; y <= top + 1; y++) Put(c.x, y, c.y, pillar);
                    if (!lamp.isair) Put(c.x, top + 2, c.y, lamp);
                    // standing out a block on the inside
                    int ix = c.x == r.xMin ? c.x + 1 : c.x == r.xMax - 1 ? c.x - 1 : c.x;
                    int iz = c.y == r.yMin ? c.y + 1 : c.y == r.yMax - 1 ? c.y - 1 : c.y;
                    if (!corner && Free(ix, level + 1, iz)) for (int y = level + 1; y <= top; y++) if (Free(ix, y, iz)) Put(ix, y, iz, y == level + 1 ? foot : pillar);
                    pillars++;
                }
                else if (!NearBastion(c.x, c.y))
                {
                    BlockValue b = wire;
                    b.rotation = (byte)(ns ? 2 : 1);
                    if (Free(c.x, top + 1, c.y)) Put(c.x, top + 1, c.y, b);
                }
            }

            // The bastions: solid to the wall's height, a post with a lamp at each outer corner of the top, a ladder up the inside.
            foreach (RectInt b in bastions)
            {
                bool west = b.xMin == r.xMin + 1;
                for (int x = b.xMin; x < b.xMax; x++)
                    for (int z = b.yMin; z < b.yMax; z++)
                        for (int y = level + 1; y <= top; y++)
                            if (Free(x, y, z)) Put(x, y, z, y == level + 1 ? foot : pillar);
                int far = west ? b.xMax - 1 : b.xMin; // the side toward the camp
                foreach (int z in new[] { b.yMin, b.yMax - 1 })
                {
                    if (Free(far, top + 1, z)) Put(far, top + 1, z, pole);
                    if (Free(far, top + 2, z) && !lamp.isair) Put(far, top + 2, z, lamp);
                }
                int lx = west ? b.xMax : b.xMin - 1, lz = b.yMin + 1;
                BlockValue l = ladder;
                l.rotation = (byte)(west ? 1 : 3); // against the bastion: west of it (1) or east of it (3)
                for (int y = level + 1; y <= top + 1; y++) if (Free(lx, y, lz)) Put(lx, y, lz, l);
            }

            if (gone.Count > 0) GameManager.Instance.SetBlocksRPC(gone);
            if (set.Count > 0) GameManager.Instance.SetBlocksRPC(set);
            RaidCamp.Looks = 3;
            Extraction.SaveNow();
            Log.Out($"[Attrition] Extraction: the wall dressed: {pillars} pillars, {bastions.Count} bastions ({set.Count} blocks)");
        }
    }
}
