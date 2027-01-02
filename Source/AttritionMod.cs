using System.Reflection;
using HarmonyLib;

namespace Attrition
{
    public class AttritionMod : IModApi
    {
        public static string ModPath;

        public void InitMod(Mod _modInstance)
        {
            ModPath = _modInstance.Path;
            Team.Version = _modInstance.VersionString ?? "?";
            Settings.Load(_modInstance.Path);
            SkillConfig.Load(_modInstance.Path);
            CostumeRewards.Load(_modInstance.Path);
            var harmony = new Harmony("com.stevencnix.attrition");
            harmony.PatchAll(Assembly.GetExecutingAssembly());
            Katana.Install(harmony, _modInstance.Path);
            ModEvents.GameStartDone.RegisterHandler(OnGameStartDone);
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("OnJoinUpdate", OnJoinUpdate)); // first: the rest count on what it sets up
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("MovementTracker.OnUpdate", MovementTracker.OnUpdate));
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("OnServerUpdate", OnServerUpdate));
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("PopulationMap.OnUpdate", PopulationMap.OnUpdate));
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("BossMap.OnUpdate", BossMap.OnUpdate));
            ModEvents.EntityKilled.RegisterHandler(Bodies.OnKilled);
            ModEvents.EntityKilled.RegisterHandler(Hive.OnKilled);
            ModEvents.EntityKilled.RegisterHandler(Hunt.OnKilled);
            ModEvents.EntityKilled.RegisterHandler(Provoked.OnKilled);
            ModEvents.EntityKilled.RegisterHandler(CostumeMoon.OnKilled);
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("TimerWatchdog.OnUpdate", TimerWatchdog.OnUpdate));
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("PlaytestLog.OnUpdate", PlaytestLog.OnUpdate));
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("RevenantRespawn.OnUpdate", RevenantRespawn.OnUpdate));
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("Ambience.OnUpdate", Ambience.OnUpdate));
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("EarlyHunger.OnUpdate", EarlyHunger.OnUpdate));
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("Team.OnUpdate", Team.OnUpdate));
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("Team.OnMarkerUpdate", Team.OnMarkerUpdate));
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("Downed.OnUpdate", Downed.OnUpdate));
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("RaidLayout.OnUpdate", RaidLayout.OnUpdate));
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("RaidLoot.OnUpdate", RaidLoot.OnUpdate));
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("BlueprintShare.OnUpdate", BlueprintShare.OnUpdate));
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("ChatFade.OnUpdate", ChatFade.OnUpdate));
            ModEvents.WorldShuttingDown.RegisterHandler(Registry.OnWorldShuttingDown);
            ModEvents.WorldShuttingDown.RegisterHandler(HomeBase.OnWorldShuttingDown);
            ModEvents.PlayerSpawnedInWorld.RegisterHandler(HomeBase.OnSpawned);
            ModEvents.PlayerSpawnedInWorld.RegisterHandler(CostumeRewards.OnSpawned);
            ModEvents.GameUpdate.RegisterHandler(Perf.Timed("ClaimStorage.Tick", (ref ModEvents.SGameUpdateData _d) => ClaimStorage.Tick()));
            Compatibility.Check();
            Log.Out("[Attrition] Loaded");
        }

        private static int lastSaveDay = -1;

        private static void OnServerUpdate(ref ModEvents.SGameUpdateData _data)
        {
            World w = GameManager.Instance?.World;
            if (w == null || !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            float dt = UnityEngine.Time.deltaTime;
            InUse.Tick();
            Patch_NoiseMigration.Tick(w, dt);
            Bodies.Tick(w, dt);
            Appliances.Tick(w);
            Siege.Tick(w, dt);
            Streets.Tick(w, dt);
            MovingHerds.Tick(w, dt);
            Herds.Tick(w, dt);
            Stealth.Tick(w, dt);
            Hunt.Tick(w, dt);
            Hive.Tick(w, dt);
            Reinforcements.Tick(w, dt);
            Bosses.Tick(w, dt);
            Provoked.Tick(w, dt);
            BossShots.Update(w, dt);
            Tactics.Tick(w, dt);
            Piles.Tick(w, dt);
            Regrowth.Tick(w, dt);
            if (Registry.Loaded) Revenants.Tick(w, dt);
            int day = GameUtils.WorldTimeToDays(w.worldTime);
            if (day != lastSaveDay) { if (lastSaveDay >= 0 && Registry.Loaded) Registry.Save(); lastSaveDay = day; }
            Arrivals.Tick(w);
            Team.Tick(w, dt);
            BlueprintShare.Tick(w, dt);
            AreaSync.Tick(w, dt);
            HomeBase.Tick(w, dt);
            CostumeMoon.Tick();
        }

        private static bool joining;

        /// <summary>
        /// On someone else's server this comes before the server has sent its items, skills and recipes, so
        /// there's nothing to set up from yet: wait for them (<see cref="OnJoinUpdate"/>).
        /// </summary>
        private static void OnGameStartDone(ref ModEvents.SGameStartDoneData _data)
        {
            joining = !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer;
            if (joining) { ThreadManager.StartCoroutine(BossLook.WarmSlowly()); return; }
            BossLook.Warm();
            Begin();
        }

        private static void OnJoinUpdate(ref ModEvents.SGameUpdateData _data)
        {
            if (!joining) return;
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsConnected) { joining = false; return; }
            if (!WorldStaticData.AllConfigsReceivedAndLoaded() || ItemClass.list == null || Progression.ProgressionClasses == null) return;
            joining = false;
            Begin();
            Log.Out("[Attrition] Joined: set up from the server's files");
        }

        private static void Begin()
        {
            Zones.ClearCache();
            Population.ClearCache();
            Zones.Init();
            SkillEngine.OnGameStart();
            Blueprints.Init();
            Spill.Clear();
            Appliances.Clear();
            Plumbing.Clear();
            Jars.Clear();
            InUse.Clear();
            Siege.Reset();
            Streets.Reset();
            MovingHerds.Reset();
            Herds.Reset();
            BloodMoonDraws.Reset();
            XPFeed.Clear();
            Patch_Hearing.Clear();
            Stealth.Clear();
            Hunt.Clear();
            Tactics.Clear();
            Piles.Clear();
            Noisemakers.Clear();
            Bodies.Clear();
            Arrivals.Reset();
            AreaCache.Clear();
            Team.Clear();
            BlueprintShare.Clear();
            Downed.Clear();
            HomeBase.Clear();
            Registry.Init(GameManager.Instance.World);
            HomeBase.Begin(GameManager.Instance.World);
            CostumeProgress.Load();
            Katana.Preload();

            if (Settings.MaxAliveZombies > 0 && SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
            {
                int old = GamePrefs.GetInt(EnumGamePrefs.MaxSpawnedZombies);
                GamePrefs.Set(EnumGamePrefs.MaxSpawnedZombies, Settings.MaxAliveZombies);
                Log.Out($"[Attrition] MaxSpawnedZombies {old} -> {Settings.MaxAliveZombies}");
            }
        }
    }
}
