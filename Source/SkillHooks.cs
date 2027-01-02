using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>Central hook: every vanilla XP award for the local player also trains skills.
    /// Also removes skill points from level-ups when skills.xml says so.</summary>
    [HarmonyPatch(typeof(Progression), nameof(Progression.AddLevelExp))]
    public static class Hook_AddLevelExp
    {
        public struct State { public int Level, Points; }

        public static void Prefix(Progression __instance, out State __state)
        {
            __state = new State { Level = __instance.Level, Points = __instance.SkillPoints };
        }

        public static void Postfix(Progression __instance, State __state, int _exp, Progression.XPTypes _xpType, ItemValue _itemValue)
        {
            if (!(__instance.parent is EntityPlayerLocal p)) return;

            if (!SkillConfig.SkillPointsFromLevels && __instance.Level > __state.Level && __instance.SkillPoints > __state.Points)
            {
                __instance.SkillPoints = __state.Points;
            }

            if (SkillConfig.Enabled) SkillEngine.OnVanillaXP(p, _exp, _xpType, _itemValue);
        }
    }

    // ---- context for the award -------------------------------------------------------

    /// <summary>Crafting from the player's queue. Reads the times-made count before vanilla bumps it.</summary>
    [HarmonyPatch(typeof(XUiC_RecipeStack), nameof(XUiC_RecipeStack.giveExp))]
    public static class Hook_CraftUI
    {
        public static void Prefix(XUiC_RecipeStack __instance, ItemClass _ic)
        {
            Recipe recipe = __instance.recipe;
            EntityPlayerLocal p = __instance.xui?.playerUI?.entityPlayer;
            if (recipe == null || p == null) return;
            int made = (int)p.Buffs.GetCustomVar("_craftCount_" + recipe.GetName());
            SkillEngine.OnCraft(p, _ic ?? recipe.GetOutputItemClass(), recipe.craftExpGain, 1, made);
        }
    }

    /// <summary>Crafting finished in a workstation.</summary>
    [HarmonyPatch(typeof(EntityPlayerLocal), nameof(EntityPlayerLocal.GiveExp))]
    public static class Hook_CraftComplete
    {
        public static void Prefix(EntityPlayerLocal __instance, CraftCompleteData data)
        {
            if (data == null) return;
            ItemClass ic = data.CraftedItemStack?.itemValue?.ItemClass;
            int made = (int)__instance.Buffs.GetCustomVar("_craftCount_" + data.RecipeName);
            SkillEngine.OnCraft(__instance, ic, data.CraftExpGain, data.RecipeUsedCount, made);
        }
    }

    /// <summary>A seed planted. Vanilla's planting XP is the plant material's, which is 0 for every crop,
    /// so planting is an activity with its own amount.</summary>
    [HarmonyPatch(typeof(BlockPlantGrowing), nameof(BlockPlantGrowing.PlaceBlock))]
    public static class Hook_Planting
    {
        public static void Postfix(EntityAlive _ea)
        {
            if (_ea is EntityPlayerLocal p) SkillEngine.Activity(p, "plant", 1f);
        }
    }

    /// <summary>A crop (planted or wild) picked. Crops give no vanilla harvest XP either.</summary>
    [HarmonyPatch(typeof(GameUtils), nameof(GameUtils.HarvestOnAttack))]
    public static class Hook_HarvestCrop
    {
        public static void Postfix(ItemActionData _actionData)
        {
            var hit = _actionData?.attackDetails;
            if (hit == null || !hit.bBlockHit || !hit.bKilled) return;
            if (!(_actionData.invData?.holdingEntity is EntityPlayerLocal p)) return;
            Block block = hit.blockBeingDamaged.Block;
            if (block != null && block.HasAnyFastTags(GameUtils.cropTag)) SkillEngine.Activity(p, "harvestCrop", 1f);
        }
    }

    [HarmonyPatch(typeof(EntityPlayer), nameof(EntityPlayer.AddKillXP))]
    public static class Hook_KillVictim
    {
        public static void Prefix(EntityPlayer __instance, EntityAlive killedEntity)
        {
            SkillContext.Victim = killedEntity;
            // The game sends another player only the XP. What they killed goes just ahead of it.
            if (killedEntity != null && __instance.isEntityRemote && SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
                SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(
                    NetPackageManager.GetPackage<NetPackageAttritionVictim>().Setup(killedEntity.entityClass), _onlyClientsAttachedToAnEntity: false, __instance.entityId);
        }

        public static void Finalizer() => SkillContext.Clear();
    }

    /// <summary>Client: the kill XP the server sent is for what it said just before.</summary>
    [HarmonyPatch(typeof(NetPackageEntityAddExpClient), nameof(NetPackageEntityAddExpClient.ProcessPackage))]
    public static class Hook_KillXPFromServer
    {
        public static int Told;

        public static void Prefix(NetPackageEntityAddExpClient __instance)
        {
            if (__instance.xpType != (int)Progression.XPTypes.Kill) return;
            SkillContext.VictimClass = Told;
            Told = 0;
        }

        public static void Finalizer() => SkillContext.Clear();
    }

    /// <summary>Server to the player who made a kill: what it was.</summary>
    [UnityEngine.Scripting.Preserve]
    public class NetPackageAttritionVictim : NetPackage
    {
        private int entityClass;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionVictim Setup(int cls) { entityClass = cls; return this; }

        public override void read(PooledBinaryReader br) { entityClass = br.ReadInt32(); }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            ((System.IO.BinaryWriter)bw).Write(entityClass);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks) => Hook_KillXPFromServer.Told = entityClass;
    }

    [HarmonyPatch(typeof(GameManager), nameof(GameManager.SharedKillClient))]
    public static class Hook_SharedKillVictim
    {
        public static void Prefix(GameManager __instance, int _entityID) =>
            SkillContext.Victim = _entityID >= 0 ? __instance.World?.GetEntity(_entityID) as EntityAlive : null;
        public static void Finalizer() => SkillContext.Clear();
    }

    // ---- activities with no vanilla XP -------------------------------------------------

    [HarmonyPatch(typeof(EntityPlayerLocal), nameof(EntityPlayerLocal.ProcessDamageResponseLocal))]
    public static class Hook_DamageTaken
    {
        public static void Postfix(EntityPlayerLocal __instance, DamageResponse _dmResponse)
        {
            if (_dmResponse.Strength > 0 && !__instance.IsDead())
                SkillEngine.Activity(__instance, "damageTaken", _dmResponse.Strength);
        }
    }

    [HarmonyPatch(typeof(ItemActionEat), nameof(ItemActionEat.consume))]
    public static class Hook_ConsumeHeld
    {
        public static void Prefix(ItemActionData _actionData)
        {
            if (_actionData is ItemActionEat.MyInventoryData d && d.bEatingStarted &&
                _actionData.invData.holdingEntity is EntityPlayerLocal p)
            {
                SkillEngine.Activity(p, "consume", 1f, _actionData.invData.itemStack.itemValue);
            }
        }
    }

    [HarmonyPatch(typeof(ItemActionEat), nameof(ItemActionEat.ExecuteInstantAction))]
    public static class Hook_ConsumeInstant
    {
        public static void Prefix(EntityAlive ent, ItemStack stack)
        {
            if (ent is EntityPlayerLocal p && stack != null) SkillEngine.Activity(p, "consume", 1f, stack.itemValue);
        }
    }

    [HarmonyPatch(typeof(TEFeatureLockPickable), nameof(TEFeatureLockPickable.EventData_Event))]
    public static class Hook_Lockpick
    {
        public static void Postfix(TimerEventData _timerData)
        {
            if (_timerData?.Data is EntityPlayerLocal p) SkillEngine.Activity(p, "lockpick", 1f);
        }
    }

    /// <summary>Movement tracking for the local player: sprinting, sneaking, jumping, driving, carrying.</summary>
    public static class MovementTracker
    {
        private static EntityPlayerLocal player;
        private static Vector3 lastPos;
        private static bool hasLast;
        private static float airTime, flushTimer, loadTimer;
        private static float sprint, sneak, drive, loaded;
        private static int jumps;

        public static void OnUpdate(ref ModEvents.SGameUpdateData _data)
        {
            if (!SkillConfig.Enabled) return;
            World world = GameManager.Instance?.World;
            EntityPlayerLocal p = world?.GetPrimaryPlayer();
            if (p == null || p.IsDead() || !p.Spawned)
            {
                hasLast = false;
                return;
            }
            if (p != player) { player = p; hasLast = false; }

            // Skill points buy nothing in learn-by-doing mode: clear any that arrive (quests, refunds, events, old saves).
            if (NoSkillPoints.Active && p.Progression.SkillPoints != 0)
            {
                p.Progression.SkillPoints = 0;
                p.bPlayerStatsChanged = true;
            }
            Blueprints.GrantStarter(p);
            Legacy.Tick(p, Time.deltaTime);

            float dt = Time.deltaTime;
            Vector3 pos = p.position;
            if (!hasLast) { lastPos = pos; hasLast = true; return; }

            Vector3 delta = pos - lastPos;
            delta.y = 0f;
            float d = delta.magnitude;
            lastPos = pos;
            if (d > 25f) d = 0f; // teleport / respawn

            if (p.AttachedToEntity is EntityVehicle)
            {
                drive += d;
                airTime = 0f;
            }
            else
            {
                if (p.onGround)
                {
                    if (airTime > 0.35f) jumps++;
                    airTime = 0f;
                    if (p.MovementRunning) sprint += d;
                    else if (p.IsCrouching) sneak += d;
                }
                else if (!p.IsInWater())
                {
                    airTime += dt;
                }

                loadTimer += dt;
                if (loadTimer >= 1f)
                {
                    if (d / Mathf.Max(dt, 0.001f) > 0.5f && BagFill(p) >= SkillEngine.PackMuleFill()) loaded += loadTimer;
                    loadTimer = 0f;
                }
            }

            flushTimer += dt;
            if (flushTimer < 2f) return;
            flushTimer = 0f;
            if (sprint > 0f) SkillEngine.Activity(p, "sprintMeter", sprint);
            if (sneak > 0f) SkillEngine.Activity(p, "sneakMeter", sneak);
            if (drive > 0f) SkillEngine.Activity(p, "driveMeter", drive);
            if (jumps > 0) SkillEngine.Activity(p, "jump", jumps);
            if (loaded > 0f) SkillEngine.Activity(p, "loadedSecond", loaded);
            sprint = sneak = drive = loaded = 0f;
            jumps = 0;
        }

        private static float BagFill(EntityPlayerLocal p)
        {
            ItemStack[] items = p.bag?.itemGrid?.items;
            if (items == null || items.Length == 0) return 0f;
            int used = 0;
            for (int i = 0; i < items.Length; i++)
                if (items[i] != null && !items[i].IsEmpty()) used++;
            return (float)used / items.Length;
        }
    }

    /// <summary>Console: atskills [all]</summary>
    public class ConsoleCmdAtSkills : ConsoleCmdAbstract
    {
        public override bool IsExecuteOnClient => true;
        public override string[] getCommands() => new[] { "atskills" };
        public override string getDescription() => "Attrition: show learn-by-doing progress (atskills all = everything)";

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            EntityPlayerLocal p = GameManager.Instance?.World?.GetPrimaryPlayer();
            if (p == null)
            {
                SingletonMonoBehaviour<SdtdConsole>.Instance.Output("No local player.");
                return;
            }
            bool all = _params.Count > 0 && _params[0] == "all";
            foreach (string line in SkillEngine.Report(p, all))
                SingletonMonoBehaviour<SdtdConsole>.Instance.Output(line);
            if (Blueprints.Active)
                foreach (string line in Blueprints.Report(p))
                    SingletonMonoBehaviour<SdtdConsole>.Instance.Output(line);
        }
    }
}
