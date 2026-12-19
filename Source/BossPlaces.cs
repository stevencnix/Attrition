using System;
using System.Collections.Generic;
using System.Linq;

namespace Attrition
{
    /// <summary>
    /// Which boss goes where. Each kind keeps to places that suit it, every kind turns up before they repeat (where
    /// the map has room for it), and none gets much commoner than the rest. A town's boss may hold any district
    /// there that suits it, so a downtown in every town doesn't mean the same three everywhere.
    /// A new kind needs a line in Fits. Those of the biomes and the blood moon aren't dealt: BossWilds has them.
    /// </summary>
    public static class BossPlaces
    {
        private static readonly Dictionary<BossKind, Zone[]> Fits = new Dictionary<BossKind, Zone[]>
        {
            [BossKind.Warden] = new[] { Zone.Military },
            [BossKind.Caller] = new[] { Zone.Downtown },
            [BossKind.Shade] = new[] { Zone.Downtown },
            [BossKind.Conductor] = new[] { Zone.Downtown },
            [BossKind.Furnace] = new[] { Zone.Commercial },
            [BossKind.Butcher] = new[] { Zone.Commercial, Zone.Rural },
            [BossKind.Matron] = new[] { Zone.Residential },
            [BossKind.Brood] = new[] { Zone.Residential },
            [BossKind.Quarryman] = new[] { Zone.Rural },
            [BossKind.Stalker] = new Zone[0], // it hunts: roamers only, if there are any
        };

        /// <summary>How many kinds are dealt. More of them than a save knows, and it's dealt again.</summary>
        public static int Kinds => Fits.Count;

        public class Spot
        {
            public bool Roams;
            public Zone Now;                              // where it is
            public HashSet<Zone> Can = new HashSet<Zone>(); // what else its town has
            public BossKind Kind;                         // the answer
        }

        public static bool Suits(BossKind kind, Zone zone) => Fits.TryGetValue(kind, out Zone[] z) && z.Contains(zone);

        /// <summary>Gives each open spot its kind. kept: the kinds of those already hurt, which stay as they are.</summary>
        public static void Deal(List<Spot> open, IEnumerable<BossKind> kept, Random dice)
        {
            BossKind[] all = Fits.Keys.ToArray();
            var used = all.ToDictionary(k => k, k => 0);
            foreach (BossKind k in kept) if (used.ContainsKey(k)) used[k]++;
            bool roamers = open.Any(s => s.Roams);
            bool Ok(BossKind k, Spot s) => s.Roams || s.Can.Any(z => Suits(k, z)) || k == BossKind.Stalker && !roamers;

            // One of each first. A kind that finds its place taken asks whoever has it to move over.
            List<Spot> spots = open.OrderBy(_ => dice.Next()).ToList();
            var got = new Dictionary<Spot, BossKind>();
            bool Place(BossKind k, HashSet<Spot> asked)
            {
                foreach (Spot s in spots.Where(s => Ok(k, s)).OrderBy(s => s.Roams ? 2 : Suits(k, s.Now) ? 0 : 1))
                {
                    if (!asked.Add(s)) continue;
                    if (got.TryGetValue(s, out BossKind other) && !Place(other, asked)) continue;
                    got[s] = k;
                    return true;
                }
                return false;
            }
            foreach (BossKind k in all.Where(k => used[k] == 0).OrderBy(k => k == BossKind.Stalker ? -1 : dice.Next()))
                if (Place(k, new HashSet<Spot>())) used[k]++;

            // Then whichever suits and there are fewest of.
            foreach (Spot s in spots)
            {
                if (!got.TryGetValue(s, out s.Kind))
                {
                    BossKind[] can = all.Where(k => Ok(k, s)).ToArray();
                    if (can.Length == 0) can = all.Where(k => k != BossKind.Stalker).ToArray();
                    s.Kind = can.OrderBy(k => used[k]).ThenBy(k => Suits(k, s.Now) ? 0 : 1).ThenBy(_ => dice.Next()).First();
                    used[s.Kind]++;
                }
            }
        }
    }
}
