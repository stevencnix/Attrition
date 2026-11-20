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
    /// unlocked for everyone. Player doors are offered only inside your own land claim; trader doors never.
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

        /// <summary>
        /// True if this player may pick this door: a closed, locked door they aren't allowed through
        /// that no player owns, or one inside their own land claim (whoever placed it).
        /// </summary>
        public static bool Offered(WorldBase w, Vector3i pos, EntityAlive who, TileEntityComposite tec, out TEFeatureLockable lk)
            => Why(w, pos, who, tec, out lk) == null;

        /// <summary>Null if the door can be picked, else why not (for the log).</summary>
        public static string Why(WorldBase w, Vector3i pos, EntityAlive who, TileEntityComposite tec, out TEFeatureLockable lk)
        {
            lk = null;
            if (!Settings.DoorLockpick) return "turned off";
            if (!(who is EntityPlayerLocal) || tec == null || w == null) return "no player or tile entity";
            if (w.IsEditor()) return "editor";
            TEFeatureDoor door = tec.GetFeature<TEFeatureDoor>();
            if (door == null) return "not a door";
            if (door.IsOpen()) return "open";
            if (tec.GetFeature<TEFeatureLockPickable>() != null) return "has the game's own pick";
            lk = tec.GetFeature<TEFeatureLockable>();
            if (lk == null) return "has no lock";
            if (!lk.IsLocked()) return "not locked";
            if (lk.IsUserAllowed(PlatformManager.InternalLocalUserIdentifier)) return "you may already open it";
            if (w is World world && world.GetTraderAreaAt(pos) != null) return "trader door";
            if (tec.Owner != null && !w.IsMyLandProtectedBlock(pos, GameManager.Instance.GetPersistentLocalPlayer()))
                return $"owned by {tec.Owner} and outside your land claim";
            return null;
        }

        private static readonly HashSet<Vector3i> logged = new HashSet<Vector3i>();

        /// <summary>Log once per door why a locked door you can't open has no "Pick lock".</summary>
        public static void LogRefusal(WorldBase w, Vector3i pos, EntityAlive who, TileEntityComposite tec)
        {
            TEFeatureLockable l0 = tec?.GetFeature<TEFeatureLockable>();
            if (tec?.GetFeature<TEFeatureDoor>() == null || l0 == null || !l0.IsLocked()) return; // only locked doors
            string why = Why(w, pos, who, tec, out _);
            if (why == null || !logged.Add(pos)) return;
            Log.Out($"[Attrition] Door lockpick: {tec.TeData.Block.GetBlockName()} at {pos} not pickable: {why}");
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
            if (!DoorLockpick.Offered(_world, pos, _entityFocusing, tec, out _)) { DoorLockpick.LogRefusal(_world, pos, _entityFocusing, tec); return; }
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

namespace Attrition
{
    /// <summary>
    /// Console: atdoor. Reports the block you're looking at as the door code sees it: block and class,
    /// tile entity and features, open/locked/owner, every interaction command and whether it's
    /// enabled, and whether "Pick lock" is offered (or why not). Also written to the game log.
    /// </summary>
    public class ConsoleCmdAtDoor : ConsoleCmdAbstract
    {
        public override bool IsExecuteOnClient => true;
        public override string[] getCommands() => new[] { "atdoor" };
        public override string getDescription() => "Attrition: report the door (or block) you're looking at, and why it can or can't be lockpicked";

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            var c = SingletonMonoBehaviour<SdtdConsole>.Instance;
            void Say(string s) { c.Output(s); Log.Out("[Attrition] atdoor: " + s); }
            World w = GameManager.Instance.World;
            EntityPlayerLocal p = w?.GetPrimaryPlayer();
            if (p == null) { Say("No local player."); return; }
            WorldRayHitInfo hi = p.HitInfo;
            if (hi == null || !hi.bHitValid) { Say("You aren't looking at anything. Close the console with the crosshair on the door, then reopen it and run atdoor."); return; }
            Vector3i pos = hi.hit.blockPos;
            BlockValue bv = w.GetBlock(pos);
            Block b = bv.Block;
            Say($"hit {hi.tag} at {pos}, distance {Mathf.Sqrt(hi.hit.distanceSq):0.0} m (activation reach {Mathf.Sqrt(b.GetActivationDistanceSq()):0.0} m)");
            Say($"block {b.GetBlockName()} class {b.GetType().Name}{(bv.ischild ? " (child part)" : "")}");
            if (bv.ischild && b.multiBlockPos != null) { pos = b.multiBlockPos.GetParentPos(pos, bv); bv = w.GetBlock(pos); Say($"parent {bv.Block.GetBlockName()} at {pos}"); }
            Say($"has commands: {b.HasBlockActivationCommands(w, bv, pos, p)}, activation text: {b.GetActivationText(w, bv, pos, p) ?? "(none)"}");
            foreach (BlockActivationCommand cmd in b.GetBlockActivationCommands(w, bv, pos, p))
                Say($"  command {cmd.text} enabled={cmd.enabled}");
            TileEntity te = w.GetTileEntity(pos);
            if (!(te is TileEntityComposite tec)) { Say($"tile entity: {te?.GetType().Name ?? "none"}"); return; }
            var names = new List<string>();
            foreach (ITileEntityFeature f in tec.modulesInternalOrder) names.Add(f.GetType().Name);
            Say($"features: {string.Join(", ", names)}; owner: {tec.Owner?.ToString() ?? "none"}; you: {PlatformManager.InternalLocalUserIdentifier}");
            TEFeatureDoor door = tec.GetFeature<TEFeatureDoor>();
            TEFeatureLockable lk = tec.GetFeature<TEFeatureLockable>();
            Say($"door open: {door?.IsOpen().ToString() ?? "-"}; locked: {lk?.IsLocked().ToString() ?? "-"}; you may open: {lk?.IsUserAllowed(PlatformManager.InternalLocalUserIdentifier).ToString() ?? "-"}; in your claim: {w.IsMyLandProtectedBlock(pos, GameManager.Instance.GetPersistentLocalPlayer())}");
            Say("pick lock: " + (DoorLockpick.Why(w, pos, p, tec, out _) ?? "offered"));
        }
    }
}
