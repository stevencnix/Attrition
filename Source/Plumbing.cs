using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Plumbing (Config/blocks.xml, AttritionPlumbing = pump | sink), wired like electricity. The Water Pump and the
    /// Plumbed Sink are vanilla powered blocks (Class Powered), so the wire tool connects them: a generator, battery
    /// bank or solar bank powers the pump, and sinks are wired from the pump (or from a sink wired from it). A sink
    /// runs while it's powered through a pump that's in or beside water (a river, lake or pond), and then has Drink
    /// and Fill jars. Its water is river water, unless a Water Filter (vanilla's dew collector filter,
    /// toolDewFilter) is installed in it: then it's boiled water. The filter is kept in the sink's block meta
    /// (FilterBit), so it's saved with the world and sent to every player; it drops when the sink is picked up or
    /// broken. Works for every player: the wire parent and powered state of each tile entity are synced by vanilla.
    /// </summary>
    public static class Plumbing
    {
        public const string Prop = "AttritionPlumbing";
        public const byte None = 0, Pump = 1, Sink = 2;
        public const string DrinkCmd = "attritionSinkDrink", FillCmd = "attritionSinkFill", CheckCmd = "attritionPumpCheck",
                            FilterInCmd = "attritionSinkFilterIn", FilterOutCmd = "attritionSinkFilterOut";
        public const string CleanWater = "drinkJarBoiledWater", DirtyWater = "drinkJarRiverWater", FilterItem = "toolDewFilter";
        public const byte FilterBit = 1;
        private const int MaxChain = 64; // sinks wired from sinks: a chain longer than this isn't followed

        public enum Supply { NoLine, NoPower, NoWater, Dirty, Clean }

        private static readonly Dictionary<int, byte> kinds = new Dictionary<int, byte>();

        private static readonly Vector3i[] Dirs =
        {
            Vector3i.up, Vector3i.down, Vector3i.forward, Vector3i.back, Vector3i.left, Vector3i.right,
        };

        public static void Clear() => kinds.Clear();

        public static byte Kind(Block b)
        {
            if (b == null) return None;
            if (kinds.TryGetValue(b.blockID, out byte k)) return k;
            string v = null;
            b.Properties.ParseString(Prop, ref v);
            k = v == "pump" ? Pump : v == "sink" ? Sink : None;
            kinds[b.blockID] = k;
            return k;
        }

        /// <summary>The block at pos, moved to its origin if it's part of a bigger block.</summary>
        private static Vector3i Origin(WorldBase w, Vector3i pos, out BlockValue bv)
        {
            bv = w.GetBlock(pos);
            if (bv.ischild) { pos += bv.parent; bv = w.GetBlock(pos); }
            return pos;
        }

        public static bool HasFilter(BlockValue bv) => (bv.meta & FilterBit) != 0;

        private static bool InWater(WorldBase w, Vector3i pos)
        {
            if (!(w is World world)) return false;
            if (world.IsWater(pos)) return true;
            foreach (Vector3i d in Dirs) if (world.IsWater(pos + d)) return true;
            return false;
        }

        private static bool IsPowered(WorldBase w, Vector3i pos) => w.GetTileEntity(pos) is TileEntityPowered te && te.IsPowered;

        /// <summary>A pump runs while it's powered (wired) and in or beside water.</summary>
        public static Supply PumpState(WorldBase w, Vector3i pump)
        {
            if (!IsPowered(w, pump)) return Supply.NoPower;
            return InWater(w, pump) ? Supply.Clean : Supply.NoWater;
        }

        /// <summary>
        /// What comes out of the sink at pos (its origin block). Follows its wire up, through any sinks it's chained
        /// from, to a pump. Wired from anything else (straight from a generator, a relay), it has no water line.
        /// </summary>
        public static Supply At(WorldBase w, Vector3i sink)
        {
            Vector3i pos = sink;
            Vector3i pump = default;
            bool found = false;
            for (int i = 0; i < MaxChain; i++)
            {
                if (!(w.GetTileEntity(pos) is TileEntityPowered te) || !te.HasParent()) break;
                pos = te.GetParent();
                byte k = Kind(w.GetBlock(pos).Block);
                if (k == Pump) { pump = pos; found = true; break; }
                if (k != Sink) break;
            }
            if (!found) return Supply.NoLine;
            Supply p = PumpState(w, pump);
            if (p != Supply.Clean) return p;
            if (!IsPowered(w, sink)) return Supply.NoPower; // the pump runs but can't power this far down the line
            return HasFilter(w.GetBlock(sink)) ? Supply.Clean : Supply.Dirty;
        }

        public static string Why(Supply s) => s switch
        {
            Supply.NoLine => Loc.Get("attritionSinkNoLine", "Not connected to a water pump. Wire it from a Water Pump with the wire tool."),
            Supply.NoPower => Loc.Get("attritionSinkNoPower", "The pump has no power. Wire it from a generator, battery bank or solar bank."),
            Supply.NoWater => Loc.Get("attritionSinkNoWater", "The pump isn't in water. Place it in or beside a river, lake or pond."),
            _ => null,
        };

        private static ItemValue Filter() => ItemClass.GetItem(FilterItem);

        public static void Use(string cmd, WorldBase w, Vector3i pos, EntityPlayerLocal p)
        {
            pos = Origin(w, pos, out BlockValue bv);
            if (cmd == CheckCmd && Kind(bv.Block) == Pump) { GameManager.ShowTooltip(p, Status(w, pos, bv)); return; }
            if (Kind(bv.Block) != Sink) return;
            var inv = p.PlayerUI.xui.PlayerInventory;

            if (cmd == FilterInCmd || cmd == FilterOutCmd)
            {
                bool install = cmd == FilterInCmd;
                if (install == HasFilter(bv)) return;
                if (install)
                {
                    if (inv.GetItemCount(Filter()) <= 0)
                    {
                        GameManager.ShowTooltip(p, Loc.Get("attritionNeedFilter", "You need a Water Filter (the dew collector's)."), string.Empty, "ui_denied");
                        return;
                    }
                    inv.RemoveItem(new ItemStack(Filter(), 1));
                    bv.meta = (byte)(bv.meta | FilterBit);
                }
                else
                {
                    var back = new ItemStack(Filter(), 1);
                    if (!inv.AddItem(back) && back.count > 0) GameManager.Instance.ItemDropServer(back, p.GetPosition(), Vector3.zero, p.entityId);
                    bv.meta = (byte)(bv.meta & ~FilterBit);
                }
                w.SetBlockRPC(new BlockValueRef(pos.x, pos.y, pos.z), bv);
                Audio.Manager.BroadcastPlayByLocalPlayer(pos.ToVector3() + Vector3.one * 0.5f, "craft_place_item");
                return;
            }

            Supply s = At(w, pos);
            if (s != Supply.Clean && s != Supply.Dirty) { GameManager.ShowTooltip(p, Why(s), string.Empty, "ui_denied"); return; }
            string water = s == Supply.Clean ? CleanWater : DirtyWater;

            if (cmd == DrinkCmd)
            {
                // A jar's own drink effects (thirst, and river water's dysentery chance), without the jar.
                ItemValue iv = ItemClass.GetItem(water);
                p.MinEventContext.ItemValue = iv;
                iv.FireEvent(MinEventTypes.onSelfPrimaryActionEnd, p.MinEventContext);
                Audio.Manager.BroadcastPlayByLocalPlayer(p.GetPosition(), "player_drinking");
                return;
            }
            if (cmd != FillCmd) return;

            ItemValue empty = Jars.EmptyJar();
            int have = inv.GetItemCount(empty);
            if (have <= 0) { GameManager.ShowTooltip(p, Loc.Get("attritionNeedJar", "You need an empty jar."), string.Empty, "ui_denied"); return; }
            inv.RemoveItem(new ItemStack(empty, have));
            var full = new ItemStack(ItemClass.GetItem(water), have);
            if (!inv.AddItem(full) && full.count > 0) GameManager.Instance.ItemDropServer(full, p.GetPosition(), Vector3.zero, p.entityId);
            Audio.Manager.BroadcastPlayByLocalPlayer(pos.ToVector3() + Vector3.one * 0.5f, "bucketfill_water");
        }

        public static BlockActivationCommand[] Commands(WorldBase w, Vector3i pos, BlockValue bv, EntityAlive who)
        {
            switch (Kind(bv.Block))
            {
                case Sink:
                    if (bv.ischild) { pos += bv.parent; bv = w.GetBlock(pos); }
                    bool has = HasFilter(bv);
                    bool carrying = who is EntityPlayerLocal p && p.PlayerUI?.xui?.PlayerInventory != null &&
                                    p.PlayerUI.xui.PlayerInventory.GetItemCount(Filter()) > 0;
                    return new[]
                    {
                        new BlockActivationCommand(DrinkCmd, "water", true),
                        new BlockActivationCommand(FillCmd, "water", true),
                        new BlockActivationCommand(FilterInCmd, "hand", !has && carrying),
                        new BlockActivationCommand(FilterOutCmd, "hand", has),
                    };
                case Pump:
                    return new[] { new BlockActivationCommand(CheckCmd, "search", true) };
                default:
                    return null;
            }
        }

        public static bool IsOurs(string cmd) =>
            cmd == DrinkCmd || cmd == FillCmd || cmd == CheckCmd || cmd == FilterInCmd || cmd == FilterOutCmd;

        /// <summary>first, then rest, in a new array (blocks cache their own arrays, so never write into them).</summary>
        public static BlockActivationCommand[] Append(BlockActivationCommand[] first, BlockActivationCommand[] rest)
        {
            var all = new BlockActivationCommand[first.Length + (rest?.Length ?? 0)];
            first.CopyTo(all, 0);
            rest?.CopyTo(all, first.Length);
            return all;
        }

        /// <summary>What looking at a plumbing block says.</summary>
        public static string Status(WorldBase w, Vector3i pos, BlockValue bv)
        {
            Block b = bv.Block;
            byte k = Kind(b);
            if (k == Sink)
            {
                Supply s = At(w, pos);
                string state = s == Supply.Clean ? Loc.Get("attritionSinkClean", "clean water (filtered)")
                    : s == Supply.Dirty ? Loc.Get("attritionSinkDirty", "dirty water: install a Water Filter")
                    : Why(s);
                return "{0} " + b.GetLocalizedBlockName() + "\n" + state;
            }
            if (k == Pump)
            {
                Supply s = PumpState(w, pos);
                return b.GetLocalizedBlockName() + ": " + (s == Supply.Clean ? Loc.Get("attritionPumpRunning", "pumping") : Why(s));
            }
            return null;
        }
    }

    // The pump and the sink are BlockPowered, which overrides these, so the patches go on BlockPowered.

    [HarmonyPatch(typeof(BlockPowered), nameof(BlockPowered.GetBlockActivationCommands))]
    public static class Patch_PlumbingCommands
    {
        public static void Postfix(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing, ref BlockActivationCommand[] __result)
        {
            // Ours go first, so a tap on the sink drinks; vanilla's pick up ("take") stays in the hold-E menu.
            BlockActivationCommand[] add = Plumbing.Commands(_world, _blockPos, _blockValue, _entityFocusing);
            if (add != null) __result = Plumbing.Append(add, __result);
        }
    }

    [HarmonyPatch(typeof(BlockPowered), nameof(BlockPowered.GetActivationText))]
    public static class Patch_PlumbingText
    {
        public static void Postfix(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, ref string __result)
        {
            if (_world == null || Plumbing.Kind(_blockValue.Block) == Plumbing.None) return;
            Vector3i pos = _blockValue.ischild ? _blockPos + _blockValue.parent : _blockPos;
            __result = Plumbing.Status(_world, pos, _world.GetBlock(pos));
        }
    }

    [HarmonyPatch(typeof(BlockPowered), nameof(BlockPowered.OnBlockActivated), typeof(string), typeof(WorldBase), typeof(Vector3i), typeof(BlockValue), typeof(EntityPlayerLocal))]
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

    /// <summary>A sink that's picked up or broken gives its filter back (dropped where it stood).</summary>
    [HarmonyPatch(typeof(BlockPowered), nameof(BlockPowered.OnBlockRemoved))]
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
