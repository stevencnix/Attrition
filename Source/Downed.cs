using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Downed, not dead (settings.xml Downed). With a teammate standing within mateRange, a blow that would
    /// kill you puts you down at 1 health instead: you crawl, can't use weapons, take no more damage, and die
    /// when the time runs out. Every hit you take while down takes hitCost seconds off it. A teammate who
    /// crouches beside you for "revive" seconds gets you back up. Going down again soon after getting up
    /// kills you, and so does going down alone.
    ///
    /// Your own game decides it all (it's the one that knows your health); the buff it adds tells every
    /// other game. A remote copy of a player (on the server and on other players' games) never dies of a
    /// hit while a teammate is near: the player's own game says whether they went down or died.
    /// </summary>
    public static class Downed
    {
        public const string Buff = "buffAttritionDowned", LeftCvar = "attritionDownedLeft";
        private const float ReviveReach = 2.5f;

        private static float left, helped, upAt = -9999f, shown, hint;
        private static string cause;
        private static bool down, dying, wasDead = true;
        private static float bledAt = -9999f;
        private static EntityPlayerLocal mine;

        public static bool IsDown(EntityAlive e) => e != null && e.Buffs != null && e.Buffs.HasBuff(Buff);

        /// <summary>The cause the local player went down with, while they bleed out.</summary>
        public static string Cause => down || dying ? cause : null;

        private static bool MateNear(EntityPlayer p, float range) =>
            Team.MatesOf(p.world, p).Any(q => Team.Standing(q) && (q.position - p.position).sqrMagnitude < range * range);

        /// <summary>Every hit a player takes, wherever it's worked out, comes through here before it counts.</summary>
        public static void OnHit(EntityPlayer p, ref DamageResponse r)
        {
            if (!Settings.Downed || p.IsDead() || r.Source == null || r.Source.damageType == EnumDamageTypes.Suicide) return;
            if (p is EntityPlayerLocal lp)
            {
                if (down)
                {
                    if (r.Strength > 0) left -= Settings.DownedHitCost;
                    r.Strength = 0;
                    r.Fatal = false;
                    return;
                }
                if (!r.Fatal && r.Strength < p.Health) return;
                if (Time.time - upAt < Settings.DownedAgain || !Extraction.MayGoDown(p) || !MateNear(p, Settings.DownedMateRange)) return;
                r.Strength = Mathf.Max(0, p.Health - 1);
                r.Fatal = false;
                GoDown(lp, Team.Cause(p, r));
                return;
            }
            // Someone else's player: their game decides.
            if (IsDown(p) || ((r.Fatal || r.Strength >= p.Health) && MateNear(p, Settings.DownedMateRange + 20f)))
            {
                r.Strength = Mathf.Min(r.Strength, Mathf.Max(0, p.Health - 1));
                r.Fatal = false;
            }
        }

        private static void GoDown(EntityPlayerLocal p, string why)
        {
            down = true;
            mine = p;
            Extraction.WentDown(p);
            cause = why;
            left = Settings.DownedSeconds;
            helped = 0f;
            p.Buffs.AddBuff(Buff);
            p.Buffs.SetCustomVar(LeftCvar, left);
            GameManager.ShowTooltip(p, Loc.Get("attritionDowned", "You're down. Crawl to cover: a teammate crouching beside you can get you up."), string.Empty, "ui_denied");
            Team.Report(p, Team.News.Down, why);
            Log.Out($"[Attrition] Downed ({why}): {left:0} s to be got up");
        }

        /// <summary>Client, every frame.</summary>
        public static void OnUpdate(ref ModEvents.SGameUpdateData _data)
        {
            EntityPlayerLocal p = GameManager.Instance?.World?.GetPrimaryPlayer();
            if (p != mine && down) { down = false; mine = null; } // another world, or another player
            if (p == null) { wasDead = true; return; }
            Died(p);
            if (!Settings.Downed) return;
            float dt = Time.deltaTime;
            if (!down)
            {
                if (IsDown(p) && !p.IsDead()) p.Buffs.RemoveBuff(Buff); // left over from a save or a crash
                Help(p, dt);
                return;
            }
            if (p.IsDead()) { down = false; return; }
            if (!IsDown(p)) p.Buffs.AddBuff(Buff); // something cleared it

            EntityPlayer helper = Team.MatesOf(p.world, p).FirstOrDefault(q =>
                Team.Standing(q) && q.IsCrouching && (q.position - p.position).sqrMagnitude < ReviveReach * ReviveReach);
            if (helper != null)
            {
                helped += dt;
                if (Time.time - shown > 1f)
                {
                    shown = Time.time;
                    GameManager.ShowTooltip(p, Loc.Format("attritionBeingHelped", "{0} is getting you up... {1:0}%", helper.EntityName, 100f * helped / Settings.ReviveSeconds));
                }
                if (helped >= Settings.ReviveSeconds) { GetUp(p, helper); return; }
            }
            else
            {
                helped = Mathf.Max(0f, helped - dt * 2f);
                left -= dt;
            }
            p.Buffs.SetCustomVar(LeftCvar, Mathf.Max(0f, left));
            if (left <= 0f) BleedOut(p);
        }

        private static void GetUp(EntityPlayerLocal p, EntityPlayer helper)
        {
            down = false;
            upAt = Time.time;
            p.Buffs.RemoveBuff(Buff);
            p.Health = Mathf.Max(p.Health, Mathf.RoundToInt(p.GetMaxHealth() * Settings.ReviveHealth));
            GameManager.ShowTooltip(p, Loc.Format("attritionGotUp", "{0} got you up. Go down again in the next while and you won't get up.", helper.EntityName), string.Empty, "quest_master_complete");
            Team.Report(p, Team.News.Up, helper.EntityName);
            Log.Out($"[Attrition] Got up, helped by {helper.EntityName}");
        }

        private static void BleedOut(EntityPlayerLocal p)
        {
            down = false;
            dying = true;
            p.Buffs.RemoveBuff(Buff);
            bledAt = Time.time;
            var src = new DamageSource(EnumDamageSource.Internal, EnumDamageTypes.Suicide);
            try
            {
                p.DamageEntity(src, 99999, false); // as the game's own kill command does
                if (!p.IsDead()) { p.Health = 0; p.Kill(DamageResponse.New(src, true)); }
            }
            finally { dying = false; }
            Log.Out("[Attrition] Downed: nobody came in time");
        }

        /// <summary>The local player has just died: their team hears what got them.</summary>
        private static void Died(EntityPlayerLocal p)
        {
            bool dead = p.IsDead();
            if (dead && !wasDead)
            {
                string why = Time.time - bledAt < 10f
                    ? Loc.Format("attritionCauseBledOut", "{0}, and nobody got to them in time", cause)
                    : Team.Cause(p, p.lastDamageResponse);
                Team.Report(p, Team.News.Died, why);
            }
            wasDead = dead;
        }

        /// <summary>A teammate is down near you: say how to help.</summary>
        private static void Help(EntityPlayerLocal p, float dt)
        {
            if ((hint -= dt) > 0f || !Team.Standing(p)) return;
            hint = 1f;
            EntityPlayer them = Team.MatesOf(p.world, p).FirstOrDefault(q => IsDown(q) && !q.IsDead() && (q.position - p.position).sqrMagnitude < 12f * 12f);
            if (them == null) return;
            bool close = (them.position - p.position).sqrMagnitude < ReviveReach * ReviveReach;
            if (close && p.IsCrouching) { GameManager.ShowTooltip(p, Loc.Format("attritionHelping", "Getting {0} up. Stay crouched beside them.", them.EntityName)); hint = 2f; return; }
            GameManager.ShowTooltip(p, Loc.Format("attritionHelpHint", "{0} is down. Crouch beside them to get them up.", them.EntityName));
            hint = 6f;
        }

        public static void Clear() { down = dying = false; mine = null; upAt = bledAt = -9999f; wasDead = true; }
    }

    [HarmonyPatch(typeof(EntityAlive), nameof(EntityAlive.ProcessDamageResponseLocal))]
    public static class Patch_Downed
    {
        public static void Prefix(EntityAlive __instance, ref DamageResponse _dmResponse)
        {
            if (__instance is EntityPlayer p) Downed.OnHit(p, ref _dmResponse);
        }
    }
}
