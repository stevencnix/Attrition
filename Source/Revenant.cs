using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using HarmonyLib;
using UnityEngine;

namespace Attrition
{
    /// <summary>
    /// Revenant death (settings.xml DeathMode revenant), server side. The game drops a dying player's
    /// backpack, toolbelt and worn gear as a backpack (MoreSystems sets drop-on-death to All); that
    /// backpack is taken before anyone sees it and its items go onto a revenant: a zombie that hunts
    /// its owner across the map. Kill it and everything drops as a backpack where it fell.
    ///
    /// While nobody is near it the revenant is only a record (Attrition_world.xml) that walks toward
    /// its owner at RevenantSpeed while they're online. Within RevenantSpawnRange it's put in the world
    /// and chases them; if it falls far behind or its area unloads, it goes back to being a record.
    /// Its zombie (Feral, Radiated), health and damage grow with the perk ranks and attribute levels
    /// its owner had (Legacy.PowerCvar, sent by the client as it died). The owner keeps them.
    ///
    /// A player only ever has one. Dying again adds what they carried to the one they have, which gets
    /// weaker with each of their deaths, keeps the wounds it has, and stays away for RevenantGrace
    /// seconds after they're back on their feet. It never rises closer than NearestRise.
    /// </summary>
    public static class Revenants
    {
        public class Record
        {
            public int Id;
            public string Owner, Name;
            public bool Female, Walked;
            public int Power;
            public Vector3 Pos;
            public List<ItemStack> Items = new List<ItemStack>();
            /// <summary>What was worn and where everything was, so "take all" puts it back as it does from the game's own death bag.</summary>
            public PreferenceTracker Places;
            public int EntityId = -1;
            /// <summary>Times its owner has died since it rose: each makes it weaker.</summary>
            public int Deaths;
            /// <summary>The share of its health it has left. It doesn't heal while it's only a record.</summary>
            public float Left = 1f;
            // Runtime: seconds before it may hunt again, and whether this death of its owner is counted.
            public float Wait = Settings.RevenantGrace;
            public bool DeathCounted;
            // Runtime: heal to the boosted maximum once the buff has raised it.
            public bool Boosted;
            public int BoostTries;
        }

        public const string Buff = "buffAttritionRevenant";
        public const string HealthCvar = "attritionRevenantHP", DamageCvar = "attritionRevenantDmg";

        public static readonly List<Record> All = new List<Record>();
        private static int nextId = 1;
        private static bool spawningRecovered;
        private static float timer;
        private const float NearestRise = 45f;

        /// <summary>A backpack was just spawned on the server. If it's a revenant death's drop, take it.</summary>
        public static void OnBackpackSpawned(World w, EntityBackpack bp)
        {
            if (!Settings.Revenant || spawningRecovered || bp?.bag == null || bp.RefPlayerId == -1) return;
            if (!(w.GetEntity(bp.RefPlayerId) is EntityPlayer owner)) return;
            // Only death drops. A drop-on-quit backpack comes from a living player.
            if (GamePrefs.GetInt(EnumGamePrefs.DropOnQuit) != 0 && !owner.IsDead()) return;

            var items = new List<ItemStack>();
            for (int i = 0; i < bp.bag.SlotCount; i++)
            {
                ItemStack s = bp.bag.ItemGrid[i];
                if (s != null && !s.IsEmpty()) items.Add(s.Clone());
            }
            if (items.Count == 0) return;
            PreferenceTracker places = bp.bag.preferences != null && bp.bag.preferences.AnyPreferences ? bp.bag.preferences.Clone() : null;
            bp.bag.Clear();
            bp.removeBackpack("revenant");

            string id = Registry.PlayerId(owner);
            Record had = All.Find(x => x.Owner == id);
            if (had != null)
            {
                had.Places = Join(had.Places, places);
                had.Items.AddRange(items);
                if (had.EntityId == -1) { had.Pos = bp.position; had.Walked = false; }
                Registry.Save();
                Log.Out($"[Attrition] Revenant {had.Id} of {had.Name} took {items.Count} more stacks, {had.Items.Count} in all");
                return;
            }

            var r = new Record
            {
                Id = nextId++,
                Owner = id,
                Name = owner.EntityName,
                Female = !owner.IsMale,
                Power = Mathf.Max(0, Mathf.RoundToInt(owner.Buffs.GetCustomVar(Legacy.PowerCvar))),
                Pos = bp.position,
                Items = items,
                Places = places,
                DeathCounted = true, // the death that raised it doesn't weaken it
            };
            All.Add(r);
            Registry.Save();
            Log.Out($"[Attrition] Revenant {r.Id} of {r.Name}: {items.Count} stacks, power {r.Power}, rises at {r.Pos.ToCultureInvariantString()}");
        }

