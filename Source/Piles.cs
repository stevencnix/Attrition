using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Enough zombies at the foot of something they can't get up heap themselves against it and climb over each
    /// other, over the top. The game has no such thing: its zombies only jump, or break what's in the way.
    ///
    /// A pile is a set of places against a wall, in layers that narrow towards the top. Zombies run in and fill
    /// them from the bottom; with the top layer held, the rest run up over them and over the edge. Kill one in
    /// it and everyone above sinks a place; knock them down (a blast) and the heap comes apart. How many it
    /// takes grows with the height: 2 for 2 m, 5 for 3 m, 9 for 4 m, 20 for 6 m, and at least one more to go over.
    ///
    /// While one is in a pile, we move it and the game's own steering stands still. It goes back to the game
    /// the moment it's over, hit down, dead, or the pile ends. Server side; clients see where it is as always.
    ///
    /// A rush: with enough of them after one player, they all run.
    /// </summary>
    public static class Piles
    {
        private const float Layer = 0.95f, Reach = 1.5f, Low = 1.8f; // height a layer adds; what the top one can pull itself up; less than this they jump
        private const int Wall = BossShots.Solid;

        private enum Stage { Come, Hold, Climb, Over }

        private class Member { public EntityAlive Z; public int Id; public Stage At; public float Since, Aside; }

        private class Pile
        {
            public EntityPlayer Player;
            public Vector3 Foot, Out, Along, Top, Over; // at the wall's foot; away from the wall; sideways; just above the edge; where to stand beyond it
            public float High, Started, Alive, NextUp, NextLook;
            public int Layers, Need, Went;
            public readonly List<Member> In = new List<Member>(); // in order of arrival: an earlier one is never above a later one

            public float Width => 0.35f + 0.42f * (Layers - 1);
        }

        private static readonly List<Pile> piles = new List<Pile>();
        private static readonly Dictionary<int, Pile> pileOf = new Dictionary<int, Pile>();
        private static readonly Dictionary<int, float> rest = new Dictionary<int, float>(); // just been in one: leave it be until then
        private static readonly List<KeyValuePair<Vector3, float>> spent = new List<KeyValuePair<Vector3, float>>(); // no new pile here until then
        private static readonly HashSet<int> rushed = new HashSet<int>(); // players with a crowd after them
        private static readonly Dictionary<int, float> knew = new Dictionary<int, float>(); // when it last had a player for its target by itself
        private static readonly Dictionary<int, float> told = new Dictionary<int, float>(); // its target is our doing until then
        private static readonly List<Entity> near = new List<Entity>();
        private static readonly List<EntityAlive> after = new List<EntityAlive>();
        private static float timer, nextWord;

        public static bool Any => pileOf.Count > 0;
        public static bool Has(EntityAlive z) => pileOf.ContainsKey(z.entityId);

        /// <summary>Runs, whatever the hour, since a crowd is after the same player.</summary>
        public static bool Rushes(EntityAlive z) => rushed.Count > 0 && z.GetAttackTarget() is EntityPlayer p && rushed.Contains(p.entityId);

        // ---- Who, and where ----

        public static void Tick(World w, float dt)
        {
            timer += dt;
            if (timer < 0.25f) return;
            timer = 0f;
            rushed.Clear();
            float now = Time.time;
            if (!Settings.Piles)
            {
                for (int i = piles.Count - 1; i >= 0; i--) End(piles[i], null);
                return;
            }
            for (int i = spent.Count - 1; i >= 0; i--) if (now > spent[i].Value) spent.RemoveAt(i);
            if (rest.Count > 200) rest.Clear();
            if (knew.Count > 600) knew.Clear();
            if (told.Count > 600) told.Clear();
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (p == null || !p.Spawned || p.IsDead()) continue;
                near.Clear(); after.Clear();
                w.GetEntitiesInBounds(typeof(EntityAlive), new Bounds(p.position, new Vector3(70f, 40f, 70f)), near);
                foreach (Entity e in near)
                    if (e is EntityAlive z && !z.isEntityRemote && !z.IsDead() && Knows(z, p, now) && Zones.IsZombie(z)) after.Add(z);
                if (Settings.PilesRush > 0 && after.Count >= Settings.PilesRush) rushed.Add(p.entityId);
                foreach (Pile pile in piles) if (pile.Player == p) Recruit(pile, now);
                Look(w, p, now);
            }
            near.Clear(); after.Clear();
            for (int i = piles.Count - 1; i >= 0; i--) Keep(w, piles[i], now);
        }

        /// <summary>
        /// It's after them, or was a moment ago: at the foot of a wall it can't see who's up there, and the game makes it
        /// forget them at once. Only what it noticed by itself counts, so hiding still works.
        /// </summary>
        private static bool Knows(EntityAlive z, EntityPlayer p, float now)
        {
            EntityAlive target = z.GetAttackTarget();
            if (Together(p, target))
            {
                if (!told.TryGetValue(z.entityId, out float until) || now > until) knew[z.entityId] = now;
                return true;
            }
            return target == null && knew.TryGetValue(z.entityId, out float when) && now - when < 8f
                && p.position.y - z.position.y > Low && Flat(p.position - z.position) < 20f;
        }

        /// <summary>In a pile it stays after them, seen or not.</summary>
        private static void Tell(EntityAlive z, EntityPlayer p)
        {
            told[z.entityId] = Time.time + 10.5f;
            z.SetAttackTarget(p, 200);
        }

        /// <summary>One that can climb: no boss, no crawler, on its feet.</summary>
        private static bool Fit(EntityAlive z, float now) =>
            z is EntityZombie && !pileOf.ContainsKey(z.entityId) && !Bosses.Is(z) && !z.IsWalkTypeACrawl() && Standing(z) && !z.isSwimming && z.AttachedToEntity == null
            && !(rest.TryGetValue(z.entityId, out float until) && now < until);

        private static bool Standing(EntityAlive z) =>
            !z.IsDead() && z.bodyDamage.CurrentStun == EnumEntityStunType.None && !z.bodyDamage.IsAnyLegMissing && !z.Electrocuted && !z.sleepingOrWakingUp && z.emodel != null && !z.emodel.IsRagdollActive;

        /// <summary>The game's own steering has found it can't get on.</summary>
        private static bool Stuck(EntityAlive z, EntityPlayer p)
        {
            EntityMoveHelper m = z.moveHelper;
            if (m == null) return false;
            float x = p.position.x - z.position.x, y = p.position.z - z.position.z;
            return m.IsUnreachableAbove || m.IsUnreachableSide || m.BlockedTime > 0.2f || z.IsBreakingBlocks || p.position.y - z.position.y > 2.5f && x * x + y * y < 64f;
        }

        private static void Look(World w, EntityPlayer p, float now)
        {
            if (after.Count < 3 || piles.Count >= 6) return;
            int tries = 0;
            foreach (EntityAlive z in after)
            {
                if (!Fit(z, now) || !Stuck(z, p) || w.GetTraderAreaAt(World.worldToBlockPos(z.position)) != null) continue;
                if (piles.Exists(o => Flat(o.Foot - z.position) < 5f)) continue;
                if (++tries > 2) return;
                Pile pile = Find(z.position, p);
                if (pile == null || spent.Exists(s => Flat(s.Key - pile.Foot) < 3f) || piles.Exists(o => Flat(o.Foot - pile.Foot) < 4f)) continue;
                int close = 0;
                foreach (EntityAlive o in after) if (Fit(o, now) && Flat(o.position - pile.Foot) < 16f && Mathf.Abs(o.position.y - pile.Foot.y) < 3f) close++;
                if (close <= pile.Need) continue; // too few to get anybody over
                pile.Started = pile.Alive = now;
                piles.Add(pile);
                Recruit(pile, now);
                z.PlayOneShot(z.GetSoundAlert());
                Log.Out($"[Attrition] Pile: {close} zombies at a {pile.High:0.0} m wall at {pile.Foot.x:0},{pile.Foot.z:0}; {pile.Need} to hold it");
                if (now > nextWord)
                {
                    nextWord = now + 90f;
                    GameManager.ShowTooltipMP(p, Loc.Get("attritionPile", "They're climbing over each other. Break up the pile!"));
                }
                return;
            }
        }

        private static float Flat(Vector3 v) => Mathf.Sqrt(v.x * v.x + v.z * v.z);

        private static bool Hits(Vector3 from, Vector3 way, float far, out RaycastHit hit) => Physics.Raycast(from - Origin.position, way, out hit, far, Wall);
        private static bool Hits(Vector3 from, Vector3 way, float far) => Physics.Raycast(from - Origin.position, way, far, Wall);

        /// <summary>The wall, pillar or floor's edge between here and the player, and the way over it. Null: none they can pile up.</summary>
        private static Pile Find(Vector3 from, EntityPlayer p)
        {
            if (!Clear(ref from, p)) return null;
            Vector3 to = p.position - from;
            float up = to.y;
            to.y = 0f;
            float far = to.magnitude;
            if (up < -1f || far < 0.6f) return null;
            Vector3 dir = to / far;
            float ground = from.y;

            // The first thing in the way, at any height up to the player's feet: a wall, or the floor they stand on.
            float front = float.MaxValue;
            Vector3 face = -dir;
            float most = Mathf.Max(1f, Mathf.Min(up - 0.06f, Settings.PilesHeight));
            for (float h = 1f; h <= most; h = h < most ? Mathf.Min(h + 0.45f, most) : most + 1f) // the last one skims the floor they stand on
                if (Hits(from + Vector3.up * h, dir, Mathf.Min(far, 7f), out RaycastHit hit) && hit.distance < front)
                {
                    front = hit.distance;
                    if (Mathf.Abs(hit.normal.y) < 0.4f) face = new Vector3(hit.normal.x, 0f, hit.normal.z).normalized;
                }
            if (front > 7f || Vector3.Dot(face, -dir) < 0.25f) return null;
            Vector3 wall = from + dir * front, foot = wall + face * 0.45f;
            if (!Hits(foot + Vector3.up * 1.2f, Vector3.down, 3f, out RaycastHit floor)) return null;
            foot.y = ground = floor.point.y + Origin.position.y;
            wall.y = ground;

            // Up to where somebody can get over, with nothing overhead on the way.
            for (float h = Low; h <= Settings.PilesHeight + 0.3f; h += 0.25f)
            {
                Vector3 at = foot + Vector3.up * h;
                if (Hits(foot + Vector3.up * (h - 0.6f), Vector3.up, 1.9f)) return null;
                if (Hits(at, -face, 1.1f) || Hits(at + Vector3.up * 1.1f, -face, 1.1f)) continue;
                // A floor beyond it, or only the top of a thin wall.
                float edge = h - 0.25f;
                Vector3 over = wall - face * 0.65f + Vector3.up * h;
                bool stands = false;
                foreach (float deep in new[] { 0.65f, 0.35f, 0.15f })
                {
                    Vector3 there = wall - face * deep + Vector3.up * h;
                    if (!Hits(there, Vector3.down, 0.6f, out RaycastHit top)) continue;
                    edge = top.point.y + Origin.position.y - ground;
                    over = new Vector3(there.x, top.point.y + Origin.position.y + 0.05f, there.z);
                    stands = true;
                    break;
                }
                if (!stands && !Hits(at - Vector3.up * 0.5f, -face, 1.1f)) continue; // nothing here to climb over: under a floor, say
                if (edge < Low || edge > Settings.PilesHeight) return null;
                if (Hits(over + Vector3.up * 0.15f, Vector3.up, 1.55f)) return null; // no room to stand
                int layers = Mathf.Max(1, Mathf.CeilToInt((edge - Reach) / Layer));
                return new Pile
                {
                    Player = p, Foot = foot, Out = face, Along = new Vector3(face.z, 0f, -face.x), High = edge, Layers = layers, Need = layers * (layers + 3) / 2,
                    Top = new Vector3(foot.x, ground + edge + 0.15f, foot.z), Over = over,
                };
            }
            return null;
        }

        /// <summary>Under the very floor the player stands on there's no way up: start from out beside it, the nearest side first.</summary>
        private static bool Clear(ref Vector3 from, EntityPlayer p)
        {
            float up = Mathf.Max(2f, p.position.y - from.y + 0.5f);
            if (!Hits(from + Vector3.up * 0.6f, Vector3.up, up)) return true;
            float turn = Random.Range(0f, 90f);
            Vector3 best = from;
            float least = float.MaxValue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 way = Quaternion.Euler(0f, turn + i * 45f, 0f) * Vector3.forward;
                for (float k = 0.5f; k <= 8f && k < least; k += 0.5f)
                {
                    Vector3 at = from + way * k;
                    if (Hits(from + Vector3.up * 0.9f, way, k + 0.8f)) break; // walled in on this side
                    if (Hits(at + Vector3.up * 0.6f, Vector3.up, up)) continue;
                    if (!Hits(at + way * 0.6f + Vector3.up * 1.2f, Vector3.down, 3f, out RaycastHit floor)) break;
                    least = k;
                    best = new Vector3(at.x + way.x * 0.6f, floor.point.y + Origin.position.y, at.z + way.z * 0.6f);
                    break;
                }
            }
            from = best;
            return least < float.MaxValue;
        }

        private static void Recruit(Pile pile, float now)
        {
            float within = pile.Width + 8f;
            foreach (EntityAlive z in after)
            {
                if (pile.In.Count >= pile.Need + 8) return;
                Vector3 to = pile.Foot + pile.Out * 0.3f - z.position;
                float d = Flat(to);
                if (d > within || Mathf.Abs(to.y) > 1.6f || !Fit(z, now)) continue;
                if (d > 1f && Hits(z.position + Vector3.up * 0.9f, new Vector3(to.x, 0f, to.z).normalized, d - 0.3f)) continue;
                pile.In.Add(new Member { Z = z, Id = z.entityId, Since = now, Aside = Random.Range(-0.3f, 0.3f) });
                pileOf[z.entityId] = pile;
                pile.Alive = now;
                if (z.GetAttackTarget() == null) Tell(z, pile.Player);
                if (z.Jumping) z.Jumping = false;
                z.moveHelper?.ClearBlocked();
            }
        }

        // ---- Each pile ----

        private static void Keep(World w, Pile pile, float now)
        {
            if (!Here(w, pile.Player)) // dead or left: on to whoever else is up there
            {
                pile.Player = null;
                foreach (EntityPlayer q in w.GetPlayers())
                    if (Here(w, q) && q.position.y > pile.Foot.y + Low && Flat(q.position - pile.Foot) < 14f) { pile.Player = q; break; }
            }
            if (pile.Player != null)
                foreach (Member m in pile.In)
                    if (m.Z != null && !m.Z.IsDead() && !Here(w, m.Z.GetAttackTarget())) Tell(m.Z, pile.Player);
            for (int i = pile.In.Count - 1; i >= 0; i--)
            {
                Member m = pile.In[i];
                if (m.Z == null || w.GetEntity(m.Z.entityId) != m.Z || !Standing(m.Z) || pile.Player != null && !Together(pile.Player, m.Z.GetAttackTarget())) { Drop(pile, i, 1.5f); continue; }
                if (m.At == Stage.Come && now - m.Since > 4f) { Drop(pile, i, 3f); continue; } // something is in its way
                if (m.At >= Stage.Climb && now - m.Since > 6f) Drop(pile, i, 3f);
            }
            EntityPlayer p = pile.Player;
            if (p == null) { End(pile, "nobody to reach"); return; }
            if (now > pile.NextLook)
            {
                pile.NextLook = now + 1f;
                bool gone = Flat(p.position - pile.Foot) > 30f || p.position.y < pile.Foot.y - 2f;
                bool open = p.position.y < pile.Foot.y + Low && Flat(p.position - pile.Foot) < 12f && Vector3.Dot(p.position - pile.Foot, pile.Out) > 0f; // on their side of it now
                bool broken = true; // what they were climbing is gone
                foreach (float down in new[] { 0.06f, 0.3f, 0.6f }) if (Hits(pile.Foot + Vector3.up * (pile.High - down), -pile.Out, 1.6f)) broken = false;
                if (gone || open || broken) { End(pile, gone ? "the player has gone" : open ? "the player came down" : "the wall has gone"); return; }
            }

            int holding = 0, climbing = 0;
            foreach (Member m in pile.In) { if (m.At == Stage.Hold) holding++; else if (m.At >= Stage.Climb) climbing++; }
            // The last to come go first. A holder of the top layer may go too, as long as one is left there.
            if (holding >= pile.Need - 1 && now > pile.NextUp && climbing < 4)
                for (int i = pile.In.Count - 1; i >= pile.Need - 1; i--)
                    if (pile.In[i].At == Stage.Hold)
                    {
                        pile.In[i].At = Stage.Climb;
                        pile.In[i].Since = pile.Alive = now;
                        pile.NextUp = now + Random.Range(0.25f, 0.5f);
                        break;
                    }
            if (now - pile.Alive > 7f || now - pile.Started > 120f || pile.In.Count == 0) End(pile, "no more are coming");
        }

        private static bool Here(World w, EntityAlive a) =>
            a != null && !a.IsDead() && w.GetEntity(a.entityId) == a && (!(a is EntityPlayer p) || p.Spawned);

        private static void Drop(Pile pile, int i, float leave)
        {
            EntityAlive z = pile.In[i].Z;
            pileOf.Remove(pile.In[i].Id);
            pile.In.RemoveAt(i);
            if (z == null) return;
            rest[z.entityId] = Time.time + leave;
            Climb(z, false);
            z.fallDistance = 0f;
            z.motion = Vector3.zero;
        }

        private static void End(Pile pile, string why)
        {
            for (int i = pile.In.Count - 1; i >= 0; i--) Drop(pile, i, 2f);
            piles.Remove(pile);
            if (why == null) return;
            spent.Add(new KeyValuePair<Vector3, float>(pile.Foot, Time.time + (pile.Went > 0 ? 3f : 10f)));
            Log.Out($"[Attrition] Pile over after {Time.time - pile.Started:0} s, {pile.Went} went over: {why}");
        }

        // ---- Each step (20 a second) ----

        /// <summary>Moves one that's in a pile. False: it isn't, or no longer; the game moves it.</summary>
        public static bool Step(EntityAlive z)
        {
            if (!pileOf.TryGetValue(z.entityId, out Pile pile)) return false;
            int i = pile.In.FindIndex(m => m.Z == z);
            if (i < 0) { pileOf.Remove(z.entityId); return false; }
            if (!Standing(z)) { Drop(pile, i, 1.5f); return false; }
            Member me = pile.In[i];
            float now = Time.time, dt = 0.05f, run = Mathf.Clamp(z.moveSpeedAggroMax * 3f, 3.5f, 6f);
            Vector3 at = z.position, middle = pile.Foot - at;
            z.accumulatedRootMotion = Vector3.zero;
            z.fallDistance = 0f;

            if (me.At == Stage.Come)
            {
                Vector3 to = middle + pile.Out * 0.3f;
                to.y = 0f;
                float d = to.magnitude;
                if (d < pile.Width + 1f) { me.At = Stage.Hold; me.Since = now; pile.Alive = now; }
                else
                {
                    // Still on the ground: the game's own collisions, and its gravity.
                    z.motion = to / d * Mathf.Min(run * dt, d) + Vector3.down * 0.1f;
                    Vector3 was = z.position;
                    z.entityCollision(z.motion);
                    z.motion = Vector3.zero;
                    Face(z, to, (z.position - was).magnitude / dt, false);
                    return true;
                }
            }

            // In the heap. The bodies under it are no obstacle, and the way is known to be clear of walls.
            Vector3 want;
            float speed;
            bool climbs = me.At >= Stage.Climb;
            if (me.At == Stage.Hold)
            {
                want = Place(pile, i, out float high);
                float r = Flat(pile.Foot - at);
                if (Flat(want - at) > 0.4f) want.y = Mathf.Min(want.y, pile.Foot.y + Surface(pile, r));
                else want.y = pile.Foot.y + high;
                want += new Vector3(Mathf.PerlinNoise(z.entityId * 0.37f, now * 1.7f) - 0.5f, 0f, Mathf.PerlinNoise(now * 1.7f, z.entityId * 0.37f) - 0.5f) * 0.14f; // they never keep still
                speed = run * 0.8f;
            }
            else if (me.At == Stage.Climb)
            {
                want = pile.Top + pile.Along * me.Aside;
                speed = run * 0.9f;
                if (Flat(want - at) > 0.35f) want.y = Mathf.Min(want.y, pile.Foot.y + Surface(pile, Flat(pile.Foot - at)) + 0.3f);
                else if ((want - at).magnitude < 0.25f) { me.At = Stage.Over; }
            }
            else
            {
                want = pile.Over + pile.Along * me.Aside * 0.5f;
                speed = run;
                if ((want - at).magnitude < 0.2f)
                {
                    pile.Went++;
                    pile.Alive = now;
                    Drop(pile, i, 6f);
                    z.getNavigator()?.clearPath(); // think again, from up here
                    return false;
                }
            }
            Vector3 go = Vector3.ClampMagnitude(want - at, speed * dt);
            bool stuck = z.IsStuck;
            z.IsStuck = true; // the game's word for moving without collisions
            z.motion = go;
            z.entityCollision(go);
            z.IsStuck = stuck;
            z.motion = Vector3.zero;
            z.onGround = true;
            Face(z, climbs || me.At == Stage.Hold ? -pile.Out : go, Mathf.Max(1.2f, go.magnitude / dt), climbs ? go.y > 0.02f : want.y - at.y > 0.3f);
            return true;
        }

        /// <summary>The i-th place: the bottom layer is filled first, each one is smaller and nearer the wall than the last.</summary>
        private static Vector3 Place(Pile pile, int i, out float high)
        {
            int layer = 0, wide = pile.Layers + 1;
            while (layer < pile.Layers - 1 && i >= wide) { i -= wide; layer++; wide = pile.Layers + 1 - layer; }
            i = Mathf.Min(i, wide + 2); // more than it needs: they crowd at the top
            float angle = Mathf.Lerp(-75f, 75f, wide <= 1 ? 0.5f : i % wide / (float)(wide - 1));
            high = layer * Layer;
            return pile.Foot + Quaternion.Euler(0f, angle, 0f) * pile.Out * (0.35f + 0.42f * (pile.Layers - 1 - layer));
        }

        /// <summary>How high the heap is this far from its middle.</summary>
        private static float Surface(Pile pile, float r)
        {
            int held = 0;
            foreach (Member m in pile.In) if (m.At == Stage.Hold) held++;
            int layer = 0, wide = pile.Layers + 1;
            while (held >= wide && layer < pile.Layers) { held -= wide; layer++; wide = Mathf.Max(1, pile.Layers + 1 - layer); }
            float edge = pile.Width + 0.6f;
            return Mathf.Clamp01((edge - r) / (edge - 0.2f)) * layer * Layer;
        }

        private static void Face(EntityAlive z, Vector3 way, float speed, bool climbs)
        {
            way.y = 0f;
            if (way.sqrMagnitude > 0.0001f) z.SeekYawToPos(z.position + way, 0f);
            z.speedForward = speed * 0.3f; // what the legs are told
            z.speedStrafe = 0f;
            z.SetMovementState();
            z.ReplicateSpeeds();
            Climb(z, climbs);
        }

        /// <summary>The game tells the other players' games how a zombie moves, but not that it climbs.</summary>
        private static void Climb(EntityAlive z, bool on)
        {
            if (z.Climbing == on) return;
            z.Climbing = on;
            z.world.entityDistributer?.SendPacketToTrackedPlayers(z.entityId, -1, NetPackageManager.GetPackage<NetPackageAttritionClimb>().Setup(z.entityId, on));
        }

        /// <summary>Players standing together are one crowd's prey: it makes no odds which of them each zombie is after.</summary>
        private static bool Together(EntityPlayer a, EntityAlive b) =>
            b is EntityPlayer q && !q.IsDead() && (q == a || Mathf.Abs(q.position.y - a.position.y) < 4f && Flat(q.position - a.position) < 12f);

        public static void Clear() { piles.Clear(); pileOf.Clear(); rest.Clear(); spent.Clear(); knew.Clear(); told.Clear(); rushed.Clear(); timer = nextWord = 0f; }

        // ---- To try it ----

        private static readonly string[] kinds = { "zombieArlene", "zombieBoe", "zombieJoe", "zombieMarlene", "zombieYo", "zombieSteve", "zombieMoe", "zombieDarlene" };

        public static int Try(World w, EntityPlayer p, int n)
        {
            if (!w.GetRandomSpawnPositionMinMaxToPosition(p.position, 12, 22, 8, false, out Vector3 spot)) return 0;
            int came = 0;
            for (int i = 0; i < n * 3 && came < n; i++)
            {
                if (!w.GetRandomSpawnPositionMinMaxToPosition(spot, 1, 5, 6, false, out Vector3 at) || Mathf.Abs(at.y - spot.y) > 2f) continue;
                int cls = EntityClass.FromString(kinds[i % kinds.Length]);
                if (!EntityClass.list.ContainsKey(cls) || !(EntityFactory.CreateEntity(cls, at, new Vector3(0f, Random.Range(0f, 360f), 0f)) is EntityAlive z)) continue;
                z.SetSpawnerSource(EnumSpawnerSource.Dynamic);
                w.SpawnEntityInWorld(z);
                z.SetAttackTarget(p, 2400);
                came++;
            }
            return came;
        }

        public static string Report()
        {
            string s = $"{piles.Count} piles, {pileOf.Count} zombies in them, {rushed.Count} players rushed";
            foreach (Pile p in piles) s += $"\n  at {p.Foot.x:0},{p.Foot.z:0}: {p.High:0.0} m up, {p.In.Count} in it, {p.Need} to hold it, {p.Went} over";
            return s;
        }
    }

    [UnityEngine.Scripting.Preserve]
    public class NetPackageAttritionClimb : NetPackage
    {
        private int id;
        private bool on;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionClimb Setup(int id, bool on) { this.id = id; this.on = on; return this; }
        public override void read(PooledBinaryReader br) { id = br.ReadInt32(); on = br.ReadBoolean(); }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            System.IO.BinaryWriter w = bw;
            w.Write((int)id); w.Write((bool)on);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world?.GetEntity(id) is EntityAlive z && z.isEntityRemote) z.Climbing = on;
        }
    }

    /// <summary>Only a local zombie is moved by us; every other goes on as before.</summary>
    [HarmonyPatch(typeof(EntityHuman), nameof(EntityHuman.MoveEntityHeaded))]
    public static class Patch_PileMove
    {
        public static bool Prefix(EntityHuman __instance) => !Piles.Any || __instance.isEntityRemote || !Piles.Step(__instance);
    }

    /// <summary>The game's steering would have it jump about and hit the wall.</summary>
    [HarmonyPatch(typeof(EntityMoveHelper), nameof(EntityMoveHelper.UpdateMoveHelper))]
    public static class Patch_PileSteer
    {
        public static bool Prefix(EntityMoveHelper __instance)
        {
            if (!Piles.Any || !Piles.Has(__instance.entity)) return true;
            __instance.ClearBlocked();
            return false;
        }
    }

    /// <summary>Console: atpile [number]</summary>
    public class ConsoleCmdAtPile : ConsoleCmdAbstract
    {
        public override string[] getCommands() => new[] { "atpile" };
        public override string getDescription() => "Attrition: the zombie piles there are now; atpile <number> sends that many zombies at you, to try one (stand on something 2 to 8 m high)";

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            var c = SingletonMonoBehaviour<SdtdConsole>.Instance;
            World w = GameManager.Instance?.World;
            if (w == null || !Registry.Loaded) { c.Output("No world loaded here. Run this on the server."); return; }
            EntityPlayer p = _senderInfo.RemoteClientInfo != null
                ? w.GetEntity(_senderInfo.RemoteClientInfo.entityId) as EntityPlayer
                : w.GetPrimaryPlayer();
            if (_params.Count == 0) { c.Output(Piles.Report()); return; }
            if (p == null || !int.TryParse(_params[0], out int n) || n < 1) { c.Output("atpile <number>, 1 to 60."); return; }
            if (!Settings.Piles) { c.Output("Piles are off in settings.xml."); return; }
            int came = Piles.Try(w, p, Mathf.Min(n, 60));
            c.Output(came > 0 ? $"{came} zombies are coming for you." : "No room for them near here. Try somewhere more open.");
        }
    }
}
