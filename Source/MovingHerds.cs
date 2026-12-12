using System.Collections.Generic;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Herds on the move. Every so often part of a crowded town near a player sets off for another town on
    /// the far side of that player, so the zombies of a place aren't always where you left them, and the way
    /// home can be cut off. Out of reach the herd travels as a count, one 80 m area at a time at a zombie's
    /// walking pace: it's taken from the area it leaves and given to the next, so it's saved with the world
    /// wherever it is and nothing is created. When it gets within reach of a player it comes out as one
    /// real group walking on toward its destination (Streets.SendHerd), and once there it stays and roams.
    /// Players within 300 m hear it set off. A herd whose area unloads simply stops where it is. Server side.
    /// </summary>
    public static class MovingHerds
    {
        private class Herd
        {
            public Vector3 Pos, Dest;
            public int Size;
            public float NextHop;
        }

        private const float HopEvery = 100f;   // s per 80 m area: about a zombie's shuffle
        private const float Reach = 140f;      // within this of a player it comes out as real zombies
        private static readonly List<Herd> herds = new List<Herd>();
        private static float nextForm = 300f, timer;

        public static void Tick(World w, float dt)
        {
            if (!Settings.MovingHerds || !Settings.Streets) return;
            timer += dt;
            if (timer < 5f) return;
            timer = 0f;
            if (w.aiDirector?.BloodMoonComponent != null && w.aiDirector.BloodMoonComponent.BloodMoonActive) return;

            float now = Time.time;
            if (now >= nextForm)
            {
                nextForm = now + Settings.MovingHerdsEveryMinutes * 60f * Random.Range(0.7f, 1.3f);
                if (herds.Count < Settings.MovingHerdsMax) TryForm(w);
            }
            for (int i = herds.Count - 1; i >= 0; i--)
                if (!Step(w, herds[i], now)) herds.RemoveAt(i);
        }

        private static bool Step(World w, Herd h, float now)
        {
            ChunkAreaBiomeSpawnData here = Population.AreaAt(w, h.Pos);
            if (here == null || h.Size <= 0) return false; // unloaded: it stays in that area's count

            // Near a player: out they come, walking on toward where they were going.
            EntityPlayer p = w.GetClosestPlayer(h.Pos, Reach, false);
            if (p != null)
            {
                Vector3 to = h.Dest - h.Pos;
                Vector3 target = to.magnitude > 180f ? h.Pos + to.normalized * 180f : h.Dest;
                int came = Streets.SendHerd(w, here, target, h.Size);
                h.Size -= came;
                if (Settings.Debug && came > 0) Log.Out($"[Attrition] Moving herd: {came} out at area {here.area.x},{here.area.y}, {h.Size} still on the way");
                return h.Size > 0 && came > 0 || h.Size > 0 && now < h.NextHop + HopEvery * 3f; // keep trying a while if the cap is full
            }
            if (now < h.NextHop) return true;
            h.NextHop = now + HopEvery;

            Vector3 d = h.Dest - h.Pos;
            d.y = 0f;
            if (d.magnitude < 40f) return false; // arrived: it's part of this town now
            Vector3 next = h.Pos + d.normalized * Mathf.Min(80f, d.magnitude);
            ChunkAreaBiomeSpawnData there = Population.AreaAt(w, next);
            if (there == null) return false;
            if (there != here)
            {
                int moved = 0;
                while (moved < h.Size && Population.Available(w, here) > 0 && Population.Take(w, here))
                {
                    if (!Population.Give(w, there)) { Population.Give(w, here); break; } // reclaimed ground: it turns aside and stops
                    moved++;
                }
                h.Size = moved;
                if (moved == 0) return false;
            }
            h.Pos = next;
            return true;
        }

        private static void TryForm(World w)
        {
            List<EntityPlayer> players = w.GetPlayers();
            if (players.Count == 0) return;
            EntityPlayer p = players[Random.Range(0, players.Count)];
            if (p == null || p.IsDead()) return;

            ChunkAreaBiomeSpawnData from = null, to = null;
            int best = 0;
            var towns = new List<ChunkAreaBiomeSpawnData>();
            foreach (ChunkAreaBiomeSpawnData sd in Population.AreasNear(w, p.position, 420f))
            {
                float dist = (Population.Center(sd) - new Vector3(p.position.x, 0f, p.position.z)).magnitude;
                if (dist < 160f) continue;
                if (Settings.ReclaimedSafe && Population.HasFlag(sd, Population.ReclaimedKey)) continue;
                Zone z = Population.ZoneOf(w, sd);
                if (!Zones.IsTown(z, sd.poiTags) || z == Zone.Military) continue;
                towns.Add(sd);
                Population.EnsureInit(w, sd);
                int avail = Population.Available(w, sd);
                if (avail >= Settings.MovingHerdsMinSize && avail > best) { best = avail; from = sd; }
            }
            if (from == null) return;
            Vector3 me = new Vector3(p.position.x, 0f, p.position.z);
            Vector3 away = (Population.Center(from) - me).normalized;
            var far = new List<ChunkAreaBiomeSpawnData>();
            foreach (ChunkAreaBiomeSpawnData sd in towns)
                if (Vector3.Dot((Population.Center(sd) - me).normalized, away) < -0.3f) far.Add(sd); // the far side of you
            if (far.Count == 0) return;
            to = far[Random.Range(0, far.Count)];

            int size = Mathf.Clamp(best / 2, Settings.MovingHerdsMinSize / 2, Settings.MovingHerdsMaxSize);
            herds.Add(new Herd { Pos = Population.Center(from), Dest = Population.Center(to), Size = size, NextHop = Time.time + HopEvery });
            string dir = Direction(Population.Center(from) - me);
            foreach (EntityPlayer q in players)
                if (q != null && (q.position - Population.Center(from)).magnitude < 300f + 80f)
                    GameManager.ShowTooltipMP(q, Loc.Format("attritionHerdMoving", "A herd is moving, off to the {0}: about {1} of them, heading across town.", dir, Round(size)));
            if (Settings.Debug) Log.Out($"[Attrition] Moving herd of {size} from area {from.area.x},{from.area.y} to {to.area.x},{to.area.y}");
        }

        private static int Round(int n) => n < 10 ? n : Mathf.RoundToInt(n / 5f) * 5;

        private static string Direction(Vector3 v)
        {
            float a = Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg; // 0 = north (+z), 90 = east (+x)
            string[] names = { "north", "northeast", "east", "southeast", "south", "southwest", "west", "northwest" };
            int i = Mathf.RoundToInt(((a % 360f) + 360f) % 360f / 45f) % 8;
            return Loc.Get("attritionDir_" + names[i], names[i]);
        }

        public static void Reset() { herds.Clear(); nextForm = 300f + Time.time; timer = 0f; }
    }
}
