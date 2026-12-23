using System.Collections.Generic;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// What seven more of the bosses do in a fight, and what beats them. Bosses calls this: Tick each second while
    /// one is in the world, Think as it chases, Hurt as it is hit.
    ///   Butcher: roars, then charges in a straight line. Into a wall, it stuns itself and is soft for a while.
    ///   Matron: hangs back, mends the zombies round her and raises the bodies lying there. They drop with her.
    ///   Furnace: burns whoever is close. Water, rain, or its fire burning low (15 s of every 70) leaves it brittle.
    ///   Shade: hardly hurt in the dark. Daylight, a lamp, or your torch on it makes it flesh.
    ///   Brood: crawlers come out of it at 75, 50 and 25% health and when it dies, unless it's on fire then.
    ///   Conductor: builds a charge, lets it go at everyone near, and is spent for a while. A shock overloads it.
    ///   Quarryman: throws boulders from afar. Bullets hardly mark it, mining tools break it up.
    /// Being soft is a buff (Open), so a client's own hits count right too. Server side but for Hurt.
    /// </summary>
    public static class BossMoves
    {
        public const string Open = "buffAttritionBossOpen", Charged = "buffAttritionBossCharged";
        private const int GroundMask = 1082195968; // what the game's own chase tests for ground and walls
        private static readonly List<Entity> near = new List<Entity>();
        private static readonly FastTags<TagGroup.Global> ranged = FastTags<TagGroup.Global>.Parse("ranged");
        private static readonly FastTags<TagGroup.Global> mining = FastTags<TagGroup.Global>.Parse("miningTool");
        private static int lastClass;

        // ---- Every second ----

        public static void Tick(World w, Bosses.Record r, EntityAlive e, EntityPlayer prey, float now)
        {
            switch (r.Kind)
            {
                case BossKind.Matron: Mend(w, r, e, prey, now); break;
                case BossKind.Furnace: Burn(w, r, e, prey, now); break;
                case BossKind.Brood:
                    r.Alight = OnFire(e); // asked now: dying puts it out
                    if (r.Ready && r.Burst < 3 && r.Health < 0.75f - 0.25f * r.Burst) { r.Burst++; Hatch(w, r, e, 3); }
                    break;
                case BossKind.Conductor: Discharge(w, r, e, prey, now); break;
            }
        }

        private static void Mend(World w, Bosses.Record r, EntityAlive e, EntityPlayer prey, float now)
        {
            if (prey == null || now < r.NextMove) return;
            r.NextMove = now + 12f;
            e.PlayOneShot(e.GetSoundAlert());
            near.Clear();
            w.GetEntitiesInBounds(typeof(EntityEnemy), new Bounds(e.position, Vector3.one * 36f), near);
            foreach (Entity o in near)
                if (o is EntityEnemy z && !z.IsDead() && !Bosses.Is(z) && Zones.IsZombie(z))
                    z.Health = Mathf.Min(z.GetMaxHealth(), z.Health + z.GetMaxHealth() / 3);
            near.Clear();
            r.Young.RemoveAll(id => !(w.GetEntity(id) is EntityAlive z) || z.IsDead());
            for (int i = 0; i < 2 && r.Young.Count < 6 && r.Raised < 20; i++)
            {
                if (Settings.Bodies && Bodies.Remove(w, Population.AreaAt(w, e.position), 1) == 0) return; // nobody left to raise
                int cls = EntityGroups.GetRandomFromGroup("ZombiesAll", ref lastClass);
                if (!Beside(w, r, e, cls, 2, 9, prey)) return;
                r.Raised++;
            }
        }

        private static void Burn(World w, Bosses.Record r, EntityAlive e, EntityPlayer prey, float now)
        {
            if (prey == null) r.FightAt = now;
            bool wet = e.inWaterPercent > 0.2f || Rain(w, e) > 0.35f;
            if (wet || (now - r.FightAt) % 70f > 62f) // and Open lasts 7 s more
            {
                if (!e.Buffs.HasBuff(Open)) Tell(w, e, Loc.Get("attritionBossLow", "The Furnace's fire is low. Hit it now."));
                e.Buffs.AddBuff(Open);
                return;
            }
            if (e.Buffs.HasBuff(Open)) return;
            foreach (EntityPlayer p in w.GetPlayers())
                if (Alive(p) && (p.position - e.position).magnitude < 4.5f && p.inWaterPercent < 0.5f) p.Buffs.AddBuff("buffAttritionScorched", e.entityId);
        }

        private static float Rain(World w, EntityAlive e)
        {
            Vector3i at = e.GetBlockPosition();
            if (WeatherManager.Instance == null || e.biomeStandingOn == null || !w.IsOpenSkyAbove(at.x, at.y + 2, at.z)) return 0f;
            return WeatherManager.Instance.FindBiomeWeather(e.biomeStandingOn.m_BiomeType)?.rainParam.value ?? 0f;
        }

        private static void Hatch(World w, Bosses.Record r, EntityAlive e, int n)
        {
            if (r.Alight)
            {
                Tell(w, e, Loc.Get("attritionBossCooked", "Whatever was coming out of it burned."));
                return;
            }
            int cls = EntityClass.FromString("attritionBroodling");
            e.PlayOneShot("crawler_alert");
            EntityAlive prey = e.GetAttackTarget();
            for (int i = 0; i < n; i++) Beside(w, r, e, cls, 1, 5, prey);
        }

        private static void Discharge(World w, Bosses.Record r, EntityAlive e, EntityPlayer prey, float now)
        {
            if (e.Buffs.HasBuff("buffShocked") && now > r.NextOverload)
            {
                r.NextOverload = now + 30f;
                r.PhaseEnd = 0f;
                e.Buffs.RemoveBuff(Charged);
                Stagger(e);
                Tell(w, e, Loc.Get("attritionBossOverload", "The Conductor is overloaded. Hit it now."));
                return;
            }
            if (r.PhaseEnd > 0f)
            {
                if (now < r.PhaseEnd) return;
                r.PhaseEnd = 0f;
                r.NextMove = now + 16f;
                e.Buffs.RemoveBuff(Charged);
                e.Buffs.AddBuff(Open);
                e.PlayOneShot("electric_fence_impact");
                foreach (EntityPlayer p in w.GetPlayers())
                {
                    if (!Alive(p) || (p.position - e.position).magnitude > 9f) continue;
                    Vector3 from = e.getChestPosition(), way = p.getChestPosition() - from;
                    if (Physics.Raycast(from - Origin.position, way.normalized, way.magnitude, GroundMask)) continue; // a wall stops it
                    p.Buffs.AddBuff("buffAttritionArc", e.entityId);
                    p.Buffs.AddBuff("buffShocked", e.entityId);
                }
                return;
            }
            if (prey == null || now < r.NextMove || e.Buffs.HasBuff(Open) || (prey.position - e.position).magnitude > 12f) return;
            r.PhaseEnd = now + 2.5f;
            e.Buffs.AddBuff(Charged);
            e.PlayOneShot("electric_fence_on");
            e.PlayOneShot(e.GetSoundAlert());
        }

        /// <summary>It's dead: what it made drops with it, or comes out of it.</summary>
        public static void Died(World w, Bosses.Record r, EntityAlive e)
        {
            if (r.Kind == BossKind.Brood) { Hatch(w, r, e, 5); return; }
            if (r.Kind != BossKind.Matron) return;
            foreach (int id in r.Young)
                if (w.GetEntity(id) is EntityAlive z && !z.IsDead()) z.DamageEntity(new DamageSource(EnumDamageSource.Internal, EnumDamageTypes.Suicide), 99999, false);
            r.Young.Clear();
        }

        // ---- As it chases ----

        /// <summary>True: it has its own idea of where to go, so the game's chase waits.</summary>
        public static bool Think(EAIApproachAndAttackTarget task, Bosses.Record r, EntityAlive e)
        {
            if (r.Kind != BossKind.Butcher && r.Kind != BossKind.Minotaur || !(task.entityTarget is EntityPlayer p) || task.isTargetToEat) return false;
            float now = Time.time;
            if (r.Phase != 0 && now > r.PhaseEnd + 1f) r.Phase = 0; // something else had its attention
            if (r.Phase == 0)
            {
                Vector3 to = p.position - e.position;
                float rise = Mathf.Abs(to.y);
                to.y = 0f;
                if (now < r.NextMove || to.magnitude < 8f || to.magnitude > 28f || rise > 2.5f || !e.CanNavigatePath() || e.Buffs.HasBuff(Open) || !e.CanSee(p)) return false;
                r.Phase = 1;
                r.PhaseEnd = now + 1.3f;
                e.PlayOneShot(e.GetSoundAlert());
                return true;
            }
            if (r.Phase == 1) // it lowers its head, and you have a moment
            {
                e.moveHelper.Stop();
                e.RotateTo(p, 30f, 30f);
                if (now < r.PhaseEnd) return true;
                r.Way = p.position - e.position;
                r.Way.y = 0f;
                r.Way.Normalize();
                r.Phase = 2;
                r.PhaseEnd = now + 3.2f;
                r.Hit = false;
                return true;
            }
            e.navigator.clearPath();
            e.moveHelper.SetMoveTo(e.position + r.Way * 5f, false, 2f);
            foreach (EntityPlayer q in e.world.GetPlayers())
            {
                if (r.Hit || !Alive(q)) continue;
                Vector3 d = q.position - e.position;
                if (Mathf.Abs(d.y) > 2f || d.magnitude > 2.3f || Vector3.Dot(d.normalized, r.Way) < 0.2f) continue;
                r.Hit = true;
                q.Buffs.AddBuff("buffAttritionTrampled", e.entityId);
                q.Buffs.AddBuff("buffInjuryStunned01", e.entityId);
                r.PhaseEnd = Mathf.Min(r.PhaseEnd, now + 0.4f);
            }
            Vector3 chest = e.position + Vector3.up * 1.2f - Origin.position;
            if (!r.Hit && Physics.SphereCast(chest, 0.25f, r.Way, out RaycastHit _, 1.5f, GroundMask))
            {
                r.Phase = 0;
                r.NextMove = now + 14f;
                e.moveHelper.Stop();
                e.PlayOneShot("chuckboulderimpact");
                Stagger(e);
                Tell(e.world, e, Loc.Format("attritionBossStunnedOne", "{0} has stunned itself. Hit it now.", Bosses.Name(r)));
                return true;
            }
            if (now >= r.PhaseEnd) { r.Phase = 0; r.NextMove = now + 9f; }
            return true;
        }

        // ---- As it's hit ----

        /// <summary>What a hit does. By its class, its buffs and the light, so a client works out its own hits.</summary>
        public static int Hurt(EntityAlive e, BossKind kind, DamageSource s, int strength)
        {
            bool open = e.Buffs.HasBuff(Open);
            float k = 1f;
            switch (kind)
            {
                case BossKind.Butcher: k = open ? 2f : 0.6f; break;
                case BossKind.Minotaur: k = open ? 2f : 0.7f; break;
                case BossKind.Furnace: k = s.GetDamageType() == EnumDamageTypes.Heat ? 0.1f : open ? 1.5f : 0.5f; break;
                case BossKind.Conductor: k = open ? 1.75f : 0.6f; break;
                case BossKind.Shade: k = Lit(e) ? 1f : 0.15f; break;
                case BossKind.Quarryman:
                    ItemClass with = s.ItemClass;
                    if (with != null) k = with.HasAnyTags(mining) ? 1.75f : with.HasAnyTags(ranged) ? 0.35f : 1f;
                    break;
            }
            return Mathf.Max(1, Mathf.RoundToInt(strength * k));
        }

        /// <summary>In daylight, by a lamp, on fire, or in the beam of somebody's light.</summary>
        private static bool Lit(EntityAlive e)
        {
            World w = e.world;
            Vector3i at = e.GetBlockPosition();
            at.y += 1;
            if (w.GetChunkFromWorldPos(at) is Chunk c)
            {
                int x = World.toBlockXZ(at.x), y = World.toBlockY(at.y), z = World.toBlockXZ(at.z);
                if (w.IsDaytime() && c.GetLight(x, y, z, Chunk.LIGHT_TYPE.SUN) >= 9) return true;
                if (c.GetLight(x, y, z, Chunk.LIGHT_TYPE.BLOCK) >= 6) return true;
            }
            if (OnFire(e)) return true;
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (!Alive(p)) continue;
                Vector3 to = e.getChestPosition() - p.getHeadPosition();
                float d = to.magnitude;
                if (d > 30f || d > 5f && Vector3.Angle(p.GetLookVector(), to) > 22f) continue;
                if (p.inventory != null && p.GetLightLevel() > 0.1f) return true;
            }
            return false;
        }

        // ---- Shared ----

        private static bool Alive(EntityPlayer p) => p != null && p.Spawned && !p.IsDead();

        public static bool OnFire(EntityAlive e)
        {
            foreach (BuffValue b in e.Buffs.ActiveBuffs)
                if (b.BuffClass != null && b.BuffClass.DamageType == EnumDamageTypes.Heat) return true;
            return false;
        }

        public static void Stagger(EntityAlive e)
        {
            e.Buffs.AddBuff(Open);
            e.SetStun(EnumEntityStunType.Kneel);
            e.bodyDamage.StunDuration = 6f;
            e.emodel?.avatarController?.BeginStun(EnumEntityStunType.Kneel, EnumBodyPartHit.Torso, Utils.EnumHitDirection.Front, false, Random.value);
        }

        public static void Tell(World w, EntityAlive e, string text, float within = 60f)
        {
            foreach (EntityPlayer p in w.GetPlayers())
                if (p != null && (p.position - e.position).magnitude < within) GameManager.ShowTooltipMP(p, text);
        }

        public static bool Beside(World w, Bosses.Record r, EntityAlive e, int cls, int from, int to, EntityAlive prey)
        {
            if (cls == 0 || !EntityClass.list.ContainsKey(cls)) return false;
            if (!w.GetRandomSpawnPositionMinMaxToPosition(e.position, from, to, 0, false, out Vector3 pos, -1, true, 20)) pos = e.position + Vector3.up * 0.3f;
            if (Mathf.Abs(pos.y - e.position.y) > 4f) pos = e.position + Vector3.up * 0.3f; // not on the roof
            if (!(EntityFactory.CreateEntity(cls, pos, new Vector3(0f, Random.Range(0f, 360f), 0f)) is EntityAlive z)) return false;
            z.SetSpawnerSource(EnumSpawnerSource.Dynamic); // not one of the area's own
            w.SpawnEntityInWorld(z);
            if (prey != null) z.SetInvestigatePosition(prey.position, 600, false);
            r.Young.Add(z.entityId);
            return true;
        }
    }
}
