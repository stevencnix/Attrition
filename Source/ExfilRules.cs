using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>What it takes to leave by an exfil, rolled for each raid.</summary>
    public enum ExfilRule { Open, Pay, Power, Chance, Pair, Early }

    /// <summary>
    /// Extraction mode: exfils that ask something of you. Each raid one exfil (picked at random) is always open; each
    /// of the others gets one of these:
    /// * Pay: the pilot wants Dukes, paid at the pad;
    /// * Power: dead until someone in the raid throws the power switch somewhere in the zone, which is loud;
    /// * Chance: may not be running this raid (you find out at the pad);
    /// * Pair: needs two of the raid at the pad together (only rolled for parties);
    /// * Early: closes halfway through the raid.
    /// The compass shows each exfil's rule and whether it's open.
    /// </summary>
    public static class ExfilRules
    {
        public const string SwitchBlock = "attritionExfilSwitch";
        private static readonly System.Random Rng = new System.Random();

        // ------------------------------------------------------------ server

        /// <summary>Server, at drop-in: each exfil's rule for this raid, the chance ones rolled, the power switch put down if one needs it.</summary>
        public static void Roll(World w, Extraction.Raid r)
        {
            var rng = Rng;
            int n = r.Zone.Exfils.Count;
            r.Rules.Clear(); r.Running.Clear(); r.Paid.Clear(); r.Power = false; r.HasSwitch = false;
            int open = n > 0 ? rng.Next(n) : 0;
            var pool = new List<ExfilRule> { ExfilRule.Pay, ExfilRule.Power, ExfilRule.Chance, ExfilRule.Early };
            if (r.Members.Count >= 2) pool.Add(ExfilRule.Pair);
            for (int i = 0; i < n; i++)
            {
                ExfilRule rule = i == open ? ExfilRule.Open : pool[rng.Next(pool.Count)];
                r.Rules.Add(rule);
                r.Running.Add(rule != ExfilRule.Chance || rng.NextDouble() < Settings.ExfilChance);
            }
            if (r.Rules.Contains(ExfilRule.Power)) PlaceSwitch(w, r, rng);
            Log.Out($"[Attrition] Raid: exfils in {r.Zone.Name}: {string.Join(", ", r.Rules.Select((x, i) => $"{i + 1} {x}{(x == ExfilRule.Chance ? (r.Running[i] ? " (running)" : " (not running)") : "")}"))}"
                + (r.HasSwitch ? $", power switch at {r.Switch}" : ""));
        }

        /// <summary>The power switch: on open ground (not a roof) somewhere between a quarter and two thirds of the way out from the zone's middle.</summary>
        private static void PlaceSwitch(World w, Extraction.Raid r, System.Random rng)
        {
            BlockValue sw = Block.GetBlockValue(SwitchBlock);
            if (sw.isair) return;
            RaidZone z = r.Zone;
            for (int tries = 0; tries < 60; tries++)
            {
                double ang = rng.NextDouble() * Math.PI * 2, dist = z.Radius * (0.25 + rng.NextDouble() * 0.4);
                int x = Mathf.FloorToInt(z.Center.x + (float)(Math.Cos(ang) * dist)), zz = Mathf.FloorToInt(z.Center.z + (float)(Math.Sin(ang) * dist));
                if (w.GetChunkFromWorldPos(x, 0, zz) == null) continue;
                int h = w.GetHeight(x, zz);
                BlockValue under = w.GetBlock(x, h, zz);
                if (under.isair || !under.Block.shape.IsTerrain()) continue;   // a roof, a road plate, a car: somewhere else
                var at = new Vector3i(x, h + 1, zz);
                if (!w.GetBlock(at).isair || !w.GetBlock(at + Vector3i.up).isair) continue;
                Vector3 toMid = z.Center - at.ToVector3();
                sw.rotation = (byte)(Mathf.Abs(toMid.x) > Mathf.Abs(toMid.z) ? (toMid.x > 0 ? 1 : 3) : (toMid.z > 0 ? 0 : 2));
                w.SetBlockRPC(at, sw);
                r.Switch = at; r.HasSwitch = true;
                return;
            }
            Log.Warning($"[Attrition] Raid: no open ground for {z.Name}'s power switch; its power exfils stay open");
            for (int i = 0; i < r.Rules.Count; i++) if (r.Rules[i] == ExfilRule.Power) r.Rules[i] = ExfilRule.Open;
        }

        /// <summary>Server, at the raid's end: the switch goes (the zone is regenerated anyway once nobody's near).</summary>
        public static void Clear(World w, Extraction.Raid r)
        {
            if (!r.HasSwitch) return;
            r.HasSwitch = false;
            if (w.GetChunkFromWorldPos(r.Switch) != null && w.GetBlock(r.Switch).Block.GetBlockName() == SwitchBlock) w.SetBlockRPC(r.Switch, BlockValue.Air);
        }

        /// <summary>Whether exfil i is open to anyone at all right now (for the compass).</summary>
        public static bool IsOpen(Extraction.Raid r, int i)
        {
            if (i >= r.Rules.Count) return true;
            switch (r.Rules[i])
            {
                case ExfilRule.Power: return r.Power;
                case ExfilRule.Early: return !ClosedEarly(r);
                default: return true;
            }
        }

        public static bool ClosedEarly(Extraction.Raid r) => r.Total > 0f && (r.Left < 0f || r.Left <= r.Total / 2f);

        /// <summary>
        /// Server: may this member leave by exfil i now? null: yes. "": not yet, nothing to say (waiting on their payment).
        /// Anything else: why not, told once per visit.
        /// </summary>
        public static string Blocked(World w, Extraction.Raid r, int i, Extraction.Member m, EntityPlayer p)
        {
            if (i >= r.Rules.Count) return null;
            int num = i + 1;
            switch (r.Rules[i])
            {
                case ExfilRule.Pay:
                    if (r.Paid.Contains(m.Pid + "#" + i)) return null;
                    if (!m.Asked) { m.Asked = true; AskPay(p, i); }
                    return "";
                case ExfilRule.Power:
                    return r.Power ? null : string.Format(Extraction.Loc("attritionExfilNoPower", "[ff8040]Exfil {0}:[-] no power. Someone has to throw the power switch in the zone (it's on your compass)."), num);
                case ExfilRule.Chance:
                    return r.Running[i] ? null : string.Format(Extraction.Loc("attritionExfilNotRunning", "[ff6060]Exfil {0}:[-] nobody's coming here this raid. Try another one."), num);
                case ExfilRule.Pair:
                    Vector3 g = r.Zone.Exfils[i];
                    bool mate = r.Members.Any(o => o != m && o.S == Extraction.State.In && Extraction.Player(w, o) is EntityPlayer q && !q.IsDead() && Extraction.Flat(q.position - g) <= 4f);
                    if (mate) return null;
                    return string.Format(r.Members.Count >= 2
                        ? Extraction.Loc("attritionExfilPair", "[ff8040]Exfil {0}:[-] it takes two of you on the pad together.")
                        : Extraction.Loc("attritionExfilPairSolo", "[ff6060]Exfil {0}:[-] it takes two of you, and you're on your own."), num);
                case ExfilRule.Early:
                    return ClosedEarly(r) ? string.Format(Extraction.Loc("attritionExfilClosed", "[ff6060]Exfil {0}:[-] it closed halfway through the raid. Try another one."), num) : null;
                default:
                    return null;
            }
        }

        private static void AskPay(EntityPlayer p, int i)
        {
            var pkg = NetPackageManager.GetPackage<NetPackageAttritionExfilPay>().Setup(i, Settings.ExfilPay);
            if (p is EntityPlayerLocal) pkg.ProcessPackage(GameManager.Instance.World, GameManager.Instance);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.Clients.ForEntityId(p.entityId)?.SendPackage(pkg);
        }

        /// <summary>Server: a member paid for exfil i.</summary>
        public static void Paid(World w, EntityPlayer p, int i)
        {
            Extraction.Raid r = Extraction.RaidOf(Registry.PlayerId(p));
            Extraction.Member m = Extraction.MemberOf(r, Registry.PlayerId(p));
            if (r == null || m == null || i < 0 || i >= r.Rules.Count || r.Rules[i] != ExfilRule.Pay) return;
            r.Paid.Add(m.Pid + "#" + i);
            Team.Chat(p, string.Format(Extraction.Loc("attritionExfilPaid", "[60ff60]Exfil {0}:[-] paid. Hold here."), i + 1));
            Log.Out($"[Attrition] Raid: {m.Name} paid for exfil {i + 1} of {r.Zone.Name}");
        }

        /// <summary>Server: someone threw a power switch.</summary>
        public static void Switched(World w, EntityPlayer p, Vector3i at)
        {
            Extraction.Raid r = Extraction.Raids.FirstOrDefault(x => x.HasSwitch && x.Switch == at);
            if (r == null || p == null) return;
            if (r.Power) { Team.Chat(p, Extraction.Loc("attritionExfilPowerAlready", "[60ff60]Power:[-] it's already on.")); return; }
            Extraction.Member m = Extraction.MemberOf(r, Registry.PlayerId(p));
            if (m == null || m.S != Extraction.State.In) { Team.Chat(p, Extraction.Loc("attritionExfilPowerNotYours", "[ff8040]Power:[-] this switch belongs to another raid.")); return; }
            r.Power = true;
            Audio.Manager.BroadcastPlay(at.ToVector3() + Vector3.one * 0.5f, "generator_start");
            w.aiDirector?.NotifyNoise(p, at.ToVector3(), "sawed_off_shotgun_fire", 1f);
            var nums = r.Rules.Select((x, i) => (x, i)).Where(t => t.x == ExfilRule.Power).Select(t => (t.i + 1).ToString()).ToList();
            Team.Chat(Extraction.Players(w, r), string.Format(Extraction.Loc("attritionExfilPowerOn", "[60ff60]Power's on[-] ({0} threw the switch): exfil {1} is open. Everything near the switch heard it."), m.Name, string.Join(", ", nums)));
            Log.Out($"[Attrition] Raid: {m.Name} threw the power switch in {r.Zone.Name}");
            Extraction.ResendClocks(w, r);
        }

        // ------------------------------------------------------------ client

        /// <summary>Client: the pilot wants paying. Pay from the bag and belt if there's enough.</summary>
        public static void Pay(EntityPlayerLocal p, int i, int cost)
        {
            if (p == null) return;
            ItemValue coin = ItemClass.GetItem("casinoCoin");
            int have = p.bag.GetItemCount(coin) + p.inventory.GetItemCount(coin);
            if (have < cost)
            {
                GameManager.ShowTooltip(p, string.Format(Loc.Get("attritionExfilCantPay", "The pilot wants {0} Dukes. You have {1}."), cost, have), string.Empty, "ui_denied");
                return;
            }
            int left = cost;
            left -= p.bag.DecItem(coin, left);
            if (left > 0) left -= p.inventory.DecItem(coin, left);
            GameManager.ShowTooltip(p, string.Format(Loc.Get("attritionExfilPaidTip", "You paid the pilot {0} Dukes."), cost), string.Empty, "ui_trader_purchase");
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) Paid(GameManager.Instance.World, p, i);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(NetPackageManager.GetPackage<NetPackageAttritionExfilPaid>().Setup(p.entityId, i));
        }

        /// <summary>Client: the compass label of exfil i, and its colour.</summary>
        public static (string label, Color color) Label(int i, ExfilRule rule, bool open, string name)
        {
            Color green = new Color(0.4f, 1f, 0.4f), amber = new Color(1f, 0.75f, 0.3f), red = new Color(1f, 0.35f, 0.3f);
            string head = $"{name} {i + 1}";
            switch (rule)
            {
                case ExfilRule.Pay: return ($"{head}: " + string.Format(Loc.Get("attritionExfilLabelPay", "pay {0} Dukes"), Settings.ExfilPay), amber);
                case ExfilRule.Power: return open ? ($"{head}: " + Loc.Get("attritionExfilLabelPowered", "powered"), green) : ($"{head}: " + Loc.Get("attritionExfilLabelNoPower", "needs the power switch"), red);
                case ExfilRule.Chance: return ($"{head}: " + Loc.Get("attritionExfilLabelChance", "may not be running"), amber);
                case ExfilRule.Pair: return ($"{head}: " + Loc.Get("attritionExfilLabelPair", "needs two of you"), amber);
                case ExfilRule.Early: return open ? ($"{head}: " + Loc.Get("attritionExfilLabelEarly", "closes halfway"), amber) : ($"{head}: " + Loc.Get("attritionExfilLabelClosed", "closed"), red);
                default: return (head, green);
            }
        }

        public static void ThrowSwitch(EntityPlayerLocal p, Vector3i at)
        {
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) Switched(GameManager.Instance.World, p, at);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(NetPackageManager.GetPackage<NetPackageAttritionExfilSwitch>().Setup(p.entityId, at));
        }
    }

    /// <summary>The power switch in a zone: throw it to power that raid's power exfils.</summary>
    public class BlockAttritionExfilSwitch : Block
    {
        public override string GetActivationText(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) =>
            Loc.Get("attritionExfilSwitchText", "Exfil power switch\n[E] Throw it (loud)");
        public override bool HasBlockActivationCommands(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) => true;
        public override BlockActivationCommand[] GetBlockActivationCommands(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) =>
            new[] { new BlockActivationCommand("attrition_throwSwitch", "electric_switch", true) };
        public override bool OnBlockActivated(string _commandName, WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player)
        { ExfilRules.ThrowSwitch(_player, _blockPos); return true; }
        public override bool OnBlockActivated(WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player)
        { ExfilRules.ThrowSwitch(_player, _blockPos); return true; }
    }

    /// <summary>Server to a player at a pay exfil: the pilot wants paying.</summary>
    [Preserve]
    public class NetPackageAttritionExfilPay : NetPackage
    {
        private int gate, cost;
        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;
        public NetPackageAttritionExfilPay Setup(int g, int c) { gate = g; cost = c; return this; }
        public override void read(PooledBinaryReader br) { gate = br.ReadInt32(); cost = br.ReadInt32(); }
        public override void write(PooledBinaryWriter bw) { base.write(bw); BinaryWriter w = bw; w.Write(gate); w.Write(cost); }
        public override void ProcessPackage(World _world, GameManager _callbacks) => ExfilRules.Pay(_world?.GetPrimaryPlayer(), gate, cost);
    }

    /// <summary>Player to server: paid for an exfil.</summary>
    [Preserve]
    public class NetPackageAttritionExfilPaid : NetPackage
    {
        private int entityId, gate;
        public override NetPackageDirection PackageDirection => NetPackageDirection.ToServer;
        public NetPackageAttritionExfilPaid Setup(int id, int g) { entityId = id; gate = g; return this; }
        public override void read(PooledBinaryReader br) { entityId = br.ReadInt32(); gate = br.ReadInt32(); }
        public override void write(PooledBinaryWriter bw) { base.write(bw); BinaryWriter w = bw; w.Write(entityId); w.Write(gate); }
        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world != null && ValidEntityIdForSender(entityId) && _world.GetEntity(entityId) is EntityPlayer p) ExfilRules.Paid(_world, p, gate);
        }
    }

    /// <summary>Player to server: threw a power switch.</summary>
    [Preserve]
    public class NetPackageAttritionExfilSwitch : NetPackage
    {
        private int entityId;
        private Vector3i at;
        public override NetPackageDirection PackageDirection => NetPackageDirection.ToServer;
        public NetPackageAttritionExfilSwitch Setup(int id, Vector3i a) { entityId = id; at = a; return this; }
        public override void read(PooledBinaryReader br) { entityId = br.ReadInt32(); at = new Vector3i(br.ReadInt32(), br.ReadInt32(), br.ReadInt32()); }
        public override void write(PooledBinaryWriter bw) { base.write(bw); BinaryWriter w = bw; w.Write(entityId); w.Write(at.x); w.Write(at.y); w.Write(at.z); }
        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world != null && ValidEntityIdForSender(entityId) && _world.GetEntity(entityId) is EntityPlayer p) ExfilRules.Switched(_world, p, at);
        }
    }
}
