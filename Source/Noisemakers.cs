using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Noisemakers: items that make a noise where they land, to pull a street's zombies away from where
    /// you want to go. Throw one (or drop it to set it down); once it has come to rest it waits Delay
    /// seconds, then every Every seconds for For seconds it plays Sound there and is heard as a noise
    /// of Noise (Hearing.Alert: awake zombies in range come to look, loud ones bring herds and call in
    /// zombies from the streets around). UsedUp items are gone afterwards (firecrackers); the rest stay
    /// on the ground to be picked up again (an alarm clock). A stack of more than one dropped together
    /// does nothing, so dropping your whole stack by mistake doesn't set them all off.
    /// items.xml: property class="AttritionNoisemaker" with Noise, Delay, Every, For, Sound, UsedUp.
    /// Server side.
    /// </summary>
    public static class Noisemakers
    {
        private class Spec
        {
            public float Noise = 60f, Delay = 2f, Every = 1f, For = 10f;
            public string Sound = "";
            public bool UsedUp = true;
        }

        private class Live
        {
            public Spec Spec;
            public float Landed = -1f, Next;
        }

        private static readonly Dictionary<int, Spec> specs = new Dictionary<int, Spec>(); // by item type; null = not a noisemaker
        private static readonly Dictionary<int, Live> live = new Dictionary<int, Live>();   // by entity id
        private static float lastPrune;

        private static Spec SpecFor(ItemClass ic)
        {
            if (ic == null) return null;
            if (specs.TryGetValue(ic.Id, out Spec s)) return s;
            s = null;
            if (ic.Properties != null && ic.Properties.Classes.TryGetValue("AttritionNoisemaker", out DynamicProperties p))
            {
                s = new Spec();
                p.ParseFloat("Noise", ref s.Noise);
                p.ParseFloat("Delay", ref s.Delay);
                p.ParseFloat("Every", ref s.Every);
                p.ParseFloat("For", ref s.For);
                p.ParseString("Sound", ref s.Sound);
                p.ParseBool("UsedUp", ref s.UsedUp);
                s.Every = Mathf.Max(0.25f, s.Every);
            }
            specs[ic.Id] = s;
            return s;
        }

        public static void Tick(EntityItem item)
        {
            if (!Settings.Noisemakers || item == null || item.isEntityRemote || item.IsDead()) return;
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            ItemStack stack = item.itemStack;
            if (stack == null || stack.IsEmpty() || stack.count != 1) return;
            Spec spec = SpecFor(ItemClass.GetForId(stack.itemValue.type));
            if (spec == null) return;

            float now = Time.time;
            if (!live.TryGetValue(item.entityId, out Live l))
            {
                if (!item.onGround) return; // still in the air
                l = new Live { Spec = spec, Landed = now, Next = now + spec.Delay };
                live[item.entityId] = l;
                item.lifetime = Mathf.Max(item.lifetime, spec.Delay + spec.For + 300f); // don't vanish mid-noise, and stay to be picked up
                if (Settings.Debug) Log.Out($"[Attrition] Noisemaker {stack.itemValue.ItemClass.Name} landed at {item.position}");
            }
            Prune(now);
            if (now < l.Next) return;
            if (now > l.Landed + spec.Delay + spec.For)
            {
                live.Remove(item.entityId);
                if (spec.UsedUp) item.SetDead();
                return;
            }
            l.Next = now + spec.Every;
            Vector3 pos = item.position + Vector3.up * 0.2f;
            if (!string.IsNullOrEmpty(spec.Sound)) Audio.Manager.BroadcastPlay(pos, spec.Sound);
            if (Settings.Hearing) Hearing.Alert(item.world, pos, spec.Noise, stack.itemValue.ItemClass.Name);
        }

        /// <summary>Forget items that were picked up or unloaded mid-noise.</summary>
        private static void Prune(float now)
        {
            if (now - lastPrune < 30f) return;
            lastPrune = now;
            World w = GameManager.Instance?.World;
            if (w == null) return;
            List<int> gone = null;
            foreach (int id in live.Keys)
                if (!(w.GetEntity(id) is EntityItem e) || e.IsDead()) (gone ??= new List<int>()).Add(id);
            if (gone != null) foreach (int id in gone) live.Remove(id);
        }

        public static void Clear() { live.Clear(); specs.Clear(); lastPrune = 0f; }
    }

    [HarmonyPatch(typeof(EntityItem), nameof(EntityItem.OnUpdateEntity))]
    public static class Patch_NoisemakerTick
    {
        public static void Postfix(EntityItem __instance) => Noisemakers.Tick(__instance);
    }
}