        public static void Tick(World w, float dt)
        {
            timer += dt;
            if (timer < 1f || All.Count == 0) { if (All.Count == 0) timer = 0f; return; }
            float step = timer;
            timer = 0f;

            var online = new Dictionary<string, EntityPlayer>();
            foreach (EntityPlayer p in w.GetPlayers()) if (p != null) online[Registry.PlayerId(p)] = p;

            for (int i = All.Count - 1; i >= 0; i--)
            {
                Record r = All[i];
                online.TryGetValue(r.Owner, out EntityPlayer owner);
                bool hunting = owner != null && owner.Spawned && !owner.IsDead();
                if (owner != null && owner.IsDead())
                {
                    if (!r.DeathCounted) { r.DeathCounted = true; r.Deaths++; Registry.Save(); }
                }
                else if (hunting) r.DeathCounted = false;
                if (!hunting) r.Wait = Settings.RevenantGrace;

                if (r.EntityId != -1)
                {
                    EntityAlive e = w.GetEntity(r.EntityId) as EntityAlive;
                    if (e == null) { r.EntityId = -1; continue; } // unloaded or despawned: walking again from where it was
                    r.Pos = e.position;
                    if (e.IsDead())
                    {
                        Drop(w, r, e.position, owner);
                        All.RemoveAt(i);
                        Registry.Save();
                        continue;
                    }
                    // Its maximum settles a moment after it rises, and the game fills its health as it does.
                    if (!r.Boosted && ++r.BoostTries >= 4)
                    {
                        e.Health = Mathf.Max(1, Mathf.RoundToInt(e.GetMaxHealth() * r.Left));
                        r.Boosted = true;
                    }
                    else if (r.Boosted) r.Left = Mathf.Clamp(e.Health / Mathf.Max(1f, e.GetMaxHealth()), 0.05f, 1f);
                    if (!hunting || (owner.position - e.position).sqrMagnitude > Sq(Settings.RevenantSpawnRange + 40f))
                    {
                        r.EntityId = -1; // fell behind (or its owner is gone): back to a record
                        r.Walked = true;
                        w.RemoveEntity(e.entityId, EnumRemoveEntityReason.Despawned);
                        continue;
                    }
                    EntityPlayer prey = Prey(w, e, owner);
                    if (e.GetAttackTarget() != prey) e.SetAttackTarget(prey, 1200);
                    continue;
                }

                if (!hunting) continue;
                if (r.Wait > 0f) { r.Wait -= step; continue; }
                Vector3 to = owner.position - r.Pos;
                to.y = 0f;
                float d = to.magnitude;
                if (d > Settings.RevenantSpawnRange)
                {
                    float move = Mathf.Min(Settings.RevenantSpeed * step, d - Settings.RevenantSpawnRange * 0.9f);
                    if (move > 0f) { r.Pos += to / d * move; r.Walked = true; }
                    continue;
                }
                if (d < NearestRise)
                {
                    // Not on top of its owner: where they died may be where they woke.
                    Vector3 dir = d > 1f ? -to / d : Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward;
                    r.Pos = owner.position + dir * NearestRise;
                    r.Walked = true;
                }
                Spawn(w, r, owner);
            }
        }

