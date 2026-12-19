using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// A learned town under heavy attack (Hive pressure) calls zombies from the nearest other town. They set
    /// off at once, take minutes to cover the distance, and come out on the side they came from. Nothing is
    /// created: they're owed by the districts of the town that sent them. Those are far away and not loaded,
    /// so each pays its share out of its own count the next time a player comes near. What a district can
    /// send is what it had when last seen, or its usual number if nobody has been there, less what it owes.
    /// Server side, saved in Attrition_world.xml.
    /// </summary>
    public static class Reinforcements
    {
        private class Column { public long To; public Vector3 From, Target; public int Size; public float Left; public bool Arrived; }

        private const float Pace = 2.5f; // m/s
        private static readonly List<Column> columns = new List<Column>();
        private static readonly Dictionary<long, int> owed = new Dictionary<long, int>(), seen = new Dictionary<long, int>();
        private static readonly Dictionary<int, float> quietUntil = new Dictionary<int, float>(); // town -> no new call before
        private static float timer;

        public static void Tick(World w, float dt)
        {
            if (!Settings.Reinforce || !Settings.Hive || !Registry.Loaded) return;
            timer += dt;
            if (timer < 3f) return;
            float step = timer;
            timer = 0f;
            Settle(w);
            if (w.aiDirector?.BloodMoonComponent != null && w.aiDirector.BloodMoonComponent.BloodMoonActive) return;

            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (p == null || !p.Spawned || p.IsDead()) continue;
                Hive.Town t = Hive.At(p.position);
                if (t == null || !t.Real || Hive.Stage(t) < 2 || t.Pressure < Settings.ReinforcePressure) continue;
                if (quietUntil.TryGetValue(t.Id, out float q) && Time.time < q) continue;
                quietUntil[t.Id] = Time.time + Settings.ReinforceEveryMinutes * 60f;
                Call(w, t, p);
            }
            for (int i = columns.Count - 1; i >= 0; i--)
                if (!Advance(w, columns[i], step)) columns.RemoveAt(i);
        }

        private static int CanSend(long key)
        {
            if (Registry.Reclaimed.Contains(key)) return 0;
            int n = seen.TryGetValue(key, out int s) ? s : Population.Density(Usual(Registry.Districts[key]));
            return Mathf.Max(0, n - (owed.TryGetValue(key, out int o) ? o : 0));
        }

        // A little under Config/spawning.xml, so an unvisited district never owes more than it has.
        private static int Usual(Zone z) => z switch
        {
            Zone.Downtown => 60, Zone.Commercial => 30, Zone.Residential => 20, Zone.Military => 10, _ => 4
        };

        private static void Call(World w, Hive.Town t, EntityPlayer p)
        {
            Hive.Town from = Hive.Nearest(t, 2500f);
            if (from == null) return;
            int want = Mathf.Min(Settings.ReinforceMax, 10 + 10 * Hive.Stage(t)), got = 0;
            foreach (long k in from.Districts.OrderBy(k => (Contracts.CenterOf(k) - p.position).sqrMagnitude))
            {
                int n = Mathf.Min(want - got, CanSend(k) / 2);
                if (n <= 0) continue;
                owed[k] = (owed.TryGetValue(k, out int o) ? o : 0) + n;
                got += n;
                if (got >= want) break;
            }
            if (got < 5) { foreach (long k in from.Districts) if (got > 0 && owed.TryGetValue(k, out int o)) { int b = Mathf.Min(o, got); Owe(k, o - b); got -= b; } return; }
            Vector3 d = from.Center - p.position;
            d.y = 0f;
            float time = Mathf.Max(120f, d.magnitude / Pace);
            columns.Add(new Column { To = t.Anchor, From = from.Center, Target = p.position, Size = got, Left = time });
            Tell(w, t, Loc.Format("attritionReinforceComing", "The noise of this fight has carried. About {0} more are coming from the {1}. You have maybe {2} minutes.",
                Mathf.RoundToInt(got / 5f) * 5, MovingHerds.Direction(d), Mathf.Max(1, Mathf.RoundToInt(time / 60f))));
            if (Settings.Debug) Log.Out($"[Attrition] Reinforcements: {got} from town {from.Id} to town {t.Id}, {time:0} s away");
            Registry.Save();
        }

        private static void Owe(long key, int n) { if (n > 0) owed[key] = n; else owed.Remove(key); }

        private static void Tell(World w, Hive.Town t, string text)
        {
            foreach (EntityPlayer q in w.GetPlayers())
                if (q != null && Hive.At(q.position) == t) GameManager.ShowTooltipMP(q, text);
        }

        private static bool Advance(World w, Column c, float step)
        {
            if (c.Left > 0f) { c.Left -= step; return true; }
            Hive.Town t = Hive.At(Contracts.CenterOf(c.To));
            if (t == null) return false;
            // There. They come out once someone is in town to see it; until then they're waiting in it.
            EntityPlayer p = null;
            foreach (EntityPlayer q in w.GetPlayers())
                if (q != null && q.Spawned && !q.IsDead() && Hive.At(q.position) == t && (p == null || (q.position - c.Target).sqrMagnitude < (p.position - c.Target).sqrMagnitude)) p = q;
            if (p == null) return true;
            c.Left -= step;
            if (c.Left < -300f) return false; // nowhere left to come out (all reclaimed): they scatter
            Vector3 side = c.From - p.position;
            side.y = 0f;
            side.Normalize();
            Vector3 target = (c.Target - p.position).magnitude < 200f ? c.Target : p.position; // where the fight was, not where you are
            foreach (ChunkAreaBiomeSpawnData sd in Population.AreasNear(w, p.position + side * 110f, 120f))
            {
                if (c.Size <= 0) break;
                if (sd?.chunk == null || (Population.Center(sd) - new Vector3(p.position.x, 0f, p.position.z)).magnitude < 60f) continue;
                int moved = 0;
                while (moved < Mathf.Min(c.Size, 20) && Population.Give(w, sd)) moved++;
                if (moved == 0) continue;
                c.Size -= moved;
                if (!c.Arrived) { c.Arrived = true; Tell(w, t, Loc.Get("attritionReinforceHere", "They're here.")); }
                int came = Streets.SendHerd(w, sd, target, moved);
                if (Settings.Debug) Log.Out($"[Attrition] Reinforcements: {moved} reached area {sd.area.x},{sd.area.y}, {came} out now");
            }
            return c.Size > 0;
        }

        /// <summary>Districts near players: pay what they owe out of their count, then note what's left.</summary>
        private static void Settle(World w)
        {
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (p == null || !p.Spawned) continue;
                foreach (ChunkAreaBiomeSpawnData sd in Population.AreasNear(w, p.position, 250f))
                {
                    if (sd?.chunk == null) continue;
                    long key = Population.KeyOf(sd);
                    if (!Registry.Districts.ContainsKey(key)) continue;
                    Population.EnsureInit(w, sd);
                    if (owed.TryGetValue(key, out int o))
                    {
                        while (o > 0 && Population.Available(w, sd) > 0 && Population.Take(w, sd)) o--;
                        Owe(key, Population.Remaining(w, sd) <= 0 ? 0 : o);
                    }
                    seen[key] = Population.Remaining(w, sd);
                }
            }
        }

        // ---- Save ----

        private static string Pack(Dictionary<long, int> d) => string.Join(";", d.Select(k => k.Key + ":" + k.Value));

        private static void Unpack(string s, Dictionary<long, int> d)
        {
            foreach (string e in (s ?? "").Split(';'))
            {
                string[] kv = e.Split(':');
                if (kv.Length == 2 && long.TryParse(kv[0], out long k) && int.TryParse(kv[1], out int n)) d[k] = n;
            }
        }

        private static string V(Vector3 v) => string.Format(CultureInfo.InvariantCulture, "{0:0},{1:0},{2:0}", v.x, v.y, v.z);

        private static Vector3 V(string s)
        {
            string[] p = (s ?? "").Split(',');
            if (p.Length != 3) return Vector3.zero;
            float f(string x) => float.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out float r) ? r : 0f;
            return new Vector3(f(p[0]), f(p[1]), f(p[2]));
        }

        public static XElement Save() => new XElement("Reinforcements",
            new XElement("Owed", Pack(owed)), new XElement("Seen", Pack(seen)),
            columns.Select(c => new XElement("C", new XAttribute("to", c.To), new XAttribute("from", V(c.From)), new XAttribute("at", V(c.Target)),
                new XAttribute("n", c.Size), new XAttribute("left", Mathf.RoundToInt(c.Left)))));

        public static void Load(XElement el)
        {
            columns.Clear(); owed.Clear(); seen.Clear(); quietUntil.Clear(); timer = 0f;
            if (el == null) return;
            Unpack((string)el.Element("Owed"), owed);
            Unpack((string)el.Element("Seen"), seen);
            foreach (XElement c in el.Elements("C"))
                columns.Add(new Column { To = (long?)c.Attribute("to") ?? 0, From = V((string)c.Attribute("from")), Target = V((string)c.Attribute("at")),
                    Size = (int?)c.Attribute("n") ?? 0, Left = (float?)c.Attribute("left") ?? 0f });
        }
    }
}
