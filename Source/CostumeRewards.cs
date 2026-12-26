using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEngine;

namespace Attrition
{
    public class CostumeReward
    {
        public string Id, Costume, When, Zone, Boss, Biome;
        public int Count = 1, Kills = 25;
        public float Percent = 50f;
    }

    public static class CostumeRewards
    {
        public static readonly List<CostumeReward> All = new List<CostumeReward>();
        public static float Radius = 200f;

        public static void Load(string modPath)
        {
            string file = Path.Combine(modPath, "Costumes", "rewards.xml");
            try
            {
                XElement root = XDocument.Load(file).Root;
                if (float.TryParse(root.Attribute("radius")?.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float r)) Radius = r;
                foreach (XElement e in root.Elements("reward"))
                {
                    var rw = new CostumeReward
                    {
                        Id = e.Attribute("id")?.Value,
                        Costume = e.Attribute("costume")?.Value,
                        When = e.Attribute("when")?.Value?.ToLowerInvariant(),
                        Zone = e.Attribute("zone")?.Value,
                        Boss = e.Attribute("boss")?.Value,
                        Biome = e.Attribute("biome")?.Value,
                    };
                    if (int.TryParse(e.Attribute("count")?.Value, out int c)) rw.Count = c;
                    if (int.TryParse(e.Attribute("kills")?.Value, out int k)) rw.Kills = k;
                    if (float.TryParse(e.Attribute("percent")?.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float pc)) rw.Percent = pc;
                    if (string.IsNullOrEmpty(rw.Id) || string.IsNullOrEmpty(rw.Costume) || string.IsNullOrEmpty(rw.When))
                    {
                        Log.Warning("[Attrition] rewards.xml: a reward needs id, costume and when: " + e);
                        continue;
                    }
                    All.Add(rw);
                }
                Log.Out($"[Attrition] {All.Count} costume rewards");
            }
            catch (Exception ex) { Log.Error("[Attrition] Can't read Costumes/rewards.xml: " + ex.Message); }
        }

        public static bool IsServer => SingletonMonoBehaviour<ConnectionManager>.Instance?.IsServer ?? false;

        /// <summary>A district was reclaimed for the first time: it counts for everyone near its centre.</summary>
        public static void OnReclaimed(World w, long key, Zone zone)
        {
            if (!CostumeProgress.Loaded) return;
            try
            {
                Vector3 c = Contracts.CenterOf(key);
                string land = BiomeAt(w, c), kind = zone.ToString();
                foreach (EntityPlayer p in w.Players.list)
                {
                    if (p == null || new Vector2(p.position.x - c.x, p.position.z - c.z).magnitude > Radius) continue;
                    CostumeProgress.Player s = CostumeProgress.Of(p);
                    s.Reclaims++;
                    Add(s.ZoneReclaims, kind);
                    if (land != null) Add(s.BiomeReclaims, land);
                }
                CostumeProgress.Save();
                // County rewards go to everyone online; district ones to whoever just earned them.
                foreach (EntityPlayer p in w.Players.list) Check(p);
            }
            catch (Exception e) { Log.Warning("[Attrition] costume for a district: " + e.Message); }
        }

        /// <summary>A boss died: for everyone who fought it. Call it before the loot is shared out, which forgets who did.</summary>
        public static void OnBossKilled(World w, Bosses.Record r)
        {
            if (!CostumeProgress.Loaded || r.Test) return;
            try
            {
                List<EntityPlayer> fought = r.Helpers.Select(id => w.GetEntity(id) as EntityPlayer).Where(p => p != null).ToList();
                foreach (EntityPlayer p in fought) Add(CostumeProgress.Of(p).Bosses, r.Kind.ToString());
                CostumeProgress.Save();
                foreach (EntityPlayer p in fought) Check(p);
            }
            catch (Exception e) { Log.Warning("[Attrition] costume for a boss: " + e.Message); }
        }

        /// <summary>A trader contract was paid.</summary>
        public static void OnPaid(EntityPlayer p)
        {
            if (!CostumeProgress.Loaded) return;
            try
            {
                CostumeProgress.Of(p).Contracts++;
                CostumeProgress.Save();
                Check(p);
            }
            catch (Exception e) { Log.Warning("[Attrition] costume for a contract: " + e.Message); }
        }

