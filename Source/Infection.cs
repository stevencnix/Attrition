using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Infection survives death. Vanilla clears it on death in the default death-penalty mode (and only
    /// restarts it from scratch in "Injured" mode), which made dying the cheapest cure. Here you respawn
    /// with the infection you died with, minus a grace margin (graceShare of the full course) so you
    /// aren't caught in a death loop. If the infection itself killed you, it is cleared, as in vanilla.
    /// Herbal antibiotics are known from the start (Blueprints.GrantStarter), so a cure always exists.
    /// Runs for the local player (each client manages its own buffs, as vanilla does).
    /// </summary>
    public static class Infection
    {
        private const string RespawnCvar = "infectionCounterRespawn";
        private const string CounterCvar = "infectionCounter";
        private const float FullCourse = 25200f; // vanilla $infectionMaxDuration

        private static bool wasDead;
        private static float pending = -1f;
        private static int step;

        public static void OnUpdate(ref ModEvents.SGameUpdateData _data)
        {
            if (!Settings.InfectionSurvivesDeath) return;
            EntityPlayerLocal p = GameManager.Instance?.World?.GetPrimaryPlayer();
            if (p == null) return;

            bool dead = p.IsDead();
            if (wasDead && !dead && p.Spawned)
            {
                float saved = p.Buffs.GetCustomVar(RespawnCvar);
                if (saved > 0f)
                {
                    pending = Mathf.Max(25f, saved - Settings.InfectionGraceShare * FullCourse);
                    // "Injured" death mode re-adds a fresh infection itself; then only the progress needs restoring.
                    step = p.Buffs.HasBuff("buffInfectionMain") ? 1 : 0;
                }
            }
            wasDead = dead;
            if (pending < 0f || dead) return;

            if (step == 0)
            {
                p.Buffs.AddBuff("buffInfectionCatch"); // starts a fresh infection (counter 25)
                step = 1;
                return;
            }
            if (!p.Buffs.HasBuff("buffInfectionMain")) return; // wait until the infection is running
            p.Buffs.SetCustomVar(CounterCvar, pending);
            p.Buffs.RemoveCustomVar(RespawnCvar);
            GameManager.ShowTooltip(p, Loc.Format("attritionInfectionCarried", "Death didn't cure it. The infection is still in you ({0:0}%). Find antibiotics or brew herbal ones.", pending / FullCourse * 100f));
            Log.Out($"[Attrition] Infection carried through death at {pending / FullCourse * 100f:0}%");
            pending = -1f;
        }
    }
}
