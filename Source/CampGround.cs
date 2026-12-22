using System.Collections.Generic;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Shaping the camp's ground smoothly. Terrain set block by block at full density comes out in steps, each a little
    /// cliff the game paints as rock. The game's own ground is part-solid at the surface (TerrainFromRaw.fillDensityInBlock):
    /// a height with a fraction gives the cell at the surface part of its density, and the cell above part of air's, so
    /// slopes come out smooth. Column does the same for any height.
    /// </summary>
    public static class CampGround
    {
        /// <summary>The top of the ground in a column (the highest terrain block), or lo - 1 if none from hi down to lo.</summary>
        public static int Top(World w, int x, int z, int hi, int lo)
        {
            for (int y = hi; y >= lo; y--)
            {
                BlockValue b = w.GetBlock(x, y, z);
                if (!b.isair && b.Block.shape.IsTerrain()) return y;
            }
            return lo - 1;
        }

        /// <summary>
        /// Where the ground's surface really is in a column, in Column's terms: the top terrain block, and how solid it is
        /// (a full block's surface is half a block above its y).
        /// </summary>
        public static float Surface(World w, int x, int z, int hi, int lo)
        {
            int t = Top(w, x, z, hi, lo);
            if (t < lo) return t;
            float f = Mathf.Clamp01(-w.GetDensity(x, t, z) / 128f);
            return t + f - 0.5f;
        }

        /// <summary>Plants and trees can go where the ground is reshaped: they'd only float or be buried.</summary>
        public static bool Soft(BlockValue b)
        {
            if (b.isair || b.Block.shape.IsTerrain() || b.Block is BlockPlant || b.Block is BlockModelTree) return true;
            string m = b.Block.blockMaterial?.id ?? "";
            return m == "Mplants" || m.StartsWith("Mleaves") || m.StartsWith("MtreeWood") || m == "Mtallgrass" || m == "Mcactus" || m == "Mcorn"
                || b.Block.IsTerrainDecoration && b.Block.GetBlockName().StartsWith("rock"); // loose rocks lying about
        }

        /// <summary>
        /// Shape one column from lo to hi to a ground height h (a flat camp at level is h = level). Below it: the column's
        /// own ground (or fill), the top cell surface. Leaves the column alone if anything built stands in that range.
        /// Returns false when it does. A tree reaching into the column is taken out whole: its block goes in gone, which
        /// must be applied before changes (else taking it out would cut into a column already shaped).
        /// </summary>
        public static bool Column(List<BlockChangeInfo> changes, List<BlockChangeInfo> gone, World w, int x, int z, float h, int lo, int hi, BlockValue surface, BlockValue fill)
        {
            for (int y = lo; y <= hi; y++) if (!Soft(w.GetBlock(x, y, z))) return false;
            for (int y = lo; y <= hi; y++)
            {
                BlockValue c = w.GetBlock(x, y, z); // a tree reaching into the column goes, all of it, before the column is set
                if (c.ischild) gone.Add(new BlockChangeInfo(new Vector3i(x, y, z) + c.parent, BlockValue.Air, MarchingCubes.DensityAir));
            }
            float num = h + 0.5f;
            int top = Mathf.FloorToInt(num);
            float f = num - top;
            for (int y = lo; y <= hi; y++)
            {
                var at = new Vector3i(x, y, z);
                BlockValue cur = w.GetBlock(at);
                if (y < top)
                {
                    BlockValue b = y >= top - 1 ? surface : !cur.isair && cur.Block.shape.IsTerrain() ? cur : fill;
                    changes.Add(new BlockChangeInfo(at, b, MarchingCubes.DensityTerrain));
                }
                else if (y == top)
                {
                    sbyte d = (sbyte)(MarchingCubes.DensityTerrain * f);
                    changes.Add(new BlockChangeInfo(at, surface, d == 0 ? (sbyte)-1 : d));
                }
                else if (y == top + 1)
                {
                    sbyte d = (sbyte)(MarchingCubes.DensityAir * (1f - f));
                    changes.Add(new BlockChangeInfo(at, BlockValue.Air, d == 0 ? (sbyte)1 : d));
                }
                else if (!cur.isair || w.GetDensity(x, y, z) < MarchingCubes.DensityAir)
                    changes.Add(new BlockChangeInfo(at, BlockValue.Air, MarchingCubes.DensityAir));
            }
            return true;
        }

        /// <summary>
        /// Take every plant, tree and loose rock out of these columns (lo to hi), trees whole, before the ground is shaped:
        /// a tree taken out takes its other blocks with it, which would cut holes in ground already shaped round it.
        /// </summary>
        public static void Clear(World w, IEnumerable<Vector2Int> cols, int lo, int hi)
        {
            var gone = new List<BlockChangeInfo>();
            var seen = new HashSet<Vector3i>();
            foreach (Vector2Int c in cols)
                for (int y = lo; y <= hi; y++)
                {
                    var at = new Vector3i(c.x, y, c.y);
                    BlockValue b = w.GetBlock(at);
                    if (b.isair || b.Block.shape.IsTerrain() || !Soft(b)) continue;
                    Vector3i root = b.ischild ? at + b.parent : at;
                    if (seen.Add(root)) gone.Add(new BlockChangeInfo(root, BlockValue.Air, MarchingCubes.DensityAir));
                }
            if (gone.Count > 0) GameManager.Instance.SetBlocksRPC(gone);
        }

        public static float Smooth(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }
    }
}
