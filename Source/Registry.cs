using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Attrition
{
    /// <summary>
    /// World-level record for the endgame: every reclaimable district on the map, which ones are
    /// reclaimed, milestones announced, and world statistics. Server side, saved as
    /// Attrition_world.xml in the save folder.
    /// </summary>
    public static class Registry
    {
        public static readonly Dictionary<long, Zone> Districts = new Dictionary<long, Zone>();
        public static readonly HashSet<long> Reclaimed = new HashSet<long>();
        public static readonly HashSet<string> Milestones = new HashSet<string>();
        public static int ZombiesKilled, BloodMoonDrawn;
        public static bool Loaded;
        private static string file;
        private static XElement hive, bosses;

        /// <summary>A player's stable id (platform id), for records kept across sessions.</summary>
        public static string PlayerId(EntityPlayer p) =>
            GameManager.Instance.GetPersistentPlayerList()?.GetPlayerDataFromEntityID(p.entityId)?.PrimaryId?.CombinedString ?? p.entityId.ToString();

        public static int Total => Districts.Count;
        public static float Percent => Total == 0 ? 0f : 100f * Reclaimed.Count(k => Districts.ContainsKey(k)) / Total;

        public static void Init(World w)
        {
            Districts.Clear(); Reclaimed.Clear(); Milestones.Clear();
            Regrowth.Load(null);
            Contracts.Load(null);
            Revenants.Load(null);
            SharedMap.Clear();
            Reinforcements.Load(null);
            Provoked.Load(null);
            ZombiesKilled = BloodMoonDrawn = 0;
            hive = bosses = null;
            Hive.Clear();
            Bosses.Clear();
            Loaded = false;
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;

            file = Path.Combine(GameIO.GetSaveGameDir(), "Attrition_world.xml");
            Load();
            if (Districts.Count == 0) Scan(w);
            Hive.Load(hive);
            Bosses.Load(bosses);
            Loaded = true;
            SharedMap.Begin(w);
            if ((bosses == null || Bosses.Dealt) && Bosses.All.Count > 0) Save(); // where they are is settled once
            Log.Out($"[Attrition] Registry: {Districts.Count} reclaimable districts, {Reclaimed.Count} reclaimed ({Percent:0.0}%)");
        }

        /// <summary>Find every district (non-wilderness area) on the map from the POI list.</summary>
        private static void Scan(World w)
        {
            DynamicPrefabDecorator dec = w.ChunkCache?.ChunkProvider?.GetDynamicPrefabDecorator();
            if (dec == null) return;
            var seen = new HashSet<long>();
            foreach (PrefabInstance pi in dec.allPrefabs)
            {
                if (pi?.prefab == null) continue;
                Vector3i min = pi.boundingBoxPosition, size = pi.boundingBoxSize;
                for (int x = min.x; x <= min.x + size.x; x += 40)
                    for (int z = min.z; z <= min.z + size.z; z += 40)
                    {
                        Vector3i m = Chunk.ToAreaMasterChunkPos(new Vector3i(x, 0, z));
                        long key = Population.Key(m.x, m.z);
                        if (!seen.Add(key)) continue;
                        Zone zone = Zones.ClassifyTags(Population.TagsForArea(w, m.x, m.z));
                        if (Census.Reclaimable(zone)) Districts[key] = zone;
                    }
            }
            Save();
        }

        public static void OnReclaimed(World w, long key, Zone zone)
        {
            if (!Loaded) return;
            if (!Districts.ContainsKey(key)) Districts[key] = zone; // found by play though missed by the scan
            if (!Reclaimed.Add(key)) return;
            Contracts.OnReclaimed(w, key);

            if (Reclaimed.Count == 1) Announce(w, "first", Loc.Get("attritionMilestoneFirst", "Your first district is reclaimed. The county is a little smaller tonight."));
            foreach (int pct in new[] { 10, 25, 50, 75, 90 })
                if (Percent >= pct) Announce(w, "pct" + pct, Loc.Format("attritionMilestonePct", "{0}% of the county reclaimed.", pct));
            var mil = Districts.Where(d => d.Value == Zone.Military).Select(d => d.Key).ToList();
            if (mil.Count > 0 && mil.All(Reclaimed.Contains))
                Announce(w, "military", Loc.Get("attritionMilestoneMilitary", "Every military site is reclaimed. The army's war is over; yours almost is."));
            if (Percent >= Settings.GoalPercent)
                Announce(w, "won", Loc.Format("attritionMilestoneWon", "The county is reclaimed. Day {0}, {1} zombies put down. Type atgoal for the full record.",
                    GameUtils.WorldTimeToDays(w.worldTime), ZombiesKilled));
            Save();
            CostumeRewards.OnReclaimed(w, key, zone);
        }

        private static void Announce(World w, string id, string text)
        {
            if (!Milestones.Add(id)) return;
            foreach (EntityPlayer p in w.GetPlayers()) GameManager.ShowTooltipMP(p, text, "quest_master_complete");
            Log.Out("[Attrition] Milestone: " + text);
            if (id == "won")
            {
                string record = string.Join("\n", Report(w));
                foreach (EntityPlayer p in w.GetPlayers())
                    if (p is EntityPlayerLocal lp && lp.PlayerUI?.xui != null)
                        XUiC_MessageBoxWindowGroup.ShowOk(lp.PlayerUI.xui, Loc.Get("attritionRecordTitle", "The county is reclaimed"), record, "", null, false, true);
            }
        }

        public static IEnumerable<string> Report(World w)
        {
            yield return $"County: {Reclaimed.Count} of {Total} districts reclaimed ({Percent:0.0}%), goal {Settings.GoalPercent:0}%";
            foreach (var g in Districts.GroupBy(d => d.Value).OrderBy(g => g.Key))
                yield return $"  {Loc.ZoneName(g.Key),-24} {g.Count(d => Reclaimed.Contains(d.Key))}/{g.Count()}";
            yield return $"Day {GameUtils.WorldTimeToDays(w.worldTime)}. Zombies put down: {ZombiesKilled}. Drawn by blood moons: {BloodMoonDrawn}.";
            yield return "Milestones: " + (Milestones.Count == 0 ? "none yet" : string.Join(", ", Milestones));
        }

        public static void Save()
        {
            if (file == null) return;
            try
            {
                var root = new XElement("AttritionWorld",
                    new XElement("Stats",
                        new XAttribute("zombiesKilled", ZombiesKilled),
                        new XAttribute("bloodMoonDrawn", BloodMoonDrawn)),
                    new XElement("Milestones", string.Join(",", Milestones)),
                    Regrowth.Save(),
                    Contracts.Save(),
                    Revenants.Save(),
                    SharedMap.Save(),
                    Loaded ? Hive.Save() : hive,
                    Loaded && Bosses.All.Count > 0 ? Bosses.Save() : bosses,
                    Reinforcements.Save(),
                    Provoked.Save(),
                    new XElement("Districts", Districts.Select(d =>
                        new XElement("D", new XAttribute("k", d.Key), new XAttribute("z", (int)d.Value),
                            Reclaimed.Contains(d.Key) ? new XAttribute("r", 1) : null))));
                SafeFile.Save(root, file);
            }
            catch (Exception e) { Log.Warning("[Attrition] Could not save " + file + ": " + e.Message); }
        }

        /// <summary>The server is closing, or its host is leaving: what has happened since the last save.</summary>
        public static void OnWorldShuttingDown(ref ModEvents.SWorldShuttingDownData _d)
        {
            if (!Loaded || !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            Save();
            CostumeProgress.Save();
            Log.Out("[Attrition] World saved");
        }

        private static void Load()
        {
            if (!SafeFile.Exists(file)) return;
            try
            {
                XElement root = SafeFile.Load(file);
                XElement st = root.Element("Stats");
                if (st != null)
                {
                    ZombiesKilled = (int?)st.Attribute("zombiesKilled") ?? 0;
                    BloodMoonDrawn = (int?)st.Attribute("bloodMoonDrawn") ?? 0;
                }
                Regrowth.Load(root.Element("Regrow"));
                Contracts.Load(root.Element("Contracts"));
                Revenants.Load(root.Element("Revenants"));
                SharedMap.Load(root.Element("Map"));
                hive = root.Element("Hive");
                bosses = root.Element("Bosses");
                Reinforcements.Load(root.Element("Reinforcements"));
                Provoked.Load(root.Element("Provoked"));
                foreach (string m in ((string)root.Element("Milestones") ?? "").Split(','))
                    if (m.Length > 0) Milestones.Add(m);
                foreach (XElement d in root.Element("Districts")?.Elements("D") ?? Enumerable.Empty<XElement>())
                {
                    long k = (long)d.Attribute("k");
                    Districts[k] = (Zone)(int)d.Attribute("z");
                    if (d.Attribute("r") != null) Reclaimed.Add(k);
                }
            }
            catch (Exception e) { Log.Warning("[Attrition] Could not read " + file + ": " + e.Message); }
        }
    }

    /// <summary>Console: atgoal. Progress toward reclaiming the county.</summary>
    public class ConsoleCmdAtGoal : ConsoleCmdAbstract
    {
        public override string[] getCommands() => new[] { "atgoal" };
        public override string getDescription() => "Attrition: progress toward reclaiming the county, milestones and world statistics";

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            World w = GameManager.Instance?.World;
            var c = SingletonMonoBehaviour<SdtdConsole>.Instance;
            if (w == null || !Registry.Loaded) { c.Output("No world loaded."); return; }
            foreach (string line in Registry.Report(w)) c.Output(line);
        }
    }
}
