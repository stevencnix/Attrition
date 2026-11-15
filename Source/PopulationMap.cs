using System.Collections.Generic;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// The population map and entry hints, for the local player on a game they host (single player
    /// or listen server). Area data lives on the server, so remote multiplayer clients don't see it yet.
    /// Markers appear as you scout (areas within scoutRadius) and update as districts thin out:
    /// red skull = dense, orange skull = moderate, green house = reclaimed.
    /// </summary>
    public static class PopulationMap
    {
        private class Mark { public string Cls; public NavObject Nav; }

        private static readonly Dictionary<long, Mark> marks = new Dictionary<long, Mark>();
        private static readonly Dictionary<long, float> hinted = new Dictionary<long, float>();
        private static float timer;
        private static long lastArea = long.MinValue;
        private static World lastWorld;

        public static void Tick(World w, float dt)
        {
            if (!Settings.Census || !Settings.PopulationMap) return;
            EntityPlayerLocal p = w.GetPrimaryPlayer();
            if (p == null || !p.Spawned) return;
            if (w != lastWorld) { marks.Clear(); hinted.Clear(); lastWorld = w; lastArea = long.MinValue; }

            EntryHint(w, p);

            timer += dt;
            if (timer < 5f) return;
            timer = 0f;

            foreach (ChunkAreaBiomeSpawnData sd in Population.AreasNear(w, p.position, Settings.ScoutRadius))
            {
                Zone z = Population.ZoneOf(w, sd);
                if (!Census.Reclaimable(z)) continue;
                Population.EnsureInit(w, sd);
                string cls = ClassFor(w, sd);
                long key = sd.chunk.Key;
                marks.TryGetValue(key, out Mark m);
                if (m != null && m.Cls == cls) continue;
                if (m?.Nav != null) NavObjectManager.Instance.UnRegisterNavObject(m.Nav);
                if (cls == null) { marks.Remove(key); continue; }
                Vector3 c = Population.Center(sd);
                c.y = p.position.y;
                NavObject nav = NavObjectManager.Instance.RegisterNavObject(cls, c, "", hiddenOnCompass: true);
                if (nav != null) nav.name = Loc.ZoneName(z);
                marks[key] = new Mark { Cls = cls, Nav = nav };
            }
        }

        private static string ClassFor(World w, ChunkAreaBiomeSpawnData sd)
        {
            if (Population.HasFlag(sd, Population.ReclaimedKey)) return "attrition_reclaimed";
            int left = Population.Remaining(w, sd);
            if (left >= Settings.DenseThreshold) return "attrition_dense";
            if (left >= Settings.ModerateThreshold) return "attrition_moderate";
            return null;
        }

        /// <summary>A toolbelt hint when you walk into a reclaimed or heavily populated district (once per 10 minutes each).</summary>
        private static void EntryHint(World w, EntityPlayerLocal p)
        {
            ChunkAreaBiomeSpawnData sd = Population.AreaAt(w, p.position);
            if (sd == null) return;
            long key = sd.chunk.Key;
            if (key == lastArea) return;
            lastArea = key;
            if (hinted.TryGetValue(key, out float t) && Time.time - t < 600f) return;

            Zone z = Population.ZoneOf(w, sd);
            if (!Census.Reclaimable(z)) return;
            string text = null;
            if (Population.HasFlag(sd, Population.ReclaimedKey))
                text = Loc.Format("attritionEnterReclaimed", "Reclaimed district: {0}. It's quiet here.", Loc.ZoneName(z));
            else
            {
                Population.EnsureInit(w, sd);
                int left = Population.Remaining(w, sd);
                if (left >= Settings.DenseThreshold)
                    text = Loc.Format("attritionEnterDense", "{0}: heavy presence. About {1} of them in these streets.", Loc.ZoneName(z), left);
            }
            if (text == null) return;
            hinted[key] = Time.time;
            GameManager.ShowTooltip(p, text);
        }
    }
}
