using System.Collections.Generic;
using HarmonyLib;
using Platform;

namespace Attrition
{
    /// <summary>
    /// Pick up your storage crates. Any storage you placed inside your own land claim gets a "Take"
    /// option (hold the interact key). The crate's items move into free space in the other crates of
    /// that claim (the ones merged storage and craft-from-storage link), then the empty crate goes to
    /// your inventory. If they don't all fit, nothing moves and the crate stays. Done entirely in code,
    /// so the crates' saved data and block definitions are untouched.
    ///
    /// Moving items is done on the server (single player and hosts). A multiplayer client can take a
    /// crate only once it's empty.
    /// </summary>
    public static class CratePickup
    {
        public const string Command = "take"; // the game's own "Take" label, already translated

        /// <summary>True if this player may take this crate: player-placed storage in their own claim, not locked to them.</summary>
        public static bool Offered(WorldBase w, Vector3i pos, EntityAlive who, TileEntityComposite tec, out TEFeatureStorage st)
        {
            st = null;
            if (!Settings.CratePickup || !(who is EntityPlayerLocal) || tec == null || !tec.PlayerPlaced) return false;
            if (tec.GetFeature<TEFeaturePickup>() != null) return false; // the game already offers its own Take
            st = tec.GetFeature<TEFeatureStorage>();
            if (st?.itemGrid == null) return false;
            if (!w.IsMyLandProtectedBlock(pos, GameManager.Instance.GetPersistentLocalPlayer())) return false;
            if (st.lockFeature != null && st.lockFeature.IsLocked() && !st.lockFeature.IsUserAllowed(PlatformManager.InternalLocalUserIdentifier)) return false;
            return true;
        }

        public static void Begin(Vector3i pos, BlockValue bv, EntityPlayerLocal p, TEFeatureStorage st)
        {
            if (bv.damage > 0)
            {
                GameManager.ShowTooltip(p, Localization.Get("ttRepairBeforePickup"), string.Empty, "ui_denied");
                return;
            }
            if (!CanEmpty(p, st, out string why)) // say so now rather than after the timer
            {
                GameManager.ShowTooltip(p, why, string.Empty, "ui_denied");
                return;
            }
            p.AimingGun = false;
            var data = new TimerEventData { Data = new object[] { bv, pos, p } };
            data.FullTimeFinishEvent += Done;
            XUiC_Timer.OpenTimer(p.PlayerUI.xui, Settings.CratePickupSeconds, data);
        }

        private static void Done(TimerEventData td)
        {
            var a = (object[])td.Data;
            var bv = (BlockValue)a[0];
            var pos = (Vector3i)a[1];
            var p = a[2] as EntityPlayerLocal;
            World w = GameManager.Instance.World;
            if (w == null || p == null) return;

            // The same checks vanilla makes, done first so nothing moves for a take that will be refused.
            BlockValue now = w.GetBlock(pos);
            if (now.type != bv.type) { GameManager.ShowTooltip(p, Localization.Get("ttBlockMissingPickup"), string.Empty, "ui_denied"); return; }
            if (now.damage > 0) { GameManager.ShowTooltip(p, Localization.Get("ttRepairBeforePickup"), string.Empty, "ui_denied"); return; }
            if (!(w.GetTileEntity(pos) is TileEntityComposite tec) || !Offered(w, pos, p, tec, out TEFeatureStorage st)) return;
            InUse.Look();
            if (InUse.ByAnyone(tec)) { GameManager.ShowTooltip(p, Localization.Get("ttCantPickupInUse"), string.Empty, "ui_denied"); return; }

            int stacks = Stacks(st);
            if (stacks > 0)
            {
                if (!CanEmpty(p, st, out string why)) { GameManager.ShowTooltip(p, why, string.Empty, "ui_denied"); return; }
                List<Target> plan = Plan(p, st, out int left);
                if (plan == null || left > 0) { GameManager.ShowTooltip(p, NoRoom(left), string.Empty, "ui_denied"); return; }
                Commit(st, plan);
                StorageLog.Line($"crate at {pos} taken: {stacks} stacks moved into {plan.FindAll(t => t.Changed).Count} other claim crates");
                GameManager.ShowTooltip(p, Loc.Format("attritionCrateMoved", "Crate taken. Its {0} stacks went into your other crates.", stacks), _showImmediately: false);
            }
            Block.TakeItemWithTimerDone(td); // vanilla: the (now empty) crate to your inventory, block removed
        }

        /// <summary>False (with the reason) if the crate holds items that can't be moved for this player.</summary>
        private static bool CanEmpty(EntityPlayerLocal p, TEFeatureStorage st, out string why)
        {
            why = null;
            if (Stacks(st) == 0) return true;
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
            {
                why = Loc.Get("attritionCrateEmptyFirst", "Empty the crate before taking it.");
                return false;
            }
            Plan(p, st, out int left);
            if (left > 0) { why = NoRoom(left); return false; }
            return true;
        }