        private static float Sq(float x) => x * x;

        /// <summary>Its owner, or whoever of their team is nearer to it and still standing.</summary>
        private static EntityPlayer Prey(World w, EntityAlive e, EntityPlayer owner)
        {
            if (!Settings.PartyRevenants) return owner;
            EntityPlayer best = owner;
            float bestD = Team.Standing(owner) ? (owner.position - e.position).sqrMagnitude : float.MaxValue;
            foreach (EntityPlayer q in Team.MatesOf(w, owner))
            {
                float d = (q.position - e.position).sqrMagnitude;
                if (Team.Standing(q) && d < 40f * 40f && d < bestD) { best = q; bestD = d; }
            }
            return best;
        }

        /// <summary>What its owner's deaths have left of its strength.</summary>
        private static float Strength(Record r) => Mathf.Max(0.25f, 1f - Settings.RevenantWeakenPerDeath * r.Deaths);

        private static void Spawn(World w, Record r, EntityPlayer owner)
        {
            Vector3 pos = r.Pos;
            if (r.Walked) pos.y = w.GetHeight(Mathf.FloorToInt(pos.x), Mathf.FloorToInt(pos.z)) + 1f;
            if (!w.IsChunkAreaLoaded(pos)) return;

            int classId = ClassFor(r);
            if (classId == 0) return;
            Entity ent = EntityFactory.CreateEntity(classId, pos, new Vector3(0f, UnityEngine.Random.Range(0f, 360f), 0f));
            if (!(ent is EntityAlive e)) return;
            e.SetSpawnerSource(EnumSpawnerSource.Dynamic); // not saved with the chunk: the record is the revenant
            w.SpawnEntityInWorld(e);
            float baseMax = e.GetMaxHealth();
            float hp = Mathf.Min(Settings.RevenantMaxHealth, 1f + Settings.RevenantHealthPerRank * r.Power) * Strength(r) - 1f;
            float dmg = Mathf.Min(Settings.RevenantMaxDamage, 1f + Settings.RevenantDamagePerRank * r.Power) * Strength(r) - 1f;
            e.Buffs.SetCustomVar(HealthCvar, hp);
            e.Buffs.SetCustomVar(DamageCvar, dmg);
            e.Buffs.AddBuff(Buff);
            e.SetAttackTarget(owner, 1200);
            r.EntityId = e.entityId;
            r.Boosted = false;
            r.BoostTries = 0;
            GameManager.ShowTooltipMP(owner, r.Deaths > 0 && Settings.RevenantWeakenPerDeath > 0f
                ? Loc.Get("attritionRevenantWeaker", "Something that used to be you is close. It's weaker than the last time.")
                : Loc.Get("attritionRevenantNear", "Something that used to be you is close. It's carrying everything you lost."));
            if (Settings.Debug) Log.Out($"[Attrition] Revenant {r.Id} up as {EntityClass.list[classId].entityClassName} at {pos.ToCultureInvariantString()}, {baseMax * (1f + hp):0} health ({r.Left * 100f:0}% left), damage x{1f + dmg:0.##}, {r.Deaths} deaths");
        }

        private static int ClassFor(Record r)
        {
            string baseName = r.Female ? Settings.RevenantFemale : Settings.RevenantMale;
            int power = Mathf.RoundToInt(r.Power * Strength(r));
            string name = Settings.RevenantRadiatedAt > 0 && power >= Settings.RevenantRadiatedAt ? baseName + "Radiated"
                : Settings.RevenantFeralAt > 0 && power >= Settings.RevenantFeralAt ? baseName + "Feral" : baseName;
            string[] tries = { name, baseName, "zombieJoe" };
            foreach (string n in tries)
            {
                int id = EntityClass.FromString(n);
                if (EntityClass.list.ContainsKey(id)) return id;
            }
            return 0;
        }

