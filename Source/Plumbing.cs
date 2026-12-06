using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Plumbing (Config/blocks.xml, AttritionPlumbing = pump | pipe | filter | sink). A Water Pump that touches
    /// water (a river, lake or pond) and a powered Appliance Outlet pumps without limit. Water Pipe blocks carry it,
    /// touching face to face, to a Plumbed Sink, which then has Drink and Fill jars. A Water Filter placed in the
    /// line between them makes the water clean (boiled water); without one it's dirty (river water, with its
    /// dysentery chance). Where several lines lead to the sink, any one through a filter makes it clean.
    /// Works for every player: each checks the blocks around them, as the server sends them.
    /// </summary>
    public static class Plumbing
    {
        public const string Prop = "AttritionPlumbing";
        public const byte None = 0, Pump = 1, Pipe = 2, Filter = 3, Sink = 4;
        public const string DrinkCmd = "attritionSinkDrink", FillCmd = "attritionSinkFill", CheckCmd = "attritionPumpCheck";
        public const string CleanWater = "drinkJarBoiledWater", DirtyWater = "drinkJarRiverWater";
        public const int MaxPipes = 2048; // a line longer than this isn't followed

        public enum Supply { NoLine, NoPower, NoWater, Dirty, Clean }

        private static readonly Dictionary<int, byte> kinds = new Dictionary<int, byte>();
        private static readonly Dictionary<Vector3i, KeyValuePair<float, Supply>> cache = new Dictionary<Vector3i, KeyValuePair<float, Supply>>();

        private static readonly Vector3i[] Dirs =
        {
            Vector3i.up, Vector3i.down, Vector3i.forward, Vector3i.back, Vector3i.left, Vector3i.right,
        };

        public static void Clear() { kinds.Clear(); cache.Clear(); }

        public static byte Kind(Block b)
        {
            if (b == null) return None;
            if (kinds.TryGetValue(b.blockID, out byte k)) return k;
            string v = null;
            b.Properties.ParseString(Prop, ref v);
            k = v == "pump" ? Pump : v == "pipe" ? Pipe : v == "filter" ? Filter : v == "sink" ? Sink : None;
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

        private static void Footprint(Vector3i pos, BlockValue bv, List<Vector3i> into)
        {
            into.Clear();
            Block b = bv.Block;
            if (b == null || !b.isMultiBlock || b.multiBlockPos == null) { into.Add(pos); return; }
            for (int i = 0; i < b.multiBlockPos.Length; i++) into.Add(pos + b.multiBlockPos.Get(i, bv.type, bv.rotation));
        }

        private static readonly List<Vector3i> fp = new List<Vector3i>();

        /// <summary>A pump runs while a powered Appliance Outlet touches it and it touches water.</summary>
        public static Supply PumpState(WorldBase w, Vector3i pump)
        {
            if (!Appliances.Powered(w, pump)) return Supply.NoPower;
            if (!(w is World world)) return Supply.NoWater;
            Footprint(pump, w.GetBlock(pump), fp);
            foreach (Vector3i b in fp)
            {
                if (world.IsWater(b)) return Supply.Clean;
                foreach (Vector3i d in Dirs) if (world.IsWater(b + d)) return Supply.Clean;
            }
            return Supply.NoWater;
        }

        /// <summary>What comes out of the sink at pos (its origin block). Rechecked at most twice a second.</summary>
        public static Supply At(WorldBase w, Vector3i sink)
        {
            float now = Time.time;
            if (cache.TryGetValue(sink, out var c) && now - c.Key < 0.5f) return c.Value;
            Supply s = Trace(w, sink);
            cache[sink] = new KeyValuePair<float, Supply>(now, s);
            return s;
        }

        private struct Node { public Vector3i Pos; public bool Filtered; }

        private static readonly Queue<Node> queue = new Queue<Node>();
        private static readonly HashSet<Vector3i> seenRaw = new HashSet<Vector3i>(), seenFiltered = new HashSet<Vector3i>();
        private static readonly List<Vector3i> sinkFp = new List<Vector3i>();

        /// <summary>
        /// Follows the pipes from the sink, remembering whether a filter has been passed (a block can be reached
        /// both ways). A running pump reached through a filter gives clean water; through none, dirty. If no
        /// running pump is reached, says why the best one found isn't running.
        /// </summary>
        private static Supply Trace(WorldBase w, Vector3i sink)
        {
            queue.Clear(); seenRaw.Clear(); seenFiltered.Clear();
            Supply best = Supply.NoLine;
            Footprint(sink, w.GetBlock(sink), sinkFp);
            foreach (Vector3i s in sinkFp) seenRaw.Add(s);
            foreach (Vector3i s in sinkFp) Spread(w, s, false, ref best);
            int steps = 0;
            while (queue.Count > 0 && steps++ < MaxPipes)
            {
                Node n = queue.Dequeue();
                Spread(w, n.Pos, n.Filtered, ref best);
                if (best == Supply.Clean) break;
            }
            queue.Clear();
            return best;
        }

        private static void Spread(WorldBase w, Vector3i from, bool filtered, ref Supply best)
        {
            foreach (Vector3i d in Dirs)
            {
                Vector3i q = Origin(w, from + d, out BlockValue bv);
                byte k = Kind(bv.Block);
                if (k == Pump)
                {
                    Supply p = PumpState(w, q);
                    if (p == Supply.Clean) p = filtered ? Supply.Clean : Supply.Dirty;
                    if (p > best) best = p;
                    continue;
                }
                if (k != Pipe && k != Filter) continue;
                bool f = filtered || k == Filter;
                if (!(f ? seenFiltered : seenRaw).Add(q)) continue;
                queue.Enqueue(new Node { Pos = q, Filtered = f });
            }
        }

        public static string Why(Supply s) => s switch
        {
            Supply.NoLine => Loc.Get("attritionSinkNoLine", "No pipe connects this sink to a water pump."),
            Supply.NoPower => Loc.Get("attritionSinkNoPower", "The pump has no power. Wire it through an Appliance Outlet touching it."),
            Supply.NoWater => Loc.Get("attritionSinkNoWater", "The pump isn't in water. Place it in or beside a river, lake or pond."),
            _ => null,
        };

        public static void Use(string cmd, WorldBase w, Vector3i pos, EntityPlayerLocal p)
        {
            pos = Origin(w, pos, out BlockValue bv);
            if (cmd == CheckCmd && Kind(bv.Block) == Pump) { GameManager.ShowTooltip(p, Status(w, pos, bv.Block)); return; }
            if (Kind(bv.Block) != Sink) return;
            cache.Remove(pos);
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

            ItemValue empty = Jars.EmptyJar();
            var inv = p.PlayerUI.xui.PlayerInventory;
            int have = inv.GetItemCount(empty);
            if (have <= 0) { GameManager.ShowTooltip(p, Loc.Get("attritionNeedJar", "You need an empty jar."), string.Empty, "ui_denied"); return; }
            inv.RemoveItem(new ItemStack(empty, have));
            var full = new ItemStack(ItemClass.GetItem(water), have);
            if (!inv.AddItem(full) && full.count > 0) GameManager.Instance.ItemDropServer(full, p.GetPosition(), Vector3.zero, p.entityId);
            Audio.Manager.BroadcastPlayByLocalPlayer(pos.ToVector3() + Vector3.one * 0.5f, "bucketfill_water");
        }

        public static BlockActivationCommand[] Commands(Block b) => Kind(b) switch
        {
            Sink => new[] { new BlockActivationCommand(DrinkCmd, "water", true), new BlockActivationCommand(FillCmd, "water", true) },
            Pump => new[] { new BlockActivationCommand(CheckCmd, "search", true) },
            _ => null,
        };

        public static bool IsOurs(string cmd) => cmd == DrinkCmd || cmd == FillCmd || cmd == CheckCmd;

        public static BlockActivationCommand[] Append(BlockActivationCommand[] cmds, BlockActivationCommand[] add)
        {
            var all = new BlockActivationCommand[(cmds?.Length ?? 0) + add.Length]; // a copy: blocks cache their own arrays
            cmds?.CopyTo(all, 0);
            add.CopyTo(all, cmds?.Length ?? 0);
            return all;
        }

        /// <summary>What looking at a plumbing block says.</summary>
        public static string Status(WorldBase w, Vector3i pos, Block b)
        {
            byte k = Kind(b);
            if (k == Sink)
            {
                Supply s = At(w, pos);
                string state = s == Supply.Clean ? Loc.Get("attritionSinkClean", "clean water")
                    : s == Supply.Dirty ? Loc.Get("attritionSinkDirty", "dirty water: put a Water Filter in the line")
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

    [HarmonyPatch(typeof(Block), nameof(Block.HasBlockActivationCommands))]
    public static class Patch_PlumbingHas
    {
        public static void Postfix(BlockValue _blockValue, ref bool __result)
        {
            if (!__result && Plumbing.Commands(_blockValue.Block) != null) __result = true;
        }
    }

    [HarmonyPatch(typeof(Block), nameof(Block.GetBlockActivationCommands))]
    public static class Patch_PlumbingCommands
    {
        public static void Postfix(BlockValue _blockValue, ref BlockActivationCommand[] __result)
        {
            BlockActivationCommand[] add = Plumbing.Commands(_blockValue.Block);
            if (add != null) __result = Plumbing.Append(__result, add);
        }
    }

    [HarmonyPatch(typeof(Block), nameof(Block.GetActivationText))]
    public static class Patch_PlumbingText
    {
        public static void Postfix(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, ref string __result)
        {
            if (__result != null || _world == null || Plumbing.Kind(_blockValue.Block) == Plumbing.None) return;
            Vector3i pos = _blockValue.ischild ? _blockPos + _blockValue.parent : _blockPos;
            __result = Plumbing.Status(_world, pos, _world.GetBlock(pos).Block);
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
}
