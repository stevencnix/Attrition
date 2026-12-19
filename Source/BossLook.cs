using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// What a boss looks like, so it can't be taken for an ordinary zombie. The Caller and the Stalker wear
    /// creatures the game ships but never uses (Config/entityclasses.xml); this gives them their glow. The
    /// Warden is the game's soldier, burst out of his armour: growths, bone and torn plates of our own (Models/, made
    /// by scripts/gen_warden.py). The plates cover his front only, and fall off when the armour breaks. Runs on every game that draws the boss, not on a
    /// dedicated server. If anything here fails, the boss is only plainer.
    /// </summary>
    public class BossLook : MonoBehaviour
    {
        private const string Broken = "buffAttritionArmorBroken";
        private static readonly int EmissiveOn = Shader.PropertyToID("_Emissive"), Emissive = Shader.PropertyToID("_EmissiveColor"), Emission = Shader.PropertyToID("_EmissionColor");

        private EntityAlive entity;
        private Color glow;
        private float next, level = 1f;
        private Light lamp;
        private readonly List<KeyValuePair<Renderer, int>> lit = new List<KeyValuePair<Renderer, int>>();
        private readonly List<GameObject> plates = new List<GameObject>();

        public static void Dress(EModelBase model, EntityAlive e, BossKind kind)
        {
            BossLook look = model.gameObject.AddComponent<BossLook>();
            look.entity = e;
            look.glow = kind switch
            {
                BossKind.Warden => new Color(3.2f, 0.35f, 0.03f, 0.6f),
                BossKind.Caller => new Color(1.3f, 0.12f, 3f, 0.6f),
                _ => new Color(2.2f, 0.01f, 0.06f, 0.4f),
            };
            Material skin = null;
            SkinnedMeshRenderer body = null;
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                bool eyes = r.name.StartsWith("FeralEye");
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
                    look.lit.Add(new KeyValuePair<Renderer, int>(r, i));
                }
                if (changed) r.sharedMaterials = mats;
            }
            if (kind == BossKind.Warden && body != null) look.Become(body, skin);
            if (kind != BossKind.Stalker) look.Lamp(model, kind); // the Stalker you have to spot by its eyes
            look.Shine(1f);
        }

        private void Lamp(EModelBase model, BossKind kind)
        {
            Transform chest = GameUtils.FindDeepChild(model.transform, "Spine3");
            if (chest == null) return;
            var go = new GameObject("AttritionBossLamp");
            go.transform.SetParent(chest, false);
            go.transform.position = chest.position + model.transform.forward * 0.6f + Vector3.up * 0.3f;
            lamp = go.AddComponent<Light>();
            lamp.type = LightType.Point;
            lamp.shadows = LightShadows.None;
            lamp.range = kind == BossKind.Warden ? 6f : 5f;
            lamp.color = kind == BossKind.Warden ? new Color(1f, 0.33f, 0.08f) : new Color(0.55f, 0.15f, 1f);
        }

        // ---- The Warden ----

        private void Become(SkinnedMeshRenderer body, Material skin)
        {
            Kit kit = Kit.Get();
            if (kit == null) return;
            Transform[] bones = body.bones;
            Matrix4x4[] binds = body.sharedMesh.bindposes;
            var mat = new Material(skin); // the game's own skin shader, with our textures
            mat.SetTexture("_Albedo", kit.Colour);
            mat.SetTexture("_Normal", kit.Normal);
            mat.SetTexture("_RMOE", kit.Rmoe);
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
                else lit.Add(new KeyValuePair<Renderer, int>(r, 0));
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
            if (dead && level <= 0f) return;
            level = dead ? Mathf.Max(0f, level - 0.05f) : 0.85f + 0.15f * Mathf.Sin(Time.time * 2.2f); // it breathes; dead, it goes out
            Shine(level);
        }

        private void Shine(float k)
        {
            Color c = glow * k;
            c.a = glow.a;
            foreach (KeyValuePair<Renderer, int> l in lit)
            {
                if (l.Key == null) continue;
                // Asked for each time: fading a zombie in gives its renderers new copies.
                Material[] mats = l.Key.sharedMaterials;
                if (l.Value >= mats.Length || mats[l.Value] == null) continue;
                Material m = mats[l.Value];
                if (m.HasProperty(Emissive)) { m.SetFloat(EmissiveOn, 1f); m.SetColor(Emissive, c); }
                else if (m.HasProperty(Emission)) m.SetColor(Emission, c);
            }
            if (lamp != null) lamp.intensity = 1.6f * k;
        }

        private void OnDestroy()
        {
            foreach (KeyValuePair<Renderer, int> l in lit)
            {
                if (l.Key == null) continue;
                Material[] mats = l.Key.sharedMaterials;
                if (l.Value < mats.Length && mats[l.Value] != null) Destroy(mats[l.Value]);
            }
        }

        // ---- The Warden's files, read once ----

        /// <summary>Read them while the world loads, not as the Warden comes round a corner.</summary>
        public static void Warm() { if (!GameManager.IsDedicatedServer && Settings.Bosses) Kit.Get(); }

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
            private static readonly string[] PlateNames = { "chest", "belly", "groin", "shoulder", "forearm", "shin", "thigh", "mask", "gorget" };

            public readonly List<Piece> Pieces = new List<Piece>();
            public Texture2D Colour, Normal, Rmoe;
            private static Kit kit;
            private static bool tried;

            public static Kit Get()
            {
                if (tried) return kit;
                tried = true;
                try
                {
                    string dir = Path.Combine(AttritionMod.ModPath, "Models");
                    var k = new Kit();
                    k.Read(Path.Combine(dir, "warden.obj"));
                    Texture2D col = Load(Path.Combine(dir, "warden_col.jpg")), n = Load(Path.Combine(dir, "warden_n.png")),
                              rmo = Load(Path.Combine(dir, "warden_rmo.jpg")), glow = Load(Path.Combine(dir, "warden_glow.jpg"));
                    k.Colour = Pack(col, false, (c, i) => c);
                    k.Normal = Pack(n, true, (c, i) => new Color32(255, c.g, c.g, c.r)); // packed the way the game's own are
                    Color32[] g = glow.GetPixels32();
                    k.Rmoe = Pack(rmo, true, (c, i) => new Color32(c.r, c.g, c.b, g[i].r)); // alpha: what glows
                    Destroy(glow);
                    kit = k;
                }
                catch (Exception e) { Log.Warning($"[Attrition] The Warden will look like any soldier: {e.Message}"); }
                return kit;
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

            private void Read(string file)
            {
                Piece p = null;
                int count = 1;
                foreach (string line in File.ReadLines(file))
                {
                    string[] s = line.Split(' ');
                    switch (s[0])
                    {
                        case "o":
                            string[] at = s[1].Split('@');
                            Pieces.Add(p = new Piece { Name = at[0], Bone = at[1], First = count, IsPlate = Array.Exists(PlateNames, n => at[0].StartsWith(n)) });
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
            if (GameManager.IsDedicatedServer || !(_entity is EntityAlive e) || !Bosses.KindOf(e, out BossKind kind)) return;
            try { BossLook.Dress(__instance, e, kind); }
            catch (Exception x) { Log.Warning($"[Attrition] Couldn't dress a boss: {x.Message}"); }
        }
    }
}
