using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Sculpted pieces worn over an outfit: a boss's, or a costume's own. items.xml:
    ///   CostumeKit      "Attrition/Costumes/kits/RimeHead.obj.gz": the pieces (scripts/costumes/bake_kits.py), each in its bone's space
    ///   CostumeKitSkin  "rime": the boss whose textures they wear. they're borrowed from it, not loaded twice.
    ///                   Or "Attrition/Costumes/kits/snow": its own snow_col, _n, _rmo and _glow.jpg.
    ///   CostumeKitGlow  "r,g,b" (over 1 is brighter): what glows, as on the boss
    /// {sex} in either is Male or Female: cloth that follows the body needs a fit for each.
    /// They belong to the stitched outfit piece, so the game takes them away with it when the look changes.
    /// </summary>
    public static class CostumeKits
    {
        public const string Prefix = "costume_kit";

        private class Shape
        {
            public readonly List<string> Bones = new List<string>();
            public readonly List<Matrix4x4> Binds = new List<Matrix4x4>(); // identity for a piece in its bone's own space
            public bool Soft; // some of it bends with several bones
            public readonly List<Vector3> V = new List<Vector3>(), N = new List<Vector3>();
            public readonly List<Vector2> UV = new List<Vector2>();
            public readonly List<BoneWeight> W = new List<BoneWeight>();
            public readonly List<int> Body = new List<int>(), Sparks = new List<int>();
            public Mesh BodyMesh, SparkMesh;
        }

        private class Skin { public Texture Colour, Normal, Rmoe; }

        private static readonly Dictionary<string, Task<Shape>> shapes = new Dictionary<string, Task<Shape>>();
        private static readonly Dictionary<string, Skin> skins = new Dictionary<string, Skin>();
        private static readonly HashSet<string> warned = new HashSet<string>();

        /// <summary>Start reading a kit off the main thread: it's text, and slow.</summary>
        public static void Prepare(string spec)
        {
            if (GameManager.IsDedicatedServer || shapes.ContainsKey(spec)) return;
            if (spec.Contains("{sex}")) { Prepare(spec.Replace("{sex}", "Male")); Prepare(spec.Replace("{sex}", "Female")); return; }
            string file = CostumeTextures.Resolve(spec, null);
            shapes[spec] = Task.Run(() => Read(file));
        }

        public static void Add(GameObject go, CostumeLooks.Edit e, SDCSUtils.TransformCatalog catalog, bool fpv, bool isUI)
        {
            if (GameManager.IsDedicatedServer || go == null || catalog == null) return;
            // In first person only what's on the hands and forearms is yours to see; the rest would sit in the camera.
            if (fpv && !isUI && !e.KitInFirstPerson) return;
            string sex = SDCSUtils.tmpArchetype?.Sex ?? "Male", kit = e.Kit.Replace("{sex}", sex);
            Prepare(kit);
            Shape s;
            try { s = shapes[kit].Result; }
            catch (Exception x) { Warn(kit, (x.InnerException ?? x).Message); return; }
            Skin skin = SkinOf(e.KitSkin.Replace("{sex}", sex));
            if (skin == null) return;
            Material like = go.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials)
                .FirstOrDefault(IsCloth) ?? AnyCloth();
            if (like == null) { Warn(e.Kit, "the outfit under it has no Game/Character material to copy"); return; }

            var bones = new Transform[s.Bones.Count];
            for (int i = 0; i < bones.Length; i++)
                if (!catalog.TryGetValue(s.Bones[i], out bones[i]) || bones[i] == null) { Warn(e.Kit, "no bone " + s.Bones[i]); return; }
            if (!catalog.TryGetValue("Hips", out Transform hips)) hips = bones[0];

            if (s.BodyMesh == null && s.Body.Count > 0) s.BodyMesh = Build(s, s.Body);
            if (s.SparkMesh == null && s.Sparks.Count > 0) s.SparkMesh = Build(s, s.Sparks);
            var mat = new Material(like) { name = Prefix };
            mat.SetTexture("_Albedo", skin.Colour);
            mat.SetTexture("_Normal", skin.Normal);
            mat.SetTexture("_RMOE", skin.Rmoe);
            KitGlow glow = go.AddComponent<KitGlow>();
            glow.Mat = mat;
            glow.Glow = e.KitGlow;
            if (s.BodyMesh != null && s.Soft) ((SkinnedMeshRenderer)Wear(go, s.BodyMesh, bones, hips, mat)).quality = SkinQuality.Bone4;
            else if (s.BodyMesh != null) Wear(go, s.BodyMesh, bones, hips, mat);
            if (s.SparkMesh != null) glow.Sparks = Wear(go, s.SparkMesh, bones, hips, mat);
            glow.Shine();
        }

        private static bool IsCloth(Material m) => m != null && m.shader != null && m.shader.name == "Game/Character" && m.HasTexture("_RMOE");

        private static Material anyCloth;

        /// <summary>Over bare skin there's no outfit material to copy, so take one from an outfit in the game.</summary>
        private static Material AnyCloth()
        {
            if (anyCloth == null && SDCSUtils.tmpArchetype != null)
                anyCloth = CostumeTextures.MaterialsOfItem(ItemClass.GetItemClass("armorRogueOutfit"), SDCSUtils.tmpArchetype).FirstOrDefault(IsCloth);
            return anyCloth;
        }

        private static Renderer Wear(GameObject go, Mesh mesh, Transform[] bones, Transform root, Material mat)
        {
            var o = new GameObject(Prefix) { layer = go.layer };
            o.transform.SetParent(go.transform, false);
            o.AddComponent<CostumeTag>().Item = "kit";
            SkinnedMeshRenderer r = o.AddComponent<SkinnedMeshRenderer>();
            r.sharedMesh = mesh;
            r.bones = bones;
            r.rootBone = root;
            r.localBounds = new Bounds(Vector3.zero, Vector3.one * 3.5f); // antlers and wings of ice reach far, whichever way it faces
            r.quality = SkinQuality.Bone1;
            r.sharedMaterial = mat;
            return r;
        }

        private static Mesh Build(Shape s, List<int> tris)
        {
            // only the vertices these triangles use
            var at = new Dictionary<int, int>();
            var keep = new List<int>();
            var f = new int[tris.Count];
            for (int i = 0; i < f.Length; i++)
            {
                if (!at.TryGetValue(tris[i], out int n)) { at[tris[i]] = n = keep.Count; keep.Add(tris[i]); }
                f[i] = n;
            }
            var m = new Mesh { name = Prefix };
            if (keep.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(keep.ConvertAll(i => s.V[i]));
            m.SetNormals(keep.ConvertAll(i => s.N[i]));
            m.SetUVs(0, keep.ConvertAll(i => s.UV[i]));
            m.SetTriangles(f, 0);
            m.RecalculateTangents();
            m.boneWeights = keep.ConvertAll(i => s.W[i]).ToArray();
            m.bindposes = s.Binds.ToArray();
            m.RecalculateBounds();
            return m;
        }

        private static Shape Read(string file)
        {
            if (file == null || !File.Exists(file)) throw new FileNotFoundException("no such kit: " + file);
            var s = new Shape();
            int bone = 0;
            var hard = new Dictionary<string, int>(); // bone -> its place in Bones, for pieces in that bone's space
            var soft = new Dictionary<string, int>(); // the same, for pieces in the player's rest pose
            List<int> into = s.Body;
            using (var z = new GZipStream(File.OpenRead(file), CompressionMode.Decompress))
            using (var text = new StreamReader(z))
                for (string line; (line = text.ReadLine()) != null;)
                {
                    string[] p = line.Split(' ');
                    switch (p[0])
                    {
                        case "o":
                            string[] n = p[1].Split('@');
                            if (n[1] != "*")
                            {
                                if (!hard.TryGetValue(n[1], out bone))
                                {
                                    hard[n[1]] = bone = s.Bones.Count;
                                    s.Bones.Add(n[1]);
                                    s.Binds.Add(Matrix4x4.identity);
                                }
                            }
                            into = n[0].StartsWith("arcs") ? s.Sparks : s.Body;
                            break;
                        case "v":
                            s.V.Add(new Vector3(F(p[1]), F(p[2]), F(p[3])));
                            s.W.Add(new BoneWeight { boneIndex0 = bone, weight0 = 1f });
                            break;
                        case "b": // b <bone> <its bind pose, 3 rows of 4>
                            Matrix4x4 m = Matrix4x4.identity;
                            for (int i = 0; i < 12; i++) m[i / 4, i % 4] = F(p[2 + i]);
                            soft[p[1]] = s.Bones.Count;
                            s.Bones.Add(p[1]);
                            s.Binds.Add(m);
                            s.Soft = true;
                            break;
                        case "w": // w <bone> <weight> ...: up to four, heaviest first, for the vertex just read
                            var w = new BoneWeight();
                            for (int i = 0; i < 4 && 2 + i * 2 < p.Length; i++)
                            {
                                int at = soft[p[1 + i * 2]];
                                float much = F(p[2 + i * 2]);
                                if (i == 0) { w.boneIndex0 = at; w.weight0 = much; }
                                else if (i == 1) { w.boneIndex1 = at; w.weight1 = much; }
                                else if (i == 2) { w.boneIndex2 = at; w.weight2 = much; }
                                else { w.boneIndex3 = at; w.weight3 = much; }
                            }
                            s.W[s.W.Count - 1] = w;
                            break;
                        case "vn": s.N.Add(new Vector3(F(p[1]), F(p[2]), F(p[3]))); break;
                        case "vt": s.UV.Add(new Vector2(F(p[1]), F(p[2]))); break;
                        case "f":
                            for (int i = 1; i < 4; i++) into.Add(int.Parse(p[i].Substring(0, p[i].IndexOf('/')), CultureInfo.InvariantCulture) - 1);
                            break;
                    }
                }
            return s;
        }

        private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        /// <summary>A boss's textures: packed as the game's own, and shared with the boss.</summary>
        private static Skin SkinOf(string name)
        {
            if (skins.TryGetValue(name, out Skin s) && (s == null || s.Colour != null)) return s;
            if (name.IndexOf('/') > 0)
            {
                try { s = Own(name); }
                catch (Exception x) { s = null; Warn(name, x.Message + "; the costume shows without its pieces"); }
                return skins[name] = s;
            }
            try
            {
                Texture2D[] of = BossLook.SkinOf(name);
                s = of == null ? null : new Skin { Colour = of[0], Normal = of[1], Rmoe = of[2] };
                if (s != null && (s.Colour == null || s.Normal == null || s.Rmoe == null)) s = null;
            }
            catch (Exception x) { s = null; Log.Warning("[Attrition] " + (x.InnerException ?? x).Message); }
            if (s == null) Warn(name, "its textures can't be read; the costume shows without its pieces");
            return skins[name] = s;
        }

        /// <summary>A costume's own textures, packed the way the game's are.</summary>
        private static Skin Own(string name)
        {
            string at = CostumeTextures.Resolve(name, null) ?? throw new FileNotFoundException("no such mod");
            Texture2D glow = Picture(at + "_glow.jpg"), rmo = Picture(at + "_rmo.jpg");
            Color32[] g = glow.GetPixels32();
            if (glow.width != rmo.width || glow.height != rmo.height) throw new InvalidDataException("_glow and _rmo differ in size");
            UnityEngine.Object.Destroy(glow);
            return new Skin
            {
                Colour = Pack(Picture(at + "_col.jpg"), false, null),
                Normal = Pack(Picture(at + "_n.jpg"), true, (c, i) => new Color32(255, c.g, c.g, c.r)),
                Rmoe = Pack(rmo, true, (c, i) => new Color32(c.r, c.g, c.b, g[i].r)), // alpha: what glows
            };
        }

        private static Texture2D Picture(string file)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            if (!t.LoadImage(File.ReadAllBytes(file))) throw new InvalidDataException("can't read " + file);
            return t;
        }

        private static Texture2D Pack(Texture2D from, bool linear, Func<Color32, int, Color32> repack)
        {
            Color32[] px = from.GetPixels32();
            if (repack != null) for (int i = 0; i < px.Length; i++) px[i] = repack(px[i], i);
            var t = new Texture2D(from.width, from.height, TextureFormat.RGBA32, true, linear) { name = Prefix, anisoLevel = 4 };
            t.SetPixels32(px);
            t.Apply(true);
            t.Compress(true);
            t.Apply(false, true);
            UnityEngine.Object.Destroy(from);
            return t;
        }

        private static void Warn(string what, string why)
        {
            if (warned.Add(what)) Log.Warning($"[Attrition] {what}: {why}");
        }
    }

    /// <summary>It breathes a little, as on the boss, and sparks come and go.</summary>
    public class KitGlow : MonoBehaviour
    {
        private static readonly int On = Shader.PropertyToID("_Emissive"), Colour = Shader.PropertyToID("_EmissiveColor");
        public Material Mat;
        public Color Glow;
        public Renderer Sparks;
        private float next;

        private void Update()
        {
            if (Time.time < next) return;
            next = Time.time + 0.1f;
            Shine();
        }

        public void Shine()
        {
            if (Mat == null) return;
            Color c = Glow * (0.85f + 0.15f * Mathf.Sin(Time.time * 2.2f));
            c.a = 0.6f;
            Mat.SetFloat(On, 1f);
            Mat.SetColor(Colour, c);
            if (Sparks != null) Sparks.enabled = UnityEngine.Random.value < 0.35f;
        }

        private void OnDestroy() { if (Mat != null) Destroy(Mat); }
    }
}
