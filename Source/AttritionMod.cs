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
            Settings.Load(_modInstance.Path);
            SkillConfig.Load(_modInstance.Path);
            new Harmony("com.stevencnix.attrition").PatchAll(Assembly.GetExecutingAssembly());
            ModEvents.GameStartDone.RegisterHandler(OnGameStartDone);
            ModEvents.GameUpdate.RegisterHandler(MovementTracker.OnUpdate);
            ModEvents.GameUpdate.RegisterHandler(OnServerUpdate);
            ModEvents.GameUpdate.RegisterHandler(PopulationMap.OnUpdate);
            ModEvents.GameUpdate.RegisterHandler(BossMap.OnUpdate);
            ModEvents.EntityKilled.RegisterHandler(Bodies.OnKilled);
            ModEvents.EntityKilled.RegisterHandler(Hive.OnKilled);
            ModEvents.EntityKilled.RegisterHandler(Hunt.OnKilled);
            ModEvents.GameUpdate.RegisterHandler(TimerWatchdog.OnUpdate);
            ModEvents.GameUpdate.RegisterHandler(PlaytestLog.OnUpdate);
            ModEvents.GameUpdate.RegisterHandler(RevenantRespawn.OnUpdate);
            ModEvents.GameUpdate.RegisterHandler(Ambience.OnUpdate);
            ModEvents.GameUpdate.RegisterHandler((ref ModEvents.SGameUpdateData _d) => ClaimStorage.Tick());
            Compatibility.Check();
            Log.Out("[Attrition] Loaded");
        }

        private static int lastSaveDay = -1;

        private static void OnServerUpdate(ref ModEvents.SGameUpdateData _data)
        {
            World w = GameManager.Instance?.World;
            if (w == null || !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            float dt = UnityEngine.Time.deltaTime;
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
            BossShots.Update(w, dt);
            Tactics.Tick(w, dt);
            Piles.Tick(w, dt);
            Regrowth.Tick(w, dt);
            if (Registry.Loaded) Revenants.Tick(w, dt);
            int day = GameUtils.WorldTimeToDays(w.worldTime);
            if (day != lastSaveDay) { if (lastSaveDay >= 0 && Registry.Loaded) Registry.Save(); lastSaveDay = day; }
            Arrivals.Tick(w);
            AreaSync.Tick(w, dt);
        }

        private static void OnGameStartDone(ref ModEvents.SGameStartDoneData _data)
        {
            Zones.ClearCache();
            Population.ClearCache();
            Zones.Init();
            BossLook.Warm();
            SkillEngine.OnGameStart();
            Blueprints.Init();
            Spill.Clear();
            Appliances.Clear();
            Plumbing.Clear();
            Jars.Clear();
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
            Registry.Init(GameManager.Instance.World);

            if (Settings.MaxAliveZombies > 0 && SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
            {
                int old = GamePrefs.GetInt(EnumGamePrefs.MaxSpawnedZombies);
                GamePrefs.Set(EnumGamePrefs.MaxSpawnedZombies, Settings.MaxAliveZombies);
                Log.Out($"[Attrition] MaxSpawnedZombies {old} -> {Settings.MaxAliveZombies}");
            }
        }
    }
}
