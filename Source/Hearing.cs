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
    /// idea of where it came from. Sneaking through a city works;
    /// a shotgun downtown calls the block. Loud sounds (runAt and up) also wake sleepers already in
    /// the world within wakeSleepers x range. Vanilla's stealth meter is unchanged.
    /// Server side only.
    /// </summary>
    [HarmonyPatch(typeof(AIDirector), nameof(AIDirector.NotifyNoise))]
    public static class Patch_Hearing
    {
        private struct Last { public float Time, Radius; }
        private static readonly Dictionary<int, Last> last = new Dictionary<int, Last>();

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
            // Perks and gear that quiet you shorten the range, as they do vanilla's own meter. How loud it is
            // (running, waking sleepers) goes by the sound itself: a gun is still a gun.
            float carry = player != null ? Mathf.Max(0f, EffectManager.GetValue(PassiveEffects.NoiseMultiplier, null, 1f, player)) : 1f;
            float radius = Mathf.Min(Settings.HearingMax, volume * carry * Settings.HearingPerNoise);
            if (radius < 3f) return;
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;

            // Footsteps and automatic fire come many times a second: one call per second unless it got louder.
            int src = instigator != null ? instigator.entityId : -1;
            if (last.TryGetValue(src, out Last l) && Time.time - l.Time < 1f && radius <= l.Radius) return;
            last[src] = new Last { Time = Time.time, Radius = radius };

            Hearing.Alert(__instance.World, position, volume, clipName, player, carry);
        }

        public static void Clear() { last.Clear(); Hearing.Clear(); }
    }

    public static class Hearing
    {
        private static readonly List<Entity> near = new List<Entity>();
        private static readonly List<EntityEnemy> hearers = new List<EntityEnemy>();
        private static float budgetStart;
        private static int called;

        /// <summary>
        /// A sound of this noise value at this spot: awake zombies in range come to look (running if
        /// loud), loud ones wake nearby sleepers and call in unspawned zombies from the areas around
        /// (Streets.CallIn, at most HearingCallIn every 30 s). Server side. Returns how many heard it.
        /// carry scales the range only. A quiet sound by a hidden player (Stealth) draws just the nearest few.
        /// </summary>
        public static int Alert(World w, Vector3 position, float volume, string label, EntityPlayer player = null, float carry = 1f)
        {
            if (w == null) return 0;
            float radius = Mathf.Min(Settings.HearingMax, volume * carry * Settings.HearingPerNoise);
            if (radius < 3f) return 0;
            bool loud = volume >= Settings.HearingRunAt;
            int ticks = Mathf.Clamp(Mathf.RoundToInt(volume * 12f), 200, 1500); // how long they keep looking (20 ticks = 1 s)
            near.Clear();
            w.GetEntitiesInBounds(typeof(EntityEnemy), new Bounds(position, Vector3.one * (radius * 2f)), near);
            float r2 = radius * radius;
            if (!loud && Stealth.Hidden(player)) return Quiet(position, r2, ticks, Stealth.Investigators(player, volume), label);
            int heard = 0;
            float wake = loud ? radius * Settings.HearingWakeSleepers : 0f, wake2 = wake * wake;
            int woke = 0;
            foreach (Entity e in near)
            {
                // Only zombies: the game's wolves, coyotes, boars, bears, mountain lions and snakes are
                // EntityEnemy too, and sending them to every noise made every predator around run at you.
                if (!(e is EntityEnemy z) || !Zones.IsZombie(z) || z.IsDead() || z.GetAttackTarget() != null) continue;
                float d2 = (z.position - position).sqrMagnitude;
                if (d2 > r2) continue;
                if (z.IsSleeping)
                {
                    if (d2 > wake2) continue;
                    z.ConditionalTriggerSleeperWakeUp(); // Zomboid: a gunshot wakes the block
                    woke++;
                }
                if (!loud && z.HasInvestigatePosition) continue; // a footstep doesn't distract from a gunshot
                float err = Mathf.Sqrt(d2) * 0.15f;
                Vector3 guess = position + new Vector3(Random.Range(-err, err), 0f, Random.Range(-err, err));
                Vector3 home = z.position;
                z.SetInvestigatePosition(guess, ticks, loud);
                if (loud) Stealth.StopAlone(z);
                Herds.Heard(z, guess, home);
                heard++;
            }
            near.Clear();

            int came = 0;
            if (loud && Settings.HearingCallIn > 0 && Settings.Streets)
            {
                if (Time.time - budgetStart >= 30f) { budgetStart = Time.time; called = 0; }
                int want = Mathf.Min(Mathf.Clamp(Mathf.RoundToInt(volume / 20f), 1, 6), Settings.HearingCallIn - called);
                came = Streets.CallIn(w, position, radius, want, ticks, true);
                called += came;
            }
            if (Settings.Debug && loud) Log.Out($"[Attrition] {label} (noise {volume:0}) heard by {heard} zombies within {radius:0} m ({woke} woken within {wake:0} m, {came} called in)");
            return heard;
        }

        /// <summary>The nearest few of near look into a quiet sound, each alone. Those already looking count.</summary>
        private static int Quiet(Vector3 position, float r2, int ticks, int want, string label)
        {
            int came = 0;
            hearers.Clear();
            foreach (Entity e in near)
            {
                if (!(e is EntityEnemy z) || !Zones.IsZombie(z) || z.IsDead() || z.IsSleeping || z.GetAttackTarget() != null) continue;
                if ((z.position - position).sqrMagnitude > r2) continue;
                if (Stealth.Alone(z)) want--;
                else if (!z.HasInvestigatePosition) hearers.Add(z);
            }
            near.Clear();
            hearers.Sort((a, b) => (a.position - position).sqrMagnitude.CompareTo((b.position - position).sqrMagnitude));
            for (int i = 0; i < hearers.Count && came < want; i++)
            {
                EntityEnemy z = hearers[i];
                float err = Mathf.Max(2f, (z.position - position).magnitude * 0.4f);
                Vector3 guess = position + new Vector3(Random.Range(-err, err), 0f, Random.Range(-err, err));
                Vector3 home = z.position;
                z.SetInvestigatePosition(guess, ticks, false);
                Herds.Heard(z, guess, home);
                Stealth.GoAlone(z, ticks + 400); // and while it looks around
                came++;
            }
            if (Settings.Debug && came > 0) Log.Out($"[Attrition] Stealth: {label} made {came} of {hearers.Count} in earshot look");
            hearers.Clear();
            return came;
        }

        public static void Clear() { budgetStart = 0f; called = 0; hearers.Clear(); }
    }

    /// <summary>
    /// Game event action (gameevents.xml): a loud noise at the event's block, heard as any other loud
    /// sound (Hearing.Alert). Car alarms and church bells use it in place of vanilla's spawning zombies
    /// out of thin air. class="Attrition.ActionAttritionNoise, Attrition", property noise (default 100).
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public class ActionAttritionNoise : GameEvent.SequenceActions.BaseAction
    {
        private float noise = 100f;

        public override void ParseProperties(DynamicProperties properties)
        {
            base.ParseProperties(properties);
            properties.ParseFloat("noise", ref noise);
        }

        public override ActionCompleteStates OnPerformAction()
        {
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return ActionCompleteStates.Complete;
            World w = GameManager.Instance?.World;
            GameEventActionSequence seq = Owner;
            Vector3 pos = Vector3.zero;
            if (seq != null)
            {
                if (seq.TargetPosition.y != 0f) pos = seq.TargetPosition;
                else if (seq.POIPosition != Vector3i.zero) pos = new Vector3(seq.POIPosition.x + 0.5f, seq.POIPosition.y + 0.5f, seq.POIPosition.z + 0.5f);
                else if (seq.Target != null) pos = seq.Target.position;
                else if (seq.Requester != null) pos = seq.Requester.position;
            }
            if (w != null && pos != Vector3.zero && Settings.Hearing)
                Hearing.Alert(w, pos, noise, seq?.Name ?? "alarm");
            else if (Settings.Debug) Log.Out("[Attrition] alarm noise: event has no position");
            return ActionCompleteStates.Complete;
        }

        public override GameEvent.SequenceActions.BaseAction CloneChildSettings() =>
            new ActionAttritionNoise { noise = noise };
    }
}

namespace Attrition
{
    /// <summary>
    /// Vanilla: whenever a zombie finishes (or drops) looking at a spot, it turns alert for 10-17 s,
    /// and an alert zombie can't be sneak attacked. Vanilla seldom sends zombies anywhere, but here
    /// streets roam, herds follow, and footsteps are heard, so a whole street was always just done
    /// looking and on edge. A calm look (SetInvestigatePosition isAlert false: roaming, following,
    /// faint sounds) now ends calm; one that was alert (a gunshot, losing you) ends as in vanilla.
    /// </summary>
    [HarmonyPatch(typeof(EntityAlive), nameof(EntityAlive.ClearInvestigatePosition))]
    public static class Patch_CalmLookEndsCalm
    {
        public static void Prefix(EntityAlive __instance, out int __state)
        {
            // The look may have just run out (ticks already 0), so go by the spot, not the timer.
            __state = __instance.InvestigatePosition != UnityEngine.Vector3.zero && !__instance.isInvestigateAlert ? __instance.GetAlertTicks() : -1;
        }

        public static void Postfix(EntityAlive __instance, int __state)
        {
            if (__state >= 0) __instance.SetAlertTicks(__state);
        }
    }
}
