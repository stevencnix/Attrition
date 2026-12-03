using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Electric appliances (Config/blocks.xml): workstations with no fuel slot that run only while a
    /// powered Appliance Outlet touches them. Vanilla can't wire a workstation (a block holds one tile
    /// entity), so the outlet is an ordinary powered block wired like a light, and the appliance checks
    /// the outlets next to it.
    ///
    /// Block properties:
    /// * AttritionWatts (appliance): what it draws through the outlet it touches. Any value above 0
    ///   makes the workstation electric.
    /// * AttritionSpeed (appliance): crafting and smelting speed while powered (1 = vanilla).
    /// * AttritionOutlet (outlet): true. Its draw is the sum of the appliances touching it, or 1 W idle.
    ///
    /// A workstation without a fuel module already crafts and smelts with nothing in it, so the gate
    /// only has to stop time for it: unpowered, its clock is held, so nothing progresses.
    /// </summary>
    public static class Appliances
    {
        public const string WattsProp = "AttritionWatts", SpeedProp = "AttritionSpeed", OutletProp = "AttritionOutlet";

        public struct Info
        {
            public int Watts;
            public float Speed;
            public bool Outlet;
        }

        private static readonly Dictionary<int, Info> infos = new Dictionary<int, Info>();
        private static readonly Dictionary<Vector3i, KeyValuePair<float, bool>> poweredCache = new Dictionary<Vector3i, KeyValuePair<float, bool>>();
        private static readonly Dictionary<Vector3i, KeyValuePair<float, ushort>> drawCache = new Dictionary<Vector3i, KeyValuePair<float, ushort>>();
        private static readonly List<Vector3i> footprint = new List<Vector3i>();
        private static readonly List<Vector3i> seen = new List<Vector3i>();
        private const float RecheckSeconds = 0.5f;

        private static readonly Vector3i[] Dirs =
        {
            Vector3i.up, Vector3i.down, Vector3i.forward, Vector3i.back, Vector3i.left, Vector3i.right,
        };

        public static void Clear()
        {
            infos.Clear();
            poweredCache.Clear();
            drawCache.Clear();
        }

        public static Info Get(Block b)
        {
            if (b == null) return default;
            if (infos.TryGetValue(b.blockID, out Info i)) return i;
            i = new Info { Speed = 1f };
            b.Properties.ParseInt(WattsProp, ref i.Watts);
            b.Properties.ParseFloat(SpeedProp, ref i.Speed);
            b.Properties.ParseBool(OutletProp, ref i.Outlet);
            i.Speed = Mathf.Clamp(i.Speed, 0.1f, 10f);
            infos[b.blockID] = i;
            return i;
        }

        public static bool IsAppliance(Block b) => Get(b).Watts > 0;

        /// <summary>True if a powered outlet touches any block of the appliance at pos (its origin block).</summary>
        public static bool Powered(WorldBase w, Vector3i pos)
        {
            float now = Time.time;
            if (poweredCache.TryGetValue(pos, out var c) && now - c.Key < RecheckSeconds) return c.Value;
            bool on = false;
            BlockValue bv = w.GetBlock(pos);
            Footprint(pos, bv);
            for (int i = 0; i < footprint.Count && !on; i++)
            {
                foreach (Vector3i d in Dirs)
                {
                    Vector3i q = footprint[i] + d;
                    if (!Get(w.GetBlock(q).Block).Outlet) continue;
                    if (w.GetTileEntity(q) is TileEntityPowered te && te.IsPowered) { on = true; break; }
                }
            }
            poweredCache[pos] = new KeyValuePair<float, bool>(now, on);
            return on;
        }

        /// <summary>What an outlet at pos draws: the appliances touching it, or 1 W when nothing is plugged in.</summary>
        public static ushort Draw(WorldBase w, Vector3i pos)
        {
            float now = Time.time;
            if (drawCache.TryGetValue(pos, out var c) && now - c.Key < RecheckSeconds) return c.Value;
            int watts = 0;
            seen.Clear();
            foreach (Vector3i d in Dirs)
            {
                Vector3i q = pos + d;
                BlockValue bv = w.GetBlock(q);
                if (bv.ischild) { q += bv.parent; bv = w.GetBlock(q); }
                int aw = Get(bv.Block).Watts;
                if (aw <= 0 || seen.Contains(q)) continue;
                seen.Add(q);
                watts += aw;
            }
            ushort draw = (ushort)Mathf.Clamp(watts, 1, ushort.MaxValue);
            drawCache[pos] = new KeyValuePair<float, ushort>(now, draw);
            return draw;
        }

        private static void Footprint(Vector3i pos, BlockValue bv)
        {
            footprint.Clear();
            Block b = bv.Block;
            if (b == null || !b.isMultiBlock || b.multiBlockPos == null) { footprint.Add(pos); return; }
            for (int i = 0; i < b.multiBlockPos.Length; i++) footprint.Add(pos + b.multiBlockPos.Get(i, bv.type, bv.rotation));
        }

        /// <summary>True if the station has something to do (a recipe queued, or raw items waiting to smelt).</summary>
        public static bool HasWork(TileEntityWorkstation te)
        {
            if (te.hasRecipeInQueue()) return true;
            if (te.input == null || te.materialNames == null || !te.isModuleUsed[4]) return false;
            for (int i = 0; i < te.input.Length - te.materialNames.Length; i++)
                if (!te.input[i].IsEmpty()) return true;
            return false;
        }
    }

    /// <summary>
    /// The gate. Unpowered, the station's clock is held, so its queue and smelting don't move. Powered,
    /// the elapsed time is scaled by AttritionSpeed. isBurning (which vanilla uses for fuel) is set while
    /// it's powered and working: it lights the forge's glow, and keeps the open window ticking the station.
    /// </summary>
    [HarmonyPatch(typeof(TileEntityWorkstation), nameof(TileEntityWorkstation.UpdateTick))]
    public static class Patch_ApplianceTick
    {
        public static void Prefix(TileEntityWorkstation __instance, World world)
        {
            if (world == null) return;
            Vector3i pos = __instance.ToWorldPos();
            Appliances.Info info = Appliances.Get(world.GetBlock(pos).Block);
            if (info.Watts <= 0) return;

            bool on = Appliances.Powered(world, pos);
            bool working = on && Appliances.HasWork(__instance);
            if (working != __instance.isBurning) __instance.IsBurning = working; // the setter marks it for sync
            ulong now = GameTimer.Instance.ticks;
            if (!on || __instance.lastTickTime > now)
            {
                __instance.lastTickTime = now;
            }
            else if (info.Speed != 1f)
            {
                ulong scaled = (ulong)((now - __instance.lastTickTime) * info.Speed);
                __instance.lastTickTime = scaled < now ? now - scaled : 0UL;
            }
        }
    }

    /// <summary>An outlet draws what its appliances need, so generators, batteries and solar banks feel the load.</summary>
    [HarmonyPatch(typeof(PowerItem), nameof(PowerItem.HandlePowerReceived))]
    public static class Patch_OutletDraw
    {
        public static void Prefix(PowerItem __instance)
        {
            if (__instance.BlockID <= 0 || __instance.BlockID >= Block.list.Length) return;
            if (!Appliances.Get(Block.list[__instance.BlockID]).Outlet) return;
            World w = GameManager.Instance?.World;
            if (w == null) return;
            __instance.RequiredPower = Appliances.Draw(w, __instance.Position);
        }
    }

    /// <summary>
    /// With the window open, the queue is crafted by the window itself (vanilla halts it when the fuel runs
    /// out). Halt it the same way when the power is off.
    /// </summary>
    [HarmonyPatch(typeof(XUiC_WorkstationWindowGroup), nameof(XUiC_WorkstationWindowGroup.Update))]
    public static class Patch_ApplianceWindow
    {
        public static void Postfix(XUiC_WorkstationWindowGroup __instance)
        {
            TileEntityWorkstation te = __instance.WorkstationData?.TileEntity;
            World w = GameManager.Instance?.World;
            if (te == null || w == null || __instance.craftingQueue == null) return;
            Vector3i pos = te.ToWorldPos();
            if (!Appliances.IsAppliance(w.GetBlock(pos).Block)) return;
            bool on = Appliances.Powered(w, pos);
            if (!on && __instance.craftingQueue.IsCrafting()) __instance.craftingQueue.HaltCrafting();
        }
    }

    /// <summary>The open window's queue runs at the appliance's speed too.</summary>
    [HarmonyPatch(typeof(XUiC_RecipeStack), nameof(XUiC_RecipeStack.Update))]
    public static class Patch_ApplianceWindowSpeed
    {
        public static void Prefix(XUiC_RecipeStack __instance, ref float _dt)
        {
            if (!(__instance.windowGroup?.Controller is XUiC_WorkstationWindowGroup wg)) return;
            TileEntityWorkstation te = wg.WorkstationData?.TileEntity;
            World w = GameManager.Instance?.World;
            if (te == null || w == null) return;
            Appliances.Info info = Appliances.Get(w.GetBlock(te.ToWorldPos()).Block);
            if (info.Watts > 0 && info.Speed != 1f) _dt *= info.Speed;
        }
    }

    /// <summary>Say on the station why it isn't running.</summary>
    [HarmonyPatch]
    public static class Patch_ApplianceText
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(BlockWorkstation), nameof(BlockWorkstation.GetActivationText));
            yield return AccessTools.Method(typeof(BlockForge), nameof(BlockForge.GetActivationText));
        }

        public static void Postfix(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, ref string __result)
        {
            if (_world == null || !Appliances.IsAppliance(_blockValue.Block)) return;
            Vector3i pos = _blockValue.ischild ? _blockPos + _blockValue.parent : _blockPos;
            if (!Appliances.Powered(_world, pos)) __result += "\n" + Localization.Get("attritionApplianceNoPower");
        }
    }
}
