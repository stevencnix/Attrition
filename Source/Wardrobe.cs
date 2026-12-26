using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Xml.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// Puts the costumes in the game's wardrobe (the Cosmetics screen) and dresses players in them. From items.xml:
    ///   CostumeID        wardrobe id (saved in player files, so it must never change)
    ///   CostumeRecolor   "r,g,b" (0-255): tints the outfit. Its shader has no colour setting, so its _Albedo texture is tinted.
    ///   CostumeTextures  "_Albedo=Attrition/Costumes/textures/x_{sex}.png;_NormalMap=...": replaces textures
    ///   CostumeBaseBody  body, hands or feet: the look goes on the player's own skin there, with no outfit under it
    ///   CostumeKit, CostumeKitSkin, CostumeKitGlow  sculpted pieces worn over it (CostumeKits.cs)
    /// </summary>
    public static class Wardrobe
    {
        public const int MinId = 60000;
        private static readonly HashSet<string> costumes = new HashSet<string>();
        private static Dictionary<SDCSUtils.SlotData, ItemClass> bySlot;

        /// <summary>The older Costumes mod does the same work, for ours too: with it here, its patches do it.</summary>
        public static bool Ours => ModManager.GetMod("Costumes", true) == null;

        public static void Clear()
        {
            costumes.Clear();
            bySlot = null;
            CostumeLooks.Clear();
        }

        public static void OnArmorInit(ItemClassArmor armor)
        {
            Dictionary<string, string> p = armor.Properties?.Values;
            if (p == null) return;
            string name = armor.GetItemName();
            bySlot = null;
            CostumeLooks.Read(name, p);
            if (!p.TryGetValue("CostumeID", out string idText)) return;
            if (!int.TryParse(idText, out int id) || id < MinId)
            {
                Log.Error($"[Attrition] {name}: CostumeID '{idText}' must be a whole number from {MinId} up. Not added to the wardrobe.");
                return;
            }
            if (!Equipment.CosmeticMappingStringID.ContainsKey(name))
            {
                if (Equipment.CosmeticMappingIDString.TryGetValue(id, out string taken))
                {
                    Log.Error($"[Attrition] {name}: CostumeID {id} is already used by {taken}. Not added to the wardrobe.");
                    return;
                }
                Equipment.AddCosmeticMapping(id, name);
            }
            costumes.Add(name);
        }

        public static bool IsCostume(ItemClass ic) => ic != null && costumes.Contains(ic.GetItemName());

        /// <summary>Which item a piece of outfit data came from (each item owns its own).</summary>
        public static ItemClass ItemFor(SDCSUtils.SlotData data)
        {
            if (data == null) return null;
            if (bySlot == null)
            {
                bySlot = new Dictionary<SDCSUtils.SlotData, ItemClass>();
                if (ItemClass.list != null)
                    foreach (ItemClass ic in ItemClass.list)
                        if (ic?.SDCSData != null) bySlot[ic.SDCSData] = ic;
            }
            return bySlot.TryGetValue(data, out ItemClass found) ? found : null;
        }

        /// <summary>Every wardrobe piece of a costume (the items sharing its ArmorGroup).</summary>
        public static List<ItemClassArmor> Pieces(string group)
        {
            var list = new List<ItemClassArmor>();
            if (ItemClass.list == null || string.IsNullOrEmpty(group)) return list;
            foreach (ItemClass ic in ItemClass.list)
                if (ic is ItemClassArmor a && a.IsCosmetic && a.ArmorGroup != null && a.ArmorGroup.Length > 0 && a.ArmorGroup[0] == group
                    && Equipment.CosmeticMappingStringID.ContainsKey(a.GetItemName()))
                    list.Add(a);
            return list;
        }
    }

    /// <summary>The game rebuilds its cosmetic list before every items.xml load; ours goes with it.</summary>
    [HarmonyPatch(typeof(Equipment), nameof(Equipment.SetupCosmeticMapping))]
    public static class Patch_SetupCosmeticMapping
    {
        public static bool Prepare() => Wardrobe.Ours;

        public static void Postfix() => Wardrobe.Clear();
    }

    [HarmonyPatch(typeof(ItemClassArmor), nameof(ItemClassArmor.Init))]
    public static class Patch_ArmorInit
    {
        public static bool Prepare() => Wardrobe.Ours;

        public static void Postfix(ItemClassArmor __instance) => Wardrobe.OnArmorInit(__instance);
    }

    /// <summary>
    /// Hooks the game's outfit builder, which picks one look per slot: the wardrobe's when one is set and unlocked, else the
    /// armor worn there. The game shows a wardrobe look only over a slot with armor in it; our costumes show on empty ones too.
    /// </summary>
    [HarmonyPatch]
    public static class Patch_SetupEquipment
    {
        public static bool Prepare() => Wardrobe.Ours;

        [ThreadStatic] private static EntityAlive current;
        [ThreadStatic] private static bool isUi;
        [ThreadStatic] private static List<ItemClass> onSkin; // looks for the player's own skin, put on after the build
        [ThreadStatic] private static int covered;            // slots one of our costumes is drawn on

        public static MethodBase TargetMethod() =>
            AccessTools.GetDeclaredMethods(typeof(SDCSUtils)).First(m => m.Name == "setupEquipment" && m.GetParameters().Any(p => p.ParameterType == typeof(EntityAlive)));

        public static void Prefix(EntityAlive entity, bool isUI)
        {
            current = entity;
            isUi = isUI;
            covered = 0;
            if (onSkin == null) onSkin = new List<ItemClass>(); else onSkin.Clear();
        }

        public static void Postfix(GameObject _rig, SDCSUtils.TransformCatalog _boneCatalog)
        {
            if (_rig == null || onSkin == null || onSkin.Count == 0) return;
            var looks = new List<ItemClass>(onSkin);
            onSkin.Clear();
            bool fpv = !isUi && current?.emodel is EModelSDCS em && em.IsFPV;
            try
            {
                foreach (ItemClass look in looks)
                {
                    if (!CostumeLooks.TryGet(look, out CostumeLooks.Edit e)) continue;
                    foreach (SkinnedMeshRenderer r in _rig.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if (r.name != e.BasePart || r.GetComponentInParent<CostumeTag>(true) != null) continue; // the body, not gear
                        Material m = r.sharedMaterial;
                        if (m == null || !m.HasColor("_Tint")) continue; // skin only
                        CostumeLooks.Apply(r.gameObject, look);
                        if (e.Kit != null) CostumeKits.Add(r.gameObject, e, _boneCatalog, fpv, isUi);
                    }
                }
            }
            catch (Exception ex) { Log.Warning("[Attrition] Couldn't dress the body: " + ex.Message); }
        }

        public static Exception Finalizer(Exception __exception)
        {
            current = null;
            Pending.Slot = null;
            return __exception;
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = instructions.ToList();
            MethodInfo getCosmetic = AccessTools.Method(typeof(Equipment), nameof(Equipment.GetCosmeticSlot), new[] { typeof(int), typeof(bool) });
            MethodInfo listAdd = AccessTools.Method(typeof(List<SDCSUtils.SlotData>), "Add");
            ParameterInfo[] pars = original.GetParameters();
            int entityArg = Array.FindIndex(pars, p => p.ParameterType == typeof(EntityAlive));
            int tempArg = Array.FindIndex(pars, p => p.Name == "useTempCosmetics");

            int g = code.FindIndex(c => c.Calls(getCosmetic));
            if (g < 0 || g + 1 >= code.Count || !code[g + 1].IsStloc() || entityArg < 0 || tempArg < 0) return Fail(code, "can't find the wardrobe lookup");
            int flag = -1; // "has armor in this slot" is the first cgt.un + stloc after the lookup
            for (int i = g + 2; i < code.Count - 1; i++)
                if (code[i].opcode == OpCodes.Cgt_Un && code[i + 1].IsStloc()) { flag = i + 1; break; }
            if (flag < 0) return Fail(code, "can't find the armor check");
            int add = code.FindIndex(flag, c => c.Calls(listAdd));
            if (add < 0) return Fail(code, "can't find where the outfit is built");

            code[add] = new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(Patch_SetupEquipment), nameof(AddLook))).MoveLabelsFrom(code[add]);
            code.InsertRange(flag, new[]
            {
                LoadOf(code[g + 1]),
                CodeInstruction.LoadArgument(entityArg),
                CodeInstruction.LoadArgument(tempArg),
                CodeInstruction.Call(typeof(Patch_SetupEquipment), nameof(HasArmorOrShows)),
            });
            Log.Out("[Attrition] Wardrobe ready");
            return code;
        }

        private static IEnumerable<CodeInstruction> Fail(List<CodeInstruction> code, string why)
        {
            Log.Error("[Attrition] Outfit hook failed (" + why + "). The game version may have changed: costumes show only over armor, and Threadbare not at all.");
            return code;
        }

        private static CodeInstruction LoadOf(CodeInstruction st)
        {
            if (st.opcode == OpCodes.Stloc_0) return new CodeInstruction(OpCodes.Ldloc_0);
            if (st.opcode == OpCodes.Stloc_1) return new CodeInstruction(OpCodes.Ldloc_1);
            if (st.opcode == OpCodes.Stloc_2) return new CodeInstruction(OpCodes.Ldloc_2);
            if (st.opcode == OpCodes.Stloc_3) return new CodeInstruction(OpCodes.Ldloc_3);
            return new CodeInstruction(OpCodes.Ldloc, st.operand);
        }

        public static bool HasArmorOrShows(bool hasArmor, ItemClass cosmetic, EntityAlive entity, bool useTemp)
        {
            if (hasArmor) return true;
            if (entity?.equipment == null || cosmetic == ItemClass.MissingItem || !Wardrobe.IsCostume(cosmetic)) return false;
            // Only when the game will then pick the costume; otherwise it reads the empty armor slot.
            return useTemp || entity.equipment.HasCosmeticUnlocked(cosmetic).isUnlocked;
        }

        /// <summary>Once per slot; armor slots come before the clothing slots under them. A costume hides the clothing in its slot.</summary>
        public static void AddLook(List<SDCSUtils.SlotData> list, SDCSUtils.SlotData data)
        {
            ItemClass ic = Wardrobe.ItemFor(data);
            EquipmentSlots slot = ic is ItemClassArmor a ? a.EquipSlot : EquipmentSlots.None;
            if (slot >= EquipmentSlots.ClothingHead && slot <= EquipmentSlots.ClothingFeet && (covered & 1 << (slot - EquipmentSlots.ClothingHead)) != 0) return;
            if (Wardrobe.IsCostume(ic))
            {
                if (slot >= EquipmentSlots.Head && slot <= EquipmentSlots.Feet) covered |= 1 << (int)slot;
                if (CostumeLooks.TryGet(ic, out CostumeLooks.Edit e) && e.BasePart != null) { onSkin?.Add(ic); return; }
            }
            list.Add(data);
        }
    }

    /// <summary>Marks a dressed piece with the item it came from.</summary>
    public class CostumeTag : MonoBehaviour
    {
        public string Item;
    }

    /// <summary>
    /// Changes to a look, made after the game puts it on a player. The game copies every material per player as it stitches the
    /// outfit, so these never reach other players. Skin (the materials with a _Tint) is never recoloured.
    /// </summary>
    public static class CostumeLooks
    {
        public class Edit
        {
            public Color? Recolor;
            public readonly Dictionary<string, string> Textures = new Dictionary<string, string>();
            public string BasePart; // body, hands or feet
            public string Kit, KitSkin;
            public Color KitGlow = Color.black;
            public bool KitInFirstPerson;
        }

        private static readonly Dictionary<string, Edit> edits = new Dictionary<string, Edit>();

        public static void Clear() => edits.Clear();

        public static bool TryGet(ItemClass ic, out Edit e)
        {
            e = null;
            return ic != null && edits.TryGetValue(ic.GetItemName(), out e);
        }

        public static void Read(string item, Dictionary<string, string> p)
        {
            var e = new Edit();
            bool any = false;
            if (p.TryGetValue("CostumeRecolor", out string rc) && Numbers(rc, out float[] c)) { e.Recolor = new Color(c[0] / 255f, c[1] / 255f, c[2] / 255f, 1f); any = true; }
            if (p.TryGetValue("CostumeTextures", out string texs))
                foreach (string pair in texs.Split(';'))
                {
                    int eq = pair.IndexOf('=');
                    if (eq <= 0) continue;
                    e.Textures[pair.Substring(0, eq).Trim()] = pair.Substring(eq + 1).Trim();
                    any = true;
                }
            if (p.TryGetValue("CostumeBaseBody", out string bb) && bb.Trim().Length > 0) { e.BasePart = bb.Trim().ToLowerInvariant(); any = true; }
            if (p.TryGetValue("CostumeKit", out string kit) && p.TryGetValue("CostumeKitSkin", out string ks) && kit.Trim().Length > 0)
            {
                e.Kit = kit.Trim(); e.KitSkin = ks.Trim(); any = true;
                e.KitInFirstPerson = p.TryGetValue("EquipSlot", out string es) && es.Trim() == "Hands";
                if (p.TryGetValue("CostumeKitGlow", out string kg) && Numbers(kg, out float[] g)) e.KitGlow = new Color(g[0], g[1], g[2]);
                CostumeKits.Prepare(e.Kit);
            }
            if (any) edits[item] = e; else edits.Remove(item);
        }

        private static bool Numbers(string s, out float[] f)
        {
            string[] v = s.Split(',');
            f = new float[3];
            if (v.Length < 3) return false;
            for (int i = 0; i < 3; i++) if (!float.TryParse(v[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out f[i])) return false;
            return true;
        }

        public static void Apply(GameObject go, ItemClass ic)
        {
            if (go == null || ic == null) return;
            string name = ic.GetItemName();
            (go.GetComponent<CostumeTag>() ?? go.AddComponent<CostumeTag>()).Item = name;
            if (!edits.TryGetValue(name, out Edit e)) return;
            string sex = SDCSUtils.tmpArchetype?.Sex ?? "Male";
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null) continue;
                    foreach (KeyValuePair<string, string> t in e.Textures)
                    {
                        if (!m.HasTexture(t.Key)) continue;
                        Texture2D tex = CostumeTextures.Load(t.Value, sex, CostumeTextures.IsLinear(t.Key));
                        if (tex != null) m.SetTexture(t.Key, tex);
                    }
                    if (e.Recolor == null || m.HasColor("_Tint")) continue;
                    string p = colours.FirstOrDefault(m.HasColor);
                    if (p != null) m.SetColor(p, e.Recolor.Value);
                    else if (m.HasTexture("_Albedo")) m.SetTexture("_Albedo", CostumeTextures.Tint(m.GetTexture("_Albedo"), e.Recolor.Value));
                }
        }

        private static readonly string[] colours = { "_Color", "_BaseColor", "_TintColor", "_AlbedoColor" };
    }

    // Which look is being built: set just before the game stitches it, used once by Stitch.
    internal static class Pending
    {
        [ThreadStatic] public static SDCSUtils.SlotData Slot;
    }

    [HarmonyPatch(typeof(SDCSUtils), nameof(SDCSUtils.setupEquipmentSlot))]
    public static class Patch_SetupEquipmentSlot
    {
        public static bool Prepare() => Wardrobe.Ours;

        public static void Prefix(SDCSUtils.SlotData wornItem) => Pending.Slot = wornItem;
        public static void Postfix(Transform __result) { if (__result == null) Pending.Slot = null; }
    }

    [HarmonyPatch(typeof(SDCSUtils), nameof(SDCSUtils.setupHeadgearMorph))]
    public static class Patch_SetupHeadgearMorph
    {
        public static bool Prepare() => Wardrobe.Ours;

        public static void Prefix(SDCSUtils.SlotData _slotData) => Pending.Slot = _slotData;
        public static void Finalizer() => Pending.Slot = null;
    }

    [HarmonyPatch(typeof(SDCSUtils), nameof(SDCSUtils.Stitch))]
    public static class Patch_Stitch
    {
        public static bool Prepare() => Wardrobe.Ours;

        public static void Postfix(GameObject __result, SDCSUtils.TransformCatalog boneCatalog, bool isFPV, bool isUI)
        {
            SDCSUtils.SlotData slot = Pending.Slot;
            Pending.Slot = null;
            if (__result == null || slot == null) return;
            ItemClass ic = Wardrobe.ItemFor(slot);
            try
            {
                CostumeLooks.Apply(__result, ic);
                if (CostumeLooks.TryGet(ic, out CostumeLooks.Edit e) && e.Kit != null) CostumeKits.Add(__result, e, boneCatalog, isFPV, isUI);
            }
            catch (Exception x) { Log.Warning("[Attrition] Couldn't dress " + ic?.GetItemName() + ": " + x.Message); }
        }
    }

    /// <summary>Textures from the mod's folder, and tinted copies of the game's. Shared by everyone wearing the same thing.</summary>
    public static class CostumeTextures
    {
        private static readonly Dictionary<string, Texture2D> loaded = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Texture> tinted = new Dictionary<string, Texture>();
        private static readonly HashSet<string> missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static Material tintMat;
        private const int MaxTintSize = 2048; // a tinted 4096 texture would cost ~85 MB of video memory

        /// <summary>Normal and mask maps hold data, not colour, and must not be gamma corrected.</summary>
        public static bool IsLinear(string property) =>
            new[] { "Normal", "Mask", "RMO" }.Any(k => property.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);

        /// <summary>"Attrition/Costumes/textures/x_{sex}.png" -> its full path in that mod's folder.</summary>
        public static string Resolve(string spec, string sex)
        {
            spec = spec.Replace("{sex}", sex ?? "Male").Replace('\\', '/');
            int slash = spec.IndexOf('/');
            Mod mod = slash <= 0 ? null : ModManager.GetMod(spec.Substring(0, slash), true);
            return mod == null ? null : Path.Combine(mod.Path, spec.Substring(slash + 1));
        }

        public static Texture2D Load(string spec, string sex, bool linear)
        {
            string file = Resolve(spec, sex);
            if (file == null || !File.Exists(file))
            {
                if (missing.Add(spec + sex)) Log.Warning($"[Attrition] Texture not found: {spec} (for {sex})");
                return null;
            }
            string key = file + (linear ? "|lin" : "");
            if (loaded.TryGetValue(key, out Texture2D t) && t != null) return t;
            t = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { name = Path.GetFileNameWithoutExtension(file) };
            if (!t.LoadImage(File.ReadAllBytes(file), false))
            {
                Log.Warning("[Attrition] Not a PNG or JPG: " + file);
                UnityEngine.Object.Destroy(t);
                return null;
            }
            t.anisoLevel = 4;
            if ((t.width & 3) == 0 && (t.height & 3) == 0) t.Compress(true);
            t.Apply(false, true);
            return loaded[key] = t;
        }

        public static Texture Tint(Texture src, Color c)
        {
            if (src == null) return null;
            string key = src.GetInstanceID() + "|" + ColorUtility.ToHtmlStringRGBA(c);
            if (tinted.TryGetValue(key, out Texture done) && done != null) return done;
            if (tintMat == null)
            {
                Shader sh = Shader.Find("UI/Default");
                if (sh == null) return src;
                tintMat = new Material(sh);
            }
            float scale = Mathf.Min(1f, (float)MaxTintSize / Mathf.Max(src.width, src.height));
            int w = Mathf.Max(4, Mathf.RoundToInt(src.width * scale)), h = Mathf.Max(4, Mathf.RoundToInt(src.height * scale));
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = src.name + "_tint", useMipMap = true, autoGenerateMips = true, anisoLevel = 4,
                wrapMode = src.wrapMode, filterMode = FilterMode.Trilinear,
            };
            rt.Create();
            tintMat.color = c;
            Graphics.Blit(src, rt, tintMat);
            tinted[key] = rt;
            return rt;
        }

        /// <summary>The materials of an outfit, straight from the game's files.</summary>
        public static List<Material> MaterialsOfItem(ItemClass ic, Archetype who)
        {
            var mats = new List<Material>();
            if (ic?.SDCSData?.PrefabName == null) return mats;
            string path = ic.SDCSData.PrefabName.Replace("{sex}", who.Sex).Replace("{race}", who.Race).Replace("{variant}", who.Variant.ToString("00")).Replace("{hair}", "");
            GameObject go = DataLoader.LoadAsset<GameObject>(path);
            if (go == null) throw new Exception("couldn't load " + path);
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true)) mats.AddRange(r.sharedMaterials);
            return mats;
        }
    }
}

