using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Platform;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// What others found out before you. A note tells of one living boss: where it lives, what it does, how to
    /// kill it and what it carries. Loot holds blank ones (Config/loot.xml); as a container is filled the server
    /// writes one out, about a boss not far off that nobody has a note on yet. What it says is kept on the item,
    /// so it can be read again, kept in a box or handed to a friend. Reading it marks the place on your map.
    /// </summary>
    public static class BossNotes
    {
        public const string Item = "attritionBossNote";
        private const string Kind = "attritionBoss", X = "attritionBossX", Z = "attritionBossZ", How = "attritionBossHow", Where = "attritionBossWhere";
        private enum Lives { Holds, Roams, Wild, Moon }

        // ---- Writing them: server ----

        /// <summary>Blank notes among these become real ones, or go if there is nothing left to tell.</summary>
        public static void Fill(List<ItemStack> loot, EntityPlayer p)
        {
            if (loot == null) return;
            for (int i = loot.Count - 1; i >= 0; i--)
            {
                if (loot[i]?.itemValue?.ItemClass == null || loot[i].itemValue.ItemClass.GetItemName() != Item) continue;
                ItemValue v = Write(p);
                if (v == null) loot.RemoveAt(i); else loot[i] = new ItemStack(v, 1);
            }
        }

        public static ItemValue Write(EntityPlayer p)
        {
            if (!Settings.Bosses || !Settings.BossesNotes || !Registry.Loaded || !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return null;
            ItemValue v = ItemClass.GetItem(Item);
            if (v == null || v.IsEmpty()) return null;
            v = v.Clone();
            List<Bosses.Record> can = Bosses.All.Where(r => !r.Dead && !r.Test && !r.Moon && (!r.Wild || Settings.BossesWild)).ToList();
            if (Settings.BossesMoon && (can.Count == 0 || Random.value < 0.06f))
            {
                v.SetMetadata(Kind, (int)BossKind.Harvest);
                v.SetMetadata(How, (int)Lives.Moon);
                return v;
            }
            if (can.Count == 0) return null;
            if (can.Any(r => !r.Noted)) can.RemoveAll(r => r.Noted);
            if (p != null) can = can.OrderBy(r => new Vector2(r.Pos.x - p.position.x, r.Pos.z - p.position.z).sqrMagnitude).Take(4).ToList();
            Bosses.Record about = can[Random.Range(0, can.Count)];
            if (!about.Noted)
            {
                about.Noted = true;
                about.NotePos = about.Pos; // a roamer stays round here from now on, so this stays true
                Registry.Save();
            }
            v.SetMetadata(Kind, (int)about.Kind);
            v.SetMetadata(X, Mathf.RoundToInt(about.NotePos.x));
            v.SetMetadata(Z, Mathf.RoundToInt(about.NotePos.z));
            v.SetMetadata(How, (int)(about.Wild ? Lives.Wild : about.Roams ? Lives.Roams : Lives.Holds));
            v.SetMetadata(Where, Registry.Districts.TryGetValue(about.Home, out Zone zone) ? (int)zone : (int)Zone.Default);
            return v;
        }

        // ---- Reading them: each player's own game ----

        private static bool Read(ItemValue v, out BossKind kind, out Lives how, out Vector3 at)
        {
            kind = default;
            how = default;
            at = Vector3.zero;
            if (v == null || !v.TryGetMetadata(Kind, out int k) || !v.TryGetMetadata(How, out int h)) return false;
            if (!System.Enum.IsDefined(typeof(BossKind), k)) return false;
            kind = (BossKind)k;
            how = (Lives)h;
            if (v.TryGetMetadata(X, out int x) && v.TryGetMetadata(Z, out int z)) at = new Vector3(x, 0f, z);
            return true;
        }

        public static bool Is(ItemValue v) => v?.ItemClass != null && v.ItemClass.GetItemName() == Item;

        public static string Text(ItemValue v)
        {
            if (!Read(v, out BossKind kind, out Lives how, out Vector3 at))
                return Loc.Get("attritionNoteBlank", "Whatever was written here, the rain got to it first.");
            string where;
            if (how == Lives.Moon) where = Loc.Get("attritionNoteMoon", "Nobody knows where it waits. It walks only on blood moons, from the second on, and then everyone can see it on their map.");
            else
            {
                string spot = ValueDisplayFormatters.WorldPos(at);
                v.TryGetMetadata(Where, out int zone);
                where = how == Lives.Wild ? Loc.Format("attritionNoteWild", "Out in the wild, at {0}.", spot)
                    : how == Lives.Roams ? Loc.Format("attritionNoteRoams", "Roams with others, around {0}.", spot)
                    : Loc.Format("attritionNoteHolds", "Holds a district ({0}), at {1}.", Loc.ZoneName((Zone)zone), spot);
                EntityPlayerLocal me = GameManager.Instance.World?.GetPrimaryPlayer();
                if (me != null)
                {
                    Vector3 to = at - me.position;
                    to.y = 0f;
                    where += " " + Loc.Format("attritionNoteAway", "That's {0} m {1} of here.", Mathf.RoundToInt(to.magnitude / 10f) * 10, MovingHerds.Direction(to));
                }
            }
            return Bosses.Name(kind).ToUpperInvariant()
                + "\n\n" + Loc.Format("attritionNoteWhere", "Where: {0}", where)
                + "\n\n" + Loc.Format("attritionNoteHow", "How to kill it: {0}", Bosses.Hint(kind))
                + "\n\n" + Loc.Format("attritionBossPrize", "It carries: {0}.", Bosses.Prize(kind));
        }

        public static void Open(EntityPlayerLocal p, ItemValue v)
        {
            if (p == null) return;
            string text = Text(v);
            if (Read(v, out BossKind kind, out Lives how, out Vector3 at) && how != Lives.Moon)
            {
                BossMap.Mark(p, kind, at);
                text += "\n\n" + Loc.Get("attritionNoteMarked", "It's marked on your map.");
            }
            XUi ui = LocalPlayerUI.GetUIForPlayer(p)?.xui;
            if (ui != null) XUiC_MessageBoxWindowGroup.ShowOk(ui, Localization.Get(Item), text, "", null, false);
        }
    }

    /// <summary>The markers: one for each note you've read, until that boss is dead, and the Red Harvest's while it walks.</summary>
    public static class BossMap
    {
        private const string Icon = "ui_game_symbol_skull", MoonClass = "attrition_redharvest";
        private static NavObject moon;
        private static float heard;
        private static World world;

        private static string Label(BossKind kind) => Loc.Format("attritionMarkerBoss", "Boss: {0}", Bosses.Name(kind));

        public static void Mark(EntityPlayerLocal p, BossKind kind, Vector3 at)
        {
            if (Find(p, kind, at) != null) return;
            Census.AddMarker(p, new Vector3i(Mathf.RoundToInt(at.x), Mathf.RoundToInt(p.position.y), Mathf.RoundToInt(at.z)), Icon, Label(kind), new Color(1f, 0.35f, 0.2f));
        }

        private static Waypoint Find(EntityPlayerLocal p, BossKind kind, Vector3 at)
        {
            foreach (Waypoint wp in p.Waypoints.Collection.list)
                if (wp.icon == Icon && Mathf.Abs(wp.pos.x - at.x) < 3f && Mathf.Abs(wp.pos.z - at.z) < 3f && wp.name.Text == Label(kind)) return wp;
            return null;
        }

        /// <summary>It's dead: the place means nothing now.</summary>
        public static void Unmark(BossKind kind, Vector3 at)
        {
            EntityPlayerLocal p = GameManager.Instance.World?.GetPrimaryPlayer();
            Waypoint wp = p != null ? Find(p, kind, at) : null;
            if (wp == null) return;
            NavObjectManager.Instance.UnRegisterNavObject(wp.navObject);
            p.Waypoints.Collection.Remove(wp);
        }

        public static void Moon(bool walks, Vector3 at)
        {
            if (GameManager.IsDedicatedServer) return;
            if (!walks) { Drop(); return; }
            heard = Time.time;
            world = GameManager.Instance.World;
            EntityPlayerLocal p = world?.GetPrimaryPlayer();
            if (at.y <= 0f && p != null) at.y = p.position.y;
            if (moon != null) { moon.TrackedPosition = at; return; }
            moon = NavObjectManager.Instance.RegisterNavObject(MoonClass, at);
            if (moon != null) moon.name = Bosses.Name(BossKind.Harvest);
        }

        private static void Drop()
        {
            if (moon != null) NavObjectManager.Instance.UnRegisterNavObject(moon);
            moon = null;
        }

        /// <summary>No word of it for a while, or another world: it's not there any more.</summary>
        public static void OnUpdate(ref ModEvents.SGameUpdateData _data)
        {
            if (moon != null && (Time.time - heard > 30f || GameManager.Instance?.World != world)) Drop();
        }

        /// <summary>Server: tell every game, this one too.</summary>
        public static void Tell(bool walks, Vector3 at)
        {
            SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(NetPackageManager.GetPackage<NetPackageAttritionBossMark>().Setup(walks ? 1 : 0, BossKind.Harvest, at));
            Moon(walks, at);
        }

        public static void TellDead(BossKind kind, Vector3 at)
        {
            SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(NetPackageManager.GetPackage<NetPackageAttritionBossMark>().Setup(2, kind, at));
            Unmark(kind, at);
        }
    }

    /// <summary>0: the Red Harvest is gone. 1: it's here. 2: this boss is dead, take its marker off.</summary>
    [Preserve]
    public class NetPackageAttritionBossMark : NetPackage
    {
        private int what;
        private BossKind kind;
        private Vector3 at;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionBossMark Setup(int what, BossKind kind, Vector3 at) { this.what = what; this.kind = kind; this.at = at; return this; }

        public override void read(PooledBinaryReader br)
        {
            what = br.ReadByte();
            kind = (BossKind)br.ReadByte();
            at = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            System.IO.BinaryWriter w = bw;
            w.Write((byte)what); w.Write((byte)kind);
            w.Write((float)at.x); w.Write((float)at.y); w.Write((float)at.z);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world == null) return;
            if (what == 2) BossMap.Unmark(kind, at); else BossMap.Moon(what == 1, at);
        }
    }

    /// <summary>Config/items.xml: the note has been read.</summary>
    [Preserve]
    public class MinEventActionAttritionNote : MinEventActionBase
    {
        public override void Execute(MinEventParams _params)
        {
            if (_params.Self is EntityPlayerLocal p && BossNotes.Is(_params.ItemValue)) BossNotes.Open(p, _params.ItemValue);
        }
    }

    [HarmonyPatch(typeof(LootContainer), nameof(LootContainer.Spawn))]
    public static class Patch_BossNotesLoot
    {
        public static void Postfix(List<ItemStack> __result, EntityPlayer player)
        {
            try { BossNotes.Fill(__result, player); }
            catch (System.Exception e) { Log.Warning($"[Attrition] Boss note: {e.Message}"); }
        }
    }

    /// <summary>Looking at one in your pack shows what it says.</summary>
    [HarmonyPatch(typeof(XUiC_ItemInfoWindow), nameof(XUiC_ItemInfoWindow.GetBindingValueInternal))]
    public static class Patch_BossNotesInfo
    {
        public static void Postfix(XUiC_ItemInfoWindow __instance, ref string value, string bindingName)
        {
            if (bindingName != "itemdescription" || __instance.itemStack == null || __instance.itemStack.IsEmpty() || !BossNotes.Is(__instance.itemStack.itemValue)) return;
            value = BossNotes.Text(__instance.itemStack.itemValue);
        }
    }
}
