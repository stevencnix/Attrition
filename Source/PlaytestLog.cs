using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// One CSV row per in-game day for balance tuning: Attrition_playtest.csv in the save folder.
    /// Runs for the local player (single player, host or client).
    /// </summary>
    public static class PlaytestLog
    {
        private static int lastDay = -1;
        private static World lastWorld;
        public static int BloodMoonDrawnTonight;

        /// <summary>On someone else's server there's no save folder for the world here, only the one for what the game keeps of it.</summary>
        public static string FilePath => Path.Combine(SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer
            ? GameIO.GetSaveGameDir() : GameIO.GetSaveGameLocalDir(), "Attrition_playtest.csv");

        public static void OnUpdate(ref ModEvents.SGameUpdateData _data)
        {
            if (!Settings.PlaytestLog) return;
            World w = GameManager.Instance?.World;
            EntityPlayerLocal p = w?.GetPrimaryPlayer();
            if (p == null || !p.Spawned) return;
            if (w != lastWorld) { lastWorld = w; lastDay = GameUtils.WorldTimeToDays(w.worldTime); return; }
            int day = GameUtils.WorldTimeToDays(w.worldTime);
            if (day == lastDay) return;
            lastDay = day;
            try { Write(w, p, day); }
            catch (Exception e) { Log.Warning("[Attrition] Playtest log: " + e.Message); }
        }

        private static void Write(World w, EntityPlayerLocal p, int day)
        {
            string f = FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            bool header = !File.Exists(f);
            int lvl(string a) => p.Progression.GetProgressionValue(a)?.Level ?? 0;
            var near = AreaCache.Areas.Values.Where(a => new Vector2(a.X - p.position.x, a.Z - p.position.z).magnitude <= 400f).ToList();
            using (var sw = new StreamWriter(f, append: true))
            {
                if (header)
                    sw.WriteLine("realtime,day,hours_played,player_level,kills,skill_xp,str,per,for,agi,int,perks_total,blueprints_known,nearby_zombies,nearby_districts,nearby_reclaimed,county_pct,bloodmoon_drawn,skill_xp_by_source");
                int perks = Progression.ProgressionClasses.Values.Where(c => c.IsPerk).Sum(c => p.Progression.GetProgressionValue(c.Name)?.Level ?? 0);
                sw.WriteLine(string.Join(",",
                    DateTime.Now.ToString("s"), day, Stats.Hours.ToString("0.00"), p.Progression.Level, Stats.Kills, Stats.SkillXP.ToString("0"),
                    lvl("attStrength"), lvl("attPerception"), lvl("attFortitude"), lvl("attAgility"), lvl("attIntellect"), perks, Blueprints.KnownCount(p),
                    near.Sum(a => a.Remaining), near.Count, near.Count(a => a.Reclaimed),
                    Registry.Loaded ? Registry.Percent.ToString("0.0") : "", BloodMoonDrawnTonight,
                    "\"" + string.Join(" ", Stats.BySource.OrderByDescending(k => k.Value).Select(k => $"{k.Key}={k.Value:0}")) + "\""));
            }
            BloodMoonDrawnTonight = 0;
        }
    }
}