/// <summary>
/// items.xml: action="UnlockAttritionCostume, Attrition" costume="costumeAttrScavenger": unlocks that costume's wardrobe
/// pieces for whoever used the item. Global namespace on purpose: the game looks for "MinEventAction" + the name.
/// </summary>
[Preserve]
public class MinEventActionUnlockAttritionCostume : MinEventActionBase
{
    private string costume;

    public override bool ParseXmlAttribute(XAttribute _attribute)
    {
        if (_attribute.Name.LocalName == "costume") { costume = _attribute.Value; return true; }
        return base.ParseXmlAttribute(_attribute);
    }

    public override void Execute(MinEventParams _params)
    {
        if (!(_params.Self is EntityPlayerLocal player) || string.IsNullOrEmpty(costume)) return;
        List<ItemClassArmor> pieces = Attrition.Wardrobe.Pieces(costume);
        if (pieces.Count == 0) { Log.Warning($"[Attrition] No wardrobe pieces for '{costume}'"); return; }
        int fresh = 0;
        foreach (ItemClassArmor a in pieces)
        {
            if (player.equipment.HasCosmeticUnlocked(a).isUnlocked) continue;
            player.equipment.UnlockCosmeticItem(a);
            fresh++;
        }
        GameManager.ShowTooltip(player, string.Format(Localization.Get(fresh > 0 ? "costumesAttrUnlocked" : "costumesAttrAlready"), Localization.Get(costume)),
            string.Empty, fresh > 0 ? "quest_master_complete" : null);
    }
}
