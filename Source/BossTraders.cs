using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// No hiding from a boss at a trader's. With one within 60 m of the compound, or within 120 m and after
    /// somebody, the trader shuts: you're told, and a few seconds later the doors lock, the trade window closes
    /// and whoever is inside the walls is put out, on the side away from the boss. It opens again half a minute
    /// after the boss is dead or gone. Server side.
    /// </summary>
    public static class BossTraders
    {
        private const float Near = 60f, Hunting = 120f, Grace = 6f, Linger = 30f;
        private class Shut { public float Since, Until; public string Who; public Vector3 Boss; public bool Said; }
        private static readonly Dictionary<TraderArea, Shut> shut = new Dictionary<TraderArea, Shut>();
        private static readonly List<TraderArea> over = new List<TraderArea>();

        /// <summary>The compound that is being updated, so its opening hours can be answered for it alone.</summary>
        public static bool Asking;

        public static bool Closed(TraderArea area) => area != null && shut.TryGetValue(area, out Shut s) && Time.time > s.Since + Grace && Time.time < s.Until;

        /// <summary>Each second.</summary>
        public static void Tick(World w, List<Bosses.Record> all)
        {
            List<TraderArea> areas = Settings.BossesTraders ? w.TraderAreas : null;
            if (areas == null) { shut.Clear(); return; }
            float now = Time.time;
            foreach (Bosses.Record r in all)
            {
                if (r.EntityId == -1 || r.Dead || !(w.GetEntity(r.EntityId) is EntityAlive e) || e.IsDead()) continue;
                bool hunts = e.GetAttackTarget() is EntityPlayer || r.Rage > 0 && now - r.Fought < 60f;
                foreach (TraderArea a in areas)
                {
                    if (Off(a, e.position) > (hunts ? Hunting : Near)) continue;
                    if (!shut.TryGetValue(a, out Shut s)) shut[a] = s = new Shut { Since = now };
                    s.Until = now + Linger;
                    s.Who = Bosses.Name(r);
                    s.Boss = e.position;
                }
            }
            if (shut.Count == 0) return;
            over.Clear();
            foreach (var pair in shut)
            {
                TraderArea a = pair.Key;
                Shut s = pair.Value;
                if (now >= s.Until)
                {
                    over.Add(a);
                    Say(w, a, Loc.Get("attritionTraderOpen", "The boss is gone. The trader is opening up again."));
                    continue;
                }
                if (!s.Said)
                {
                    s.Said = true;
                    Say(w, a, Loc.Format("attritionTraderShut", "{0} is close. The trader is shutting the gates: get out, you can't stay here.", s.Who));
                    Log.Out($"[Attrition] Trader at {a.Position.x},{a.Position.z} shuts: {s.Who} is close");
                }
                if (!Closed(a)) continue;
                foreach (EntityPlayer p in w.GetPlayers())
                    if (p != null && p.Spawned && !p.IsDead() && !p.IsGodMode.Value && a.IsWithinProtectArea(p.position + Vector3.up * 0.5f)) PutOut(w, a, s, p);
            }
            foreach (TraderArea a in over) shut.Remove(a);
        }

        /// <summary>How far outside the walls, level with the ground.</summary>
        private static float Off(TraderArea a, Vector3 at)
        {
            float x = Mathf.Max(a.ProtectPosition.x - at.x, 0f, at.x - a.ProtectPosition.x - a.ProtectSize.x);
            float z = Mathf.Max(a.ProtectPosition.z - at.z, 0f, at.z - a.ProtectPosition.z - a.ProtectSize.z);
            return Mathf.Sqrt(x * x + z * z);
        }

        private static void Say(World w, TraderArea a, string text)
        {
            foreach (EntityPlayer p in w.GetPlayers())
                if (p != null && p.Spawned && Off(a, p.position) < 80f) GameManager.ShowTooltipMP(p, text);
        }

        private static void PutOut(World w, TraderArea a, Shut s, EntityPlayer p)
        {
            Vector3 middle = a.ProtectPosition + a.ProtectSize.ToVector3() * 0.5f;
            int half = Mathf.Max(a.ProtectSize.x, a.ProtectSize.z) / 2 + 2;
            Vector3 best = Vector3.zero;
            float far = -1f;
            for (int i = 0; i < 8; i++)
            {
                if (!w.GetRandomSpawnPositionMinMaxToPosition(middle, half, half + 3, 1, false, out Vector3 at, p.entityId, true, 20, true, EnumLandClaimOwner.Ally, true) || a.IsWithinProtectArea(at)) continue;
                float d = (at - s.Boss).sqrMagnitude;
                if (d > far) { far = d; best = at; }
            }
            if (far < 0f) return; // no room just now: again in a second
            if (p.isEntityRemote) SingletonMonoBehaviour<ConnectionManager>.Instance.Clients.ForEntityId(p.entityId)?.SendPackage(NetPackageManager.GetPackage<NetPackageTeleportPlayer>().Setup(best));
            else p.Teleport(best);
            GameManager.ShowTooltipMP(p, Loc.Format("attritionTraderOut", "The trader has thrown you out. {0} is still out here.", s.Who));
        }

        public static void Clear() { shut.Clear(); Asking = false; }
    }

    /// <summary>The game locks up, closes the window and opens again by itself, by what the trader's hours say.</summary>
    [HarmonyPatch(typeof(EntityTrader), nameof(EntityTrader.OnUpdateLive))]
    public static class Patch_TraderShut
    {
        public static void Prefix(EntityTrader __instance) => BossTraders.Asking = BossTraders.Closed(__instance.traderArea);
        public static void Finalizer() => BossTraders.Asking = false;
    }

    [HarmonyPatch(typeof(TraderInfo), nameof(TraderInfo.IsOpen), MethodType.Getter)]
    public static class Patch_TraderHours
    {
        public static void Postfix(ref bool __result) { if (BossTraders.Asking) __result = false; }
    }
}
