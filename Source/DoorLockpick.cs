using System.Collections.Generic;
using HarmonyLib;
using Platform;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Pick the lock of a locked POI door. Vanilla has lockpickable safes and chests but no door with
    /// that feature, so a door a prefab placed locked ("jammed") can only be broken. Such doors get a
    /// "Pick lock" option (hold the interact key) that works like picking a safe: it takes a lockpick
    /// from your inventory, runs a timer, may break picks along the way (progress is kept), and the
    /// Lock Picking perk and lockpick mods speed it up and save picks. When it finishes the door is
    /// unlocked for everyone. Doors placed by players and trader doors are never offered.
    ///
    /// Done in code: no block definition changes. The unlock goes through the door's own lock state,
    /// which multiplayer clients send to the server the same way the owner's "unlock" does.
    /// </summary>
    public static class DoorLockpick
    {
        public const string Command = "pick"; // the game's own "Pick lock" label and icon
        public const string Item = "resourceLockPick";

        // Progress (0..1) on doors you started on, this session only, like vanilla safes.
        private static readonly Dictionary<Vector3i, float> progress = new Dictionary<Vector3i, float>();

        /// <summary>True if this player may pick this door: a locked door that no player placed or owns.</summary>
        public static bool Offered(WorldBase w, Vector3i pos, EntityAlive who, TileEntityComposite tec, out TEFeatureLockable lk)
        {
            lk = null;
            if (!Settings.DoorLockpick || !(who is EntityPlayerLocal) || tec == null || tec.PlayerPlaced || tec.Owner != null) return false;
            if (w == null || w.IsEditor()) return false;
            TEFeatureDoor door = tec.GetFeature<TEFeatureDoor>();
            if (door == null || door.IsOpen() || tec.GetFeature<TEFeatureLockPickable>() != null) return false;
            lk = tec.GetFeature<TEFeatureLockable>();
            if (lk == null || !lk.IsLocked() || lk.IsUserAllowed(PlatformManager.InternalLocalUserIdentifier)) return false;
            if (w is World world && world.GetTraderAreaAt(pos) != null) return false; // trader gates close at night
            return true;
        }

        public static void Begin(Vector3i pos, EntityPlayerLocal p)
        {
            ItemValue pick = ItemClass.GetItem(Item);
            if (pick == null || pick.IsEmpty()) return;
            var ui = p.PlayerUI;
            if (ui.xui.PlayerInventory.GetItemCount(pick) == 0)
            {
                ui.xui.CollectedItemList.AddItemStack(new ItemStack(pick, 0), _bAddOnlyIfNotExisting: true);
                GameManager.ShowTooltip(p, Localization.Get("ttLockpickMissing"));
                return;
            }
            p.AimingGun = false;

            float full = EffectManager.GetValue(PassiveEffects.LockPickTime, p.inventory.holdingItemItemValue, Settings.DoorLockpickSeconds, p);
            float breakChance = Mathf.Clamp01(EffectManager.GetValue(PassiveEffects.LockPickBreakChance, p.inventory.holdingItemItemValue, Settings.DoorLockpickBreakChance, p));
            full = Mathf.Max(0.5f, full);
            progress.TryGetValue(pos, out float done);
            float left = full * (1f - done);

            var data = new TimerEventData { Data = new object[] { pos, p } };
            // Each pick breaks with breakChance, somewhere in what's left of the job.
            if (p.rand.RandomFloat < breakChance) data.AlternateTime = full - left + Mathf.Clamp(p.rand.RandomFloat, 0.05f, 0.95f) * left;
            data.FullTimeFinishEvent += Done;
            data.AlternateEvent += Broke;
            data.CloseEvent += Stopped;
            XUiC_Timer.OpenTimer(ui.xui, full, data, left);
            GTSound(pos, "Misc/unlocking");
        }

        private static void Keep(TimerEventData td)
        {
            var pos = (Vector3i)((object[])td.Data)[0];
            progress.TryGetValue(pos, out float had);
            progress[pos] = Mathf.Clamp(Mathf.Max(had, td.Completion), 0f, 0.99f);
        }

        private static void Stopped(TimerEventData td) => Keep(td);

        private static void Broke(TimerEventData td)
        {
            var a = (object[])td.Data;
            var pos = (Vector3i)a[0];
            if (!(a[1] is EntityPlayerLocal p)) return;
            Keep(td);
            var stack = new ItemStack(ItemClass.GetItem(Item), 1);
            p.PlayerUI.xui.PlayerInventory.RemoveItem(stack);
            p.PlayerUI.xui.CollectedItemList.RemoveItemStack(stack);
            GameManager.ShowTooltip(p, Localization.Get("ttLockpickBroken"));
            GTSound(pos, "Misc/locked");
        }

        private static void Done(TimerEventData td)
        {
            var a = (object[])td.Data;
            var pos = (Vector3i)a[0];
            if (!(a[1] is EntityPlayerLocal p)) return;
            World w = GameManager.Instance.World;
            progress.Remove(pos);
            if (w == null || !(w.GetTileEntity(pos) is TileEntityComposite tec) || !Offered(w, pos, p, tec, out TEFeatureLockable lk)) return;
            lk.SetLocked(false); // marks the tile entity modified: saved, and sent to the server / other players
            GTSound(pos, "Misc/unlocking");
            GameManager.ShowTooltip(p, Loc.Get("attritionDoorPicked", "Door unlocked."), _showImmediately: false);
            SkillEngine.Activity(p, "lockpick", 1f);
        }

        private static void GTSound(Vector3i pos, string sound) =>
            Audio.Manager.BroadcastPlayByLocalPlayer(pos.ToVector3() + Vector3.one * 0.5f, sound);
    }

    /// <summary>Add "Pick lock" to the hold-to-interact menu of locked POI doors.</summary>
    [HarmonyPatch(typeof(BlockCompositeTileEntity), nameof(BlockCompositeTileEntity.GetBlockActivationCommands))]
    public static class Patch_DoorPickCommand
    {
        public static void Postfix(BlockCompositeTileEntity __instance, WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing, ref BlockActivationCommand[] __result)
        {
            if (!Settings.DoorLockpick || __result == null || __result.Length == 0) return;
            Vector3i pos = _blockPos;
            BlockValue bv = _blockValue;
            if (!__instance.TryGetParentBlockAndTileEntity(ref pos, ref bv, out TileEntityComposite tec)) return;
            if (!DoorLockpick.Offered(_world, pos, _entityFocusing, tec, out _)) return;
            var cmds = new BlockActivationCommand[__result.Length + 1]; // a copy: the block caches its own array
            __result.CopyTo(cmds, 0);
            cmds[__result.Length] = new BlockActivationCommand(DoorLockpick.Command, "unlock", true);
            __result = cmds;
        }
    }

    [HarmonyPatch(typeof(BlockCompositeTileEntity), nameof(BlockCompositeTileEntity.OnBlockActivated),
        typeof(string), typeof(WorldBase), typeof(Vector3i), typeof(BlockValue), typeof(EntityPlayerLocal))]
    public static class Patch_DoorPick
    {
        public static bool Prefix(BlockCompositeTileEntity __instance, string _commandName, WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player, ref bool __result)
        {
            if (_commandName != DoorLockpick.Command || !Settings.DoorLockpick) return true;
            Vector3i pos = _blockPos;
            BlockValue bv = _blockValue;
            if (!__instance.TryGetParentBlockAndTileEntity(ref pos, ref bv, out TileEntityComposite tec)) return true;
            if (!DoorLockpick.Offered(_world, pos, _player, tec, out _)) return true; // not ours (e.g. a safe's own pick)
            DoorLockpick.Begin(pos, _player);
            __result = true;
            return false;
        }
    }
}
