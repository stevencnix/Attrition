using HarmonyLib;

namespace Attrition
{
    /// <summary>
    /// Bigger stacks via the game's own Stack Size Multiplier (ItemClass.MaxStackSizeModifier: stackable
    /// items without quality, capped at 30000). The game re-applies sandbox options whenever the player
    /// spawns or loads, so this runs right after that. A multiplier chosen in the sandbox options wins.
    /// </summary>
    [HarmonyPatch(typeof(SandboxOptions.SandboxOptionManager), nameof(SandboxOptions.SandboxOptionManager.UpdateInGameValuesWithSandboxOptions))]
    public static class Patch_StackMultiplier
    {
        private static float logged = -1f;

        public static void Postfix()
        {
            float want = Settings.StackMultiplier;
            if (want <= 0f || want == 1f) return;
            if (ItemClass.MaxStackSizeModifier != 1f && ItemClass.MaxStackSizeModifier != want)
            {
                if (logged != ItemClass.MaxStackSizeModifier) Log.Out($"[Attrition] Stack sizes left at the sandbox option's x{ItemClass.MaxStackSizeModifier}");
                logged = ItemClass.MaxStackSizeModifier;
                return;
            }
            ItemClass.MaxStackSizeModifier = want;
            if (logged != want) Log.Out($"[Attrition] Stack sizes x{want} (stackable items without quality, max 30000)");
            logged = want;
        }
    }
}
