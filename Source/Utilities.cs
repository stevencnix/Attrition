using System.Collections.Generic;
using System.Xml.Linq;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// The town's water and power (settings.xml &lt;Utilities&gt;). Each world rolls the day its water cuts
    /// and, a few days later, the day its power cuts (server, saved in Attrition_world.xml, sent to clients
    /// with the area sync). Until then sinks give clean water and Appliance Outlets with nothing wired to
    /// them run off the grid. After the cut, each sink and toilet tank holds a few jars, once.
    ///
    /// What's left in a sink or tank is kept in the block's meta (0 = not touched since the cut, else
    /// 1 + jars left), so the game saves and syncs it with the block. Sinks in a trader compound always run.
    /// </summary>
    public static class Utilities
    {
        public const string WaterProp = "AttritionWater"; // sink | toilet on the block
        public const byte None = 0, Sink = 1, Toilet = 2;
        public const string CleanWater = "drinkJarBoiledWater", MurkyWater = "drinkJarRiverWater";

        /// <summary>Day the water / power is off from (in-game day number). 0 = not known yet (client before the first sync).</summary>
        public static int WaterOffDay, PowerOffDay;
        private static bool waterAnnounced, powerAnnounced;

        private static readonly Dictionary<int, byte> kinds = new Dictionary<int, byte>();

        public static int Today => GameManager.Instance?.World is World w ? GameUtils.WorldTimeToDays(w.worldTime) : 0;

        public static bool GridOn => Settings.Utilities && PowerOffDay > 0 && (Today < PowerOffDay || NothingToRestore(power: true));

        /// <summary>A map with no facility of this kind could never get it back, so it never cuts there.</summary>
        public static bool NothingToRestore(bool power) =>
            Settings.Facilities && Facilities.All.Count > 0 && (power ? !Facilities.HasPower : !Facilities.HasWater);

        /// <summary>Power at a spot: the town grid until the cut, then a running substation or electric company in reach.</summary>
        public static bool PowerAt(Vector3 pos) => GridOn || Settings.Utilities && Facilities.PowerAt(pos);

        public static bool WaterOn(WorldBase w, Vector3i pos)
        {
            if (!Settings.Utilities || WaterOffDay <= 0) return false;
            if (Today < WaterOffDay || NothingToRestore(power: false)) return true;
            return w is World world && world.GetTraderAreaAt(pos) != null || Facilities.WaterAt(pos.ToVector3());
        }

        public static byte Kind(Block b)
        {
            if (b == null || !Settings.Utilities) return None;
            if (kinds.TryGetValue(b.blockID, out byte k)) return k;
            string v = null;
            b.Properties.ParseString(WaterProp, ref v);
            k = v == "sink" ? Sink : v == "toilet" ? Toilet : None;
            kinds[b.blockID] = k;
            return k;
        }

        // ---- server: roll, announce, save ----

        public static void Load(XElement el)
        {
            kinds.Clear();
            WaterOffDay = PowerOffDay = 0;
            waterAnnounced = powerAnnounced = false;
            if (el == null) return;
            WaterOffDay = (int?)el.Attribute("water") ?? 0;
            PowerOffDay = (int?)el.Attribute("power") ?? 0;
            waterAnnounced = el.Attribute("waterSaid") != null;
            powerAnnounced = el.Attribute("powerSaid") != null;
        }

        public static XElement Save() => new XElement("Utilities",
            new XAttribute("water", WaterOffDay), new XAttribute("power", PowerOffDay),
            waterAnnounced ? new XAttribute("waterSaid", 1) : null,
            powerAnnounced ? new XAttribute("powerSaid", 1) : null);

        /// <summary>Server, once per world: roll the cut days. A world already past them cuts on load.</summary>
        public static void EnsureRolled()
        {
            if (WaterOffDay > 0 && PowerOffDay > 0) return;
            var r = new System.Random();
            WaterOffDay = r.Next(Settings.WaterOffFrom, Settings.WaterOffTo + 1);
            PowerOffDay = Mathf.Clamp(WaterOffDay + r.Next(Settings.PowerAfterFrom, Settings.PowerAfterTo + 1), WaterOffDay, Mathf.Max(WaterOffDay, Settings.PowerLatest));
            Log.Out($"[Attrition] Utilities: water cuts on day {WaterOffDay}, power on day {PowerOffDay}");
            Registry.Save();
        }

        public static void Tick(World w)
        {
            if (!Settings.Utilities || !Registry.Loaded || WaterOffDay <= 0 || w.GetPlayers().Count == 0) return;
            int day = GameUtils.WorldTimeToDays(w.worldTime);
            bool changed = false;
            if (!waterAnnounced && day >= WaterOffDay && !NothingToRestore(power: false)) { Announce(w, Loc.Get("attritionWaterOff", "The taps have run dry.")); waterAnnounced = changed = true; }
            if (!powerAnnounced && day >= PowerOffDay && !NothingToRestore(power: true)) { Announce(w, Loc.Get("attritionPowerOff", "The power is out.")); powerAnnounced = changed = true; }
            if (changed) Registry.Save();
        }

        private static void Announce(World w, string text)
        {
            foreach (EntityPlayer p in w.GetPlayers()) GameManager.ShowTooltipMP(p, text, "ui_denied");
            Log.Out("[Attrition] Utilities: " + text);
        }

        /// <summary>Console: cut the water and/or power now, or put them back on the rolled days.</summary>
        public static void Set(World w, string what)
        {
            int day = GameUtils.WorldTimeToDays(w.worldTime);
            if (what == "water" || what == "both") { WaterOffDay = day; waterAnnounced = false; }
            if (what == "power" || what == "both") { PowerOffDay = day; powerAnnounced = false; }
            if (what == "reroll") { WaterOffDay = PowerOffDay = 0; waterAnnounced = powerAnnounced = false; EnsureRolled(); }
            Registry.Save();
        }

        // ---- sinks and toilets ----

        public static Vector3i Parent(Vector3i pos, BlockValue bv) =>
            bv.ischild && bv.Block?.multiBlockPos != null ? bv.Block.multiBlockPos.GetParentPos(pos, bv) : pos;

        /// <summary>Jars left in a sink or tank after the cut, rolling the amount the first time.</summary>
        private static int Left(BlockValue bv, byte kind)
        {
            if (bv.meta > 0) return bv.meta - 1;
            return kind == Toilet ? Random.Range(Settings.ToiletJarsMin, Settings.ToiletJarsMax + 1) : Random.Range(Settings.SinkJarsMin, Settings.SinkJarsMax + 1);
        }

        private static void SetLeft(WorldBase w, Vector3i pos, int left)
        {
            BlockValue bv = w.GetBlock(pos);
            bv.meta = (byte)Mathf.Clamp(left + 1, 1, 15);
            w.SetBlockRPC(new BlockValueRef(pos.x, pos.y, pos.z), bv); // saved with the chunk, sent to everyone
        }

        public static void Use(string cmd, WorldBase w, Vector3i pos, EntityPlayerLocal p)
        {
            pos = Parent(pos, w.GetBlock(pos));
            BlockValue bv = w.GetBlock(pos);
            byte kind = Kind(bv.Block);
            if (kind == None) return;
            bool on = kind == Sink && WaterOn(w, pos);
            int left = on ? int.MaxValue : Left(bv, kind);
            if (left <= 0) { GameManager.ShowTooltip(p, Loc.Get(kind == Toilet ? "attritionTankDry" : "attritionSinkDry", kind == Toilet ? "The tank is empty." : "The tap is dry."), string.Empty, "ui_denied"); return; }

            int used;
            if (cmd == DrinkCmd)
            {
                p.Buffs.SetCustomVar("$waterAmountAdd", p.Buffs.GetCustomVar("$waterAmountAdd") + 20f);
                p.Buffs.AddBuff("buffProcessConsumables");
                Audio.Manager.BroadcastPlayByLocalPlayer(p.GetPosition(), "player_drinking");
                used = 1;
            }
            else
            {
                ItemValue empty = Jars.EmptyJar();
                var inv = p.PlayerUI.xui.PlayerInventory;
                int have = inv.GetItemCount(empty);
                if (have <= 0) { GameManager.ShowTooltip(p, Loc.Get("attritionNeedJar", "You need an empty jar."), string.Empty, "ui_denied"); return; }
                used = Mathf.Min(have, left);
                inv.RemoveItem(new ItemStack(empty, used));
                var full = new ItemStack(ItemClass.GetItem(kind == Toilet ? MurkyWater : CleanWater), used);
                if (!inv.AddItem(full) && full.count > 0) GameManager.Instance.ItemDropServer(full, p.GetPosition(), Vector3.zero, p.entityId);
                Audio.Manager.BroadcastPlayByLocalPlayer(pos.ToVector3() + Vector3.one * 0.5f, "bucketfill_water");
            }
            if (!on) SetLeft(w, pos, left - used);
        }

        public const string DrinkCmd = "attritionDrink", FillCmd = "attritionFill", TankCmd = "attritionTank";

        /// <summary>The commands a sink or toilet adds: a sink always (drink, fill jars); a toilet tank only once the water is off.</summary>
        public static BlockActivationCommand[] Commands(WorldBase w, Vector3i pos, byte kind)
        {
            if (kind == None || WaterOffDay <= 0) return null; // a client before its first sync doesn't know yet
            if (kind == Sink) return new[] { new BlockActivationCommand(DrinkCmd, "water", true), new BlockActivationCommand(FillCmd, "water", true) };
            if (kind == Toilet && !WaterOn(w, pos)) return new[] { new BlockActivationCommand(TankCmd, "water", true) };
            return null;
        }

        public static BlockActivationCommand[] Append(BlockActivationCommand[] cmds, BlockActivationCommand[] add)
        {
            var all = new BlockActivationCommand[(cmds?.Length ?? 0) + add.Length]; // a copy: blocks cache their own arrays
            cmds?.CopyTo(all, 0);
            add.CopyTo(all, cmds?.Length ?? 0);
            return all;
        }

        public static bool IsOurs(string cmd) => cmd == DrinkCmd || cmd == FillCmd || cmd == TankCmd;
    }

    // Plain blocks (most sinks).
    [HarmonyPatch(typeof(Block), nameof(Block.HasBlockActivationCommands))]
    public static class Patch_SinkHas
    {
        public static void Postfix(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, ref bool __result)
        {
            if (!__result && Utilities.Commands(_world, _blockPos, Utilities.Kind(_blockValue.Block)) != null) __result = true;
        }
    }

    [HarmonyPatch(typeof(Block), nameof(Block.GetBlockActivationCommands))]
    public static class Patch_SinkCommands
    {
        public static void Postfix(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, ref BlockActivationCommand[] __result)
        {
            BlockActivationCommand[] add = Utilities.Commands(_world, _blockPos, Utilities.Kind(_blockValue.Block));
            if (add != null) __result = Utilities.Append(__result, add);
        }
    }

    [HarmonyPatch(typeof(Block), nameof(Block.GetActivationText))]
    public static class Patch_SinkText
    {
        public static void Postfix(BlockValue _blockValue, ref string __result)
        {
            if (__result == null && Utilities.Kind(_blockValue.Block) == Utilities.Sink)
                __result = Loc.Format("attritionSinkUse", "{0} Use the {1}", "{0}", _blockValue.Block.GetLocalizedBlockName());
        }
    }

    [HarmonyPatch(typeof(Block), nameof(Block.OnBlockActivated), typeof(string), typeof(WorldBase), typeof(Vector3i), typeof(BlockValue), typeof(EntityPlayerLocal))]
    public static class Patch_SinkUse
    {
        public static bool Prefix(string _commandName, WorldBase _world, Vector3i _blockPos, EntityPlayerLocal _player, ref bool __result)
        {
            if (!Utilities.IsOurs(_commandName)) return true;
            Utilities.Use(_commandName, _world, _blockPos, _player);
            __result = true;
            return false;
        }
    }

    // Tile-entity blocks (toilets, the cabinet sink): they have their own commands (search); ours are added.
    [HarmonyPatch(typeof(BlockCompositeTileEntity), nameof(BlockCompositeTileEntity.GetBlockActivationCommands))]
    public static class Patch_TankCommands
    {
        public static void Postfix(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, ref BlockActivationCommand[] __result)
        {
            BlockActivationCommand[] add = Utilities.Commands(_world, _blockPos, Utilities.Kind(_blockValue.Block));
            if (add != null) __result = Utilities.Append(__result, add);
        }
    }

    [HarmonyPatch(typeof(BlockCompositeTileEntity), nameof(BlockCompositeTileEntity.HasBlockActivationCommands))]
    public static class Patch_TankHas
    {
        public static void Postfix(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, ref bool __result)
        {
            if (!__result && Utilities.Commands(_world, _blockPos, Utilities.Kind(_blockValue.Block)) != null) __result = true;
        }
    }

    [HarmonyPatch(typeof(BlockCompositeTileEntity), nameof(BlockCompositeTileEntity.OnBlockActivated), typeof(string), typeof(WorldBase), typeof(Vector3i), typeof(BlockValue), typeof(EntityPlayerLocal))]
    public static class Patch_TankUse
    {
        public static bool Prefix(string _commandName, WorldBase _world, Vector3i _blockPos, EntityPlayerLocal _player, ref bool __result)
        {
            if (!Utilities.IsOurs(_commandName)) return true;
            Utilities.Use(_commandName, _world, _blockPos, _player);
            __result = true;
            return false;
        }
    }

    /// <summary>Console: atutilities [water|power|both|reroll]. When the water and power cut, and testing cuts.</summary>
    public class ConsoleCmdAtUtilities : ConsoleCmdAbstract
    {
        public override string[] getCommands() => new[] { "atutilities" };
        public override string getDescription() => "Attrition: when the water and power cut; 'atutilities water|power|both' cuts them now, 'reroll' rolls new days";

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            var c = SingletonMonoBehaviour<SdtdConsole>.Instance;
            World w = GameManager.Instance?.World;
            if (w == null || !Registry.Loaded) { c.Output("No world loaded (or not the server)."); return; }
            if (!Settings.Utilities) { c.Output("Utilities are turned off in settings.xml."); return; }
            if (_params.Count > 0) Utilities.Set(w, _params[0].ToLowerInvariant());
            int day = GameUtils.WorldTimeToDays(w.worldTime);
            c.Output($"Day {day}. Water {(day < Utilities.WaterOffDay ? "on, cuts on day " + Utilities.WaterOffDay : "off since day " + Utilities.WaterOffDay)}. " +
                     $"Power {(day < Utilities.PowerOffDay ? "on, cuts on day " + Utilities.PowerOffDay : "off since day " + Utilities.PowerOffDay)}.");
        }
    }
}
