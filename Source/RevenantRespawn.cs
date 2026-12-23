using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Revenant death, client side: where you come back. Whatever the spawn window's button says, you
    /// wake on your bedroll; with no bedroll, beside the base's rest area (BaseSpawn); with neither, just outside the nearest trader you've found; with no
    /// trader found either, somewhere in the forest.
    ///
    /// A trader counts as found once you've been inside its compound or a quest has sent you to it.
    /// Visits are kept as player cvars (saved with the player), keyed by the trader's position.
    /// </summary>
    public static class RevenantRespawn
    {
        private const string VisitPrefix = "_at_trader_";
        private const string Forest = "pine_forest";
        private static float checkTimer;

        private static string Key(TraderArea t) => VisitPrefix + t.Position.x + "_" + t.Position.z;

        /// <summary>Client tick: remember traders the local player has walked into.</summary>
        public static void OnUpdate(ref ModEvents.SGameUpdateData _data)
        {
            if (!Settings.Revenant) return;
            checkTimer += Time.deltaTime;
            if (checkTimer < 2f) return;
            checkTimer = 0f;
            EntityPlayerLocal p = GameManager.Instance?.World?.GetPrimaryPlayer();
            if (p == null || p.IsDead() || !p.Spawned) return;
            var traders = p.world?.TraderAreas;
            if (traders == null) return;
            foreach (TraderArea t in traders)
            {
                if (t == null || !t.IsWithinProtectArea(p.position)) continue;
                string key = Key(t);
                if (p.Buffs.GetCustomVar(key) > 0f) continue;
                p.Buffs.SetCustomVar(key, 1f, _netSync: false);
                Log.Out($"[Attrition] Trader at {t.Position} found: a revenant death respawns here if you have no bedroll");
            }
        }

        private static bool Found(EntityPlayerLocal p, TraderArea t)
        {
            if (p.Buffs.GetCustomVar(Key(t)) > 0f) return true;
            var quest = p.QuestJournal?.TraderPOIs;
            if (quest == null) return false;
            foreach (Vector2 v in quest)
                if (t.IsWithinProtectArea(new Vector3(v.x, t.Position.y + t.PrefabSize.y / 2f, v.y))) return true;
            return false;
        }

        /// <summary>
        /// Where a revenant death comes back. Trader and forest spots are put high up: the respawn
        /// drops them to the ground once their chunks are loaded.
        /// </summary>
        public static SpawnPosition Choose(EntityPlayerLocal p, out string where)
        {
            SpawnPosition bed = p.GetSpawnPoint();
            if (!bed.IsUndef()) { where = "bedroll"; return bed; }
            if (BaseSpawn.RestArea(out Vector3i rest)) { where = "the base's rest area"; return BaseSpawn.Target(rest); }

            Vector3 died = p.position;
            TraderArea best = null;
            float bestD = float.MaxValue;
            var traders = p.world?.TraderAreas;
            if (traders != null)
                foreach (TraderArea t in traders)
                {
                    if (t == null || !Found(p, t)) continue;
                    float d = (Center(t) - died).sqrMagnitude;
                    if (d < bestD) { bestD = d; best = t; }
                }
            if (best != null) { where = "trader"; return OutsideTrader(best, died); }

            if (FindForest(p.world, out Vector3 spot)) { where = "forest"; return new SpawnPosition(spot, Random.Range(0f, 360f)); }
            where = "start point";
            return GameManager.Instance.GetSpawnPointList().GetRandomSpawnPosition(p.world);
        }

        private static Vector3 Center(TraderArea t) => t.Position.ToVector3() + t.PrefabSize.ToVector3() * 0.5f;

        /// <summary>A spot 4 m outside the compound's fence, on the side facing where you died.</summary>
        private static SpawnPosition OutsideTrader(TraderArea t, Vector3 from)
        {
            Vector3 c = Center(t);
            Vector3 dir = from - c;
            dir.y = 0f;
            if (dir.sqrMagnitude < 1f) dir = Vector3.forward;
            dir.Normalize();
            float hx = t.ProtectSize.x * 0.5f + 4f, hz = t.ProtectSize.z * 0.5f + 4f;
            // Scale the direction out to the edge of the padded box.
            float s = Mathf.Min(Mathf.Abs(dir.x) > 1e-4f ? hx / Mathf.Abs(dir.x) : float.MaxValue,
                                Mathf.Abs(dir.z) > 1e-4f ? hz / Mathf.Abs(dir.z) : float.MaxValue);
            Vector3 pos = c + dir * s;
            pos.y = 250f;
            return new SpawnPosition(pos, Quaternion.LookRotation(-dir).eulerAngles.y);
        }

        /// <summary>A random spot in the forest biome, away from the map edge, buildings and traders.</summary>
        private static bool FindForest(World w, out Vector3 pos)
        {
            pos = Vector3.zero;
            if (w == null || !w.GetWorldExtent(out Vector3i min, out Vector3i max)) return false;
            const int margin = 250;
            if (max.x - min.x <= 2 * margin || max.z - min.z <= 2 * margin) return false;
            for (int i = 0; i < 400; i++)
            {
                int x = Random.Range(min.x + margin, max.x - margin);
                int z = Random.Range(min.z + margin, max.z - margin);
                BiomeDefinition b = w.GetBiomeInWorld(x, z);
                if (b == null || b.m_sBiomeName != Forest) continue;
                var probe = new Vector3(x, 60f, z);
                if (w.GetPOIAtPosition(probe) != null) continue;
                if (w.GetTraderAreaAt(new Vector3i(x, 60, z)) != null) continue;
                pos = new Vector3(x + 0.5f, 250f, z + 0.5f);
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// A revenant death leaves you no choice of where to wake, so the spawn window shows only its plain
    /// Respawn button: it's the one vanilla shows when you have neither a bedroll nor a backpack.
    /// </summary>
    [HarmonyPatch(typeof(XUiC_SpawnSelectionWindow), nameof(XUiC_SpawnSelectionWindow.GetBindingValueInternal))]
    public static class Patch_RevenantSpawnButtons
    {
        public static void Postfix(XUiC_SpawnSelectionWindow __instance, ref string _value, string _bindingName)
        {
            if (!Settings.Revenant || __instance.bEnteringGame) return;
            if (_bindingName == "hasBedroll" || _bindingName == "hasBackpack") _value = "False";
        }
    }

    /// <summary>A revenant death ignores the spawn window's choice: see RevenantRespawn.</summary>
    [HarmonyPatch(typeof(PlayerMoveController), nameof(PlayerMoveController.FindRespawnSpawnPointRoutine))]
    public static class Patch_RevenantRespawn
    {
        public static void Prefix(PlayerMoveController __instance, ref SpawnMethod _method, ref SpawnPosition _spawnTarget)
        {
            if (!Settings.Revenant || __instance.respawnReason != RespawnType.Died) return;
            EntityPlayerLocal p = __instance.entityPlayerLocal;
            if (p == null) return;
            SpawnPosition at = RevenantRespawn.Choose(p, out string where);
            if (at.IsUndef()) return;
            _method = SpawnMethod.OnBedRoll; // "use this spot as it is"
            _spawnTarget = at;
            Log.Out($"[Attrition] Revenant death: respawning at {where} {at.position.ToCultureInvariantString()}");
        }
    }
}