        /// <summary>County-wide rewards also reach players who weren't online when the county got there.</summary>
        public static void OnSpawned(ref ModEvents.SPlayerSpawnedInWorldData _data)
        {
            if (IsServer && GameManager.Instance.World?.GetEntity(_data.EntityId) is EntityPlayer p) Check(p);
        }

        private static void Add(Dictionary<string, int> counts, string what) =>
            counts[what] = (counts.TryGetValue(what, out int n) ? n : 0) + 1;

        /// <summary>The biome's name in biomes.xml (snow, desert...), from the map itself: no chunk has to be loaded.</summary>
        private static string BiomeAt(World w, Vector3 at) =>
            w.ChunkCache?.ChunkProvider?.GetBiomeProvider()?.GetBiomeAt(Mathf.FloorToInt(at.x), Mathf.FloorToInt(at.z))?.m_sBiomeName;

        /// <summary>Give this player every reward they've now earned and don't have yet.</summary>
        public static void Check(EntityPlayer p, int bloodMoonKills = -1)
        {
            if (p == null || !CostumeProgress.Loaded) return;
            CostumeProgress.Player s = CostumeProgress.Of(p);
            bool changed = false;
            foreach (CostumeReward r in All)
            {
                if (s.Got.Contains(r.Id)) continue;
                bool earned;
                switch (r.When)
                {
                    case "reclaim":
                        earned = (!string.IsNullOrEmpty(r.Biome) ? s.BiomeReclaims.TryGetValue(r.Biome, out int land) ? land : 0 : string.IsNullOrEmpty(r.Zone) ? s.Reclaims : s.ZoneReclaims.TryGetValue(r.Zone, out int z) ? z : 0) >= r.Count;
                        break;
                    case "boss": earned = !string.IsNullOrEmpty(r.Boss) && s.Bosses.TryGetValue(r.Boss, out int b) && b >= r.Count; break;
                    case "contract": earned = s.Contracts >= r.Count; break;
                    case "bloodmoon": earned = bloodMoonKills >= r.Kills; break;
                    case "county": earned = Registry.Percent >= r.Percent; break;
                    default: earned = false; break;
                }
                if (!earned) continue;
                if (!Give(p, r.Costume)) continue;
                s.Got.Add(r.Id);
                changed = true;
            }
            if (changed) CostumeProgress.Save();
        }

        private static bool Give(EntityPlayer p, string costume)
        {
            ItemClass box = ItemClass.GetItemClass(costume + "Box");
            if (box == null)
            {
                Log.Warning($"[Attrition] No item {costume}Box; check Costumes/rewards.xml against scripts/costumes/costumes.json.");
                return false;
            }
            var stack = new ItemStack(new ItemValue(box.Id), 1);
            if (!(p is EntityPlayerLocal lp && lp.PlayerUI.xui.PlayerInventory.AddItem(stack)))
                GameManager.Instance.ItemDropServer(stack, p.GetPosition(), Vector3.zero, p.entityId);
            GameManager.ShowTooltipMP(p, string.Format(Localization.Get("costumesAttrReward"), Localization.Get(costume)), "quest_master_complete");
            Log.Out($"[Attrition] {p.EntityName} earned {costume}");
            return true;
        }
    }

    /// <summary>Per-world, per-player progress: Attrition_costumes.xml in the save folder.</summary>
    public static class CostumeProgress
    {
        public class Player
        {
            public int Reclaims, Contracts;
            public readonly Dictionary<string, int> ZoneReclaims = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, int> BiomeReclaims = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, int> Bosses = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> Got = new HashSet<string>();
        }

        private static readonly Dictionary<string, Player> players = new Dictionary<string, Player>();
        public static bool Loaded;
        private static string file;

        public static Player Of(EntityPlayer p)
        {
            string id = Registry.PlayerId(p);
            if (!players.TryGetValue(id, out Player s)) players[id] = s = new Player();
            return s;
        }

