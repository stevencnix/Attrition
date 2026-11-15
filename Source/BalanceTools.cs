using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>Session statistics for pacing: skill XP, kills, playtime.</summary>
    public static class Stats
    {
        public static float SessionStart = -1f;
        public static float SkillXP;
        public static int Kills;
        public static readonly Dictionary<string, float> XPBy = new Dictionary<string, float>();
        public static readonly Dictionary<string, float> BySource = new Dictionary<string, float>();
        public static string Source = "Other";

        public static void Touch() { if (SessionStart < 0f) SessionStart = Time.realtimeSinceStartup; }

        public static void AddXP(string name, float xp)
        {
            Touch();
            SkillXP += xp;
            XPBy[name] = (XPBy.TryGetValue(name, out float v) ? v : 0f) + xp;
            BySource[Source] = (BySource.TryGetValue(Source, out float b) ? b : 0f) + xp;
        }

        public static float Hours => SessionStart < 0f ? 0f : (Time.realtimeSinceStartup - SessionStart) / 3600f;
    }

    [HarmonyPatch(typeof(EntityPlayer), nameof(EntityPlayer.AddKillXP))]
    public static class Hook_CountKills
    {
        public static void Postfix(EntityPlayer __instance, EntityAlive killedEntity)
        {
            if (__instance is EntityPlayerLocal && Zones.IsZombie(killedEntity)) { Stats.Touch(); Stats.Kills++; }
        }
    }

    /// <summary>Console: atbalance. Pacing report for this session.</summary>
    public class ConsoleCmdAtBalance : ConsoleCmdAbstract
    {
        public override bool IsExecuteOnClient => true;
        public override string[] getCommands() => new[] { "atbalance" };
        public override string getDescription() => "Attrition: pacing report for this session (kills, skill XP per hour, what you're training)";

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            var c = SingletonMonoBehaviour<SdtdConsole>.Instance;
            World w = GameManager.Instance?.World;
            EntityPlayerLocal p = w?.GetPrimaryPlayer();
            if (p == null) { c.Output("No local player."); return; }
            float h = Mathf.Max(Stats.Hours, 0.01f);
            c.Output($"Session: {Stats.Hours:0.00} h played, day {GameUtils.WorldTimeToDays(w.worldTime)}, player level {p.Progression.Level}");
            c.Output($"Zombie kills: {Stats.Kills} ({Stats.Kills / h:0} per hour)");
            c.Output($"Skill XP: {Stats.SkillXP:0} ({Stats.SkillXP / h:0} per hour)");
            c.Output("Skill XP by source: " + string.Join(", ", Stats.BySource.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value:0}")));
            c.Output("Most trained this session:");
            foreach (var kv in Stats.XPBy.OrderByDescending(k => k.Value).Take(8))
            {
                ProgressionValue pv = p.Progression.GetProgressionValue(kv.Key);
                c.Output($"  {kv.Key,-28} +{kv.Value:0}  (now level {pv?.Level ?? 0})");
            }
            c.Output("Attributes: " + string.Join(", ", new[] { "attStrength", "attPerception", "attFortitude", "attAgility", "attIntellect" }
                .Select(a => $"{a.Substring(3)} {p.Progression.GetProgressionValue(a)?.Level ?? 0}")));
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
            {
                ChunkAreaBiomeSpawnData here = Population.AreaAt(w, p.position);
                if (here != null)
                {
                    Population.EnsureInit(w, here);
                    c.Output($"This area: {Loc.ZoneName(Population.ZoneOf(w, here))}, {Population.Remaining(w, here)} left outside, " +
                             $"{Census.SleepersLeft(w, here)} rooms uncleared{(Population.HasFlag(here, Population.ReclaimedKey) ? ", reclaimed" : "")}");
                }
            }
        }
    }

    /// <summary>Console: atdebug. Tuning helpers (admin).</summary>
    public class ConsoleCmdAtDebug : ConsoleCmdAbstract
    {
        public override bool IsExecuteOnClient => true;
        public override string[] getCommands() => new[] { "atdebug" };
        public override string getDescription() => "Attrition: tuning helpers. atdebug xp <progression> <amount> | area [count] | blueprint <craftingSkill> | reset";

        public override string getHelp() =>
            "atdebug xp <name> <amount>   give skill XP (perk, attribute or crafting skill), e.g. atdebug xp perkGunslinger 20000\n" +
            "atdebug area                 show the population of the area you stand in\n" +
            "atdebug area <n>             set it to n zombies (host only)\n" +
            "atdebug blueprint <skill>    learn the next blueprint, e.g. atdebug blueprint craftingHandguns\n" +
            "atdebug reset                reset this session's atbalance statistics";

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            var c = SingletonMonoBehaviour<SdtdConsole>.Instance;
            World w = GameManager.Instance?.World;
            EntityPlayerLocal p = w?.GetPrimaryPlayer();
            if (p == null || _params.Count == 0) { c.Output(getHelp()); return; }

            switch (_params[0])
            {
                case "xp" when _params.Count >= 3 && float.TryParse(_params[2], out float amount):
                    SkillEngine.AddXP(p, _params[1], amount);
                    c.Output($"Gave {amount:0} skill XP to {_params[1]} (level now {p.Progression.GetProgressionValue(_params[1])?.Level.ToString() ?? "?"}).");
                    break;

                case "area":
                    if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) { c.Output("Host only."); break; }
                    ChunkAreaBiomeSpawnData sd = Population.AreaAt(w, p.position);
                    if (sd == null) { c.Output("No spawn area here."); break; }
                    Population.EnsureInit(w, sd);
                    if (_params.Count >= 2 && int.TryParse(_params[1], out int n))
                    {
                        Population.SetRemaining(w, sd, n);
                        Census.Check(w, sd);
                    }
                    c.Output($"{Loc.ZoneName(Population.ZoneOf(w, sd))} at {sd.area.x},{sd.area.y}: {Population.Remaining(w, sd)} left, " +
                             $"{Population.Available(w, sd)} unspawned, {Census.SleepersLeft(w, sd)} rooms uncleared");
                    break;

                case "blueprint" when _params.Count >= 2:
                    var b = Blueprints.LearnNext(p, _params[1]);
                    c.Output(b != null ? $"Learned: {Blueprints.Describe(b)}" : "Nothing left to learn (or unknown skill).");
                    break;

                case "reset":
                    Stats.SessionStart = -1f; Stats.SkillXP = 0f; Stats.Kills = 0; Stats.XPBy.Clear(); Stats.BySource.Clear();
                    c.Output("Session statistics reset.");
                    break;

                default:
                    c.Output(getHelp());
                    break;
            }
        }
    }
}
