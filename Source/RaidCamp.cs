using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Attrition
{
    /// <summary>A trader's own house in camp.</summary>
    public class TraderHut
    {
        public string Trader;     // entity class, e.g. npcTraderBob
        public Vector3i Origin;   // lowest corner of the footprint; y = floor level
        public int Door;          // 0 +x, 1 -x, 2 +z, 3 -z
        public bool Built;
        public const int Size = 7;
        public Vector3 Middle => new Vector3(Origin.x + Size / 2 + 0.5f, Origin.y + 1.05f, Origin.z + Size / 2 + 0.5f);
        public RectInt Rect => new RectInt(Origin.x, Origin.z, Size, Size);
    }

    /// <summary>
    /// Extraction camp, built once its ground is loaded: every trader the compound lacks gets a house of its own
    /// round the compound, and there's a fenced build yard with lanterns, the only place in camp players can build.
    /// </summary>
    public static class RaidCamp
    {
        public const string WallBlock = "attritionHutWall", FenceBlock = "attritionFenceWall", PoleBlock = "attritionFencePole", Lantern = "lanternDecorLightYellow";

        private static bool Clearable(BlockValue b) => b.isair || b.Block is BlockPlant || b.Block.IsTerrainDecoration;

        /// <summary>Top of the solid ground (or floor) at a column, under grass, bushes and trees.</summary>
        public static int Ground(World w, int x, int z)
        {
            int y = w.GetHeight(x, z);
            while (y > 1 && Clearable(w.GetBlock(x, y, z))) y--;
            return y;
        }

        private static bool Loaded(World w, int x0, int z0, int x1, int z1)
        {
            for (int x = x0; x <= x1 + 15; x += 16)
                for (int z = z0; z <= z1 + 15; z += 16)
                    if (w.GetChunkFromWorldPos(Mathf.Min(x, x1), 0, Mathf.Min(z, z1)) == null) return false;
            return true;
        }

        private static RectInt Grow(RectInt r, int by) => new RectInt(r.x - by, r.y - by, r.width + 2 * by, r.height + 2 * by);

        /// <summary>The trader the compound came with, from its building's name (trader_bob and so on).</summary>
        private static string HomeTrader(DynamicPrefabDecorator dec, RectInt compound)
        {
            if (dec == null || compound.width == 0) return null;
            var c = new Vector2Int(compound.x + compound.width / 2, compound.y + compound.height / 2);
            foreach (PrefabInstance pi in dec.allPrefabs)
            {
                if (pi.prefab == null || !pi.prefab.bTraderArea) continue;
                var r = new RectInt(pi.boundingBoxPosition.x, pi.boundingBoxPosition.z, pi.boundingBoxSize.x, pi.boundingBoxSize.z);
                if (!r.Contains(c)) continue;
                string n = (pi.name ?? "").ToLowerInvariant();
                foreach (string t in RaidLayout.TraderClasses)
                    if (n.Contains(t.Substring("npcTrader".Length).ToLowerInvariant())) return t;
            }
            return null;
        }

        /// <summary>
        /// Server: decide where the houses and the build yard go. False while the ground round the camp isn't loaded.
        /// </summary>
        private static ChunkManager.ChunkObserver watch;

        /// <summary>
        /// Server: while the camp is still to be built and someone is near it, keep all its ground loaded (the houses
        /// and the yard can be further out than a player sees). Let go once it's built.
        /// </summary>
        public static void Watch(World w, bool needed)
        {
            if (!needed)
            {
                if (watch != null) { w.m_ChunkManager.RemoveChunkObserver(watch); watch = null; }
                return;
            }
            if (watch != null || !Extraction.HasCamp) return;
            if (!w.Players.list.Any(p => Extraction.Flat(p.position - Extraction.Camp) < Extraction.CampRadius + 100f)) return;
            BoundsInt cb = Extraction.Compound;
            int reach = Mathf.Max(cb.size.x, cb.size.z) / 2 + Settings.BuildArea + 45 + 16;
            Vector3 at = cb.size.x > 0 ? new Vector3(cb.center.x, 60f, cb.center.z) : Extraction.Camp + new Vector3(0f, 60f, 0f);
            watch = w.m_ChunkManager.AddChunkObserver(at, false, Mathf.CeilToInt(reach / 16f) + 1, -1);
            Log.Out("[Attrition] Extraction: loading the camp's ground to build it");
        }

        public static void Forget() { watch = null; }

        public static bool Plan(World w)
        {
            BoundsInt cb = Extraction.Compound;
            bool has = cb.size.x > 0;
            RectInt compound = has ? new RectInt(cb.x, cb.z, cb.size.x, cb.size.z) : new RectInt(Mathf.RoundToInt(Extraction.Camp.x), Mathf.RoundToInt(Extraction.Camp.z), 0, 0);
            Vector2 mid = compound.center;
            int yard = Settings.BuildArea;
            int reach = Mathf.Max(compound.width, compound.height) / 2 + yard + 45;
            int x0 = Mathf.RoundToInt(mid.x) - reach, z0 = Mathf.RoundToInt(mid.y) - reach, x1 = Mathf.RoundToInt(mid.x) + reach, z1 = Mathf.RoundToInt(mid.y) + reach;
            if (!Loaded(w, x0, z0, x1, z1)) return false;

            DynamicPrefabDecorator dec = GameManager.Instance.GetDynamicPrefabDecorator();
            var avoid = new List<RectInt>();
            if (dec != null)
                foreach (PrefabInstance pi in dec.allPrefabs)
                {
                    var r = new RectInt(pi.boundingBoxPosition.x, pi.boundingBoxPosition.z, pi.boundingBoxSize.x, pi.boundingBoxSize.z);
                    if (has && r.Overlaps(compound)) continue; // the compound itself: its yard is checked block by block
                    if (r.xMax < x0 - 20 || r.xMin > x1 + 20 || r.yMax < z0 - 20 || r.yMin > z1 + 20) continue;
                    avoid.Add(Grow(r, 2));
                }

            string home = HomeTrader(dec, compound);
            var taken = new HashSet<string>();
            if (home != null) taken.Add(home);
            var huts = new List<TraderHut>();
            var used = new List<RectInt>();
            if (has) used.Add(Grow(compound, 0));

            // Houses: nearest the compound first, inside its yard if there's room, else round it.
            var order = new List<Vector2Int>();
            for (int x = x0; x <= x1; x += 2)
                for (int z = z0; z <= z1; z += 2)
                    order.Add(new Vector2Int(x, z));
            order.Sort((a, b) => (a - mid).sqrMagnitude.CompareTo((b - mid).sqrMagnitude));
            foreach (string t in RaidLayout.TraderClasses)
            {
                if (taken.Contains(t)) continue;
                foreach (Vector2Int p in order)
                {
                    if (!HutFits(w, p.x, p.y, compound, has, avoid, used, out int floor)) continue;
                    var h = new TraderHut { Trader = t, Origin = new Vector3i(p.x, floor, p.y) };
                    Vector2 d = mid - h.Rect.center;
                    h.Door = Mathf.Abs(d.x) >= Mathf.Abs(d.y) ? (d.x > 0 ? 0 : 1) : (d.y > 0 ? 2 : 3);
                    huts.Add(h);
                    used.Add(Grow(h.Rect, 3));
                    break;
                }
            }

            // The build yard: the flattest open square near the compound.
            RectInt best = default;
            float bestScore = float.MaxValue;
            for (int size = yard; size >= 20 && bestScore == float.MaxValue; size -= 10)
                for (int x = x0; x <= x1 - size; x += 4)
                    for (int z = z0; z <= z1 - size; z += 4)
                    {
                        var r = new RectInt(x, z, size, size);
                        RectInt g = Grow(r, 3);
                        if (avoid.Any(a => a.Overlaps(g)) || used.Any(u => u.Overlaps(g))) continue;
                        int lo = int.MaxValue, hi = int.MinValue, wet = 0, n = 0;
                        for (int sx = r.xMin; sx < r.xMax; sx += 3)
                            for (int sz = r.yMin; sz < r.yMax; sz += 3)
                            {
                                int y = Ground(w, sx, sz);
                                lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y); n++;
                                if (w.IsWater(sx, y + 1, sz)) wet++;
                            }
                        if (hi - lo > 12 || wet > n / 30) continue;
                        float score = (hi - lo) * 4f + (r.center - mid).magnitude;
                        if (score < bestScore) { bestScore = score; best = r; }
                    }

            Extraction.Huts.Clear(); Extraction.Huts.AddRange(huts);
            Extraction.BuildArea = best;
            Extraction.CampPlanned = true;
            Extraction.CampBuilt = false;

            // The camp reaches round all of it.
            float far = 30f;
            var corners = new List<Vector2>();
            if (has) corners.AddRange(new[] { new Vector2(compound.xMin, compound.yMin), new Vector2(compound.xMax, compound.yMax), new Vector2(compound.xMin, compound.yMax), new Vector2(compound.xMax, compound.yMin) });
            foreach (TraderHut h in huts) { corners.Add(h.Rect.min); corners.Add(h.Rect.max); }
            if (best.width > 0) corners.AddRange(new[] { best.min, best.max, new Vector2(best.xMin, best.yMax), new Vector2(best.xMax, best.yMin) });
            Vector2 cc = new Vector2(Extraction.Camp.x, Extraction.Camp.z);
            foreach (Vector2 c in corners) far = Mathf.Max(far, (c - cc).magnitude);
            Extraction.CampRadius = Mathf.Max(Settings.CampRadius, far + 15f);
            foreach (RaidZone z in Extraction.Zones) // never into a zone
                Extraction.CampRadius = Mathf.Min(Extraction.CampRadius, Mathf.Max(Settings.CampRadius, Extraction.Flat(z.Center - Extraction.Camp) - z.Radius - 10f));
            Log.Out($"[Attrition] Extraction: camp planned: {huts.Count} trader houses ({(home ?? "no compound trader")} has the compound), build yard {(best.width > 0 ? $"{best.width} m at {best.x},{best.y}" : "none found")}, camp radius {Extraction.CampRadius:0}");
            return true;
        }

        private static bool HutFits(World w, int x0, int z0, RectInt compound, bool has, List<RectInt> avoid, List<RectInt> used, out int floor)
        {
            floor = 0;
            var r = new RectInt(x0, z0, TraderHut.Size, TraderHut.Size);
            RectInt g = Grow(r, 1);
            if (avoid.Any(a => a.Overlaps(g))) return false;
            bool inside = has && compound.Contains(Vector2Int.FloorToInt(r.min)) && compound.Contains(Vector2Int.FloorToInt(r.max));
            if (used.Skip(has ? 1 : 0).Any(u => u.Overlaps(g))) return false;
            if (has && !inside && Grow(compound, 2).Overlaps(g)) return false; // not across the compound's wall
            int lo = int.MaxValue, hi = int.MinValue;
            for (int x = g.xMin; x < g.xMax; x++)
                for (int z = g.yMin; z < g.yMax; z++)
                {
                    int y = Ground(w, x, z);
                    lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
                    if (hi - lo > 2) return false;
                    if (w.IsWater(x, y + 1, z)) return false;
                }
            floor = hi;
            for (int x = r.xMin; x < r.xMax; x++)
                for (int z = r.yMin; z < r.yMax; z++)
                    for (int y = floor + 1; y <= floor + 5; y++)
                        if (!Clearable(w.GetBlock(x, y, z))) return false;
            return true;
        }

        private static void Set(World w, int x, int y, int z, BlockValue bv) => w.SetBlockRPC(new Vector3i(x, y, z), bv);

        /// <summary>Server: put up the houses and the yard fence, and bring each trader to its house.</summary>
        public static void Build(World w)
        {
            BlockValue wall = Block.GetBlockValue(WallBlock), fence = Block.GetBlockValue(FenceBlock), pole = Block.GetBlockValue(PoleBlock), lamp = Block.GetBlockValue(Lantern);
            if (wall.isair || fence.isair || pole.isair) { Log.Warning("[Attrition] Extraction: camp blocks missing from blocks.xml"); Extraction.CampBuilt = true; return; }

            foreach (TraderHut h in Extraction.Huts.Where(h => !h.Built))
            {
                int fy = h.Origin.y, n = TraderHut.Size, mid = n / 2;
                for (int dx = 0; dx < n; dx++)
                    for (int dz = 0; dz < n; dz++)
                    {
                        int x = h.Origin.x + dx, z = h.Origin.z + dz;
                        for (int y = Ground(w, x, z) + 1; y <= fy; y++) Set(w, x, y, z, wall); // a level floor
                        bool edge = dx == 0 || dz == 0 || dx == n - 1 || dz == n - 1;
                        bool door = h.Door switch
                        {
                            0 => dx == n - 1 && (dz == mid || dz == mid - 1),
                            1 => dx == 0 && (dz == mid || dz == mid - 1),
                            2 => dz == n - 1 && (dx == mid || dx == mid - 1),
                            _ => dz == 0 && (dx == mid || dx == mid - 1),
                        };
                        for (int y = fy + 1; y <= fy + 3; y++)
                            Set(w, x, y, z, edge && !(door && y <= fy + 2) ? wall : BlockValue.Air);
                        Set(w, x, fy + 4, z, wall); // roof
                        for (int y = fy + 5; y <= fy + 6; y++) if (Clearable(w.GetBlock(x, y, z))) Set(w, x, y, z, BlockValue.Air);
                    }
                if (!lamp.isair)
                {
                    Set(w, h.Origin.x + 1, fy + 1, h.Origin.z + 1, lamp);
                    Set(w, h.Origin.x + n - 2, fy + 1, h.Origin.z + n - 2, lamp);
                    Set(w, h.Origin.x + mid, fy + 5, h.Origin.z + mid, lamp);
                }
                h.Built = true;
            }

            RectInt r = Extraction.BuildArea;
            if (r.width > 0)
            {
                Vector2 to = (Extraction.Compound.size.x > 0 ? new Vector2(Extraction.Compound.center.x, Extraction.Compound.center.z) : new Vector2(Extraction.Camp.x, Extraction.Camp.z)) - r.center;
                int gateSide = Mathf.Abs(to.x) >= Mathf.Abs(to.y) ? (to.x > 0 ? 0 : 1) : (to.y > 0 ? 2 : 3);
                int i = 0;
                foreach (Vector2Int c in Perimeter(r))
                {
                    i++;
                    bool gate = GateAt(r, gateSide, c, 0), gatePost = GateAt(r, gateSide, c, 1) && !gate;
                    bool corner = (c.x == r.xMin || c.x == r.xMax - 1) && (c.y == r.yMin || c.y == r.yMax - 1);
                    int g = Ground(w, c.x, c.y);
                    if (gate)
                    {
                        for (int y = g + 1; y <= g + 3; y++) if (Clearable(w.GetBlock(c.x, y, c.y))) Set(w, c.x, y, c.y, BlockValue.Air);
                        continue;
                    }
                    Set(w, c.x, g + 1, c.y, fence);
                    Set(w, c.x, g + 2, c.y, pole);
                    if (corner || gatePost || i % 8 == 0)
                    {
                        Set(w, c.x, g + 3, c.y, pole);
                        if (!lamp.isair) Set(w, c.x, g + 4, c.y, lamp);
                    }
                    else if (Clearable(w.GetBlock(c.x, g + 3, c.y))) Set(w, c.x, g + 3, c.y, BlockValue.Air);
                }
            }

            PlaceTraders(w);
            Extraction.CampBuilt = true;
            Log.Out($"[Attrition] Extraction: camp built: {Extraction.Huts.Count} trader houses, build yard {(r.width > 0 ? r.width + " m" : "none")}");
        }

        private static IEnumerable<Vector2Int> Perimeter(RectInt r)
        {
            for (int x = r.xMin; x < r.xMax; x++) { yield return new Vector2Int(x, r.yMin); yield return new Vector2Int(x, r.yMax - 1); }
            for (int z = r.yMin + 1; z < r.yMax - 1; z++) { yield return new Vector2Int(r.xMin, z); yield return new Vector2Int(r.xMax - 1, z); }
        }

        /// <summary>A 4-wide gate in the middle of one side (plus one more each way for its posts).</summary>
        private static bool GateAt(RectInt r, int side, Vector2Int c, int extra)
        {
            int mx = r.xMin + r.width / 2, mz = r.yMin + r.height / 2;
            return side switch
            {
                0 => c.x == r.xMax - 1 && c.y >= mz - 2 - extra && c.y < mz + 2 + extra,
                1 => c.x == r.xMin && c.y >= mz - 2 - extra && c.y < mz + 2 + extra,
                2 => c.y == r.yMax - 1 && c.x >= mx - 2 - extra && c.x < mx + 2 + extra,
                _ => c.y == r.yMin && c.x >= mx - 2 - extra && c.x < mx + 2 + extra,
            };
        }

        /// <summary>Server: each house's trader stands in it, facing the door (moved there if it's already in camp).</summary>
        public static void PlaceTraders(World w)
        {
            foreach (TraderHut h in Extraction.Huts)
            {
                int cls = EntityClass.FromString(h.Trader);
                if (!EntityClass.list.ContainsKey(cls)) continue;
                Vector3 at = h.Middle;
                Vector3 door = h.Door switch { 0 => Vector3.right, 1 => Vector3.left, 2 => Vector3.forward, _ => Vector3.back };
                float yaw = Mathf.Atan2(door.x, door.z) * Mathf.Rad2Deg;
                Entity t = w.Entities.list.FirstOrDefault(e => e is EntityTrader && e.entityClass == cls && Extraction.Flat(e.position - Extraction.Camp) <= Extraction.CampRadius + 30f);
                if (t != null)
                {
                    if (Extraction.Flat(t.position - at) > 1.5f) { t.SetPosition(at); t.SetRotation(new Vector3(0f, yaw, 0f)); }
                    continue;
                }
                t = EntityFactory.CreateEntity(cls, at, new Vector3(0f, yaw, 0f));
                t.SetSpawnerSource(EnumSpawnerSource.StaticSpawner);
                w.SpawnEntityInWorld(t);
            }
        }

        /// <summary>In camp, building only goes in the build yard (when the camp has one).</summary>
        public static bool MayBuild(Vector3i at)
        {
            if (!Extraction.InCamp(at.ToVector3())) return true;
            RectInt r = Extraction.BuildArea;
            if (r.width == 0) return true;
            return at.x > r.xMin && at.x < r.xMax - 1 && at.z > r.yMin && at.z < r.yMax - 1;
        }
    }
}
