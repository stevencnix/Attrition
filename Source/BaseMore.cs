using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// The garage, the greenhouse and the watchtower (camp_upgrades.xml). Server.
    /// * Garage: vehicles parked at the base with nobody in them are mended a share of their health a minute, and from
    ///   level 2 their tanks are filled from gas cans in the storage crates in the garage's land claim.
    /// * Greenhouse: crops in its room grow faster (Patch_GreenhouseGrowth).
    /// * Watchtower: a boss or a crowd within its range of the base is called out to everyone, with which way; from
    ///   level 2 on a blood moon it says which way the horde comes from; at level 3 it spots roaming bosses further out.
    /// </summary>
    public static class BaseMore
    {
        public static HashSet<Vector3i> GreenhouseCells; // the greenhouse's room (server)
        private static float garageTick, watchTick;
        private static readonly Dictionary<string, float> called = new Dictionary<string, float>(); // what the watchtower last called out, when

        public static void Clear() { GreenhouseCells = null; garageTick = watchTick = 0f; called.Clear(); }

        public static void Tick(World w, float step)
        {
            garageTick += step;
            if (garageTick >= 15f) { Garage(w, garageTick); garageTick = 0f; }
            watchTick += step;
            if (watchTick >= 10f) { watchTick = 0f; Watch(w); }
        }

        // ------------------------------------------------------------ garage

        private static void Garage(World w, float secs)
        {
            int l = CampBase.Working(CampBase.Garage);
            if (l <= 0) return;
            float mend = CampBase.Value(CampBase.Garage, l) * secs / 60f;
            float cans = CampBase.Value(CampBase.Garage, l, true) * secs / 60f;
            foreach (Entity e in w.Entities.list.ToList())
            {
                if (!(e is EntityVehicle ev) || ev.IsDead() || ev.HasDriver || !CampBase.AtHome(ev.position)) continue;
                Vehicle v = ev.GetVehicle();
                if (v == null) continue;
                bool changed = false;
                if (mend > 0f && v.GetRepairAmountNeeded() > 0)
                {
                    v.RepairParts(0, mend);
                    changed = true;
                }
                if (cans > 0f && v.GetFuelItem() == "ammoGasCan" && v.GetMaxFuelLevel() > 0f && v.GetFuelPercent() < 1f)
                {
                    int want = Mathf.Min(Mathf.CeilToInt(cans), Mathf.CeilToInt((v.GetMaxFuelLevel() - v.GetFuelLevel()) * 25f));
                    int got = want > 0 ? CraftFromStorage.TakeFrom(Crates(w, ev.position), ItemClass.GetItem("ammoGasCan"), want, null) : 0;
                    if (got > 0) { v.AddFuel(got / 25f); changed = true; }
                }
                if (changed) try { ev.SendSyncData(4); } catch (Exception x) { Log.Warning("[Attrition] Garage: " + x.Message); }
            }
        }

        /// <summary>The unlocked player-placed storage crates in the land claim around pos.</summary>
        private static List<TEFeatureStorage> Crates(World w, Vector3 pos)
        {
            var list = new List<TEFeatureStorage>();
            Vector3i? claim = Plumbing.ClaimAt(new Vector3i(pos));
            if (claim == null) return list;
            Vector3i c = claim.Value;
            int half = GameStats.GetInt(EnumGameStats.LandClaimSize) / 2;
            InUse.Look();
            var seen = new HashSet<long>();
            for (int x = c.x - half; x <= c.x + half + 15; x += 16)
                for (int z = c.z - half; z <= c.z + half + 15; z += 16)
                {
                    if (!(w.GetChunkFromWorldPos(Mathf.Min(x, c.x + half), 0, Mathf.Min(z, c.z + half)) is Chunk chunk) || !seen.Add(chunk.Key)) continue;
                    foreach (TileEntity te in chunk.tileEntities.list)
                    {
                        if (!(te is TileEntityComposite tec) || !tec.PlayerPlaced || InUse.ByAnyone(tec)) continue;
                        TEFeatureStorage st = tec.GetFeature<TEFeatureStorage>();
                        if (st?.itemGrid == null || (st.lockFeature != null && st.lockFeature.IsLocked())) continue;
                        Vector3i p = te.ToWorldPos();
                        if (Mathf.Abs(p.x - c.x) <= half && Mathf.Abs(p.z - c.z) <= half) list.Add(st);
                    }
                }
            return list;
        }

        // ------------------------------------------------------------ greenhouse

        public static float GrowSpeed(Vector3i crop)
        {
            HashSet<Vector3i> cells = GreenhouseCells;
            if (cells == null || !cells.Contains(crop)) return 1f;
            int l = CampBase.Working(CampBase.Greenhouse);
            return l <= 0 ? 1f : Mathf.Max(1f, CampBase.Value(CampBase.Greenhouse, l));
        }

        // ------------------------------------------------------------ watchtower

        private static void Watch(World w)
        {
            int l = CampBase.Working(CampBase.Watchtower);
            if (l <= 0 || !CampWorkshop.Placed.TryGetValue(CampBase.Watchtower, out var pl)) return;
            List<EntityPlayer> online = w.GetPlayers().Where(p => p != null && p.Spawned).ToList();
            if (online.Count == 0) return;
            Vector3 at = pl.at.ToVector3();
            float range = CampBase.Value(CampBase.Watchtower, l);
            bool moon = w.aiDirector?.BloodMoonComponent != null && w.aiDirector.BloodMoonComponent.BloodMoonActive;

            // a boss or a crowd within range
            Vector3 crowdSum = Vector3.zero;
            int crowd = 0;
            float nearest = float.MaxValue;
            foreach (Entity e in w.Entities.list)
            {
                if (!(e is EntityEnemy z) || z.IsDead() || z.IsSleeping) continue;
                Vector3 d = z.position - at;
                float flat = new Vector2(d.x, d.z).magnitude;
                if (Bosses.KindOf(z, out BossKind kind))
                {
                    bool roams = Bosses.All.Any(r => r.Roams && r.Kind == kind && (r.Pos - z.position).sqrMagnitude < 2500f);
                    if (flat <= range || (l >= 3 && roams && flat <= range * 2f))
                        Call(online, "boss" + kind, 300f, string.Format(Loc.Get("attritionWatchBoss", "Watchtower: {0}, {1:0} m {2} of the base."), Bosses.Name(kind), flat, RaidBoardView.Way(d)));
                    continue;
                }
                if (flat > range) continue;
                crowd++;
                crowdSum += d;
                nearest = Mathf.Min(nearest, flat);
            }
            if (crowd == 0) return;
            Vector3 way = crowdSum / crowd;
            if (moon && l >= 2)
                Call(online, "moon", 90f, string.Format(Loc.Get("attritionWatchMoon", "Watchtower: the horde is coming from the {0}, {1} of them within {2:0} m."), RaidBoardView.Way(way), crowd, range));
            else if (!moon && crowd >= Settings.AlarmHorde)
                Call(online, "crowd", 300f, string.Format(Loc.Get("attritionWatchCrowd", "Watchtower: a crowd of {0} zombies {2} of the base, the nearest {1:0} m out."), crowd, nearest, RaidBoardView.Way(way)));
        }

        private static void Call(List<EntityPlayer> to, string what, float cooldown, string text)
        {
            if (called.TryGetValue(what, out float last) && Time.time - last < cooldown) return;
            called[what] = Time.time;
            foreach (EntityPlayer p in to) Team.Chat(p, "[ffd060]" + text + "[-]");
            Log.Out("[Attrition] " + text);
        }
    }

    /// <summary>Crops in the greenhouse's room are scheduled sooner.</summary>
    [HarmonyPatch(typeof(BlockPlantGrowing), nameof(BlockPlantGrowing.addScheduledTick))]
    public static class Patch_GreenhouseGrowth
    {
        public static bool Prefix(BlockPlantGrowing __instance, WorldBase _world, Vector3i _blockPos)
        {
            if (_world == null || _world.IsRemote()) return true;
            float speed = BaseMore.GrowSpeed(_blockPos);
            if (speed <= 1f) return true;
            ulong ticks = (ulong)Mathf.Max(20f, __instance.GetTickRate() / speed);
            _world.GetWBT().AddScheduledBlockUpdate(_blockPos, __instance.blockID, ticks);
            return false;
        }
    }
}
