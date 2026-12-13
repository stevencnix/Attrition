using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// A corpse block left where a zombie fell (Patch_BodiesCorpseBlock) that rots away by itself: after
    /// about corpseDays game days it turns to bones (RotTo), and the bones go after about bonesDays more.
    /// The server schedules each step as a block update, which the game saves with the chunk, so it
    /// carries on across saves and happens when the chunk is next loaded if nobody was near.
    /// Block properties: RotTo (the next block, or air), RotStage (corpse or bones: which setting times it).
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public class BlockAttritionCorpse : Block
    {
        private string rotTo = "air";
        private bool bones;

        public override void Init()
        {
            base.Init();
            Properties.ParseString("RotTo", ref rotTo);
            string stage = "corpse";
            Properties.ParseString("RotStage", ref stage);
            bones = stage == "bones";
        }

        public override void OnBlockAdded(WorldBase _world, Chunk _chunk, Vector3i _blockPos, BlockValue _blockValue, PlatformUserIdentifierAbs _addedByPlayer)
        {
            base.OnBlockAdded(_world, _chunk, _blockPos, _blockValue, _addedByPlayer);
            if (_world.IsRemote() || _blockValue.ischild) return;
            _world.GetWBT().AddScheduledBlockUpdate(_blockPos, blockID, RotTicks(_world));
        }

        /// <summary>Game ticks (20 a second) for this stage: its game days at the world's day length, give or take a quarter.</summary>
        private ulong RotTicks(WorldBase w)
        {
            float days = bones ? Settings.BodiesBonesDays : Settings.BodiesCorpseDays;
            int perSec = GameStats.GetInt(EnumGameStats.TimeOfDayIncPerSec);
            if (perSec <= 0) perSec = 6; // 60-minute days
            float seconds = days * 24000f / perSec * w.GetGameRandom().RandomRange(0.75f, 1.25f);
            return (ulong)Mathf.Max(20f, seconds * 20f);
        }

        public override bool UpdateTick(WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, bool _bRandomTick, ulong _ticksIfLoaded, GameRandom _rnd)
        {
            if (_world.IsRemote() || _blockValue.ischild || _world.GetBlock(_blockPos).type != _blockValue.type) return false;
            BlockValue next = string.IsNullOrEmpty(rotTo) || rotTo == "air" ? BlockValue.Air : GetBlockValue(rotTo);
            if (!next.isair) next.rotation = _blockValue.rotation;
            _world.SetBlockRPC(_blockPos, next);
            return true;
        }
    }
}
