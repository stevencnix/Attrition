using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// Extraction mode: what you bring home, and what you keep when you don't.
    ///
    /// Found in raid. The server keeps a tally per player of how many of each item they brought home from raids. At the
    /// drop it notes what you carry in; whatever found-in-raid stock you carry in is at risk. Get out by an exfil and
    /// everything you carry beyond what you brought (and the at-risk stock you still have) goes on your tally. Die or go
    /// missing and the at-risk stock is gone. Some base upgrades ask for found-in-raid items (camp_upgrades.xml fir="true"):
    /// handing those in uses up your tally as well as the items.
    ///
    /// Secure pouch. The last slots of your toolbelt (the 0 key, then 9, 8...) are kept when you die in extraction mode:
    /// one slot at first, more with the base's secure case.
    /// </summary>
    public static class RaidLoot
    {
        // ------------------------------------------------------------ found in raid (server)

        public static readonly Dictionary<string, Dictionary<string, int>> Tally = new Dictionary<string, Dictionary<string, int>>();
        private static readonly Dictionary<string, Dictionary<string, int>> carried = new Dictionary<string, Dictionary<string, int>>();
        private static readonly Dictionary<string, Dictionary<string, int>> atRisk = new Dictionary<string, Dictionary<string, int>>();

        public static void Clear() { Tally.Clear(); carried.Clear(); atRisk.Clear(); }

        public static int Has(string pid, string item) => pid != null && Tally.TryGetValue(pid, out var t) && t.TryGetValue(item, out int n) ? n : 0;

        public static void Use(string pid, string item, int n)
        {
            if (pid == null || n <= 0 || !Tally.TryGetValue(pid, out var t) || !t.TryGetValue(item, out int have)) return;
            if (have - n <= 0) t.Remove(item); else t[item] = have - n;
        }

        public static void Load(XElement ws)
        {
            Clear();
            if (ws == null) return;
            foreach (XElement f in ws.Elements("fir"))
            {
                string pid = (string)f.Attribute("pid");
                if (string.IsNullOrEmpty(pid)) continue;
                var t = new Dictionary<string, int>();
                foreach (XElement i in f.Elements("i")) { string n = (string)i.Attribute("item"); int c = (int?)i.Attribute("n") ?? 0; if (n != null && c > 0) t[n] = c; }
                Tally[pid] = t;
            }
        }

        public static void Save(XElement ws)
        {
            foreach (var kv in Tally)
            {
                if (kv.Value.Count == 0) continue;
                var f = new XElement("fir", new XAttribute("pid", kv.Key));
                foreach (var i in kv.Value) f.Add(new XElement("i", new XAttribute("item", i.Key), new XAttribute("n", i.Value)));
                ws.Add(f);
            }
        }

        /// <summary>Server: ask a player's game what they carry (0: dropping in, 1: getting out).</summary>
        public static void Ask(EntityPlayer p, int phase)
        {
            if (p == null) return;
            var pkg = NetPackageManager.GetPackage<NetPackageAttritionCarryAsk>().Setup(phase);
            if (p is EntityPlayerLocal) pkg.ProcessPackage(GameManager.Instance.World, GameManager.Instance);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.Clients.ForEntityId(p.entityId)?.SendPackage(pkg);
        }

        /// <summary>Server: a player's game says what they carry.</summary>
        public static void Carry(World w, EntityPlayer p, int phase, Dictionary<string, int> now)
        {
            string pid = Registry.PlayerId(p);
            if (pid == null) return;
            int found = Tallied(pid, phase, now);
            if (phase == 1)
            {
                if (found > 0) Team.Chat(p, string.Format(Loc.Get("attritionFirHome", "[60ff60]Found in raid:[-] {0} things you brought home count as found in raid."), found));
                Log.Out($"[Attrition] Raid: {p.EntityName} brought home {found} things found in raid");
                Extraction.SaveNow();
            }
            Push(p);
        }

        /// <summary>
        /// The tally's sums. Phase 0 (dropping in): what you carry is noted, and the found-in-raid stock among it is put at risk.
        /// Phase 1 (out by an exfil): what you carry beyond what you took in, and the at-risk stock you still have, goes on the tally.
        /// Returns how many new things were found.
        /// </summary>
        public static int Tallied(string pid, int phase, Dictionary<string, int> now)
        {
            if (!Tally.TryGetValue(pid, out var t)) Tally[pid] = t = new Dictionary<string, int>();
            if (phase == 0)
            {
                carried[pid] = now;
                var risk = new Dictionary<string, int>();
                foreach (var kv in now)
                {
                    int r = Mathf.Min(kv.Value, t.TryGetValue(kv.Key, out int have) ? have : 0);
                    if (r <= 0) continue;
                    risk[kv.Key] = r;
                    Use(pid, kv.Key, r);
                }
                atRisk[pid] = risk;
                return 0;
            }
            carried.TryGetValue(pid, out var before);
            atRisk.TryGetValue(pid, out var risk2);
            carried.Remove(pid); atRisk.Remove(pid);
            if (before == null) return 0; // no record of what they took in: nothing counts
            int found = 0;
            foreach (var kv in now)
            {
                int brought = before.TryGetValue(kv.Key, out int b) ? b : 0;
                int risked = risk2 != null && risk2.TryGetValue(kv.Key, out int r) ? r : 0;
                int add = Mathf.Min(kv.Value, risked + Mathf.Max(0, kv.Value - brought));
                if (add <= 0) continue;
                t[kv.Key] = (t.TryGetValue(kv.Key, out int have) ? have : 0) + add;
                found += Mathf.Max(0, kv.Value - brought);
            }
            return found;
        }

        /// <summary>Server: they died or went missing: what they risked is gone.</summary>
        public static void Lost(string pid)
        {
            if (pid == null) return;
            carried.Remove(pid); atRisk.Remove(pid);
            Extraction.SaveNow();
        }

        /// <summary>Server: tell a player their tally.</summary>
        public static void Push(EntityPlayer p)
        {
            string pid = Registry.PlayerId(p);
            var t = pid != null && Tally.TryGetValue(pid, out var x) ? x : new Dictionary<string, int>();
            var pkg = NetPackageManager.GetPackage<NetPackageAttritionFir>().Setup(t);
            if (p is EntityPlayerLocal) pkg.ProcessPackage(GameManager.Instance.World, GameManager.Instance);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.Clients.ForEntityId(p.entityId)?.SendPackage(pkg);
        }

        // ------------------------------------------------------------ found in raid (this player's game)

        public static readonly Dictionary<string, int> Mine = new Dictionary<string, int>();
        public static int MineOf(string item) => Mine.TryGetValue(item, out int n) ? n : 0;

        /// <summary>Client: everything on you, by item name.</summary>
        public static Dictionary<string, int> Count(EntityPlayerLocal p)
        {
            var d = new Dictionary<string, int>();
            void Add(ItemValue v, int n)
            {
                if (v == null || v.IsEmpty() || n <= 0) return;
                string name = v.ItemClass?.GetItemName();
                if (string.IsNullOrEmpty(name)) return;
                d[name] = (d.TryGetValue(name, out int c) ? c : 0) + n;
            }
            for (int i = 0; i < p.bag.SlotCount; i++) { ItemStack s = p.bag.ItemGrid[i]; if (s != null) Add(s.itemValue, s.count); }
            for (int i = 0; i < p.inventory.SlotCount; i++) { ItemStack s = p.inventory.GetItemStack(i); if (s != null) Add(s.itemValue, s.count); }
            for (int i = 0; i < p.equipment.GetSlotCount(); i++) Add(p.equipment.GetSlotItem(i), 1);
            return d;
        }

        public static void Report(EntityPlayerLocal p, int phase)
        {
            if (p == null) return;
            Dictionary<string, int> d = Count(p);
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) Carry(GameManager.Instance.World, p, phase, d);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(NetPackageManager.GetPackage<NetPackageAttritionCarry>().Setup(p.entityId, phase, d));
        }

        // ------------------------------------------------------------ the secure pouch (this player's game)

        public static int PouchSlots()
        {
            int l = CampBase.Working(CampBase.Case);
            CampWorkshop.Def d = CampWorkshop.DefOf(CampBase.Case);
            if (l > 0 && d != null && d.Value.Count > 0) return Mathf.Max(1, Mathf.RoundToInt(d.Value[Mathf.Min(l, d.Value.Count) - 1]));
            return CampBase.BasePouch;
        }

        private static readonly List<(int slot, ItemStack stack)> kept = new List<(int, ItemStack)>();
        private static float giveBackAt = -1f;

        /// <summary>Client, as you die: the pouch's slots are lifted out before the backpack is dropped.</summary>
        public static void Keep(EntityPlayerLocal p)
        {
            if (!Extraction.On || p == null) return;
            int bar = ToolbeltConfig.CurrentConfig?.SlotsPerBar ?? 10;
            int n = Mathf.Clamp(PouchSlots(), 0, bar);
            for (int k = 0; k < n; k++)
            {
                int i = bar - 1 - k;
                if (i < 0 || i >= p.inventory.SlotCount) continue;
                ItemStack s = p.inventory.GetItemStack(i);
                if (s == null || s.IsEmpty()) continue;
                kept.Add((i, s.Clone()));
                p.inventory.SetItem(i, ItemStack.Empty.Clone());
            }
            if (kept.Count > 0) giveBackAt = 0f;
        }

        /// <summary>Client, every frame: once you're alive again, the pouch goes back where it was.</summary>
        public static void OnUpdate(ref ModEvents.SGameUpdateData _d)
        {
            if (kept.Count == 0) return;
            EntityPlayerLocal p = GameManager.Instance?.World?.GetPrimaryPlayer();
            if (p == null || p.IsDead() || !p.Spawned) { giveBackAt = 0f; return; }
            if (giveBackAt <= 0f) { giveBackAt = Time.time + 2f; return; }
            if (Time.time < giveBackAt) return;
            foreach (var (slot, stack) in kept)
            {
                ItemStack here = p.inventory.GetItemStack(slot);
                if (here == null || here.IsEmpty()) { p.inventory.SetItem(slot, stack); continue; }
                ItemStack rest = stack.Clone();
                if (!p.bag.AddItem(rest) && rest.count > 0) GameManager.Instance.ItemDropServer(rest, p.GetPosition(), Vector3.zero, p.entityId);
            }
            GameManager.ShowTooltip(p, Loc.Get("attritionPouchKept", "Your secure pouch came through: what was in it is back on your toolbelt."), string.Empty, "");
            kept.Clear();
            giveBackAt = -1f;
        }
    }

    /// <summary>The secure pouch is emptied out of the toolbelt before the death drop, and given back on respawn.</summary>
    [HarmonyPatch(typeof(EntityPlayerLocal), nameof(EntityPlayerLocal.dropBackpack))]
    [HarmonyPriority(Priority.First)]
    public static class Patch_SecurePouch
    {
        public static void Prefix(EntityPlayerLocal __instance, bool _isDying) { if (_isDying) RaidLoot.Keep(__instance); }
    }

    [Preserve]
    public class NetPackageAttritionCarryAsk : NetPackage
    {
        private int phase;
        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;
        public NetPackageAttritionCarryAsk Setup(int ph) { phase = ph; return this; }
        public override void read(PooledBinaryReader br) { phase = br.ReadInt32(); }
        public override void write(PooledBinaryWriter bw) { base.write(bw); BinaryWriter w = bw; w.Write(phase); }
        public override void ProcessPackage(World _world, GameManager _callbacks) => RaidLoot.Report(_world?.GetPrimaryPlayer(), phase);
    }

    [Preserve]
    public class NetPackageAttritionCarry : NetPackage
    {
        private int entityId, phase;
        private Dictionary<string, int> items = new Dictionary<string, int>();
        public override NetPackageDirection PackageDirection => NetPackageDirection.ToServer;
        public NetPackageAttritionCarry Setup(int id, int ph, Dictionary<string, int> d) { entityId = id; phase = ph; items = d; return this; }
        public override void read(PooledBinaryReader br)
        {
            entityId = br.ReadInt32(); phase = br.ReadInt32();
            items = new Dictionary<string, int>();
            int n = Mathf.Clamp(br.ReadInt32(), 0, 400);
            for (int i = 0; i < n; i++) { string k = br.ReadString(); int c = br.ReadInt32(); if (c > 0) items[k] = c; }
        }
        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw); BinaryWriter w = bw;
            w.Write(entityId); w.Write(phase);
            var list = items.Take(400).ToList();
            w.Write(list.Count);
            foreach (var kv in list) { w.Write(kv.Key ?? ""); w.Write(kv.Value); }
        }
        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world != null && ValidEntityIdForSender(entityId) && _world.GetEntity(entityId) is EntityPlayer p) RaidLoot.Carry(_world, p, phase, items);
        }
    }

    [Preserve]
    public class NetPackageAttritionFir : NetPackage
    {
        private Dictionary<string, int> items = new Dictionary<string, int>();
        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;
        public NetPackageAttritionFir Setup(Dictionary<string, int> d) { items = new Dictionary<string, int>(d); return this; }
        public override void read(PooledBinaryReader br)
        {
            items = new Dictionary<string, int>();
            int n = Mathf.Clamp(br.ReadInt32(), 0, 2000);
            for (int i = 0; i < n; i++) { string k = br.ReadString(); items[k] = br.ReadInt32(); }
        }
        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw); BinaryWriter w = bw;
            w.Write(items.Count);
            foreach (var kv in items) { w.Write(kv.Key ?? ""); w.Write(kv.Value); }
        }
        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            RaidLoot.Mine.Clear();
            foreach (var kv in items) RaidLoot.Mine[kv.Key] = kv.Value;
            CampWorkshop.Dirty = true;
        }
    }
}