        private static void Drop(World w, Record r, Vector3 pos, EntityPlayer owner)
        {
            // It may carry the packs of several deaths, more than one backpack can show.
            int at = 0, packs = 0;
            while (at < r.Items.Count)
            {
                int took = DropPack(r, at, pos + Vector3.up * (1f + 0.5f * packs), owner);
                if (took == 0) { Log.Warning($"[Attrition] Revenant {r.Id}: could not make its backpack; {r.Items.Count - at} stacks are lost"); break; }
                at += took;
                packs++;
            }
            if (owner != null && packs > 0)
                GameManager.ShowTooltipMP(owner, Loc.Get("attritionRevenantKilled", "It's down. Everything it carried is in the backpack where it fell."), "quest_master_complete");
            Log.Out($"[Attrition] Revenant {r.Id} of {r.Name} killed; {at} stacks dropped in {packs} backpack(s) at {pos.ToCultureInvariantString()}");
        }

        /// <summary>Drop one backpack filled from r.Items[from] on. Returns how many stacks went in.</summary>
        private static int DropPack(Record r, int from, Vector3 pos, EntityPlayer owner)
        {
            var bp = EntityFactory.CreateEntity("Backpack".GetHashCode(), pos) as EntityBackpack;
            if (bp?.bag == null || bp.bag.SlotCount == 0) return 0;
            int n = Mathf.Min(bp.bag.SlotCount, r.Items.Count - from);
            for (int i = 0; i < n; i++) bp.bag.AddItem(r.Items[from + i].Clone());
            bp.RefPlayerId = owner != null ? owner.entityId : -1; // map marker for its owner
            if (owner != null && PlacesFor(r, owner.entityId) is PreferenceTracker places) bp.bag.preferences.CopyFrom(places);
            var ecd = new EntityCreationData(bp)
            {
                entityName = string.Format(Localization.Get("playersBackpack"), r.Name),
                id = -1,
            };
            spawningRecovered = true;
            try { GameManager.Instance.RequestToSpawnEntityServer(ecd); }
            finally { spawningRecovered = false; }
            bp.OnEntityUnload();
            return n;
        }

        // ---- where it all was ----

        /// <summary>Two deaths' places as one: the later one's, and the earlier one's wherever that has nothing.</summary>
        private static PreferenceTracker Join(PreferenceTracker old, PreferenceTracker now)
        {
            if (old == null || now == null) return now ?? old;
            var both = new PreferenceTracker(now.PlayerID)
            {
                equipment = Fill(now.equipment, old.equipment, v => v == null || v.IsEmpty()),
                toolbelt = Fill(now.toolbelt, old.toolbelt, s => s == null || s.IsEmpty()),
                bag = Fill(now.bag, old.bag, s => s == null || s.IsEmpty()),
            };
            return both;
        }

        private static T[] Fill<T>(T[] first, T[] second, Func<T, bool> empty)
        {
            if (first == null || second == null) return first ?? second;
            var all = new T[Mathf.Max(first.Length, second.Length)];
            for (int i = 0; i < all.Length; i++)
                all[i] = i < first.Length && (i >= second.Length || !empty(first[i])) ? first[i] : second[i];
            return all;
        }

        /// <summary>A revenant from before 0.13.2 doesn't know what was worn: the first piece of armour for each slot, then.</summary>
        private static PreferenceTracker PlacesFor(Record r, int entityId)
        {
            PreferenceTracker t = r.Places?.Clone() ?? new PreferenceTracker(entityId);
            t.PlayerID = entityId;
            if (r.Places != null) return t;
            var worn = new ItemValue[(int)EquipmentSlots.Count];
            for (int i = 0; i < worn.Length; i++) worn[i] = new ItemValue();
            bool any = false;
            foreach (ItemStack s in r.Items)
            {
                if (!(s.itemValue.ItemClass is ItemClassArmor armor) || (int)armor.EquipSlot >= worn.Length || !worn[(int)armor.EquipSlot].IsEmpty()) continue;
                worn[(int)armor.EquipSlot] = s.itemValue.Clone();
                any = true;
            }
            if (!any) return null;
            t.equipment = worn;
            return t;
        }

