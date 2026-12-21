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
    /// Each appliance gets its own outlet, the Appliance Plug (AttritionPlug), put in a free cell next to
    /// it by the server, and the wire tool aimed at an appliance acts on that plug, so to the player the
    /// appliance itself takes the wire. The plug goes when the appliance goes, and comes back if it's broken.
    ///
    /// Block properties:
    /// * AttritionWatts (appliance): what it draws through the outlet it touches. Any value above 0
    ///   makes the workstation electric.
    /// * AttritionSpeed (appliance): crafting and smelting speed while powered (1 = vanilla).
    /// * AttritionOutlet (outlet): true. Its draw is the sum of the appliances touching it, or 1 W idle.
    /// * AttritionTools (appliance): workstation tools it has built in, e.g. "toolCookingPot,toolCookingGrill".
    ///   Their crafting-time effects apply as if they sat in a tool slot, at AttritionToolQuality (default 6).
    ///   Without them the stove would pay the full Master Chef cooking penalty that the pot and grill offset.
    ///
    /// A workstation without a fuel module already crafts and smelts with nothing in it, so the gate
    /// only has to stop time for it: unpowered, its clock is held, so nothing progresses.
    /// </summary>
    public static class Appliances
    {
        public const string WattsProp = "AttritionWatts", SpeedProp = "AttritionSpeed", OutletProp = "AttritionOutlet",
            ToolsProp = "AttritionTools", ToolQualityProp = "AttritionToolQuality", PlugProp = "AttritionPlug",
            PlugBlock = "attritionAppliancePlug";

        public struct Info
        {
            public int Watts;
            public float Speed;
            public bool Outlet, Plug;
            public ItemValue[] Tools;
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

        private static readonly HashSet<Vector3i> needPlug = new HashSet<Vector3i>();
        private static readonly HashSet<Vector3i> removed = new HashSet<Vector3i>();
        private static readonly Dictionary<Vector3i, float> plugChecked = new Dictionary<Vector3i, float>();

        public static void Clear()
        {
            infos.Clear();
            poweredCache.Clear();
            drawCache.Clear();
            needPlug.Clear();
            removed.Clear();
            plugChecked.Clear();
        }

        /// <summary>The block at pos, or its multiblock parent, and that parent's position.</summary>
        public static BlockValue Root(WorldBase w, ref Vector3i pos)
        {
            BlockValue bv = w.GetBlock(pos);
            if (bv.ischild) { pos += bv.parent; bv = w.GetBlock(pos); }
            return bv;
        }

        /// <summary>An outlet (an Appliance Plug first) touching the appliance at pos, or null.</summary>
        public static Vector3i? OutletOf(WorldBase w, Vector3i pos)
        {
            Footprint(pos, w.GetBlock(pos));
            Vector3i? any = null;
            foreach (Vector3i f in footprint)
                foreach (Vector3i d in Dirs)
                {
                    Vector3i q = f + d;
                    Info i = Get(w.GetBlock(q).Block);
                    if (i.Plug) return q;
                    if (i.Outlet && any == null) any = q;
                }
            return any;
        }

        /// <summary>Server, from the station's tick: make sure it has an outlet (placed next frame, not mid-tick).</summary>
        public static void CheckPlug(Vector3i pos)
        {
            float now = Time.time;
            if (plugChecked.TryGetValue(pos, out float t) && now - t < 10f) return;
            plugChecked[pos] = now;
            needPlug.Add(pos);
        }

        /// <summary>Server: an appliance was removed; its plug goes too.</summary>
        public static void OnRemoved(Vector3i pos, BlockValue bv)
        {
            Footprint(pos, bv);
            foreach (Vector3i f in footprint)
                foreach (Vector3i d in Dirs) removed.Add(f + d);
            plugChecked.Remove(pos);
        }

        public static void Tick(World w)
        {
            if (removed.Count > 0)
            {
                foreach (Vector3i q in removed)
                {
                    if (!Get(w.GetBlock(q).Block).Plug || Touches(w, q)) continue;
                    w.SetBlockRPC(new BlockValueRef(q.x, q.y, q.z), BlockValue.Air);
                }
                removed.Clear();
            }
            if (needPlug.Count > 0)
            {
                foreach (Vector3i pos in needPlug)
                {
                    BlockValue bv = w.GetBlock(pos);
                    if (!IsAppliance(bv.Block) || OutletOf(w, pos) != null) continue;
                    Vector3i? spot = PlugSpot(w, pos, bv);
                    BlockValue plug = Block.GetBlockValue(PlugBlock);
                    if (spot == null || plug.isair)
                    {
                        if (Settings.Debug) Log.Out($"[Attrition] No room for an appliance plug next to {bv.Block.GetBlockName()} at {pos}");
                        continue;
                    }
                    Vector3i s = spot.Value;
                    w.SetBlockRPC(new BlockValueRef(s.x, s.y, s.z), plug);
                }
                needPlug.Clear();
            }
        }

        private static bool Touches(WorldBase w, Vector3i q)
        {
            foreach (Vector3i d in Dirs)
            {
                Vector3i a = q + d;
                if (IsAppliance(Root(w, ref a).Block)) return true;
            }
            return false;
        }

        /// <summary>A free cell next to the appliance: beside it on solid floor first, then on top of it.</summary>
        private static Vector3i? PlugSpot(World w, Vector3i pos, BlockValue bv)
        {
            Footprint(pos, bv);
            Vector3i[] sides = { Vector3i.back, Vector3i.forward, Vector3i.left, Vector3i.right };
            foreach (Vector3i f in footprint)
                foreach (Vector3i d in sides)
                {
                    Vector3i q = f + d;
                    if (footprint.Contains(q) || !w.GetBlock(q).isair) continue;
                    BlockValue below = w.GetBlock(q + Vector3i.down);
                    if (!below.isair && below.Block?.shape != null && below.Block.shape.IsSolidCube) return q;
                }
            foreach (Vector3i f in footprint)
            {
                Vector3i q = f + Vector3i.up;
                if (!footprint.Contains(q) && w.GetBlock(q).isair) return q;
            }
            return null;
        }

        public static Info Get(Block b)
        {
            if (b == null) return default;
            if (infos.TryGetValue(b.blockID, out Info i)) return i;
            i = new Info { Speed = 1f };
            b.Properties.ParseInt(WattsProp, ref i.Watts);
            b.Properties.ParseFloat(SpeedProp, ref i.Speed);
            b.Properties.ParseBool(OutletProp, ref i.Outlet);
            b.Properties.ParseBool(PlugProp, ref i.Plug);
            i.Speed = Mathf.Clamp(i.Speed, 0.1f, 10f);
            string tools = null;
            b.Properties.ParseString(ToolsProp, ref tools);
            if (!string.IsNullOrEmpty(tools))
            {
                int q = 6;
                b.Properties.ParseInt(ToolQualityProp, ref q);
                q = Mathf.Clamp(q, 1, 6);
                var list = new List<ItemValue>();
                foreach (string n in tools.Split(','))
                {
                    ItemClass ic = ItemClass.GetItemClass(n.Trim());
                    if (ic == null) { Log.Warning($"[Attrition] {b.GetBlockName()}: unknown built-in tool '{n.Trim()}'"); continue; }
                    list.Add(new ItemValue(ic.Id, q, q));
                }
                if (list.Count > 0) i.Tools = list.ToArray();
            }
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

            if (!world.IsRemote()) Appliances.CheckPlug(pos);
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

    /// <summary>
    /// Built-in tools (AttritionTools): vanilla adds the effects of the tools in the open tool grid to a
    /// recipe's crafting time. An appliance with built-in tools has no grid, so add theirs here. All
    /// CraftingTime sources are perc_add into one sum, so a tool's share is added to vanilla's (unclamped)
    /// value rather than multiplied on top.
    /// </summary>
    [HarmonyPatch(typeof(XUiM_Recipes), nameof(XUiM_Recipes.GetRecipeCraftTime))]
    public static class Patch_ApplianceBuiltInTools
    {
        public static bool Prefix(XUi xui, Recipe _recipe, ref float __result)
        {
            if (_recipe == null || xui?.playerUI?.entityPlayer == null) return true;
            if (!(xui.CurrentWorkstationOutputGrid?.windowGroup?.Controller is XUiC_WorkstationWindowGroup wg)) return true;
            TileEntityWorkstation te = wg.WorkstationData?.TileEntity;
            World w = GameManager.Instance?.World;
            if (te == null || w == null) return true;
            Appliances.Info info = Appliances.Get(w.GetBlock(te.ToWorldPos()).Block);
            if (info.Tools == null) return true; // appliances, and the camp's electric stove

            EntityPlayerLocal player = xui.playerUI.entityPlayer;
            float t = EffectManager.GetValue(PassiveEffects.CraftingTime, null, _recipe.craftingTime, player, _recipe, _recipe.tags);
            foreach (ItemValue tool in info.Tools)
            {
                float baseValue = _recipe.craftingTime, perc = 1f;
                tool.ModifyValue(player, null, PassiveEffects.CraftingTime, ref baseValue, ref perc, _recipe.tags);
                t += baseValue * (perc - 1f);
            }
            t *= XUiM_Recipes.CraftingTimeModifier;
            __result = t < 0f ? 0f : t;
            return false;
        }
    }

    /// <summary>The appliance's plug goes with it.</summary>
    [HarmonyPatch(typeof(BlockWorkstation), nameof(BlockWorkstation.OnBlockRemoved))]
    public static class Patch_AppliancePlugRemoved
    {
        public static void Postfix(WorldBase world, Vector3i _blockPos, BlockValue _blockValue)
        {
            if (world == null || world.IsRemote() || _blockValue.ischild || !Appliances.IsAppliance(_blockValue.Block)) return;
            Appliances.OnRemoved(_blockPos, _blockValue);
        }
    }

    /// <summary>
    /// The wire tool only takes powered blocks, so while it's held, aiming at an appliance aims at its
    /// outlet (its plug) instead: every vanilla step (the power readout, starting a wire, ending one,
    /// cutting one) then works on the plug, and to the player the appliance takes the wire.
    /// </summary>
    [HarmonyPatch]
    public static class Patch_ApplianceWireTool
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(ItemActionConnectPower), nameof(ItemActionConnectPower.OnHoldingUpdate));
            yield return AccessTools.Method(typeof(ItemActionConnectPower), nameof(ItemActionConnectPower.ExecuteAction));
            yield return AccessTools.Method(typeof(ItemActionConnectPower), nameof(ItemActionConnectPower.GetCrosshairType));
        }

        public static void Prefix(ItemActionData _actionData, out Vector3i? __state)
        {
            __state = null;
            if (!(_actionData?.invData?.holdingEntity is EntityPlayerLocal p) || p.HitInfo == null || !p.HitInfo.bHitValid) return;
            WorldBase w = _actionData.invData.world;
            Vector3i pos = p.HitInfo.hit.blockPos;
            if (w == null || !Appliances.IsAppliance(Appliances.Root(w, ref pos).Block)) return;
            Vector3i? outlet = Appliances.OutletOf(w, pos);
            if (outlet == null) return;
            __state = p.HitInfo.hit.blockPos;
            p.HitInfo.hit.blockPos = outlet.Value;
        }

        public static void Postfix(ItemActionData _actionData, Vector3i? __state)
        {
            if (__state == null || !(_actionData?.invData?.holdingEntity is EntityPlayerLocal p) || p.HitInfo == null) return;
            p.HitInfo.hit.blockPos = __state.Value;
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
