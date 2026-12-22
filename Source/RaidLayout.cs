using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Extraction mode laid out from the map, so nobody has to set it up: the camp goes round the trader nearest the
    /// middle of the map, the raid board beside it, and the zones are the biggest towns, each with an entry facing the
    /// camp and exfil gates round its edge. Tier comes from the buildings' difficulty, plus one in snow and wasteland.
    /// </summary>
    public static class RaidLayout
    {
        public const string ExfilBlock = "attritionExfilMarker", FlareBlock = "attritionExfilFlare", SmokeBlock = "attritionExfilSmoke";
        public const string PostBlock = "attritionBoardPost";
        private const float Link = 70f;          // buildings this close belong to the same town
        private const int MinBuildings = 5;      // real buildings (tier 1+) a town needs
        private const float MinRadius = 50f, MaxRadius = 150f;

        private class Town
        {
            public readonly List<PrefabInstance> Pis = new List<PrefabInstance>();
            public Vector3 Center;
            public float Radius;
            public int Tier, Real;
            public Zone Kind;
        }

        private static Vector3 Mid(PrefabInstance pi) => pi.boundingBoxPosition.ToVector3() + pi.boundingBoxSize.ToVector3() * 0.5f;

        private static bool Counts(PrefabInstance pi) =>
            pi.prefab != null && !pi.prefab.bTraderArea && !pi.name.StartsWith("part_", StringComparison.OrdinalIgnoreCase)
            && pi.boundingBoxSize.x >= 8 && pi.boundingBoxSize.z >= 8;

        /// <summary>Server: lay out camp and zones from the map. Replaces what was there.</summary>
        public static string Build(World w, int maxZones)
        {
            DynamicPrefabDecorator dec = GameManager.Instance.GetDynamicPrefabDecorator();
            if (dec == null) return "no buildings on this map";

            // Camp: a walled compound of all the traders' buildings, on open forest ground near the middle of the map;
            // failing that, round the trader compound nearest the middle.
            Extraction.Pieces.Clear(); Extraction.Walls = Extraction.Workshop = default; Extraction.BuildArea = default;
            if (Extraction.BoardPlaced) Extraction.OldBoards.Add(Extraction.BoardAt);
            bool walled = RaidCamp.Choose(w, out string campWhy);
            Log.Out("[Attrition] Extraction: camp: " + (walled ? campWhy : "no walled compound (" + campWhy + "), using a trader compound"));
            List<TraderArea> traders = dec.GetTraderAreas() ?? new List<TraderArea>();
            Vector3 camp = Vector3.zero;
            float campR = Settings.CampRadius;
            IBiomeProvider bp = w.ChunkCache?.ChunkProvider?.GetBiomeProvider();
            // Forest first: every other biome has a hazard (heat, cold, smoke, radiation) that would follow you into camp.
            bool Forest(TraderArea t) => bp?.GetBiomeAt(t.Position.x + t.PrefabSize.x / 2, t.Position.z + t.PrefabSize.z / 2)?.m_BiomeType == BiomeDefinition.BiomeType.PineForest;
            TraderArea home = traders.OrderBy(t => Forest(t) ? 0 : 1).ThenBy(t => Extraction.Flat(t.Position.ToVector3() + t.PrefabSize.ToVector3() * 0.5f)).FirstOrDefault();
            if (walled) { camp = Extraction.Camp; campR = Extraction.CampRadius; home = null; }
            else if (home != null)
            {
                camp = home.Position.ToVector3() + home.PrefabSize.ToVector3() * 0.5f;
                campR = Mathf.Max(campR, new Vector2(home.PrefabSize.x, home.PrefabSize.z).magnitude * 0.5f + 30f);
            }
            camp.y = 0f;

            // Towns: buildings linked by distance.
            List<PrefabInstance> all = dec.allPrefabs.Where(Counts).ToList();
            var towns = new List<Town>();
            var seen = new HashSet<PrefabInstance>();
            foreach (PrefabInstance start in all)
            {
                if (seen.Contains(start)) continue;
                var town = new Town();
                var queue = new Queue<PrefabInstance>();
                queue.Enqueue(start); seen.Add(start);
                while (queue.Count > 0)
                {
                    PrefabInstance pi = queue.Dequeue();
                    town.Pis.Add(pi);
                    Vector3 m = Mid(pi);
                    foreach (PrefabInstance q in all)
                        if (!seen.Contains(q) && Extraction.Flat(Mid(q) - m) <= Link) { seen.Add(q); queue.Enqueue(q); }
                }
                town.Real = town.Pis.Count(p => p.prefab.DifficultyTier > 0);
                if (town.Real >= MinBuildings) towns.Add(town);
            }

            IBiomeProvider biomes = w.ChunkCache?.ChunkProvider?.GetBiomeProvider();
            foreach (Town t in towns)
            {
                Vector3 c = Vector3.zero;
                foreach (PrefabInstance pi in t.Pis) c += Mid(pi);
                c /= t.Pis.Count; c.y = 0f;
                // Biggest towns are cut down to the part round their middle.
                float r = 0f;
                foreach (PrefabInstance pi in t.Pis)
                {
                    float d = Extraction.Flat(Mid(pi) - c) + new Vector2(pi.boundingBoxSize.x, pi.boundingBoxSize.z).magnitude * 0.5f;
                    if (d <= MaxRadius) r = Mathf.Max(r, d);
                }
                t.Center = c;
                t.Radius = Mathf.Clamp(r + 10f, MinRadius, MaxRadius);
                var tiers = t.Pis.Where(p => p.prefab.DifficultyTier > 0 && Extraction.Flat(Mid(p) - c) <= t.Radius).Select(p => (int)p.prefab.DifficultyTier).ToList();
                float avg = tiers.Count > 0 ? (float)tiers.Average() : 1f;
                int bump = 0;
                var biome = biomes?.GetBiomeAt(Mathf.FloorToInt(c.x), Mathf.FloorToInt(c.z))?.m_BiomeType;
                if (biome == BiomeDefinition.BiomeType.Snow || biome == BiomeDefinition.BiomeType.Wasteland) bump = 1;
                t.Tier = Mathf.Clamp(Mathf.RoundToInt(avg) + bump, 1, 5);
                t.Kind = t.Pis.GroupBy(p => Zones.Classify(p.prefab)).Where(g => g.Key != Zone.Default).OrderByDescending(g => g.Count()).Select(g => g.Key).DefaultIfEmpty(Zone.Default).First();
            }

            // The biggest towns that fit, none overlapping the camp or each other.
            var chosen = new List<Town>();
            foreach (Town t in towns.OrderByDescending(t => t.Real))
            {
                if (chosen.Count >= maxZones) break;
                if (Extraction.Flat(t.Center - camp) < campR + t.Radius + 20f) continue;
                if (chosen.Any(o => Extraction.Flat(o.Center - t.Center) < o.Radius + t.Radius + 10f)) continue;
                chosen.Add(t);
            }

            Extraction.HasCamp = true; Extraction.Camp = camp; Extraction.CampRadius = campR;
            if (!walled)
            {
                Extraction.BoardAt = new Vector3i(Mathf.RoundToInt(camp.x), 0, Mathf.RoundToInt(camp.z));
                Extraction.BoardPlaced = false;
                Extraction.CampPlanned = Extraction.CampBuilt = true; // nothing to build round a vanilla compound
                Extraction.Compound = home == null ? new BoundsInt() : new BoundsInt(home.ProtectPosition, home.ProtectSize);
            }
            Extraction.TradersPlaced = true;
            Extraction.Zones.Clear();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Town t in chosen.OrderBy(t => t.Tier).ThenBy(t => Extraction.Flat(t.Center - camp)))
            {
                Vector3 toCamp = camp - t.Center; toCamp.y = 0f;
                if (toCamp.sqrMagnitude < 1f) toCamp = Vector3.forward;
                toCamp.Normalize();
                string name = Name(t, camp);
                for (int i = 2; names.Contains(name); i++) name = Name(t, camp) + " " + i;
                names.Add(name);
                var z = new RaidZone { Name = name, Center = t.Center, Radius = t.Radius, Tier = t.Tier, Entry = t.Center + toCamp * t.Radius * 0.85f };
                int gates = t.Tier <= 2 ? 3 : 2;
                float baseAngle = Mathf.Atan2(toCamp.z, toCamp.x);
                for (int g = 0; g < gates; g++)
                {
                    float a = baseAngle + Mathf.PI * (gates == 3 ? 0.5f + 0.5f * g : (g == 0 ? 0.65f : 1.35f));
                    z.Exfils.Add(t.Center + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * t.Radius * 0.85f);
                }
                Extraction.Zones.Add(z);
            }
            return $"camp at {(home != null ? "a trader" : "the middle of the map")} ({camp.x:0}, {camp.z:0}) radius {campR:0}; {Extraction.Zones.Count} zones from {towns.Count} towns: " +
                   string.Join(", ", Extraction.Zones.Select(z => $"{z.Name} tier {z.Tier}"));
        }

        private static string Name(Town t, Vector3 camp)
        {
            Vector3 d = t.Center - camp;
            string[] dirs = { "east", "north-east", "north", "north-west", "west", "south-west", "south", "south-east" };
            int i = Mathf.RoundToInt(Mathf.Atan2(d.z, d.x) / (Mathf.PI / 4f));
            string dir = Loc.Get("attritionDir" + i.ToString(), dirs[((i % 8) + 8) % 8]);
            string kind = t.Kind switch
            {
                Zone.Downtown => Loc.Get("attritionRaidKindDowntown", "Downtown"),
                Zone.Commercial => Loc.Get("attritionRaidKindCommercial", "Industrial"),
                Zone.Residential => Loc.Get("attritionRaidKindResidential", "Suburbs"),
                Zone.Rural => Loc.Get("attritionRaidKindRural", "Farmland"),
                Zone.Military => Loc.Get("attritionRaidKindMilitary", "Military"),
                _ => Loc.Get("attritionRaidKindTown", "Town"),
            };
            return $"{kind} {dir}";
        }

        public static readonly string[] TraderClasses = { "npcTraderJoel", "npcTraderRekt", "npcTraderBob", "npcTraderHugh", "npcTraderJen" };

        /// <summary>Open ground inside the compound: spots at the yard's level with room to stand, nearest the middle first.</summary>
        private static List<Vector3i> Spots(World w, BoundsInt c)
        {
            var all = new List<Vector3i>();
            for (int x = c.xMin + 4; x <= c.xMax - 4; x += 2)
                for (int z = c.zMin + 4; z <= c.zMax - 4; z += 2)
                    all.Add(new Vector3i(x, w.GetHeight(x, z), z));
            if (all.Count == 0) return all;
            int ground = all.GroupBy(v => v.y).OrderByDescending(g => g.Count()).First().Key; // the yard: the commonest height
            var mid = new Vector3(c.center.x, 0f, c.center.z);
            return all.Where(v => v.y == ground
                    && w.GetHeight(v.x + 1, v.z) == ground && w.GetHeight(v.x - 1, v.z) == ground
                    && w.GetHeight(v.x, v.z + 1) == ground && w.GetHeight(v.x, v.z - 1) == ground
                    && w.GetBlock(v + Vector3i.up).isair && w.GetBlock(v + new Vector3i(0, 2, 0)).isair && w.GetBlock(v + new Vector3i(1, 1, 0)).isair)
                .OrderBy(v => Extraction.Flat(v.ToVector3() - mid)).ToList();
        }

        /// <summary>
        /// Server, once the compound is loaded: the raid board in the middle of the yard and every trader there isn't
        /// one of yet, spread round the yard. Returns false while the compound isn't loaded.
        /// </summary>
        public static bool FitOut(World w)
        {
            if (Extraction.Walls.width > 0)
            {
                if (!RaidCamp.Tick(w)) return false;
                RemoveOldBoards(w);
                return true;
            }
            BoundsInt c = Extraction.Compound;
            bool hasCompound = c.size.x > 0;
            Vector3i probe = hasCompound ? new Vector3i(Mathf.RoundToInt(c.center.x), 0, Mathf.RoundToInt(c.center.z)) : Extraction.BoardAt;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    if (w.GetChunkFromWorldPos(probe.x + dx * 16 * (hasCompound ? Mathf.CeilToInt(c.size.x / 32f) : 0), 0, probe.z + dz * 16 * (hasCompound ? Mathf.CeilToInt(c.size.z / 32f) : 0)) == null) return false;

            RemoveOldBoards(w);
            List<Vector3i> spots = hasCompound ? Spots(w, c) : new List<Vector3i>();
            var used = new List<Vector3>();
            if (!Extraction.BoardPlaced) PutUpBoard(w, spots, probe);
            return true;
        }

        private static void RemoveOldBoards(World w)
        {
            foreach (Vector3i old in Extraction.OldBoards.ToList())
            {
                if (w.GetChunkFromWorldPos(old) == null) continue;
                for (int x = -3; x <= 3; x++)
                    for (int y = -3; y <= 3; y++)
                    {
                        Vector3i q = old + new Vector3i(x, y, 0);
                        string n = w.GetBlock(q).Block.GetBlockName();
                        if (n == BlockAttritionRaidBoard.Name || n == PostBlock) w.SetBlockRPC(q, BlockValue.Air);
                    }
                Extraction.OldBoards.Remove(old);
            }
        }

        private static void PutUpBoard(World w, List<Vector3i> spots, Vector3i probe)
        {
            {
                // A stand: two legs under the board and a post either side, three high, so it's seen from across the yard.
                bool Room(Vector3i v)
                {
                    for (int x = -2; x <= 1; x++)
                    {
                        if (w.GetHeight(v.x + x, v.z) != v.y) return false;
                        for (int y = 1; y <= 4; y++) if (!w.GetBlock(new Vector3i(v.x + x, v.y + y, v.z)).isair) return false;
                    }
                    return true;
                }
                Vector3i g = spots.FirstOrDefault(Room);
                if (g == Vector3i.zero) g = spots.Count > 0 ? spots[0] : new Vector3i(probe.x, w.GetHeight(probe.x, probe.z), probe.z);
                BlockValue post = Block.GetBlockValue(PostBlock);
                if (!post.isair)
                    for (int y = 1; y <= 3; y++)
                    {
                        w.SetBlockRPC(new Vector3i(g.x - 2, g.y + y, g.z), post); // the board runs from x-1 to x
                        w.SetBlockRPC(new Vector3i(g.x + 1, g.y + y, g.z), post);
                    }
                Vector3i at = g + new Vector3i(0, post.isair ? 1 : 2, 0);
                if (!post.isair) { w.SetBlockRPC(g + Vector3i.up, post); w.SetBlockRPC(g + new Vector3i(-1, 1, 0), post); }
                BlockValue bv = Block.GetBlockValue(BlockAttritionRaidBoard.Name);
                bv.rotation = 0;
                w.SetBlockRPC(at, bv);
                Extraction.BoardAt = at; Extraction.BoardPlaced = true;
                Log.Out($"[Attrition] Extraction: raid board put up at {at}");
            }
        }

        /// <summary>What an exfil looks like: a helipad set down on levelled ground, flares burning at its corners and smoke
        /// rising beside the lit marker you stand at, and its name on the compass.</summary>
        public static readonly (string part, string key, string name)[] ExfilKinds =
        {
            ("part_helipad_01", "attritionExfilHeli", "Helipad exfil"),
        };

        /// <summary>Which kind exfil i of a zone is: the same on the server and every client.</summary>
        public static int ExfilKind(RaidZone z, int i) => 0;

        /// <summary>What exfils were built as before they were all helipads (same order and pick), so an old one can be cleared away.</summary>
        private static readonly string[] OldParts =
            { "part_helipad_01", "part_bus_stop_01", "roadblock_01", "part_armytruck_01", "part_wilderness_filler_02_tent_01", "part_bus_stop_02" };

        private static int OldKind(RaidZone z, int i)
        {
            int h = 17;
            foreach (char c in z.Name ?? "") h = h * 31 + c;
            return (int)((uint)(h + i * 7) % (uint)OldParts.Length);
        }

        private static readonly HashSet<string> exfilChecked = new HashSet<string>();

        private static readonly HashSet<string> exfilWaiting = new HashSet<string>();

        /// <summary>
        /// Server: build each of a zone's exfils that isn't there yet (its chunks have to be loaded and finished):
        /// a spot near the planned one that's fairly flat and clear of buildings, the ground levelled, the part
        /// set down, and the lit marker where you stand to get out. Safe to call again and again.
        /// </summary>
        public static void MarkExfils(World w, RaidZone z)
        {
            BlockValue marker = Block.GetBlockValue(ExfilBlock);
            if (marker.isair) return;
            bool moved = false;
            for (int i = 0; i < z.Exfils.Count; i++)
            {
                Vector3 g = z.Exfils[i];
                int x = Mathf.FloorToInt(g.x), zz = Mathf.FloorToInt(g.z);
                string id = $"{z.Name}#{i}@{x},{zz}";
                if (exfilChecked.Contains(id)) continue;
                var kind = ExfilKinds[ExfilKind(z, i)];
                var pf = new Prefab();
                if (!pf.Load(kind.part)) { if (!HasMarker(w, x, zz)) PlainMarker(w, x, zz, marker); continue; }
                int sx = pf.size.x, sz = pf.size.z;
                if (!Ready(w, x - sx / 2 - 14, zz - sz / 2 - 14, sx + 28, sz + 28))
                {
                    if (exfilWaiting.Add(z.Name + i)) Log.Out($"[Attrition] Raid: exfil {i + 1} of {z.Name} waits for its ground to load");
                    continue;
                }
                exfilWaiting.Remove(z.Name + i);
                Vector2Int c;
                if (HasMarker(w, x, zz))
                {
                    // Built already. An exfil from before they were all helipads (no flares by it) is cleared and built again where it stands.
                    if (HasFlare(w, x, zz)) { exfilChecked.Add(id); continue; }
                    ClearOld(w, z, i, x, zz);
                    c = new Vector2Int(x, zz);
                    Log.Out($"[Attrition] Raid: exfil {i + 1} of {z.Name} was a {OldParts[OldKind(z, i)]}; it becomes a helipad");
                }
                else c = BestSpot(w, x, zz, sx, sz);
                if (c.x != x || c.y != zz) { z.Exfils[i] = new Vector3(c.x + 0.5f, 0f, c.y + 0.5f); moved = true; }
                Vector3i at = Build(w, c.x, c.y, pf, marker, kind.part.Contains("helipad"));
                Flares(w, c.x, c.y, pf, at);
                exfilChecked.Add($"{z.Name}#{i}@{c.x},{c.y}");
                Log.Out($"[Attrition] Raid: {kind.name} {i + 1} of {z.Name} built at {at}");
            }
            if (moved) { Extraction.SaveNow(); Extraction.SendMap(null); shownFor = null; }
        }

        private static bool HasMarker(World w, int x, int z)
        {
            if (w.GetChunkFromWorldPos(x, 0, z) == null) return true; // can't tell: leave it
            int top = w.GetHeight(x, z) + 1;
            for (int y = top; y > top - 10 && y > 1; y--)
                if (w.GetBlock(x, y, z).Block.GetBlockName() == ExfilBlock) return true;
            return false;
        }

        private static bool HasFlare(World w, int x, int z)
        {
            int top = w.GetHeight(x, z) + 1;
            for (int dx = -8; dx <= 8; dx++)
                for (int dz = -8; dz <= 8; dz++)
                    for (int y = top - 6; y <= top + 3; y++)
                        if (w.GetBlock(x + dx, y, z + dz).Block.GetBlockName() == FlareBlock) return true;
            return false;
        }

        /// <summary>Takes away an old exfil's part and marker (everything that isn't ground over its footprint).</summary>
        private static void ClearOld(World w, RaidZone z, int i, int x, int zz)
        {
            var old = new Prefab();
            int sx = 10, sz = 10, sy = 8;
            if (old.Load(OldParts[OldKind(z, i)])) { sx = old.size.x; sz = old.size.z; sy = old.size.y; }
            int ground = RaidCamp.Ground(w, x, zz);
            var changes = new List<BlockChangeInfo>();
            for (int px = x - sx / 2 - 1; px <= x - sx / 2 + sx; px++)
                for (int pz = zz - sz / 2 - 1; pz <= zz - sz / 2 + sz; pz++)
                    for (int y = ground - 3; y <= ground + sy + 3; y++)
                    {
                        BlockValue b = w.GetBlock(px, y, pz);
                        if (!b.isair && !b.Block.shape.IsTerrain()) changes.Add(new BlockChangeInfo(new Vector3i(px, y, pz), BlockValue.Air, MarchingCubes.DensityAir));
                    }
            if (changes.Count > 0) GameManager.Instance.SetBlocksRPC(changes);
        }

        /// <summary>Signal flares on cones at the pad's four corners, and a smoke column beside the marker: seen from far off, day or night.</summary>
        private static void Flares(World w, int x, int z, Prefab pf, Vector3i marker)
        {
            BlockValue flare = Block.GetBlockValue(FlareBlock), smoke = Block.GetBlockValue(SmokeBlock);
            if (flare.isair) return;
            int x0 = x - pf.size.x / 2, z0 = z - pf.size.z / 2;
            var spots = new List<(int x, int z, BlockValue b)>
            {
                (x0 + 1, z0 + 1, flare), (x0 + pf.size.x - 2, z0 + 1, flare),
                (x0 + 1, z0 + pf.size.z - 2, flare), (x0 + pf.size.x - 2, z0 + pf.size.z - 2, flare),
            };
            if (!smoke.isair) spots.Add((marker.x + 2, marker.z, smoke));
            foreach (var s in spots)
            {
                // the first free cell with something under it, from the top of the pad down
                for (int y = marker.y + 2; y > marker.y - 6; y--)
                {
                    if (!w.GetBlock(s.x, y, s.z).isair || w.GetBlock(s.x, y - 1, s.z).isair) continue;
                    w.SetBlockRPC(new Vector3i(s.x, y, s.z), s.b);
                    break;
                }
            }
        }

        private static void PlainMarker(World w, int x, int z, BlockValue marker)
        {
            var at = new Vector3i(x, w.GetHeight(x, z) + 1, z);
            if (w.GetBlock(at).isair) w.SetBlockRPC(at, marker);
        }

        private static bool Ready(World w, int x0, int z0, int sx, int sz)
        {
            for (int cx = World.toChunkXZ(x0); cx <= World.toChunkXZ(x0 + sx); cx++)
                for (int cz = World.toChunkXZ(z0); cz <= World.toChunkXZ(z0 + sz); cz++)
                    if (!(w.GetChunkSync(cx, cz) is Chunk ch) || ch.NeedsDecoration) return false;
            return true;
        }

        /// <summary>Within 12 m of the planned spot: the footprint with the fewest built blocks on it and the flattest ground.</summary>
        private static Vector2Int BestSpot(World w, int x, int z, int sx, int sz)
        {
            Vector2Int best = new Vector2Int(x, z);
            float bestScore = float.MaxValue;
            for (int dx = -12; dx <= 12; dx += 3)
                for (int dz = -12; dz <= 12; dz += 3)
                {
                    int cx = x + dx, cz = z + dz, lo = int.MaxValue, hi = int.MinValue, built = 0;
                    for (int px = cx - sx / 2 - 1; px <= cx - sx / 2 + sx; px += 2)
                        for (int pz = cz - sz / 2 - 1; pz <= cz - sz / 2 + sz; pz += 2)
                        {
                            int gy = RaidCamp.Ground(w, px, pz);
                            BlockValue b = w.GetBlock(px, gy, pz);
                            if (!b.isair && !b.Block.shape.IsTerrain()) { built++; continue; }
                            if (w.GetWater(px, gy + 1, pz).HasMass()) built++;
                            lo = Mathf.Min(lo, gy); hi = Mathf.Max(hi, gy);
                        }
                    float score = built * 10f + (hi >= lo ? hi - lo : 20) * 3f + Mathf.Sqrt(dx * dx + dz * dz);
                    if (score < bestScore) { bestScore = score; best = new Vector2Int(cx, cz); }
                }
            return best;
        }

        /// <summary>Levels the footprint, sets the part down centred on x, z and puts the marker where you stand. Returns the marker's spot.</summary>
        private static Vector3i Build(World w, int x, int z, Prefab pf, BlockValue marker, bool onTop)
        {
            GameManager gm = GameManager.Instance;
            bool physics = GameManager.bPhysicsActive;
            GameManager.bPhysicsActive = false;
            try
            {
                int sx = pf.size.x, sz = pf.size.z, x0 = x - sx / 2, z0 = z - sz / 2;
                var hs = new List<int>();
                for (int px = x0; px < x0 + sx; px += 2)
                    for (int pz = z0; pz < z0 + sz; pz += 2) hs.Add(RaidCamp.Ground(w, px, pz));
                hs.Sort();
                int level = hs[hs.Count / 2];
                BlockValue dirt = Block.GetBlockValue("terrDirt");
                var changes = new List<BlockChangeInfo>();
                for (int px = x0 - 1; px <= x0 + sx; px++)
                    for (int pz = z0 - 1; pz <= z0 + sz; pz++)
                    {
                        int h = w.GetHeight(px, pz);
                        for (int y = level + 1; y <= Mathf.Max(h, level + 1) + 1; y++)
                            if (!w.GetBlock(px, y, pz).isair) changes.Add(new BlockChangeInfo(new Vector3i(px, y, pz), BlockValue.Air, MarchingCubes.DensityAir));
                        BlockValue topb = w.GetBlock(px, level, pz);
                        BlockValue fill = !topb.isair && topb.Block.shape.IsTerrain() ? topb : dirt;
                        for (int y = level - 3; y <= level; y++)
                        {
                            BlockValue b = w.GetBlock(px, y, pz);
                            if (b.isair || !b.Block.shape.IsTerrain()) changes.Add(new BlockChangeInfo(new Vector3i(px, y, pz), y == level ? fill : dirt, MarchingCubes.DensityTerrain));
                        }
                    }
                if (changes.Count > 0) gm.SetBlocksRPC(changes);
                pf.CopyIntoRPC(gm, new Vector3i(x0, level + 1 + pf.yOffset, z0), true);

                // The marker: the first free cell with a floor under it, from the ground up, at the middle.
                Vector3i at = new Vector3i(x, level + 1, z);
                if (onTop)
                {
                    for (int y = level + pf.size.y + 1; y > level; y--)
                        if (w.GetBlock(x, y, z).isair && !w.GetBlock(x, y - 1, z).isair) { at = new Vector3i(x, y, z); break; }
                }
                else
                    for (int y = level + 1; y <= level + 8; y++)
                        if (w.GetBlock(x, y, z).isair && w.GetBlock(x, y + 1, z).isair && !w.GetBlock(x, y - 1, z).isair) { at = new Vector3i(x, y, z); break; }
                if (!w.GetBlock(at).isair) at = new Vector3i(x, w.GetHeight(x, z) + 1, z);
                w.SetBlockRPC(at, marker);

                var si = new StabilityInitializer(w);
                var chunks = new List<Chunk>();
                for (int cx = World.toChunkXZ(x0 - 2); cx <= World.toChunkXZ(x0 + sx + 2); cx++)
                    for (int cz = World.toChunkXZ(z0 - 2); cz <= World.toChunkXZ(z0 + sz + 2); cz++)
                        if (w.GetChunkSync(cx, cz) is Chunk ch) chunks.Add(ch);
                foreach (Chunk ch in chunks) ch.ResetStability();
                foreach (Chunk ch in chunks) si.DistributeStability(ch);
                return at;
            }
            finally { GameManager.bPhysicsActive = physics; }
        }

        // ---- Compass markers for the exfils of the zone you're in (each player's own game) ----

        private static readonly List<NavObject> shown = new List<NavObject>();
        private static RaidZone shownFor;
        private static float check;

        private static NavObject board;
        private static Vector3 boardShownAt;

        public static void OnUpdate(ref ModEvents.SGameUpdateData _d)
        {
            if (!Extraction.On) { if (shown.Count > 0) Unshow(); return; }
            check += Time.deltaTime;
            if (check < 0.5f) return;
            check = 0f;
            EntityPlayerLocal p = GameManager.Instance?.World?.GetPrimaryPlayer();
            ShowBoard(p);
            if (p != null) ShowCamp();
            RaidZone z = p == null || p.IsDead() ? null : Extraction.ZoneAt(p.position);
            bool raid = z != null && RaidClock.InRaid && RaidClock.Zone == z.Name;
            int version = raid ? RaidClock.Version : -1;
            if (z == shownFor && version == shownVersion) return;
            Unshow();
            shownFor = z; shownVersion = version;
            if (z == null || NavObjectManager.Instance == null) return;
            for (int i = 0; i < z.Exfils.Count; i++)
            {
                Vector3 g = z.Exfils[i];
                var kind = ExfilKinds[ExfilKind(z, i)];
                string label = Loc.Get(kind.key, kind.name);
                Color color = new Color(0.4f, 1f, 0.4f);
                if (raid && i < RaidClock.Rules.Count) (label, color) = ExfilRules.Label(i, RaidClock.Rules[i], i < RaidClock.Open.Count && RaidClock.Open[i], label);
                Vector3 at = new Vector3(g.x, p.position.y, g.z);
                NavObject nav = NavObjectManager.Instance.RegisterNavObject("waypoint", at, "ui_game_symbol_run", hiddenOnCompass: false);
                if (nav == null) continue;
                nav.UseOverrideColor = true;
                nav.OverrideColor = color;
                nav.name = label;
                shown.Add(nav);
            }
            if (raid && RaidClock.Switch.HasValue)
            {
                NavObject nav = NavObjectManager.Instance.RegisterNavObject("waypoint", RaidClock.Switch.Value.ToVector3() + new Vector3(0.5f, 1f, 0.5f), "ui_game_symbol_electric_power", hiddenOnCompass: false);
                if (nav != null)
                {
                    nav.UseOverrideColor = true;
                    nav.OverrideColor = new Color(1f, 0.85f, 0.2f);
                    nav.name = Loc.Get("attritionExfilSwitchMark", "Power switch");
                    shown.Add(nav);
                }
            }
        }

        private static int shownVersion = -1;

        /// <summary>The raid board on the map and compass, always.</summary>
        private static void ShowBoard(EntityPlayerLocal p)
        {
            if (NavObjectManager.Instance == null) return;
            Vector3 at = Extraction.BoardPlaced ? Extraction.BoardAt.ToVector3() + new Vector3(0.5f, 1.5f, 0.5f) : Vector3.zero;
            if (board != null && (at == Vector3.zero || at != boardShownAt)) { NavObjectManager.Instance.UnRegisterNavObject(board); board = null; }
            if (board != null || at == Vector3.zero || p == null) return;
            board = NavObjectManager.Instance.RegisterNavObject("waypoint", at, "ui_game_symbol_map_trader", hiddenOnCompass: false);
            if (board == null) return;
            board.UseOverrideColor = true;
            board.OverrideColor = new Color(1f, 0.84f, 0.3f);
            board.name = Loc.Get("attritionRaidBoard", "Raid board");
            boardShownAt = at;
        }

        private static readonly List<NavObject> campMarks = new List<NavObject>();
        private static int campMarksFor = -1;

        /// <summary>The trader houses (map) and the build yard (map and compass).</summary>
        private static void ShowCamp()
        {
            int key = Extraction.Pieces.Count * 7919 + Extraction.BuildArea.GetHashCode() + Extraction.Walls.GetHashCode() * 31;
            if (key == campMarksFor || NavObjectManager.Instance == null) return;
            foreach (NavObject n in campMarks) NavObjectManager.Instance.UnRegisterNavObject(n);
            campMarks.Clear();
            campMarksFor = key;
            foreach (CampPiece h in Extraction.Pieces)
            {
                NavObject n = NavObjectManager.Instance.RegisterNavObject("waypoint", h.Middle, "ui_game_symbol_map_trader", hiddenOnCompass: true);
                if (n == null) continue;
                n.UseOverrideColor = true; n.OverrideColor = new Color(0.55f, 0.85f, 1f);
                n.name = Localization.Get(h.Trader);
                campMarks.Add(n);
            }
            RectInt r = Extraction.BuildArea;
            if (r.width > 0)
            {
                var at = new Vector3(r.center.x, GameManager.Instance.World.GetPrimaryPlayer()?.position.y ?? 60f, r.center.y);
                NavObject n = NavObjectManager.Instance.RegisterNavObject("waypoint", at, "ui_game_symbol_map_house", hiddenOnCompass: false);
                if (n != null)
                {
                    n.UseOverrideColor = true; n.OverrideColor = new Color(0.5f, 1f, 0.5f);
                    n.name = Loc.Get("attritionBuildYard", "Build yard");
                    campMarks.Add(n);
                }
            }
        }

        public static void Forget()
        {
            Unshow();
            if (board != null) NavObjectManager.Instance?.UnRegisterNavObject(board);
            board = null;
            foreach (NavObject n in campMarks) NavObjectManager.Instance?.UnRegisterNavObject(n);
            campMarks.Clear(); campMarksFor = -1;
        }

        private static void Unshow()
        {
            foreach (NavObject n in shown) NavObjectManager.Instance?.UnRegisterNavObject(n);
            shown.Clear();
            shownFor = null;
        }
    }
}
