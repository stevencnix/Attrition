using System.Collections.Generic;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// A corpse block left where a zombie fell (Patch_BodiesCorpseBlock) that rots away by itself: after
    /// about corpseDays game days it turns to bones (RotTo), and the bones go after about bonesDays more.
    /// When it fell is kept in the block itself (its meta bits, in steps of 3 game hours), and the game's
    /// own once-a-minute block tick checks it against the clock. So it can't be lost, it carries on across
    /// saves, and one you come back to after a week is gone within a minute or so.
    /// Block properties: RotTo (the next block, or air), RotStage (corpse or bones: which setting times it).
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public class BlockAttritionCorpse : Block
    {
        private const ulong Step = 3000; // world time: 3 game hours
        private string rotTo = "air";
        public bool Bones { get; private set; }

        public BlockAttritionCorpse() { IsRandomlyTick = true; }

        public override void Init()
        {
            base.Init();
            Properties.ParseString("RotTo", ref rotTo);
            string stage = "corpse";
            Properties.ParseString("RotStage", ref stage);
            Bones = stage == "bones";
            IsRandomlyTick = true;
        }

        // 1 to 255, round again after 32 days. 0: from before corpses knew their age.
        private static int Now(ulong worldTime) => (int)(worldTime / Step % 255) + 1;

        public static BlockValue Stamp(BlockValue bv, ulong worldTime)
        {
            int s = Now(worldTime);
            bv.meta = (byte)(s & 15);
            bv.meta2 = (byte)(s >> 4);
            return bv;
        }

        /// <summary>Game hours since it fell, or turned to bones.</summary>
        public static float Hours(BlockValue bv, ulong worldTime)
        {
            int s = bv.meta | bv.meta2 << 4;
            return s == 0 ? float.MaxValue : (Now(worldTime) - s + 255) % 255 * 3f;
        }

        public override bool UpdateTick(WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, bool _bRandomTick, ulong _ticksIfLoaded, GameRandom _rnd)
        {
            if (_world.IsRemote() || _blockValue.ischild) return false;
            ulong now = _world.GetWorldTime();
            float hours = Hours(_blockValue, now);
            float vary = 0.75f + ((_blockPos.x * 7 + _blockPos.z * 13 + _blockPos.y * 3) & 15) / 30f; // not all at once
            float lasts = (Bones ? Settings.BodiesBonesDays : Settings.BodiesCorpseDays) * 24f * vary;
            if (hours < lasts) return false;
            BlockValue next = Bones || rotTo == "air" || hours > lasts + Settings.BodiesBonesDays * 24f ? BlockValue.Air : GetBlockValue(rotTo);
            if (!next.isair)
            {
                next.rotation = _blockValue.rotation;
                next = Stamp(next, now);
            }
            _world.SetBlockRPC(_blockPos, next);
            return true;
        }
    }

    /// <summary>The corpse blocks lying about, found through the game's own list of ticking blocks. Server side.</summary>
    public static class Corpses
    {
        public struct Body { public Vector3i Pos; public bool Rotting, Bones; public float Hours; }

        public static void InChunk(World w, Chunk c, List<Body> into)
        {
            if (c == null) return;
            DictionaryKeyList<Vector3i, int> ticked = c.GetTickedBlocks();
            lock (ticked)
                foreach (Vector3i pos in ticked.list)
                {
                    BlockValue bv = c.GetBlock(World.toBlockXZ(pos.x), pos.y, World.toBlockXZ(pos.z));
                    if (!(bv.Block is BlockAttritionCorpse b)) continue;
                    float hours = BlockAttritionCorpse.Hours(bv, w.worldTime);
                    into.Add(new Body { Pos = pos, Bones = b.Bones, Hours = hours, Rotting = !b.Bones && hours >= Settings.BodiesRotHours });
                }
        }

        /// <summary>In an 80 m area.</summary>
        public static List<Body> InArea(World w, ChunkAreaBiomeSpawnData sd)
        {
            var found = new List<Body>();
            for (int x = 0; x < 5; x++)
                for (int z = 0; z < 5; z++) InChunk(w, w.GetChunkSync(sd.chunk.X + x, sd.chunk.Z + z) as Chunk, found);
            return found;
        }

        /// <summary>No more than maxPerArea of them (every one is a model to draw): bones go first, then the oldest. Returns what's left.</summary>
        public static List<Body> Trim(World w, ChunkAreaBiomeSpawnData sd)
        {
            List<Body> all = InArea(w, sd);
            int over = Settings.BodiesMaxPerArea > 0 ? all.Count - Settings.BodiesMaxPerArea : 0;
            if (over <= 0) return all;
            all.Sort((a, b) => a.Bones != b.Bones ? (a.Bones ? -1 : 1) : b.Hours.CompareTo(a.Hours));
            Clear(w, all.GetRange(0, over).ConvertAll(b => b.Pos));
            all.RemoveRange(0, over);
            return all;
        }

        /// <summary>How many lie rotting within so far of here.</summary>
        public static int RottingNear(World w, Vector3 at, float radius) => Near(w, at, radius, true);

        /// <summary>How many bodies lie within so far of here, not yet bones; only the rotting ones if rotting.</summary>
        public static int Near(World w, Vector3 at, float radius, bool rotting = false)
        {
            var found = new List<Body>();
            for (int x = World.toChunkXZ(Mathf.FloorToInt(at.x - radius)); x <= World.toChunkXZ(Mathf.FloorToInt(at.x + radius)); x++)
                for (int z = World.toChunkXZ(Mathf.FloorToInt(at.z - radius)); z <= World.toChunkXZ(Mathf.FloorToInt(at.z + radius)); z++)
                    InChunk(w, w.GetChunkSync(x, z) as Chunk, found);
            int n = 0;
            foreach (Body b in found) if ((rotting ? b.Rotting : !b.Bones) && (b.Pos.ToVector3Center() - at).sqrMagnitude <= radius * radius) n++;
            return n;
        }

        public static void Clear(World w, List<Vector3i> at)
        {
            if (at.Count == 0) return;
            var changes = new List<BlockChangeInfo>(at.Count);
            foreach (Vector3i p in at) changes.Add(new BlockChangeInfo(new BlockValueRef(p.x, p.y, p.z), BlockValue.Air, true));
            w.SetBlocksRPC(changes);
        }

        /// <summary>Fire: every body in reach goes, nearest first, the game's own corpse decorations too. Returns how many.</summary>
        public static int Burn(World w, Vector3 at, float radius, int most)
        {
            var hit = new List<Vector3i>();
            Vector3i c = World.worldToBlockPos(at);
            int r = Mathf.CeilToInt(radius);
            for (int x = -r; x <= r; x++)
                for (int y = -3; y <= 3; y++)
                    for (int z = -r; z <= r; z++)
                    {
                        Vector3i p = c + new Vector3i(x, y, z);
                        if (p.y < 1 || p.y > 254 || (p.ToVector3Center() - at).magnitude > radius) continue;
                        BlockValue bv = w.GetBlock(p);
                        if (bv.isair || bv.ischild) continue;
                        if (bv.Block is BlockAttritionCorpse || bv.Block.GetBlockName().StartsWith("goreBlockHuman")) hit.Add(p);
                    }
            hit.Sort((a, b) => (a.ToVector3Center() - at).sqrMagnitude.CompareTo((b.ToVector3Center() - at).sqrMagnitude));
            if (hit.Count > most) hit.RemoveRange(most, hit.Count - most);
            Clear(w, hit);
            return hit.Count;
        }
    }
}