        private static string NoRoom(int left) =>
            Loc.Format("attritionCrateNoRoom", "Your other crates don't have room for this one's contents ({0} stacks won't fit).", left);

        private static int Stacks(TEFeatureStorage st)
        {
            int n = 0;
            foreach (ItemStack s in st.itemGrid.items) if (s != null && !s.IsEmpty()) n++;
            return n;
        }

        private class Target
        {
            public TEFeatureStorage Storage;
            public ItemStack[] Items; // working copy
            public bool Changed;
        }

        /// <summary>
        /// Work out where every stack would go, on copies: topping up matching stacks first, then empty
        /// slots. `left` = stacks that won't fit. Nothing real is touched.
        /// </summary>
        private static List<Target> Plan(EntityPlayerLocal p, TEFeatureStorage src, out int left)
        {
            left = 0;
            var plan = new List<Target>();
            foreach (TEFeatureStorage t in CraftFromStorage.OwnBoxes(p))
            {
                if (t == src || InUse.ByAnyone(t.Parent)) continue; // someone has it open: leave it alone
                ItemStack[] own = ClaimStorage.OriginalOf(t).items;
                var copy = new ItemStack[own.Length];
                for (int i = 0; i < own.Length; i++) copy[i] = own[i] == null ? ItemStack.Empty.Clone() : own[i].Clone();
                plan.Add(new Target { Storage = t, Items = copy });
            }

            foreach (ItemStack s0 in src.itemGrid.items)
            {
                if (s0 == null || s0.IsEmpty()) continue;
                ItemStack s = s0.Clone();
                foreach (Target t in plan)
                {
                    for (int i = 0; i < t.Items.Length && s.count > 0; i++)
                    {
                        ItemStack d = t.Items[i];
                        if (d.IsEmpty() || !d.CanStackPartlyWith(s, out int n)) continue;
                        d.count += n;
                        s.count -= n;
                        t.Changed = true;
                    }
                    if (s.count <= 0) break;
                }
                if (s.count > 0)
                {
                    foreach (Target t in plan)
                    {
                        int i = System.Array.FindIndex(t.Items, x => x.IsEmpty());
                        if (i < 0) continue;
                        t.Items[i] = s;
                        t.Changed = true;
                        s = null;
                        break;
                    }
                }
                if (s != null && s.count > 0) left++;
            }
            return plan;
        }

        private static void Commit(TEFeatureStorage src, List<Target> plan)
        {
            foreach (Target t in plan)
            {
                if (!t.Changed) continue;
                ItemStack[] own = ClaimStorage.OriginalOf(t.Storage).items;
                for (int i = 0; i < own.Length; i++) own[i] = t.Items[i];
                t.Storage.Parent.SetModified();
            }
            ItemStack[] items = src.itemGrid.items;
            for (int i = 0; i < items.Length; i++) items[i] = ItemStack.Empty.Clone();
            src.Parent.SetModified();
        }
    }

    /// <summary>Add "Take" to the hold-to-interact menu of crates you may take.</summary>
    [HarmonyPatch(typeof(BlockCompositeTileEntity), nameof(BlockCompositeTileEntity.GetBlockActivationCommands))]
    public static class Patch_CrateTakeCommand
    {
        public static void Postfix(BlockCompositeTileEntity __instance, WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing, ref BlockActivationCommand[] __result)
        {
            if (!Settings.CratePickup || __result == null || __result.Length == 0) return;
            Vector3i pos = _blockPos;
            BlockValue bv = _blockValue;
            if (!__instance.TryGetParentBlockAndTileEntity(ref pos, ref bv, out TileEntityComposite tec)) return;
            if (!CratePickup.Offered(_world, pos, _entityFocusing, tec, out _)) return;
            var cmds = new BlockActivationCommand[__result.Length + 1]; // a copy: the block caches its own array
            __result.CopyTo(cmds, 0);
            cmds[__result.Length] = new BlockActivationCommand(CratePickup.Command, "hand", true);
            __result = cmds;
        }
    }

    [HarmonyPatch(typeof(BlockCompositeTileEntity), nameof(BlockCompositeTileEntity.OnBlockActivated),
        typeof(string), typeof(WorldBase), typeof(Vector3i), typeof(BlockValue), typeof(EntityPlayerLocal))]
    public static class Patch_CrateTake
    {
        public static bool Prefix(BlockCompositeTileEntity __instance, string _commandName, WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player, ref bool __result)
        {
            if (_commandName != CratePickup.Command || !Settings.CratePickup) return true;
            Vector3i pos = _blockPos;
            BlockValue bv = _blockValue;
            if (!__instance.TryGetParentBlockAndTileEntity(ref pos, ref bv, out TileEntityComposite tec)) return true;
            if (!CratePickup.Offered(_world, pos, _player, tec, out TEFeatureStorage st)) return true; // not ours (e.g. the game's own Take)
            CratePickup.Begin(pos, bv, _player, st);
            __result = true;
            return false;
        }
    }
}
