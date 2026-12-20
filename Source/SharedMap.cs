using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// The map everyone on a server shares: each district anybody has walked near or glassed, and each
    /// building that has been cleared. The server keeps it with the world (Attrition_world.xml). A player
    /// asks for all of it on arriving (the client may not be ready for it any sooner) and is sent what
    /// changes after that, so leaving and coming back loses nothing.
    /// </summary>
    public static class SharedMap
    {
        private class Entry<T> { public T Value; public int Version; }

        private static readonly Dictionary<long, Entry<AreaInfo>> districts = new Dictionary<long, Entry<AreaInfo>>();
        private static readonly Dictionary<Vector3i, Entry<string>> buildings = new Dictionary<Vector3i, Entry<string>>();
        private static readonly Dictionary<int, int> sent = new Dictionary<int, int>(); // entity id -> version it has
        private static int version, saved;
        private static float nextSave;

        public static int Districts => districts.Count;
        public static int Buildings => buildings.Count;

        // ---- server ----

        /// <summary>A player on arriving (key = All), or one who has glassed a district.</summary>
        public const long All = long.MinValue;

        public static void Asked(World w, EntityPlayer p, long key)
        {
            if (!Settings.ShareMap) return;
            if (key == All) { sent[p.entityId] = 0; return; }
            foreach (AreaInfo a in AreaSync.Build(w, p.position, Settings.SyncRadius + 80f))
                if (a.Key == key) { Put(a); return; }
        }

        /// <summary>What the server just counted around a player: their surroundings join the map, and known districts are brought up to date.</summary>
        public static void Saw(Vector3 from, List<AreaInfo> near)
        {
            if (!Settings.ShareMap) return;
            foreach (AreaInfo a in near)
                if (districts.ContainsKey(a.Key) || new Vector2(a.X - from.x, a.Z - from.z).magnitude <= Settings.ScoutRadius) Put(a);
        }

        private static void Put(AreaInfo a)
        {
            if (districts.TryGetValue(a.Key, out var e))
            {
                if (e.Value.Remaining == a.Remaining && e.Value.Reclaimed == a.Reclaimed) return;
                e.Value = a;
                e.Version = ++version;
            }
            else districts[a.Key] = new Entry<AreaInfo> { Value = a, Version = ++version };
        }

        public static void Cleared(Vector3i pos, string prefab)
        {
            if (Settings.ShareMap && !buildings.ContainsKey(pos)) buildings[pos] = new Entry<string> { Value = prefab, Version = ++version };
        }

        /// <summary>Send everyone who has asked what they don't have yet.</summary>
        public static void Send(World w)
        {
            if (!Settings.ShareMap) return;
            if (version != saved && Registry.Loaded && Time.time > nextSave)
            {
                saved = version;
                nextSave = Time.time + 120f;
                Registry.Save();
            }
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (!sent.TryGetValue(p.entityId, out int has) || has >= version) continue;
                var d = districts.Values.Where(e => e.Version > has).Select(e => e.Value).ToList();
                var b = buildings.Where(e => e.Value.Version > has).Select(e => new KeyValuePair<Vector3i, string>(e.Key, e.Value.Value)).ToList();
                sent[p.entityId] = version;
                if (p is EntityPlayerLocal lp) Receive(lp, d, b);
                else SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(
                    NetPackageManager.GetPackage<NetPackageAttritionMap>().Setup(d, b), _onlyClientsAttachedToAnEntity: false, p.entityId);
            }
        }

        /// <summary>A world just loaded: what was reclaimed and cleared before the map was shared belongs on it.</summary>
        public static void Begin(World w)
        {
            if (!Settings.ShareMap) return;
            foreach (long key in Registry.Reclaimed)
            {
                if (districts.ContainsKey(key) || !Registry.Districts.TryGetValue(key, out Zone zone)) continue;
                Put(new AreaInfo { Key = key, X = (int)(key >> 32) * 16 + 40f, Z = (int)(uint)key * 16 + 40f, Zone = zone, Reclaimed = true });
            }
            DynamicPrefabDecorator dec = w?.ChunkCache?.ChunkProvider?.GetDynamicPrefabDecorator();
            if (dec != null)
                foreach (PrefabInstance pi in dec.allPrefabs)
                    if (pi?.prefab != null && Census.IsCleared(pi)) Cleared(Census.MarkerAt(pi), pi.prefab.PrefabName);
            Log.Out($"[Attrition] Shared map: {districts.Count} districts, {buildings.Count} cleared buildings");
        }

        public static void Clear() { districts.Clear(); buildings.Clear(); sent.Clear(); version = saved = 0; nextSave = 0f; }

        public static XElement Save() => new XElement("Map",
            districts.Values.Select(e => new XElement("D", new XAttribute("k", e.Value.Key), new XAttribute("x", e.Value.X), new XAttribute("z", e.Value.Z),
                new XAttribute("zone", (int)e.Value.Zone), new XAttribute("left", e.Value.Remaining), new XAttribute("r", e.Value.Reclaimed))),
            buildings.Select(e => new XElement("B", new XAttribute("x", e.Key.x), new XAttribute("y", e.Key.y), new XAttribute("z", e.Key.z), new XAttribute("n", e.Value.Value))));

        public static void Load(XElement el)
        {
            Clear();
            if (el == null) return;
            try
            {
                foreach (XElement x in el.Elements("D"))
                    Put(new AreaInfo
                    {
                        Key = (long)x.Attribute("k"), X = (float)x.Attribute("x"), Z = (float)x.Attribute("z"),
                        Zone = (Zone)(int)x.Attribute("zone"), Remaining = (int)x.Attribute("left"), Reclaimed = (bool)x.Attribute("r"),
                    });
                foreach (XElement x in el.Elements("B"))
                    Cleared(new Vector3i((int)x.Attribute("x"), (int)x.Attribute("y"), (int)x.Attribute("z")), (string)x.Attribute("n"));
            }
            catch (Exception e) { Log.Warning("[Attrition] Could not load the shared map: " + e.Message); }
        }

        // ---- client ----

        /// <summary>The local player is in the world: ask for the whole map, or share a district they glassed.</summary>
        public static void Ask(EntityPlayerLocal p, long key = All)
        {
            if (!Settings.ShareMap) return;
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) Asked(p.world, p, key);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(NetPackageManager.GetPackage<NetPackageAttritionMapAsk>().Setup(p.entityId, key));
        }

        public static void Receive(EntityPlayerLocal p, List<AreaInfo> d, List<KeyValuePair<Vector3i, string>> b)
        {
            AreaCache.Set(d);
            foreach (AreaInfo a in d) AreaCache.Shared.Add(a.Key);
            if (p == null || !Settings.ClearedMarkers) return;
            foreach (var x in b) Census.AddClearedMarker(p, x.Key, x.Value);
            if (d.Count + b.Count > 20) Log.Out($"[Attrition] Shared map received: {d.Count} districts, {b.Count} cleared buildings");
        }
    }

    /// <summary>Client to server: send me the map, or add this district I glassed to it.</summary>
    [Preserve]
    public class NetPackageAttritionMapAsk : NetPackage
    {
        private int entityId;
        private long key;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToServer;

        public NetPackageAttritionMapAsk Setup(int id, long k) { entityId = id; key = k; return this; }

        public override void read(PooledBinaryReader br) { entityId = br.ReadInt32(); key = br.ReadInt64(); }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            System.IO.BinaryWriter w = bw;
            w.Write((int)entityId);
            w.Write((long)key);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world == null || !ValidEntityIdForSender(entityId) || !(_world.GetEntity(entityId) is EntityPlayer p)) return;
            SharedMap.Asked(_world, p, key);
        }
    }

    /// <summary>Server to client: districts and cleared buildings the player doesn't have yet.</summary>
    [Preserve]
    public class NetPackageAttritionMap : NetPackage
    {
        private List<AreaInfo> areas = new List<AreaInfo>();
        private List<KeyValuePair<Vector3i, string>> buildings = new List<KeyValuePair<Vector3i, string>>();

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionMap Setup(List<AreaInfo> a, List<KeyValuePair<Vector3i, string>> b) { areas = a; buildings = b; return this; }

        public override void read(PooledBinaryReader br)
        {
            areas = NetPackageAttritionAreas.ReadAreas(br);
            int n = br.ReadInt32();
            buildings = new List<KeyValuePair<Vector3i, string>>(n);
            for (int i = 0; i < n; i++)
            {
                var pos = new Vector3i(br.ReadInt32(), br.ReadInt32(), br.ReadInt32());
                buildings.Add(new KeyValuePair<Vector3i, string>(pos, br.ReadString()));
            }
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            System.IO.BinaryWriter w = bw;
            NetPackageAttritionAreas.WriteAreas(w, areas);
            w.Write((int)buildings.Count);
            foreach (var b in buildings)
            {
                w.Write((int)b.Key.x); w.Write((int)b.Key.y); w.Write((int)b.Key.z);
                w.Write((string)(b.Value ?? ""));
            }
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world != null) SharedMap.Receive(_world.GetPrimaryPlayer(), areas, buildings);
        }
    }
}
