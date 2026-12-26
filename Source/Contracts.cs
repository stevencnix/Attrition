using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// Reclaim contracts. Each time you open a trader, the trader either pays out a finished contract
    /// or gives you one: reclaim the nearest unreclaimed district within the contract radius (streets and
    /// every building in it). The district is marked on your map. Pay (dukes and XP) depends on the
    /// district: rural least, military most. Server side; contracts are saved with the world.
    /// </summary>
    public static class Contracts
    {
        public class Contract { public long Key; public Zone Zone; public bool Done; }

        public static readonly Dictionary<string, Contract> Active = new Dictionary<string, Contract>();

        public static Vector3 CenterOf(long key)
        {
            int mx = (int)(key >> 32);
            int mz = (int)(uint)(key & 0xffffffffL);
            return new Vector3(mx * 16 + 40, 0f, mz * 16 + 40);
        }

        public static int Pay(Zone z) => Mathf.RoundToInt(Settings.ContractPayMultiplier * (z switch
        {
            Zone.Military => 1500, Zone.Downtown => 1200, Zone.Commercial => 800, Zone.Residential => 500, _ => 300,
        }));

        /// <summary>Server: a player opened a trader.</summary>
        public static void OnTraderVisit(World w, EntityPlayer p)
        {
            if (!Settings.ContractsEnabled || !Registry.Loaded || p == null) return;
            string id = Registry.PlayerId(p);
            if (Active.TryGetValue(id, out Contract c))
            {
                if (c.Done || Registry.Reclaimed.Contains(c.Key))
                {
                    PayOut(w, p, c);
                    Active.Remove(id);
                    Registry.Save(); // or a restart before the next save pays it again
                }
                else
                {
                    Vector3 at = CenterOf(c.Key);
                    Send(p, Loc.Format("attritionContractRemind", "Your contract stands: reclaim the {0} district {1:0} m {2}. Streets and every building.",
                        Loc.ZoneName(c.Zone), Dist(p, at), Dir(p, at)), at, Loc.ZoneName(c.Zone));
                    return;
                }
            }

            // Your party already has one: it's yours too.
            Contract theirs = PartyContract(p);
            if (theirs != null)
            {
                c = new Contract { Key = theirs.Key, Zone = theirs.Zone };
                Active[id] = c;
                Registry.Save();
                Vector3 to = CenterOf(c.Key);
                Send(p, Loc.Format("attritionContractParty", "Your party's contract: reclaim the {0} district {1:0} m {2}. Each of you is paid {3} dukes. It's on your map.",
                    Loc.ZoneName(c.Zone), Dist(p, to), Dir(p, to), Pay(c.Zone)), to, Loc.ZoneName(c.Zone));
                return;
            }

            // Offer the nearest unreclaimed district within range (not the one you're standing in).
            long here = Population.KeyAt(p.position);
            var pick = Registry.Districts
                .Where(d => !Registry.Reclaimed.Contains(d.Key) && d.Key != here)
                .Select(d => (d, dist: Dist(p, CenterOf(d.Key))))
                .Where(x => x.dist <= Settings.ContractRadius)
                .OrderBy(x => x.dist).FirstOrDefault();
            if (pick.d.Key == 0 && pick.dist == 0f) { Send(p, Loc.Get("attritionContractNone", "Nothing left to reclaim near here. Good work."), Vector3.zero, null); return; }

            c = new Contract { Key = pick.d.Key, Zone = pick.d.Value };
            Active[id] = c;
            Registry.Save();
            Vector3 pos = CenterOf(c.Key);
            Send(p, Loc.Format("attritionContractOffer", "New contract: reclaim the {0} district {1:0} m {2}. Pays {3} dukes. It's on your map.",
                Loc.ZoneName(c.Zone), pick.dist, Dir(p, pos), Pay(c.Zone)), pos, Loc.ZoneName(c.Zone));
            ShareWithParty(p, c);
        }

        private static IEnumerable<EntityPlayer> Party(EntityPlayer p) =>
            Settings.SharedContracts && p.Party != null ? p.Party.MemberList.Where(q => q != null && q != p) : Enumerable.Empty<EntityPlayer>();

        /// <summary>An open contract somebody in your party has.</summary>
        private static Contract PartyContract(EntityPlayer p)
        {
            foreach (EntityPlayer q in Party(p))
                if (Active.TryGetValue(Registry.PlayerId(q), out Contract c) && !c.Done && !Registry.Reclaimed.Contains(c.Key)) return c;
            return null;
        }

        /// <summary>A new contract is the whole party's: each of them without one gets it too.</summary>
        private static void ShareWithParty(EntityPlayer p, Contract c)
        {
            Vector3 pos = CenterOf(c.Key);
            foreach (EntityPlayer q in Party(p))
            {
                string qid = Registry.PlayerId(q);
                if (Active.TryGetValue(qid, out Contract had) && !had.Done) continue;
                if (had != null && had.Done) continue; // paid first, at a trader
                Active[qid] = new Contract { Key = c.Key, Zone = c.Zone };
                Send(q, Loc.Format("attritionContractShared", "{0} took a contract for your party: reclaim the {1} district {2:0} m {3}. Each of you is paid {4} dukes. It's on your map.",
                    p.EntityName, Loc.ZoneName(c.Zone), Dist(q, pos), Dir(q, pos), Pay(c.Zone)), pos, Loc.ZoneName(c.Zone));
            }
            Registry.Save();
        }

        /// <summary>Server: a district was reclaimed; finish any contract for it.</summary>
        public static void OnReclaimed(World w, long key)
        {
            foreach (var kv in Active)
            {
                if (kv.Value.Key != key || kv.Value.Done) continue;
                kv.Value.Done = true;
                foreach (EntityPlayer p in w.GetPlayers())
                    if (Registry.PlayerId(p) == kv.Key) GameManager.ShowTooltipMP(p, Loc.Get("attritionContractDone", "Contract fulfilled. Collect your pay at any trader."));
            }
        }

        private static void PayOut(World w, EntityPlayer p, Contract c)
        {
            int dukes = Pay(c.Zone);
            ItemClass coin = ItemClass.GetItemClass("casinoCoin");
            if (coin != null)
            {
                var stack = new ItemStack(new ItemValue(coin.Id), dukes);
                if (!(p is EntityPlayerLocal lp && lp.PlayerUI.xui.PlayerInventory.AddItem(stack)))
                    GameManager.Instance.ItemDropServer(stack, p.GetPosition(), Vector3.zero, p.entityId);
            }
            Census.GiveXP(p, dukes * 2);
            GameManager.ShowTooltipMP(p, Loc.Format("attritionContractPaid", "Contract paid: {0} dukes for the {1} district.", dukes, Loc.ZoneName(c.Zone)), "quest_master_complete");
            CostumeRewards.OnPaid(p);
        }

        private static float Dist(EntityPlayer p, Vector3 at) => new Vector2(at.x - p.position.x, at.z - p.position.z).magnitude;

        public static string Dir(EntityPlayer p, Vector3 at)
        {
            Vector2 d = new Vector2(at.x - p.position.x, at.z - p.position.z);
            string[] n = { "north", "northeast", "east", "southeast", "south", "southwest", "west", "northwest" };
            return n[(Mathf.RoundToInt(Mathf.Atan2(d.x, d.y) * Mathf.Rad2Deg / 45f) + 8) % 8];
        }

        /// <summary>Message plus optional map marker, to a local or remote player.</summary>
        public static void Send(EntityPlayer p, string text, Vector3 marker, string markerName)
        {
            if (p is EntityPlayerLocal lp) ShowLocal(lp, text, marker, markerName);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(
                NetPackageManager.GetPackage<NetPackageAttritionNote>().Setup(text, marker, markerName ?? ""), _onlyClientsAttachedToAnEntity: false, p.entityId);
        }

        public static void ShowLocal(EntityPlayerLocal p, string text, Vector3 marker, string markerName)
        {
            GameManager.ShowTooltip(p, text);
            if (!string.IsNullOrEmpty(markerName))
                Census.AddMarker(p, World.worldToBlockPos(new Vector3(marker.x, p.position.y, marker.z)), "ui_game_symbol_map_trader", Loc.Format("attritionMarkerContract", "Contract: {0}", markerName));
        }

        public static XElement Save() => new XElement("Contracts", Active.Select(kv =>
            new XElement("C", new XAttribute("p", kv.Key), new XAttribute("k", kv.Value.Key), new XAttribute("z", (int)kv.Value.Zone), new XAttribute("d", kv.Value.Done))));

        public static void Load(XElement el)
        {
            Active.Clear();
            if (el == null) return;
            foreach (XElement c in el.Elements("C"))
                Active[(string)c.Attribute("p")] = new Contract { Key = (long)c.Attribute("k"), Zone = (Zone)(int)c.Attribute("z"), Done = (bool)c.Attribute("d") };
        }
    }

    /// <summary>
    /// Scout's notes: found in book piles and bookcases. Reading one reveals the nearest unreclaimed
    /// downtown or military district within 2 km and one other district, with a population estimate,
    /// marked on your map.
    /// </summary>
    public static class Intel
    {
        public const string Item = "attritionScoutNotes";

        public static void Read(World w, EntityPlayer p)
        {
            if (!Registry.Loaded || p == null) return;
            long here = Population.KeyAt(p.position);
            var candidates = Registry.Districts.Where(d => !Registry.Reclaimed.Contains(d.Key) && d.Key != here)
                .Select(d => (d, dist: new Vector2(Contracts.CenterOf(d.Key).x - p.position.x, Contracts.CenterOf(d.Key).z - p.position.z).magnitude))
                .Where(x => x.dist <= 2000f && x.dist > 120f).ToList();
            var big = candidates.Where(x => x.d.Value == Zone.Downtown || x.d.Value == Zone.Military).OrderBy(x => x.dist).FirstOrDefault();
            var other = candidates.Where(x => x.d.Key != big.d.Key).OrderBy(_ => Random.value).FirstOrDefault();
            int shown = 0;
            foreach (var x in new[] { big, other })
            {
                if (x.d.Key == 0 && x.dist == 0f) continue;
                Vector3 at = Contracts.CenterOf(x.d.Key);
                string count = Estimate(w, at, x.d.Value);
                Contracts.Send(p, Loc.Format("attritionIntel", "The notes describe a {0} district {1:0} m {2}: {3}.", Loc.ZoneName(x.d.Value), x.dist, Contracts.Dir(p, at), count), at, Loc.ZoneName(x.d.Value));
                shown++;
            }
            if (shown == 0) Contracts.Send(p, Loc.Get("attritionIntelNone", "The notes describe places you've already reclaimed."), Vector3.zero, null);
        }

        private static string Estimate(World w, Vector3 at, Zone z)
        {
            ChunkAreaBiomeSpawnData sd = Population.AreaAt(w, at);
            if (sd != null) { Population.EnsureInit(w, sd); return Loc.Format("attritionIntelCount", "about {0} of them in the streets", Population.Remaining(w, sd)); }
            int guess = z switch { Zone.Downtown => 16, Zone.Military => 10, Zone.Commercial => 7, Zone.Residential => 4, _ => 2 };
            return Loc.Format("attritionIntelGuess", "around {0} of them in the streets, last anyone saw", Population.Density(guess));
        }
    }

    // ---- hooks ---------------------------------------------------------------------------------------

    [HarmonyPatch(typeof(XUiC_TraderWindowGroup), nameof(XUiC_TraderWindowGroup.OnOpen))]
    public static class Hook_TraderVisit
    {
        public static void Postfix(XUiC_TraderWindowGroup __instance)
        {
            if (!Settings.ContractsEnabled || !(__instance.xui?.Trader?.Trader is EntityTrader)) return;
            EntityPlayerLocal p = __instance.xui.playerUI?.entityPlayer;
            if (p == null) return;
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) Contracts.OnTraderVisit(p.world, p);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(NetPackageManager.GetPackage<NetPackageAttritionRequest>().Setup(NetPackageAttritionRequest.Kind.TraderVisit, p.entityId));
        }
    }

    [HarmonyPatch(typeof(ItemActionEat), nameof(ItemActionEat.consume))]
    public static class Hook_ReadNotesHeld
    {
        public static void Prefix(ItemActionData _actionData)
        {
            if (_actionData is ItemActionEat.MyInventoryData d && d.bEatingStarted && _actionData.invData.holdingEntity is EntityPlayerLocal p
                && _actionData.invData.itemStack.itemValue.ItemClass?.Name == Intel.Item) Request(p);
        }

        public static void Request(EntityPlayerLocal p)
        {
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) Intel.Read(p.world, p);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(NetPackageManager.GetPackage<NetPackageAttritionRequest>().Setup(NetPackageAttritionRequest.Kind.ReadNotes, p.entityId));
        }
    }

    [HarmonyPatch(typeof(ItemActionEat), nameof(ItemActionEat.ExecuteInstantAction))]
    public static class Hook_ReadNotesInstant
    {
        [HarmonyPriority(Priority.Low)]
        public static void Prefix(EntityAlive ent, ItemStack stack)
        {
            if (ent is EntityPlayerLocal p && stack?.itemValue?.ItemClass?.Name == Intel.Item) Hook_ReadNotesHeld.Request(p);
        }
    }

    // ---- network ------------------------------------------------------------------------------------

    /// <summary>Client to server: "I opened a trader" / "I read scout's notes".</summary>
    [Preserve]
    public class NetPackageAttritionRequest : NetPackage
    {
        public enum Kind : byte { TraderVisit, ReadNotes }
        private Kind kind;
        private int entityId;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToServer;

        public NetPackageAttritionRequest Setup(Kind k, int id) { kind = k; entityId = id; return this; }

        public override void read(PooledBinaryReader br) { kind = (Kind)br.ReadByte(); entityId = br.ReadInt32(); }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            System.IO.BinaryWriter w = bw;
            w.Write((byte)kind);
            w.Write((int)entityId);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world == null || !ValidEntityIdForSender(entityId) || !(_world.GetEntity(entityId) is EntityPlayer p)) return;
            if (kind == Kind.TraderVisit) Contracts.OnTraderVisit(_world, p);
            else Intel.Read(_world, p);
        }
    }

    /// <summary>Server to client: a message and an optional map marker.</summary>
    [Preserve]
    public class NetPackageAttritionNote : NetPackage
    {
        private string text = "", markerName = "";
        private Vector3 marker;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionNote Setup(string t, Vector3 m, string name) { text = t; marker = m; markerName = name; return this; }

        public override void read(PooledBinaryReader br)
        {
            text = br.ReadString(); markerName = br.ReadString();
            marker = new Vector3(br.ReadSingle(), 0f, br.ReadSingle());
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            System.IO.BinaryWriter w = bw;
            w.Write((string)text); w.Write((string)markerName);
            w.Write((float)marker.x); w.Write((float)marker.z);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            EntityPlayerLocal p = _world?.GetPrimaryPlayer();
            if (p != null) Contracts.ShowLocal(p, text, marker, markerName);
        }
    }
}
