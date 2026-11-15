using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Zombies hear. Every noisy sound a player makes (sounds.xml Noise values: footsteps 3-15, tools 10-30,
    /// guns 35-108, explosions 120) carries noise x metresPerNoise metres, up to maxRange. Crouching muffles
    /// it as in vanilla (footsteps to about half). Awake zombies inside that range come to look: loud
    /// sounds bring them running, quiet ones at a walk, and the farther away they heard it, the rougher their
    /// idea of where it came from. A horde that hears it comes as one. Sneaking through a city works;
    /// a shotgun downtown calls the block. Vanilla's stealth meter and sleeper waking are unchanged.
    /// Server side only.
    /// </summary>
    [HarmonyPatch(typeof(AIDirector), nameof(AIDirector.NotifyNoise))]
    public static class Patch_Hearing
    {
        private struct Last { public float Time, Radius; }
        private static readonly Dictionary<int, Last> last = new Dictionary<int, Last>();
        private static readonly List<Entity> near = new List<Entity>();

        public static void Postfix(AIDirector __instance, Entity instigator, Vector3 position, string clipName, float volumeScale)
        {
            if (!Settings.Hearing || !AIDirectorData.FindNoise(clipName, out AIDirectorData.Noise noise)) return;
            // Same exclusions as vanilla: zombies' own sounds, entities the AI ignores, decoys (they lure by their own means).
            if (instigator is EntityEnemy || instigator != null && instigator.IsIgnoredByAI()) return;
            if (instigator is EntityItem item && ItemClass.GetForId(item.itemStack.itemValue.type).ThrowableDecoy.Value) return;
            EntityPlayer player = instigator as EntityPlayer;
            if (player == null && noise.heatMapStrength <= 0f) return; // only loud world sounds (explosions) count without a player

            float volume = noise.volume * volumeScale;
            if (player != null && player.IsCrouching) volume *= noise.muffledWhenCrouched;
            float radius = Mathf.Min(Settings.HearingMax, volume * Settings.HearingPerNoise);
            if (radius < 3f) return;

            // Footsteps and automatic fire come many times a second: one call per second unless it got louder.
            int src = instigator != null ? instigator.entityId : -1;
            if (last.TryGetValue(src, out Last l) && Time.time - l.Time < 1f && radius <= l.Radius) return;
            last[src] = new Last { Time = Time.time, Radius = radius };

            World w = __instance.World;
            if (w == null) return;
            bool loud = volume >= Settings.HearingRunAt;
            int ticks = Mathf.Clamp(Mathf.RoundToInt(volume * 12f), 200, 1500); // how long they keep looking (20 ticks = 1 s)
            near.Clear();
            w.GetEntitiesInBounds(typeof(EntityEnemy), new Bounds(position, Vector3.one * (radius * 2f)), near);
            int heard = 0;
            float r2 = radius * radius;
            foreach (Entity e in near)
            {
                if (!(e is EntityEnemy z) || z.IsDead() || z.IsSleeping || z.GetAttackTarget() != null) continue;
                float d2 = (z.position - position).sqrMagnitude;
                if (d2 > r2) continue;
                if (!loud && z.HasInvestigatePosition) continue; // a footstep doesn't distract from a gunshot
                float err = Mathf.Sqrt(d2) * 0.15f;
                Vector3 guess = position + new Vector3(Random.Range(-err, err), 0f, Random.Range(-err, err));
                z.SetInvestigatePosition(guess, ticks, loud);
                heard++;
            }
            near.Clear();
            Hordes.Heard(position, radius);
            if (Settings.Debug && heard > 0 && loud) Log.Out($"[Attrition] {clipName} (noise {volume:0}) heard by {heard} zombies within {radius:0} m");
        }

        public static void Clear() => last.Clear();
    }
}
