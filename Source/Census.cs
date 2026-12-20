using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Platform;
using UnityEngine;

namespace Attrition
{
    /// <summary>Localization with an English fallback (keys live in Config/Localization.csv).</summary>
    public static class Loc
    {
        public static string Get(string key, string fallback)
        {
            string s = Localization.Get(key);
            return string.IsNullOrEmpty(s) || s == key ? fallback : s;
        }

        public static string Format(string key, string fallback, params object[] args)
        {
            try { return string.Format(Get(key, fallback), args); }
            catch { return string.Format(fallback, args); }
        }

        public static string ZoneName(Zone z) => z switch
        {
            Zone.Military => Get("attritionZoneMilitary", "Military site"),
            Zone.Downtown => Get("attritionZoneDowntown", "Downtown"),
            Zone.Commercial => Get("attritionZoneCommercial", "Commercial / industrial"),
            Zone.Residential => Get("attritionZoneResidential", "Residential"),
            Zone.Rural => Get("attritionZoneRural", "Rural"),
            _ => Get("attritionZoneWilderness", "Wilderness"),
        };
    }

    /// <summary>
    /// Making attrition visible: area and building clear notices, map markers for cleared buildings,
    /// and reclaimed districts (an area with no zombies left outside or inside its buildings).
    /// Server side; players get toolbelt messages, and the markers reach everyone through SharedMap.
    /// </summary>
    public static class Census
    {
        public static bool Reclaimable(Zone z) => z != Zone.Wilderness && z != Zone.Default;

        /// <summary>Check an area after a death or a cleared building.</summary>
        public static void Check(World w, ChunkAreaBiomeSpawnData sd)
        {
            if (w == null || sd == null || !Settings.Census) return;
            Zone zone = Population.ZoneOf(w, sd);
            if (!Reclaimable(zone)) return;
            if (Population.Remaining(w, sd) + BloodMoonDraws.Outstanding(sd) > 0) return; // drawn zombies still out count as alive

            if (!Population.HasFlag(sd, Population.StreetsClearKey))
            {
                Population.SetFlag(sd, Population.StreetsClearKey);
                int inside = SleepersLeft(w, sd);
                Notify(w, sd, inside > 0
                    ? Loc.Format("attritionStreetsClear", "{0}: the streets are clear. The buildings are not.", Loc.ZoneName(zone))
                    : null);
            }
            if (Population.HasFlag(sd, Population.ReclaimedKey) || SleepersLeft(w, sd) > 0) return;

            if (Bosses.Holds(Population.KeyOf(sd)))
            {
                Notify(w, sd, Loc.Get("attritionBossHolds", "The streets and buildings are empty, but something still holds this district."));
                return;
            }
            Population.SetFlag(sd, Population.ReclaimedKey);
            Bodies.Remove(w, sd, 510); // reclaiming buries the dead
            Registry.OnReclaimed(w, Population.KeyOf(sd), zone);
            Notify(w, sd, Loc.Format("attritionReclaimed", "District reclaimed: {0}. Loot here is better for you now.", Loc.ZoneName(zone)), Settings.ReclaimXP);
            if (Settings.Debug) Log.Out($"[Attrition] Reclaimed {zone} area {sd.area.x},{sd.area.y}");
        }

        /// <summary>Sleeper volumes in the area's buildings that are not cleared yet (0 if it has none).</summary>
        public static int SleepersLeft(World w, ChunkAreaBiomeSpawnData sd)
        {
            int left = 0;
            var rect = sd.area;
            lock (w.sleeperVolumes)
            {
                foreach (SleeperVolume v in w.sleeperVolumes.Values)
                {
                    Vector3i c = v.BoxMin;
                    if (c.x < rect.xMin || c.x >= rect.xMax || c.z < rect.yMin || c.z >= rect.yMax) continue;
                    if (!v.wasCleared) left++;
                }
            }
            return left;
        }

