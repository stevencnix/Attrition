using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// A team learns together (settings.xml Team sharedBlueprints): a blueprint one of you knows, your party and land claim
    /// allies know too, at once if they're on and otherwise when you're next on together. Each game tells the server which
    /// blueprints its player knows; the server sends everyone what their team has and they don't. What's learned
    /// stays learned. Not in the newPerson death mode, where the team would give back what a death took.
    /// </summary>
    public static class BlueprintShare
    {
        private static bool On => Settings.SharedBlueprints && Blueprints.Active && !Settings.NewPerson;

        // ---- each player's own game ----

        private static float lookAt;
        private static int said = -1;
        private static EntityPlayerLocal whose;

        public static void OnUpdate(ref ModEvents.SGameUpdateData _data)
        {
            if (Time.time < lookAt) return;
            lookAt = Time.time + 3f;
            EntityPlayerLocal p = GameManager.Instance?.World?.GetPrimaryPlayer();
            if (p != whose) { whose = p; said = -1; }
            if (p == null || !p.Spawned || !On) return;
            List<string> keys = Blueprints.KnownKeys(p);
            if (keys.Count == said) return;
            said = keys.Count;
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) Knows(p.entityId, keys);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(NetPackageManager.GetPackage<NetPackageAttritionBlueprints>().Setup(p.entityId, keys));
        }

        /// <summary>What the team knew and this player didn't.</summary>
        public static void Given(EntityPlayerLocal p, List<string> keys)
        {
            if (p == null || !On) return;
            List<Blueprints.Blueprint> learned = Blueprints.LearnKeys(p, keys);
            if (learned.Count == 0) return;
            GameManager.ShowTooltip(p, learned.Count <= 2
                ? Loc.Format("attritionBlueprintTeam", "From your team, blueprint learned: {0}", string.Join("; ", learned.Select(Blueprints.Describe)))
                : Loc.Format("attritionBlueprintTeamMany", "Your team shared {0} blueprints with you.", learned.Count));
            Log.Out($"[Attrition] {learned.Count} blueprints from the team");
        }

        // ---- server ----

        private static readonly Dictionary<int, HashSet<string>> known = new Dictionary<int, HashSet<string>>(); // entity id -> what they know
        private static float timer;

        public static void Knows(int entityId, List<string> keys) => known[entityId] = new HashSet<string>(keys);

        public static void Tick(World w, float dt)
        {
            if ((timer += dt) < 3f) return;
            timer = 0f;
            if (!On) return;
            foreach (int gone in known.Keys.Where(id => !(w.GetEntity(id) is EntityPlayer)).ToList()) known.Remove(gone);
            if (known.Count < 2) return;
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (p == null || !p.Spawned || !known.TryGetValue(p.entityId, out HashSet<string> mine)) continue;
                var news = new List<string>();
                foreach (EntityPlayer q in Team.MatesOf(w, p))
                    if (known.TryGetValue(q.entityId, out HashSet<string> theirs))
                        foreach (string key in theirs) if (mine.Add(key)) news.Add(key); // added: sent once
                if (news.Count == 0) continue;
                if (p is EntityPlayerLocal lp) Given(lp, news);
                else SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(
                    NetPackageManager.GetPackage<NetPackageAttritionBlueprintsGiven>().Setup(news), _onlyClientsAttachedToAnEntity: false, p.entityId);
            }
        }

        public static void Clear() { known.Clear(); said = -1; whose = null; timer = lookAt = 0f; }

        internal static void Write(System.IO.BinaryWriter w, List<string> keys)
        {
            w.Write((ushort)keys.Count);
            foreach (string k in keys) w.Write(k);
        }

        internal static List<string> Read(PooledBinaryReader br)
        {
            int n = br.ReadUInt16();
            var keys = new List<string>(n);
            for (int i = 0; i < n; i++) keys.Add(br.ReadString());
            return keys;
        }
    }

    /// <summary>Client to server: the blueprints I know.</summary>
    [Preserve]
    public class NetPackageAttritionBlueprints : NetPackage
    {
        private int entityId;
        private List<string> keys = new List<string>();

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToServer;
        public NetPackageAttritionBlueprints Setup(int id, List<string> k) { entityId = id; keys = k; return this; }
        public override void read(PooledBinaryReader br) { entityId = br.ReadInt32(); keys = BlueprintShare.Read(br); }
        public override void write(PooledBinaryWriter bw) { base.write(bw); ((System.IO.BinaryWriter)bw).Write(entityId); BlueprintShare.Write(bw, keys); }
        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world != null && ValidEntityIdForSender(entityId)) BlueprintShare.Knows(entityId, keys);
        }
    }

    /// <summary>Server to client: blueprints your team knows and you don't.</summary>
    [Preserve]
    public class NetPackageAttritionBlueprintsGiven : NetPackage
    {
        private List<string> keys = new List<string>();

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;
        public NetPackageAttritionBlueprintsGiven Setup(List<string> k) { keys = k; return this; }
        public override void read(PooledBinaryReader br) => keys = BlueprintShare.Read(br);
        public override void write(PooledBinaryWriter bw) { base.write(bw); BlueprintShare.Write(bw, keys); }
        public override void ProcessPackage(World _world, GameManager _callbacks) => BlueprintShare.Given(_world?.GetPrimaryPlayer(), keys);
    }
}
