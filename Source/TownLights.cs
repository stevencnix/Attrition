using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Town lights (settings.xml &lt;TownLights&gt;): while a building has power (the town grid until the power
    /// cuts, then a running substation or electric company in reach), a share of its lights come on at night;
    /// with no power they're all dark. Trader compounds keep their own power and are left alone, and a light a
    /// player switched keeps the player's choice while there's power.
    ///
    /// Only what the client draws changes: the light block's stored state is never written, so nothing is
    /// saved or sent. The game redraws a light when its chunk loads (the patch below applies there), and this
    /// refreshes the loaded ones a few hundred per frame when night falls or lifts or the power changes.
    /// </summary>
    public static class TownLights
    {
        public const string Index = "POILight"; // the game's own list of building lights per chunk
        private static readonly Queue<Vector3i> pending = new Queue<Vector3i>();
        private static int lastSig = int.MinValue;
        private static float timer;
        private static World lastWorld;

        public static bool Active => Settings.Utilities && Settings.TownLights;

        /// <summary>What a building light at pos should show: true on, false off, null as the game has it.</summary>
        public static bool? Desired(World w, Vector3i pos, BlockValue bv)
        {
            if (!Active || Utilities.PowerOffDay <= 0 || w == null) return null; // a client before its first sync
            if (w.GetTraderAreaAt(pos) != null) return null;
            if (!Utilities.PowerAt(pos.ToVector3())) return false;
            bool switched = ((bv.meta & 2) != 0) != ((bv.meta & 1) != 0); // a player changed it from the building's own state
            if (switched || !w.IsDark()) return null;
            return Share(pos) < Settings.TownLightsShare;
        }

        /// <summary>A stable 0..1 per position, so the same windows light up every night.</summary>
        private static float Share(Vector3i p)
        {
            unchecked
            {
                uint h = (uint)(p.x * 73856093 ^ p.y * 19349663 ^ p.z * 83492791);
                h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                return (h & 0xFFFF) / 65536f;
            }
        }

        public static void OnUpdate(ref ModEvents.SGameUpdateData _data)
        {
            World w = GameManager.Instance?.World;
            if (w != lastWorld) { pending.Clear(); lastSig = int.MinValue; lastWorld = w; }
            if (w?.GetPrimaryPlayer() == null || !Active) return; // drawing only: nothing to do on a dedicated server

            timer += Time.deltaTime;
            if (timer >= 1f)
            {
                timer = 0f;
                int sig = Signature(w);
                if (sig != lastSig) { lastSig = sig; QueueLoaded(w); }
            }
            for (int n = 0; n < 200 && pending.Count > 0; n++)
            {
                Vector3i pos = pending.Dequeue();
                BlockValue bv = w.GetBlock(pos);
                if (bv.Block is BlockLight bl) bl.updateLightState(w, pos, bv);
            }
        }

        /// <summary>Changes whenever any light's answer could: dark or not, the grid, and which power plants run.</summary>
        private static int Signature(World w)
        {
            unchecked
            {
                int s = (w.IsDark() ? 1 : 0) | (Utilities.GridOn ? 2 : 0) | (Utilities.PowerOffDay > 0 ? 4 : 0);
                foreach (Facility f in Facilities.All.Values)
                    if (f.Power && f.Running) s = s * 31 + f.Id;
                return s;
            }
        }

        private static void QueueLoaded(World w)
        {
            pending.Clear();
            List<Chunk> chunks = w.ChunkCache?.GetChunkArrayCopySync();
            if (chunks == null) return;
            foreach (Chunk c in chunks)
            {
                if (c?.IndexedBlocks == null || !c.IndexedBlocks.TryGetValue(Index, out List<Vector3i> list)) continue;
                Vector3i origin = c.worldPosIMin;
                foreach (Vector3i local in list) pending.Enqueue(origin + local);
            }
        }
    }

    /// <summary>Show the town's answer instead of the stored state (only when redrawing, never when a player switches it).</summary>
    [HarmonyPatch(typeof(BlockLight), nameof(BlockLight.updateLightState))]
    public static class Patch_TownLights
    {
        public static void Prefix(BlockLight __instance, WorldBase _world, Vector3i _blockPos, ref BlockValue _blockValue, bool _bSwitchLight)
        {
            if (_bSwitchLight || !TownLights.Active || __instance.IndexName != TownLights.Index || !(_world is World w)) return;
            bool? want = TownLights.Desired(w, _blockPos, _blockValue);
            if (want.HasValue) _blockValue.meta = (byte)((_blockValue.meta & ~2) | (want.Value ? 2 : 0));
        }
    }
}
