using System.Collections.Generic;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Crowded districts hold a horde. Where the zombies left within HordeRadius of an area add up to
    /// HordeMinDistrict or more, that district keeps one horde on its streets: HordeShare of the
    /// population (HordeMin..HordeMax), gathered from the district's own zombies into the area where it
    /// forms. Nothing is created. Each member is booked on its area's spawn line exactly like a vanilla
    /// biome spawn, so killing it lowers the area's count for good and despawning it (you walked away)
    /// puts it back to form again when you return. The pack roams its area together and turns on a
    /// player together. Server side only.
    /// </summary>
    public static class Hordes
    {
        private class Horde
        {
            public ChunkAreaBiomeSpawnData Area;
            public long Key;
            public Vector3 Home, Roam;
            public int Pending;
            public float NextRoam;
            public readonly List<int> Members = new List<int>();
        }

        private const float FormDistance = 75f; // a horde forms only this close to a player (biome zombies despawn beyond ~80 m)
        private static readonly Dictionary<long, Horde> active = new Dictionary<long, Horde>();
        private static readonly Dictionary<long, float> cooldown = new Dictionary<long, float>();
        private static readonly List<long> gone = new List<long>();
        private static float formTimer, steerTimer, noticeUntil;
        private static int lastClassId = -1;

        public static void Tick(World w, float dt)
        {
            if (!Settings.Hordes || w == null) return;
            bool bloodMoon = w.aiDirector?.BloodMoonComponent != null && w.aiDirector.BloodMoonComponent.BloodMoonActive;

            foreach (Horde h in active.Values)
                for (int i = 0; i < 2 && h.Pending > 0; i++) SpawnOne(w, h); // a couple per frame, no hitch

            steerTimer += dt;
            if (steerTimer >= 3f) { steerTimer = 0f; Steer(w); }

            formTimer += dt;
            if (formTimer >= 5f && !bloodMoon)
            {
                formTimer = 0f;
                TryForm(w);
            }
        }

        private static void TryForm(World w)
        {
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (p == null || !p.Spawned || p.IsDead()) continue;
                foreach (ChunkAreaBiomeSpawnData sd in Population.AreasNear(w, p.position, 110f))
                {
                    if (sd?.chunk == null) continue;
                    long key = Population.KeyOf(sd);
                    if (active.ContainsKey(key) || cooldown.TryGetValue(key, out float until) && Time.time < until) continue;
                    if (Population.HasFlag(sd, Population.ReclaimedKey)) continue;
                    Vector3 home = Population.Center(sd);
                    if (HordeNear(home)) continue; // one horde per district

                    Population.EnsureInit(w, sd);
                    int district = District(w, home);
                    if (district < Settings.HordeMinDistrict) { cooldown[key] = Time.time + 30f; continue; }

                    int size = Mathf.Clamp(Mathf.RoundToInt(district * Settings.HordeShare), Settings.HordeMin, Settings.HordeMax);
                    if (w.IsDaytime()) size = Mathf.RoundToInt(size * Settings.DayShare);
                    int headroom = GamePrefs.GetInt(EnumGamePrefs.MaxSpawnedZombies) - GameStats.GetInt(EnumGameStats.EnemyCount) - 4;
                    size = Mathf.Min(size, headroom);
                    if (size < 3) continue;

                    if (!SpawnPoint(w, sd, out Vector3 pos)) continue;
                    int have = Gather(w, sd, home, size);
                    if (have < 3) { cooldown[key] = Time.time + 60f; continue; }

                    var h = new Horde { Area = sd, Key = key, Home = home, Roam = pos, Pending = Mathf.Min(size, have), NextRoam = Time.time + 30f };
                    h.Home.y = pos.y;
                    active[key] = h;
                    if (Settings.Debug) Log.Out($"[Attrition] Horde of {h.Pending} forms in area {sd.area.x},{sd.area.y} (district holds {district})");
                    if (Time.time >= noticeUntil)
                    {
                        noticeUntil = Time.time + 600f;
                        GameManager.ShowTooltipMP(p, Loc.Get("attritionHordeHolds", "A horde holds these streets."));
                    }
                    return; // one new horde per round
                }
            }
        }

        private static bool HordeNear(Vector3 home)
        {
            float r2 = Settings.HordeRadius * Settings.HordeRadius;
            foreach (Horde h in active.Values)
                if (new Vector2(h.Home.x - home.x, h.Home.z - home.z).sqrMagnitude < r2) return true;
            return false;
        }

        /// <summary>Zombies left in the district: this area and every loaded area within HordeRadius (reclaimed ones excluded).</summary>
        private static int District(World w, Vector3 home)
        {
            int n = 0;
            foreach (ChunkAreaBiomeSpawnData sd in Population.AreasNear(w, home, Settings.HordeRadius))
            {
                if (Population.HasFlag(sd, Population.ReclaimedKey)) continue;
                Population.EnsureInit(w, sd);
                n += Population.Remaining(w, sd);
            }
            return n;
        }

        /// <summary>A spot in the area out of sight, 30 m or more from every player but close enough to stay loaded.</summary>
        private static bool SpawnPoint(World w, ChunkAreaBiomeSpawnData sd, out Vector3 pos)
        {
            for (int i = 0; i < 6; i++)
            {
                if (!w.GetRandomSpawnPositionInAreaMinMaxToPlayers(sd.area, 30, 0, true, out pos, out _)) continue;
                if (w.GetClosestPlayer(pos, FormDistance, false) != null) return true;
            }
            pos = Vector3.zero;
            return false;
        }

        /// <summary>
        /// Make sure the area has `want` unspawned zombies, drawing the rest from its neighbours (densest
        /// first). They move for good: the horde lives here now. Returns how many the area has.
        /// </summary>
        private static int Gather(World w, ChunkAreaBiomeSpawnData target, Vector3 home, int want)
        {
            int have = Population.Available(w, target);
            if (have >= want) return have;
            var sources = Population.AreasNear(w, home, Settings.HordeRadius);
            sources.Sort((a, b) => Population.Available(w, b).CompareTo(Population.Available(w, a)));
            foreach (ChunkAreaBiomeSpawnData src in sources)
            {
                if (src == target || Population.HasFlag(src, Population.ReclaimedKey)) continue;
                while (have < want && Population.Available(w, src) > 0 && Population.Take(w, src))
                {
                    if (!Population.Give(w, target)) { Population.Give(w, src); return have; }
                    have++;
                }
                if (have >= want) break;
            }
            return have;
        }

        private static void SpawnOne(World w, Horde h)
        {
            ChunkAreaBiomeSpawnData sd = h.Area;
            if (sd.chunk == null || !Population.Reserve(w, sd, out int idHash, out string group)) { h.Pending = 0; return; }
            h.Pending--;

            int initial = Settings.Evolution ? Population.Initial(w, sd) : 0;
            Evolution.Depletion = initial > 0 ? Mathf.Clamp01(1f - (float)Population.Remaining(w, sd) / initial) : 0f;
            int classId;
            try { classId = EntityGroups.GetRandomFromGroup(group, ref lastClassId); }
            finally { Evolution.Depletion = 0f; }
            if (classId == 0 || !EntityClass.list.ContainsKey(classId)) { sd.DecCount(idHash, false); return; }

            if (!w.GetRandomSpawnPositionMinMaxToPosition(h.Roam, 1, 6, 20, true, out Vector3 pos)) pos = h.Roam;
            Entity e = EntityFactory.CreateEntity(classId, pos, new Vector3(0f, Random.Range(0f, 360f), 0f));
            if (e == null) { sd.DecCount(idHash, false); return; }
            e.SetSpawnerSource(EnumSpawnerSource.Biome, sd.chunk.Key, idHash);
            w.SpawnEntityInWorld(e);
            h.Members.Add(e.entityId);
        }

        /// <summary>Keep each pack together: roam the home area as one, and all turn on whoever one of them is after.</summary>
        private static void Steer(World w)
        {
            gone.Clear();
            foreach (Horde h in active.Values)
            {
                EntityPlayer prey = null;
                Vector3 sum = Vector3.zero;
                int n = 0;
                for (int i = h.Members.Count - 1; i >= 0; i--)
                {
                    EntityAlive z = w.GetEntity(h.Members[i]) as EntityAlive;
                    if (z == null || z.IsDead() || z.IsDespawned) { h.Members.RemoveAt(i); continue; }
                    if (prey == null && z.GetAttackTarget() is EntityPlayer ep) prey = ep;
                    sum += z.position; n++;
                }
                if (n == 0)
                {
                    if (h.Pending <= 0) gone.Add(h.Key);
                    continue;
                }
                Vector3 pack = sum / n;

                if (prey != null)
                {
                    foreach (int id in h.Members)
                        if (w.GetEntity(id) is EntityAlive z && z.GetAttackTarget() == null)
                            z.SetInvestigatePosition(prey.position, 200, true);
                    h.NextRoam = Time.time + 20f;
                    continue;
                }

                if (Time.time >= h.NextRoam || (pack - h.Roam).sqrMagnitude < 36f)
                {
                    h.NextRoam = Time.time + Random.Range(45f, 75f);
                    Rect a = h.Area.area;
                    float x = Random.Range(a.xMin + 8f, a.xMax - 8f), zz = Random.Range(a.yMin + 8f, a.yMax - 8f);
                    h.Roam = new Vector3(x, w.GetHeight(Mathf.FloorToInt(x), Mathf.FloorToInt(zz)) + 1f, zz);
                }
                foreach (int id in h.Members)
                {
                    if (!(w.GetEntity(id) is EntityAlive z) || z.GetAttackTarget() != null) continue;
                    bool straggler = (z.position - pack).sqrMagnitude > 225f;
                    if (straggler || !z.HasInvestigatePosition)
                        z.SetInvestigatePosition((straggler ? pack : h.Roam) + new Vector3(Random.Range(-3f, 3f), 0f, Random.Range(-3f, 3f)), 1200, false);
                }
            }
            foreach (long key in gone)
            {
                active.Remove(key);
                cooldown[key] = Time.time + 120f; // the district's zombies regroup before a new horde forms
            }
        }

        /// <summary>A sound within radius of a pack: the whole horde goes to look, together.</summary>
        public static void Heard(Vector3 pos, float radius)
        {
            float r2 = radius * radius;
            foreach (Horde h in active.Values)
            {
                if ((h.Roam - pos).sqrMagnitude > r2 && (h.Home - pos).sqrMagnitude > r2) continue;
                h.Roam = pos;
                h.NextRoam = Time.time + 40f;
            }
        }

        public static void Reset() { active.Clear(); cooldown.Clear(); formTimer = steerTimer = noticeUntil = 0f; }
    }
}