        public static bool IsReclaimedAt(World w, Vector3 pos)
        {
            if (w == null) return false;
            ChunkAreaBiomeSpawnData sd = Population.AreaAt(w, pos);
            return sd != null && Population.HasFlag(sd, Population.ReclaimedKey);
        }

        private static void Notify(World w, ChunkAreaBiomeSpawnData sd, string text, int xp = 0)
        {
            Vector3 c = Population.Center(sd);
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (new Vector2(p.position.x - c.x, p.position.z - c.z).magnitude > 200f) continue;
                if (text != null) GameManager.ShowTooltipMP(p, text);
                if (xp > 0) GiveXP(p, xp);
                if (text != null && xp > 0 && p is EntityPlayerLocal lp)
                    AddMarker(lp, World.worldToBlockPos(c), "ui_game_symbol_map_house", Loc.Get("attritionMarkerReclaimed", "Reclaimed"));
            }
        }

        public static void GiveXP(EntityPlayer p, int xp)
        {
            if (p is EntityPlayerLocal)
            {
                p.Progression.AddLevelExp(xp, "_xpOther", Progression.XPTypes.Other);
            }
            else
            {
                var pkg = NetPackageManager.GetPackage<NetPackageEntityAddExpClient>().Setup(p.entityId, xp, Progression.XPTypes.Other, null);
                SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(pkg, _onlyClientsAttachedToAnEntity: false, p.entityId);
            }
        }

