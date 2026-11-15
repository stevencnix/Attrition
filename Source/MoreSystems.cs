using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Day and night. The same finite zombies keep to the buildings by day and fill the streets at
    /// night: in daylight a town area only keeps dayShare of its outdoor population on the streets
    /// at once. Nothing is added or removed; the rest simply stay out of sight until dark.
    /// </summary>
    [HarmonyPatch(typeof(ChunkAreaBiomeSpawnData), nameof(ChunkAreaBiomeSpawnData.CanSpawn))]
    public static class Patch_DayNight
    {
        public static void Postfix(ChunkAreaBiomeSpawnData __instance, int _idHash, ref bool __result)
        {
            if (!__result || Settings.DayShare >= 1f) return;
            World w = GameManager.Instance?.World;
            if (w == null || !w.IsDaytime()) return;
            if (!__instance.entitesSpawned.TryGetValue(_idHash, out var v)) return;
            Zone z = Zones.ClassifyTags(__instance.poiTags);
            if (z != Zone.Downtown && z != Zone.Commercial && z != Zone.Residential) return;
            int allowed = Mathf.CeilToInt(v.maxCount * Settings.DayShare);
            if (v.count >= allowed) __result = false;
        }
    }

    /// <summary>Optional: dying costs part of the practice you had banked toward each next level (never levels).</summary>
    [HarmonyPatch(typeof(EntityPlayerLocal), nameof(EntityPlayerLocal.OnEntityDeath))]
    public static class Patch_DeathPenalty
    {
        public static void Postfix(EntityPlayerLocal __instance)
        {
            if (!SkillConfig.Enabled || Settings.DeathPenalty <= 0f || Progression.ProgressionClasses == null) return;
            float keep = 1f - Mathf.Clamp01(Settings.DeathPenalty);
            foreach (ProgressionClass pc in Progression.ProgressionClasses.Values)
            {
                if (!(pc.IsPerk || pc.IsAttribute || pc.IsCrafting)) continue;
                string cvar = "_lh_" + pc.Name;
                float bank = __instance.Buffs.GetCustomVar(cvar);
                if (bank > 0f) __instance.Buffs.SetCustomVar(cvar, bank * keep, _netSync: false);
            }
            GameManager.ShowTooltip(__instance, Loc.Format("attritionDeathPenalty", "Some of what you'd been practising is lost ({0:0}%).", Settings.DeathPenalty * 100f));
        }
    }

    /// <summary>Learning together: practising near party members gives a bonus to skill XP.</summary>
    public static class Social
    {
        public static float Factor(EntityPlayer p)
        {
            if (p?.Party == null || Settings.LearnTogether <= 0f) return 1f;
            int n = 0;
            foreach (EntityPlayer m in p.Party.MemberList)
                if (m != null && m != p && !m.IsDead() && (m.position - p.position).sqrMagnitude <= Settings.LearnTogetherRadius * Settings.LearnTogetherRadius) n++;
            return 1f + Settings.LearnTogether * Mathf.Min(n, 3);
        }
    }

    /// <summary>
    /// Ambience follows the census: the more zombies remain nearby, the more often you hear them in
    /// the distance, from the direction of the densest district. Reclaimed ground goes quiet.
    /// Client side, from AreaCache.
    /// </summary>
    public static class Ambience
    {
        private static float next;
        private static readonly string[] sounds = { "zombiemaleroam", "zombiefemaleroam", "zombiemalealert", "zombiefemalealert" };

        public static void OnUpdate(ref ModEvents.SGameUpdateData _data)
        {
            if (!Settings.Ambience || Time.time < next) return;
            World w = GameManager.Instance?.World;
            EntityPlayerLocal p = w?.GetPrimaryPlayer();
            if (p == null || !p.Spawned || p.IsDead()) { next = Time.time + 10f; return; }

            var near = AreaCache.Areas.Values.Where(a => !a.Reclaimed && a.Remaining > 0 &&
                new Vector2(a.X - p.position.x, a.Z - p.position.z).magnitude <= 250f).ToList();
            int total = near.Sum(a => a.Remaining);
            if (total < Settings.AmbienceMin) { next = Time.time + 20f; return; }

            // Busier neighbourhoods are louder: from every ~90 s down to every ~12 s.
            float density = Mathf.Clamp01((total - Settings.AmbienceMin) / 120f);
            next = Time.time + Mathf.Lerp(90f, 12f, density) * Random.Range(0.7f, 1.3f);

            AreaInfo src = near.OrderByDescending(a => a.Remaining + Random.Range(0, 6)).First();
            Vector3 dir = new Vector3(src.X - p.position.x, 0f, src.Z - p.position.z);
            if (dir.sqrMagnitude < 1f) dir = Random.onUnitSphere;
            dir.y = 0f;
            Vector3 pos = p.position + dir.normalized * Random.Range(45f, 70f);
            Audio.Manager.Play(pos, sounds[Random.Range(0, sounds.Length)], -1, false, Mathf.Lerp(0.4f, 0.9f, density));
        }
    }

    /// <summary>Warn about mods known to replace the same systems (logged at startup).</summary>
    public static class Compatibility
    {
        private static readonly string[] overhauls = { "darkness", "undead legacy", "undeadlegacy", "rebirth", "ravenhearst", "war3zuk", "afterlife", "wasteland" };

        public static void Check()
        {
            List<Mod> mods = ModManager.GetLoadedMods();
            if (mods == null) return;
            foreach (Mod m in mods)
            {
                string n = (m.Name ?? "").ToLowerInvariant();
                if (n == "attrition" || n == "tfp_harmony") continue;
                if (overhauls.Any(o => n.Contains(o)))
                    Log.Warning($"[Attrition] '{m.Name}' is a large overhaul that also rewrites spawning, loot and/or progression. Expect conflicts; see the README's Compatibility section.");
            }
        }
    }
}
