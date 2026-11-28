using System.Collections.Generic;
using HarmonyLib;
using Platform;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Craft from storage. While you stand inside one of your own land claims, the player-placed
    /// storage boxes in that claim count as part of your inventory for crafting: recipe lists, ingredient
    /// counts, the max-craft button, the craft check and the removal itself. Removal takes from your
    /// backpack and toolbelt first, then the boxes. Locked boxes you aren't allowed into are skipped.
    ///
    /// Only crafting sees the boxes (a context flag is set around the crafting UI calls), so ammo
    /// counts, repairs and everything else still use your own inventory.
    /// Multiplayer clients (settings.xml CraftFromStorage clients) count their synced copy of the boxes
    /// and ask the server to do the taking (NetPackageAttritionTake).
    /// </summary>
    public static class CraftFromStorage
    {
        public static int Depth;
        public static bool Active => Depth > 0 && Settings.CraftFromStorage;

        private static int cachedFrame = -1, totalsFrame = -1;
        private static readonly List<TEFeatureStorage> cache = new List<TEFeatureStorage>();
        private static readonly Dictionary<int, int> totals = new Dictionary<int, int>();

        public static void Enter() => Depth++;
        public static void Exit() { if (Depth > 0) Depth--; }

        /// <summary>Storage in the land claim the local player stands in (empty if none or not allowed).</summary>
        public static List<TEFeatureStorage> Boxes(EntityPlayerLocal p)
        {
            if (Time.frameCount == cachedFrame) return cache;
            cachedFrame = Time.frameCount;
            cache.Clear();
            if (p == null) return cache;
            // Clients read their synced copy of the crates; the server does the actual taking (NetPackageAttritionTake).
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer && !Settings.CraftFromStorageClients) return cache;
            Collect(p, PlatformManager.InternalLocalUserIdentifier, cache);
            return cache;
        }

        /// <summary>Server: the claim storage around any player (for client requests).</summary>
        public static List<TEFeatureStorage> BoxesFor(EntityPlayer p)
        {
            var list = new List<TEFeatureStorage>();
            PlatformUserIdentifierAbs id = GameManager.Instance.GetPersistentPlayerList()?.GetPlayerDataFromEntityID(p.entityId)?.PrimaryId;
            Collect(p, id, list);
            return list;
        }

        private static void Collect(EntityPlayer p, PlatformUserIdentifierAbs me, List<TEFeatureStorage> into)
        {
            List<TEFeatureStorage> cache = into;

            World w = p.world;
            PersistentPlayerData ppd = GameManager.Instance.GetPersistentPlayerList()?.GetPlayerDataFromEntityID(p.entityId);
            if (w == null || ppd?.LPBlocks == null || ppd.LPBlocks.Count == 0) return;

            int half = GameStats.GetInt(EnumGameStats.LandClaimSize) / 2;
            Vector3i? claim = null;
            foreach (Vector3i lcb in ppd.LPBlocks)
            {
                if (Mathf.Abs(p.position.x - lcb.x) <= half + 0.5f && Mathf.Abs(p.position.z - lcb.z) <= half + 0.5f) { claim = lcb; break; }
            }
            if (claim == null) return;

            Vector3i c = claim.Value;
            var seenChunks = new HashSet<long>();
            for (int x = c.x - half; x <= c.x + half + 15; x += 16)
            {
                for (int z = c.z - half; z <= c.z + half + 15; z += 16)
                {
                    if (!(w.GetChunkFromWorldPos(Mathf.Min(x, c.x + half), 0, Mathf.Min(z, c.z + half)) is Chunk chunk)) continue;
                    if (!seenChunks.Add(chunk.Key)) continue;
                    foreach (TileEntity te in chunk.tileEntities.list)
                    {
                        if (!(te is TileEntityComposite tec) || !tec.PlayerPlaced) continue;
                        TEFeatureStorage st = tec.GetFeature<TEFeatureStorage>();
                        if (st?.itemGrid == null) continue;
                        Vector3i pos = te.ToWorldPos();
                        if (Mathf.Abs(pos.x - c.x) > half || Mathf.Abs(pos.z - c.z) > half) continue;
                        if (st.lockFeature != null && st.lockFeature.IsLocked() && (me == null || !st.lockFeature.IsUserAllowed(me))) continue;
                        cache.Add(st);
                    }
                }
            }
        }

        /// <summary>
        /// How many of the item the claim crates hold. The crafting UI asks this for every ingredient of every
        /// recipe, many times a frame, so the crates are counted once per frame (and again after a take).
        /// </summary>
        public static int Count(EntityPlayerLocal p, ItemValue iv)
        {
            List<TEFeatureStorage> boxes = Boxes(p);
            if (totalsFrame != cachedFrame)
            {
                totalsFrame = cachedFrame;
                totals.Clear();
                foreach (TEFeatureStorage st in boxes)
                    foreach (ItemStack s in ClaimStorage.OriginalOf(st).items)
                        if (s != null && !s.IsEmpty() && (!s.itemValue.HasModSlots || !s.itemValue.HasMods()))
                            totals[s.itemValue.type] = (totals.TryGetValue(s.itemValue.type, out int t) ? t : 0) + s.count;
            }
            return totals.TryGetValue(iv.type, out int n) ? n : 0;
        }

        /// <summary>Take up to count of the item from the boxes. Returns how many were taken.</summary>
        public static int Take(EntityPlayerLocal p, ItemValue iv, int count, IList<ItemStack> removed) => TakeFrom(Boxes(p), iv, count, removed);

        public static int TakeFrom(List<TEFeatureStorage> boxes, ItemValue iv, int count, IList<ItemStack> removed)
        {
            int taken = 0;
            foreach (TEFeatureStorage st in boxes)
            {
                bool changed = false;
                ItemStack[] items = ClaimStorage.OriginalOf(st).items; // a crate's own grid, even while the merged view is open
                for (int i = 0; i < items.Length && taken < count; i++)
                {
                    ItemStack s = items[i];
                    if (s == null || s.IsEmpty() || s.itemValue.type != iv.type || s.itemValue.HasModSlots && s.itemValue.HasMods()) continue;
                    int n = ItemClass.GetForId(s.itemValue.type).CanStack() ? Mathf.Min(s.count, count - taken) : 1;
                    removed?.Add(new ItemStack(s.itemValue.Clone(), n));
                    StorageLog.Line($"craft took {s.itemValue.ItemClass?.Name} x{n} from crate {st.ToWorldPos()}[{i}] ({s.count} -> {s.count - n})");
                    s.count -= n;
                    taken += n;
                    if (s.count <= 0) s.Clear();
                    changed = true;
                }
                if (changed) st.Parent.SetModified();
                if (taken >= count) break;
            }
            if (taken > 0) totalsFrame = -1; // recount
            return taken;
        }

        public static EntityPlayerLocal Player(XUiM_PlayerInventory inv) => inv?.xui?.playerUI?.entityPlayer;
    }

    // ---- inventory: only while a crafting caller is asking ---------------------------------------

    [HarmonyPatch(typeof(XUiM_PlayerInventory), nameof(XUiM_PlayerInventory.GetItemCount), typeof(ItemValue))]
    public static class Patch_CfsCount
    {
        public static void Postfix(XUiM_PlayerInventory __instance, ItemValue _itemValue, ref int __result)
        {
            if (CraftFromStorage.Active && _itemValue != null) __result += CraftFromStorage.Count(CraftFromStorage.Player(__instance), _itemValue);
        }
    }

    [HarmonyPatch(typeof(XUiM_PlayerInventory), nameof(XUiM_PlayerInventory.GetAllItemStacks))]
    public static class Patch_CfsAllStacks
    {
        public static void Postfix(XUiM_PlayerInventory __instance, List<ItemStack> __result)
        {
            if (!CraftFromStorage.Active) return;
            foreach (TEFeatureStorage st in CraftFromStorage.Boxes(CraftFromStorage.Player(__instance)))
                foreach (ItemStack s in ClaimStorage.OriginalOf(st).items)
                    if (s != null && !s.IsEmpty()) __result.Add(s);
        }
    }

    [HarmonyPatch(typeof(XUiM_PlayerInventory), nameof(XUiM_PlayerInventory.HasItems))]
    public static class Patch_CfsHasItems
    {
        public static void Postfix(XUiM_PlayerInventory __instance, IList<ItemStack> _itemStacks, int _multiplier, ref bool __result)
        {
            if (__result || !CraftFromStorage.Active) return;
            EntityPlayerLocal p = CraftFromStorage.Player(__instance);
            foreach (ItemStack need in _itemStacks)
            {
                int have = __instance.backpack.GetItemCount(need.itemValue) + __instance.toolbelt.GetItemCount(need.itemValue) + CraftFromStorage.Count(p, need.itemValue);
                if (have < need.count * _multiplier) return;
            }
            __result = true;
        }
    }

    [HarmonyPatch(typeof(XUiM_PlayerInventory), nameof(XUiM_PlayerInventory.RemoveItems))]
    public static class Patch_CfsRemove
    {
        public static bool Prefix(XUiM_PlayerInventory __instance, IList<ItemStack> _itemStacks, int _multiplier, IList<ItemStack> _removedItems)
        {
            if (!CraftFromStorage.Active || !__instance.HasItems(_itemStacks, _multiplier)) return true;
            EntityPlayerLocal p = CraftFromStorage.Player(__instance);
            foreach (ItemStack need in _itemStacks)
            {
                int n = need.count * _multiplier;
                n -= __instance.backpack.DecItem(need.itemValue, n, _ignoreModdedItems: true, _removedItems);
                if (n > 0) n -= __instance.toolbelt.DecItem(need.itemValue, n, _ignoreModdedItems: true, _removedItems);
                if (n > 0)
                {
                    int took = CraftFromStorage.Take(p, need.itemValue, n, _removedItems); // local copy (instant UI)
                    if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer && took > 0)
                    {
                        SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(
                            NetPackageManager.GetPackage<NetPackageAttritionTake>().Setup(p.entityId, need.itemValue.type, took));
                        StorageLog.Line($"asked the server to take {need.itemValue.ItemClass?.Name} x{took} from claim storage");
                    }
                }
            }
            __instance.dispatchBackpackItemsChanged();
            __instance.dispatchToolbeltItemsChanged();
            return false;
        }
    }

    // ---- crafting callers: switch the context on around them -----------------------------------------

    [HarmonyPatch(typeof(ItemActionEntryCraft), nameof(ItemActionEntryCraft.OnActivated))]
    public static class Ctx_CraftActivate
    {
        public static void Prefix() => CraftFromStorage.Enter();
        public static void Finalizer() => CraftFromStorage.Exit();
    }

    [HarmonyPatch(typeof(ItemActionEntryCraft), nameof(ItemActionEntryCraft.hasItems))]
    public static class Ctx_CraftHasItems
    {
        public static void Prefix() => CraftFromStorage.Enter();
        public static void Finalizer() => CraftFromStorage.Exit();
    }

    [HarmonyPatch(typeof(XUiC_RecipeCraftCount), nameof(XUiC_RecipeCraftCount.calcMaxCraftable))]
    public static class Ctx_MaxCraftable
    {
        public static void Prefix() => CraftFromStorage.Enter();
        public static void Finalizer() => CraftFromStorage.Exit();
    }

    [HarmonyPatch(typeof(XUiC_IngredientEntry), nameof(XUiC_IngredientEntry.GetBindingValueInternal))]
    public static class Ctx_IngredientCounts
    {
        public static void Prefix() => CraftFromStorage.Enter();
        public static void Finalizer() => CraftFromStorage.Exit();
    }

    [HarmonyPatch(typeof(XUiC_RecipeTrackerIngredientEntry), nameof(XUiC_RecipeTrackerIngredientEntry.GetBindingValueInternal))]
    public static class Ctx_TrackerCounts
    {
        public static void Prefix() => CraftFromStorage.Enter();
        public static void Finalizer() => CraftFromStorage.Exit();
    }

    /// <summary>Recipe list highlighting: add the boxes to the list it checks (not for workstation input grids).</summary>
    [HarmonyPatch(typeof(XUiC_RecipeList), nameof(XUiC_RecipeList.BuildRecipeInfosList))]
    public static class Patch_CfsRecipeList
    {
        public static void Prefix(XUiC_RecipeList __instance, List<ItemStack> _items)
        {
            if (!Settings.CraftFromStorage || _items == null) return;
            if (__instance.windowGroup?.Controller?.GetChildByType<XUiC_WorkstationInputGrid>() != null) return;
            foreach (TEFeatureStorage st in CraftFromStorage.Boxes(__instance.xui?.playerUI?.entityPlayer))
                foreach (ItemStack s in ClaimStorage.OriginalOf(st).items)
                    if (s != null && !s.IsEmpty()) _items.Add(s);
        }
    }
}

