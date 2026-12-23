using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// The base's rest area is a bed for everyone on the server: whoever dies with no bedroll of their own wakes
    /// beside it. On the player's own game, from where the server says the rest area stands (CampWorkshop.View). It
    /// counts once its core is down inside a land claim, set up or not.
    /// </summary>
    public static class BaseSpawn
    {
        private static Vector3i? pending; // the rest area this respawn is going to

        /// <summary>Where the base's rest area stands, if it's down in a land claim.</summary>
        public static bool RestArea(out Vector3i at)
        {
            at = Vector3i.zero;
            if (!CampWorkshop.View.Kinds.TryGetValue(CampBase.Rest, out CampWorkshop.KindView k) || !k.Placed) return false;
            at = k.At;
            return CampBase.AtHome(at.ToVector3()); // its land claim still stands
        }

        /// <summary>Respawning at the rest area: the spot is worked out once its ground is loaded (Refine).</summary>
        public static SpawnPosition Target(Vector3i at)
        {
            pending = at;
            return new SpawnPosition(at.ToVector3() + new Vector3(0.5f, 1f, 0.5f), 0f);
        }

        /// <summary>A free place to stand next to the bed: two open cells over a solid floor, nearest first.</summary>
        public static bool Refine(World w, out Vector3 pos)
        {
            pos = Vector3.zero;
            if (!pending.HasValue || w == null) return false;
            Vector3i bed = pending.Value;
            pending = null;
            for (int r = 1; r <= 3; r++)
                for (int dy = 0; dy >= -1; dy--)
                    for (int dx = -r; dx <= r; dx++)
                        for (int dz = -r; dz <= r; dz++)
                        {
                            if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != r) continue;
                            var c = new Vector3i(bed.x + dx, bed.y + dy, bed.z + dz);
                            if (Open(w, c) && Open(w, c + Vector3i.up) && !Open(w, c + Vector3i.down))
                            {
                                pos = c.ToVector3() + new Vector3(0.5f, 0.05f, 0.5f);
                                return true;
                            }
                        }
            return false; // no room beside it: on the bed then
        }

        private static bool Open(World w, Vector3i c)
        {
            BlockValue b = w.GetBlock(c);
            return b.isair || !b.Block.IsCollideMovement;
        }

        public static void Clear() => pending = null;
    }

    /// <summary>The spawn window offers the bedroll button when the base has a rest area (revenant deaths have their own way: RevenantRespawn).</summary>
    [HarmonyPatch(typeof(XUiC_SpawnSelectionWindow), nameof(XUiC_SpawnSelectionWindow.GetBindingValueInternal))]
    public static class Patch_RestAreaBedroll
    {
        public static void Postfix(XUiC_SpawnSelectionWindow __instance, ref string _value, string _bindingName)
        {
            if (_bindingName != "hasBedroll" || Settings.Revenant || __instance.bEnteringGame || _value == "True") return;
            if (BaseSpawn.RestArea(out _)) _value = "True";
        }
    }

    /// <summary>Respawning "at your bedroll" with none of your own goes to the base's rest area.</summary>
    [HarmonyPatch(typeof(PlayerMoveController), nameof(PlayerMoveController.FindRespawnSpawnPointRoutine))]
    public static class Patch_RestAreaRespawn
    {
        public static void Prefix(PlayerMoveController __instance, ref SpawnMethod _method, ref SpawnPosition _spawnTarget)
        {
            if (Settings.Revenant || __instance.respawnReason != RespawnType.Died) return;
            if (_method != SpawnMethod.OnBedRoll && _method != SpawnMethod.NearBedroll) return;
            EntityPlayerLocal p = __instance.entityPlayerLocal;
            if (p == null || !p.GetSpawnPoint().IsUndef() || !BaseSpawn.RestArea(out Vector3i at)) return;
            _method = SpawnMethod.OnBedRoll;
            _spawnTarget = BaseSpawn.Target(at);
            Log.Out($"[Attrition] Respawning at the base's rest area {at}");
        }
    }

    /// <summary>Once the ground is loaded: stand beside the rest area, not inside it.</summary>
    [HarmonyPatch(typeof(PlayerMoveController), nameof(PlayerMoveController.findSpawnPosition))]
    public static class Patch_RestAreaSpot
    {
        public static void Postfix(PlayerMoveController __instance, SpawnMethod _spawnMethod, ref SpawnPosition __result)
        {
            if (_spawnMethod != SpawnMethod.OnBedRoll) { BaseSpawn.Clear(); return; }
            if (!BaseSpawn.Refine(__instance.entityPlayerLocal?.world, out Vector3 pos)) return;
            __result = new SpawnPosition(pos, __result.heading);
            __instance.entityPlayerLocal.SetPosition(pos); // where it already is, so the game doesn't drop you in from above
        }
    }
}