        private static string EncodePlaces(PreferenceTracker t)
        {
            var ms = new MemoryStream();
            using (PooledBinaryWriter bw = MemoryPools.poolBinaryWriter.AllocSync(_bReset: false))
            {
                bw.SetBaseStream(ms);
                t.Write(bw);
                bw.Flush();
            }
            return Convert.ToBase64String(ms.ToArray());
        }

        private static PreferenceTracker DecodePlaces(string data)
        {
            if (string.IsNullOrEmpty(data)) return null;
            try
            {
                using (PooledBinaryReader br = MemoryPools.poolBinaryReader.AllocSync(_bReset: false))
                {
                    br.SetBaseStream(new MemoryStream(Convert.FromBase64String(data)));
                    var t = new PreferenceTracker(-1);
                    t.Read(br);
                    return t;
                }
            }
            catch (Exception e) { Log.Warning("[Attrition] A revenant's places could not be read: " + e.Message); return null; } // its items still can
        }

        // ---- save ----

        public static XElement Save() => new XElement("Revenants", new XAttribute("next", nextId), All.Select(r =>
            new XElement("R",
                new XAttribute("id", r.Id), new XAttribute("owner", r.Owner), new XAttribute("name", r.Name ?? ""),
                new XAttribute("female", r.Female), new XAttribute("walked", r.Walked), new XAttribute("power", r.Power),
                r.Places != null ? new XAttribute("places", EncodePlaces(r.Places)) : null,
                new XAttribute("deaths", r.Deaths), new XAttribute("left", r.Left),
                new XAttribute("x", r.Pos.x), new XAttribute("y", r.Pos.y), new XAttribute("z", r.Pos.z),
                Encode(r.Items))));

        public static void Load(XElement el)
        {
            All.Clear();
            nextId = 1;
            timer = 0f;
            if (el == null) return;
            nextId = (int?)el.Attribute("next") ?? 1;
            foreach (XElement x in el.Elements("R"))
            {
                try
                {
                    All.Add(new Record
                    {
                        Id = (int)x.Attribute("id"), Owner = (string)x.Attribute("owner"), Name = (string)x.Attribute("name"),
                        Female = (bool?)x.Attribute("female") ?? false, Walked = (bool?)x.Attribute("walked") ?? false,
                        Power = (int?)x.Attribute("power") ?? 0,
                        Deaths = (int?)x.Attribute("deaths") ?? 0, Left = (float?)x.Attribute("left") ?? 1f,
                        Pos = new Vector3((float)x.Attribute("x"), (float)x.Attribute("y"), (float)x.Attribute("z")),
                        Items = Decode(x.Value), Places = DecodePlaces((string)x.Attribute("places")),
                    });
                }
                catch (Exception e) { Log.Warning("[Attrition] Could not load a revenant: " + e.Message); }
            }
            JoinUp();
        }

        /// <summary>Saves from before 0.12.2 can hold several for one player: they become one, weaker for each.</summary>
        private static void JoinUp()
        {
            for (int i = All.Count - 1; i > 0; i--)
            {
                Record r = All[i], first = All.Find(x => x.Owner == r.Owner);
                if (first == r) continue;
                first.Places = Join(first.Places, r.Places);
                first.Items.AddRange(r.Items);
                first.Deaths += r.Deaths + 1;
                All.RemoveAt(i);
                Log.Out($"[Attrition] Revenant {r.Id} of {r.Name} joined revenant {first.Id}: {first.Items.Count} stacks");
            }
        }

