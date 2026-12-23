using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// The district board (extraction mode): a notice board players craft and put up in their base. Use it (E) to open a
    /// window with the towns worth raiding, their tier, how far and which way from the board, and what the base's intel
    /// desk knows of their bosses. Mark one and it's on your compass. All on the player's own game, from the districts
    /// the server sent.
    /// </summary>
    public class BlockAttritionRaidBoard : Block
    {
        public const string Name = "attritionRaidBoard";

        public override string GetActivationText(WorldBase _world, BlockValue _blockValue, Vector3i _blockPos, EntityAlive _entityFocusing) =>
            Loc.Get("attritionRaidBoardUse", "[E] District board");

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
            RaidBoardView.From = _blockPos.ToVector3();
            _player.PlayerUI.windowManager.Open(XUiC_RaidBoard.Group, true);
            return true;
        }
    }

    /// <summary>What the board shows, worked out on this player's game.</summary>
    public static class RaidBoardView
    {
        public static string Marked = ""; // the district on your compass (this game only)
        public static bool Dirty = true;

        public static string BossText(string boss, string lead)
        {
            if (string.IsNullOrEmpty(boss)) return "";
            return lead + (boss == "?" ? Loc.Get("attritionDistrictBossSome", "a boss holds it") : string.Format(Loc.Get("attritionDistrictBossNamed", "held by {0}"), boss));
        }

        private static string Way(Vector3 d)
        {
            string[] names = { "attritionDirN", "attritionDirNE", "attritionDirE", "attritionDirSE", "attritionDirS", "attritionDirSW", "attritionDirW", "attritionDirNW" };
            string[] plain = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
            float deg = (Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg + 360f) % 360f; // 0 = north (+z), clockwise
            int i = Mathf.RoundToInt(deg / 45f) % 8;
            return Loc.Get(names[i], plain[i]);
        }

        /// <summary>Where the board that's open stands: distances and ways are from there.</summary>
        public static Vector3 From;

        public static string Line(RaidZone z)
        {
            Vector3 from = From;
            Vector3 d = z.Center - from; d.y = 0f;
            float km = d.magnitude / 1000f;
            string dist = km >= 1f ? km.ToString("0.0") + " km" : Mathf.RoundToInt(d.magnitude / 10f) * 10 + " m";
            string mark = z.Name == Marked ? "[ffd060]*[-] " : "";
            return $"{mark}{z.Name}   {string.Format(Loc.Get("attritionRaidTier", "tier {0}"), z.Tier)}   {dist} {Way(d)}{BossText(z.Boss, "   ")}";
        }
    }

    /// <summary>The board window (Config/XUi_InGame: attritionRaidBoard).</summary>
    public class XUiC_RaidBoard : XUiController
    {
        public const string Group = "attritionRaidBoard";
        public const int Rows = 8;
        private int sel = -1;
        private string note = "";

        public override void Init()
        {
            base.Init();
            for (int i = 0; i < Rows; i++)
            {
                int k = i;
                XUiController row = GetChildById("zone" + i);
                if (row != null) row.OnPress += (_s, _m) => { sel = k; note = ""; RefreshBindingsSelfAndChildren(); };
            }
            Hook("btnPick", Mark);
            Hook("btnCancel", () => { RaidBoardView.Marked = ""; note = Loc.Get("attritionDistrictCleared", "Mark cleared."); RefreshBindingsSelfAndChildren(); });
            Hook("btnClose", () => xui.playerUI.windowManager.Close(Group));
        }

        private void Mark()
        {
            if (sel < 0 || sel >= Extraction.Zones.Count) note = Loc.Get("attritionDistrictPickFirst", "Click a district first.");
            else
            {
                RaidBoardView.Marked = Extraction.Zones[sel].Name;
                note = string.Format(Loc.Get("attritionDistrictMarked", "{0} is on your compass and map."), Extraction.Zones[sel].Name);
            }
            RefreshBindingsSelfAndChildren();
        }

        private void Hook(string id, Action act)
        {
            XUiController b = GetChildById(id);
            if (b != null) b.OnPress += (_s, _m) => act();
        }

        public override void OnOpen()
        {
            base.OnOpen();
            sel = Extraction.Zones.FindIndex(z => z.Name == RaidBoardView.Marked);
            note = "";
            RefreshBindingsSelfAndChildren();
        }

        public override void Update(float _dt)
        {
            base.Update(_dt);
            if (!RaidBoardView.Dirty) return;
            RaidBoardView.Dirty = false;
            RefreshBindingsSelfAndChildren();
        }

        public override bool GetBindingValueInternal(ref string _value, string _bindingName)
        {
            List<RaidZone> z = Extraction.Zones;
            if (_bindingName != null && _bindingName.Length >= 2 && _bindingName[0] == 'z' && char.IsDigit(_bindingName[1]))
            {
                int i = _bindingName[1] - '0';
                string what = _bindingName.Substring(2);
                if (what == "vis") { _value = (i < z.Count).ToString(); return true; }
                if (what == "") { _value = i < z.Count ? (i == sel ? "> " : "   ") + RaidBoardView.Line(z[i]) : ""; return true; }
            }
            switch (_bindingName)
            {
                case "status":
                    _value = z.Count == 0 ? Loc.Get("attritionRaidNoZonesUi", "No districts yet. An admin lays them out with atraid auto.")
                        : Loc.Get("attritionDistrictHelp", "Towns worth raiding. The higher the tier, the better the loot and the worse the zombies. Nothing out there comes back: what you clear stays cleared. Go on foot or drive, and get home before dark. If you die, your bag stays where you fell.");
                    return true;
                case "note": _value = note ?? ""; return true;
                case "more": _value = z.Count > Rows ? string.Format(Loc.Get("attritionRaidMore", "and {0} more (the board shows the first {1})"), z.Count - Rows, Rows) : ""; return true;
            }
            return base.GetBindingValueInternal(ref _value, _bindingName);
        }
    }
}
