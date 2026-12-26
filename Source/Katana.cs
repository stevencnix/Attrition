using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// The katana's model. The item (items_extra.xml) is made on the game's machete, so it's held, swung and dropped like one;
    /// each time the game makes its model, the machete's mesh is changed for ours. The game makes a new copy every time and
    /// never reuses one, so real machetes aren't touched. If anything is missing, it shows as a machete.
    /// </summary>
    public static class Katana
    {
        public const string Item = "meleeWpnBladeT3AttrKatana";
        private static string folder;
        private static Mesh mesh;
        private static Texture2D colour, normal, rmom, dark;
        private static bool broken;

        public static void Install(Harmony h, string modPath)
        {
            folder = Path.Combine(modPath, "Costumes", "katana");
            var make = AccessTools.Method(typeof(ItemClass), "InitializeModel");
            if (make == null) { Log.Warning("[Attrition] Katana: ItemClass.InitializeModel is gone; it will look like a machete"); return; }
            h.Patch(make, prefix: new HarmonyMethod(typeof(Katana), nameof(Dress)));
        }

        /// <summary>Ready before the first one is drawn: reading the pictures takes a moment.</summary>
        public static void Preload()
        {
            if (!GameManager.IsDedicatedServer) Ready();
        }

        // Before the game tints the materials, so that it tints ours.
        private static void Dress(ItemClass __instance, GameObject _instance)
        {
            if (_instance == null || __instance == null || __instance.Name != Item) return;
            try
            {
                var box = _instance.GetComponent<BoxCollider>(); // what a dropped one lies on
                if (box != null) { box.center = new Vector3(0f, 0.30f, 0f); box.size = new Vector3(0.05f, 0.97f, 0.08f); }
                if (GameManager.IsDedicatedServer || !Ready()) return;
                foreach (MeshRenderer r in _instance.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var f = r.GetComponent<MeshFilter>();
                    if (f == null || !r.name.StartsWith("machete_LOD", StringComparison.OrdinalIgnoreCase) || r.sharedMaterial == null) continue;
                    f.sharedMesh = mesh;
                    var m = new Material(r.sharedMaterial) { name = Item };
                    m.SetTexture("_MainTex", colour);
                    m.SetTexture("_Normal", normal);
                    m.SetTexture("_RMOM", rmom);
                    m.SetTexture("_Emissive", dark);
                    r.sharedMaterial = m;
                }
                _instance.GetComponent<LODGroup>()?.RecalculateBounds();
            }
            catch (Exception x) { Broken(x); }
        }

        private static bool Ready()
        {
            if (broken) return false;
            if (mesh != null && colour != null && normal != null && rmom != null && dark != null) return true;
            try
            {
                mesh = Read(Path.Combine(folder, "katana.obj.gz"));
                colour = Pack("col", false, null);
                normal = Pack("n", true, c => new Color32(255, c.g, c.g, c.r)); // as the game packs its own
                rmom = Pack("rmo", true, c => new Color32(c.r, c.g, c.b, 0));
                dark = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = Item };
                var px = new Color32[16];
                for (int i = 0; i < px.Length; i++) px[i] = new Color32(0, 0, 0, 255);
                dark.SetPixels32(px);
                dark.Apply(false, true);
                return true;
            }
            catch (Exception x) { Broken(x); return false; }
        }

        private static void Broken(Exception x)
        {
            if (!broken) Log.Warning("[Attrition] Katana: " + x.Message + "; it will look like a machete");
            broken = true;
        }

        private static Texture2D Pack(string kind, bool linear, Func<Color32, Color32> repack)
        {
            string file = Path.Combine(folder, "katana_" + kind + ".jpg");
            var from = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            if (!from.LoadImage(File.ReadAllBytes(file))) throw new InvalidDataException("can't read " + file);
            Color32[] px = from.GetPixels32();
            if (repack != null) for (int i = 0; i < px.Length; i++) px[i] = repack(px[i]);
            var t = new Texture2D(from.width, from.height, TextureFormat.RGBA32, true, linear) { name = Item, anisoLevel = 8 };
            t.SetPixels32(px);
            t.Apply(true);
            t.Compress(true);
            t.Apply(false, true);
            UnityEngine.Object.Destroy(from);
            return t;
        }

        // An .obj whose v, vn and vt go together, already in the hand's space
        private static Mesh Read(string file)
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var uv = new List<Vector2>();
            var f = new List<int>();
            using (var z = new GZipStream(File.OpenRead(file), CompressionMode.Decompress))
            using (var text = new StreamReader(z))
                for (string line; (line = text.ReadLine()) != null;)
                {
                    string[] p = line.Split(' ');
                    switch (p[0])
                    {
                        case "v": v.Add(new Vector3(F(p[1]), F(p[2]), F(p[3]))); break;
                        case "vn": n.Add(new Vector3(F(p[1]), F(p[2]), F(p[3]))); break;
                        case "vt": uv.Add(new Vector2(F(p[1]), F(p[2]))); break;
                        case "f": for (int i = 1; i < 4; i++) f.Add(int.Parse(p[i].Substring(0, p[i].IndexOf('/')), CultureInfo.InvariantCulture) - 1); break;
                    }
                }
            var m = new Mesh { name = Item };
            m.SetVertices(v);
            m.SetNormals(n);
            m.SetUVs(0, uv);
            m.SetTriangles(f, 0);
            m.RecalculateTangents();
            m.RecalculateBounds();
            return m;
        }

        private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    }
}
