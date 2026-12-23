using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Extraction mode's districts, laid out from the map so nobody has to set them up: the biggest towns, named by
    /// which way they lie from the middle of the map. Tier comes from the buildings' difficulty, plus one in snow and
    /// wasteland. On each player's game, every district is on the map and the one they marked on the compass.
    /// </summary>
    public static class RaidLayout
    {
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

        /// <summary>Server: lay out the districts from the map. Replaces what was there.</summary>
        public static string Build(World w, int maxZones)
        {
            DynamicPrefabDecorator dec = GameManager.Instance.GetDynamicPrefabDecorator();
            if (dec == null) return "no buildings on this map";

            Vector3 mid = Vector3.zero; // the middle of the map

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

            // The biggest towns, none overlapping each other.
            var chosen = new List<Town>();
            foreach (Town t in towns.OrderByDescending(t => t.Real))
            {
                if (chosen.Count >= maxZones) break;
                if (chosen.Any(o => Extraction.Flat(o.Center - t.Center) < o.Radius + t.Radius + 10f)) continue;
                chosen.Add(t);
            }

            Extraction.Zones.Clear();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Town t in chosen.OrderBy(t => t.Tier).ThenBy(t => Extraction.Flat(t.Center - mid)))
            {
                string name = Name(t, mid);
                for (int i = 2; names.Contains(name); i++) name = Name(t, mid) + " " + i;
                names.Add(name);
                Extraction.Zones.Add(new RaidZone { Name = name, Center = t.Center, Radius = t.Radius, Tier = t.Tier });
            }
            return $"{Extraction.Zones.Count} districts from {towns.Count} towns: " +
                   string.Join(", ", Extraction.Zones.Select(z => $"{z.Name} tier {z.Tier}"));
        }

        private static string Name(Town t, Vector3 from)
        {
            Vector3 d = t.Center - from;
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

        // ---- The districts on the map, and the one you marked on the compass (each player's own game) ----

        private static readonly List<NavObject> shown = new List<NavObject>();
        private static string shownKey;
        private static float check;

        public static void OnUpdate(ref ModEvents.SGameUpdateData _d)
        {
            if (!Extraction.On) { if (shown.Count > 0) Unshow(); return; }
            check += Time.deltaTime;
            if (check < 0.5f) return;
            check = 0f;
            EntityPlayerLocal p = GameManager.Instance?.World?.GetPrimaryPlayer();
            if (p == null || NavObjectManager.Instance == null) return;
            string key = RaidBoardView.Marked + "|" + string.Join(";", Extraction.Zones.Select(z => z.Name + z.Tier + z.Boss + z.Center));
            if (key == shownKey) return;
            Unshow();
            shownKey = key;
            foreach (RaidZone z in Extraction.Zones)
            {
                bool marked = z.Name == RaidBoardView.Marked;
                NavObject nav = NavObjectManager.Instance.RegisterNavObject("waypoint", new Vector3(z.Center.x, p.position.y, z.Center.z), marked ? "ui_game_symbol_quest" : "ui_game_symbol_map_city", hiddenOnCompass: !marked);
                if (nav == null) continue;
                nav.UseOverrideColor = true;
                nav.OverrideColor = marked ? new Color(1f, 0.84f, 0.3f) : TierColor(z.Tier);
                nav.name = $"{z.Name} {z.Stars}" + RaidBoardView.BossText(z.Boss, " - ");
                shown.Add(nav);
            }
        }

        public static Color TierColor(int tier)
        {
            switch (Mathf.Clamp(tier, 1, 5))
            {
                case 1: return new Color(0.55f, 0.95f, 0.55f);
                case 2: return new Color(0.85f, 0.95f, 0.45f);
                case 3: return new Color(1f, 0.75f, 0.35f);
                case 4: return new Color(1f, 0.5f, 0.3f);
                default: return new Color(1f, 0.3f, 0.3f);
            }
        }



        public static void Forget() => Unshow();

        private static void Unshow()
        {
            foreach (NavObject n in shown) NavObjectManager.Instance?.UnRegisterNavObject(n);
            shown.Clear();
            shownKey = null;
        }
    }
}
