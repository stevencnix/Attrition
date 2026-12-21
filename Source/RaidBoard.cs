using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// The raid board in camp (extraction mode): a notice board you use (E) to open a window with the zones, your
    /// party and Pick / Ready / Cancel. The window asks the server; the server answers with what to show and keeps
    /// answering every second while it's open (countdowns, other parties). Admins place it with atraid board.
    /// </summary>
    public class BlockAttritionRaidBoard : Block
    {
        public const string Name = "attritionRaidBoard";

        public override string GetActivationText(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) =>
            Loc.Get("attritionRaidBoardUse", "[E] Raid board");

        public override bool HasBlockActivationCommands(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) => true;

        public override BlockActivationCommand[] GetBlockActivationCommands(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) =>
            new[] { new BlockActivationCommand("open", "map", true) };

        public override bool OnBlockActivated(string _commandName, WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player) =>
            OnBlockActivated(_world, _blockPos, _blockValue, _player);

        public override bool OnBlockActivated(WorldBase _world, Vector3i _blockPos, BlockValue _blockValue, EntityPlayerLocal _player)
        {
            if (!Extraction.On)
            {
                GameManager.ShowTooltip(_player, Loc.Get("attritionRaidBoardOff", "Extraction mode is off on this server."), string.Empty, "ui_denied");
                return true;
            }
            _player.PlayerUI.windowManager.Open(XUiC_RaidBoard.Group, true);
            return true;
        }
    }

    /// <summary>What a board shows, and the button presses, between the window and the server.</summary>
    public static class RaidBoardNet
    {
        public enum Act { Look, Pick, Ready, Cancel, Close }

        // Server: who has a board open, so they get it again every second.
        private static readonly HashSet<int> watching = new HashSet<int>();
        private static float every;

        // Client: the last board the server sent.
        public static string[] ZoneLines = new string[0];
        public static string Status = "", Note = "";
        public static int Mine = -1;
        public static bool Dirty;

        /// <summary>Client: a press on the board.</summary>
        public static void Send(Act a, int zone)
        {
            EntityPlayerLocal p = GameManager.Instance?.World?.GetPrimaryPlayer();
            if (p == null) return;
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) Handle(GameManager.Instance.World, p, a, zone);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(NetPackageManager.GetPackage<NetPackageAttritionRaidAction>().Setup(p.entityId, (int)a, zone));
        }

        /// <summary>Server: a press from a player's board.</summary>
        public static void Handle(World w, EntityPlayer p, Act a, int zone)
        {
            if (!Extraction.On || p == null) return;
            switch (a)
            {
                case Act.Close: watching.Remove(p.entityId); return;
                case Act.Look: watching.Add(p.entityId); Extraction.Notes.Remove(p.entityId); break;
                default: Extraction.Notes.Remove(p.entityId); break; // a new press: the last reply no longer applies
            }
            switch (a)
            {
                case Act.Pick:
                    if (zone < 0 || zone >= Extraction.Zones.Count) { Extraction.Notes[p.entityId] = (Loc.Get("attritionRaidPickFirst", "[ff8040]Raid board:[-] pick a zone first."), Time.time); break; }
                    Extraction.Pick(w, p, (zone + 1).ToString()); break;
                case Act.Ready: Extraction.Ready(w, p); break;
                case Act.Cancel: Extraction.Cancel(w, p); break;
            }
            Push(p);
        }

        /// <summary>Server: every second, the boards that are open.</summary>
        public static void Tick(World w, float dt)
        {
            every += dt;
            if (every < 1f || watching.Count == 0) return;
            every = 0f;
            foreach (int id in watching.ToList())
            {
                if (!(w.GetEntity(id) is EntityPlayer p) || p.IsDead() || !Extraction.InCamp(p.position)) { watching.Remove(id); continue; }
                Push(p);
            }
        }

        public static void Clear() { watching.Clear(); ZoneLines = new string[0]; Status = Note = ""; Mine = -1; Dirty = true; }

        /// <summary>Server: send this player what their board should show, if it's open.</summary>
        public static void Push(EntityPlayer p)
        {
            if (p == null || !watching.Contains(p.entityId)) return;
            World w = GameManager.Instance.World;
            Build(w, p, out string[] zones, out string status, out string note, out int mine);
            ClientInfo ci = SingletonMonoBehaviour<ConnectionManager>.Instance.Clients.ForEntityId(p.entityId);
            if (ci != null) ci.SendPackage(NetPackageManager.GetPackage<NetPackageAttritionRaidBoard>().Setup(zones, status, note, mine));
            else if (p is EntityPlayerLocal) Show(zones, status, note, mine);
        }

        public static void Show(string[] zones, string status, string note, int mine)
        {
            ZoneLines = zones; Status = status; Note = note; Mine = mine; Dirty = true;
        }

        public static void Build(World w, EntityPlayer p, out string[] zones, out string status, out string note, out int mine)
        {
            string pid = Registry.PlayerId(p);
            Extraction.Raid mineRaid = Extraction.RaidOf(pid);
            mine = mineRaid == null ? -1 : Extraction.Zones.IndexOf(mineRaid.Zone);
            List<string> ids = Extraction.PartyOf(p).Select(Registry.PlayerId).ToList();

            zones = new string[Extraction.Zones.Count];
            for (int i = 0; i < zones.Length; i++)
            {
                RaidZone z = Extraction.Zones[i];
                string state;
                if (mineRaid != null && mineRaid.Zone == z) state = Loc.Get("attritionRaidYours", "[ffd060]your party[-]");
                else if (Extraction.Raids.Any(r => r.Zone == z)) state = Loc.Get("attritionRaidTakenUi", "[ff8040]in use[-]");
                else
                {
                    double cd = Extraction.Cooldown(w, ids, z);
                    state = cd > 0
                        ? string.Format(Loc.Get("attritionRaidCoolUi", "[ff8040]back in {0} min[-]"), Mathf.CeilToInt((float)cd / 60f))
                        : Loc.Get("attritionRaidFreeUi", "[80ff80]free[-]");
                }
                string exf = z.Exfils.Count == 1 ? Loc.Get("attritionRaidOneExfil", "1 exfil") : string.Format(Loc.Get("attritionRaidExfils", "{0} exfils"), z.Exfils.Count);
                zones[i] = $"{z.Name}   {string.Format(Loc.Get("attritionRaidTier", "tier {0}"), z.Tier)}   {exf}   {state}";
            }

            var lines = new List<string>();
            if (mineRaid == null)
            {
                int n = Extraction.PartyOf(p).Count;
                lines.Add(n > 1
                    ? string.Format(Loc.Get("attritionRaidPartyOf", "Your party: {0} players. Pick a zone, then everyone presses Ready."), n)
                    : Loc.Get("attritionRaidSolo", "You're on your own. Pick a zone and you go in after the countdown."));
            }
            else
            {
                lines.Add(string.Format(Loc.Get("attritionRaidGoing", "Going to {0} {1}"), mineRaid.Zone.Name, mineRaid.Zone.Stars));
                foreach (Extraction.Member m in mineRaid.Members)
                    lines.Add("  " + m.Name + ": " + (m.Ready ? Loc.Get("attritionRaidIsReady", "[80ff80]ready[-]") : Loc.Get("attritionRaidNotReady", "[ff8040]not ready[-]")));
                switch (mineRaid.Ph)
                {
                    case Extraction.Phase.Gathering: lines.Add(Loc.Get("attritionRaidGathering", "Waiting for everyone to press Ready.")); break;
                    case Extraction.Phase.Countdown: lines.Add(string.Format(Loc.Get("attritionRaidCounting", "[ffd060]Dropping in {0}... stay in camp.[-]"), Mathf.Max(1, Mathf.CeilToInt(mineRaid.T)))); break;
                    case Extraction.Phase.Loading: lines.Add(Loc.Get("attritionRaidLoading", "[ffd060]Getting the zone ready...[-]")); break;
                    default: lines.Add(Loc.Get("attritionRaidUnderway", "Raid under way.")); break;
                }
            }
            status = string.Join("\n", lines);
            note = Extraction.Notes.TryGetValue(p.entityId, out var nt) && Time.time - nt.at < 15f ? nt.text : "";
        }
    }

    /// <summary>The board window (Config/XUi_InGame: attritionRaidBoard).</summary>
    public class XUiC_RaidBoard : XUiController
    {
        public const string Group = "attritionRaidBoard";
        public const int Rows = 8;
        private int sel = -1;

        public override void Init()
        {
            base.Init();
            for (int i = 0; i < Rows; i++)
            {
                int k = i;
                XUiController row = GetChildById("zone" + i);
                if (row != null) row.OnPress += (_s, _m) => { sel = k; RefreshBindingsSelfAndChildren(); };
            }
            Hook("btnPick", () => RaidBoardNet.Send(RaidBoardNet.Act.Pick, sel));
            Hook("btnReady", () => RaidBoardNet.Send(RaidBoardNet.Act.Ready, -1));
            Hook("btnCancel", () => RaidBoardNet.Send(RaidBoardNet.Act.Cancel, -1));
            Hook("btnClose", () => xui.playerUI.windowManager.Close(Group));
        }

        private void Hook(string id, Action act)
        {
            XUiController b = GetChildById(id);
            if (b != null) b.OnPress += (_s, _m) => act();
        }

        public override void OnOpen()
        {
            base.OnOpen();
            sel = -1;
            RaidBoardNet.Note = "";
            RaidBoardNet.Send(RaidBoardNet.Act.Look, -1);
            RefreshBindingsSelfAndChildren();
        }

        public override void OnClose()
        {
            base.OnClose();
            RaidBoardNet.Send(RaidBoardNet.Act.Close, -1);
        }

        public override void Update(float _dt)
        {
            base.Update(_dt);
            if (!RaidBoardNet.Dirty) return;
            RaidBoardNet.Dirty = false;
            if (sel < 0 && RaidBoardNet.Mine >= 0) sel = RaidBoardNet.Mine;
            RefreshBindingsSelfAndChildren();
        }

        public override bool GetBindingValueInternal(ref string _value, string _bindingName)
        {
            string[] z = RaidBoardNet.ZoneLines;
            if (_bindingName != null && _bindingName.Length >= 2 && _bindingName[0] == 'z' && char.IsDigit(_bindingName[1]))
            {
                int i = _bindingName[1] - '0';
                string what = _bindingName.Substring(2);
                if (what == "vis") { _value = (i < z.Length).ToString(); return true; }
                if (what == "") { _value = i < z.Length ? (i == sel ? "> " : "   ") + z[i] : ""; return true; }
            }
            switch (_bindingName)
            {
                case "status": _value = z.Length == 0 ? Loc.Get("attritionRaidNoZonesUi", "No zones yet. An admin adds them with atraid.") : RaidBoardNet.Status; return true;
                case "note": _value = RaidBoardNet.Note ?? ""; return true;
                case "more": _value = z.Length > Rows ? string.Format(Loc.Get("attritionRaidMore", "and {0} more (the board shows the first {1})"), z.Length - Rows, Rows) : ""; return true;
            }
            return base.GetBindingValueInternal(ref _value, _bindingName);
        }
    }

    /// <summary>Player to server: a press on the raid board.</summary>
    [Preserve]
    public class NetPackageAttritionRaidAction : NetPackage
    {
        private int entityId, act, zone;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToServer;

        public NetPackageAttritionRaidAction Setup(int id, int a, int z) { entityId = id; act = a; zone = z; return this; }

        public override void read(PooledBinaryReader br) { entityId = br.ReadInt32(); act = br.ReadInt32(); zone = br.ReadInt32(); }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            BinaryWriter w = bw;
            w.Write(entityId); w.Write(act); w.Write(zone);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world == null || !ValidEntityIdForSender(entityId) || !(_world.GetEntity(entityId) is EntityPlayer p)) return;
            if (act < 0 || act > (int)RaidBoardNet.Act.Close) return;
            RaidBoardNet.Handle(_world, p, (RaidBoardNet.Act)act, zone);
        }
    }

    /// <summary>Server to player: what their raid board shows.</summary>
    [Preserve]
    public class NetPackageAttritionRaidBoard : NetPackage
    {
        private string[] zones = new string[0];
        private string status = "", note = "";
        private int mine = -1;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionRaidBoard Setup(string[] z, string s, string n, int m) { zones = z.Length > 64 ? z.Take(64).ToArray() : z; status = s; note = n; mine = m; return this; }

        public override void read(PooledBinaryReader br)
        {
            int c = br.ReadInt32();
            zones = new string[Mathf.Clamp(c, 0, 64)];
            for (int i = 0; i < zones.Length; i++) zones[i] = br.ReadString();
            status = br.ReadString(); note = br.ReadString(); mine = br.ReadInt32();
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            BinaryWriter w = bw;
            w.Write(zones.Length);
            foreach (string z in zones) w.Write(z ?? "");
            w.Write(status ?? ""); w.Write(note ?? ""); w.Write(mine);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks) => RaidBoardNet.Show(zones, status, note, mine);
    }
}
