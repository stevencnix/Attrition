using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// The interact timer (searching a crate, picking a lock, taking a crate, repairing) could stop at 0.0
    /// and stay open: the crate never opened until the timer was cancelled and the crate used again.
    /// Cause: search-time cuts stack past 100% (Attrition's Perception -30%, Lucky Looter -79%, a Rogue
    /// hood -20%), so the timer was given a negative length. Vanilla's timer only counts while its length is
    /// above 0, and the loot window only guards exactly 0, so it never finished. <see cref="TimerNoNegativeLength"/>
    /// fixes that; this watchdog stays as a backstop: a timer that sits still for over a second is logged
    /// ([Attrition] Timer stuck: ...) and finished the way the game would have, so the crate opens.
    /// </summary>
    public static class TimerWatchdog
    {
        private static XUiC_Timer timer;
        private static float lastLeft = -1f, stillSince;

        public static void OnUpdate(ref ModEvents.SGameUpdateData _data)
        {
            EntityPlayerLocal p = GameManager.Instance?.World?.GetPrimaryPlayer();
            XUi xui = p?.PlayerUI?.xui;
            if (xui == null) { timer = null; return; }
            if (timer == null || timer.xui != xui) timer = xui.GetChildByType<XUiC_Timer>();
            if (timer?.windowGroup == null || !timer.windowGroup.isShowing) { lastLeft = -1f; return; }
            if (GameManager.Instance.IsPaused()) { stillSince = Time.time; return; } // a paused timer isn't stuck

            float left = timer.fullTime > 0f ? timer.timeLeft : 0f;
            if (left != lastLeft) { lastLeft = left; stillSince = Time.time; return; }
            // A timer that's still counting moves every frame; one at 0 or frozen for a second is stuck.
            if (left > 0.1f || Time.time - stillSince < 1f) return;

            Log.Warning($"[Attrition] Timer stuck: caption '{timer.currentOpenEventText}', fullTime {timer.fullTime:0.##}, timeLeft {timer.timeLeft:0.###}, " +
                        $"event {(timer.eventData == null ? "none" : "set")}, modal {xui.playerUI.windowManager.IsModalWindowOpen()}. Finishing it.");
            lastLeft = -1f;
            // An event still set means it never finished (even one started at 0 or below): finish it, the crate opens.
            if (timer.eventData != null) timer.timeReachedNull();
            else xui.playerUI.windowManager.Close(timer.windowGroup); // already finished: just close
        }
    }

    /// <summary>
    /// A timer started at 0 s or less never counts down, so it never finishes. Give it vanilla's own
    /// minimum (0.01 s, what the loot window uses for exactly 0) so it finishes on the next frame.
    /// </summary>
    [HarmonyPatch(typeof(XUiC_Timer), nameof(XUiC_Timer.setTimer))]
    public static class TimerNoNegativeLength
    {
        public static void Prefix(ref float _fullTime, TimerEventData _eventData)
        {
            if (_eventData != null && _fullTime <= 0f) _fullTime = 0.01f;
        }
    }
}
