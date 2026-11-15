using System.Reflection;
using HarmonyLib;

namespace Attrition
{
    public class AttritionMod : IModApi
    {
        public void InitMod(Mod _modInstance)
        {
            Settings.Load(_modInstance.Path);
            SkillConfig.Load(_modInstance.Path);
            new Harmony("com.stevencnix.attrition").PatchAll(Assembly.GetExecutingAssembly());
            ModEvents.GameStartDone.RegisterHandler(OnGameStartDone);
            ModEvents.GameUpdate.RegisterHandler(MovementTracker.OnUpdate);
            ModEvents.GameUpdate.RegisterHandler(OnServerUpdate);
            Log.Out("[Attrition] Loaded");
        }

        private static void OnServerUpdate(ref ModEvents.SGameUpdateData _data)
        {
            World w = GameManager.Instance?.World;
            if (w == null || !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            Patch_NoiseMigration.Tick(w, UnityEngine.Time.deltaTime);
            PopulationMap.Tick(w, UnityEngine.Time.deltaTime);
            Siege.Tick(w);
        }

        private static void OnGameStartDone(ref ModEvents.SGameStartDoneData _data)
        {
            Zones.ClearCache();
            Zones.Init();
            SkillEngine.OnGameStart();
            Blueprints.Init();
            Spill.Clear();
            Siege.Reset();

            if (Settings.MaxAliveZombies > 0 && SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
            {
                int old = GamePrefs.GetInt(EnumGamePrefs.MaxSpawnedZombies);
                GamePrefs.Set(EnumGamePrefs.MaxSpawnedZombies, Settings.MaxAliveZombies);
                Log.Out($"[Attrition] MaxSpawnedZombies {old} -> {Settings.MaxAliveZombies}");
            }
        }
    }
}