        private static string Encode(List<ItemStack> items)
        {
            var ms = new MemoryStream();
            using (PooledBinaryWriter bw = MemoryPools.poolBinaryWriter.AllocSync(_bReset: false))
            {
                bw.SetBaseStream(ms);
                ((BinaryWriter)bw).Write(items.Count);
                foreach (ItemStack s in items) s.Write(bw);
                bw.Flush();
            }
            return Convert.ToBase64String(ms.ToArray());
        }

        private static List<ItemStack> Decode(string data)
        {
            var list = new List<ItemStack>();
            if (string.IsNullOrEmpty(data)) return list;
            using (PooledBinaryReader br = MemoryPools.poolBinaryReader.AllocSync(_bReset: false))
            {
                br.SetBaseStream(new MemoryStream(Convert.FromBase64String(data.Trim())));
                int n = br.ReadInt32();
                for (int i = 0; i < n; i++)
                {
                    ItemStack s = ItemStack.Empty.Clone().Read(br);
                    if (!s.IsEmpty()) list.Add(s);
                }
            }
            return list;
        }

        public static IEnumerable<string> Report(World w, EntityPlayer p)
        {
            if (All.Count == 0) { yield return "No revenants."; yield break; }
            foreach (Record r in All)
            {
                string dist = p != null ? $"{(r.Pos - p.position).magnitude:0} m away" : "";
                yield return $"#{r.Id} {r.Name}: power {r.Power}, {r.Items.Count} stacks, {r.Deaths} deaths since, {r.Left * 100f:0}% health left, {(r.EntityId != -1 ? "in the world" : r.Wait > 0f ? $"waiting {r.Wait:0} s" : "walking")}, {dist}";
            }
        }

        /// <summary>Debug: bring your revenants to the edge of spawn range.</summary>
        public static int Call(EntityPlayer p)
        {
            string id = Registry.PlayerId(p);
            int n = 0;
            foreach (Record r in All)
            {
                if (r.Owner != id || r.EntityId != -1) continue;
                Vector3 dir = r.Pos - p.position;
                dir.y = 0f;
                if (dir.sqrMagnitude < 1f) dir = Vector3.forward;
                r.Pos = p.position + dir.normalized * (Settings.RevenantSpawnRange - 5f);
                r.Walked = true;
                r.Wait = 0f;
                n++;
            }
            return n;
        }
    }

    /// <summary>Take a revenant death's backpack as the server spawns it.</summary>
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.SpawnEntityServer))]
    public static class Patch_RevenantBackpack
    {
        public static void Postfix(GameManager __instance, Entity __result)
        {
            if (__result is EntityBackpack bp && SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
                Revenants.OnBackpackSpawned(__instance.World, bp);
        }
    }

    /// <summary>Console: atrevenant [call]</summary>
    public class ConsoleCmdAtRevenant : ConsoleCmdAbstract
    {
        public override string[] getCommands() => new[] { "atrevenant" };
        public override string getDescription() => "Attrition: list revenants (atrevenant), or bring yours close (atrevenant call)";

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            World w = GameManager.Instance?.World;
            EntityPlayer p = _senderInfo.RemoteClientInfo != null
                ? w?.GetEntity(_senderInfo.RemoteClientInfo.entityId) as EntityPlayer
                : w?.GetPrimaryPlayer();
            var console = SingletonMonoBehaviour<SdtdConsole>.Instance;
            if (!SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) { console.Output("Run this on the server."); return; }
            if (_params.Count > 0 && _params[0].Equals("call", StringComparison.OrdinalIgnoreCase))
            {
                if (p == null) { console.Output("No player."); return; }
                console.Output($"{Revenants.Call(p)} revenant(s) of yours moved to {Settings.RevenantSpawnRange - 5f:0} m away.");
                return;
            }
            foreach (string line in Revenants.Report(w, p)) console.Output(line);
        }
    }
}
