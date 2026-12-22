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
    }
}
