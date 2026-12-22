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

        /// <summary>Server: set one player's clock (0 seconds: none).</summary>
        public static void Send(EntityPlayer p, float seconds, string zone)
        {
            if (p == null) return;
            if (p is EntityPlayerLocal) { Set(seconds, zone); return; }
            SingletonMonoBehaviour<ConnectionManager>.Instance.Clients.ForEntityId(p.entityId)?.SendPackage(NetPackageManager.GetPackage<NetPackageAttritionRaidClock>().Setup(seconds, zone));
        }

        public static void Set(float seconds, string zone) { Ends = seconds > 0f ? Time.time + seconds : -1f; Zone = zone ?? ""; }

        public static float Left => Ends < 0f ? -1f : Mathf.Max(0f, Ends - Time.time);
    }

    [Preserve]
    public class NetPackageAttritionRaidClock : NetPackage
    {
        private float seconds;
        private string zone = "";
        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;
        public NetPackageAttritionRaidClock Setup(float s, string z) { seconds = s; zone = z ?? ""; return this; }
        public override void read(PooledBinaryReader br) { seconds = br.ReadSingle(); zone = br.ReadString(); }
        public override void write(PooledBinaryWriter bw) { base.write(bw); BinaryWriter w = bw; w.Write(seconds); w.Write(zone ?? ""); }
        public override void ProcessPackage(World _world, GameManager _callbacks) => RaidClock.Set(seconds, zone);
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
