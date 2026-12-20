using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>What a client knows about one nearby area.</summary>
    public struct AreaInfo
    {
        public long Key;
        public float X, Z;      // area centre
        public Zone Zone;
        public int Remaining;
        public bool Reclaimed;
    }

    /// <summary>
    /// Client-side copy of the population around the local player, fed by the server every few
    /// seconds (directly on a host, by NetPackageAttritionAreas for remote clients). The population
    /// map, entry hints and trader goodwill read from here, so they work in multiplayer too.
    /// </summary>
    public static class AreaCache
    {
        public static readonly Dictionary<long, AreaInfo> Areas = new Dictionary<long, AreaInfo>();
        /// <summary>Districts on the map everyone shares (SharedMap): marked wherever you are.</summary>
        public static readonly HashSet<long> Shared = new HashSet<long>();
        public static float Updated = -1f;
        public static int CountyReclaimed, CountyTotal;

        public static void Set(List<AreaInfo> list)
        {
            foreach (AreaInfo a in list) Areas[a.Key] = a;
            Updated = Time.time;
        }

        public static bool TryGet(Vector3 pos, out AreaInfo info) => Areas.TryGetValue(Population.KeyAt(pos), out info);

        public static int ReclaimedNear(Vector3 pos, float radius)
        {
            int n = 0;
            foreach (AreaInfo a in Areas.Values)
                if (a.Reclaimed && new Vector2(a.X - pos.x, a.Z - pos.z).magnitude <= radius) n++;
            return n;
        }

        public static void Clear() { Areas.Clear(); Shared.Clear(); Updated = -1f; CountyReclaimed = CountyTotal = 0; }
    }

    /// <summary>Server: every 5 seconds, send each player the districts around them.</summary>
    public static class AreaSync
    {
        private static float timer;
        private static bool warned;

        public static void Tick(World w, float dt)
        {
            timer += dt;
            if (timer < 5f) return;
            timer = 0f;
            foreach (EntityPlayer p in w.GetPlayers())
            {
                List<AreaInfo> list;
                try { list = Build(w, p.position, Settings.SyncRadius); }
                catch (System.Exception e)
                {
                    // One player's surroundings must not cost the others their map.
                    if (!warned) { warned = true; Log.Warning($"[Attrition] Map: could not count the districts around {p.EntityName}: {e}"); }
                    continue;
                }
                SharedMap.Saw(p.position, list);
                int rec = Registry.Reclaimed.Count, tot = Registry.Total;
                if (p is EntityPlayerLocal) { AreaCache.Set(list); AreaCache.CountyReclaimed = rec; AreaCache.CountyTotal = tot; }
                else SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(
                    NetPackageManager.GetPackage<NetPackageAttritionAreas>().Setup(list, rec, tot), _onlyClientsAttachedToAnEntity: false, p.entityId);
            }
            SharedMap.Send(w);
        }

        public static List<AreaInfo> Build(World w, Vector3 pos, float radius)
        {
            var list = new List<AreaInfo>();
            foreach (ChunkAreaBiomeSpawnData sd in Population.AreasNear(w, pos, radius))
            {
                Zone z = Population.ZoneOf(w, sd);
                if (!Census.Reclaimable(z)) continue;
                Population.EnsureInit(w, sd);
                Vector3 c = Population.Center(sd);
                list.Add(new AreaInfo
                {
                    Key = Population.KeyOf(sd), X = c.x, Z = c.z, Zone = z,
                    Remaining = Population.Remaining(w, sd),
                    Reclaimed = Population.HasFlag(sd, Population.ReclaimedKey),
                });
            }
            return list;
        }
    }

    [Preserve]
    public class NetPackageAttritionAreas : NetPackage
    {
        private List<AreaInfo> areas = new List<AreaInfo>();
        private int reclaimed, total;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionAreas Setup(List<AreaInfo> list, int countyReclaimed, int countyTotal)
        {
            areas = list;
            reclaimed = countyReclaimed;
            total = countyTotal;
            return this;
        }

        public override void read(PooledBinaryReader br)
        {
            reclaimed = br.ReadInt32();
            total = br.ReadInt32();
            areas = ReadAreas(br);
        }

        public static List<AreaInfo> ReadAreas(PooledBinaryReader br)
        {
            int n = br.ReadInt32();
            var areas = new List<AreaInfo>(n);
            for (int i = 0; i < n; i++)
            {
                areas.Add(new AreaInfo
                {
                    Key = br.ReadInt64(), X = br.ReadSingle(), Z = br.ReadSingle(),
                    Zone = (Zone)br.ReadByte(), Remaining = br.ReadUInt16(), Reclaimed = br.ReadBoolean(),
                });
            }
            return areas;
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            System.IO.BinaryWriter w = bw;
            w.Write((int)reclaimed);
            w.Write((int)total);
            WriteAreas(w, areas);
        }

        public static void WriteAreas(System.IO.BinaryWriter w, List<AreaInfo> areas)
        {
            w.Write((int)areas.Count);
            foreach (AreaInfo a in areas)
            {
                w.Write((long)a.Key); w.Write((float)a.X); w.Write((float)a.Z);
                w.Write((byte)a.Zone); w.Write((ushort)Mathf.Clamp(a.Remaining, 0, 65535)); w.Write((bool)a.Reclaimed);
            }
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world == null) return;
            AreaCache.Set(areas);
            AreaCache.CountyReclaimed = reclaimed;
            AreaCache.CountyTotal = total;
        }
    }
}
