using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Natural resources regrow; loot and zombies don't. When a natural block is removed (a felled
    /// tree, a harvested stump, a mined boulder, a picked wild plant) its spot is remembered, and after a
    /// delay the original grows back, as long as the spot is still empty (or only the stump is left),
    /// it isn't inside a POI or a land claim, and no player is close enough to see it appear.
    /// Building on the spot, or anywhere in the space it would grow into, cancels it for good. Server side; saved in Attrition_world.xml.
    /// </summary>
    public static class Regrowth
    {
        public enum Kind { None, Tree, Rock, Plant }

        private class Rec { public string Block; public ulong Due; public Kind Kind; }

        private static readonly Dictionary<Vector3i, Rec> pending = new Dictionary<Vector3i, Rec>();
        private static readonly Dictionary<int, Kind> kindCache = new Dictionary<int, Kind>();
        private static bool placing;
        private static float timer;

        public static Kind KindOf(Block b)
        {
            if (b == null) return Kind.None;
            if (kindCache.TryGetValue(b.blockID, out Kind k)) return k;
            string n = b.GetBlockName() ?? "";
            string l = n.ToLowerInvariant();
            k = Kind.None;
            if (l.Contains("potted") || l.Contains("planted") && l.Contains("player") || l.Contains("growing") ||
                l.Contains("sapling") || l.Contains("randomhelper") || l.Contains("poi") || l.Contains("grass") || l.Contains("dead") && l.StartsWith("planted"))
                k = Kind.None;
            else if (l.StartsWith("tree")) k = Kind.Tree;                                   // trees, stumps, cacti, dead trees, wild plants
            else if (l.StartsWith("rock") || l.StartsWith("resourcerock") || l.Contains("boulder")) k = Kind.Rock;
            else if (l.StartsWith("planted") && l.Contains("harvest") || l.StartsWith("plantshrub")) k = Kind.Plant; // wild crops, shrubs
            kindCache[b.blockID] = k;
            return k;
        }

        private static float DelayDays(Kind k) => k switch
        {
            Kind.Tree => Settings.RegrowTreeDays,
            Kind.Rock => Settings.RegrowRockDays,
            _ => Settings.RegrowPlantDays,
        };

        public static void OnRemoved(WorldBase world, Vector3i pos, BlockValue bv)
        {
            if (!Settings.Regrowth || placing || bv.isair || !(world is World w)) return;
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            Kind k = KindOf(bv.Block);
            if (k == Kind.None) return;
            if (w.GetPOIAtPosition(pos.ToVector3()) != null) return; // POI decoration: not ours to regrow
            if (Extraction.On && Extraction.InCamp(pos.ToVector3())) return; // the extraction camp's cleared ground stays clear
            ulong due = w.worldTime + (ulong)(DelayDays(k) * 24000f);
            if (pending.TryGetValue(pos, out Rec r)) { r.Due = due; return; } // keep the original (the tree, not its stump)
            pending[pos] = new Rec { Block = bv.Block.GetBlockName(), Due = due, Kind = k };
        }

        public static void Tick(World w, float dt)
        {
            if (!Settings.Regrowth || pending.Count == 0) return;
            timer += dt;
            if (timer < 30f) return;
            timer = 0f;

            var claims = GameManager.Instance.GetPersistentPlayerList()?.Players?.Values
                .Where(p => p.LPBlocks != null).SelectMany(p => p.LPBlocks).ToList() ?? new List<Vector3i>();
            int half = GameStats.GetInt(EnumGameStats.LandClaimSize) / 2 + 2;
            var players = w.GetPlayers();
            int grown = 0, dropped = 0;

            foreach (var kv in pending.Where(kv => kv.Value.Due <= w.worldTime).Take(40).ToList())
            {
                Vector3i pos = kv.Key;
                Rec r = kv.Value;
                // Not loaded, or someone would see it: try again in an in-game hour. Moving it back in line
                // lets the other due entries have a turn instead of the same 40 being picked every time.
                if (!(w.GetChunkFromWorldPos(pos) is Chunk) || players.Any(p => (p.position - pos.ToVector3()).sqrMagnitude < 40f * 40f))
                {
                    r.Due = w.worldTime + 1000UL;
                    continue;
                }
                BlockValue here = w.GetBlock(pos);
                bool free = here.isair || KindOf(here.Block) == r.Kind;                            // empty, or only the stump left
                bool claimed = claims.Any(c => Mathf.Abs(c.x - pos.x) <= half && Mathf.Abs(c.z - pos.z) <= half);
                BlockValue below = w.GetBlock(pos + Vector3i.down);
                BlockValue grow = Block.GetBlockValue(r.Block);
                bool ground = !below.isair && below.Block.shape.IsTerrain(); // on the ground, never on a floor or in the air
                bool camp = Extraction.On && Extraction.InCamp(pos.ToVector3());
                if (!free || claimed || !ground || camp || grow.isair || Built(w, pos, r.Kind))
                {
                    pending.Remove(pos); dropped++; // built over, claimed, dug out, or unknown block
                    continue;
                }
                placing = true;
                try { w.SetBlockRPC(new BlockValueRef(pos.x, pos.y, pos.z), grow); }
                finally { placing = false; }
                pending.Remove(pos);
                grown++;
            }
            if ((grown > 0 || dropped > 0) && Settings.Debug) Log.Out($"[Attrition] Regrowth: {grown} grew back, {dropped} cancelled, {pending.Count} waiting");
        }

        /// <summary>
        /// Anything built in the space the regrowth would occupy? Trees need 2 blocks around and 10 up,
        /// rocks 1 around and 3 up, plants the spot and 1 up. Air, terrain and natural blocks are fine;
        /// anything else (a wall, floor, roof, crate...) means someone built there: cancel for good.
        /// </summary>
        private static bool Built(World w, Vector3i pos, Kind kind)
        {
            int r = kind == Kind.Tree ? 2 : kind == Kind.Rock ? 1 : 0;
            int up = kind == Kind.Tree ? 10 : kind == Kind.Rock ? 3 : 1;
            for (int x = -r; x <= r; x++)
                for (int z = -r; z <= r; z++)
                    for (int y = 0; y <= up; y++)
                    {
                        BlockValue b = w.GetBlock(pos + new Vector3i(x, y, z));
                        if (b.isair) continue;
                        Block blk = b.Block;
                        if (blk == null) continue;
                        if (blk.shape != null && blk.shape.IsTerrain()) continue;
                        if (blk.IsDecoration || blk.IsTerrainDecoration || KindOf(blk) != Kind.None) continue;
                        string n = blk.GetBlockName() ?? "";
                        if (n.IndexOf("grass", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        if (Settings.Debug) Log.Out($"[Attrition] Regrowth at {pos} cancelled: {n} built at {pos + new Vector3i(x, y, z)}");
                        return true;
                    }
            return false;
        }

        public static XElement Save() =>
            new XElement("Regrow", pending.Select(kv => new XElement("R",
                new XAttribute("p", $"{kv.Key.x},{kv.Key.y},{kv.Key.z}"), new XAttribute("b", kv.Value.Block),
                new XAttribute("d", kv.Value.Due), new XAttribute("k", (int)kv.Value.Kind))));

        public static void Load(XElement el)
        {
            pending.Clear();
            kindCache.Clear();
            if (el == null) return;
            foreach (XElement r in el.Elements("R"))
            {
                string[] p = ((string)r.Attribute("p") ?? "").Split(',');
                string block = (string)r.Attribute("b");
                if (string.IsNullOrEmpty(block) || p.Length != 3 || !int.TryParse(p[0], out int x) || !int.TryParse(p[1], out int y) || !int.TryParse(p[2], out int z)) continue;
                pending[new Vector3i(x, y, z)] = new Rec { Block = block, Due = (ulong?)r.Attribute("d") ?? 0, Kind = (Kind)((int?)r.Attribute("k") ?? 1) };
            }
        }

        public static int Count => pending.Count;
    }

    [HarmonyPatch(typeof(Block), nameof(Block.OnBlockRemoved))]
    public static class Patch_RegrowRemoved
    {
        public static void Postfix(WorldBase _world, Vector3i _blockPos, BlockValue _blockValue) =>
            Regrowth.OnRemoved(_world, _blockPos, _blockValue);
    }
}
