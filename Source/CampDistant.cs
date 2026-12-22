using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Extraction camp, on each player's own game: the far-off land is drawn from the world's original height map
    /// (UnityDistantTerrain), and hidden under the chunks the game has marked as shown. The camp levelled a hill; after a
    /// respawn's jump into camp those marks can lag, and the old hill shows through the camp, a ghost with nothing to
    /// stand on. So the far land's heights over the camp are brought down to just under the camp's ground (and eased back
    /// to the land's own outside the wall), and there's no old hill left to show.
    /// </summary>
    public static class CampDistant
    {
        private const int Reach = 14;
        private static string done;

        public static void OnUpdate(ref ModEvents.SGameUpdateData _d)
        {
            if (GameManager.IsDedicatedServer || !Extraction.HasCamp || Extraction.Walls.width == 0 || Extraction.Level <= 0) return;
            UnityDistantTerrain t = UnityDistantTerrainTest.Instance?.unityTerrain;
            if (t?.terrainHeights == null) return;
            string key = $"{Extraction.Walls} {Extraction.Level} {t.GetHashCode()}";
            if (key == done) return;
            done = key;
            try { Apply(t); }
            catch (System.Exception e) { Log.Warning("[Attrition] Extraction: couldn't lower the far land over the camp: " + e.Message); }
        }

        private static void Apply(UnityDistantTerrain t)
        {
            RectInt r = Extraction.Walls;
            UnityDistantTerrain.Config cfg = t.terrainConfig;
            int tile = cfg.DataTileSize, step = cfg.MetersPerHeightPix;
            float under = (Extraction.Level - 1.5f) / cfg.MaxHeight; // just under the camp's ground
            int changed = 0;
            var tiles = new System.Collections.Generic.Dictionary<(int, int), float[,]>();
            for (int x = r.xMin - Reach; x <= r.xMax + Reach; x += step)
                for (int z = r.yMin - Reach; z <= r.yMax + Reach; z += step)
                {
                    float d = Mathf.Max(Mathf.Max(r.xMin - x, x - (r.xMax - 1)), Mathf.Max(r.yMin - z, z - (r.yMax - 1)));
                    // a point on a tile's edge is in both tiles' arrays
                    for (int ex = 0; ex <= 1; ex++)
                        for (int ez = 0; ez <= 1; ez++)
                        {
                            int cx = Mathf.FloorToInt((float)x / tile) - ex, cz = Mathf.FloorToInt((float)z / tile) - ez;
                            int px = (x - cx * tile) / step, pz = (z - cz * tile) / step;
                            if (!tiles.TryGetValue((cx, cz), out float[,] h)) h = t.terrainHeights[cx, cz];
                            if (h == null || pz < 0 || px < 0 || pz >= h.GetLength(0) || px >= h.GetLength(1)) continue;
                            float orig = h[pz, px];
                            float want = d <= 3 ? under : Mathf.Lerp(under, orig, (d - 3f) / (Reach - 3f));
                            if (orig <= want) continue;
                            h[pz, px] = want;
                            tiles[(cx, cz)] = h;
                            changed++;
                        }
                }
            foreach (var kv in tiles)
            {
                UnityDistantTerrain.TerrainAndWater tw = t.terrainTiles?[kv.Key.Item1, kv.Key.Item2];
                if (tw?.terrain != null) tw.terrain.terrainData.SetHeights(0, 0, kv.Value);
            }
            foreach (var v in t.dictChunkHeightsArr.Values) v.isDirty = true; // the shown chunks' cut-outs put back
            t.isAnyTerrainDirty = true;
            Log.Out($"[Attrition] Extraction: far land over the camp lowered to its ground ({changed} points)");
        }
    }
}
