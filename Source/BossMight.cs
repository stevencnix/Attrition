using System.Collections.Generic;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// What makes every boss a fight, whatever you bring. It can only be worn down so fast: past that, all but a
    /// little of each hit is lost, and far more gets through while its weak point is open, so knowing how to beat
    /// it counts for more than the gun. Shots from far off do little. At two thirds and one third of its health
    /// it roars: nearly nothing hurts it for 4 s, whoever is near is struck with terror, the neighbourhood comes
    /// running, and it's faster and stronger from then on. Run from it and it heals, all of it in a minute and a half.
    /// Endure runs wherever the hit is worked out: each player's own game keeps its own hits within the limit, and the
    /// server holds all of them together to one (Share), half as high again for each more player in the fight.
    /// The rest is server side.
    /// </summary>
    public static class BossMight
    {
        private const string Roaring = "buffAttritionBossRoar", Dread = "buffAttritionDread", Terror = "buffAttritionTerror";
        private const float PerSecond = 0.005f, PerSecondOpen = 0.018f; // share of its full health
        private const float Saved = 5f;   // seconds' worth a burst can use up at once
        private const float Beyond = 0.04f; // of a hit past the limit

        private const float Reach = 45f, HealAfter = 8f; // nobody this close for this long, or it has lost you: it heals
        public const float FullHeal = 90f; // seconds, from next to nothing

        private class Wear { public float Used, At; }
        private static readonly Dictionary<int, Wear> worn = new Dictionary<int, Wear>();

        public static int Endure(EntityAlive e, DamageSource s, int strength, bool open)
        {
            if (strength <= 0) return strength;
            float hit = strength;
            Entity from = e.world.GetEntity(s.getEntityId());
            if (from != null) hit *= Mathf.Lerp(1f, 0.3f, Mathf.InverseLerp(20f, 45f, (from.position - e.position).magnitude));
            if (e.Buffs.HasBuff(Roaring)) hit *= 0.1f;

            return Spend(e, hit, open);
        }

        private static int Spend(EntityAlive e, float hit, bool open)
        {
            float now = Time.time, rate = e.GetMaxHealth() * (open ? PerSecondOpen : PerSecond) / Settings.BossesToughness;
            if (!e.world.IsRemote()) rate *= 1f + 0.5f * Mathf.Max(0, Fighters(e) - 1);
            if (!worn.TryGetValue(e.entityId, out Wear w)) worn[e.entityId] = w = new Wear { At = now };
            w.Used = Mathf.Max(0f, w.Used - (now - w.At) * rate);
            w.At = now;
            float full = Mathf.Min(hit, Mathf.Max(0f, rate * Saved - w.Used));
            w.Used += full;
            return Mathf.Max(1, Mathf.RoundToInt(full + (hit - full) * Beyond));
        }

        private static int Fighters(EntityAlive e)
        {
            int n = 0;
            foreach (EntityPlayer p in e.world.GetPlayers())
                if (p != null && p.Spawned && !p.IsDead() && (p.position - e.position).sqrMagnitude < 60f * 60f) n++;
            return n;
        }

        /// <summary>Server: a hit another player's game has worked out. It comes out of the same limit as everybody else's.</summary>
        public static void Share(EntityAlive e, ref DamageResponse hit, bool open)
        {
            if (hit.Strength <= 0) return;
            // Their game may have it nearly dead when others have just hit it, or it has just healed.
            if (hit.Fatal && e.Health <= e.GetMaxHealth() * 0.1f / Mathf.Min(1f, Settings.BossesToughness)) return;
            hit.Strength = Spend(e, hit.Strength, open);
            hit.Fatal = hit.Strength >= e.Health;
        }

        /// <summary>Each second while it's in the world.</summary>
        public static void Tick(World w, Bosses.Record r, EntityAlive e, EntityPlayer prey, float now)
        {
            if (!r.Ready) return;
            float gap = float.MaxValue;
            foreach (EntityPlayer p in w.GetPlayers())
                if (p != null && p.Spawned && !p.IsDead()) gap = Mathf.Min(gap, (p.position - e.position).magnitude);
            if (prey != null)
            {
                if (gap < Reach) r.Fought = now;
                foreach (EntityPlayer p in w.GetPlayers())
                    if (p != null && p.Spawned && (p.position - e.position).sqrMagnitude < Reach * Reach) r.Helpers.Add(p.entityId);
                foreach (EntityPlayer p in w.GetPlayers())
                    if (p != null && p.Spawned && !p.IsDead() && (p.position - e.position).sqrMagnitude < 22f * 22f) p.Buffs.AddBuff(Dread);
                if (r.Rage == 0) { r.Rage = 1; r.FightFrom = now; Roar(w, e, false); }
            }
            if (now - r.Fought > HealAfter && r.Health < 1f && Settings.BossesHeal > 0f)
            {
                if (!r.Heals) { r.Heals = true; BossMoves.Tell(w, e, Loc.Format("attritionBossHeals", "{0} is healing. Get back in the fight, or it starts over.", Bosses.Name(r)), 160f); }
                e.Health = Mathf.Min(e.GetMaxHealth(), e.Health + Mathf.Max(1, Mathf.RoundToInt(e.GetMaxHealth() * Settings.BossesHeal / FullHeal)));
                if (e.Health >= e.GetMaxHealth()) r.Helpers.Clear(); // the fight starts over
                if (r.Rage > 1 && r.Health > 0.95f) // rested: calm again, and it can rage again
                {
                    r.Rage = 1;
                    e.Buffs.RemoveBuff("buffAttritionBossRage1");
                    e.Buffs.RemoveBuff("buffAttritionBossRage2");
                }
                return;
            }
            r.Heals = false;

            if (r.Rage < 1 || r.Rage > 2 || r.Health > (r.Rage == 1 ? 0.66f : 0.33f)) return;
            e.Buffs.AddBuff(r.Rage == 1 ? "buffAttritionBossRage1" : "buffAttritionBossRage2");
            BossMoves.Tell(w, e, r.Rage == 1
                ? Loc.Format("attritionBossRage1", "{0} is enraged, and the dead are answering it.", Bosses.Name(r))
                : Loc.Format("attritionBossRage2", "{0} won't die quietly. It's faster, stronger, and everything nearby is coming.", Bosses.Name(r)));
            Roar(w, e, true);
            Streets.CallIn(w, e.position, 160f, r.Rage == 1 ? 8 : 14, 900, true);
            r.Rage++;
        }

        private static void Roar(World w, EntityAlive e, bool full)
        {
            e.PlayOneShot("gracealert");
            e.PlayOneShot("demolitionzalert");
            if (full) e.Buffs.AddBuff(Roaring);
            foreach (EntityPlayer p in w.GetPlayers())
                if (p != null && p.Spawned && !p.IsDead() && (p.position - e.position).sqrMagnitude < 30f * 30f) p.Buffs.AddBuff(Terror);
        }

        public static void Clear() => worn.Clear();
    }
}
