using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Bandits and survivors. Vanilla never ticks its bandit wave timer and 3.4 has no usable human
    /// NPC bodies, so the NPCs come from an NPC pack and Attrition runs the raids and settlements.
    /// * Bandits (faction "bandits", hostile to everyone): a raiding party every few days, sized
    ///   2 + 1 per two weeks (max 6), arriving 70-110 m from a player and hunting them. They fight
    ///   zombies and survivors too.
    /// * Survivors (faction "whiteriver": neutral to you, hate zombies and bandits): a small group
    ///   lives in each district you reclaim and guards it. Lost survivors are replaced after a day.
    /// * Bandit scavenging: a container you open for the first time may already have been picked clean.
    /// </summary>
    public static class Factions
    {
        public static readonly List<string> BanditClasses = new List<string>();
        public static readonly List<string> SurvivorClasses = new List<string>();
        private static readonly HashSet<int> banditIds = new HashSet<int>();

        /// <summary>
        /// Vanilla 3.4 has no usable human NPC bodies, so bandits and survivors come from an NPC pack
        /// (e.g. 0-SCore + NPCCore). Use the classes listed in settings.xml, or find them: humans of
        /// faction "bandits" are raiders; non-hostile humans of faction "whiteriver" are survivors.
        /// </summary>
        public static void Discover()
        {
            BanditClasses.Clear(); SurvivorClasses.Clear(); banditIds.Clear();
            BanditClasses.AddRange(Settings.BanditClassList.Where(n => EntityClass.list.ContainsKey(EntityClass.FromString(n))));
            SurvivorClasses.AddRange(Settings.SurvivorClassList.Where(n => EntityClass.list.ContainsKey(EntityClass.FromString(n))));
            if (BanditClasses.Count == 0 || SurvivorClasses.Count == 0)
            {
                foreach (EntityClass ec in EntityClass.list.Dict.Values)
                {
                    string n = ec.entityClassName ?? "";
                    if (n.IndexOf("template", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (ec.Properties == null || !ec.Properties.Values.TryGetValue("Faction", out string fac)) continue;
                    if (ec.classname == null || typeof(EntityTrader).IsAssignableFrom(ec.classname)) continue;
                    if (!typeof(EntityAlive).IsAssignableFrom(ec.classname) || typeof(EntityEnemy).IsAssignableFrom(ec.classname) || typeof(EntityPlayer).IsAssignableFrom(ec.classname)) continue;
                    if (ec.Properties.Values.TryGetValue("ModelType", out string model) && model == "NpcUMA") continue;
                    if (fac == "bandits" && Settings.BanditClassList.Count == 0) BanditClasses.Add(n);
                    else if (fac == "whiteriver" && !ec.bIsEnemyEntity && Settings.SurvivorClassList.Count == 0) SurvivorClasses.Add(n);
                }
            }
            foreach (string n in BanditClasses) banditIds.Add(EntityClass.FromString(n));
            Log.Out(BanditClasses.Count + SurvivorClasses.Count == 0
                ? "[Attrition] No human NPCs found: bandit raids and settled survivors are off (install an NPC pack such as 0-SCore + NPCCore). Bandit scavenging still applies."
                : $"[Attrition] NPCs: {BanditClasses.Count} bandit classes, {SurvivorClasses.Count} survivor classes");
        }

        private static readonly Dictionary<long, List<int>> survivors = new Dictionary<long, List<int>>();
        private static readonly Dictionary<long, ulong> survivorCooldown = new Dictionary<long, ulong>();
        private static float timer;
        private static int raidHour = -1;

        public static bool IsBandit(Entity e) => e != null && banditIds.Contains(e.entityClass);

        public static EntityAlive Spawn(World w, string cls, Vector3 near, int minR, int maxR)
        {
            int id = EntityClass.FromString(cls);
            if (!EntityClass.list.ContainsKey(id)) return null;
            if (!w.GetMobRandomSpawnPosWithWater(near, minR, maxR, minR, false, out Vector3 pos)) return null;
            if (!(EntityFactory.CreateEntity(id, pos) is EntityAlive e)) return null;
            e.SetSpawnerSource(EnumSpawnerSource.Dynamic);
            w.SpawnEntityInWorld(e);
            return e;
        }

        public static void Tick(World w, float dt)
        {
            timer += dt;
            if (timer < 20f) return;
            timer = 0f;
            Raids(w);
            Survivors(w);
        }

        private static void Raids(World w)
        {
            if (!Settings.Bandits || BanditClasses.Count == 0 || w.GetPlayers().Count == 0 || w.aiDirector?.BloodMoonComponent?.BloodMoonActive == true) return;
            int day = GameUtils.WorldTimeToDays(w.worldTime);
            if (Registry.NextRaidDay < 0) Registry.NextRaidDay = Mathf.Max(day + Settings.BanditFirstDay - 1, day + 1);
            if (day < Registry.NextRaidDay) return;
            int hour = GameUtils.WorldTimeToElements(w.worldTime).Item2;
            if (raidHour < 0) raidHour = Random.Range(9, 17);
            if (hour < raidHour) return;

            var players = w.GetPlayers();
            EntityPlayer target = players[Random.Range(0, players.Count)];
            if (Census.IsReclaimedAt(w, target.position)) return; // survivors keep them off reclaimed ground; try later

            int size = Mathf.Min(Settings.BanditMaxGroup, 2 + day / 14);
            int spawned = 0;
            for (int i = 0; i < size; i++)
            {
                EntityAlive b = Spawn(w, BanditClasses[Random.Range(0, BanditClasses.Count)], target.position, 70, 110);
                if (b == null) continue;
                b.SetInvestigatePosition(target.position, 6000);
                spawned++;
            }
            if (spawned == 0) return;
            Registry.Raids++;
            Registry.NextRaidDay = day + Random.Range(Settings.BanditIntervalMin, Settings.BanditIntervalMax + 1);
            raidHour = -1;
            Registry.Save();
            GameManager.ShowTooltipMP(target, Loc.Get("attritionRaid", "Voices on the wind. Raiders are coming for what you have."), "ui_denied");
            if (Settings.Debug) Log.Out($"[Attrition] Bandit raid of {spawned} on {target.EntityName}; next on day {Registry.NextRaidDay}");
        }

        private static void Survivors(World w)
        {
            if (!Settings.Survivors || SurvivorClasses.Count == 0) return;
            foreach (EntityPlayer p in w.GetPlayers())
            {
                ChunkAreaBiomeSpawnData sd = Population.AreaAt(w, p.position);
                if (sd == null || !Population.HasFlag(sd, Population.ReclaimedKey)) continue;
                long key = Population.KeyOf(sd);
                if (!survivors.TryGetValue(key, out var ids)) survivors[key] = ids = new List<int>();
                int before = ids.Count;
                ids.RemoveAll(id => !(w.GetEntity(id) is EntityAlive e) || e.IsDead());
                if (ids.Count < before) survivorCooldown[key] = w.worldTime + 24000; // someone was lost: a day to replace
                if (ids.Count > 0) continue;
                if (survivorCooldown.TryGetValue(key, out ulong until) && w.worldTime < until) continue;

                int n = Random.Range(Settings.SurvivorsMin, Settings.SurvivorsMax + 1);
                for (int i = 0; i < n; i++)
                {
                    EntityAlive s = Spawn(w, SurvivorClasses[Random.Range(0, SurvivorClasses.Count)], Population.Center(sd) + Vector3.up * p.position.y, 10, 35);
                    if (s != null) ids.Add(s.entityId);
                }
                if (ids.Count > 0 && Settings.Debug) Log.Out($"[Attrition] {ids.Count} survivors settled in reclaimed area {sd.area.x},{sd.area.y}");
            }
        }

        public static void Reset() { survivors.Clear(); survivorCooldown.Clear(); raidHour = -1; }

        /// <summary>Chance that an unopened container here was already picked clean by bandits.</summary>
        public static float ScavengeChance(World w, Vector3 pos)
        {
            if (!Settings.BanditScavenge) return 0f;
            ChunkAreaBiomeSpawnData sd = Population.AreaAt(w, pos);
            if (sd == null || Population.HasFlag(sd, Population.ReclaimedKey)) return 0f;
            float zone = Population.ZoneOf(w, sd) switch
            {
                Zone.Downtown => 1f, Zone.Commercial => 1f, Zone.Residential => 0.8f,
                Zone.Rural => 0.5f, Zone.Military => 0.3f, _ => 0.2f,
            };
            int day = GameUtils.WorldTimeToDays(w.worldTime);
            return Mathf.Min(Settings.ScavengeMax, Settings.ScavengePerDay * day) * zone;
        }
    }

    /// <summary>"Someone got here first."</summary>
    [HarmonyPatch(typeof(LootManager), nameof(LootManager.LootContainerOpened))]
    public static class Patch_BanditScavenge
    {
        public static bool Prefix(LootManager __instance, TEFeatureStorage _tileEntity, int _entityIdThatOpenedIt)
        {
            World w = GameManager.Instance?.World;
            if (w == null || !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return true;
            if (_tileEntity == null || _tileEntity.ItemGrid.Touched || !_tileEntity.IsEmpty() || _tileEntity.isQuestLoot) return true;
            Vector3 pos = _tileEntity.ToWorldPos().ToVector3();
            if (Random.value >= Factions.ScavengeChance(w, pos)) return true;

            _tileEntity.ItemGrid.Touch();
            _tileEntity.SetModified();
            if (w.GetEntity(_entityIdThatOpenedIt) is EntityPlayer p)
                GameManager.ShowTooltipMP(p, Loc.Get("attritionScavenged", "Someone got here first."));
            return false;
        }
    }

    [HarmonyPatch(typeof(EntityAlive), nameof(EntityAlive.OnEntityDeath))]
    public static class Hook_BanditDeath
    {
        public static void Postfix(EntityAlive __instance)
        {
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer && Factions.IsBandit(__instance)) Registry.BanditsKilled++;
        }
    }
}