namespace Attrition
{
    /// <summary>Client to server: take items from the claim storage around this player (craft from storage).</summary>
    [UnityEngine.Scripting.Preserve]
    public class NetPackageAttritionTake : NetPackage
    {
        private int entityId, itemType, count;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToServer;

        public NetPackageAttritionTake Setup(int id, int type, int n) { entityId = id; itemType = type; count = n; return this; }

        public override void read(PooledBinaryReader br) { entityId = br.ReadInt32(); itemType = br.ReadInt32(); count = br.ReadInt32(); }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            System.IO.BinaryWriter w = bw;
            w.Write((int)entityId); w.Write((int)itemType); w.Write((int)count);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (!Settings.CraftFromStorage || !Settings.CraftFromStorageClients || count <= 0) return;
            if (!ValidEntityIdForSender(entityId)) return; // a client may only take from its own claim
            if (!(_world?.GetEntity(entityId) is EntityPlayer p)) return;
            int took = CraftFromStorage.TakeFrom(CraftFromStorage.BoxesFor(p), new ItemValue(itemType), count, null);
            if (took < count)
                StorageLog.Warn($"client {p.EntityName} asked for {ItemClass.GetForId(itemType)?.Name} x{count} from claim storage, only {took} were there (stale copy)");
            else
                StorageLog.Line($"took {ItemClass.GetForId(itemType)?.Name} x{took} from claim storage for {p.EntityName}");
        }
    }
}
