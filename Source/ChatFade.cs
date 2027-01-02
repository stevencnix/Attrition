using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Chat lines on the left of the screen (who joined, who died) should fade after 7 s, but some players have had one
    /// stay for good. The game keeps them up for as long as it thinks the chat window is open, whether or not it is. So
    /// this asks the game nothing: 8 s after the last line the text is switched off, unless the cursor really is in the
    /// chat box. The log says what state the game was in if it would have left the line up ([Attrition] Chat stuck: ...).
    /// </summary>
    public static class ChatFade
    {
        private static readonly List<XUiC_ChatOutput> outputs = new List<XUiC_ChatOutput>(); // more than one after leaving and joining again
        private static float since;
        private static bool off;
        private static int logged;

        public static void Heard(XUiC_ChatOutput o)
        {
            if (!outputs.Contains(o)) outputs.Add(o);
            since = Time.unscaledTime;
            if (off) Show(true);
        }

        /// <summary>Somebody is really typing: the cursor is in a text box that is part of the chat window, and it can be seen.</summary>
        public static bool Typing()
        {
            UIInput box = UIInput.selection;
            if (box == null || !box.gameObject.activeInHierarchy) return false;
            foreach (XUiC_ChatOutput o in outputs)
            {
                Transform chat = o.xui?.FindWindowGroupByName(XUiC_Chat.ID)?.GetChildByType<XUiC_Chat>()?.ViewComponent?.UiTransform;
                if (chat != null && box.transform.IsChildOf(chat)) return true;
            }
            return false;
        }

        private static void Show(bool on)
        {
            off = !on;
            foreach (XUiC_ChatOutput o in outputs)
                if (o.txtOutput?.label != null) o.txtOutput.label.enabled = on;
        }

        public static void OnUpdate(ref ModEvents.SGameUpdateData _data)
        {
            outputs.RemoveAll(o => o?.txtOutput?.label == null); // its world is closed
            if (outputs.Count == 0) { off = false; return; }
            if (Typing()) { since = Time.unscaledTime; if (off) Show(true); return; } // the last lines come back while you type, as in the game
            if (!outputs.Exists(o => o.txtOutput.label.gameObject.activeInHierarchy)) { since += Time.unscaledDeltaTime; return; } // the whole screen layout is hidden (just spawned, F7): the game's own timer waits too
            XUiC_ChatOutput last = outputs[outputs.Count - 1];
            if (off || Time.unscaledTime - since < last.fadeoutWaitTime + last.fadeoutDuration + 1f) return;
            foreach (XUiC_ChatOutput o in outputs)
            {
                if (o.txtOutput.label.color.a < 0.05f || logged >= 5) continue;
                logged++;
                GUIWindowManager wm = o.xui?.playerUI?.windowManager;
                Log.Warning($"[Attrition] Chat stuck: alpha {o.txtOutput.label.color.a:0.##} (set to {o.txtOutput.Alpha:0.##}), time left {o.currentWaitTime:0.0}, chat window open {wm?.IsWindowOpen(XUiC_Chat.ID)}, " +
                            $"modal '{wm?.modalWindow?.Id}', output showing {o.windowGroup?.isShowing}, text box '{UIInput.selection?.name}', {outputs.Count} chat outputs. Switched it off.");
            }
            Show(false);
        }
    }

    [HarmonyPatch(typeof(XUiC_ChatOutput), nameof(XUiC_ChatOutput.addMessage))]
    public static class Patch_ChatHeard
    {
        public static void Postfix(XUiC_ChatOutput __instance) { if (ThreadManager.IsMainThread()) ChatFade.Heard(__instance); }
    }
}
