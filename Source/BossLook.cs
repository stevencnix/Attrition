using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// What a boss looks like, so it can't be taken for an ordinary zombie. The Caller and the Stalker wear
    /// creatures the game ships but never uses (Config/entityclasses.xml); this gives them their glow. The others
    /// are the game's zombies with what they have become on top: pieces of our own (Models/, made by
    /// scripts/gen_warden.py and gen_bosses.py), each on the bone it moves with. The Warden's plates cover his
    /// front only, and fall off when the armour breaks. Runs on every game that draws the boss, not on a
    /// dedicated server. If anything here fails, the boss is only plainer.
    /// </summary>
    public class BossLook : MonoBehaviour
    {
        private const string Broken = "buffAttritionArmorBroken";
        private static readonly int EmissiveOn = Shader.PropertyToID("_Emissive"), Emissive = Shader.PropertyToID("_EmissiveColor"), Emission = Shader.PropertyToID("_EmissionColor");

        private class Style
        {
            public Color Glow;        // what is lit, and how brightly
            public float Skin = 1f;   // how much of that its own skin gets
            public string Kit;        // its files in Models/
            public Color Tint = Color.white; // its skin and clothes are this much of what they were
            public float Grey;        // after this much of the colour is gone
            public bool HideHair;
            public float LampRange;   // 0: casts no light
            public bool Bare;         // the zombie itself isn't there to be seen
        }

        private static readonly Dictionary<BossKind, Style> styles = new Dictionary<BossKind, Style>
        {
            [BossKind.Warden] = new Style { Glow = new Color(3.2f, 0.35f, 0.03f, 0.6f), Skin = 0.17f, Kit = "warden", LampRange = 6f },
            [BossKind.Caller] = new Style { Glow = new Color(1.3f, 0.12f, 3f, 0.6f), Skin = 0.3f, LampRange = 5f },
            [BossKind.Stalker] = new Style { Glow = new Color(2.2f, 0.01f, 0.06f, 0.4f), Skin = 0.15f }, // you have to spot it by its eyes
            // These were zombies, and should still pass for the game's own: worn colours, light only where they are torn.
            [BossKind.Butcher] = new Style { Glow = new Color(3.2f, 1.34f, 0.19f, 0.6f), Skin = 0f, Kit = "butcher", Tint = new Color(0.8f, 0.68f, 0.62f), Grey = 0.25f, HideHair = true, LampRange = 4f },
            [BossKind.Matron] = new Style { Glow = new Color(3f, 1.86f, 0.9f, 0.6f), Skin = 0f, Kit = "matron", Tint = new Color(0.78f, 0.72f, 0.66f), Grey = 0.5f, HideHair = true, LampRange = 4f },
            [BossKind.Furnace] = new Style { Glow = new Color(3.5f, 0.77f, 0.1f, 0.6f), Skin = 0.28f, Kit = "furnace", Tint = new Color(0.72f, 0.62f, 0.58f), Grey = 0.15f, LampRange = 7f },
            [BossKind.Shade] = new Style { Glow = new Color(2.5f, 2.8f, 3.2f, 0.6f), Skin = 0f, Kit = "shade", Tint = new Color(0.075f, 0.07f, 0.068f), Grey = 0.7f },
            [BossKind.Brood] = new Style { Glow = new Color(3.2f, 2.56f, 1.09f, 0.6f), Skin = 0f, Kit = "brood", Tint = new Color(0.88f, 0.82f, 0.74f), Grey = 0.4f, LampRange = 4f },
            [BossKind.Conductor] = new Style { Glow = new Color(0.98f, 1.92f, 3.5f, 0.6f), Skin = 0.06f, Kit = "conductor", Tint = new Color(0.76f, 0.71f, 0.68f), Grey = 0.25f, LampRange = 6f },
            [BossKind.Hollow] = new Style { Glow = new Color(3.2f, 2.11f, 0.45f, 0.6f), Skin = 0f, Kit = "hollow", Tint = new Color(0.62f, 0.62f, 0.5f), Grey = 0.45f, HideHair = true, LampRange = 4f },
            [BossKind.Ashen] = new Style { Glow = new Color(3.4f, 1.02f, 0.24f, 0.6f), Skin = 0f, Kit = "ashen", Tint = new Color(0.95f, 0.92f, 0.9f), Grey = 0.85f, HideHair = true, LampRange = 4f },
            [BossKind.Buried] = new Style { Glow = new Color(3.2f, 2.37f, 0.96f, 0.6f), Skin = 0f, Kit = "buried" },
            [BossKind.Rime] = new Style { Glow = new Color(1.34f, 2.56f, 3.2f, 0.6f), Skin = 0f, Kit = "rime", Tint = new Color(0.85f, 0.92f, 1f), Grey = 0.1f, LampRange = 5f },
            [BossKind.Halflife] = new Style { Glow = new Color(1.6f, 3.2f, 0.38f, 0.6f), Skin = 0f, Kit = "halflife", Tint = new Color(0.82f, 0.8f, 0.74f), Grey = 0.25f, LampRange = 6f },
            [BossKind.Harvest] = new Style { Glow = new Color(3.4f, 0.15f, 0.07f, 0.6f), Skin = 0f, Kit = "harvest", Tint = new Color(0.8f, 0.66f, 0.62f), Grey = 0.2f, HideHair = true, LampRange = 7f },
            [BossKind.Minotaur] = new Style { Glow = new Color(3.2f, 0.6f, 0.08f, 0.6f), Skin = 0.12f }, // the game's great boar; only its eyes and scars glow
            [BossKind.Quarryman] = new Style { Glow = new Color(1.34f, 3.2f, 2.37f, 0.6f), Skin = 0f, Kit = "quarryman", Tint = new Color(0.72f, 0.68f, 0.62f), Grey = 0.4f, LampRange = 4f },
        };

        // What the Ashen falls into: a zombie that only stands there, with nothing to be seen of it but the heap.
        private static readonly Dictionary<string, Style> heaps = new Dictionary<string, Style>
        {
            ["attritionAshHeap"] = new Style { Skin = 0f, Kit = "heap", Bare = true },
            ["attritionAshHeapLive"] = new Style { Glow = new Color(3.4f, 1.02f, 0.24f, 0.6f), Skin = 0f, Kit = "heap", Bare = true, LampRange = 4f },
        };

        private class Lit { public Renderer R; public int Slot; public float Much = 1f; public bool Skin, Spark; }

        private EntityAlive entity;
        private BossKind kind;
        private Style style;
        private Recolour recolour;
        private float next, level = 1f, born;
        private Light lamp;
        private readonly List<Lit> lit = new List<Lit>();
        private readonly List<GameObject> plates = new List<GameObject>();

        public static bool DressHeap(EModelBase model, EntityAlive e)
        {
            if (!EntityClass.list.TryGetValue(e.entityClass, out EntityClass ec) || !heaps.TryGetValue(ec.entityClassName, out Style heap)) return false;
            Dress(model, e, BossKind.Ashen, heap);
            return true;
        }

        public static void Dress(EModelBase model, EntityAlive e, BossKind kind) => Dress(model, e, kind, styles[kind]);

        private static void Dress(EModelBase model, EntityAlive e, BossKind kind, Style style)
        {
            BossLook look = model.gameObject.AddComponent<BossLook>();
            look.entity = e;
            look.kind = kind;
            look.born = Time.time;
            look.style = style;
            Kit kit = style.Kit != null ? Kit.Get(style.Kit) : null;
            Material skin = null;
            SkinnedMeshRenderer body = null;
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                bool eyes = r.name.StartsWith("FeralEye");
                // Behind a face of our own, its old eyes and hair would only show through.
                if (kit != null && kind != BossKind.Warden && (eyes || r.name.IndexOf("Eye", StringComparison.Ordinal) >= 0 || style.HideHair && r.name.IndexOf("Hair", StringComparison.Ordinal) >= 0))
                {
                    r.gameObject.SetActive(false);
                    continue;
                }
                Material[] mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    // Only the skin has a map of what glows. The cloth and the mane would light up whole.
                    bool isSkin = mats[i].shader.name == "Game/Character";
                    if (isSkin && r is SkinnedMeshRenderer s && (body == null || r.name == "LOD0")) { body = s; skin = mats[i]; }
                    if (!isSkin && !eyes) continue;
                    mats[i] = new Material(mats[i]);
                    if (eyes) mats[i].EnableKeyword("_EMISSION");
                    changed = true;
                    look.lit.Add(new Lit { R = r, Slot = i, Skin = isSkin, Much = isSkin ? style.Skin : 1f });
                }
                if (changed) r.sharedMaterials = mats;
            }
            if (kit != null && body != null)
            {
                if (style.Bare)
                    foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = true;
                look.Become(kit, body, skin);
                if (style.Grey > 0f) look.recolour = Recolour.Of(kind, skin.GetTexture("_Albedo"), style.Tint, style.Grey);
            }
            if (style.LampRange > 0f) look.Lamp(model);
            look.Shine(1f);
        }

        private void Lamp(EModelBase model)
        {
            Transform chest = GameUtils.FindDeepChild(model.transform, "Spine3");
            if (chest == null) return;
            var go = new GameObject("AttritionBossLamp");
            go.transform.SetParent(chest, false);
            go.transform.position = chest.position + model.transform.forward * 0.6f + Vector3.up * 0.3f;
            lamp = go.AddComponent<Light>();
            lamp.type = LightType.Point;
            lamp.shadows = LightShadows.None;
            lamp.range = style.LampRange;
            float top = Mathf.Max(style.Glow.r, style.Glow.g, style.Glow.b); // the same colour, softer
            lamp.color = Color.Lerp(new Color(style.Glow.r / top, style.Glow.g / top, style.Glow.b / top), Color.white, 0.15f);
        }

        // ---- Gone to ground, and a pool of it ----

        private bool gone, melted;
        private readonly List<Renderer> unseen = new List<Renderer>();
        private readonly List<Collider> untouched = new List<Collider>();
        private static Material pattern; // the game's own skin shader, kept for what has no zombie under it

        /// <summary>Under the sand, or in a heap of ash. The Buried can still be hit down there, by a blast.</summary>
        private void Vanish(bool away)
        {
            if (away == gone) return;
            gone = away;
            if (away)
            {
                foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
                    if (!r.forceRenderingOff) { r.forceRenderingOff = true; unseen.Add(r); }
                if (kind == BossKind.Ashen)
                    foreach (Collider c in GetComponentsInChildren<Collider>(true))
                        if (c.enabled && !(c is CharacterController)) { c.enabled = false; untouched.Add(c); }
            }
            else
            {
                foreach (Renderer r in unseen) if (r != null) r.forceRenderingOff = false;
                foreach (Collider c in untouched) if (c != null) c.enabled = true;
                unseen.Clear();
                untouched.Clear();
            }
            if (lamp != null) lamp.enabled = !away;
        }

        /// <summary>The Rime without its ice.</summary>
        private void Melt(bool bare)
        {
            if (bare == melted) return;
            melted = bare;
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                foreach (string s in new[] { "shards", "crown", "beard", "brow", "drip", "breastplate", "drowned", "hem" })
                    if (t.name.StartsWith("Attrition_" + s)) { t.gameObject.SetActive(!bare); break; }
        }

        public static Color GlowOf(BossKind kind) => styles[kind].Glow;

        /// <summary>The game's own skin shader for something a boss throws: two colours, worn, and lit in the cracks. Null before any boss has been drawn.</summary>
        public static Material ShotSkin(BossKind kind, Color dark, Color pale, float lit)
        {
            if (pattern == null) return null;
            const int n = 64;
            var colour = new Texture2D(n, n, TextureFormat.RGBA32, true);
            var rmoe = new Texture2D(n, n, TextureFormat.RGBA32, true, true);
            var flat = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            for (int x = 0; x < n; x++)
                for (int y = 0; y < n; y++)
                {
                    float a = Mathf.PerlinNoise(x * 0.11f + 3f, y * 0.11f + (int)kind), b = Mathf.PerlinNoise(x * 0.37f, y * 0.37f + 9f), k = Mathf.Clamp01(a * 0.7f + b * 0.5f - 0.1f);
                    colour.SetPixel(x, y, Color.Lerp(dark, pale, k));
                    rmoe.SetPixel(x, y, new Color(kind == BossKind.Rime ? 0.2f : 0.7f, 0f, 1f, lit * Mathf.Clamp01(1.5f - k * 1.6f)));
                }
            for (int i = 0; i < 4; i++) flat.SetPixel(i & 1, i >> 1, new Color(1f, 0.5f, 0.5f, 0.5f)); // no bumps, packed the way the game's own are
            colour.Apply(); rmoe.Apply(); flat.Apply();
            var m = new Material(pattern);
            m.SetTexture("_Albedo", colour);
            m.SetTexture("_Normal", flat);
            m.SetTexture("_RMOE", rmoe);
            m.SetFloat(EmissiveOn, lit > 0f ? 1f : 0f);
            m.SetColor(Emissive, styles[kind].Glow);
            return m;
        }

        /// <summary>What the Halflife leaves on the ground. Null if its model isn't there.</summary>
        public static GameObject Puddle()
        {
            Kit kit = Kit.Get("pool");
            if (kit == null || pattern == null) return null;
            var go = new GameObject("AttritionPool");
            if (kit.Puddle == null)
            {
                kit.Puddle = new Material(pattern);
                kit.Puddle.SetTexture("_Albedo", kit.Colour);
                kit.Puddle.SetTexture("_Normal", kit.Normal);
                kit.Puddle.SetTexture("_RMOE", kit.Rmoe);
                kit.Puddle.SetFloat(EmissiveOn, 1f);
                kit.Puddle.SetColor(Emissive, styles[BossKind.Halflife].Glow);
            }
            foreach (Kit.Piece p in kit.Pieces)
            {
                if (p.Mesh == null) p.Build(Matrix4x4.identity);
                var part = new GameObject(p.Name);
                part.transform.SetParent(go.transform, false);
                part.transform.localScale = Vector3.one * 1.6f;
                part.AddComponent<MeshFilter>().sharedMesh = p.Mesh;
                part.AddComponent<MeshRenderer>().sharedMaterial = kit.Puddle;
            }
            return go;
        }

        // ---- What it has become ----

        private void Become(Kit kit, SkinnedMeshRenderer body, Material skin)
        {
            Transform[] bones = body.bones;
            Matrix4x4[] binds = body.sharedMesh.bindposes;
            var mat = new Material(skin); // the game's own skin shader, with our textures
            mat.SetTexture("_Albedo", kit.Colour);
            mat.SetTexture("_Normal", kit.Normal);
            mat.SetTexture("_RMOE", kit.Rmoe);
            if (pattern == null) pattern = new Material(skin);
            foreach (Kit.Piece p in kit.Pieces)
            {
                int b = Array.FindIndex(bones, t => t != null && t.name == p.Bone);
                if (b < 0 || b >= binds.Length) continue;
                if (p.Mesh == null) p.Build(binds[b]);
                var go = new GameObject("Attrition_" + p.Name) { layer = body.gameObject.layer };
                go.transform.SetParent(bones[b], false);
                go.AddComponent<MeshFilter>().sharedMesh = p.Mesh;
                MeshRenderer r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                if (p.IsPlate) plates.Add(go);
                else lit.Add(new Lit { R = r, Spark = p.Name.StartsWith("arcs") });
            }
        }

        /// <summary>The armour is broken: the plates come off and lie there for a while.</summary>
        private void Shed()
        {
            foreach (GameObject go in plates)
            {
                if (go == null) continue;
                go.transform.SetParent(null, true);
                go.layer = 13; // dropped items: they hit the ground, not you
                go.AddComponent<BoxCollider>();
                Rigidbody rb = go.AddComponent<Rigidbody>();
                rb.mass = 8f;
                Vector3 outward = go.GetComponent<Renderer>().bounds.center - transform.position;
                outward.y = 0f;
                rb.velocity = outward.normalized * UnityEngine.Random.Range(1.5f, 3.5f) + Vector3.up * UnityEngine.Random.Range(1.5f, 3.5f);
                rb.angularVelocity = UnityEngine.Random.insideUnitSphere * 6f;
                Destroy(go.GetComponent<Renderer>().material, 20f); // its own copy: the boss may be gone before the plates are
                Destroy(go, 20f);
            }
            plates.Clear();
        }

        // ---- Its glow ----

        private void Update()
        {
            if (entity == null || Time.time < next) return;
            next = Time.time + 0.1f;
            if (plates.Count > 0 && entity.Buffs != null && entity.Buffs.HasBuff(Broken)) Shed();
            bool dead = entity.IsDead();
            if (entity.Buffs != null && !style.Bare)
            {
                if (kind == BossKind.Ashen || kind == BossKind.Buried) Vanish(!dead && entity.Buffs.HasBuff(BossWilds.Under));
                if (kind == BossKind.Rime && Time.time > born + 3f) Melt(!dead && !entity.Buffs.HasBuff(BossWilds.Iced));
            }
            if (dead && level <= 0f) return;
            level = dead ? Mathf.Max(0f, level - 0.05f) : Pulse();
            Shine(level);
            if (recolour != null && recolour.Ready)
            {
                foreach (Lit l in lit)
                {
                    if (!l.Skin || l.R == null) continue;
                    Material[] mats = l.R.sharedMaterials;
                    if (l.Slot < mats.Length && mats[l.Slot] != null) mats[l.Slot].SetTexture("_Albedo", recolour.Done);
                }
                recolour = null;
            }
        }

        /// <summary>It breathes. What it's doing shows too: a fire sinks, a charge builds and is spent.</summary>
        private float Pulse()
        {
            float breath = 0.85f + 0.15f * Mathf.Sin(Time.time * 2.2f);
            bool open = entity.Buffs != null && entity.Buffs.HasBuff(BossMoves.Open);
            switch (kind)
            {
                case BossKind.Shade: return 1f;
                case BossKind.Harvest: return entity.Buffs != null && entity.Buffs.HasBuff(BossMoves.Charged) ? 1.5f * breath : breath;
                case BossKind.Ashen when style.Bare: return 0.75f + 0.35f * Mathf.Sin(Time.time * 5f);
                case BossKind.Furnace: return open ? 0.18f * breath : breath * UnityEngine.Random.Range(0.88f, 1.08f);
                case BossKind.Conductor:
                    if (open) return 0.12f;
                    return entity.Buffs != null && entity.Buffs.HasBuff(BossMoves.Charged) ? UnityEngine.Random.Range(1.4f, 3.2f) : UnityEngine.Random.Range(0.55f, 1.05f);
                default: return breath;
            }
        }

        private void Shine(float k)
        {
            float sparks = k < 0.2f ? 0f : k > 1.2f ? 0.6f : 0.07f; // how likely each is to be there, this instant
            foreach (Lit l in lit)
            {
                if (l.R == null) continue;
                if (l.Spark) l.R.enabled = UnityEngine.Random.value < sparks;
                // Asked for each time: fading a zombie in gives its renderers new copies.
                Material[] mats = l.R.sharedMaterials;
                if (l.Slot >= mats.Length || mats[l.Slot] == null) continue;
                Material m = mats[l.Slot];
                Color c = style.Glow * (k * l.Much);
                c.a = style.Glow.a;
                if (m.HasProperty(Emissive)) { m.SetFloat(EmissiveOn, l.Much > 0f ? 1f : 0f); m.SetColor(Emissive, c); }
                else if (m.HasProperty(Emission)) m.SetColor(Emission, c);
            }
            if (lamp != null) lamp.intensity = 1.1f * k;
        }

        private void OnDestroy()
        {
            foreach (Lit l in lit)
            {
                if (l.R == null) continue;
                Material[] mats = l.R.sharedMaterials;
                if (l.Slot < mats.Length && mats[l.Slot] != null) Destroy(mats[l.Slot]);
            }
        }

        /// <summary>The zombie's own skin and clothes in other colours. Worked out off the main thread, once for each kind.</summary>
        private class Recolour
        {
            private static readonly Dictionary<BossKind, Recolour> made = new Dictionary<BossKind, Recolour>();
            private Task<Color32[]> work;
            private int size;
            private Texture2D done;

            public bool Ready => done != null || work != null && work.IsCompleted;

            public Texture2D Done
            {
                get
                {
                    if (done != null) return done;
                    if (work.IsFaulted) { Log.Warning($"[Attrition] Couldn't recolour a boss: {work.Exception?.InnerException?.Message}"); return done = Texture2D.grayTexture; }
                    done = new Texture2D(size, size, TextureFormat.RGBA32, true, false) { anisoLevel = 4 };
                    done.SetPixels32(work.Result);
                    work = null;
                    done.Apply(true);
                    done.Compress(false);
                    done.Apply(false, true);
                    return done;
                }
            }

            public static Recolour Of(BossKind kind, Texture from, Color tint, float grey)
            {
                if (made.TryGetValue(kind, out Recolour r)) return r;
                if (from == null) return null;
                r = new Recolour { size = Mathf.Min(2048, from.width) };
                RenderTexture rt = RenderTexture.GetTemporary(r.size, r.size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB), was = RenderTexture.active;
                Graphics.Blit(from, rt); // the game's textures can't be read directly
                RenderTexture.active = rt;
                var copy = new Texture2D(r.size, r.size, TextureFormat.RGBA32, false, false);
                copy.ReadPixels(new Rect(0, 0, r.size, r.size), 0, 0);
                RenderTexture.active = was;
                RenderTexture.ReleaseTemporary(rt);
                Color32[] px = copy.GetPixels32();
                Destroy(copy);
                r.work = Task.Run(() => Change(px, tint, 1f - grey));
                return made[kind] = r;
            }

            private static Color32[] Change(Color32[] px, Color tint, float keep)
            {
                var linear = new float[256];
                for (int i = 0; i < 256; i++) linear[i] = (float)Math.Pow(i / 255.0, 2.2);
                var back = new byte[2049];
                for (int i = 0; i <= 2048; i++) back[i] = (byte)(Math.Pow(i / 2048.0, 1 / 2.2) * 255.0 + 0.5);
                for (int i = 0; i < px.Length; i++)
                {
                    float r = linear[px[i].r], g = linear[px[i].g], b = linear[px[i].b], top = Math.Max(r, Math.Max(g, b));
                    r = (top - (top - r) * keep) * tint.r; g = (top - (top - g) * keep) * tint.g; b = (top - (top - b) * keep) * tint.b;
                    px[i] = new Color32(back[(int)(Math.Min(1f, r) * 2048f)], back[(int)(Math.Min(1f, g) * 2048f)], back[(int)(Math.Min(1f, b) * 2048f)], px[i].a);
                }
                return px;
            }
        }

        // ---- Their files, each read once ----

        /// <summary>Read them while the world loads, not as one comes round a corner.</summary>
        public static void Warm()
        {
            if (GameManager.IsDedicatedServer || !Settings.Bosses) return;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            string[] names = Names;
            Kit.Read(names);
            foreach (string name in names) Kit.Get(name);
            Log.Out($"[Attrition] Boss models read in {watch.ElapsedMilliseconds} ms");
        }

        private static string[] Names => styles.Values.Select(v => v.Kit).Where(k => k != null).Concat(new[] { "heap", "pool" }).Distinct().ToArray();

        /// <summary>The same while joining a server, one at a time, so the game goes on answering the server in between.</summary>
        public static IEnumerator WarmSlowly()
        {
            if (GameManager.IsDedicatedServer || !Settings.Bosses) yield break;
            string[] names = Names;
            Kit.Read(names);
            foreach (string name in names)
            {
                while (!Kit.Ready(name)) yield return null;
                Kit.Get(name);
                yield return null;
            }
            Log.Out("[Attrition] Boss models read");
        }

        /// <summary>A boss's colour, normal and RMOE textures, for the costumes made of its pieces. Null if they can't be read.</summary>
        internal static Texture2D[] SkinOf(string name)
        {
            Kit k = Kit.Get(name);
            return k == null ? null : new[] { k.Colour, k.Normal, k.Rmoe };
        }

        private class Kit
        {
            public class Piece
            {
                public string Name, Bone;
                public readonly List<Vector3> V = new List<Vector3>(), N = new List<Vector3>();
                public readonly List<Vector2> T = new List<Vector2>();
                public readonly List<int> F = new List<int>();
                public int First;
                public Mesh Mesh;
                public bool IsPlate;

                /// <summary>Into its bone's own space, so it moves with it.</summary>
                public void Build(Matrix4x4 bind)
                {
                    Mesh = new Mesh { name = "Attrition_" + Name };
                    Mesh.SetVertices(V.ConvertAll(v => bind.MultiplyPoint3x4(v)));
                    Mesh.SetNormals(N.ConvertAll(n => bind.MultiplyVector(n).normalized));
                    Mesh.SetUVs(0, T);
                    Mesh.SetTriangles(F, 0);
                    Mesh.RecalculateTangents();
                    Mesh.RecalculateBounds();
                }
            }

            /// <summary>What comes off when the armour breaks. The rest is him.</summary>
            private static readonly string[] PlateNames = { "chest", "belly", "groin", "shoulder", "forearm", "shin", "thigh", "gorget" };

            public readonly List<Piece> Pieces = new List<Piece>();
            public Texture2D Colour, Normal, Rmoe;
            public Material Puddle;
            private static readonly Dictionary<string, Kit> kits = new Dictionary<string, Kit>();
            private static readonly Dictionary<string, Task<Kit>> reading = new Dictionary<string, Task<Kit>>();

            private static string Dir => Path.Combine(AttritionMod.ModPath, "Models");

            /// <summary>Start reading these models, all at once: text is slow.</summary>
            public static void Read(IEnumerable<string> names)
            {
                string dir = Dir;
                foreach (string name in names)
                {
                    if (kits.ContainsKey(name) || reading.ContainsKey(name)) continue;
                    reading[name] = Task.Run(() => { var k = new Kit(); k.Read(Path.Combine(dir, name + ".obj")); return k; });
                }
            }

            /// <summary>Read, or there's nothing left to wait for.</summary>
            public static bool Ready(string name) => !reading.TryGetValue(name, out Task<Kit> t) || t.IsCompleted;

            public static Kit Get(string name)
            {
                if (kits.TryGetValue(name, out Kit k)) return k;
                try
                {
                    Read(new[] { name });
                    k = reading[name].Result;
                    string at = Path.Combine(Dir, name), bumps = File.Exists(at + "_n.png") ? at + "_n.png" : at + "_n.jpg";
                    Texture2D col = Load(at + "_col.jpg"), n = Load(bumps), rmo = Load(at + "_rmo.jpg"), glow = Load(at + "_glow.jpg");
                    k.Colour = Pack(col, false, (c, i) => c);
                    k.Normal = Pack(n, true, (c, i) => new Color32(255, c.g, c.g, c.r)); // packed the way the game's own are
                    Color32[] g = glow.GetPixels32();
                    k.Rmoe = Pack(rmo, true, (c, i) => new Color32(c.r, c.g, c.b, g[i].r)); // alpha: what glows
                    Destroy(glow);
                }
                catch (Exception e) { k = null; Log.Warning($"[Attrition] The {name} will look like an ordinary zombie: {(e.InnerException ?? e).Message}"); }
                reading.Remove(name);
                return kits[name] = k;
            }

            private static Texture2D Load(string file)
            {
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                if (!ImageConversion.LoadImage(t, File.ReadAllBytes(file))) throw new IOException("can't read " + file);
                return t;
            }

            private static Texture2D Pack(Texture2D from, bool linear, Func<Color32, int, Color32> repack)
            {
                Color32[] px = from.GetPixels32();
                for (int i = 0; i < px.Length; i++) px[i] = repack(px[i], i);
                var t = new Texture2D(from.width, from.height, TextureFormat.RGBA32, true, linear) { anisoLevel = 4 };
                t.SetPixels32(px);
                t.Apply(true);
                t.Compress(true);
                t.Apply(false, true);
                Destroy(from);
                return t;
            }

            /// <summary>The .obj, or the .obj.gz when that's what there is.</summary>
            private static IEnumerable<string> Lines(string file)
            {
                bool packed = !File.Exists(file);
                using (Stream raw = File.OpenRead(packed ? file + ".gz" : file))
                using (var text = new StreamReader(packed ? new GZipStream(raw, CompressionMode.Decompress) : raw))
                    for (string line; (line = text.ReadLine()) != null;) yield return line;
            }

            private void Read(string file)
            {
                Piece p = null;
                int count = 1;
                foreach (string line in Lines(file))
                {
                    string[] s = line.Split(' ');
                    switch (s[0])
                    {
                        case "o":
                            string[] at = s[1].Split('@');
                            Pieces.Add(p = new Piece { Name = at[0], Bone = at[1], First = count, IsPlate = file.EndsWith("warden.obj") && Array.Exists(PlateNames, n => at[0].StartsWith(n)) });
                            break;
                        case "v": p.V.Add(new Vector3(F(s[1]), F(s[2]), F(s[3]))); count++; break;
                        case "vn": p.N.Add(new Vector3(F(s[1]), F(s[2]), F(s[3]))); break;
                        case "vt": p.T.Add(new Vector2(F(s[1]), F(s[2]))); break;
                        case "f":
                            for (int i = 1; i < 4; i++) p.F.Add(int.Parse(s[i].Substring(0, s[i].IndexOf('/')), CultureInfo.InvariantCulture) - p.First);
                            break;
                    }
                }
            }

            private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
        }
    }

    [HarmonyPatch(typeof(EModelBase), nameof(EModelBase.Init))]
    public static class Patch_BossLook
    {
        public static void Postfix(EModelBase __instance, Entity _entity)
        {
            if (GameManager.IsDedicatedServer || !(_entity is EntityAlive e)) return;
            try { if (Bosses.KindOf(e, out BossKind kind)) BossLook.Dress(__instance, e, kind); else BossLook.DressHeap(__instance, e); }
            catch (Exception x) { Log.Warning($"[Attrition] Couldn't dress a boss: {x.Message}"); }
        }
    }
}
