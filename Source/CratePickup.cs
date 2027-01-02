using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Platform;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// Pick up your storage crates. Any storage a player placed inside your land claim or an ally's gets a "Take"
    /// option (hold the interact key). The crate's items move into free space in the other crates of
    /// that base (the ones craft-from-storage links), your own first, then the empty crate goes to
    /// your inventory. If they don't all fit, nothing moves and the crate stays. Done entirely in code,
    /// so the crates' saved data and block definitions are untouched.
    ///
    /// The server moves the items and takes the block away: a client asks it (NetPackageAttritionCrateTake) and is
    /// told how it went.
    /// </summary>
    public static class CratePickup
    {
        public const string Command = "take"; // the game's own "Take" label, already translated

        public enum Answer : byte { Taken, NoRoom, InUse, Damaged, Gone }

        private static PlatformUserIdentifierAbs IdOf(EntityPlayer p) => p is EntityPlayerLocal ? PlatformManager.InternalLocalUserIdentifier
            : GameManager.Instance.GetPersistentPlayerList()?.GetPlayerDataFromEntityID(p.entityId)?.PrimaryId;

        /// <summary>True if this player may take this crate: player-placed storage in their claim or an ally's, not locked to them.</summary>
        public static bool Offered(Vector3i pos, EntityAlive who, TileEntityComposite tec, out TEFeatureStorage st)
        {
            st = null;
            if (!Settings.CratePickup || !(who is EntityPlayer p) || tec == null || !tec.PlayerPlaced) return false;
            if (tec.GetFeature<TEFeaturePickup>() != null) return false; // the game already offers its own Take
            st = tec.GetFeature<TEFeatureStorage>();
            if (st?.itemGrid == null) return false;
            PersistentPlayerData ppd = GameManager.Instance.GetPersistentPlayerList()?.GetPlayerDataFromEntityID(p.entityId);
            if (Claims.Of(ppd, pos, allies: true).Count == 0) return false;
            if (st.lockFeature != null && st.lockFeature.IsLocked() && !(IdOf(p) is PlatformUserIdentifierAbs id && st.lockFeature.IsUserAllowed(id))) return false;
            return true;
        }

        public static void Begin(Vector3i pos, BlockValue bv, EntityPlayerLocal p, TEFeatureStorage st)
        {
            if (bv.damage > 0) { Tell(p, Answer.Damaged, 0); return; }
            // Say so now rather than after the timer. A client may not have every crate's ground loaded: the server will say.
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer && Stacks(st) > 0)
            {
                Plan(p, pos, st, out int left);
                if (left > 0) { Tell(p, Answer.NoRoom, left); return; }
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
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
            {
                SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(NetPackageManager.GetPackage<NetPackageAttritionCrateTake>().Setup(p.entityId, pos, bv.type));
                return;
            }
            Answer how = Take(w, p, pos, bv.type, out int stacks, out uint was);
            Told(p, how, stacks, was);
        }

        /// <summary>Server: empty this crate into the base's others and take it away. was: the block, for the player's inventory.
        /// Nothing moves unless all of it can.</summary>
        public static Answer Take(World w, EntityPlayer p, Vector3i pos, int type, out int stacks, out uint was)
        {
            stacks = 0;
            was = 0;
            BlockValue now = w.GetBlock(pos);
            if (now.type != type || now.ischild) return Answer.Gone;
            if (now.damage > 0) return Answer.Damaged;
            if (!(w.GetTileEntity(pos) is TileEntityComposite tec) || !Offered(pos, p, tec, out TEFeatureStorage st)) return Answer.Gone;
            InUse.Look();
            if (InUse.ByAnyone(tec)) return Answer.InUse;
            int n = Stacks(st);
            if (n > 0)
            {
                List<Target> plan = Plan(p, pos, st, out int left);
                if (left > 0) { stacks = left; return Answer.NoRoom; }
                Commit(st, plan);
                StorageLog.Line($"crate at {pos} taken by {p.EntityName}: {n} stacks moved into {plan.FindAll(t => t.Changed).Count} other claim crates");
            }
            stacks = n;
            was = now.rawData;
            w.SetBlockRPC(pos, BlockValue.Air);
            return Answer.Taken;
        }

        /// <summary>The player's own game: the crate goes to their inventory, or why it doesn't.</summary>
        public static void Told(EntityPlayerLocal p, Answer how, int stacks, uint was)
        {
            if (p == null) return;
            if (how == Answer.Taken)
            {
                var bv = new BlockValue { rawData = was };
                var crate = new ItemStack(bv.ToItemValue(), 1);
                XUi xui = LocalPlayerUI.GetUIForPlayer(p).xui;
                if (!xui.PlayerInventory.AddItem(crate)) xui.PlayerInventory.DropItem(crate);
            }
            Tell(p, how, stacks);
        }

        private static void Tell(EntityPlayerLocal p, Answer how, int stacks)
        {
            switch (how)
            {
                case Answer.Taken:
                    if (stacks > 0) GameManager.ShowTooltip(p, Loc.Format("attritionCrateMoved", "Crate taken. Its {0} stacks went into your other crates.", stacks), _showImmediately: false);
                    return;
                case Answer.NoRoom: GameManager.ShowTooltip(p, NoRoom(stacks), string.Empty, "ui_denied"); return;
                case Answer.InUse: GameManager.ShowTooltip(p, Localization.Get("ttCantPickupInUse"), string.Empty, "ui_denied"); return;
                case Answer.Damaged: GameManager.ShowTooltip(p, Localization.Get("ttRepairBeforePickup"), string.Empty, "ui_denied"); return;
                default: GameManager.ShowTooltip(p, Localization.Get("ttBlockMissingPickup"), string.Empty, "ui_denied"); return;
            }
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
        private static List<Target> Plan(EntityPlayer p, Vector3i pos, TEFeatureStorage src, out int left)
        {
            left = 0;
            var plan = new List<Target>();
            PlatformUserIdentifierAbs me = IdOf(p);
            List<TEFeatureStorage> boxes = CraftFromStorage.Around(p, pos, me, allies: true);
            foreach (TEFeatureStorage t in boxes.OrderBy(b => Equals(b.Parent.Owner, me) ? 0 : 1)) // your own first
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

    /// <summary>Client to server: take this crate for me.</summary>
    [Preserve]
    public class NetPackageAttritionCrateTake : NetPackage
    {
        private int entityId, type;
        private Vector3i pos;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToServer;

        public NetPackageAttritionCrateTake Setup(int id, Vector3i at, int blockType) { entityId = id; pos = at; type = blockType; return this; }

        public override void read(PooledBinaryReader br)
        {
            entityId = br.ReadInt32(); type = br.ReadInt32();
            pos = new Vector3i(br.ReadInt32(), br.ReadInt32(), br.ReadInt32());
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            System.IO.BinaryWriter w = bw;
            w.Write(entityId); w.Write(type); w.Write(pos.x); w.Write(pos.y); w.Write(pos.z);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world == null || !ValidEntityIdForSender(entityId) || !(_world.GetEntity(entityId) is EntityPlayer p) || p.IsDead()) return;
            if ((p.position - pos.ToVector3()).sqrMagnitude > 15f * 15f) return;
            CratePickup.Answer how = CratePickup.Take(_world, p, pos, type, out int stacks, out uint was);
            SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(
                NetPackageManager.GetPackage<NetPackageAttritionCrateTaken>().Setup(how, stacks, was), _onlyClientsAttachedToAnEntity: false, entityId);
        }
    }

    /// <summary>Server to the client who asked: here's the crate, or why not.</summary>
    [Preserve]
    public class NetPackageAttritionCrateTaken : NetPackage
    {
        private CratePickup.Answer how;
        private int stacks;
        private uint was;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionCrateTaken Setup(CratePickup.Answer h, int n, uint block) { how = h; stacks = n; was = block; return this; }

        public override void read(PooledBinaryReader br) { how = (CratePickup.Answer)br.ReadByte(); stacks = br.ReadInt32(); was = br.ReadUInt32(); }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            System.IO.BinaryWriter w = bw;
            w.Write((byte)how); w.Write(stacks); w.Write(was);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks) => CratePickup.Told(_world?.GetPrimaryPlayer(), how, stacks, was);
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
            if (!(_entityFocusing is EntityPlayerLocal) || !CratePickup.Offered(pos, _entityFocusing, tec, out _)) return;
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
            if (!CratePickup.Offered(pos, _player, tec, out TEFeatureStorage st)) return true; // not ours (e.g. the game's own Take)
            CratePickup.Begin(pos, bv, _player, st);
            __result = true;
            return false;
        }
    }
}
