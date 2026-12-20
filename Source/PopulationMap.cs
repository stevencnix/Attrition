using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// The population map and entry hints for the local player, from AreaCache (works for hosts and
    /// multiplayer clients alike). Markers appear as you or anyone on the server scouts (SharedMap) and update as districts thin out:
    /// red skull = dense, orange skull = moderate, green house = reclaimed.
    /// </summary>
    public static class PopulationMap
    {
        private class Mark { public string Cls; public NavObject Nav; }

        private static readonly Dictionary<long, Mark> marks = new Dictionary<long, Mark>();
        private static readonly Dictionary<long, float> hinted = new Dictionary<long, float>();
        private static float timer, lastCache = -2f;
        private static long lastArea = long.MinValue;
        private static World lastWorld;

        public static void OnUpdate(ref ModEvents.SGameUpdateData _data)
        {
            World w = GameManager.Instance?.World;
            EntityPlayerLocal p = w?.GetPrimaryPlayer();
            if (p == null || !p.Spawned || !Settings.Census) return;
            if (w != lastWorld) { marks.Clear(); hinted.Clear(); AreaCache.Clear(); Scouting.Clear(); lastWorld = w; lastArea = long.MinValue; SharedMap.Ask(p); }
            if (!Settings.PopulationMap) return;

            EntryHint(p);
            int glassed = Scouting.Glassed.Count;
            Scouting.Tick(p);

            timer += Time.deltaTime;
            if (glassed == Scouting.Glassed.Count && (timer < 2f || AreaCache.Updated == lastCache)) return;
            timer = 0f;
            lastCache = AreaCache.Updated;

            foreach (AreaInfo a in AreaCache.Areas.Values)
            {
                if (new Vector2(a.X - p.position.x, a.Z - p.position.z).magnitude > Settings.ScoutRadius && !AreaCache.Shared.Contains(a.Key) && !Scouting.Glassed.Contains(a.Key)) continue;
                string cls = a.Reclaimed ? "attrition_reclaimed"
                    : a.Remaining >= Settings.DenseThreshold ? "attrition_dense"
                    : a.Remaining >= Settings.ModerateThreshold ? "attrition_moderate" : null;
                marks.TryGetValue(a.Key, out Mark m);
                if (m != null && m.Cls == cls) continue;
                if (m?.Nav != null) NavObjectManager.Instance.UnRegisterNavObject(m.Nav);
                if (cls == null) { marks.Remove(a.Key); continue; }
                NavObject nav = NavObjectManager.Instance.RegisterNavObject(cls, new Vector3(a.X, p.position.y, a.Z), "", hiddenOnCompass: true);
                if (nav != null) nav.name = Loc.ZoneName(a.Zone);
                marks[a.Key] = new Mark { Cls = cls, Nav = nav };
            }
        }

        /// <summary>A toolbelt hint when you walk into a reclaimed or heavily populated district (once per 10 minutes each).</summary>
        private static void EntryHint(EntityPlayerLocal p)
        {
            long key = Population.KeyAt(p.position);
            if (key == lastArea) return;
            if (!AreaCache.Areas.TryGetValue(key, out AreaInfo a)) return; // not synced yet: try again next frame
            lastArea = key;
            if (hinted.TryGetValue(key, out float t) && Time.time - t < 600f) return;

            string text = null;
            if (a.Reclaimed)
                text = Loc.Format("attritionEnterReclaimed", "Reclaimed district: {0}. It's quiet here.", Loc.ZoneName(a.Zone));
            else if (a.Remaining >= Settings.DenseThreshold)
                text = Loc.Format("attritionEnterDense", "{0}: heavy presence. About {1} of them in these streets.", Loc.ZoneName(a.Zone), a.Remaining);
            if (text == null) return;
            hinted[key] = Time.time;
            GameManager.ShowTooltip(p, text);
        }
    }

    /// <summary>
    /// Trader goodwill: every reclaimed district near you (you're standing at the trader) makes them
    /// a little more generous. Buy prices go down and sell prices go up, by goodwillPerDistrict each,
    /// up to goodwillMax.
    /// </summary>
    public static class Goodwill
    {
        public static float Factor(EntityPlayer p)
        {
            if (p == null || Settings.GoodwillPerDistrict <= 0f) return 0f;
            int n = AreaCache.ReclaimedNear(p.position, Settings.GoodwillRadius);
            return Mathf.Min(Settings.GoodwillMax, n * Settings.GoodwillPerDistrict);
        }
    }

    [HarmonyPatch(typeof(XUiM_Trader), nameof(XUiM_Trader.GetBuyPrice))]
    public static class Patch_GoodwillBuy
    {
        public static void Postfix(XUi _xui, ref int __result)
        {
            float f = Goodwill.Factor(_xui?.playerUI?.entityPlayer);
            if (f > 0f && __result > 1) __result = Mathf.Max(1, Mathf.RoundToInt(__result * (1f - f)));
        }
    }

    [HarmonyPatch(typeof(XUiM_Trader), nameof(XUiM_Trader.GetSellPrice))]
    public static class Patch_GoodwillSell
    {
        public static void Postfix(XUi _xui, ref int __result)
        {
            float f = Goodwill.Factor(_xui?.playerUI?.entityPlayer);
            if (f > 0f && __result > 0) __result = Mathf.RoundToInt(__result * (1f + f));
        }
    }
}

namespace Attrition
{
    /// <summary>
    /// The map labels every marker that has a name, so a scouted town's skulls and houses and one
    /// "Cleared: ..." marker per building buried the map's own names under text. Those markers now show
    /// only their icon; the name appears while the cursor is on one (the map already enlarges that icon).
    /// Facility markers and your own waypoints keep their labels.
    /// </summary>
    [HarmonyPatch(typeof(XUiC_MapArea), nameof(XUiC_MapArea.UpdateWaypointSelection))]
    public static class Patch_QuietMapLabels
    {
        private static string clearedPrefix, reclaimed;

        public static bool Quiet(NavObject nav)
        {
            string cls = nav?.NavObjectClass?.NavObjectClassName;
            if (cls == null) return false;
            if (cls == "attrition_dense" || cls == "attrition_moderate" || cls == "attrition_reclaimed") return true;
            if (cls != "waypoint" || string.IsNullOrEmpty(nav.name)) return false;
            if (clearedPrefix == null)
            {
                string f = Loc.Get("attritionMarkerCleared", "Cleared: {0}");
                int i = f.IndexOf("{0}", System.StringComparison.Ordinal);
                clearedPrefix = i > 0 ? f.Substring(0, i) : f;
                reclaimed = Loc.Get("attritionMarkerReclaimed", "Reclaimed");
            }
            return nav.name.StartsWith(clearedPrefix, System.StringComparison.Ordinal) || nav.name == reclaimed;
        }

        public static void Postfix(XUiC_MapArea __instance)
        {
            if (!Settings.QuietMapLabels) return;
            foreach (KeyValuePair<int, NavObject> kv in __instance.keyToNavObject.Dict)
            {
                if (kv.Value == __instance.closestMouseOverNavObject || !Quiet(kv.Value)) continue;
                if (!__instance.keyToNavSprite.Dict.TryGetValue(kv.Key, out GameObject go) || go == null) continue;
                UILabel label = go.transform.Find("Name")?.GetComponent<UILabel>();
                if (label != null && label.text.Length > 0) label.text = "";
            }
        }
    }
}
