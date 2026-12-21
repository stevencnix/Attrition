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
        public const string ExfilBlock = "attritionExfilMarker";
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

            // Camp: the trader nearest the middle of the map.
            List<TraderArea> traders = dec.GetTraderAreas() ?? new List<TraderArea>();
            Vector3 camp = Vector3.zero;
            float campR = Settings.CampRadius;
            TraderArea home = traders.OrderBy(t => Extraction.Flat(t.Position.ToVector3() + t.PrefabSize.ToVector3() * 0.5f)).FirstOrDefault();
            if (home != null)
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
            Extraction.BoardAt = home != null
                ? new Vector3i(home.Position.x + home.PrefabSize.x + 4, 0, home.Position.z + home.PrefabSize.z / 2)
                : new Vector3i(Mathf.RoundToInt(camp.x) + 4, 0, Mathf.RoundToInt(camp.z));
            Extraction.BoardPlaced = false;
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

        /// <summary>Server, at drop-in (the zone is loaded): a lit barricade at each exfil gate.</summary>
        public static void MarkExfils(World w, RaidZone z)
        {
            BlockValue bv = Block.GetBlockValue(ExfilBlock);
            if (bv.isair) return;
            foreach (Vector3 g in z.Exfils)
            {
                int x = Mathf.FloorToInt(g.x), zz = Mathf.FloorToInt(g.z);
                if (w.GetChunkFromWorldPos(x, 0, zz) == null) continue;
                var at = new Vector3i(x, w.GetHeight(x, zz) + 1, zz);
                if (w.GetBlock(at).Block.GetBlockName() == ExfilBlock || w.GetBlock(at - new Vector3i(0, 1, 0)).Block.GetBlockName() == ExfilBlock) continue;
                if (!w.GetBlock(at).isair) continue;
                w.SetBlockRPC(at, bv);
            }
        }

        // ---- Compass markers for the exfils of the zone you're in (each player's own game) ----

        private static readonly List<NavObject> shown = new List<NavObject>();
        private static RaidZone shownFor;
        private static float check;

        public static void OnUpdate(ref ModEvents.SGameUpdateData _d)
        {
            if (!Extraction.On) { if (shown.Count > 0) Unshow(); return; }
            check += Time.deltaTime;
            if (check < 0.5f) return;
            check = 0f;
            EntityPlayerLocal p = GameManager.Instance?.World?.GetPrimaryPlayer();
            RaidZone z = p == null || p.IsDead() ? null : Extraction.ZoneAt(p.position);
            if (z == shownFor) return;
            Unshow();
            shownFor = z;
            if (z == null || NavObjectManager.Instance == null) return;
            string label = Loc.Get("attritionExfilMarker", "Exfil");
            foreach (Vector3 g in z.Exfils)
            {
                Vector3 at = new Vector3(g.x, p.position.y, g.z);
                NavObject nav = NavObjectManager.Instance.RegisterNavObject("waypoint", at, "ui_game_symbol_run", hiddenOnCompass: false);
                if (nav == null) continue;
                nav.UseOverrideColor = true;
                nav.OverrideColor = new Color(0.4f, 1f, 0.4f);
                nav.name = label;
                shown.Add(nav);
            }
        }

        private static void Unshow()
        {
            foreach (NavObject n in shown) NavObjectManager.Instance?.UnRegisterNavObject(n);
            shown.Clear();
            shownFor = null;
        }
    }
}
