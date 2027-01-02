using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// What Attrition's own per-frame work costs, and what is piling up in memory. Nothing is measured until
    /// atperf is run. Work done inside Harmony patches isn't in the per-frame figure.
    /// </summary>
    public static class Perf
    {
        private const float Seconds = 5f;
        private static bool on;
        private static readonly Dictionary<string, long> ticks = new Dictionary<string, long>();
        private static readonly Dictionary<string, int> before = new Dictionary<string, int>(); // the last run's counts

        public static ModEvents.ModEventHandlerDelegate<ModEvents.SGameUpdateData> Timed(string name, ModEvents.ModEventHandlerDelegate<ModEvents.SGameUpdateData> run) =>
            (ref ModEvents.SGameUpdateData d) =>
            {
                if (!on) { run(ref d); return; }
                long from = Stopwatch.GetTimestamp();
                try { run(ref d); }
                finally { ticks[name] = (ticks.TryGetValue(name, out long t) ? t : 0) + Stopwatch.GetTimestamp() - from; }
            };

        public static bool Start()
        {
            if (on) return false;
            on = true;
            ThreadManager.StartCoroutine(Measure());
            return true;
        }

        private static IEnumerator Measure()
        {
            ticks.Clear();
            int frames = Time.frameCount, gcs = GC.CollectionCount(0);
            float from = Time.realtimeSinceStartup, worst = 0f;
            while (Time.realtimeSinceStartup - from < Seconds)
            {
                yield return null;
                worst = Mathf.Max(worst, Time.unscaledDeltaTime);
            }
            on = false;
            frames = Mathf.Max(1, Time.frameCount - frames);
            float took = Time.realtimeSinceStartup - from;
            try { Report(frames, took, worst, GC.CollectionCount(0) - gcs); }
            catch (Exception e) { Log.Warning("[Attrition] atperf: " + e.Message); }
        }

        private static void Report(int frames, float took, float worst, int gcs)
        {
            double ms(long t) => t * 1000.0 / Stopwatch.Frequency / frames;
            World w = GameManager.Instance?.World;
            Say($"{frames / took:0} FPS, {1000f * took / frames:0.0} ms a frame, worst {1000f * worst:0} ms, {gcs} garbage collections; {Time.realtimeSinceStartup / 60f:0} min since the game started");
            Say($"Attrition's updates: {ms(ticks.Values.Sum()):0.000} ms a frame. " + string.Join(", ", ticks.OrderByDescending(k => k.Value).Take(5).Select(k => $"{k.Key} {ms(k.Value):0.000}")));
            Say($"Managed memory {GC.GetTotalMemory(false) >> 20} MB" + Since("managed", (int)(GC.GetTotalMemory(false) >> 20))
                + $", entities {w?.Entities.list.Count ?? 0}, entity objects {Entity.InstanceCount}" + Since("entities", Entity.InstanceCount)
                + $", map markers {NavObjectManager.Instance.NavObjectList.Count}" + Since("markers", NavObjectManager.Instance.NavObjectList.Count));
            Bodies();
            Count<GameObject>();
            Count<Material>();
            Count<Mesh>();
            Count<Texture>();
            Count<Light>();
        }

        private static readonly string[] bodies = { "corpse1Prefab", "corpse2Prefab", "corpse3Prefab", "humanSkeletonGorePrefab" };

        /// <summary>The corpses drawn around you: blocks, so they aren't among the entities. The game's own decorations use the same models.</summary>
        private static void Bodies()
        {
            List<GameObject> all = Resources.FindObjectsOfTypeAll<GameObject>()
                .Where(o => o.activeInHierarchy && Array.Exists(bodies, n => o.name.StartsWith(n, StringComparison.Ordinal))).ToList();
            List<Renderer> drawn = all.SelectMany(o => o.GetComponentsInChildren<Renderer>()).Distinct().ToList();
            Say($"Corpses and bones loaded: {all.Count}{Since("corpses", all.Count)}, {drawn.Count} renderers, {drawn.Count(r => r.isVisible)} in view or casting shadows");
        }

        private static void Count<T>() where T : UnityEngine.Object
        {
            T[] all = Resources.FindObjectsOfTypeAll<T>();
            string kind = typeof(T).Name;
            Say($"{kind}: {all.Length}{Since(kind, all.Length)}. Most: " + string.Join(", ",
                all.GroupBy(o => o.name).OrderByDescending(g => g.Count()).Take(6).Select(g => $"{g.Key} x{g.Count()}")));
        }

        private static string Since(string what, int now)
        {
            string s = before.TryGetValue(what, out int then) ? $" ({now - then:+0;-0;0} since last time)" : "";
            before[what] = now;
            return s;
        }

        private static void Say(string line) => Log.Out("[Attrition][Perf] " + line);
    }

    /// <summary>Console: atperf. On your own game.</summary>
    public class ConsoleCmdAtPerf : ConsoleCmdAbstract
    {
        public override bool IsExecuteOnClient => true;
        public override string[] getCommands() => new[] { "atperf" };
        public override string getDescription() => "Attrition: what the mod costs each frame and what is in memory. Run it when you join and again once the game is slow";

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo) =>
            SingletonMonoBehaviour<SdtdConsole>.Instance.Output(Perf.Start()
                ? "Measuring for 5 seconds. Close the console and play on; the result goes in the log as [Attrition][Perf]."
                : "Already measuring.");
    }
}