        public static void Load()
        {
            players.Clear();
            Loaded = false;
            if (!CostumeRewards.IsServer) return;
            file = Path.Combine(GameIO.GetSaveGameDir(), "Attrition_costumes.xml");
            try
            {
                if (File.Exists(file))
                    foreach (XElement e in XDocument.Load(file).Root.Elements("player"))
                    {
                        var s = new Player();
                        int.TryParse(e.Attribute("reclaims")?.Value, out s.Reclaims);
                        int.TryParse(e.Attribute("contracts")?.Value, out s.Contracts);
                        foreach (XElement z in e.Elements("zone"))
                            if (int.TryParse(z.Attribute("count")?.Value, out int n)) s.ZoneReclaims[z.Attribute("name")?.Value ?? ""] = n;
                        foreach (XElement l in e.Elements("biome"))
                            if (int.TryParse(l.Attribute("count")?.Value, out int there)) s.BiomeReclaims[l.Attribute("name")?.Value ?? ""] = there;
                        foreach (XElement b in e.Elements("boss"))
                            if (int.TryParse(b.Attribute("count")?.Value, out int times)) s.Bosses[b.Attribute("kind")?.Value ?? ""] = times;
                        foreach (XElement g in e.Elements("got")) s.Got.Add(g.Attribute("id")?.Value ?? "");
                        players[e.Attribute("id")?.Value ?? ""] = s;
                    }
                Loaded = true;
            }
            catch (Exception ex) { Log.Error("[Attrition] Can't read " + file + ": " + ex.Message + " (costume rewards are paused so nothing is lost)"); }
        }

        public static void Save()
        {
            if (!Loaded || file == null) return;
            try
            {
                new XDocument(new XElement("costumes",
                    players.Select(kv => new XElement("player",
                        new XAttribute("id", kv.Key), new XAttribute("reclaims", kv.Value.Reclaims), new XAttribute("contracts", kv.Value.Contracts),
                        kv.Value.ZoneReclaims.Select(z => new XElement("zone", new XAttribute("name", z.Key), new XAttribute("count", z.Value))),
                        kv.Value.BiomeReclaims.Select(l => new XElement("biome", new XAttribute("name", l.Key), new XAttribute("count", l.Value))),
                        kv.Value.Bosses.Select(b => new XElement("boss", new XAttribute("kind", b.Key), new XAttribute("count", b.Value))),
                        kv.Value.Got.Select(g => new XElement("got", new XAttribute("id", g))))))).Save(file);
            }
            catch (Exception ex) { Log.Error("[Attrition] Can't save " + file + ": " + ex.Message); }
        }
    }

    /// <summary>Counts each player's zombie kills during a blood moon; at dawn, those who never died are checked.</summary>
    public static class CostumeMoon
    {
        private static readonly Dictionary<int, int> kills = new Dictionary<int, int>();
        private static readonly HashSet<int> died = new HashSet<int>();
        private static bool wasActive;

        private static bool Active()
        {
            World w = GameManager.Instance?.World;
            return w?.aiDirector?.BloodMoonComponent != null && w.aiDirector.BloodMoonComponent.BloodMoonActive;
        }

        public static void OnKilled(ref ModEvents.SEntityKilledData _data)
        {
            if (!CostumeRewards.IsServer || !Active()) return;
            if (_data.KilledEntitiy is EntityPlayer dead) { died.Add(dead.entityId); return; }
            if (_data.KilledEntitiy is EntityZombie && _data.KillingEntity is EntityPlayer killer)
                kills[killer.entityId] = (kills.TryGetValue(killer.entityId, out int n) ? n : 0) + 1;
        }

        public static void Tick()
        {
            if (!CostumeRewards.IsServer) return;
            bool active = Active();
            if (wasActive && !active)
            {
                World w = GameManager.Instance.World;
                foreach (KeyValuePair<int, int> kv in kills)
                    if (!died.Contains(kv.Key) && w.GetEntity(kv.Key) is EntityPlayer p) CostumeRewards.Check(p, kv.Value);
                kills.Clear();
                died.Clear();
            }
            if (active && !wasActive) { kills.Clear(); died.Clear(); }
            wasActive = active;
        }
    }
}
