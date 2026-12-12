using System;
using System.Collections.Generic;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// The world's zombie population, read from and written to the engine's own per-area records
    /// (ChunkAreaBiomeSpawnData, one per 80x80 m area, saved with the chunk).
    ///
    /// For each spawn line of an area: maxCount = zombies that still exist there (alive or waiting
    /// to spawn), count = how many are spawned right now. Killing one lowers maxCount for good.
    /// Server side only.
    /// </summary>
    public static class Population
    {
        /// <summary>Pseudo entries stored next to the spawn lines, so they are saved with the chunk.</summary>
        public static readonly int ReclaimedKey = "attrition.reclaimed".GetHashCode();
        public static readonly int StreetsClearKey = "attrition.streetsclear".GetHashCode();
        public static readonly int PackedTownsKey = "attrition.packedtowns".GetHashCode();
        public static readonly int PackedTowns2Key = "attrition.packedtowns2".GetHashCode();

        /// <summary>
        /// Raises of town maxcounts made after worlds were already played, oldest first: each step's flag and
        /// the maxcount each line had before it. An area visited before a raise is topped up once, from the
        /// oldest raise it missed to today's counts, in proportion to what's left of it, so kills still count:
        /// an untouched town gets the whole raise and a cleared one stays clear.
        /// </summary>
        private static readonly (int key, Dictionary<int, int> from)[] raises =
        {
            (PackedTownsKey, new Dictionary<int, int>
            {
                { "lhCity".GetHashCode(), 40 }, { "lhTown".GetHashCode(), 15 }, { "lhSuburb".GetHashCode(), 8 },
                { "lhCountry".GetHashCode(), 10 }, { "lhRural".GetHashCode(), 2 },
            }),
            (PackedTowns2Key, new Dictionary<int, int>
            {
                { "lhCity".GetHashCode(), 60 }, { "lhTown".GetHashCode(), 30 }, { "lhSuburb".GetHashCode(), 20 },
                { "lhCountry".GetHashCode(), 20 }, { "lhRural".GetHashCode(), 3 }, { "lhWild".GetHashCode(), 1 },
            }),
        };

        private static readonly List<PrefabInstance> pis = new List<PrefabInstance>();

        private static readonly Dictionary<string, bool> zombieGroup = new Dictionary<string, bool>();
        private static readonly FastTags<TagGroup.Global> zombieTag = FastTags<TagGroup.Global>.Parse("zombie");
        private static readonly FastTags<TagGroup.Global> animalTag = FastTags<TagGroup.Global>.Parse("animal");

        /// <summary>
        /// A spawn line Attrition manages: its group's first entry (vanilla's own rule in IsEnemyGroup) is
        /// a zombie and not an animal. Vanilla's IsEnemyGroup only asks "enemy", which also takes in snakes,
        /// boars, wolves, coyotes, lions, bears, zombie dogs and vultures, and that put them in street
        /// groups, noise call-ins and migrations. Animal lines are left to the game's own spawner, as
        /// spawning.xml intends.
        /// </summary>
        public static bool IsZombieGroup(string name)
        {
            if (name == null) return false;
            if (zombieGroup.TryGetValue(name, out bool yes)) return yes;
            yes = false;
            if (EntityGroups.list.TryGetValue(name, out List<SEntityClassAndProb> list))
                foreach (SEntityClassAndProb e in list)
                {
                    if (e.entityClassId == SEntityClassAndProb.cIdNone) continue;
                    yes = EntityClass.list.TryGetValue(e.entityClassId, out EntityClass ec) &&
                          ec.Tags.Test_AnySet(zombieTag) && !ec.Tags.Test_AnySet(animalTag);
                    break;
                }
            zombieGroup[name] = yes;
            return yes;
        }

        public static void ClearCache() => zombieGroup.Clear();

        public static BiomeSpawnEntityGroupList GroupsFor(World w, ChunkAreaBiomeSpawnData sd)
        {
            BiomeDefinition biome = w?.Biomes.GetBiome(sd.biomeId);
            return biome == null ? null : BiomeSpawningClass.list[biome.m_sBiomeName];
        }

        /// <summary>Stable key of the 80 m area that contains a world position (area master chunk).</summary>
        public static long KeyAt(Vector3 pos)
        {
            Vector3i m = Chunk.ToAreaMasterChunkPos(World.worldToBlockPos(pos));
            return Key(m.x, m.z);
        }

        public static long Key(int masterChunkX, int masterChunkZ) => ((long)masterChunkX << 32) ^ (uint)masterChunkZ;

        public static long KeyOf(ChunkAreaBiomeSpawnData sd) => Key(sd.chunk.X, sd.chunk.Z);

        /// <summary>POI tags of an area (plus the virtual "military" tag), by area master chunk. Same box as vanilla.</summary>
        public static FastTags<TagGroup.Poi> TagsForArea(World w, int masterChunkX, int masterChunkZ)
        {
            FastTags<TagGroup.Poi> tags = FastTags<TagGroup.Poi>.none;
            bool military = false;
            int x = masterChunkX * 16, z = masterChunkZ * 16;
            pis.Clear();
            w.GetPOIsAtXZ(x + 16, x + 80 - 16, z + 16, z + 80 - 16, pis);
            foreach (PrefabInstance pi in pis)
            {
                if (pi.prefab == null) continue;
                tags |= pi.prefab.Tags;
                if (Zones.IsMilitary(pi.prefab)) military = true;
            }
            pis.Clear();
            if (military) tags |= Zones.MilitaryTag;
            return tags;
        }

        /// <summary>Work out the area's POI tags (plus "military") and which spawn lines apply. Same rule as vanilla.</summary>
        public static void EnsureTags(World w, ChunkAreaBiomeSpawnData sd)
        {
            if (sd == null || sd.checkedPOITags || sd.chunk == null) return;
            BiomeSpawnEntityGroupList groups = GroupsFor(w, sd);
            if (groups == null) return;

            FastTags<TagGroup.Poi> tags = TagsForArea(w, sd.chunk.X, sd.chunk.Z);
            bool isEmpty = tags.IsEmpty;
            int flags = 0;
            for (int k = 0; k < groups.list.Count && k < 32; k++)
            {
                BiomeSpawnEntityGroupData g = groups.list[k];
                if ((g.POITags.IsEmpty || g.POITags.Test_AnySet(tags)) &&
                    (isEmpty || g.noPOITags.IsEmpty || !g.noPOITags.Test_AnySet(tags)))
                    flags |= 1 << k;
            }
            sd.poiTags = tags;
            sd.groupsEnabledFlags = flags;
            sd.checkedPOITags = true;
        }

        /// <summary>The starting population of an area's enemy lines (difficulty and density applied).</summary>
        public static int Initial(World w, ChunkAreaBiomeSpawnData sd)
        {
            BiomeSpawnEntityGroupList groups = GroupsFor(w, sd);
            if (groups == null) return 0;
            int n = 0;
            for (int k = 0; k < groups.list.Count && k < 32; k++)
            {
                BiomeSpawnEntityGroupData g = groups.list[k];
                if ((sd.groupsEnabledFlags & (1 << k)) != 0 && IsZombieGroup(g.entityGroupName))
                    n += Density(EntitySpawner.ModifySpawnCountByGameDifficulty(g.maxCount));
            }
            return n;
        }

        /// <summary>Give an area its starting population if it has never been visited (same as its first spawn would).</summary>
        public static void EnsureInit(World w, ChunkAreaBiomeSpawnData sd)
        {
            EnsureTags(w, sd);
            BiomeSpawnEntityGroupList groups = GroupsFor(w, sd);
            if (groups == null) return;
            Dictionary<int, int> raisedFrom = null; // the oldest raise this area missed
            foreach (var r in raises)
                if (!HasFlag(sd, r.key)) { raisedFrom = r.from; break; }
            bool topUp = raisedFrom != null && !(Settings.ReclaimedSafe && HasFlag(sd, ReclaimedKey));
            bool changed = false;
            for (int k = 0; k < groups.list.Count && k < 32; k++)
            {
                BiomeSpawnEntityGroupData g = groups.list[k];
                if ((sd.groupsEnabledFlags & (1 << k)) == 0 || !IsZombieGroup(g.entityGroupName)) continue;
                if (sd.entitesSpawned.TryGetValue(g.idHash, out ChunkAreaBiomeSpawnData.CountsAndTime v))
                {
                    if (topUp && raisedFrom.TryGetValue(g.idHash, out int old) && g.maxCount > old)
                    {
                        int was = Density(EntitySpawner.ModifySpawnCountByGameDifficulty(old));
                        int now = Density(EntitySpawner.ModifySpawnCountByGameDifficulty(g.maxCount));
                        int add = was <= 0 ? 0 : Mathf.RoundToInt((now - was) * Mathf.Clamp01((float)v.maxCount / was));
                        if (add > 0)
                        {
                            v.maxCount = Math.Min(255, v.maxCount + add);
                            sd.entitesSpawned[g.idHash] = v;
                            changed = true;
                            if (Settings.Debug) Log.Out($"[Attrition] Packed towns: area {sd.area.x},{sd.area.y} line {g.entityGroupName} +{add} (now {v.maxCount} left)");
                        }
                    }
                    continue;
                }
                sd.ResetRespawn(g.idHash, w, EntitySpawner.ModifySpawnCountByGameDifficulty(g.maxCount)); // density applied in Patch_Density
            }
            foreach (var r in raises)
                if (!HasFlag(sd, r.key)) { SetFlag(sd, r.key); changed = true; }
            if (changed) sd.chunk.isModified = true;
        }

        /// <summary>Applies the difficulty preset's density multiplier to a starting count.</summary>
        public static int Density(int count) =>
            Mathf.Clamp(Mathf.RoundToInt(count * Settings.DensityMultiplier), 0, 255);

        private static IEnumerable<KeyValuePair<int, ChunkAreaBiomeSpawnData.CountsAndTime>> EnemyEntries(World w, ChunkAreaBiomeSpawnData sd)
        {
            BiomeSpawnEntityGroupList groups = GroupsFor(w, sd);
            if (groups == null) yield break;
            foreach (var kv in sd.entitesSpawned)
            {
                BiomeSpawnEntityGroupData g = groups.Find(kv.Key);
                if (g != null && IsZombieGroup(g.entityGroupName)) yield return kv;
            }
        }

        /// <summary>The area's enemy spawn lines (a copy, so the caller may change counts).</summary>
        public static List<KeyValuePair<int, ChunkAreaBiomeSpawnData.CountsAndTime>> Lines(World w, ChunkAreaBiomeSpawnData sd) =>
            new List<KeyValuePair<int, ChunkAreaBiomeSpawnData.CountsAndTime>>(EnemyEntries(w, sd));

        /// <summary>Zombies that still exist in the area (alive now or waiting to spawn).</summary>
        public static int Remaining(World w, ChunkAreaBiomeSpawnData sd)
        {
            int n = 0;
            foreach (var kv in EnemyEntries(w, sd)) n += kv.Value.maxCount;
            return n;
        }

        /// <summary>Zombies of the area that are not currently in the world, so they can be drawn elsewhere.</summary>
        public static int Available(World w, ChunkAreaBiomeSpawnData sd)
        {
            int n = 0;
            foreach (var kv in EnemyEntries(w, sd)) n += Math.Max(0, kv.Value.maxCount - kv.Value.count);
            return n;
        }

        /// <summary>Remove one unspawned zombie from the area (it is now somewhere else). False if none.</summary>
        public static bool Take(World w, ChunkAreaBiomeSpawnData sd)
        {
            foreach (var kv in EnemyEntries(w, sd))
            {
                if (kv.Value.maxCount - kv.Value.count > 0)
                {
                    sd.DecMaxCount(kv.Key);
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Book one of the area's unspawned zombies as spawned (as vanilla does before it spawns one) and
        /// say which line it belongs to. The entity must then be tagged with that line as its biome source,
        /// so killing it lowers the count for good and despawning it puts it back. False if none is left.
        /// </summary>
        public static bool Reserve(World w, ChunkAreaBiomeSpawnData sd, out int idHash, out string groupName)
        {
            idHash = 0; groupName = null;
            BiomeSpawnEntityGroupList groups = GroupsFor(w, sd);
            if (groups == null) return false;
            foreach (var kv in EnemyEntries(w, sd))
            {
                if (kv.Value.maxCount - kv.Value.count <= 0) continue;
                idHash = kv.Key;
                groupName = groups.Find(kv.Key)?.entityGroupName;
                if (groupName == null) continue;
                sd.IncCount(idHash);
                return true;
            }
            return false;
        }

        /// <summary>True if one of the area's enemy lines may put another zombie on the streets now (vanilla CanSpawn, with the day/night share).</summary>
        public static bool CanSpawnAny(World w, ChunkAreaBiomeSpawnData sd)
        {
            foreach (var kv in EnemyEntries(w, sd))
                if (sd.CanSpawn(kv.Key)) return true;
            return false;
        }

        /// <summary>As Reserve, but only from a line that may spawn now (respects the day/night and weather street share).</summary>
        public static bool ReserveSpawnable(World w, ChunkAreaBiomeSpawnData sd, out int idHash, out string groupName)
        {
            idHash = 0; groupName = null;
            BiomeSpawnEntityGroupList groups = GroupsFor(w, sd);
            if (groups == null) return false;
            foreach (var kv in EnemyEntries(w, sd))
            {
                if (!sd.CanSpawn(kv.Key)) continue;
                idHash = kv.Key;
                groupName = groups.Find(kv.Key)?.entityGroupName;
                if (groupName == null) continue;
                sd.IncCount(idHash);
                return true;
            }
            return false;
        }

        /// <summary>Add one zombie to the area's first enemy line (it migrated in). False if the area has none.</summary>
        public static bool Give(World w, ChunkAreaBiomeSpawnData sd)
        {
            if (Settings.ReclaimedSafe && HasFlag(sd, ReclaimedKey)) return false; // reclaimed ground stays clear
            EnsureInit(w, sd);
            foreach (var kv in EnemyEntries(w, sd))
            {
                var v = kv.Value;
                if (v.maxCount >= 255) continue;
                v.maxCount++;
                sd.entitesSpawned[kv.Key] = v;
                sd.chunk.isModified = true;
                return true;
            }
            return false;
        }

        /// <summary>
        /// A spawned zombie walked into this area: add it to an enemy line here, already booked as
        /// spawned (maxCount and count both go up), and say which line. False if the area can't take it.
        /// </summary>
        public static bool Arrive(World w, ChunkAreaBiomeSpawnData sd, out int idHash)
        {
            idHash = 0;
            if (Settings.ReclaimedSafe && HasFlag(sd, ReclaimedKey)) return false;
            EnsureInit(w, sd);
            foreach (var kv in EnemyEntries(w, sd))
            {
                var v = kv.Value;
                if (v.maxCount >= 255) continue;
                v.maxCount++;
                v.count = Math.Min(v.count + 1, v.maxCount);
                sd.entitesSpawned[kv.Key] = v;
                sd.chunk.isModified = true;
                idHash = kv.Key;
                return true;
            }
            return false;
        }

        /// <summary>Debug: set the area's remaining population to n (first enemy line gets all of it).</summary>
        public static void SetRemaining(World w, ChunkAreaBiomeSpawnData sd, int n)
        {
            bool first = true;
            foreach (var kv in new List<KeyValuePair<int, ChunkAreaBiomeSpawnData.CountsAndTime>>(EnemyEntries(w, sd)))
            {
                var v = kv.Value;
                v.maxCount = first ? Mathf.Clamp(n, v.count, 255) : v.count;
                first = false;
                sd.entitesSpawned[kv.Key] = v;
            }
            sd.chunk.isModified = true;
        }

        public static bool HasFlag(ChunkAreaBiomeSpawnData sd, int key) => sd.entitesSpawned.ContainsKey(key);

        public static void SetFlag(ChunkAreaBiomeSpawnData sd, int key)
        {
            sd.entitesSpawned[key] = new ChunkAreaBiomeSpawnData.CountsAndTime(1, 0, 0);
            sd.chunk.isModified = true;
        }

        public static ChunkAreaBiomeSpawnData AreaAt(World w, Vector3 pos)
        {
            Vector3i m = Chunk.ToAreaMasterChunkPos(World.worldToBlockPos(pos));
            return (w.GetChunkSync(m.x, m.z) as Chunk)?.GetChunkBiomeSpawnData();
        }

        public static Vector3 Center(ChunkAreaBiomeSpawnData sd) =>
            new Vector3(sd.area.x + 40f, 0f, sd.area.y + 40f);

        /// <summary>Loaded areas whose centre is within radius of pos, nearest first.</summary>
        public static List<ChunkAreaBiomeSpawnData> AreasNear(World w, Vector3 pos, float radius)
        {
            var result = new List<(float, ChunkAreaBiomeSpawnData)>();
            int minX = World.toChunkXZ(Mathf.FloorToInt(pos.x - radius)) / 5 * 5 - 5;
            int maxX = World.toChunkXZ(Mathf.FloorToInt(pos.x + radius)) / 5 * 5 + 5;
            int minZ = World.toChunkXZ(Mathf.FloorToInt(pos.z - radius)) / 5 * 5 - 5;
            int maxZ = World.toChunkXZ(Mathf.FloorToInt(pos.z + radius)) / 5 * 5 + 5;
            for (int cx = minX; cx <= maxX; cx += 5)
            {
                for (int cz = minZ; cz <= maxZ; cz += 5)
                {
                    ChunkAreaBiomeSpawnData sd = (w.GetChunkSync(cx, cz) as Chunk)?.GetChunkBiomeSpawnData();
                    if (sd == null) continue;
                    Vector3 c = Center(sd);
                    float d = new Vector2(c.x - pos.x, c.z - pos.z).magnitude;
                    if (d <= radius) result.Add((d, sd));
                }
            }
            result.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            var list = new List<ChunkAreaBiomeSpawnData>(result.Count);
            foreach (var r in result) list.Add(r.Item2);
            return list;
        }

        public static Zone ZoneOf(World w, ChunkAreaBiomeSpawnData sd)
        {
            EnsureTags(w, sd);
            return Zones.ClassifyTags(sd.poiTags);
        }
    }
}
