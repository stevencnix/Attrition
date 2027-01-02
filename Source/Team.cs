using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Platform;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>
    /// Playing together. A player's team is their party and their land claim allies.
    ///
    /// Version check: a joining game says which Attrition it has and a fingerprint of its settings.xml and
    /// skills.xml; the server tells the player in chat what differs from its own. A game that says nothing
    /// is older than 0.12.4.
    ///
    /// Team news: when someone is downed, gets up or dies, their own game tells the server what got them,
    /// and the server tells their team. Someone down is marked on the map until they're up or dead; a death is only told.
    ///
    /// Base alarm: the server watches every land claim for a boss or a crowd at it while none of its owner
    /// and allies is there, and tells them.
    /// </summary>
    public static class Team
    {
        public static string Version = "?";

        // ---- Who is on whose team ----

        public static bool Mates(EntityPlayer a, EntityPlayer b)
        {
            if (a == null || b == null || a == b) return false;
            if (a.Party != null && a.Party.MemberList.Contains(b)) return true;
            var pp = GameManager.Instance?.persistentPlayers;
            PersistentPlayerData da = pp?.GetPlayerDataFromEntityID(a.entityId), db = pp?.GetPlayerDataFromEntityID(b.entityId);
            return da != null && db != null && (da.IsAlly(db) || db.IsAlly(da));
        }

        public static IEnumerable<EntityPlayer> MatesOf(World w, EntityPlayer p)
        {
            if (w == null || p == null) yield break;
            foreach (EntityPlayer q in w.GetPlayers())
                if (Mates(p, q)) yield return q;
        }

        public static bool Standing(EntityPlayer p) => p != null && p.Spawned && !p.IsDead() && !Downed.IsDown(p);

        // ---- What got them ----

        public static string Cause(EntityPlayer p, DamageResponse r)
        {
            DamageSource s = r.Source;
            if (s == null) return Loc.Get("attritionCauseUnknown", "something");
            Entity e = p.world?.GetEntity(s.getEntityId());
            if (e is EntityPlayer ep && ep != p) return ep.EntityName;
            if (e is EntityAlive a)
            {
                if (a.Buffs != null && a.Buffs.HasBuff(Revenants.Buff)) return Loc.Get("attritionCauseRevenant", "a revenant");
                string name = EntityClass.list.TryGetValue(a.entityClass, out EntityClass ec) ? Localization.Get(ec.entityClassName) : a.EntityName;
                return string.IsNullOrEmpty(name) ? Loc.Get("attritionCauseZombie", "a zombie") : name;
            }
            switch (s.damageType)
            {
                case EnumDamageTypes.Falling: return Loc.Get("attritionCauseFall", "a fall");
                case EnumDamageTypes.Heat: return Loc.Get("attritionCauseFire", "fire");
                case EnumDamageTypes.Cold: return Loc.Get("attritionCauseCold", "the cold");
                case EnumDamageTypes.Radiation: return Loc.Get("attritionCauseRadiation", "radiation");
                case EnumDamageTypes.Starvation: return Loc.Get("attritionCauseHunger", "hunger");
                case EnumDamageTypes.Dehydration: return Loc.Get("attritionCauseThirst", "thirst");
                case EnumDamageTypes.Suffocation: return Loc.Get("attritionCauseDrown", "drowning");
                case EnumDamageTypes.BloodLoss: return Loc.Get("attritionCauseBleeding", "bleeding");
                case EnumDamageTypes.Infection: case EnumDamageTypes.Disease: return Loc.Get("attritionCauseInfection", "infection");
                case EnumDamageTypes.Crushing: return Loc.Get("attritionCauseCrushed", "being crushed");
                case EnumDamageTypes.Electrical: return Loc.Get("attritionCauseShock", "a shock");
                case EnumDamageTypes.BarbedWire: return Loc.Get("attritionCauseWire", "barbed wire");
                default: return Loc.Get("attritionCauseUnknown", "something");
            }
        }

        // ---- Version check ----

        /// <summary>Same for the same settings whatever the line endings, spacing or comments.</summary>
        public static uint Print(string file)
        {
            try
            {
                if (!File.Exists(file)) return 0;
                XDocument doc = XDocument.Load(file);
                doc.DescendantNodes().OfType<XComment>().ToList().ForEach(c => c.Remove());
                string text = doc.Root.ToString(SaveOptions.DisableFormatting);
                uint h = 2166136261;
                foreach (char c in text) { h ^= c; h *= 16777619; }
                return h;
            }
            catch { return 1; }
        }

        public static uint SettingsPrint => Print(Path.Combine(AttritionMod.ModPath ?? "", "settings.xml"));
        public static uint SkillsPrint => Print(Path.Combine(AttritionMod.ModPath ?? "", "skills.xml"));

        public class Hello { public string Version; public bool SameSettings, SameSkills; }
        public static readonly Dictionary<int, Hello> Heard = new Dictionary<int, Hello>(); // entity id -> what their game said
        private static readonly Dictionary<int, float> arrived = new Dictionary<int, float>();
        private static readonly HashSet<int> warned = new HashSet<int>();

        /// <summary>Server: what a joining game says it has.</summary>
        public static void Said(World w, EntityPlayer p, string version, uint settings, uint skills)
        {
            var h = new Hello { Version = version, SameSettings = settings == SettingsPrint, SameSkills = skills == SkillsPrint };
            Heard[p.entityId] = h;
            var wrong = new List<string>();
            if (version != Version)
                wrong.Add(Loc.Format("attritionVersionWrong", "this server runs Attrition {0} and you have {1}. Install {0} (the whole Attrition folder).", Version, version));
            if (!h.SameSettings) wrong.Add(Loc.Get("attritionSettingsWrong", "your settings.xml is different from the server's. Copy the server's settings.xml into your Mods/Attrition folder."));
            if (!h.SameSkills) wrong.Add(Loc.Get("attritionSkillsWrong", "your skills.xml is different from the server's. Copy the server's skills.xml into your Mods/Attrition folder."));
            if (wrong.Count == 0) { Log.Out($"[Attrition] {p.EntityName} has the same Attrition {version} and settings"); return; }
            Log.Warning($"[Attrition] {p.EntityName}: Attrition {version} (server {Version}), settings {(h.SameSettings ? "same" : "different")}, skills {(h.SameSkills ? "same" : "different")}");
            foreach (string line in wrong) Chat(p, "[ff8040]Attrition:[-] " + line);
            Chat(p, Loc.Get("attritionMismatchWhy", "[ff8040]Attrition:[-] until you do, zombies, maps and bosses can act strangely for you."));
        }

        public static void Chat(EntityPlayer p, string text)
        {
            if (p == null) return;
            GameManager.Instance.ChatMessageServer(null, EChatType.Whisper, -1, text, new List<int> { p.entityId }, EMessageSender.Server);
        }

        public static void Chat(IEnumerable<EntityPlayer> to, string text)
        {
            var ids = to.Where(p => p != null).Select(p => p.entityId).ToList();
            if (ids.Count > 0) GameManager.Instance.ChatMessageServer(null, EChatType.Whisper, -1, text, ids, EMessageSender.Server);
        }

        private static bool helloSent;

        /// <summary>Client, each frame: once in the world on someone else's server, say what we have.</summary>
        public static void OnUpdate(ref ModEvents.SGameUpdateData _data)
        {
            var cm = SingletonMonoBehaviour<ConnectionManager>.Instance;
            World w = GameManager.Instance?.World;
            if (w == null || cm == null || cm.IsServer || !cm.IsConnected) { helloSent = false; return; }
            if (helloSent || !Settings.VersionCheck) return;
            EntityPlayerLocal p = w.GetPrimaryPlayer();
            if (p == null || !p.Spawned) return;
            helloSent = true;
            cm.SendToServer(NetPackageManager.GetPackage<NetPackageAttritionHello>().Setup(p.entityId, Version, SettingsPrint, SkillsPrint));
        }

        // ---- Team news ----

        public enum News { Down = 0, Up = 1, Died = 2 }

        /// <summary>The local player went down, got up or died: tell the server, which tells their team.</summary>
        public static void Report(EntityPlayerLocal p, News what, string cause)
        {
            if (!Settings.TeamMarkers || p == null) return;
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) Spread(p.world, p, what, cause, p.position);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendToServer(
                NetPackageManager.GetPackage<NetPackageAttritionNews>().Setup(p.entityId, (int)what, cause ?? "", p.position, ""));
        }

        /// <summary>Server: tell their team.</summary>
        public static void Spread(World w, EntityPlayer p, News what, string cause, Vector3 at)
        {
            if (!Settings.TeamMarkers) return;
            var team = MatesOf(w, p).ToList();
            if (team.Count == 0) return;
            string chat = what switch
            {
                News.Down => Loc.Format("attritionMateDownChat", "{0} is down ({1}).", p.EntityName, cause),
                News.Up => Loc.Format("attritionMateUp", "{0} is back on their feet.", p.EntityName),
                _ => Loc.Format("attritionMateDied", "{0} was killed by {1}.", p.EntityName, cause),
            };
            foreach (EntityPlayer q in team)
            {
                string line = what == News.Down
                    ? Loc.Format("attritionMateDown", "{0} is down ({1}), {2:0} m {3}. Crouch beside them to get them up.", p.EntityName, cause,
                        new Vector2(at.x - q.position.x, at.z - q.position.z).magnitude, Contracts.Dir(q, at))
                    : chat;
                if (q is EntityPlayerLocal lq) Hear(lq, p.entityId, p.EntityName, what, line, at);
                else SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(
                    NetPackageManager.GetPackage<NetPackageAttritionNews>().Setup(p.entityId, (int)what, p.EntityName, at, line), _onlyClientsAttachedToAnEntity: false, q.entityId);
            }
            Chat(team, "[ff8040]" + chat + "[-]");
            Log.Out($"[Attrition] {p.EntityName} {what} ({cause}) at {at.ToCultureInvariantString()}, told {team.Count}");
        }

        private class Marker { public Waypoint Wp; public float Until; public Vector3 At; }
        private static readonly Dictionary<int, Marker> markers = new Dictionary<int, Marker>(); // whose -> their marker

        /// <summary>Client: news about a teammate.</summary>
        public static void Hear(EntityPlayerLocal p, int whose, string name, News what, string text, Vector3 at)
        {
            if (p == null) return;
            GameManager.ShowTooltip(p, text, string.Empty, what == News.Up ? "quest_master_complete" : "ui_denied");
            Unmark(p, whose);
            if (what != News.Down) return;
            string label = Loc.Format("attritionMarkerDown", "{0} is down", name);
            var wp = new Waypoint
            {
                pos = World.worldToBlockPos(at),
                icon = DownIcon,
                ownerId = null,
                lastKnownPositionEntityId = -1,
                bIsAutoWaypoint = true,
                IsSaved = false,
            };
            wp.name.Update(label, PlatformManager.MultiPlatform.User.PlatformUserId);
            NavObject nav = NavObjectManager.Instance.RegisterNavObject("waypoint", wp.pos.ToVector3(), wp.icon, hiddenOnCompass: false);
            nav.UseOverrideColor = true;
            nav.OverrideColor = new Color(1f, 0.25f, 0.2f);
            nav.name = label;
            wp.navObject = nav;
            p.Waypoints.Collection.Add(wp);
            markers[whose] = new Marker { Wp = wp, At = at, Until = Time.time + Settings.DownedSeconds + 5f };
        }

        private static void Unmark(EntityPlayerLocal p, int whose)
        {
            if (!markers.TryGetValue(whose, out Marker m)) return;
            markers.Remove(whose);
            if (m.Wp.navObject != null) NavObjectManager.Instance.UnRegisterNavObject(m.Wp.navObject);
            p?.Waypoints.Collection.Remove(m.Wp);
        }

        private const string DownIcon = "ui_game_symbol_medical", DiedIcon = "ui_game_symbol_skull";
        private static float markerCheck;
        private static EntityPlayerLocal swept;

        /// <summary>Client, once on joining: up to 0.13.0 these markers were saved with the player, and one saved never went.</summary>
        private static void Sweep(EntityPlayerLocal p)
        {
            foreach (Waypoint wp in p.Waypoints.Collection.list.ToList())
            {
                if (!wp.bIsAutoWaypoint || markers.Values.Any(m => m.Wp == wp)) continue;
                string name = wp.name?.Text ?? "";
                if (!(wp.icon == DiedIcon && Fits(name, Loc.Get("attritionMarkerDied", "{0} died here"))
                    || wp.icon == DownIcon && Fits(name, Loc.Get("attritionMarkerDown", "{0} is down")))) continue;
                NavObjectManager.Instance.UnRegisterNavObject(wp.navObject);
                p.Waypoints.Collection.Remove(wp);
            }
        }

        /// <summary>Is this text that label with somebody's name in it?</summary>
        private static bool Fits(string text, string label)
        {
            int at = label.IndexOf("{0}", System.StringComparison.Ordinal);
            if (at < 0) return text == label;
            string before = label.Substring(0, at), after = label.Substring(at + 3);
            return text.Length > before.Length + after.Length
                && text.StartsWith(before, System.StringComparison.Ordinal) && text.EndsWith(after, System.StringComparison.Ordinal);
        }

        /// <summary>Client: markers go when they're old or you've been there.</summary>
        public static void OnMarkerUpdate(ref ModEvents.SGameUpdateData _data)
        {
            if ((markerCheck += Time.deltaTime) < 1f) return;
            markerCheck = 0f;
            EntityPlayerLocal p = GameManager.Instance?.World?.GetPrimaryPlayer();
            if (p != null && p.Spawned && p != swept) { swept = p; Sweep(p); }
            foreach (var kv in markers.ToList())
                if (p == null || Time.time > kv.Value.Until || (p.position - kv.Value.At).sqrMagnitude < 6f * 6f) Unmark(p, kv.Key);
        }

        // ---- Base alarm ----

        private static readonly Dictionary<Vector3i, float> rang = new Dictionary<Vector3i, float>();
        private static float alarmTimer;

        /// <summary>Server, every frame.</summary>
        public static void Tick(World w, float dt)
        {
            if ((alarmTimer += dt) < 5f) return;
            alarmTimer = 0f;
            CheckHellos(w);
            if (Settings.BaseAlarms) Alarms(w);
        }

        private static void CheckHellos(World w)
        {
            if (!Settings.VersionCheck) return;
            float now = Time.time;
            foreach (int gone in arrived.Keys.Concat(Heard.Keys).Distinct().Where(id => !(w.GetEntity(id) is EntityPlayer)).ToList()) Left(gone);
            foreach (EntityPlayer p in w.GetPlayers())
            {
                if (p == null || p is EntityPlayerLocal || !p.Spawned || Heard.ContainsKey(p.entityId) || warned.Contains(p.entityId)) continue;
                if (!arrived.TryGetValue(p.entityId, out float at)) { arrived[p.entityId] = now; continue; }
                if (now - at < 60f) continue;
                warned.Add(p.entityId);
                Log.Warning($"[Attrition] {p.EntityName}'s game didn't say which Attrition it has: older than 0.12.4");
                Chat(p, "[ff8040]Attrition:[-] " + Loc.Format("attritionVersionOld", "this server runs Attrition {0} and yours is older. Install {0} (the whole Attrition folder).", Version));
            }
        }

        /// <summary>Somebody left: if they come back, they say hello again.</summary>
        public static void Left(int entityId)
        {
            Heard.Remove(entityId);
            arrived.Remove(entityId);
            warned.Remove(entityId);
        }

        private static void Alarms(World w)
        {
            var pp = GameManager.Instance.persistentPlayers;
            if (pp?.Players == null) return;
            float half = GameStats.GetInt(EnumGameStats.LandClaimSize) * 0.5f;
            List<EntityPlayer> online = w.GetPlayers().Where(p => p != null && p.Spawned).ToList();
            if (online.Count == 0) return;
            foreach (PersistentPlayerData owner in pp.Players.Values)
            {
                if (owner?.LPBlocks == null || owner.LPBlocks.Count == 0) continue;
                List<EntityPlayer> team = online.Where(p =>
                {
                    PersistentPlayerData d = pp.GetPlayerDataFromEntityID(p.entityId);
                    return d != null && (d == owner || owner.IsAlly(d) || d.IsAlly(owner));
                }).ToList();
                if (team.Count == 0) continue;
                foreach (Vector3i claim in owner.LPBlocks)
                {
                    Vector3 c = claim.ToVector3();
                    if (team.Any(p => (p.position - c).sqrMagnitude < Sq(half + 40f))) continue; // someone's home
                    if (rang.TryGetValue(claim, out float last) && Time.time - last < Settings.AlarmCooldown) continue;
                    if (!Threat(w, c, half + 25f, out string what)) continue;
                    rang[claim] = Time.time;
                    foreach (EntityPlayer p in team)
                    {
                        string text = Loc.Format("attritionBaseAlarm", "Your base {0:0} m {1} is under attack: {2}.",
                            new Vector2(c.x - p.position.x, c.z - p.position.z).magnitude, Contracts.Dir(p, c), what);
                        Contracts.Send(p, text, Vector3.zero, null);
                        Chat(p, "[ff4040]" + text + "[-]");
                    }
                    Log.Out($"[Attrition] Base alarm at {claim}: {what}");
                }
            }
        }

        private static bool Threat(World w, Vector3 at, float radius, out string what)
        {
            what = null;
            int crowd = 0;
            string boss = null;
            foreach (Entity e in w.Entities.list)
            {
                if (!(e is EntityEnemy z) || z.IsDead() || z.IsSleeping || (z.position - at).sqrMagnitude > radius * radius) continue;
                if (Bosses.KindOf(z, out BossKind kind)) boss = Bosses.Name(kind);
                crowd++;
            }
            if (boss != null) { what = boss; return true; }
            if (crowd >= Settings.AlarmHorde) { what = Loc.Format("attritionBaseAlarmHorde", "{0} zombies at the walls", crowd); return true; }
            return false;
        }

        private static float Sq(float x) => x * x;

        public static void Clear()
        {
            Heard.Clear(); arrived.Clear(); warned.Clear(); rang.Clear();
            alarmTimer = 0f;
        }

        // ---- atstatus ----

        public static IEnumerable<string> Status(World w)
        {
            yield return $"Attrition {Version}, preset {Settings.Preset}, day {GameUtils.WorldTimeToDays(w.worldTime)}";
            List<EntityPlayer> players = w.GetPlayers().Where(p => p != null).ToList();
            yield return $"Players: {players.Count}";
            foreach (EntityPlayer p in players)
            {
                string game = p is EntityPlayerLocal ? "this game"
                    : Heard.TryGetValue(p.entityId, out Hello h)
                        ? $"{h.Version}{(h.Version == Version ? "" : " (DIFFERENT)")}, settings {(h.SameSettings ? "same" : "DIFFERENT")}, skills {(h.SameSkills ? "same" : "DIFFERENT")}"
                        : warned.Contains(p.entityId) ? "older than 0.12.4" : "not heard yet";
                string state = p.IsDead() ? "dead" : Downed.IsDown(p) ? "DOWNED" : !p.Spawned ? "spawning" : $"{p.Health}/{p.GetMaxHealth()} health";
                string party = p.Party != null ? $", party of {p.Party.MemberList.Count}" : "";
                yield return $"  {p.EntityName}: {game}; {state}{party}";
            }
            int alive = Bosses.All.Count(r => !r.Dead && !r.Test), dead = Bosses.All.Count(r => r.Dead && !r.Test && !r.Old), up = Bosses.All.Count(r => r.EntityId != -1);
            yield return $"Bosses: {alive} alive ({up} in the world now), {dead} killed";
            yield return $"Districts: {Registry.Reclaimed.Count} of {Registry.Districts.Count} reclaimed; shared map {SharedMap.Districts} districts, {SharedMap.Buildings} cleared buildings";
            yield return $"Revenants: {Revenants.All.Count}" + (Revenants.All.Count > 0 ? " (" + string.Join(", ", Revenants.All.Select(r => $"{r.Name}'s, {r.Items.Count} stacks")) + ")" : "");
            yield return $"Contracts: {Contracts.Active.Count(c => !c.Value.Done)} open, {Contracts.Active.Count(c => c.Value.Done)} waiting to be paid";
            yield return $"Zombies alive: {w.Entities.list.Count(e => e is EntityEnemy z && !z.IsDead())}";
        }
    }

    /// <summary>Client to server: the Attrition this game has.</summary>
    [Preserve]
    public class NetPackageAttritionHello : NetPackage
    {
        private int entityId;
        private string version = "";
        private uint settings, skills;

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToServer;

        public NetPackageAttritionHello Setup(int id, string v, uint s, uint k) { entityId = id; version = v; settings = s; skills = k; return this; }

        public override void read(PooledBinaryReader br) { entityId = br.ReadInt32(); version = br.ReadString(); settings = br.ReadUInt32(); skills = br.ReadUInt32(); }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            BinaryWriter w = bw;
            w.Write(entityId); w.Write(version ?? ""); w.Write(settings); w.Write(skills);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world == null || !ValidEntityIdForSender(entityId) || !(_world.GetEntity(entityId) is EntityPlayer p)) return;
            Team.Said(_world, p, version, settings, skills);
        }
    }

    /// <summary>Downed, up or died. To the server from the player it happened to (text empty), and from the
    /// server to each of their team (text is what to show).</summary>
    [Preserve]
    public class NetPackageAttritionNews : NetPackage
    {
        private int entityId, what;
        private string cause = "", text = "";
        private Vector3 at;

        public override NetPackageDirection PackageDirection => NetPackageDirection.Both;

        public NetPackageAttritionNews Setup(int id, int w, string c, Vector3 pos, string t) { entityId = id; what = w; cause = c; at = pos; text = t; return this; }

        public override void read(PooledBinaryReader br)
        {
            entityId = br.ReadInt32(); what = br.ReadInt32(); cause = br.ReadString(); text = br.ReadString();
            at = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            BinaryWriter w = bw;
            w.Write(entityId); w.Write(what); w.Write(cause ?? ""); w.Write(text ?? "");
            w.Write(at.x); w.Write(at.y); w.Write(at.z);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (_world == null) return;
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer)
            {
                if (!ValidEntityIdForSender(entityId) || !(_world.GetEntity(entityId) is EntityPlayer p)) return;
                Team.Spread(_world, p, (Team.News)what, cause, at);
            }
            else Team.Hear(_world.GetPrimaryPlayer(), entityId, cause, (Team.News)what, text, at);
        }
    }

    /// <summary>Console: atstatus. Everything a server admin wants to know at once.</summary>
    public class ConsoleCmdAtStatus : ConsoleCmdAbstract
    {
        public override string[] getCommands() => new[] { "atstatus" };
        public override string getDescription() => "Attrition: players' versions and state, bosses, districts, revenants, contracts";

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            var c = SingletonMonoBehaviour<SdtdConsole>.Instance;
            World w = GameManager.Instance?.World;
            if (w == null || !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) { c.Output("Run this on the server."); return; }
            foreach (string line in Team.Status(w)) c.Output(line);
        }
    }
}
