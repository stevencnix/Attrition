using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// The interact timer (searching a crate, picking a lock, taking a crate, repairing) was seen to stop
    /// at 0.0 and stay open: the crate never opened until the timer was cancelled and the crate used again.
    /// The cause isn't known yet. If the timer stays open without moving for over a second, this logs what
    /// it saw ([Attrition] Timer stuck: ...) and finishes it the way the game would have, so the crate opens.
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
            if (timer.fullTime > 0f && timer.eventData != null) timer.timeReachedNull(); // finishes it: the crate opens
            else xui.playerUI.windowManager.Close(timer.windowGroup);                   // already finished: just close
        }
    }
}
