using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Extraction mode had exfil gates: a helipad set down on levelled ground with flares, smoke and a lit marker. They're
    /// gone from the game, but the ones already built are blocks in the world. Each old exfil spot is kept (saved) until
    /// its ground is loaded; then whatever was built there (the marker, flares and smoke, and the helipad's own blocks in
    /// its footprint) is taken away, the levelled ground left as it is, and the spot forgotten. Server only.
    /// </summary>
    public static class ExfilCleanup
    {
        public static readonly List<Vector3> Spots = new List<Vector3>();
        private const string Part = "part_helipad_01";
        private static readonly string[] Ours = { "attritionExfilMarker", "attritionExfilFlare", "attritionExfilSmoke" };
        private static HashSet<string> partBlocks;
        private static Vector3i partSize;
        private static float every;

        public static void Tick(World w, float dt)
        {
            if (Spots.Count == 0) return;
            every += dt;
            if (every < 5f) return;
            every = 0f;
            if (partBlocks == null && !ReadPart()) { Spots.Clear(); Extraction.SaveNow(); return; }
            bool changed = false;
            foreach (Vector3 s in Spots.ToList())
            {
                int x = Mathf.FloorToInt(s.x), z = Mathf.FloorToInt(s.z);
                int x0 = x - partSize.x / 2 - 1, z0 = z - partSize.z / 2 - 1, x1 = x0 + partSize.x + 1, z1 = z0 + partSize.z + 1; // the footprint the pad was built on, levelled one block wider
                if (!Loaded(w, x0, z0, x1, z1)) continue;
                int removed = Clear(w, x, z, x0, z0, x1, z1);
                Log.Out(removed > 0 ? $"[Attrition] Extraction: took away an old exfil helipad at {x}, {z} ({removed} blocks)" : $"[Attrition] Extraction: no old exfil at {x}, {z} (never built)");
                Spots.Remove(s);
                changed = true;
            }
            if (changed) Extraction.SaveNow();
        }

        private static bool ReadPart()
        {
            var pf = new Prefab();
            if (!pf.Load(Part)) { Log.Warning("[Attrition] Extraction: couldn't read " + Part + "; old exfils left as they are"); return false; }
            partSize = pf.size;
            partBlocks = new HashSet<string>();
            for (int x = 0; x < pf.size.x; x++)
                for (int y = 0; y < pf.size.y; y++)
                    for (int z = 0; z < pf.size.z; z++)
                    {
                        BlockValue b = pf.GetBlock(x, y, z);
                        if (!b.isair && !b.Block.shape.IsTerrain()) partBlocks.Add(b.Block.GetBlockName());
                    }
            return true;
        }

        private static bool Loaded(World w, int x0, int z0, int x1, int z1)
        {
            for (int cx = World.toChunkXZ(x0); cx <= World.toChunkXZ(x1); cx++)
                for (int cz = World.toChunkXZ(z0); cz <= World.toChunkXZ(z1); cz++)
                    if (!(w.GetChunkSync(cx, cz) is Chunk ch) || ch.NeedsDecoration) return false;
            return true;
        }

        private static int Clear(World w, int x, int z, int x0, int z0, int x1, int z1)
        {
            int ground = w.GetHeight(x, z);
            int lo = Mathf.Max(1, ground - 6), hi = Mathf.Min(250, ground + partSize.y + 8);
            // Only where one of ours stands: an exfil never built leaves the town as it is.
            bool built = false;
            for (int px = x0; px <= x1 && !built; px++)
                for (int pz = z0; pz <= z1 && !built; pz++)
                    for (int y = lo; y <= hi; y++)
                        if (Ours.Contains(w.GetBlock(px, y, pz).Block.GetBlockName())) { built = true; break; }
            if (!built) return 0;
            var changes = new List<BlockChangeInfo>();
            var taken = new List<(string n, int y)>();
            for (int px = x0; px <= x1; px++)
                for (int pz = z0; pz <= z1; pz++)
                    for (int y = lo; y <= hi; y++)
                    {
                        BlockValue b = w.GetBlock(px, y, pz);
                        if (b.isair || b.ischild || b.Block.shape.IsTerrain()) continue;
                        string n = b.Block.GetBlockName();
                        if (!Ours.Contains(n) && !partBlocks.Contains(n)) continue;
                        changes.Add(new BlockChangeInfo(new Vector3i(px, y, pz), BlockValue.Air, MarchingCubes.DensityAir));
                        taken.Add((n, y));
                    }
            if (changes.Count > 0)
            {
                var what = taken.GroupBy(t => t.n).Select(g => $"{g.Key} {g.Count()} (y {g.Min(t => t.y)}-{g.Max(t => t.y)})");
                Log.Out($"[Attrition] Extraction: old exfil at {x}, {z}, ground {ground}: {string.Join(", ", what)}");
                GameManager.Instance.SetBlocksRPC(changes);
            }
            return changes.Count;
        }
    }
}