        /// <summary>Building fully cleared: a map marker for everyone (or, unshared, for the host if near).</summary>
        public static void BuildingCleared(World w, PrefabInstance pi)
        {
            if (w == null || pi == null || !Settings.Census) return;
            if (!IsCleared(pi)) return;
            Vector3i pos = MarkerAt(pi);
            SharedMap.Cleared(pos, pi.prefab.PrefabName);
            if (Settings.ShareMap) return;
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if ((p.position - pos.ToVector3()).magnitude > 150f) continue;
                if (p is EntityPlayerLocal lp && Settings.ClearedMarkers) AddClearedMarker(lp, pos, pi.prefab.PrefabName);
            }
        }

        public static bool IsCleared(PrefabInstance pi) => pi.sleeperVolumes.Count > 0 && pi.sleeperVolumes.All(v => v.wasCleared);

        public static Vector3i MarkerAt(PrefabInstance pi) => World.worldToBlockPos(pi.boundingBoxPosition + pi.boundingBoxSize / 2);

        public static void AddClearedMarker(EntityPlayerLocal p, Vector3i pos, string prefab) =>
            AddMarker(p, pos, "ui_game_symbol_check", Loc.Format("attritionMarkerCleared", "Cleared: {0}", Localization.Get(prefab)));

        public static void AddMarker(EntityPlayerLocal p, Vector3i pos, string icon, string name, Color? color = null)
        {
            var wp = new Waypoint
            {
                pos = pos,
                icon = icon,
                ownerId = null,
                lastKnownPositionEntityId = -1,
                bIsAutoWaypoint = true,
            };
            wp.name.Update(name, PlatformManager.MultiPlatform.User.PlatformUserId);
            if (p.Waypoints.ContainsWaypoint(wp)) return;
            NavObject nav = NavObjectManager.Instance.RegisterNavObject("waypoint", wp.pos, wp.icon, hiddenOnCompass: true);
            nav.UseOverrideColor = true;
            nav.OverrideColor = color ?? new Color(0.6f, 0.9f, 0.6f);
            nav.IsActive = false;
            nav.name = name;
            wp.navObject = nav;
            p.Waypoints.Collection.Add(wp);
        }

        /// <summary>Lines for the atcensus console command.</summary>
        public static IEnumerable<string> Report(World w, Vector3 pos, float radius)
        {
            var areas = Population.AreasNear(w, pos, radius);
            var byZone = new Dictionary<Zone, (int areas, int left, int reclaimed)>();
            var lines = new List<string>();
            foreach (var sd in areas)
            {
                Population.EnsureInit(w, sd);
                Zone z = Population.ZoneOf(w, sd);
                int left = Population.Remaining(w, sd);
                bool rec = Population.HasFlag(sd, Population.ReclaimedKey);
                byZone.TryGetValue(z, out var t);
                byZone[z] = (t.areas + 1, t.left + left, t.reclaimed + (rec ? 1 : 0));
                if (lines.Count < 12)
                {
                    Vector3 c = Population.Center(sd);
                    float d = new Vector2(c.x - pos.x, c.z - pos.z).magnitude;
                    lines.Add($"  {Loc.ZoneName(z),-24} {Dir(pos, c),-2} {d,4:0}m  {left,3} outside" +
                              (Reclaimable(z) ? $", {SleepersLeft(w, sd)} buildings uncleared" : "") +
                              (rec ? "  [reclaimed]" : ""));
                }
            }
            yield return $"Census within {radius:0} m ({areas.Count} areas loaded):";
            foreach (var kv in byZone.OrderBy(k => k.Key))
                yield return $"  {Loc.ZoneName(kv.Key),-24} {kv.Value.left,5} zombies in {kv.Value.areas} areas" +
                             (Reclaimable(kv.Key) ? $", {kv.Value.reclaimed} reclaimed" : "");
            yield return "Nearest areas:";
            foreach (string l in lines) yield return l;
        }

        private static string Dir(Vector3 from, Vector3 to)
        {
            Vector2 d = new Vector2(to.x - from.x, to.z - from.z);
            if (d.magnitude < 40f) return "--";
            float a = Mathf.Atan2(d.x, d.y) * Mathf.Rad2Deg;
            string[] n = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
            return n[(Mathf.RoundToInt(a / 45f) + 8) % 8];
        }
    }

    /// <summary>A biome zombie died: check its home area.</summary>
    [HarmonyPatch(typeof(SpawnManagerBiomes), nameof(SpawnManagerBiomes.OnEntityUnloaded))]
    public static class Hook_BiomeDeath
    {
        public static void Postfix(SpawnManagerBiomes __instance, Entity entity, EnumRemoveEntityReason _reason)
        {
            if (_reason != EnumRemoveEntityReason.Killed || entity.GetSpawnerSource() != EnumSpawnerSource.Biome) return;
            World w = __instance.world;
            Chunk chunk = w?.GetChunkSync(entity.GetSpawnerSourceChunkKey()) as Chunk;
            Census.Check(w, chunk?.GetChunkBiomeSpawnData());
        }
    }

    /// <summary>A sleeper volume was cleared: check its building and its area.</summary>
    [HarmonyPatch(typeof(SleeperVolume), nameof(SleeperVolume.ClearedUpdate))]
    public static class Hook_SleeperCleared
    {
        public static void Prefix(SleeperVolume __instance, out bool __state) => __state = __instance.wasCleared;

        public static void Postfix(SleeperVolume __instance, World _world, bool __state)
        {
            if (__state || !__instance.wasCleared) return; // only on the transition to cleared
            Census.BuildingCleared(_world, __instance.prefabInstance);
            Census.Check(_world, Population.AreaAt(_world, __instance.BoxMin.ToVector3()));
        }
    }

    /// <summary>Console: atcensus [radius]</summary>
    public class ConsoleCmdAtCensus : ConsoleCmdAbstract
    {
        public override string[] getCommands() => new[] { "atcensus" };
        public override string getDescription() => "Attrition: zombies left around you by district (atcensus [radius, default 400])";

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            World w = GameManager.Instance?.World;
            EntityPlayer p = _senderInfo.RemoteClientInfo != null
                ? w?.GetEntity(_senderInfo.RemoteClientInfo.entityId) as EntityPlayer
                : w?.GetPrimaryPlayer();
            var console = SingletonMonoBehaviour<SdtdConsole>.Instance;
            if (p == null) { console.Output("No player."); return; }
            float radius = 400f;
            if (_params.Count > 0) float.TryParse(_params[0], out radius);
            foreach (string line in Census.Report(w, p.position, Mathf.Clamp(radius, 80f, 2000f))) console.Output(line);
        }
    }
}
