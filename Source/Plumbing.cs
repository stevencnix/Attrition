using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Plumbing (Config/blocks.xml, AttritionPlumbing = sink). A Plumbed Sink is plumbed to the dew collectors in its
    /// building zone: the land claim it stands in. It holds no water of its own: Drink and Fill jars take the jars of
    /// water those collectors have made (boiled water first, from a collector with its Water Filter, then murky water).
    /// So the sink's capacity is what the collectors can hold and its refill rate is how fast they make water: both
    /// grow with every collector in the claim. The empty jar from a drink, and every empty jar swapped in by Fill jars,
    /// goes back into the collectors' jar slots, so they keep making water and no jar is lost (Source/Jars.cs).
    /// Collectors someone has open are left alone. The server does the taking: a host draws directly; a client
    /// reads its synced copy, then asks the server (NetPackageAttritionSinkDraw).
    /// The first plumbing (a wired Water Pump, a filter installed in the sink) is gone: a sink that still holds an
    /// installed filter offers Remove filter, and drops it when picked up or broken.
    /// </summary>
    public static class Plumbing
    {
        public const string Prop = "AttritionPlumbing";
        public const byte None = 0, Sink = 2;
        public const string DrinkCmd = "attritionSinkDrink", FillCmd = "attritionSinkFill", FilterOutCmd = "attritionSinkFilterOut";
        public const string CleanWater = "drinkJarBoiledWater", DirtyWater = "drinkJarRiverWater", FilterItem = "toolDewFilter";
        public const byte FilterBit = 1; // the first plumbing's installed filter, kept in the sink's meta

        public enum Supply { NoClaim, NoCollectors, Empty, Water }

        private static readonly Dictionary<int, byte> kinds = new Dictionary<int, byte>();

        public static void Clear() => kinds.Clear();

        public static byte Kind(Block b)
        {
            if (b == null) return None;
            if (kinds.TryGetValue(b.blockID, out byte k)) return k;
            string v = null;
            b.Properties.ParseString(Prop, ref v);
            k = v == "sink" ? Sink : None;
            kinds[b.blockID] = k;
            return k;
        }

        public static bool HasFilter(BlockValue bv) => (bv.meta & FilterBit) != 0;

        private static ItemValue Clean() => ItemClass.GetItem(CleanWater);
        private static ItemValue Dirty() => ItemClass.GetItem(DirtyWater);

        /// <summary>The land claim block whose area holds pos, any player's.</summary>
        public static Vector3i? ClaimAt(Vector3i pos)
        {
            var ppl = GameManager.Instance.GetPersistentPlayerList();
            if (ppl?.Players == null) return null;
            int half = GameStats.GetInt(EnumGameStats.LandClaimSize) / 2;
            foreach (PersistentPlayerData ppd in ppl.Players.Values)
            {
                if (ppd?.LPBlocks == null) continue;
                foreach (Vector3i lcb in ppd.LPBlocks)
                    if (Mathf.Abs(pos.x - lcb.x) <= half && Mathf.Abs(pos.z - lcb.z) <= half) return lcb;
            }
            return null;
        }

        private static bool IsDewCollector(TileEntityCollector te)
        {
            Block b = te.blockValue.Block;
            if (b == null) return false;
            string type = null;
            b.Properties.ParseString("CollectorType", ref type);
            return type == "DewCollector";
        }

        /// <summary>The dew collectors in the claim around claim (one centred on a land claim block), none open.</summary>
        public static List<TileEntityCollector> Collectors(WorldBase w, Vector3i claim)
        {
            var list = new List<TileEntityCollector>();
            if (!(w is World world)) return list;
            int half = GameStats.GetInt(EnumGameStats.LandClaimSize) / 2;
            var seen = new HashSet<long>();
            for (int x = claim.x - half; x <= claim.x + half + 15; x += 16)
            {
                for (int z = claim.z - half; z <= claim.z + half + 15; z += 16)
                {
                    if (!(world.GetChunkFromWorldPos(Mathf.Min(x, claim.x + half), 0, Mathf.Min(z, claim.z + half)) is Chunk chunk)) continue;
                    if (!seen.Add(chunk.Key)) continue;
                    foreach (TileEntity te in chunk.tileEntities.list)
                    {
                        if (!(te is TileEntityCollector c) || !IsDewCollector(c) || c.IsUserAccessing()) continue;
                        Vector3i p = te.ToWorldPos();
                        if (Mathf.Abs(p.x - claim.x) > half || Mathf.Abs(p.z - claim.z) > half) continue;
                        list.Add(c);
                    }
                }
            }
            return list;
        }

        public static int Count(List<TileEntityCollector> cs, ItemValue iv)
        {
            int n = 0;
            foreach (TileEntityCollector c in cs)
                foreach (ItemStack s in c.Items)
                    if (s != null && !s.IsEmpty() && s.itemValue.type == iv.type) n += s.count;
            return n;
        }

        /// <summary>What the sink at pos has to give, and from how many collectors.</summary>
        public static Supply At(WorldBase w, Vector3i pos, out List<TileEntityCollector> cs, out int clean, out int dirty)
        {
            cs = null; clean = dirty = 0;
            Vector3i? claim = ClaimAt(pos);
            if (claim == null) return Supply.NoClaim;
            cs = Collectors(w, claim.Value);
            if (cs.Count == 0) return Supply.NoCollectors;
            clean = Count(cs, Clean());
            dirty = Count(cs, Dirty());
            return clean + dirty > 0 ? Supply.Water : Supply.Empty;
        }

        /// <summary>
        /// Take count jars of water of this kind out of the collectors, and put as many empty jars back in their jar
        /// slots (any that don't fit go in the output slots just emptied, so a jar is never lost). Returns how many
        /// were taken. Marks the collectors modified when on the server, which sends them to every player.
        /// </summary>
        public static int Draw(List<TileEntityCollector> cs, ItemValue water, int count)
        {
            int taken = 0;
            ItemValue empty = Jars.EmptyJar();
            int maxStack = empty.ItemClass?.Stacknumber.Value ?? 1;
            bool server = SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer;
            foreach (TileEntityCollector c in cs)
            {
                if (taken >= count) break;
                ItemStack[] items = c.Items;
                var freed = new List<int>();
                for (int i = 0; i < items.Length && taken < count; i++)
                {
                    ItemStack s = items[i];
                    if (s == null || s.IsEmpty() || s.itemValue.type != water.type) continue;
                    int n = Mathf.Min(s.count, count - taken);
                    s.count -= n;
                    taken += n;
                    if (s.count <= 0) { items[i] = ItemStack.Empty.Clone(); freed.Add(i); }
                    int back = n;
                    ItemStack[] fuel = c.FuelSlots;
                    for (int f = 0; f < fuel.Length && back > 0; f++)
                    {
                        if (fuel[f] == null || fuel[f].IsEmpty())
                        {
                            int put = Mathf.Min(back, maxStack);
                            fuel[f] = new ItemStack(empty, put);
                            back -= put;
                        }
                        else if (fuel[f].itemValue.type == empty.type && fuel[f].count < maxStack)
                        {
                            int put = Mathf.Min(back, maxStack - fuel[f].count);
                            fuel[f].count += put;
                            back -= put;
                        }
                    }
                    foreach (int slot in freed)
                    {
                        if (back <= 0) break;
                        if (!items[slot].IsEmpty()) continue;
                        int put = Mathf.Min(back, maxStack);
                        items[slot] = new ItemStack(empty, put);
                        back -= put;
                    }
                    if (back > 0) Log.Warning($"[Attrition] Plumbing: {back} empty jar(s) had no room in the dew collector at {c.ToWorldPos()}");
                }
                if (server) c.setModified();
            }
            return taken;
        }

        public static string Why(Supply s) => s switch
        {
            Supply.NoClaim => Loc.Get("attritionSinkNoClaim", "Not plumbed: build the sink inside a land claim, with dew collectors in the same claim."),
            Supply.NoCollectors => Loc.Get("attritionSinkNoCollectors", "No dew collectors in this land claim to draw from."),
            Supply.Empty => Loc.Get("attritionSinkEmpty", "Dry: the dew collectors in this land claim have no water yet."),
            _ => null,
        };

        public static void Use(string cmd, WorldBase w, Vector3i pos, EntityPlayerLocal p)
        {
            BlockValue bv = w.GetBlock(pos);
            if (bv.ischild) { pos += bv.parent; bv = w.GetBlock(pos); }
            if (Kind(bv.Block) != Sink) return;
            var inv = p.PlayerUI.xui.PlayerInventory;

            if (cmd == FilterOutCmd)
            {
                if (!HasFilter(bv)) return;
                var back = new ItemStack(ItemClass.GetItem(FilterItem), 1);
                if (!inv.AddItem(back) && back.count > 0) GameManager.Instance.ItemDropServer(back, p.GetPosition(), Vector3.zero, p.entityId);
                bv.meta = (byte)(bv.meta & ~FilterBit);
                w.SetBlockRPC(new BlockValueRef(pos.x, pos.y, pos.z), bv);
                return;
            }

            Supply s = At(w, pos, out List<TileEntityCollector> cs, out int clean, out int dirty);
            if (s != Supply.Water) { GameManager.ShowTooltip(p, Why(s), string.Empty, "ui_denied"); return; }

            if (cmd == DrinkCmd)
            {
                // A jar's own drink effects (thirst, and murky water's dysentery chance), without the jar: it goes back to the collector.
                ItemValue iv = clean > 0 ? Clean() : Dirty();
                p.MinEventContext.ItemValue = iv;
                iv.FireEvent(MinEventTypes.onSelfPrimaryActionEnd, p.MinEventContext);
                Audio.Manager.BroadcastPlayByLocalPlayer(p.GetPosition(), "player_drinking");
                Commit(w, pos, cs, p, clean > 0 ? 1 : 0, clean > 0 ? 0 : 1);
                return;
            }
            if (cmd != FillCmd) return;

            ItemValue empty = Jars.EmptyJar();
            int have = inv.GetItemCount(empty);
            if (have <= 0) { GameManager.ShowTooltip(p, Loc.Get("attritionNeedJar", "You need an empty jar."), string.Empty, "ui_denied"); return; }
            int nClean = Mathf.Min(have, clean);
            int nDirty = Mathf.Min(have - nClean, dirty);
            inv.RemoveItem(new ItemStack(empty, nClean + nDirty));
            Give(p, Clean(), nClean);
            Give(p, Dirty(), nDirty);
            Commit(w, pos, cs, p, nClean, nDirty);
            Audio.Manager.BroadcastPlayByLocalPlayer(pos.ToVector3() + Vector3.one * 0.5f, "bucketfill_water");
        }

        private static void Give(EntityPlayerLocal p, ItemValue iv, int n)
        {
            if (n <= 0) return;
            var full = new ItemStack(iv, n);
            if (!p.PlayerUI.xui.PlayerInventory.AddItem(full) && full.count > 0)
                GameManager.Instance.ItemDropServer(full, p.GetPosition(), Vector3.zero, p.entityId);
        }

        /// <summary>Take the water out of the collectors: here on a host, and on the server for a client.</summary>
        private static void Commit(WorldBase w, Vector3i sink, List<TileEntityCollector> cs, EntityPlayerLocal p, int clean, int dirty)
        {
            // A client also takes it from its own copy, so a second use before the server's update can't count it again.
            if (clean > 0) Draw(cs, Clean(), clean);
            if (dirty > 0) Draw(cs, Dirty(), dirty);
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(
                NetPackageManager.GetPackage<NetPackageAttritionSinkDraw>().Setup(p.entityId, sink, clean, dirty));
        }

        public static BlockActivationCommand[] Commands(WorldBase w, Vector3i pos, BlockValue bv)
        {
            if (Kind(bv.Block) != Sink) return null;
            if (bv.ischild) { pos += bv.parent; bv = w.GetBlock(pos); }
            // Drink first, so a tap drinks; vanilla's pick up comes after, in the hold-E menu.
            return new[]
            {
                new BlockActivationCommand(DrinkCmd, "water", true),
                new BlockActivationCommand(FillCmd, "water", true),
                new BlockActivationCommand(FilterOutCmd, "hand", HasFilter(bv)),
            };
        }

        public static bool IsOurs(string cmd) => cmd == DrinkCmd || cmd == FillCmd || cmd == FilterOutCmd;

        /// <summary>first, then rest, in a new array (blocks cache their own arrays, so never write into them).</summary>
        public static BlockActivationCommand[] Append(BlockActivationCommand[] first, BlockActivationCommand[] rest)
        {
            var all = new BlockActivationCommand[first.Length + (rest?.Length ?? 0)];
            first.CopyTo(all, 0);
            rest?.CopyTo(all, first.Length);
            return all;
        }

        /// <summary>What looking at a sink says: what its collectors hold, or why it's dry.</summary>
        public static string Status(WorldBase w, Vector3i pos, BlockValue bv)
        {
            Supply s = At(w, pos, out List<TileEntityCollector> cs, out int clean, out int dirty);
            string state;
            if (s == Supply.Water)
            {
                string fmt = Loc.Get("attritionSinkWater", "{0} clean, {1} murky jars of water in {2} dew collector(s)");
                state = string.Format(fmt, clean, dirty, cs.Count);
            }
            else state = Why(s);
            return "{0} " + bv.Block.GetLocalizedBlockName() + "\n" + state;
        }
    }

    /// <summary>A client's sink use: take the water from the collectors in the sink's claim on the server.</summary>
    public class NetPackageAttritionSinkDraw : NetPackage
    {
        private int entityId, clean, dirty;
        private Vector3i sink;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToServer;

        public NetPackageAttritionSinkDraw Setup(int id, Vector3i pos, int c, int d) { entityId = id; sink = pos; clean = c; dirty = d; return this; }

        public override void read(PooledBinaryReader br)
        {
            entityId = br.ReadInt32();
            sink = new Vector3i(br.ReadInt32(), br.ReadInt32(), br.ReadInt32());
            clean = br.ReadInt32(); dirty = br.ReadInt32();
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            System.IO.BinaryWriter w = bw;
            w.Write(entityId); w.Write(sink.x); w.Write(sink.y); w.Write(sink.z); w.Write(clean); w.Write(dirty);
        }


        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world == null || !ValidEntityIdForSender(entityId)) return;
            if (clean < 0 || dirty < 0 || clean + dirty > 1000) return;
            if (Plumbing.Kind(_world.GetBlock(sink).Block) != Plumbing.Sink) return;
            Vector3i? claim = Plumbing.ClaimAt(sink);
            if (claim == null) return;
            List<TileEntityCollector> cs = Plumbing.Collectors(_world, claim.Value);
            if (clean > 0) Plumbing.Draw(cs, ItemClass.GetItem(Plumbing.CleanWater), clean);
            if (dirty > 0) Plumbing.Draw(cs, ItemClass.GetItem(Plumbing.DirtyWater), dirty);
        }
    }

    // The sink is a plain block (vanilla Block), so the patches go on Block. Kind() is a cached lookup, so the
    // check every block pays is cheap.

    [HarmonyPatch(typeof(Block), nameof(Block.GetBlockActivationCommands))]
    public static class Patch_PlumbingCommands
    {
        public static void Postfix(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, ref BlockActivationCommand[] __result)
        {
            BlockActivationCommand[] add = Plumbing.Commands(_world, _blockPos, _blockValue);
            if (add != null) __result = Plumbing.Append(add, __result);
        }
    }

    [HarmonyPatch(typeof(Block), nameof(Block.HasBlockActivationCommands))]
    public static class Patch_PlumbingHasCommands
    {
        public static void Postfix(BlockValue _blockValue, ref bool __result)
        {
            if (Plumbing.Kind(_blockValue.Block) == Plumbing.Sink) __result = true;
        }
    }

    [HarmonyPatch(typeof(Block), nameof(Block.GetActivationText))]
    public static class Patch_PlumbingText
    {
        public static void Postfix(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, ref string __result)
        {
            if (_world == null || Plumbing.Kind(_blockValue.Block) != Plumbing.Sink) return;
            Vector3i pos = _blockValue.ischild ? _blockPos + _blockValue.parent : _blockPos;
            __result = Plumbing.Status(_world, pos, _world.GetBlock(pos));
        }
    }

    [HarmonyPatch(typeof(Block), nameof(Block.OnBlockActivated), typeof(string), typeof(WorldBase), typeof(Vector3i), typeof(BlockValue), typeof(EntityPlayerLocal))]
    public static class Patch_PlumbingUse
    {
        public static bool Prefix(string _commandName, WorldBase _world, Vector3i _blockPos, EntityPlayerLocal _player, ref bool __result)
        {
            if (!Plumbing.IsOurs(_commandName)) return true;
            Plumbing.Use(_commandName, _world, _blockPos, _player);
            __result = true;
            return false;
        }
    }

    /// <summary>A sink from the first plumbing that still holds a filter gives it back when picked up or broken.</summary>
    [HarmonyPatch(typeof(Block), nameof(Block.OnBlockRemoved))]
    public static class Patch_PlumbingFilterDrop
    {
        public static void Postfix(Vector3i _blockPos, BlockValue _blockValue)
        {
            if (_blockValue.ischild || Plumbing.Kind(_blockValue.Block) != Plumbing.Sink || !Plumbing.HasFilter(_blockValue)) return;
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            GameManager.Instance.ItemDropServer(new ItemStack(ItemClass.GetItem(Plumbing.FilterItem), 1),
                _blockPos.ToVector3() + new Vector3(0.5f, 0.75f, 0.5f), Vector3.zero);
        }
    }
}
