using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// How a town that has learned (Hive) fights. While one of its zombies chases a player it can see, every
    /// second or two it may make a short move instead of walking straight in, then goes on chasing:
    ///   Guns learned: aimed at with a ranged weapon, or just shot, it zigzags, or runs for a spot nearer
    ///     the player that something blocks from their view.
    ///   Melee learned: sidesteps in front of a raised blade, and from skill 2 waits a few metres off until
    ///     at least three are there to rush in together.
    ///   Any that has learned at all: some swing round to the player's sides.
    /// The move is a path handed to the game's own chase task with relocateTicks, the mechanism vanilla uses
    /// for shuffling round a target, so doors, walls and attacks work as always. Only the maxZombies nearest
    /// chasers of each player do it. Blood moons are the game's own. Server side.
    /// </summary>
    public static class Tactics
    {
        private class State
        {
            public EntityPlayer Player;
            public float Next, WaitUntil, WaitAgain, FlankAgain;
            public int Side;
        }

        private const float Range = 45f;
        private const int GroundMask = 1082195968; // what the game's own chase tests for ground and walls
        private static readonly Dictionary<int, State> smart = new Dictionary<int, State>();
        private static readonly HashSet<int> keep = new HashSet<int>();
        private static readonly List<int> stale = new List<int>();
        private static readonly List<Entity> near = new List<Entity>();
        private static readonly List<EntityEnemy> chasers = new List<EntityEnemy>();
        private static readonly Dictionary<int, int> close = new Dictionary<int, int>(), coming = new Dictionary<int, int>(); // per player
        private static readonly FastTags<TagGroup.Global> ranged = FastTags<TagGroup.Global>.Parse("ranged");
        private static readonly FastTags<TagGroup.Global> melee = FastTags<TagGroup.Global>.Parse("melee");
        private static float timer, reportTimer;
        private static int zigzags, covers, sidesteps, waits, flanks;

        /// <summary>Each second: the nearest chasers of each player are the ones that think.</summary>
        public static void Tick(World w, float dt)
        {
            if (!Settings.Tactics || !Settings.Hive) return;
            timer += dt;
            if (timer < 1f) return;
            reportTimer += timer;
            timer = 0f;
            keep.Clear(); close.Clear(); coming.Clear();
            if (w.aiDirector?.BloodMoonComponent == null || !w.aiDirector.BloodMoonComponent.BloodMoonActive)
                foreach (EntityPlayer p in w.GetPlayers())
                {
                    if (p == null || !p.Spawned || p.IsDead()) continue;
                    near.Clear(); chasers.Clear();
                    w.GetEntitiesInBounds(typeof(EntityEnemy), new Bounds(p.position, new Vector3(Range * 2f, 30f, Range * 2f)), near);
                    foreach (Entity e in near)
                        if (e is EntityEnemy z && !z.isEntityRemote && !z.IsDead() && z.GetAttackTarget() == p && Zones.IsZombie(z)) chasers.Add(z);
                    chasers.Sort((a, b) => (a.position - p.position).sqrMagnitude.CompareTo((b.position - p.position).sqrMagnitude));
                    int c = 0, f = 0;
                    for (int i = 0; i < chasers.Count; i++)
                    {
                        EntityEnemy z = chasers[i];
                        float d = (z.position - p.position).magnitude;
                        if (d < 8f) c++; else if (d < 25f) f++;
                        if (i >= Settings.TacticsMax) continue;
                        keep.Add(z.entityId);
                        if (!smart.TryGetValue(z.entityId, out State s))
                            smart[z.entityId] = s = new State { Side = Random.value < 0.5f ? -1 : 1, Next = Time.time + Random.Range(0f, 1.5f) };
                        s.Player = p;
                    }
                    close[p.entityId] = c; coming[p.entityId] = f;
                }
            near.Clear(); chasers.Clear(); stale.Clear();
            foreach (int id in smart.Keys) if (!keep.Contains(id)) stale.Add(id);
            foreach (int id in stale) smart.Remove(id);

            if (reportTimer >= 60f)
            {
                if (zigzags + covers + sidesteps + waits + flanks > 0) Log.Out($"[Attrition] Tactics: {smart.Count} thinking; last minute: {zigzags} zigzags, {covers} to cover, {sidesteps} sidesteps, {waits} waits, {flanks} flanks");
                reportTimer = 0f; zigzags = covers = sidesteps = waits = flanks = 0;
            }
        }

        /// <summary>Called as the chase task updates. Sets it off on a short move when there's reason to.</summary>
        public static void Think(EAIApproachAndAttackTarget task)
        {
            EntityAlive z = task.theEntity;
            if (z == null || !smart.TryGetValue(z.entityId, out State s) || Piles.Has(z)) return;
            float now = Time.time;
            if (now < s.Next || task.relocateTicks > 0) return;
            EntityPlayer p = s.Player;
            if (p == null || task.entityTarget != p || task.isTargetToEat || task.isGoingHome) return;
            if (z.IsBreakingBlocks || z.Climbing || z.Electrocuted || !z.CanNavigatePath() || z.IsBloodMoon) return;
            s.Next = now + Random.Range(0.8f, 1.8f);
            if (p.AttachedToEntity != null || !z.CanSee(p)) return; // nobody dodges a car, or someone behind a wall

            Hive.Town town = Hive.At(z.position);
            int stage = Hive.Stage(town);
            if (stage <= 0) return;
            int guns = Hive.Skill(town, Lesson.Guns), blades = Hive.Skill(town, Lesson.Melee);
            World w = z.world;
            Vector3 to = p.position - z.position;
            to.y = 0f;
            float d = to.magnitude;
            if (d < 0.5f || Mathf.Abs(p.position.y - z.position.y) > 4f) return;
            Vector3 dir = to / d, side = new Vector3(dir.z, 0f, -dir.x);
            ItemClass held = p.inventory?.holdingItem;
            float angle = Vector3.Angle(p.GetLookVector(), z.getHeadPosition() - p.getHeadPosition());

            bool hit = z.hasBeenAttackedTime > 0;

            // In front of a blade: step aside.
            if (d < 3.4f)
            {
                bool facing = held != null && held.HasAnyTags(melee) && angle < 45f;
                if (!facing || blades < 1 || Random.value > 0.25f + 0.15f * blades) return;
                s.Side = -s.Side;
                if (Go(task, w, z.position + side * s.Side * 2f - dir * 0.8f, 16)) { sidesteps++; s.Next = now + Random.Range(2f, 4f) - 0.3f * blades; }
                return;
            }

            // A few metres off and alone: wait for the others. A hit, or enough friends, ends it.
            if (blades >= 2 && d < 9f && !hit)
            {
                close.TryGetValue(p.entityId, out int c);
                coming.TryGetValue(p.entityId, out int f);
                if (c < 3 && c + f >= 3)
                {
                    if (now > s.WaitAgain) { s.WaitUntil = now + 6f; s.WaitAgain = now + 20f; waits++; }
                    if (now < s.WaitUntil)
                    {
                        Vector3 ring = Quaternion.Euler(0f, 35f * s.Side, 0f) * -dir * 6.5f;
                        if (!Go(task, w, p.position + ring, 24)) s.Side = -s.Side;
                        return;
                    }
                }
            }

            // In the sights of a gun or bow, or just hit by one.
            if (guns >= 1 && d > 5f && (hit || angle < 18f) && held != null && held.HasAnyTags(ranged) && Random.value < 0.4f + 0.15f * guns)
            {
                if (d > 8f && Random.value < (hit ? 0.35f : 0.15f) + 0.15f * guns && Cover(w, z, p, dir, out Vector3 spot) && Go(task, w, spot, 60)) { covers++; return; }
                s.Side = -s.Side;
                if (Go(task, w, z.position + dir * Random.Range(2.5f, 4.5f) + side * s.Side * Random.Range(2.5f, 4f), 30)) { zigzags++; s.Next = now + Random.Range(0.4f, 1f); }
                return;
            }

            // Round to the side.
            if (stage >= 1 && d > 7f && d < 40f && now > s.FlankAgain)
            {
                s.FlankAgain = now + Random.Range(6f, 10f);
                if (Random.value > 0.25f + 0.15f * stage) return;
                Vector3 round = Quaternion.Euler(0f, s.Side * Random.Range(40f, 85f), 0f) * -dir * (d * 0.6f);
                if (Go(task, w, p.position + round, 100)) flanks++;
            }
        }

        /// <summary>A spot 4-9 m ahead or to the side, nearer the player, that they can't see.</summary>
        private static bool Cover(World w, EntityAlive z, EntityPlayer p, Vector3 dir, out Vector3 spot)
        {
            Vector3 eye = p.getHeadPosition();
            float now = (p.position - z.position).sqrMagnitude;
            for (int i = 0; i < 6; i++)
            {
                spot = z.position + Quaternion.Euler(0f, Random.Range(-80f, 80f), 0f) * dir * Random.Range(4f, 9f);
                if ((p.position - spot).sqrMagnitude >= now || !Ground(spot, out spot)) continue;
                Vector3 chest = spot + Vector3.up * 1.1f, ray = chest - eye;
                if (Physics.Raycast(eye - Origin.position, ray.normalized, ray.magnitude - 0.3f, GroundMask)) return true;
            }
            spot = Vector3.zero;
            return false;
        }

        /// <summary>Floor near the height of pos, with room to stand.</summary>
        private static bool Ground(Vector3 pos, out Vector3 floor)
        {
            floor = pos;
            if (!Physics.Raycast(pos + Vector3.up * 1.8f - Origin.position, Vector3.down, out RaycastHit hit, 4.5f, GroundMask)) return false;
            floor = hit.point + Origin.position;
            return !Physics.Raycast(floor + Vector3.up * 0.2f - Origin.position, Vector3.up, 1.6f, GroundMask);
        }

        public static bool Go(EAIApproachAndAttackTarget task, World w, Vector3 to, int ticks)
        {
            EntityAlive z = task.theEntity;
            if (!Ground(to, out to)) return false;
            // Never through a wall: these are steps in the open, not a reason to break something.
            Vector3 from = z.position + Vector3.up * 0.9f, way = to + Vector3.up * 0.9f - from;
            if (way.magnitude < 5f && Physics.Raycast(from - Origin.position, way.normalized, way.magnitude, GroundMask)) return false;
            task.relocateTicks = ticks;
            z.FindPath(to, z.GetMoveSpeedAggro(), false, task);
            return true;
        }

        public static void Clear() { smart.Clear(); close.Clear(); coming.Clear(); timer = reportTimer = 0f; }
    }

    [HarmonyPatch(typeof(EAIApproachAndAttackTarget), nameof(EAIApproachAndAttackTarget.Update))]
    public static class Patch_Tactics
    {
        public static bool Prefix(EAIApproachAndAttackTarget __instance)
        {
            if (Bosses.Think(__instance, out bool skip)) return !skip;
            if (Settings.Tactics && Settings.Hive) Tactics.Think(__instance);
            return true;
        }
    }
}
