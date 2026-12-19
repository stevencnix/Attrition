using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Quiet kills stay quiet. A player is hidden while crouched with no zombie after
    /// them for longer than reactSeconds. While hidden:
    ///   - a quiet sound (under Hearing runAt: bows, blades, silenced guns, footsteps) draws only the nearest
    ///     few zombies that hear it, with a rough guess of where, and nobody falls in behind them (Hearing,
    ///     Herds). Every third silenced shot within 30 s draws one more.
    ///   - a zombie you wound without it seeing you searches where the hit seemed to come from. Vanilla goes
    ///     only by how well lit you are, so by day it turned on you even from behind.
    /// When one does find a crouched player, its group and the zombies around it follow only after
    /// reactSeconds, so there's time to finish it. Loud guns and being seen work as before. Server side.
    /// </summary>
    public static class Stealth
    {
        private const float SeenWithin = 80f, ShotsWindow = 30f, ShotNoise = 8f;
        private static readonly List<Entity> near = new List<Entity>();
        private static readonly Dictionary<int, float> foundAt = new Dictionary<int, float>(); // zombie -> when it went for a player
        private static readonly Dictionary<int, float> loners = new Dictionary<int, float>();  // zombie looking into something quiet -> until when
        private static readonly Dictionary<int, List<float>> shots = new Dictionary<int, List<float>>(); // player -> recent quiet shots
        private static readonly Dictionary<int, KeyValuePair<float, bool>> hiddenAt = new Dictionary<int, KeyValuePair<float, bool>>(); // player -> last answer
        private static readonly List<int> stale = new List<int>();
        private static float cleanTimer;

        /// <summary>Crouched, no blood moon, and no zombie near has been after this player long enough to rally others.</summary>
        public static bool Hidden(EntityPlayer p)
        {
            if (!Settings.Stealth || p == null || !p.IsCrouching || p.IsDead()) return false;
            if (hiddenAt.TryGetValue(p.entityId, out var c) && Time.time - c.Key < 0.25f) return c.Value;
            World w = p.world;
            if (w?.aiDirector?.BloodMoonComponent != null && w.aiDirector.BloodMoonComponent.BloodMoonActive) return false;
            near.Clear();
            w.GetEntitiesInBounds(typeof(EntityEnemy), new Bounds(p.position, Vector3.one * (SeenWithin * 2f)), near);
            bool hidden = true;
            foreach (Entity e in near)
                if (e is EntityEnemy z && !z.IsDead() && z.GetAttackTarget() == p && Rallies(z)) { hidden = false; break; }
            near.Clear();
            hiddenAt[p.entityId] = new KeyValuePair<float, bool>(Time.time, hidden);
            return hidden;
        }

        /// <summary>How many zombies may look into this quiet sound: more when quiet shots keep coming.</summary>
        public static int Investigators(EntityPlayer p, float volume)
        {
            float now = Time.time;
            if (!shots.TryGetValue(p.entityId, out List<float> s)) shots[p.entityId] = s = new List<float>();
            s.RemoveAll(t => now - t > ShotsWindow);
            // Crouched: a silenced shot is about 14. Blade hits and arrows (3-6) and footsteps stay below.
            if (volume >= ShotNoise) s.Add(now);
            return Settings.StealthInvestigators + s.Count / 3;
        }

        /// <summary>Looking into something quiet, alone: others don't fall in behind it until it finds someone.</summary>
        public static void GoAlone(EntityAlive z, int ticks) => loners[z.entityId] = Time.time + ticks / 20f;

        /// <summary>It heard something loud: back to behaving like the rest.</summary>
        public static void StopAlone(EntityAlive z) => loners.Remove(z.entityId);

        public static bool Alone(EntityAlive z) => loners.TryGetValue(z.entityId, out float until) && Time.time < until;

        /// <summary>
        /// True once others may follow this zombie to its target: at once, except for a crouched player,
        /// who gets reactSeconds from when it found them.
        /// </summary>
        public static bool Rallies(EntityAlive z)
        {
            if (!Settings.Stealth || !(z.GetAttackTarget() is EntityPlayer p) || !p.IsCrouching) return true;
            return foundAt.TryGetValue(z.entityId, out float t) && Time.time - t >= Settings.StealthReact;
        }

        /// <summary>A zombie's target changed: note when it goes for a player, forget it when it stops.</summary>
        public static void TargetSet(EntityAlive z, EntityAlive target)
        {
            if (target is EntityPlayer)
            {
                if (!foundAt.ContainsKey(z.entityId)) foundAt[z.entityId] = Time.time;
                loners.Remove(z.entityId);
            }
            else foundAt.Remove(z.entityId);
        }

        /// <summary>Where a hit it didn't see coming seems to have come from: the farther, the rougher.</summary>
        public static Vector3 GuessSource(EntityAlive z, EntityPlayer p)
        {
            Vector3 d = p.position - z.position;
            float dist = new Vector2(d.x, d.z).magnitude;
            if (dist < 3f) return p.position; // right behind it: it just turns round
            Vector3 guess = z.position + Quaternion.Euler(0f, Random.Range(-35f, 35f), 0f) * d * Random.Range(0.4f, 0.9f);
            guess.y = z.world.GetHeight(Mathf.FloorToInt(guess.x), Mathf.FloorToInt(guess.z)) > p.position.y + 3f ? p.position.y : guess.y;
            return guess;
        }

        public static void Tick(World w, float dt)
        {
            cleanTimer += dt;
            if (w == null || cleanTimer < 30f) return;
            cleanTimer = 0f;
            Clean(w, foundAt);
            Clean(w, loners);
        }

        private static void Clean(World w, Dictionary<int, float> d)
        {
            stale.Clear();
            foreach (int id in d.Keys) if (!(w.GetEntity(id) is EntityAlive z) || z.IsDead()) stale.Add(id);
            foreach (int id in stale) d.Remove(id);
            stale.Clear();
        }

        public static void Clear() { foundAt.Clear(); loners.Clear(); shots.Clear(); hiddenAt.Clear(); cleanTimer = 0f; }
    }

    [HarmonyPatch(typeof(EntityAlive), nameof(EntityAlive.SetAttackTarget))]
    public static class Patch_StealthTarget
    {
        public static void Postfix(EntityAlive __instance)
        {
            if (Settings.Stealth && !__instance.isEntityRemote && __instance is EntityEnemy) Stealth.TargetSet(__instance, __instance.GetAttackTarget());
        }
    }

    /// <summary>The game's own close-range noise sense, for a hidden player: it looks, but leads no herd.</summary>
    [HarmonyPatch(typeof(EAISetNearestEntityAsTarget), nameof(EAISetNearestEntityAsTarget.SeekNoise))]
    public static class Patch_StealthSeekNoise
    {
        public static void Postfix(EAISetNearestEntityAsTarget __instance, EntityPlayer player)
        {
            EntityAlive z = __instance.theEntity;
            if (z != null && z.HasInvestigatePosition && Zones.IsZombie(z) && Stealth.Hidden(player)) Stealth.GoAlone(z, 600);
        }
    }

    /// <summary>Wounded by someone it can't see: it goes looking instead of knowing where they are.</summary>
    [HarmonyPatch(typeof(EAISetAsTargetIfHurt), nameof(EAISetAsTargetIfHurt.CanExecute))]
    public static class Patch_StealthWound
    {
        public static bool Prefix(EAISetAsTargetIfHurt __instance, ref bool __result)
        {
            EntityAlive z = __instance.theEntity;
            if (!Settings.Stealth || z == null || z.GetAttackTarget() != null) return true;
            if (!(z.GetRevengeTarget() is EntityPlayer p) || !Zones.IsZombie(z) || z.IsBloodMoon) return true;
            if (!Stealth.Hidden(p)) return true;
            if (z.CanSee(p) && z.CanSeeStealth(__instance.manager.GetSeeDistance(p), p.Stealth.lightLevel)) return true; // it's looking at you

            Vector3 guess = Stealth.GuessSource(z, p), home = z.position;
            int ticks = z.CalcInvestigateTicks(600, p);
            z.SetRevengeTarget(null);
            z.SetInvestigatePosition(guess, ticks);
            Herds.Heard(z, guess, home);
            Stealth.GoAlone(z, ticks);
            if (Settings.Debug) Log.Out($"[Attrition] Stealth: {z.EntityName} wounded unseen, looks {(guess - p.position).magnitude:0} m from the player");
            __result = false;
            return false;
        }
    }
}
