using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// What some bosses do to you from a distance, each in its own way:
    ///   Caller spits a spread of bile. Furnace lobs a ball of fire. Conductor calls a bolt down its arm.
    ///   Rime throws lances of ice. Halflife spits a glob that leaves a pool. Ashen hurls a cloud of embers.
    ///   Matron throws her own ribs. The Red Harvest throws a fan of them.
    /// The Quarryman's boulders are the game's own (its hand item), the Hollow has its roots, and the Warden,
    /// Stalker, Butcher, Shade, Brood and Buried have to reach you.
    /// Each winds up first, where you can see and hear it. It flies at where you're heading, not where you'll
    /// turn to, and a wall stops it. Up somewhere it can't reach, you're shot at twice as often.
    /// The server flies every shot and decides what it hits. Each game draws them (BossShot).
    /// </summary>
    public static class BossShots
    {
        public class Spec
        {
            public float Speed, Gravity, Spread, Damage, Splash, Wind, Every, Min = 8f, Max = 34f;
            public int Count = 1;
            public EnumDamageTypes Type;
            public string Buff, Warn, Throw, Burst;
            public Color Dust;
        }

        private static readonly Dictionary<BossKind, Spec> specs = new Dictionary<BossKind, Spec>
        {
            [BossKind.Caller] = new Spec { Speed = 20f, Gravity = 9.8f, Count = 3, Spread = 5f, Damage = 14f, Splash = 1.6f, Wind = 1f, Every = 7f, Type = EnumDamageTypes.Toxic, Buff = "buffInfectionCatch", Warn = "hulkvomitwarning", Throw = "hulkvomitattack", Burst = "blockdestroy_earth", Dust = new Color(0.55f, 0.25f, 0.8f) },
            [BossKind.Furnace] = new Spec { Speed = 18f, Gravity = 7f, Damage = 40f, Splash = 3f, Wind = 1.2f, Every = 7f, Type = EnumDamageTypes.Heat, Buff = "buffAttritionScorched", Throw = "swoosh", Burst = "blockdestroy_stone", Dust = new Color(1f, 0.45f, 0.1f) },
            [BossKind.Conductor] = new Spec { Damage = 34f, Splash = 1.3f, Wind = 1.3f, Every = 9f, Min = 11f, Max = 38f, Type = EnumDamageTypes.Electrical, Buff = "buffShocked", Warn = "electric_fence_on", Throw = "electric_fence_impact", Burst = "blockdestroy_stone", Dust = new Color(0.6f, 0.8f, 1f) },
            [BossKind.Rime] = new Spec { Speed = 32f, Gravity = 3f, Count = 3, Spread = 4f, Damage = 20f, Wind = 1f, Every = 7f, Type = EnumDamageTypes.Cold, Buff = "buffAttritionFrozen", Throw = "spear_throw", Burst = "blockdestroy_snow", Dust = new Color(0.75f, 0.9f, 1f) },
            [BossKind.Halflife] = new Spec { Speed = 17f, Gravity = 9.8f, Damage = 18f, Splash = 2f, Wind = 1f, Every = 9f, Type = EnumDamageTypes.Radiation, Warn = "hulkvomitwarning", Throw = "hulkvomitattack", Burst = "blockdestroy_earth", Dust = new Color(0.55f, 1f, 0.2f) },
            [BossKind.Ashen] = new Spec { Speed = 16f, Gravity = 5f, Damage = 14f, Splash = 4f, Wind = 1f, Every = 10f, Type = EnumDamageTypes.Heat, Buff = "buffAttritionAshBlind", Throw = "swoosh", Burst = "blockdestroy_stone", Dust = Color.grey },
            [BossKind.Matron] = new Spec { Speed = 28f, Gravity = 4f, Count = 3, Spread = 3.5f, Damage = 17f, Wind = 1f, Every = 8f, Type = EnumDamageTypes.Piercing, Throw = "spear_throw", Burst = "blockdestroy_stone", Dust = new Color(0.85f, 0.8f, 0.65f) },
            [BossKind.Harvest] = new Spec { Speed = 28f, Gravity = 4f, Count = 5, Spread = 7f, Damage = 20f, Wind = 1.1f, Every = 7f, Type = EnumDamageTypes.Piercing, Throw = "spear_throw", Burst = "blockdestroy_stone", Dust = new Color(0.7f, 0.15f, 0.1f) },
        };

        public const int Solid = 1082195968; // what the game's own chase tests for ground and walls
        private const float Lasts = 4f;

        private class Shooter { public float Next, Look, FireAt; public int At; public Vector3 Was; public float WasAt; }
        private class Shot { public int Id, From; public BossKind Kind; public Vector3 Pos, Way; public float Until, Strength; }

        private static readonly Dictionary<int, Shooter> shooters = new Dictionary<int, Shooter>();
        private static readonly List<Shot> flying = new List<Shot>();
        private static int lastId;

        public static bool Shoots(BossKind kind) => specs.ContainsKey(kind);
        public static Spec Of(BossKind kind) => specs[kind];

        /// <summary>Server, every frame.</summary>
        public static void Update(World w, float dt)
        {
            for (int i = flying.Count - 1; i >= 0; i--) if (!Fly(w, flying[i], dt)) flying.RemoveAt(i);
            if (!Settings.Bosses || !Settings.BossesRanged) return;
            float now = Time.time;
            foreach (Bosses.Record r in Bosses.All)
            {
                if (r.EntityId == -1 || r.Dead || !specs.TryGetValue(r.Kind, out Spec s)) continue;
                if (!shooters.TryGetValue(r.EntityId, out Shooter sh)) shooters[r.EntityId] = sh = new Shooter { Next = now + 5f };
                if (now < sh.Look) continue;
                sh.Look = now + 0.1f;
                if (!(w.GetEntity(r.EntityId) is EntityAlive e) || e.IsDead()) continue;
                if (sh.FireAt > 0f)
                {
                    if (now < sh.FireAt) continue;
                    sh.FireAt = 0f;
                    if (Able(r, e) && w.GetEntity(sh.At) is EntityPlayer at && !at.IsDead()) Loose(w, r, e, s, sh, at, now);
                    continue;
                }
                if (now < sh.Next || !Able(r, e) || !(e.GetAttackTarget() is EntityPlayer p) || p.IsDead()) continue;
                Vector3 to = p.position - e.position;
                bool away = Mathf.Abs(to.y) > 3f; // up on something: it can't get at you any other way
                if (to.magnitude > s.Max || to.magnitude < (away ? 2f : s.Min) || !e.CanSee(p)) continue;
                sh.Next = now + s.Wind + s.Every * Random.Range(0.85f, 1.3f) * (away ? 0.5f : 1f) * (r.Rage >= 3 ? 0.65f : r.Rage == 2 ? 0.8f : 1f);
                sh.FireAt = now + s.Wind;
                sh.At = p.entityId;
                sh.Was = p.position;
                sh.WasAt = now;
                e.PlayOneShot(s.Warn ?? e.GetSoundAlert());
                BossShot.Send(0, r.Kind, e.entityId, 0, e.getHeadPosition(), Vector3.zero, s.Wind);
            }
        }

        private static bool Able(Bosses.Record r, EntityAlive e) =>
            e.bodyDamage.CurrentStun == EnumEntityStunType.None && !e.Electrocuted && !e.Buffs.HasBuff(BossMoves.Open) && !e.Buffs.HasBuff(BossWilds.Under)
            && !(r.Kind == BossKind.Conductor && r.PhaseEnd > 0f);

        public static Vector3 Mouth(EntityAlive e, Vector3 toward)
        {
            toward.y = 0f;
            return e.getHeadPosition() + toward.normalized * 1.1f;
        }

        private static void Loose(World w, Bosses.Record r, EntityAlive e, Spec s, Shooter sh, EntityPlayer p, float now)
        {
            Vector3 chest = p.getChestPosition(), from = Mouth(e, chest - e.position), head = e.getHeadPosition();
            if (Physics.Raycast(head - Origin.position, (from - head).normalized, (from - head).magnitude, Solid)) return; // its face is against a wall
            Vector3 moving = Vector3.ClampMagnitude((p.position - sh.Was) / Mathf.Max(0.2f, now - sh.WasAt), 9f);
            moving.y = 0f;
            float strength = s.Damage * Settings.BossesDamage * 0.5f * (1f + 0.2f * Mathf.Max(0, r.Rage - 1));
            if (s.Throw != null) e.PlayOneShot(s.Throw);

            if (s.Speed <= 0f) // a bolt: there at once, where you were a moment ago
            {
                Vector3 way = chest - moving * 0.2f - from;
                float reach = Mathf.Min(s.Max + 4f, way.magnitude + 3f);
                way.Normalize();
                if (Physics.Raycast(from - Origin.position, way, out RaycastHit wall, reach, Solid)) reach = wall.distance;
                Vector3 end = from + way * reach;
                BossShot.Send(2, r.Kind, e.entityId, 0, from, end, 0.35f);
                foreach (EntityPlayer q in w.GetPlayers())
                    if (Alive(q) && Off(q, from, end) < s.Splash) Strike(q, s, e.entityId, strength, way);
                BossWilds.Burst(w, s.Burst, end - way * 0.2f, s.Dust);
                return;
            }

            float t = Mathf.Max(0.15f, (chest - from).magnitude / s.Speed);
            Vector3 aim = chest + moving * t * 0.7f, flat = aim - from;
            t = Mathf.Max(0.15f, flat.magnitude / s.Speed);
            Vector3 straight = flat / t + Vector3.up * (0.5f * s.Gravity * t);
            for (int i = 0; i < s.Count; i++)
            {
                float turn = s.Count == 1 ? 0f : (i - (s.Count - 1) * 0.5f) * s.Spread;
                Vector3 go = Quaternion.Euler(0f, turn + Random.Range(-1f, 1f), 0f) * straight;
                go.y += Random.Range(-0.4f, 0.4f);
                var shot = new Shot { Id = ++lastId, From = e.entityId, Kind = r.Kind, Pos = from, Way = go, Until = now + Lasts, Strength = strength };
                flying.Add(shot);
                BossShot.Send(1, r.Kind, e.entityId, shot.Id, from, go, Lasts);
            }
        }

        /// <summary>One step on. False when it has come to something, or to nothing.</summary>
        private static bool Fly(World w, Shot shot, float dt)
        {
            if (Time.time > shot.Until) return false;
            Spec s = specs[shot.Kind];
            shot.Way.y -= s.Gravity * dt;
            Vector3 was = shot.Pos, step = shot.Way * dt;
            bool hit = Physics.Raycast(was - Origin.position, step.normalized, out RaycastHit at, step.magnitude + 0.1f, Solid);
            shot.Pos = hit ? at.point + Origin.position - step.normalized * 0.1f : was + step;
            EntityPlayer struck = null;
            foreach (EntityPlayer p in w.GetPlayers())
                if (Alive(p) && Off(p, was, shot.Pos) < 0.65f) { struck = p; break; }
            if (!hit && struck == null) return true;

            Vector3 end = struck != null ? Nearest(struck.getChestPosition(), was, shot.Pos) : shot.Pos, way = shot.Way.normalized;
            if (struck != null) Strike(struck, s, shot.From, shot.Strength, way);
            if (s.Splash > 0f)
                foreach (EntityPlayer p in w.GetPlayers())
                {
                    if (p == struck || !Alive(p)) continue;
                    Vector3 to = p.getChestPosition() - end;
                    if (to.magnitude > s.Splash + 0.6f || Physics.Raycast(end - Origin.position, to.normalized, to.magnitude, Solid)) continue;
                    Strike(p, s, shot.From, shot.Strength * 0.6f, to.normalized);
                }
            BossShot.Send(3, shot.Kind, shot.From, shot.Id, end, Vector3.zero, 0f);
            BossWilds.Burst(w, s.Burst, end, s.Dust);
            if (shot.Kind == BossKind.Halflife) BossWilds.Spill(end);
            if (shot.Kind == BossKind.Furnace && Settings.Bodies && Settings.BodiesCorpses) Corpses.Burn(w, end, 2.5f, 6);
            return false;
        }

        private static void Strike(EntityPlayer p, Spec s, int from, float strength, Vector3 way)
        {
            p.DamageEntity(new DamageSourceEntity(EnumDamageSource.External, s.Type, from, way), Mathf.Max(1, Mathf.RoundToInt(strength)), false, 0.4f);
            if (s.Buff != null && !p.IsDead()) p.Buffs.AddBuff(s.Buff, from);
        }

        /// <summary>How far somebody's body is from the line.</summary>
        private static float Off(EntityPlayer p, Vector3 a, Vector3 b)
        {
            float best = float.MaxValue;
            foreach (Vector3 part in new[] { p.position + Vector3.up * 0.4f, p.getChestPosition(), p.getHeadPosition() })
                best = Mathf.Min(best, (Nearest(part, a, b) - part).magnitude);
            return best;
        }

        private static Vector3 Nearest(Vector3 to, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float l = ab.sqrMagnitude;
            return l < 0.0001f ? a : a + ab * Mathf.Clamp01(Vector3.Dot(to - a, ab) / l);
        }

        private static bool Alive(EntityPlayer p) => p != null && p.Spawned && !p.IsDead();

        public static void Clear() { shooters.Clear(); flying.Clear(); BossShot.Clear(); }
    }

    /// <summary>A shot as each game draws it: gathering at the boss's face, on its way, or a bolt of lightning.</summary>
    public class BossShot : MonoBehaviour
    {
        private static readonly Dictionary<int, BossShot> shown = new Dictionary<int, BossShot>();
        private static readonly Dictionary<BossKind, Material> skins = new Dictionary<BossKind, Material>();
        private static readonly Dictionary<BossKind, Mesh> shapes = new Dictionary<BossKind, Mesh>();

        private int id;
        private bool gathers, flies, flashes;
        private float born, lasts, gravity, size;
        private Vector3 pos, way;
        private EntityAlive holder;
        private Light lamp;
        private LineRenderer line;
        private Transform body;

        private static bool Pointed(BossKind k) => k == BossKind.Rime || k == BossKind.Matron || k == BossKind.Harvest;
        private static float Size(BossKind k) => k == BossKind.Furnace ? 0.42f : k == BossKind.Ashen ? 0.45f : k == BossKind.Halflife ? 0.36f : k == BossKind.Caller ? 0.22f : k == BossKind.Conductor ? 0.25f : k == BossKind.Harvest ? 0.75f : 0.65f;

        /// <summary>Server: tell every game, this one too. what: 0 gathering, 1 on its way, 2 a bolt (way is its end), 3 it has landed.</summary>
        public static void Send(int what, BossKind kind, int from, int id, Vector3 pos, Vector3 way, float seconds)
        {
            SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(NetPackageManager.GetPackage<NetPackageAttritionShot>().Setup(what, kind, from, id, pos, way, seconds));
            Show(what, kind, from, id, pos, way, seconds);
        }

        public static void Show(int what, BossKind kind, int from, int id, Vector3 pos, Vector3 way, float seconds)
        {
            if (GameManager.IsDedicatedServer || !BossShots.Shoots(kind)) return;
            try
            {
                if (what == 3)
                {
                    if (shown.TryGetValue(id, out BossShot done) && done != null) done.Land(pos);
                    return;
                }
                Color glow = BossLook.GlowOf(kind);
                float top = Mathf.Max(glow.r, glow.g, glow.b);
                var go = new GameObject("AttritionShot");
                go.transform.SetParent(ParticleEffect.RootT, false); // this moves when the world's origin does
                BossShot s = go.AddComponent<BossShot>();
                s.id = id;
                s.born = Time.time;
                s.lasts = seconds;
                s.pos = pos;
                s.way = way;
                s.gravity = BossShots.Of(kind).Gravity;
                s.size = Size(kind);
                s.gathers = what == 0;
                s.flies = what == 1;
                s.flashes = what == 2;
                s.holder = GameManager.Instance.World?.GetEntity(from) as EntityAlive;
                s.lamp = go.AddComponent<Light>();
                s.lamp.type = LightType.Point;
                s.lamp.shadows = LightShadows.None;
                s.lamp.range = s.flashes ? 14f : 6f;
                s.lamp.color = new Color(glow.r / top, glow.g / top, glow.b / top);
                if (s.flashes) s.Fork(pos, way, s.lamp.color);
                else
                {
                    s.Shape(kind);
                    if (s.flies) s.Tail(s.lamp.color, kind);
                    if (kind == BossKind.Furnace || kind == BossKind.Ashen) s.Fire(kind);
                }
                if (s.flies) shown[id] = s;
                s.Update();
            }
            catch (System.Exception x) { Log.Warning($"[Attrition] Couldn't draw a shot: {x.Message}"); }
        }

        private void Shape(BossKind kind)
        {
            var b = new GameObject("body");
            b.transform.SetParent(transform, false);
            b.AddComponent<MeshFilter>().sharedMesh = Form(kind);
            Material m = Skin(kind);
            if (m != null) b.AddComponent<MeshRenderer>().sharedMaterial = m;
            body = b.transform;
        }

        private static Material Skin(BossKind kind)
        {
            if (skins.TryGetValue(kind, out Material m) && m != null) return m;
            Color dark, pale;
            float lit;
            switch (kind)
            {
                case BossKind.Rime: dark = new Color(0.45f, 0.62f, 0.75f); pale = new Color(0.9f, 0.97f, 1f); lit = 0.12f; break;
                case BossKind.Matron: dark = new Color(0.42f, 0.33f, 0.24f); pale = new Color(0.82f, 0.76f, 0.62f); lit = 0f; break;
                case BossKind.Harvest: dark = new Color(0.3f, 0.06f, 0.05f); pale = new Color(0.72f, 0.6f, 0.48f); lit = 0.08f; break;
                case BossKind.Ashen: dark = new Color(0.07f, 0.07f, 0.07f); pale = new Color(0.35f, 0.33f, 0.31f); lit = 0.35f; break;
                case BossKind.Furnace: dark = new Color(0.08f, 0.05f, 0.04f); pale = new Color(0.5f, 0.25f, 0.1f); lit = 0.9f; break;
                case BossKind.Caller: dark = new Color(0.16f, 0.08f, 0.2f); pale = new Color(0.45f, 0.3f, 0.5f); lit = 0.45f; break;
                case BossKind.Halflife: dark = new Color(0.16f, 0.2f, 0.06f); pale = new Color(0.5f, 0.6f, 0.2f); lit = 0.6f; break;
                default: dark = new Color(0.5f, 0.65f, 0.9f); pale = Color.white; lit = 1f; break;
            }
            return skins[kind] = BossLook.ShotSkin(kind, dark, pale, lit);
        }

        /// <summary>A splinter along z, or a lump. Uneven, so it doesn't look made.</summary>
        private static Mesh Form(BossKind kind)
        {
            if (shapes.TryGetValue(kind, out Mesh made) && made != null) return made;
            bool sharp = Pointed(kind);
            int rings = sharp ? 7 : 9, sides = sharp ? 7 : 14;
            var rnd = new System.Random(1000 + (int)kind);
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var f = new List<int>();
            float bend = kind == BossKind.Rime ? 0f : 0.16f; // ribs curve, ice doesn't
            for (int i = 0; i <= rings; i++)
            {
                float t = i / (float)rings, wide, along;
                if (sharp) { along = t - 0.5f; wide = 0.075f * Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Clamp(t * 0.8f + 0.1f, 0f, 1f)), 0.8f) * (i == 0 || i == rings ? 0.05f : 1f); }
                else { along = -0.5f * Mathf.Cos(Mathf.PI * t); wide = 0.5f * Mathf.Sin(Mathf.PI * t); }
                for (int j = 0; j <= sides; j++)
                {
                    float a = Mathf.PI * 2f * (j % sides) / sides, rough;
                    rough = sharp ? 1f + 0.22f * Mathf.Sin(j % sides * 2.3f + (int)kind) : 0.8f + 0.4f * Mathf.PerlinNoise(Mathf.Cos(a) * 1.3f + 5f + (int)kind, Mathf.Sin(a) * 1.3f + t * 3f);
                    if (!sharp && (i == 0 || i == rings)) rough = 1f;
                    v.Add(new Vector3(Mathf.Cos(a) * wide * rough, Mathf.Sin(a) * wide * rough + (sharp ? bend * (0.25f - along * along) : 0f), along * (sharp ? 1f : 0.9f + 0.1f * rough)));
                    uv.Add(new Vector2(j / (float)sides, t * (sharp ? 2f : 1f)));
                }
            }
            for (int i = 0; i < rings; i++)
                for (int j = 0; j < sides; j++)
                {
                    int a = i * (sides + 1) + j, b = a + sides + 1;
                    f.Add(a); f.Add(a + 1); f.Add(b);
                    f.Add(a + 1); f.Add(b + 1); f.Add(b);
                }
            var m = new Mesh { name = "AttritionShot" };
            m.SetVertices(v);
            m.SetUVs(0, uv);
            m.SetTriangles(f, 0);
            m.RecalculateNormals();
            m.RecalculateTangents();
            m.RecalculateBounds();
            return shapes[kind] = m;
        }

        private static Material glowing;
        private static bool sought;

        private static Material Glowing()
        {
            if (sought) return glowing;
            sought = true;
            Shader s = Shader.Find("Sprites/Default") ?? Shader.Find("Particles/Standard Unlit");
            return glowing = s != null ? new Material(s) : null;
        }

        private void Tail(Color c, BossKind kind)
        {
            Material m = Glowing();
            if (m == null) return;
            TrailRenderer t = gameObject.AddComponent<TrailRenderer>();
            t.sharedMaterial = m;
            t.time = Pointed(kind) ? 0.14f : 0.35f;
            t.startWidth = Pointed(kind) ? 0.07f : size * 0.75f;
            t.endWidth = 0f;
            t.startColor = new Color(c.r, c.g, c.b, Pointed(kind) ? 0.25f : 0.5f);
            t.endColor = new Color(c.r, c.g, c.b, 0f);
            t.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static GameObject flame;

        private void Fire(BossKind kind)
        {
            if (flame == null) flame = LoadManager.LoadAssetFromAddressables<GameObject>("ParticleEffects/p_fire_flaming_arrow.prefab", null, null, false, true).Asset;
            if (flame == null) return;
            GameObject f = Instantiate(flame, transform, false);
            f.transform.localPosition = Vector3.zero;
            f.transform.localScale = Vector3.one * (kind == BossKind.Furnace ? 3f : 1.6f);
        }

        private Vector3[] forks;

        private void Fork(Vector3 from, Vector3 to, Color c)
        {
            Material m = Glowing();
            transform.position = (from + to) * 0.5f - Origin.position;
            if (m == null) return;
            line = gameObject.AddComponent<LineRenderer>();
            line.sharedMaterial = m;
            line.useWorldSpace = false;
            line.startWidth = 0.16f;
            line.endWidth = 0.07f;
            line.startColor = Color.Lerp(c, Color.white, 0.7f);
            line.endColor = Color.Lerp(c, Color.white, 0.4f);
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Vector3 mid = (from + to) * 0.5f;
            forks = new[] { from - mid, to - mid };
            Crackle();
        }

        private float nextFork;

        private void Crackle()
        {
            nextFork = Time.time + 0.05f;
            int n = Mathf.Clamp(Mathf.CeilToInt((forks[1] - forks[0]).magnitude / 0.9f), 4, 48);
            line.positionCount = n + 1;
            for (int i = 0; i <= n; i++)
                line.SetPosition(i, Vector3.Lerp(forks[0], forks[1], i / (float)n) + (i == 0 || i == n ? Vector3.zero : Random.insideUnitSphere * 0.38f));
        }

        private void Land(Vector3 at)
        {
            shown.Remove(id);
            pos = at;
            transform.position = at - Origin.position;
            flies = false;
            flashes = true;
            born = Time.time;
            lasts = 0.4f;
            lamp.range = 9f;
            if (body != null) body.gameObject.SetActive(false);
        }

        private void Update()
        {
            float t = Time.time - born;
            if (t > lasts) { Destroy(gameObject); return; }
            if (flashes)
            {
                lamp.intensity = 4f * (1f - t / lasts);
                if (line == null) return;
                if (Time.time > nextFork) Crackle();
                line.widthMultiplier = 1f - t / lasts * 0.8f;
                return;
            }
            lamp.intensity = 1.6f;
            if (gathers)
            {
                if (holder == null || holder.IsDead()) { Destroy(gameObject); return; }
                float k = Mathf.Clamp01(t / lasts);
                transform.position = BossShots.Mouth(holder, holder.GetForwardVector()) - Origin.position;
                transform.rotation = Quaternion.LookRotation(holder.GetForwardVector());
                if (body != null) { body.localScale = Vector3.one * size * Mathf.Lerp(0.15f, 1f, k); body.localPosition = Random.insideUnitSphere * 0.03f * k; }
                lamp.intensity = 2.2f * k;
                return;
            }
            way.y -= gravity * Time.deltaTime;
            pos += way * Time.deltaTime;
            transform.position = pos - Origin.position;
            if (way.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(way);
            if (body != null) { body.localScale = Vector3.one * size; body.Rotate(0f, 0f, 260f * Time.deltaTime, Space.Self); }
        }

        private void OnDestroy() { if (shown.TryGetValue(id, out BossShot s) && s == this) shown.Remove(id); }

        public static void Clear()
        {
            foreach (BossShot s in new List<BossShot>(shown.Values)) if (s != null) Destroy(s.gameObject);
            shown.Clear();
        }
    }

    [Preserve]
    public class NetPackageAttritionShot : NetPackage
    {
        private int what, from, id;
        private BossKind kind;
        private Vector3 pos, way;
        private float seconds;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionShot Setup(int what, BossKind kind, int from, int id, Vector3 pos, Vector3 way, float seconds)
        {
            this.what = what; this.kind = kind; this.from = from; this.id = id; this.pos = pos; this.way = way; this.seconds = seconds;
            return this;
        }

        public override void read(PooledBinaryReader br)
        {
            what = br.ReadByte(); kind = (BossKind)br.ReadByte(); from = br.ReadInt32(); id = br.ReadInt32();
            pos = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
            way = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
            seconds = br.ReadSingle();
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            System.IO.BinaryWriter w = bw;
            w.Write((byte)what); w.Write((byte)kind); w.Write((int)from); w.Write((int)id);
            w.Write((float)pos.x); w.Write((float)pos.y); w.Write((float)pos.z);
            w.Write((float)way.x); w.Write((float)way.y); w.Write((float)way.z);
            w.Write((float)seconds);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks) { if (_world != null) BossShot.Show(what, kind, from, id, pos, way, seconds); }
    }
}
