using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// The Water Tank (Config/blocks.xml attritionWaterTank): a composite block with only this feature, so it holds a water
    /// level (clean and murky jars' worth, up to Capacity), not items. It's no crate: it isn't merged storage and craft from
    /// storage doesn't see it. Every few seconds the server has it pull the water the dew collectors in its land claim have
    /// made (Plumbing.Fill: the collectors get their empty jars back and keep making water). A Plumbed Sink in the claim
    /// drinks a tank down before it touches the collectors. The level is saved with the block and sent to every player
    /// like any tile entity. Breaking the tank spills its water.
    /// </summary>
    public class TEFeatureAttritionWaterTank : TEFeatureAbs
    {
        public const string CheckCmd = "attritionTankCheck";
        private const ushort Version = 1;

        public int Clean, Murky;
        public int Capacity = 100;
        private float nextFill;

        public override void Init(TileEntityComposite _parent, TileEntityFeatureData _featureData)
        {
            base.Init(_parent, _featureData);
            _featureData.Props.ParseInt("Capacity", ref Capacity);
            Capacity = Mathf.Clamp(Capacity, 1, 100000);
        }

        public override void CopyFromInternal(TileEntityComposite _other)
        {
            if (_other.TryGetSelfOrFeature(out TEFeatureAttritionWaterTank t)) { Clean = t.Clean; Murky = t.Murky; }
        }

        public override void UpdateTick(World _world)
        {
            base.UpdateTick(_world);
            if (_world == null || !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            float now = Time.time;
            if (now < nextFill) return;
            nextFill = now + 5f;
            Plumbing.Fill(_world, this);
        }

        public string Level() => string.Format(
            Loc.Get("attritionTankLevel", "{0} clean, {1} murky of {2} jars"), Clean, Murky, Capacity);

        public override string GetActivationText(WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityAlive _entityFocusing,
            string _activateHotkeyMarkup, string _focusedTileEntityName)
        {
            string text = _blockValue.Block.GetLocalizedBlockName() + "\n" + Level();
            if (Plumbing.ClaimAt(_blockPos) == null)
                text += "\n" + Loc.Get("attritionTankNoClaim", "Not plumbed: build it inside a land claim, with dew collectors in the same claim.");
            return text;
        }

        public override void InitBlockActivationCommands(Action<BlockActivationCommand, TileEntityComposite.EBlockCommandOrder, TileEntityFeatureData> _addCallback)
        {
            base.InitBlockActivationCommands(_addCallback);
            _addCallback(new BlockActivationCommand(CheckCmd, "search", true), TileEntityComposite.EBlockCommandOrder.First, FeatureData);
        }

        public override void Read(PooledBinaryReader _br, StreamModeRead _eStreamMode)
        {
            base.Read(_br, _eStreamMode);
            if (_eStreamMode == StreamModeRead.Persistency) _br.ReadUInt16();
            Clean = _br.ReadInt32();
            Murky = _br.ReadInt32();
        }

        public override void Write(PooledBinaryWriter _bw, StreamModeWrite _eStreamMode)
        {
            base.Write(_bw, _eStreamMode);
            System.IO.BinaryWriter w = _bw; // the plain writer: PooledBinaryWriter's span overloads can't be resolved here
            if (_eStreamMode == StreamModeWrite.Persistency) w.Write(Version);
            w.Write(Clean);
            w.Write(Murky);
        }
    }

    /// <summary>Check on a Water Tank: its level as a tooltip. (Handled here: the feature's own hook takes a span this build can't see.)</summary>
    [HarmonyPatch(typeof(BlockCompositeTileEntity), nameof(BlockCompositeTileEntity.OnBlockActivated), typeof(string), typeof(WorldBase), typeof(Vector3i), typeof(BlockValue), typeof(EntityPlayerLocal))]
    public static class Patch_WaterTankCheck
    {
        public static bool Prefix(string _commandName, WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player, ref bool __result)
        {
            if (_commandName != TEFeatureAttritionWaterTank.CheckCmd) return true;
            if (_blockValue.ischild) { _blockPos += _blockValue.parent; _blockValue = _world.GetBlock(_blockPos); }
            if (Plumbing.TankOf(_world.GetTileEntity(_blockPos) as TileEntity) is TEFeatureAttritionWaterTank t)
                GameManager.ShowTooltip(_player, _blockValue.Block.GetLocalizedBlockName() + ": " + t.Level());
            __result = true;
            return false;
        }
    }

    /// <summary>
    /// Piped collectors. A dew collector with a Water Tank in its land claim that has room doesn't need jars: what it makes
    /// goes straight into the tank, at the collector's own pace, with its own mods (speed, count, and the Water Filter for
    /// clean water). It's vanilla's production loop that runs: getMaxProductionCount says it can make water without jars,
    /// and newItem puts the water in the tank instead of a jar in the output. When every tank is full it goes back to jars.
    /// Server only.
    /// </summary>
    public static class PipedCollectors
    {
        private struct Cached { public float Until; public TEFeatureAttritionWaterTank Tank; }
        private static readonly Dictionary<TileEntityCollector, Cached> tanks = new Dictionary<TileEntityCollector, Cached>();

        public static void Clear() => tanks.Clear();

        private static bool HasRoom(TEFeatureAttritionWaterTank t, int need) =>
            t != null && t.Parent != null && !t.IsRemoving && t.Capacity - t.Clean - t.Murky >= need;

        /// <summary>The tank this collector pipes into, or null (no tank in its claim with room for need, or not a server).</summary>
        public static TEFeatureAttritionWaterTank TankFor(TileEntityCollector c, int need)
        {
            if (need <= 0 || !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer || !Plumbing.IsDewCollector(c)) return null;
            float now = Time.time;
            if (tanks.TryGetValue(c, out Cached k) && now < k.Until && (k.Tank == null || HasRoom(k.Tank, need)))
                return k.Tank;
            TEFeatureAttritionWaterTank found = null;
            Vector3i? claim = Plumbing.ClaimAt(c.ToWorldPos());
            if (claim != null)
                foreach (Plumbing.Store st in Plumbing.Stores(GameManager.Instance.World, claim.Value, collectors: false))
                    if (HasRoom(st.Tank, need)) { found = st.Tank; break; }
            if (tanks.Count > 4096) tanks.Clear(); // collectors from unloaded chunks
            tanks[c] = new Cached { Until = now + 5f, Tank = found };
            return found;
        }
    }

    [HarmonyPatch(typeof(TileEntityCollector), nameof(TileEntityCollector.getMaxProductionCount))]
    public static class Patch_PipedCollectorCount
    {
        public static void Postfix(TileEntityCollector __instance, BlockCollector.OutputType outputType, ref int __result)
        {
            if (__result > 0) return; // it has its jars
            int n = __instance.getCurrentConvertCount(outputType);
            if (PipedCollectors.TankFor(__instance, n) != null) __result = n;
        }
    }

    [HarmonyPatch(typeof(TileEntityCollector), nameof(TileEntityCollector.newItem))]
    public static class Patch_PipedCollectorOutput
    {
        public static bool Prefix(TileEntityCollector __instance, BlockCollector.OutputType outputType, ref ItemStack __result)
        {
            int n = __instance.getCurrentConvertCount(outputType);
            TEFeatureAttritionWaterTank t = PipedCollectors.TankFor(__instance, n);
            if (t == null) return true; // no tank with room: a jar, as in vanilla
            if (__instance.HasModConvert) t.Clean += n; else t.Murky += n;
            t.SetModified();
            __result = ItemStack.Empty.Clone(); // the output slot stays free, and no jar is used
            return false;
        }
    }
}

