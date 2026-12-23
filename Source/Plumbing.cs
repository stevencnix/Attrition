using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Plumbing (Config/blocks.xml, AttritionPlumbing = sink). A Plumbed Sink is plumbed to the Water Tanks and dew
    /// collectors in its building zone: the land claim it stands in. It holds no water of its own: Drink and Fill jars
    /// drink the tanks down first (Source/WaterTank.cs: a level, so the water goes straight into your jar), then take
    /// the jars of water the collectors have made, whose empties go back into their jar slots so they keep making water
    /// and no jar is lost (Source/Jars.cs). Clean (boiled) water before murky. Tanks pull from the claim's collectors on
    /// their own (Fill). Collectors someone has open are left alone. The server does the taking: a host draws directly;
    /// a client reads its synced copy, then asks the server (NetPackageAttritionSinkDraw).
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

        public static void Clear() { kinds.Clear(); PipedCollectors.Clear(); }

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

        public static bool IsDewCollector(TileEntityCollector te)
        {
            Block b = te.blockValue.Block;
            if (b == null) return false;
            string type = null;
            b.Properties.ParseString("CollectorType", ref type);
            return type == "DewCollector";
        }

        /// <summary>Somewhere the sink can draw water: a dew collector (jars in its output slots) or a Water Tank (a level).</summary>
        public sealed class Store
        {
            public TileEntityCollector Collector;
            public TEFeatureAttritionWaterTank Tank;
            public bool Tower; // the base's water tower (BaseSupply)
            public bool IsTank => Tank != null;

            public int Count(ItemValue water)
            {
                if (Tower) return water.type == Clean().type ? BaseSupply.Jars(true) : water.type == Dirty().type ? BaseSupply.Jars(false) : 0;
                if (Tank != null) return water.type == Clean().type ? Tank.Clean : water.type == Dirty().type ? Tank.Murky : 0;
                int n = 0;
                foreach (ItemStack s in Collector.Items)
                    if (s != null && !s.IsEmpty() && s.itemValue.type == water.type) n += s.count;
                return n;
            }

            public void Modified()
            {
                if (Tower) return; // BaseSupply.Take tells everyone
                if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return; // a client's copy: the server sends the real one
                if (Tank != null) Tank.SetModified(); else Collector.setModified();
            }
        }

        /// <summary>The tank feature of a tile entity, if it's a Water Tank.</summary>
        public static TEFeatureAttritionWaterTank TankOf(TileEntity te) =>
            te is TileEntityComposite tec ? tec.GetFeature<TEFeatureAttritionWaterTank>() : null;

        /// <summary>
        /// The Water Tanks and dew collectors in the claim around claim (a land claim block), tanks first: a sink drinks
        /// a tank down before it touches the collectors. Collectors someone has open are left out.
        /// </summary>
        public static List<Store> Stores(WorldBase w, Vector3i claim, bool collectors = true, bool tanks = true)
        {
            var list = new List<Store>();
            var tankList = new List<Store>();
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
                        Vector3i p = te.ToWorldPos();
                        if (Mathf.Abs(p.x - claim.x) > half || Mathf.Abs(p.z - claim.z) > half) continue;
                        if (te is TileEntityCollector c)
                        {
                            if (collectors && IsDewCollector(c) && !c.IsUserAccessing()) list.Add(new Store { Collector = c });
                        }
                        else if (tanks && TankOf(te) is TEFeatureAttritionWaterTank t) tankList.Add(new Store { Tank = t });
                    }
                }
            }
            tankList.AddRange(list); // tanks first
            if (tanks && BaseSupply.TowerClaim() == claim) tankList.Insert(0, new Store { Tower = true }); // the base's water tower before them
            return tankList;
        }

        public static int Count(List<Store> stores, ItemValue iv)
        {
            int n = 0;
            foreach (Store st in stores) n += st.Count(iv);
            return n;
        }

        /// <summary>What the sink at pos has to give, from its land claim's dew collectors and tanks.</summary>
        public static Supply At(WorldBase w, Vector3i pos, out List<Store> stores, out int clean, out int dirty)
        {
            stores = null; clean = dirty = 0;
            Vector3i? claim = ClaimAt(pos);
            if (claim == null) return Supply.NoClaim;
            stores = Stores(w, claim.Value);
            if (stores.Count == 0) return Supply.NoCollectors;
            clean = Count(stores, Clean());
            dirty = Count(stores, Dirty());
            return clean + dirty > 0 ? Supply.Water : Supply.Empty;
        }

        /// <summary>Put up to n of iv into slots (onto stacks of it, then empty slots). Returns how many didn't fit.</summary>
        private static int Put(ItemStack[] slots, ItemValue iv, int n, List<int> only = null)
        {
            int maxStack = iv.ItemClass?.Stacknumber.Value ?? 1;
            for (int pass = 0; pass < 2 && n > 0; pass++)
            {
                for (int i = 0; i < slots.Length && n > 0; i++)
                {
                    if (only != null && !only.Contains(i)) continue;
                    ItemStack s = slots[i];
                    bool empty = s == null || s.IsEmpty();
                    if (pass == 0 && !empty && s.itemValue.type == iv.type && s.count < maxStack)
                    {
                        int put = Mathf.Min(n, maxStack - s.count);
                        s.count += put; n -= put;
                    }
                    else if (pass == 1 && empty)
                    {
                        int put = Mathf.Min(n, maxStack);
                        slots[i] = new ItemStack(iv, put); n -= put;
                    }
                }
            }
            return n;
        }

        /// <summary>
        /// Take up to count jars of water of this kind out of one collector's output slots, and put as many empty jars back
        /// in its jar slots so it keeps making water (any that don't fit go in the output slots just emptied, so a jar is
        /// never lost). Returns how many were taken.
        /// </summary>
        public static int TakeJars(TileEntityCollector c, ItemValue water, int count)
        {
            int taken = 0;
            var freed = new List<int>();
            ItemStack[] items = c.Items;
            for (int i = 0; i < items.Length && taken < count; i++)
            {
                ItemStack s = items[i];
                if (s == null || s.IsEmpty() || s.itemValue.type != water.type) continue;
                int n = Mathf.Min(s.count, count - taken);
                s.count -= n;
                taken += n;
                if (s.count <= 0) { items[i] = ItemStack.Empty.Clone(); freed.Add(i); }
            }
            if (taken <= 0) return 0;
            ItemValue empty = Jars.EmptyJar();
            int back = Put(c.FuelSlots, empty, taken);
            if (back > 0) back = Put(items, empty, back, freed);
            if (back > 0) Log.Warning($"[Attrition] Plumbing: {back} empty jar(s) had no room in the dew collector at {c.ToWorldPos()}");
            return taken;
        }

        /// <summary>
        /// Take count jars of water of this kind from the stores: tanks first (their level goes down: the water goes into
        /// your jar), then collectors (their empty jars go back in). Returns how many were taken.
        /// </summary>
        public static int Draw(List<Store> stores, ItemValue water, int count)
        {
            int taken = 0;
            bool clean = water.type == Clean().type;
            foreach (Store st in stores)
            {
                if (taken >= count) break;
                int n;
                if (st.Tower)
                {
                    n = Mathf.Min(count - taken, BaseSupply.Jars(clean));
                    BaseSupply.Take(clean, n);
                }
                else if (st.IsTank)
                {
                    n = Mathf.Min(count - taken, clean ? st.Tank.Clean : st.Tank.Murky);
                    if (clean) st.Tank.Clean -= n; else st.Tank.Murky -= n;
                }
                else n = TakeJars(st.Collector, water, count - taken);
                if (n <= 0) continue;
                taken += n;
                st.Modified();
            }
            return taken;
        }

        /// <summary>
        /// Server: a Water Tank pulls the water the dew collectors in its land claim have made, clean first, up to its
        /// capacity. The collectors get their empty jars back, so they keep making water. Returns true if anything moved.
        /// </summary>
        public static bool Fill(World w, TEFeatureAttritionWaterTank tank)
        {
            int room = tank.Capacity - tank.Clean - tank.Murky;
            if (room <= 0) return false;
            Vector3i? claim = ClaimAt(tank.ToWorldPos());
            if (claim == null) return false;
            bool moved = false;
            foreach (Store st in Stores(w, claim.Value, tanks: false))
            {
                foreach (ItemValue water in new[] { Clean(), Dirty() })
                {
                    if (room <= 0) break;
                    int n = TakeJars(st.Collector, water, room);
                    if (n <= 0) continue;
                    if (water.type == Clean().type) tank.Clean += n; else tank.Murky += n;
                    room -= n;
                    st.Modified();
                    moved = true;
                }
                if (room <= 0) break;
            }
            if (moved) tank.SetModified();
            return moved;
        }

        public static string Why(Supply s) => s switch
        {
            Supply.NoClaim => Loc.Get("attritionSinkNoClaim", "Not plumbed: build the sink inside a land claim, with dew collectors in the same claim."),
            Supply.NoCollectors => Loc.Get("attritionSinkNoCollectors", "No dew collectors or water tanks in this land claim to draw from."),
            Supply.Empty => Loc.Get("attritionSinkEmpty", "Dry: the dew collectors and tanks in this land claim have no water yet."),
            _ => null,
        };

        public static void Use(string cmd, WorldBase w, Vector3i pos, EntityPlayerLocal p)
        {
            BlockValue bv = w.GetBlock(pos);
            if (bv.ischild) { pos += bv.parent; bv = w.GetBlock(pos); }
            if (Kind(bv.Block) != Sink && CampWorkshop.DefOfBlock(bv.Block)?.Kind != BaseSupply.Tower) return; // a sink, or the water tower's tap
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

            Supply s = At(w, pos, out List<Store> cs, out int clean, out int dirty);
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

        /// <summary>Take the water out of the collectors and tanks: here on a host, and on the server for a client.</summary>
        private static void Commit(WorldBase w, Vector3i sink, List<Store> cs, EntityPlayerLocal p, int clean, int dirty)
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
            Supply s = At(w, pos, out List<Store> cs, out int clean, out int dirty);
            string state;
            if (s == Supply.Water)
            {
                int tanks = 0;
                foreach (Store st in cs) if (st.IsTank) tanks++;
                string fmt = Loc.Get("attritionSinkWater", "{0} clean, {1} murky jars of water in {2} dew collector(s) and {3} tank(s)");
                state = string.Format(fmt, clean, dirty, cs.Count - tanks, tanks);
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
            Block at = _world.GetBlock(sink).Block;
            if (Plumbing.Kind(at) != Plumbing.Sink && CampWorkshop.DefOfBlock(at)?.Kind != BaseSupply.Tower) return;
            Vector3i? claim = Plumbing.ClaimAt(sink);
            if (claim == null) return;
            List<Plumbing.Store> cs = Plumbing.Stores(_world, claim.Value);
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
