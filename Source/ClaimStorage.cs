using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>Detailed storage log: game log ([Attrition][Storage]) and Attrition_storage.log in the save folder.</summary>
    public static class StorageLog
    {
        // Lines are buffered and written to the file once per frame (Flush), not opened and closed per line.
        private static readonly System.Text.StringBuilder pending = new System.Text.StringBuilder();

        public static void Line(string text)
        {
            if (!Settings.StorageLog) return;
            Log.Out("[Attrition][Storage] " + text);
            pending.Append(DateTime.Now.ToString("HH:mm:ss.fff ")).Append(text).Append('\n');
        }

        public static void Warn(string text)
        {
            Log.Warning("[Attrition][Storage] " + text);
            if (Settings.StorageLog) pending.Append(DateTime.Now.ToString("HH:mm:ss.fff ")).Append("WARNING ").Append(text).Append('\n');
        }

        public static void Flush()
        {
            if (pending.Length == 0) return;
            try { File.AppendAllText(Path.Combine(GameIO.GetSaveGameDir(), "Attrition_storage.log"), pending.ToString()); }
            catch { /* the game log has it */ }
            pending.Clear();
        }

        public static string Item(ItemStack s) =>
            s == null || s.IsEmpty() ? "empty" : $"{s.itemValue.ItemClass?.Name ?? "?"} x{s.count}" + (s.itemValue.HasQuality ? $" q{s.itemValue.Quality}" : "");
    }

    /// <summary>
    /// Merged claim storage (settings.xml ClaimStorage merged, on by default): opening any player-placed crate inside your
    /// own land claim shows every crate in that claim as one scrolling grid (9 wide), sized by the total
    /// of their slots. Items physically stay in their own crates: the merged grid is a view.
    ///
    /// How: on open, the opened crate is temporarily given a combined grid whose slots reference the
    /// other crates' stacks. Every frame while open, and on close, each slot is written back to the
    /// crate it belongs to. Saving always writes the crate's own grid. If any crate in the view is
    /// destroyed, the window closes. On close an integrity audit compares item totals (crates plus your
    /// inventory) with the totals at open and warns about anything that appeared or vanished.
    /// Single player and hosts.
    /// </summary>
    public static class ClaimStorage
    {
        public const int Columns = 9;
        public const int MaxRows = 100;

        private class Part
        {
            public TEFeatureStorage Storage;
            public ItemStackGrid Grid;      // the crate's own grid
            public int Offset, Length;
            public Vector3i Pos;
            public int[] LastType, LastCount;   // what each slot held at the last sync (catches in-place stack changes)
        }

        private static TEFeatureStorage opened;
        private static ItemStackGrid original, combined;
        private static readonly List<Part> parts = new List<Part>();
        private static Dictionary<int, int> snapshot;
        private static XUi xuiRef;
        private static XUiC_LootContainer lootRef;
        private static int mapped;

        public static bool IsMerged(TEFeatureStorage st) => st != null && st == opened;
        public static ItemStackGrid OriginalOf(TEFeatureStorage st) => st == opened ? original : st?.itemGrid;

        public static void TryOpen(XUiC_LootWindow window, TEFeatureStorage te)
        {
            if (opened != null) Close(te == null ? "window closed" : "another crate opened");
            if (!Settings.MergedClaimStorage || te?.itemGrid == null) return;
            EntityPlayerLocal p = window.xui?.playerUI?.entityPlayer;
            if (p == null) return;
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) { StorageLog.Line("merged view skipped: remote client"); return; }

            List<TEFeatureStorage> boxes = CraftFromStorage.OwnBoxes(p);
            if (!boxes.Contains(te)) { StorageLog.Line($"merged view skipped: crate at {te.ToWorldPos()} is not in your land claim (or not player-placed)"); return; }

            parts.Clear();
            // The opened crate first, then crates holding the most stacks, then empty ones (so a cap drops empties first).
            var ordered = new List<TEFeatureStorage> { te };
            ordered.AddRange(boxes.Where(b => b != te)
                .OrderByDescending(Stacks)
                .ThenBy(b => b.ToWorldPos().y).ThenBy(b => b.ToWorldPos().x).ThenBy(b => b.ToWorldPos().z));
            int cap = Columns * MaxRows, offset = 0;
            foreach (TEFeatureStorage b in ordered)
            {
                int len = b.itemGrid.Length;
                if (offset + len > cap)
                {
                    int st = Stacks(b);
                    string msg = $"crate at {b.ToWorldPos()} ({len} slots, {st} stacks) left out: merged view is capped at {cap} slots";
                    if (st > 0) StorageLog.Warn(msg); else StorageLog.Line("  " + msg);
                    continue;
                }
                var part = new Part { Storage = b, Grid = b.itemGrid, Offset = offset, Length = len, Pos = b.ToWorldPos(), LastType = new int[len], LastCount = new int[len] };
                for (int j = 0; j < len; j++) Remember(part, j, b.itemGrid.items[j]);
                parts.Add(part);
                offset += len;
            }
            mapped = offset;
            if (parts.Count <= 1) { parts.Clear(); StorageLog.Line("merged view skipped: only one crate in the claim"); return; }

            int rows = Mathf.CeilToInt(mapped / (float)Columns);
            combined = ItemStackGrid.Create(new Vector2i(Columns, rows), XUiC_ItemStack.StackLocationTypes.LootContainer, false, false, te.itemGrid.holder);
            foreach (Part pt in parts)
                for (int j = 0; j < pt.Length; j++) combined.items[pt.Offset + j] = pt.Grid.items[j];

            opened = te;
            original = te.itemGrid;
            te.itemGrid = combined;
            xuiRef = window.xui;
            lootRef = window.lootContainer;
            foreach (Part pt in parts) pt.Storage.Parent.Destroyed += OnCrateDestroyed;
            snapshot = Totals(p);

            StorageLog.Line($"OPEN merged view from crate at {te.ToWorldPos()}: {parts.Count} of {boxes.Count} crates, {mapped} slots ({Columns}x{rows}, {Columns * rows - mapped} spare), {parts.Sum(x => Stacks(x.Storage))} stacks");
            foreach (Part pt in parts)
                StorageLog.Line($"  crate {pt.Pos}: slots {pt.Offset}-{pt.Offset + pt.Length - 1} ({pt.Length}), {pt.Grid.items.Count(s => s != null && !s.IsEmpty())} stacks");
        }

        /// <summary>Write every merged slot back to the crate that owns it. Logs each change. True if any slot's item or count changed.</summary>
        public static bool SyncBack(string why)
        {
            if (opened == null || combined == null) return false;
            int changes = 0;
            bool anyEdited = false;
            foreach (Part pt in parts)
            {
                bool changed = false;
                for (int j = 0; j < pt.Length; j++)
                {
                    ItemStack now = combined.items[pt.Offset + j];
                    if (now == null) { now = ItemStack.Empty.Clone(); combined.items[pt.Offset + j] = now; }
                    bool replaced = !ReferenceEquals(now, pt.Grid.items[j]);
                    int nowType = now.IsEmpty() ? 0 : now.itemValue.type, nowCount = now.IsEmpty() ? 0 : now.count;
                    bool edited = nowType != pt.LastType[j] || nowCount != pt.LastCount[j];
                    if (!replaced && !edited) continue;
                    if (edited)
                    {
                        anyEdited = true;
                        string before = pt.LastType[j] == 0 ? "empty" : $"{ItemClass.GetForId(pt.LastType[j])?.Name ?? "?"} x{pt.LastCount[j]}";
                        StorageLog.Line($"  [{why}] slot {pt.Offset + j} -> crate {pt.Pos}[{j}]: {before} => {StorageLog.Item(now)}");
                    }
                    pt.Grid.items[j] = now;
                    Remember(pt, j, now);
                    changed = true;
                    changes++;
                }
                if (!changed) continue;
                // The opened crate: vanilla already marked it modified for UI changes, and SetModified would
                // redraw the whole merged window and re-send it. Marking its chunk is enough to save it.
                if (pt.Storage == opened) pt.Storage.Parent.SetChunkModified();
                else pt.Storage.Parent.SetModified();
            }
            // Spare slots past the last crate belong to nobody: move anything there into free mapped slots.
            for (int i = mapped; i < combined.items.Length; i++)
            {
                ItemStack s = combined.items[i];
                if (s == null || s.IsEmpty()) continue;
                int free = Array.FindIndex(combined.items, 0, mapped, x => x == null || x.IsEmpty());
                if (free >= 0)
                {
                    combined.items[free] = s;
                    combined.items[i] = ItemStack.Empty.Clone();
                    StorageLog.Line($"  [{why}] spare slot {i}: moved {StorageLog.Item(s)} into slot {free}");
                    changes++;
                    anyEdited = true;
                }
            }
            if (changes > 0) opened.Parent.SetChunkModified();
            return anyEdited;
        }

        private static int Stacks(TEFeatureStorage b) => b.itemGrid.items.Count(x => x != null && !x.IsEmpty());

        private static float lastWriteLog = -10f;

        public static void LogWrite(TEFeatureStorage st)
        {
            if (Time.time - lastWriteLog < 2f) return; // the game writes a crate several times per change; once is enough
            lastWriteLog = Time.time;
            StorageLog.Line($"save/send of crate {st.ToWorldPos()} while merged: wrote its own {OriginalOf(st).Length} slots");
        }

        private static void Remember(Part pt, int j, ItemStack s)
        {
            bool empty = s == null || s.IsEmpty();
            pt.LastType[j] = empty ? 0 : s.itemValue.type;
            pt.LastCount[j] = empty ? 0 : s.count;
        }

        // The window's full redraw (every slot of the merged grid) is deferred to once per frame: the game asks
        // for it on each change, several times per change, and once per item when quick stacking.
        private static XUiC_LootContainer redrawPending;
        private static bool redrawing;

        /// <summary>True when the merged window's redraw was deferred to Tick.</summary>
        public static bool DeferRedraw(XUiC_LootContainer c, ITileEntity te)
        {
            if (redrawing || opened == null || te != (ITileEntity)opened.Parent && te != (ITileEntity)opened) return false;
            redrawPending = c;
            return true;
        }

        public static void Tick()
        {
            if (opened != null)
            {
                // A stack can change in place without the window hearing of it: eating or drinking from the
                // merged view uses the stack itself, and its change is reported only to the crate it lives in,
                // so the window kept showing the old count (and moving that stale stack wrote it back).
                // Any change found here redraws the window from the crates.
                if (SyncBack("frame") && lootRef != null) redrawPending = lootRef;
                if (redrawPending != null)
                {
                    XUiC_LootContainer c = redrawPending;
                    redrawPending = null;
                    redrawing = true;
                    try { c.OnTileEntityChanged(opened.Parent); }
                    finally { redrawing = false; }
                }
            }
            StorageLog.Flush();
        }

        public static void Close(string why)
        {
            if (opened == null) return;
            SyncBack("close");
            EntityPlayerLocal p = xuiRef?.playerUI?.entityPlayer;

            // Anything still in spare slots goes to the player (or the ground).
            for (int i = mapped; i < combined.items.Length; i++)
            {
                ItemStack s = combined.items[i];
                if (s == null || s.IsEmpty()) continue;
                ItemStack give = s.Clone();
                combined.items[i] = ItemStack.Empty.Clone();
                bool ok = xuiRef?.PlayerInventory != null && xuiRef.PlayerInventory.AddItem(give, false);
                if (!ok && p != null) GameManager.Instance.ItemDropServer(give, p.GetPosition(), Vector3.zero, p.entityId);
                StorageLog.Line($"  spare slot {i}: returned {StorageLog.Item(s)} to {(ok ? "your inventory" : "the ground")}");
            }

            foreach (Part pt in parts) pt.Storage.Parent.Destroyed -= OnCrateDestroyed;
            opened.itemGrid = original;
            opened.SetModified();
            StorageLog.Line($"CLOSE merged view ({why}), crate at {opened.ToWorldPos()} restored to its own {original.Length} slots");

            if (p != null && snapshot != null) Audit(snapshot, Totals(p));
            opened = null; original = null; combined = null; snapshot = null; xuiRef = null; lootRef = null; parts.Clear();
            redrawPending = null;
            StorageLog.Flush();
        }

        private static void OnCrateDestroyed(ITileEntity te)
        {
            StorageLog.Warn($"crate at {te?.ToWorldPos()} was destroyed while in the merged view: closing the window");
            XUi x = xuiRef;
            Close("crate destroyed");
            x?.playerUI?.windowManager?.Close(XUiC_LootWindowGroup.ID);
        }

        /// <summary>Item totals in all claim crates (their own grids) plus the player's backpack and toolbelt.</summary>
        private static Dictionary<int, int> Totals(EntityPlayerLocal p)
        {
            var t = new Dictionary<int, int>();
            void add(ItemStack s) { if (s != null && !s.IsEmpty()) t[s.itemValue.type] = (t.TryGetValue(s.itemValue.type, out int n) ? n : 0) + s.count; }
            foreach (Part pt in parts) foreach (ItemStack s in pt.Grid.items) add(s);
            if (p?.bag?.itemGrid?.items != null) foreach (ItemStack s in p.bag.itemGrid.items) add(s);
            if (p?.inventory != null) for (int i = 0; i < p.inventory.SlotCount; i++) add(p.inventory.GetItem(i));
            return t;
        }

        private static void Audit(Dictionary<int, int> before, Dictionary<int, int> after)
        {
            int issues = 0;
            foreach (int type in before.Keys.Union(after.Keys))
            {
                before.TryGetValue(type, out int b);
                after.TryGetValue(type, out int a);
                if (a == b) continue;
                issues++;
                string name = ItemClass.GetForId(type)?.Name ?? type.ToString();
                StorageLog.Warn($"AUDIT {name}: {b} before, {a} after ({(a > b ? "+" : "")}{a - b}). Expected only if you dropped, used, or picked up items while the window was open.");
            }
            StorageLog.Line(issues == 0 ? "AUDIT ok: every item accounted for (crates + your inventory)." : $"AUDIT found {issues} item type(s) changed; see warnings above.");
        }
    }

    [HarmonyPatch(typeof(XUiC_LootWindow), nameof(XUiC_LootWindow.SetTileEntityChest))]
    public static class Patch_MergedOpen
    {
        public static void Prefix(XUiC_LootWindow __instance, TEFeatureStorage _te) => ClaimStorage.TryOpen(__instance, _te);
    }

    /// <summary>
    /// The storage window has 900 slots (windows.xml, for the merged view), but a normal crate uses only
    /// its own size. Every slot still ran its per-frame input handling. Slots past the open container's
    /// size are hidden and empty, so their per-frame update is skipped.
    /// </summary>
    [HarmonyPatch(typeof(XUiC_LootContainer), nameof(XUiC_LootContainer.SetSlots))]
    public static class Patch_LootUnusedSlots
    {
        public static readonly HashSet<XUiC_ItemStack> Unused = new HashSet<XUiC_ItemStack>();

        public static void Postfix(XUiC_LootContainer __instance, TEFeatureStorage _lootContainer)
        {
            Unused.Clear();
            XUiC_ItemStack[] slots = __instance.itemControllers;
            int used = _lootContainer?.ItemGrid?.Length ?? 0;
            if (slots == null) return;
            for (int i = used; i < slots.Length; i++) Unused.Add(slots[i]);
        }
    }

    [HarmonyPatch(typeof(XUiC_ItemStack), nameof(XUiC_ItemStack.Update))]
    public static class Patch_LootUnusedSlotUpdate
    {
        public static bool Prefix(XUiC_ItemStack __instance) =>
            Patch_LootUnusedSlots.Unused.Count == 0 || !Patch_LootUnusedSlots.Unused.Contains(__instance);
    }

    /// <summary>Merged view: one full window redraw per frame at most (see ClaimStorage.Tick).</summary>
    [HarmonyPatch(typeof(XUiC_LootContainer), nameof(XUiC_LootContainer.OnTileEntityChanged))]
    public static class Patch_MergedRedraw
    {
        public static bool Prefix(XUiC_LootContainer __instance, ITileEntity _te) => !ClaimStorage.DeferRedraw(__instance, _te);
    }

    [HarmonyPatch(typeof(XUiC_LootWindow), nameof(XUiC_LootWindow.OnClose))]
    public static class Patch_MergedClose
    {
        public static void Postfix()
        {
            ClaimStorage.Close("window closed");
            Patch_LootUnusedSlots.Unused.Clear();
        }
    }

    /// <summary>Saving or sending the opened crate always writes its own grid, never the merged view.</summary>
    [HarmonyPatch(typeof(TEFeatureStorage), nameof(TEFeatureStorage.Write))]
    public static class Patch_MergedWrite
    {
        public static void Prefix(TEFeatureStorage __instance, out ItemStackGrid __state)
        {
            __state = null;
            if (!ClaimStorage.IsMerged(__instance)) return;
            ClaimStorage.SyncBack("save");
            __state = __instance.itemGrid;
            __instance.itemGrid = ClaimStorage.OriginalOf(__instance);
            ClaimStorage.LogWrite(__instance);
        }

        public static void Finalizer(TEFeatureStorage __instance, ItemStackGrid __state)
        {
            if (__state != null) __instance.itemGrid = __state;
        }
    }
}
