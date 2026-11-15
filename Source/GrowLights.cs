using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace Attrition
{
    /// <summary>
    /// Grow lights. Vanilla crops plant and grow only with sunlight on the block above them (sun light 8
    /// of 15), so a bunker or basement can never be farmed, whatever lamps are there. With GrowLights on,
    /// the brighter of sunlight and block light (lamps, torches) counts, for planting and for growing.
    /// </summary>
    [HarmonyPatch]
    public static class Patch_GrowLights
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(BlockPlantGrowing), nameof(BlockPlantGrowing.CanPlaceBlockAt));
            yield return AccessTools.Method(typeof(BlockPlantGrowing), nameof(BlockPlantGrowing.UpdateTick));
        }

        private static readonly MethodInfo getLight = AccessTools.Method(typeof(ChunkCluster), nameof(ChunkCluster.GetLight), new[] { typeof(Vector3i), typeof(Chunk.LIGHT_TYPE) });

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code, MethodBase original)
        {
            int n = 0;
            foreach (CodeInstruction ci in code)
            {
                if ((ci.opcode == OpCodes.Callvirt || ci.opcode == OpCodes.Call) && ci.operand is MethodInfo m && m == getLight)
                {
                    n++;
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(Patch_GrowLights), nameof(Light))).MoveLabelsFrom(ci);
                    continue;
                }
                yield return ci;
            }
            if (n == 0) Log.Warning($"[Attrition] Grow lights: no light check found in {original.DeclaringType?.Name}.{original.Name} (game update?)");
        }

        public static byte Light(ChunkCluster cc, Vector3i pos, Chunk.LIGHT_TYPE type)
        {
            byte l = cc.GetLight(pos, type);
            if (!Settings.GrowLights || type != Chunk.LIGHT_TYPE.SUN) return l;
            if (InGrowRoom(pos)) return 15;
            byte b = cc.GetLight(pos, Chunk.LIGHT_TYPE.BLOCK);
            return b > l ? b : l;
        }

        /// <summary>
        /// POIs built as grow rooms (settings.xml GrowLights rooms): the Blue Sky Project bunker has a soil
        /// floor and a wall of LED panels, but the panels are dim (light 7) and it's underground, so crops
        /// there count as fully lit.
        /// </summary>
        private static bool InGrowRoom(Vector3i pos)
        {
            if (Settings.GrowRooms.Count == 0) return false;
            string name = GameManager.Instance?.World?.GetPOIAtPosition(pos.ToVector3())?.prefab?.PrefabName;
            return name != null && Settings.GrowRooms.Contains(name);
        }
    }
}
