using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Land claims that make one base. A base bigger than one claim has several, often put down by different
    /// players; those that overlap, touch or nearly touch (Gap) count as one place for crafting from storage, crate
    /// pickup, sinks and the base's modules. Only claims of one player and their allies are ever joined up.
    /// </summary>
    public static class Claims
    {
        public const int Gap = 10;

        /// <summary>Blocks a claim reaches out from its block, as the game counts it.</summary>
        public static int Half => (GameStats.GetInt(EnumGameStats.LandClaimSize) - 1) / 2;

        private static bool In(Vector3i claim, Vector3i p, int half) => Math.Abs(p.x - claim.x) <= half && Math.Abs(p.z - claim.z) <= half;

        public static bool In(List<Vector3i> claims, Vector3i p)
        {
            int half = Half;
            foreach (Vector3i c in claims) if (In(c, p, half)) return true;
            return false;
        }

        /// <summary>The claims around pos that are this player's (and their allies'), with every one joined to them. Empty: pos is in none.</summary>
        public static List<Vector3i> Of(PersistentPlayerData who, Vector3i pos, bool allies)
        {
            var all = new List<Vector3i>();
            if (who == null) return all;
            if (who.LPBlocks != null) all.AddRange(who.LPBlocks);
            var ppl = GameManager.Instance.GetPersistentPlayerList();
            if (allies && ppl?.Players != null)
                foreach (PersistentPlayerData other in ppl.Players.Values)
                    if (other != null && other != who && other.LPBlocks != null && (other.IsAlly(who) || who.IsAlly(other))) all.AddRange(other.LPBlocks);
            return Joined(all, pos);
        }

        /// <summary>The claims that make up the base at pos, whoever's it is: its owner's and their allies'.</summary>
        public static List<Vector3i> Base(Vector3i pos)
        {
            var ppl = GameManager.Instance.GetPersistentPlayerList();
            int half = Half;
            if (ppl?.Players != null)
                foreach (PersistentPlayerData owner in ppl.Players.Values)
                    if (owner?.LPBlocks != null && owner.LPBlocks.Any(c => In(c, pos, half))) return Of(owner, pos, allies: true);
            return new List<Vector3i>();
        }

        private static List<Vector3i> Joined(List<Vector3i> all, Vector3i pos)
        {
            int half = Half, reach = 2 * half + 1 + Gap;
            List<Vector3i> found = all.Where(c => In(c, pos, half)).Distinct().ToList();
            if (found.Count == 0) return found;
            List<Vector3i> rest = all.Where(c => !found.Contains(c)).Distinct().ToList();
            for (int i = 0; i < found.Count; i++)
                for (int j = rest.Count - 1; j >= 0; j--)
                {
                    if (Math.Abs(rest[j].x - found[i].x) > reach || Math.Abs(rest[j].z - found[i].z) > reach) continue;
                    found.Add(rest[j]);
                    rest.RemoveAt(j);
                }
            return found;
        }

        /// <summary>Every tile entity in these claims whose ground is loaded, once each.</summary>
        public static IEnumerable<TileEntity> TileEntities(World w, List<Vector3i> claims)
        {
            int half = Half;
            var seen = new HashSet<long>();
            foreach (Vector3i c in claims)
                for (int x = c.x - half; x <= c.x + half + 15; x += 16)
                    for (int z = c.z - half; z <= c.z + half + 15; z += 16)
                    {
                        if (!(w.GetChunkFromWorldPos(Mathf.Min(x, c.x + half), 0, Mathf.Min(z, c.z + half)) is Chunk chunk) || !seen.Add(chunk.Key)) continue;
                        foreach (TileEntity te in chunk.tileEntities.list)
                            if (In(claims, te.ToWorldPos())) yield return te;
                    }
        }
    }
}
