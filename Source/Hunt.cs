using System.Collections.Generic;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Towns that have learned stealth (Hive) hunt for you. They never simply know where you are:
    ///   Bodies: a zombie that sees one you killed unseen in the last few minutes stops, and it and a few near
    ///     it search around the body, spread out.
    ///   Trail (skill 2 and up): one that is searching and crosses your recent path follows it, step by step.
    ///     Water breaks it, so does a vehicle, and it goes cold with time, so keep ahead. Perks that shorten
    ///     how long enemies search shorten that too.
    /// Runs inside Herds' pass over the awake zombies near players. Server side.
    /// </summary>
    public static class Hunt
    {
        private class Body { public Vector3 Pos; public float Time; public int Player; }
        private struct Crumb { public Vector3 Pos; public float Time; public bool Water; }
        private class Tracker { public int Player; public float CrumbTime, StepBy; public Vector3 Goal; }

        private const float BodyFor = 300f, NoticeWithin = 12f, TrailFor = 130f;
        private static readonly List<Body> bodies = new List<Body>();
        private static readonly Dictionary<int, List<Crumb>> trails = new Dictionary<int, List<Crumb>>();
        private static readonly Dictionary<int, Tracker> trackers = new Dictionary<int, Tracker>();
        private static readonly List<Entity> near = new List<Entity>();
        private static readonly List<EntityEnemy> searchers = new List<EntityEnemy>();
        private static readonly List<int> stale = new List<int>();
        private static float timer;

        private static bool On => Settings.Hunt && Settings.Hive;

        public static void OnKilled(ref ModEvents.SEntityKilledData data)
        {
            if (!On || !(data.KilledEntitiy is EntityEnemy z) || !Zones.IsZombie(z) || !(data.KillingEntity is EntityPlayer p)) return;
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            if (!Stealth.Hidden(p) || Hive.Skill(z.position, Lesson.Stealth) < 1) return;
            if (bodies.Count >= 40) bodies.RemoveAt(0);
            bodies.Add(new Body { Pos = z.position, Time = Time.time, Player = p.entityId });
        }

        /// <summary>Where each player has walked lately.</summary>
        public static void Tick(World w, float dt)
        {
            if (!On) return;
            timer += dt;
            if (timer < 2f) return;
            timer = 0f;
            float now = Time.time;
            bodies.RemoveAll(b => now - b.Time > BodyFor);
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (p == null || !p.Spawned || p.IsDead()) continue;
                if (!trails.TryGetValue(p.entityId, out List<Crumb> t)) trails[p.entityId] = t = new List<Crumb>();
                t.RemoveAll(c => now - c.Time > TrailFor);
                if (t.Count == 0 || (t[t.Count - 1].Pos - p.position).sqrMagnitude > 4f)
                    t.Add(new Crumb { Pos = p.position, Time = now, Water = p.inWaterPercent > 0.1f || p.AttachedToEntity != null });
            }
            stale.Clear();
            foreach (int id in trackers.Keys) if (!(w.GetEntity(id) is EntityAlive z) || z.IsDead()) stale.Add(id);
            foreach (int id in stale) trackers.Remove(id);
        }

        /// <summary>One awake zombie's turn. True while hunting drives it.</summary>
        public static bool Drives(World w, EntityEnemy z, float now)
        {
            if (!On) return false;
            if (z.GetAttackTarget() != null) { trackers.Remove(z.entityId); return false; }
            if (trackers.TryGetValue(z.entityId, out Tracker t)) return Follow(w, z, t, now);
            for (int i = 0; i < bodies.Count; i++)
            {
                Body b = bodies[i];
                if (now - b.Time < 3f || (b.Pos - z.position).sqrMagnitude > NoticeWithin * NoticeWithin) continue;
                if (!z.CanSee(b.Pos + Vector3.up * 0.5f)) continue;
                bodies.RemoveAt(i);
                Found(w, b);
                return trackers.ContainsKey(z.entityId);
            }
            return false;
        }

        private static void Found(World w, Body b)
        {
            int skill = Hive.Skill(b.Pos, Lesson.Stealth);
            near.Clear(); searchers.Clear();
            w.GetEntitiesInBounds(typeof(EntityEnemy), new Bounds(b.Pos, new Vector3(50f, 16f, 50f)), near);
            foreach (Entity e in near)
                if (e is EntityEnemy z && !z.isEntityRemote && !z.IsDead() && !z.IsSleeping && z.GetAttackTarget() == null && Zones.IsZombie(z)) searchers.Add(z);
            searchers.Sort((x, y) => (x.position - b.Pos).sqrMagnitude.CompareTo((y.position - b.Pos).sqrMagnitude));
            int n = Mathf.Min(searchers.Count, 2 + skill), tracking = 0;
            float turn = Random.Range(0f, 360f);
            for (int i = 0; i < n; i++)
            {
                EntityEnemy z = searchers[i];
                Stealth.GoAlone(z, 1200);
                if (i < skill - 1 && TryTrack(z, b.Player, b.Pos, 25f, skill)) { tracking++; continue; }
                Vector3 spot = b.Pos + Quaternion.Euler(0f, turn + 360f * i / n, 0f) * Vector3.forward * Random.Range(7f, 14f);
                Vector3 home = z.position;
                z.SetInvestigatePosition(spot, 500, true);
                Herds.Heard(z, spot, home);
            }
            if (Settings.Debug) Log.Out($"[Attrition] Hunt: a body was found at {b.Pos.ToCultureInvariantString()}; {n} search, {tracking} on the trail (stealth skill {skill})");
            near.Clear(); searchers.Clear();
        }

        /// <summary>A searching zombie (Herds) is about to look somewhere new: does it cross your path?</summary>
        public static bool Crosses(EntityEnemy z, Vector3 at)
        {
            if (!On) return false;
            int skill = Hive.Skill(z.position, Lesson.Stealth);
            if (skill < 2) return false;
            int on = 0;
            foreach (Tracker t in trackers.Values) if ((t.Goal - z.position).sqrMagnitude < 3600f) on++;
            if (on >= skill) return false;
            foreach (int player in trails.Keys) if (TryTrack(z, player, at, 8f, skill)) return true;
            return false;
        }

        private static bool TryTrack(EntityEnemy z, int player, Vector3 from, float within, int skill)
        {
            if (skill < 2 || !trails.TryGetValue(player, out List<Crumb> t)) return false;
            for (int i = t.Count - 1; i >= 0; i--) // the freshest step near here
            {
                if ((t[i].Pos - from).sqrMagnitude > within * within) continue;
                if (t[i].Water || Time.time - t[i].Time > ColdAfter(z, player, skill)) return false;
                trackers[z.entityId] = new Tracker { Player = player, CrumbTime = t[i].Time - 0.01f };
                return true;
            }
            return false;
        }

        /// <summary>Where this player was about ago seconds back, unless water or a ride has broken the trail since.</summary>
        public static bool Trail(EntityPlayer p, float ago, out Vector3 pos)
        {
            pos = Vector3.zero;
            if (p == null || !trails.TryGetValue(p.entityId, out List<Crumb> t)) return false;
            for (int i = t.Count - 1; i >= 0; i--)
            {
                if (t[i].Water) return false;
                pos = t[i].Pos;
                if (Time.time - t[i].Time >= ago) return true;
            }
            return t.Count > 0; // hasn't moved much: the oldest step we have
        }

        private static float ColdAfter(EntityAlive z, int player, int skill)
        {
            float s = Mathf.Min(TrailFor - 10f, 20f + 20f * skill);
            return z.world.GetEntity(player) is EntityPlayer p ? z.CalcInvestigateTicks((int)(s * 20f), p) / 20f : s;
        }

        private static bool Follow(World w, EntityEnemy z, Tracker t, float now)
        {
            if (t.StepBy > 0f && z.HasInvestigatePosition && now < t.StepBy && (t.Goal - z.position).sqrMagnitude > 6f) return true;
            int skill = Hive.Skill(z.position, Lesson.Stealth);
            if (trails.TryGetValue(t.Player, out List<Crumb> trail))
            {
                Vector3 last = t.StepBy > 0f ? t.Goal : z.position;
                foreach (Crumb c in trail)
                {
                    if (c.Time <= t.CrumbTime) continue;
                    if (c.Water || now - c.Time > ColdAfter(z, t.Player, skill)) break;
                    if (t.StepBy > 0f && (c.Pos - last).sqrMagnitude < 9f) { t.CrumbTime = c.Time; continue; } // a few steps at a time
                    t.CrumbTime = c.Time;
                    t.Goal = c.Pos + new Vector3(Random.Range(-1.5f, 1.5f), 0f, Random.Range(-1.5f, 1.5f));
                    t.StepBy = now + 12f;
                    z.SetInvestigatePosition(t.Goal, 300, skill >= 3);
                    Stealth.GoAlone(z, 300);
                    return true;
                }
            }
            // Cold, wet, or it has caught up with where you are: it looks around here, then goes home.
            trackers.Remove(z.entityId);
            Herds.Heard(z, z.position, z.position);
            return false;
        }

        public static void Clear() { bodies.Clear(); trails.Clear(); trackers.Clear(); timer = 0f; }
    }
}
