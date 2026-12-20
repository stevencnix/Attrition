using System.Collections.Generic;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Count a town before you walk in. Aim down the sights at a district and the hint bar tells you
    /// roughly how many zombies are in its streets, from the census (AreaCache, so it works for
    /// multiplayer clients too). A scope reads out to syncRadius (300 m) and gives a number; iron sights
    /// read out to IronRange and give only a rough size. A district you've glassed gets its marker on the
    /// population map like one you walked through. Client side.
    /// </summary>
    public static class Scouting
    {
        public const float IronRange = 150f;
        private static readonly FastTags<TagGroup.Global> scopeTag = FastTags<TagGroup.Global>.Parse("scope");
        public static readonly HashSet<long> Glassed = new HashSet<long>();
        private static long lastKey = long.MinValue;
        private static float nextLook, lastShown;

        public static void Tick(EntityPlayerLocal p)
        {
            if (!Settings.Scouting || !p.AimingGun || Time.time < nextLook) { if (!p.AimingGun) lastKey = long.MinValue; return; }
            nextLook = Time.time + 0.4f;
            bool scope = HasScope(p.inventory.holdingItemItemValue);
            float range = scope ? Settings.SyncRadius : IronRange;
            Ray ray = p.GetLookRay();
            if (!Voxel.Raycast(p.world, ray, range, false, false)) return; // sky, or too far
            Vector3 at = Voxel.voxelRayHitInfo.hit.pos;
            if ((at - p.position).sqrMagnitude < 30f * 30f) return; // you're looking at what's next to you
            long key = Population.KeyAt(at);
            if (!AreaCache.Areas.TryGetValue(key, out AreaInfo a)) return;
            if (key == lastKey && Time.time - lastShown < 8f) return;
            lastKey = key;
            lastShown = Time.time;
            if (Glassed.Add(key)) SharedMap.Ask(p, key);

            int dist = Mathf.RoundToInt(new Vector2(a.X - p.position.x, a.Z - p.position.z).magnitude / 10f) * 10;
            string where = Loc.ZoneName(a.Zone);
            string text;
            if (a.Reclaimed) text = Loc.Format("attritionScoutReclaimed", "{0}, {1} m: reclaimed, quiet.", where, dist);
            else if (a.Remaining <= 0) text = Loc.Format("attritionScoutEmpty", "{0}, {1} m: the streets look empty.", where, dist);
            else if (scope) text = Loc.Format("attritionScoutCount", "{0}, {1} m: {2}, about {3} in the streets.", where, dist, Size(a.Remaining), Round(a.Remaining));
            else text = Loc.Format("attritionScoutRough", "{0}, {1} m: {2} in the streets.", where, dist, Size(a.Remaining));
            GameManager.ShowTooltip(p, text);
        }

        private static string Size(int n) =>
            n < 5 ? Loc.Get("attritionScoutFew", "a few") :
            n < 15 ? Loc.Get("attritionScoutDozen", "a dozen or so") :
            n < 40 ? Loc.Get("attritionScoutCrowd", "a crowd") :
            Loc.Get("attritionScoutHorde", "a horde");

        private static int Round(int n) => n < 10 ? n : Mathf.RoundToInt(n / 5f) * 5;

        private static bool HasScope(ItemValue iv)
        {
            if (iv?.modifications == null) return false;
            foreach (ItemValue m in iv.modifications)
                if (m != null && !m.IsEmpty() && m.ItemClass is ItemClassModifier mod && mod.ModifierTags.Test_AnySet(scopeTag)) return true;
            return false;
        }

        public static void Clear() { Glassed.Clear(); lastKey = long.MinValue; nextLook = lastShown = 0f; }
    }
}
