using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// Extraction mode: the raid clock at the top of the screen. The server sets it when you drop in, keeps it in step
    /// every half minute, and takes it away when you get out, die, or go missing in action.
    /// </summary>
    public static class RaidClock
    {
        public static float Ends = -1f; // Time.time when the raid ends, on this player's game
        public static string Zone = "";
        public static bool InRaid;       // in a zone on a raid (the exfils' rules below are this raid's)
        public static readonly List<ExfilRule> Rules = new List<ExfilRule>();
        public static readonly List<bool> Open = new List<bool>();
        public static Vector3i? Switch;  // the power switch, while it's still off
        public static int Version;       // goes up with every change (the compass redraws)

        /// <summary>Server: set one player's clock and exfils. rules null: not on a raid any more.</summary>
        public static void Send(EntityPlayer p, float seconds, string zone, List<ExfilRule> rules, List<bool> open, Vector3i? sw)
        {
            if (p == null) return;
            if (p is EntityPlayerLocal) { Set(seconds, zone, rules, open, sw); return; }
            SingletonMonoBehaviour<ConnectionManager>.Instance.Clients.ForEntityId(p.entityId)?.SendPackage(NetPackageManager.GetPackage<NetPackageAttritionRaidClock>().Setup(seconds, zone, rules, open, sw));
        }

        public static void Set(float seconds, string zone, List<ExfilRule> rules, List<bool> open, Vector3i? sw)
        {
            Ends = rules != null && seconds > 0f ? Time.time + seconds : -1f;
            Zone = zone ?? "";
            InRaid = rules != null;
            Rules.Clear(); Open.Clear();
            if (rules != null) Rules.AddRange(rules);
            if (open != null) Open.AddRange(open);
            Switch = rules != null ? sw : null;
            Version++;
        }

        public static float Left => Ends < 0f ? -1f : Mathf.Max(0f, Ends - Time.time);
    }

    [Preserve]
    public class NetPackageAttritionRaidClock : NetPackage
    {
        private float seconds;
        private string zone = "";
        private List<ExfilRule> rules;
        private List<bool> open;
        private Vector3i? sw;
        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;
        public NetPackageAttritionRaidClock Setup(float s, string z, List<ExfilRule> r, List<bool> o, Vector3i? w)
        { seconds = s; zone = z ?? ""; rules = r == null ? null : new List<ExfilRule>(r); open = o == null ? null : new List<bool>(o); sw = w; return this; }
        public override void read(PooledBinaryReader br)
        {
            seconds = br.ReadSingle(); zone = br.ReadString();
            rules = null; open = null; sw = null;
            if (br.ReadBoolean())
            {
                rules = new List<ExfilRule>(); open = new List<bool>();
                int n = Mathf.Clamp(br.ReadInt32(), 0, 16);
                for (int i = 0; i < n; i++) { rules.Add((ExfilRule)br.ReadInt32()); open.Add(br.ReadBoolean()); }
            }
            if (br.ReadBoolean()) sw = new Vector3i(br.ReadInt32(), br.ReadInt32(), br.ReadInt32());
        }
        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw); BinaryWriter w = bw;
            w.Write(seconds); w.Write(zone ?? "");
            w.Write(rules != null);
            if (rules != null)
            {
                w.Write(rules.Count);
                for (int i = 0; i < rules.Count; i++) { w.Write((int)rules[i]); w.Write(open != null && i < open.Count && open[i]); }
            }
            w.Write(sw.HasValue);
            if (sw.HasValue) { w.Write(sw.Value.x); w.Write(sw.Value.y); w.Write(sw.Value.z); }
        }
        public override void ProcessPackage(World _world, GameManager _callbacks) => RaidClock.Set(seconds, zone, rules, open, sw);
    }

    /// <summary>The clock on the HUD (Config/XUi_InGame windows.xml: windowAttritionRaidClock).</summary>
    public class XUiC_RaidClock : XUiController
    {
        private int shown = -2;

        public override void Update(float _dt)
        {
            base.Update(_dt);
            float left = RaidClock.Left;
            int s = left < 0f ? -1 : Mathf.CeilToInt(left);
            if (s == shown) return;
            shown = s;
            RefreshBindings();
        }

        public override bool GetBindingValueInternal(ref string _value, string _bindingName)
        {
            float left = RaidClock.Left;
            switch (_bindingName)
            {
                case "clockvis": _value = (left >= 0f).ToString(); return true;
                case "clocktext":
                    if (left < 0f) { _value = ""; return true; }
                    int s = Mathf.CeilToInt(left);
                    _value = string.Format(Loc.Get("attritionRaidClockHud", "{0}   {1}:{2:00} left"), RaidClock.Zone, s / 60, s % 60);
                    return true;
                case "clockcolor": _value = left < 0f ? "255,255,255,255" : left <= 60f ? "255,80,70,255" : left <= 300f ? "255,170,60,255" : "235,235,225,255"; return true;
            }
            return base.GetBindingValueInternal(ref _value, _bindingName);
        }
    }
}
