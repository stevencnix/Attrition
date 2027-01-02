using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// Which crates and collectors somebody has open, and who. The game marks one "in use" only on the computer where the
    /// window is, so the server asks its list of locks, and tells every player's game. A crate somebody else has open is
    /// left alone: when they change it, their copy is written over whatever was taken from it meanwhile.
    /// </summary>
    public static class InUse
    {
        private static readonly Dictionary<Vector3i, int> held = new Dictionary<Vector3i, int>(); // where -> the player
        private static readonly Dictionary<Vector3i, int> sent = new Dictionary<Vector3i, int>();
        private static float sentAt;

        private static bool IsServer => SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer;

        /// <summary>Call before asking about some: on the server, the locks as they are this moment.</summary>
        public static void Look()
        {
            if (!IsServer) return; // it's told
            held.Clear();
            LockManager locks = LockManager.Instance;
            foreach (var entry in locks.singleLocks.Values)
            {
                TileEntity te = entry.Target as TileEntity ?? (entry.Target as TEFeatureAbs)?.Parent;
                if (te != null && locks.singleLocks.TryGetByValue(entry, out int who)) held[te.ToWorldPos()] = who;
            }
        }

        public static bool ByAnyone(TileEntity te) => te.IsUserAccessing() || held.ContainsKey(te.ToWorldPos());

        public static bool ByAnother(TileEntity te, int me) => held.TryGetValue(te.ToWorldPos(), out int who) && who != me;

        /// <summary>Server, every frame: tell everybody when it changes, and now and then for who has just joined.</summary>
        public static void Tick()
        {
            Look();
            bool same = held.Count == sent.Count;
            if (same)
                foreach (var kv in held)
                    if (!sent.TryGetValue(kv.Key, out int who) || who != kv.Value) { same = false; break; }
            if (same && (held.Count == 0 || Time.time - sentAt < 5f)) return;
            sentAt = Time.time;
            sent.Clear();
            foreach (var kv in held) sent[kv.Key] = kv.Value;
            SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(NetPackageManager.GetPackage<NetPackageAttritionInUse>().Setup(held), _onlyClientsAttachedToAnEntity: true);
        }

        public static void Told(List<KeyValuePair<Vector3i, int>> now)
        {
            if (IsServer) return;
            held.Clear();
            foreach (var kv in now) held[kv.Key] = kv.Value;
        }

        public static void Clear() { held.Clear(); sent.Clear(); sentAt = 0f; }
    }

    /// <summary>Server to clients: the crates and collectors somebody has open.</summary>
    [Preserve]
    public class NetPackageAttritionInUse : NetPackage
    {
        private readonly List<KeyValuePair<Vector3i, int>> list = new List<KeyValuePair<Vector3i, int>>();

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionInUse Setup(Dictionary<Vector3i, int> held)
        {
            list.Clear();
            list.AddRange(held);
            return this;
        }

        public override void read(PooledBinaryReader br)
        {
            list.Clear();
            int n = br.ReadUInt16();
            for (int i = 0; i < n; i++)
                list.Add(new KeyValuePair<Vector3i, int>(new Vector3i(br.ReadInt32(), br.ReadInt32(), br.ReadInt32()), br.ReadInt32()));
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            System.IO.BinaryWriter w = bw;
            w.Write((ushort)list.Count);
            foreach (var kv in list) { w.Write(kv.Key.x); w.Write(kv.Key.y); w.Write(kv.Key.z); w.Write(kv.Value); }
        }

        public override void ProcessPackage(World _world, GameManager _callbacks) => InUse.Told(list);
    }
}
