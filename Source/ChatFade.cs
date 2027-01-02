using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Chat lines on the left of the screen (who joined, who died) should fade after 7 s, but players have had one stay
    /// for good. The game keeps them up for as long as it thinks the chat window is open, and can't fade them if that part
    /// of its interface stops updating. This is a backstop for both: once a line's time is up and nobody is
    /// typing, it's hidden, and the log says what state the game was in ([Attrition] Chat stuck: ...).
    /// </summary>
    public static class ChatFade
    {
        private static XUiC_ChatOutput output;
        private static float since;
        private static bool stuck;
        private static int logged;

        public static void Heard(XUiC_ChatOutput o)
        {
            output = o;
            since = Time.time;
            stuck = false;
            if (o.txtOutput?.label != null) SetAlpha(o.txtOutput.label, 1f); // in case it was hidden here
        }

        private static void SetAlpha(UILabel l, float a) { Color c = l.color; c.a = a; l.color = c; }

        /// <summary>Somebody is really typing: the chat is the window that has the mouse and keyboard.</summary>
        private static bool Typing(GUIWindowManager wm) => wm.modalWindow != null && wm.modalWindow.Id == XUiC_Chat.ID && wm.IsWindowOpen(XUiC_Chat.ID);

        public static void OnUpdate(ref ModEvents.SGameUpdateData _data)
        {
            UILabel label = output?.txtOutput?.label;
            GUIWindowManager wm = output?.xui?.playerUI?.windowManager;
            if (label == null || wm == null) { output = null; stuck = false; return; }
            if (Typing(wm)) { since = Time.time; stuck = false; return; }
            if (Time.time - since < output.fadeoutWaitTime + output.fadeoutDuration + 1f) return;
            if (!stuck)
            {
                if (label.color.a < 0.05f) return;
                stuck = true;
                if (logged++ < 5)
                    Log.Warning($"[Attrition] Chat stuck: {Time.time - since:0.0} s old, alpha {label.color.a:0.##} (set to {output.txtOutput.Alpha:0.##}), time left {output.currentWaitTime:0.0}, " +
                                $"chat window open {wm.IsWindowOpen(XUiC_Chat.ID)}, modal '{wm.modalWindow?.Id}', output showing {output.windowGroup?.isShowing}. Hiding it.");
            }
            SetAlpha(label, 0f);
        }

        /// <summary>After the game has set it for this frame.</summary>
        public static void Hold(XUiC_ChatOutput o) { if (stuck && o == output) o.txtOutput.Alpha = 0f; }
    }

    [HarmonyPatch(typeof(XUiC_ChatOutput), nameof(XUiC_ChatOutput.addMessage))]
    public static class Patch_ChatHeard
    {
        public static void Postfix(XUiC_ChatOutput __instance) { if (ThreadManager.IsMainThread()) ChatFade.Heard(__instance); }
    }

    [HarmonyPatch(typeof(XUiC_ChatOutput), nameof(XUiC_ChatOutput.Update))]
    public static class Patch_ChatHold
    {
        public static void Postfix(XUiC_ChatOutput __instance) => ChatFade.Hold(__instance);
    }
}
