using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>A place raids go to. The server keeps them (atraid) and sends them to every player.</summary>
    public class RaidZone
    {
        public string Name = "";
        public Vector3 Center, Entry;
        public float Radius = 80f;
        public int Tier = 1;
        public readonly List<Vector3> Exfils = new List<Vector3>();

        public bool Has(Vector3 p) => Extraction.Flat(p - Center) <= Radius;
        public string Stars => "(tier " + Mathf.Clamp(Tier, 1, 5) + ")";
    }

    /// <summary>
    /// Extraction mode, prototype. A camp with no zombies; parties pick a zone in chat, ready up, are reset
    /// into it and must get out through an exfil gate. Server-authoritative except building (checked on the
    /// placing player's game from the zones the server sent) and the one save a raid (the player's own game).
    /// </summary>
    public static class Extraction
    {
        /// <summary>
        /// The server's settings decide: a joined player's own settings.xml doesn't matter. The server says so in the
        /// raid map it sends on joining.
        /// </summary>
        public static bool On => IsServer ? Settings.Extraction : fromServer;
        private static bool IsServer => SingletonMonoBehaviour<ConnectionManager>.Instance == null || SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer;
        private static bool fromServer;
        private static (string death, bool alarms)? before;

        /// <summary>The rules the mode changes on every side (the respawn screen asks about deaths on the player's side).</summary>
        private static void Rules()
        {
            if (before == null) before = (Settings.DeathMode, Settings.BaseAlarms);
            Settings.DeathMode = "practice"; // no revenants: what you carried stays where you fell
            Settings.BaseAlarms = false;
        }

        /// <summary>Client: the server's mode arrived with its raid map.</summary>
        public static void FromServer(bool on)
        {
            if (IsServer) return;
            if (on && !fromServer) { Rules(); Log.Out("[Attrition] Extraction mode is on on this server"); }
            fromServer = on;
        }

        /// <summary>Leaving a world: forget the server's mode, put the player's own settings back.</summary>
        public static void OnWorldShuttingDown(ref ModEvents.SWorldShuttingDownData _d)
        {
            fromServer = false;
            if (before is (string d, bool a)) { Settings.DeathMode = d; Settings.BaseAlarms = a; }
            before = null;
            Clear();
        }
        public static bool HasCamp;
        public static Vector3 Camp;
        public static float CampRadius = 100f;
        public static Vector3i BoardAt;
        public static bool BoardPlaced, TradersPlaced;
        public static BoundsInt Compound;
        public static readonly List<CampPiece> Pieces = new List<CampPiece>();
        public static RectInt Walls, Workshop;
        public static string BoardStyle = "busstop";
        public static int BoardTurn;
        public static BoundsInt BoardPart;
        public static int Level;
        public static RectInt BuildArea;
        public static bool CampPlanned, CampBuilt;
        public static readonly List<Vector3i> OldBoards = new List<Vector3i>();
        private const int LayoutVersion = 4;
        private const int BuildVersion = 2; // 2: built with block physics off
        private static bool rebuilt;
        private static float boardCheck;
        public static readonly List<RaidZone> Zones = new List<RaidZone>();

        public const string DropBuff = "buffAttritionDropIn";
        public const string StandIn = "attritionStandIn";

        public static float Flat(Vector3 d) => new Vector2(d.x, d.z).magnitude;
        public static bool InCamp(Vector3 p) => HasCamp && RaidCamp.Inside(p);

        /// <summary>Within one of the camp's trader buildings (its cut piece).</summary>
        public static bool InTraderBuilding(Vector3 p) => Pieces.Any(q => q.Pasted && p.x >= q.At.x && p.x < q.At.x + q.Crop.width && p.z >= q.At.z && p.z < q.At.z + q.Crop.height);
        public static RaidZone ZoneAt(Vector3 p) { foreach (RaidZone z in Zones) if (z.Has(p)) return z; return null; }
        public static RaidZone Named(string n)
        {
            if (int.TryParse(n, out int i) && i >= 1 && i <= Zones.Count) return Zones[i - 1];
            return Zones.FirstOrDefault(z => string.Equals(z.Name, n, StringComparison.OrdinalIgnoreCase))
                ?? Zones.FirstOrDefault(z => z.Name.StartsWith(n, StringComparison.OrdinalIgnoreCase));
        }

        // ---------------------------------------------------------------- raid state (server)

        public enum State { In, Out, Home, Dead, Away, MIA }
        public enum Phase { Gathering, Countdown, Loading, Running }

        public class Member
        {
            public string Pid = "";
            public int Id;
            public string Name = "";
            public State S = State.In;
            public bool Ready;
            public float Outside, AtGate, Warned;
            public int Gate = -1;       // the exfil they're standing at
            public bool Asked, Told;     // this visit: asked to pay; told why it won't take them
        }

        public class Raid
        {
            public RaidZone Zone;
            public Phase Ph = Phase.Gathering;
            public float T;
            public int Said = -1;
            public float Left = -1f;   // seconds of raid left (-1: no clock)
            public float Synced;       // seconds since the members' clocks were last set
            public float Total;        // the raid's whole length (0: no clock)
            public readonly List<ExfilRule> Rules = new List<ExfilRule>();   // each exfil's rule this raid (ExfilRules)
            public readonly List<bool> Running = new List<bool>();           // chance exfils: running this raid
            public readonly HashSet<string> Paid = new HashSet<string>();    // "pid#exfil" paid for
            public bool Power, HasSwitch;
            public Vector3i Switch;
            public readonly List<Member> Members = new List<Member>();
            public ChunkManager.ChunkObserver Obs;
            public float ObsUntil;
            public float DroppedAt = -1f; // Time.time of the drop in
            public bool Live => Members.Any(m => m.S == State.In || m.S == State.Away);
        }

        public class Body
        {
            public string Pid = "";
            public int BodyId;
            public float Until;
            public int Health;
            public Raid Raid;
            public ChunkManager.ChunkObserver Obs;
            public bool Set;
        }

        public static readonly List<Raid> Raids = new List<Raid>();
        public static readonly Dictionary<string, Body> Bodies = new Dictionary<string, Body>();
        private static readonly HashSet<string> lost = new HashSet<string>();
        private static readonly Dictionary<string, int> walking = new Dictionary<string, int>(); // out of a finished raid, on the way home
        private static readonly Dictionary<string, double> cooldown = new Dictionary<string, double>();
        private static readonly List<(float at, int id, Action<EntityPlayer> act)> later = new List<(float, int, Action<EntityPlayer>)>();
        private static float tick, sweep;
        private static string file;

        public static Raid RaidOf(string pid) => Raids.FirstOrDefault(r => r.Members.Any(m => m.Pid == pid));
        public static Member MemberOf(Raid r, string pid) => r?.Members.FirstOrDefault(m => m.Pid == pid);
        public static EntityPlayer Player(World w, Member m) => w.GetEntity(m.Id) as EntityPlayer;
        public static IEnumerable<EntityPlayer> Players(World w, Raid r) => r.Members.Select(m => Player(w, m)).Where(p => p != null);
        public static string Loc(string key, string fallback) => Attrition.Loc.Get(key, fallback);

        // ---------------------------------------------------------------- start, load, save

        public static void Clear()
        {
            Zones.Clear(); HasCamp = false; Raids.Clear(); Bodies.Clear(); lost.Clear(); cooldown.Clear(); later.Clear(); walking.Clear();
            sentDownUsed = false;
            Notes.Clear();
            waitingForCamp.Clear();
            RaidBoardNet.Clear();
            RaidLayout.Forget();
            RaidCamp.Forget();
            CampWorkshop.Clear();
        }

        /// <summary>Server, at game start: the rules the mode needs, and the camp and zones.</summary>
        public static void Begin(World w)
        {
            if (!On) return;
            Rules();
            if (!IsServer) return;
            GameStats.Set(EnumGameStats.PlayerKillingMode, (int)EnumPlayerKillingMode.NoKilling);
            GameStats.Set(EnumGameStats.DropOnDeath, 1); // everything
            AIDirectorBloodMoonComponent.BloodMoonFrequency = 0;
            try { w.aiDirector?.BloodMoonComponent?.CalcNextDay(); } catch (Exception e) { Log.Warning("[Attrition] Extraction: blood moon off: " + e.Message); }
            file = Path.Combine(GameIO.GetSaveGameDir(), "Attrition_extraction.xml");
            Load();
            if (HasCamp && layoutVersion < LayoutVersion && !hand)
            {
                Log.Out("[Attrition] Extraction: this world's layout is from an older version, laying it out again: " + RaidLayout.Build(w, Settings.RaidZones));
                Save();
            }
            if (!HasCamp && Zones.Count == 0)
            {
                Log.Out("[Attrition] Extraction: laying out camp and zones from the map: " + RaidLayout.Build(w, Settings.RaidZones));
                Save();
            }
            if (rebuilt) { Log.Out("[Attrition] Extraction: the camp was built by an older version; it's built again in the same place"); rebuilt = false; }
            Log.Out($"[Attrition] Extraction mode: camp {(HasCamp ? Camp.ToString() : "not set")}, {Zones.Count} zones. PvP off, drop everything, no revenants, no blood moon.");
        }

        private static string V(Vector3 v) => string.Format(CultureInfo.InvariantCulture, "{0:0.#},{1:0.#},{2:0.#}", v.x, v.y, v.z);
        private static Vector3 P(string s)
        {
            string[] a = (s ?? "").Split(',');
            float F(int i) => a.Length > i && float.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0f;
            return new Vector3(F(0), F(1), F(2));
        }

        private static void Load()
        {
            Zones.Clear(); HasCamp = false; CampRadius = Settings.CampRadius; CampWorkshop.Clear();
            BoardStyle = "busstop"; BoardTurn = 0; BoardPart = new BoundsInt();
            BoardPlaced = TradersPlaced = hand = CampPlanned = CampBuilt = false; Pieces.Clear(); BuildArea = Walls = Workshop = default; Level = 0; OldBoards.Clear(); Compound = new BoundsInt(); layoutVersion = 0; BoardAt = Vector3i.zero;
            if (file == null || !File.Exists(file)) return;
            try
            {
                XElement root = XElement.Load(file);
                XElement camp = root.Element("camp");
                if (camp != null)
                {
                    HasCamp = true; Camp = P((string)camp.Attribute("at"));
                    Vector3 b = P((string)camp.Attribute("board"));
                    BoardAt = new Vector3i(Mathf.RoundToInt(b.x), Mathf.RoundToInt(b.y), Mathf.RoundToInt(b.z));
                    BoardPlaced = (string)camp.Attribute("boardPlaced") == "true";
                    TradersPlaced = (string)camp.Attribute("tradersPlaced") == "true";
                    hand = (string)camp.Attribute("byHand") == "true";
                    int.TryParse((string)camp.Attribute("layout") ?? "0", out layoutVersion);
                    Vector3 c0 = P((string)camp.Attribute("compound")), c1 = P((string)camp.Attribute("compoundSize"));
                    Compound = new BoundsInt(Mathf.RoundToInt(c0.x), Mathf.RoundToInt(c0.y), Mathf.RoundToInt(c0.z), Mathf.RoundToInt(c1.x), Mathf.RoundToInt(c1.y), Mathf.RoundToInt(c1.z));
                    CampPlanned = (string)camp.Attribute("planned") == "true";
                    CampBuilt = (string)camp.Attribute("built") == "true";
                    Vector3 ba = P((string)camp.Attribute("buildYard")), bs = P((string)camp.Attribute("buildYardSize"));
                    BuildArea = new RectInt(Mathf.RoundToInt(ba.x), Mathf.RoundToInt(ba.z), Mathf.RoundToInt(bs.x), Mathf.RoundToInt(bs.z));
                    RectInt R(string a) { Vector3 v0 = P((string)camp.Attribute(a)), v1 = P((string)camp.Attribute(a + "Size")); return new RectInt(Mathf.RoundToInt(v0.x), Mathf.RoundToInt(v0.z), Mathf.RoundToInt(v1.x), Mathf.RoundToInt(v1.z)); }
                    Walls = R("walls"); Workshop = R("workshop");
                    int.TryParse((string)camp.Attribute("level") ?? "0", out Level);
                    BoardStyle = (string)camp.Attribute("boardStyle") ?? "stand";
                    int.TryParse((string)camp.Attribute("boardTurn") ?? "0", out BoardTurn);
                    Vector3 bp0 = P((string)camp.Attribute("boardPart")), bp1 = P((string)camp.Attribute("boardPartSize"));
                    BoardPart = new BoundsInt(Mathf.RoundToInt(bp0.x), Mathf.RoundToInt(bp0.y), Mathf.RoundToInt(bp0.z), Mathf.RoundToInt(bp1.x), Mathf.RoundToInt(bp1.y), Mathf.RoundToInt(bp1.z));
                    int.TryParse((string)camp.Attribute("buildVersion") ?? "0", out int bv);
                    if (bv < BuildVersion && Walls.width > 0 && CampBuilt) { CampBuilt = false; rebuilt = true; } // built by an older version: again, in the same place
                    foreach (XElement pe in camp.Elements("piece"))
                    {
                        Vector3 at = P((string)pe.Attribute("at")), cr = P((string)pe.Attribute("crop")), cs = P((string)pe.Attribute("cropSize"));
                        Pieces.Add(new CampPiece
                        {
                            Trader = (string)pe.Attribute("trader"), Prefab = (string)pe.Attribute("prefab"),
                            At = new Vector3i(Mathf.RoundToInt(at.x), Mathf.RoundToInt(at.y), Mathf.RoundToInt(at.z)),
                            Crop = new RectInt(Mathf.RoundToInt(cr.x), Mathf.RoundToInt(cr.z), Mathf.RoundToInt(cs.x), Mathf.RoundToInt(cs.z)),
                            YOffset = (int?)pe.Attribute("yOffset") ?? -1, Pasted = (string)pe.Attribute("pasted") == "true",
                        });
                    }
                    foreach (XElement ob in camp.Elements("oldBoard")) { Vector3 o = P((string)ob.Attribute("at")); OldBoards.Add(new Vector3i(Mathf.RoundToInt(o.x), Mathf.RoundToInt(o.y), Mathf.RoundToInt(o.z))); }
                    if (float.TryParse((string)camp.Attribute("radius"), NumberStyles.Float, CultureInfo.InvariantCulture, out float r)) CampRadius = r;
                    CampWorkshop.Load(camp);
                }
                foreach (XElement z in root.Elements("zone"))
                {
                    var zone = new RaidZone
                    {
                        Name = (string)z.Attribute("name") ?? "Zone",
                        Center = P((string)z.Attribute("at")),
                        Entry = P((string)z.Attribute("entry")),
                        Radius = float.Parse((string)z.Attribute("radius") ?? "80", CultureInfo.InvariantCulture),
                        Tier = int.Parse((string)z.Attribute("tier") ?? "1", CultureInfo.InvariantCulture),
                    };
                    foreach (XElement e in z.Elements("exfil")) zone.Exfils.Add(P((string)e.Attribute("at")));
                    Zones.Add(zone);
                }
            }
            catch (Exception e) { Log.Error("[Attrition] Extraction: could not read " + file + ": " + e.Message); }
        }

        public static void SaveNow() => Save();

        private static void Save()
        {
            if (file == null) return;
            var root = new XElement("extraction");
            if (HasCamp) root.Add(new XElement("camp", new XAttribute("at", V(Camp)), new XAttribute("radius", CampRadius.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("board", V(BoardAt.ToVector3())), new XAttribute("boardPlaced", BoardPlaced ? "true" : "false"),
                new XAttribute("tradersPlaced", TradersPlaced ? "true" : "false"), new XAttribute("byHand", hand ? "true" : "false"),
                new XAttribute("layout", hand ? layoutVersion : LayoutVersion),
                new XAttribute("compound", V(Compound.position)), new XAttribute("compoundSize", V(Compound.size)),
                new XAttribute("planned", CampPlanned ? "true" : "false"), new XAttribute("built", CampBuilt ? "true" : "false"),
                new XAttribute("buildYard", V(new Vector3(BuildArea.x, 0, BuildArea.y))), new XAttribute("buildYardSize", V(new Vector3(BuildArea.width, 0, BuildArea.height))),
                new XAttribute("walls", V(new Vector3(Walls.x, 0, Walls.y))), new XAttribute("wallsSize", V(new Vector3(Walls.width, 0, Walls.height))),
                new XAttribute("workshop", V(new Vector3(Workshop.x, 0, Workshop.y))), new XAttribute("workshopSize", V(new Vector3(Workshop.width, 0, Workshop.height))),
                new XAttribute("level", Level), new XAttribute("buildVersion", BuildVersion),
                new XAttribute("boardStyle", BoardStyle ?? "stand"), new XAttribute("boardTurn", BoardTurn),
                new XAttribute("boardPart", V(BoardPart.position)), new XAttribute("boardPartSize", V(BoardPart.size)),
                Pieces.Select(h => new XElement("piece", new XAttribute("trader", h.Trader), new XAttribute("prefab", h.Prefab), new XAttribute("at", V(h.At.ToVector3())),
                    new XAttribute("crop", V(new Vector3(h.Crop.x, 0, h.Crop.y))), new XAttribute("cropSize", V(new Vector3(h.Crop.width, 0, h.Crop.height))),
                    new XAttribute("yOffset", h.YOffset), new XAttribute("pasted", h.Pasted ? "true" : "false"))),
                OldBoards.Select(o => new XElement("oldBoard", new XAttribute("at", V(o.ToVector3())))), CampWorkshop.Save()));
            foreach (RaidZone z in Zones)
                root.Add(new XElement("zone", new XAttribute("name", z.Name), new XAttribute("at", V(z.Center)), new XAttribute("entry", V(z.Entry)),
                    new XAttribute("radius", z.Radius.ToString(CultureInfo.InvariantCulture)), new XAttribute("tier", z.Tier),
                    z.Exfils.Select(e => new XElement("exfil", new XAttribute("at", V(e))))));
            try { root.Save(file); } catch (Exception e) { Log.Error("[Attrition] Extraction: could not save: " + e.Message); }
            SendMap(null);
        }

        // ---------------------------------------------------------------- the map, to players

        public static void SendMap(ClientInfo to)
        {
            if (!On) return;
            var pkg = NetPackageManager.GetPackage<NetPackageAttritionRaidMap>().Setup();
            if (to != null) to.SendPackage(pkg);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(pkg, _onlyClientsAttachedToAnEntity: true);
        }

        // ---------------------------------------------------------------- chat: /raid, /ready

        public static ModEvents.EModEventResult OnChat(ref ModEvents.SChatMessageData d)
        {
            if (!On || string.IsNullOrEmpty(d.Message)) return ModEvents.EModEventResult.Continue;
            string m = d.Message.Trim();
            if (!m.StartsWith("/raid", StringComparison.OrdinalIgnoreCase) && !m.StartsWith("/ready", StringComparison.OrdinalIgnoreCase))
                return ModEvents.EModEventResult.Continue;
            World w = GameManager.Instance.World;
            if (w?.GetEntity(d.SenderEntityId) is EntityPlayer p) Command(w, p, m);
            return ModEvents.EModEventResult.StopHandlersAndVanilla;
        }

        public static void Command(World w, EntityPlayer p, string text)
        {
            string[] a = text.Trim().Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
            string cmd = a[0].ToLowerInvariant(), arg = a.Length > 1 ? a[1].Trim() : "";
            if (cmd == "/ready") { Ready(w, p); return; }
            if (arg == "") { List(w, p); return; }
            if (arg.Equals("cancel", StringComparison.OrdinalIgnoreCase)) { Cancel(w, p); return; }
            Pick(w, p, arg);
        }

        private static void List(World w, EntityPlayer p)
        {
            if (Zones.Count == 0) { Team.Chat(p, Loc("attritionRaidNoZones", "[ff8040]Raid board:[-] no zones yet. An admin adds them with atraid.")); return; }
            var lines = new List<string> { Loc("attritionRaidBoard", "[ffd060]Raid board[-] (type /raid number to pick one):") };
            for (int i = 0; i < Zones.Count; i++)
            {
                RaidZone z = Zones[i];
                string state = Raids.Any(r => r.Zone == z) ? Loc("attritionRaidTaken", "in use") : Loc("attritionRaidFree", "free");
                double cd = Cooldown(w, new[] { Registry.PlayerId(p) }, z);
                if (cd > 0) state = string.Format(Loc("attritionRaidCooling", "you can go back in {0} min"), Mathf.CeilToInt((float)cd / 60f));
                lines.Add($"{i + 1}. {z.Name} {z.Stars} - {z.Exfils.Count} exfil - {state}");
            }
            foreach (string l in lines) Team.Chat(p, l);
        }

        /// <summary>A reply to something a player did at the board: shown in its window, and in chat.</summary>
        public static readonly Dictionary<int, (string text, float at)> Notes = new Dictionary<int, (string, float)>();
        private static void Say(EntityPlayer p, string text)
        {
            Notes[p.entityId] = (text, Time.time);
            Team.Chat(p, text);
            RaidBoardNet.Push(p);
        }

        public static List<EntityPlayer> PartyOf(EntityPlayer p) =>
            p.Party != null && p.Party.MemberList.Count > 0 ? p.Party.MemberList.Where(q => q != null).ToList() : new List<EntityPlayer> { p };

        public static double Cooldown(World w, IEnumerable<string> pids, RaidZone z)
        {
            double now = Time.time, most = 0;
            foreach (string pid in pids)
                if (cooldown.TryGetValue(z.Name + "|" + pid, out double until) && until > now) most = Math.Max(most, until - now);
            return most;
        }

        public static void Pick(World w, EntityPlayer p, string which)
        {
            RaidZone z = Named(which);
            if (z == null) { Say(p, Loc("attritionRaidNoSuch", "[ff8040]Raid board:[-] pick a zone first.")); return; }
            if (!InCamp(p.position)) { Say(p, Loc("attritionRaidFromCamp", "[ff8040]Raid board:[-] raids start from camp.")); return; }
            List<EntityPlayer> party = PartyOf(p);
            foreach (EntityPlayer q in party)
            {
                if (RaidOf(Registry.PlayerId(q)) != null) { Say(p, string.Format(Loc("attritionRaidBusy", "[ff8040]Raid board:[-] {0} is already in a raid."), q.EntityName)); return; }
                if (lost.Contains(Registry.PlayerId(q)) || Bodies.ContainsKey(Registry.PlayerId(q))) { Say(p, string.Format(Loc("attritionRaidBusy", "[ff8040]Raid board:[-] {0} is already in a raid."), q.EntityName)); return; }
            }
            if (Raids.Any(r => r.Zone == z)) { Say(p, string.Format(Loc("attritionRaidZoneTaken", "[ff8040]Raid board:[-] another party is in {0}."), z.Name)); return; }
            double cd = Cooldown(w, party.Select(Registry.PlayerId), z);
            if (cd > 0) { Say(p, string.Format(Loc("attritionRaidCooldown", "[ff8040]Raid board:[-] your party was just in {0}. Back in {1} min."), z.Name, Mathf.CeilToInt((float)cd / 60f))); return; }

            var raid = new Raid { Zone = z };
            foreach (EntityPlayer q in party) raid.Members.Add(new Member { Pid = Registry.PlayerId(q), Id = q.entityId, Name = q.EntityName, Ready = q == p });
            Raids.Add(raid);
            Log.Out($"[Attrition] Raid: {p.EntityName} picked {z.Name} for {string.Join(", ", raid.Members.Select(m => m.Name))}");
            if (party.Count == 1) { StartCountdown(w, raid); return; }
            Team.Chat(party, string.Format(Loc("attritionRaidPicked", "[ffd060]Raid:[-] {0} picked {1} {2}. Press Ready at the raid board when you're set."), p.EntityName, z.Name, z.Stars));
        }

        public static void Ready(World w, EntityPlayer p)
        {
            Raid r = RaidOf(Registry.PlayerId(p));
            if (r == null || r.Ph != Phase.Gathering) { Say(p, Loc("attritionRaidNothing", "[ff8040]Raid board:[-] no raid is waiting for you. Pick a zone first.")); return; }
            if (!InCamp(p.position)) { Say(p, Loc("attritionRaidFromCamp", "[ff8040]Raid board:[-] raids start from camp.")); return; }
            MemberOf(r, Registry.PlayerId(p)).Ready = true;
            var waiting = r.Members.Where(m => !m.Ready).Select(m => m.Name).ToList();
            if (waiting.Count == 0) { StartCountdown(w, r); return; }
            Team.Chat(Players(w, r), string.Format(Loc("attritionRaidWaiting", "[ffd060]Raid:[-] {0} is ready. Waiting for {1}."), p.EntityName, string.Join(", ", waiting)));
        }

        public static void Cancel(World w, EntityPlayer p)
        {
            Raid r = RaidOf(Registry.PlayerId(p));
            if (r == null || r.Ph == Phase.Loading || r.Ph == Phase.Running) { Say(p, Loc("attritionRaidCantCancel", "[ff8040]Raid board:[-] nothing to cancel.")); return; }
            Team.Chat(Players(w, r), string.Format(Loc("attritionRaidCancelled", "[ffd060]Raid:[-] {0} called it off."), p.EntityName));
            Raids.Remove(r);
        }

        private static void StartCountdown(World w, Raid r)
        {
            r.Ph = Phase.Countdown; r.T = Settings.RaidCountdown; r.Said = -1;
            Team.Chat(Players(w, r), string.Format(Loc("attritionRaidGo", "[ffd060]Raid:[-] everyone's ready. Dropping into {0} in {1} seconds. Stay in camp."), r.Zone.Name, Mathf.RoundToInt(r.T)));
        }

        // ---------------------------------------------------------------- the server's clock

        public static void Tick(World w, float dt)
        {
            if (!On) return;
            for (int i = later.Count - 1; i >= 0; i--)
                if (Time.time >= later[i].at) { var (_, id, act) = later[i]; later.RemoveAt(i); if (w.GetEntity(id) is EntityPlayer lp) act(lp); }

            sweep += dt;
            if (sweep >= 0.5f) { sweep = 0f; ClearCamp(w); }
            RaidBoardNet.Tick(w, dt);
            sealCheck += dt;
            if (sealCheck >= 1f) { sealCheck = 0f; KeepIn(w); }
            boardCheck += dt;
            if (boardCheck >= 2f) { boardCheck = 0f; PlaceBoard(w); }

            tick += dt;
            if (tick < 0.25f) return;
            float step = tick; tick = 0f;
            foreach (Raid r in Raids.ToList()) Step(w, r, step);
            CampWorkshop.ServerTick(w, step);
            exfilCheck += step;
            if (exfilCheck >= 3f)
            {
                exfilCheck = 0f;
                foreach (RaidZone z in Raids.Where(r => r.Obs != null || r.Members.Any(m => m.S == State.In)).Select(r => r.Zone).Distinct().ToList()) RaidLayout.MarkExfils(w, z);
            }
            foreach (Body b in Bodies.Values.ToList()) Watch(w, b);
            foreach (var kv in walking.ToList())
            {
                var p = w.GetEntity(kv.Value) as EntityPlayer;
                if (p == null || p.IsDead()) { walking.Remove(kv.Key); continue; }
                if (InCamp(p.position)) { walking.Remove(kv.Key); Team.Chat(p, Loc("attritionRaidHome", "[60ff60]Home.[-] You made it back alive.")); }
            }
        }

        /// <summary>The raid board goes up by itself once its spot is loaded (someone is near the camp).</summary>
        private static float sealCheck, exfilCheck;
        private static readonly HashSet<int> waitingForCamp = new HashSet<int>();

        /// <summary>Server: the camp has just been built: bring in everyone who was waiting for it.</summary>
        public static void CampReady(World w)
        {
            foreach (int id in waitingForCamp)
                if (w.GetEntity(id) is EntityPlayer p && !p.IsDead() && !InCamp(p.position)) later.Add((Time.time + 1f, id, q => Send(q, CampSpot(w), false)));
            waitingForCamp.Clear();
        }

        /// <summary>
        /// Sealed camp: the only way out is a raid. Anyone found outside the camp who isn't in a raid, on the way home
        /// from one, or a disconnected raider's body is put back in camp (not players flying or in god mode).
        /// </summary>
        private static void KeepIn(World w)
        {
            if (!Settings.Sealed || !HasCamp || !CampBuilt || Walls.width == 0) return;
            foreach (EntityPlayer p in w.Players.list)
            {
                if (p == null || p.IsDead() || !p.Spawned || p.IsGodMode.Value || p.IsFlyMode.Value || p.IsSpectator) continue;
                if (InCamp(p.position)) continue;
                string pid = Registry.PlayerId(p);
                if (RaidOf(pid) != null || walking.ContainsKey(pid) || lost.Contains(pid) || Bodies.ContainsKey(pid)) continue;
                if (later.Any(l => l.id == p.entityId)) continue;
                Team.Chat(p, Loc("attritionCampSealed", "[ff8040]Camp:[-] the only way out is a raid. Use the raid board."));
                later.Add((Time.time + 0.5f, p.entityId, q => Send(q, CampSpot(w), false)));
                Log.Out($"[Attrition] Extraction: {p.EntityName} was outside the sealed camp, sent back");
            }
        }

        private static int layoutVersion;
        private static bool hand; // an admin set the camp up by hand: don't redo it

        private static void PlaceBoard(World w)
        {
            if (!HasCamp || (BoardPlaced && CampBuilt && OldBoards.Count == 0)) return;
            bool before = BoardPlaced && CampBuilt;
            int olds = OldBoards.Count;
            if (!RaidLayout.FitOut(w)) return;
            if (!before || OldBoards.Count != olds) Save();
        }

        /// <summary>Nothing hostile and no animals inside camp: what spawns or wanders in is gone.</summary>
        private static void ClearCamp(World w)
        {
            if (!HasCamp) return;
            List<Entity> list = w.Entities.list;
            List<int> gone = null;
            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is EntityAlive e) || e is EntityPlayer || e.IsDead()) continue;
                if (!(e is EntityEnemy || e is EntityAnimal) || e.EntityClass?.entityClassName == StandIn) continue;
                if (!InCamp(e.position)) continue;
                (gone ?? (gone = new List<int>())).Add(e.entityId);
            }
            if (gone == null) return;
            foreach (int id in gone) w.RemoveEntity(id, EnumRemoveEntityReason.Despawned);
        }

        private static void Step(World w, Raid r, float dt)
        {
            switch (r.Ph)
            {
                case Phase.Gathering:
                    r.T += dt;
                    if (r.T > 180f) { Team.Chat(Players(w, r), Loc("attritionRaidTimeout", "[ffd060]Raid:[-] not everyone readied up in time. Called off.")); Raids.Remove(r); }
                    else if (r.Members.Any(m => Player(w, m) == null)) { Raids.Remove(r); Team.Chat(Players(w, r), Loc("attritionRaidLeft", "[ffd060]Raid:[-] someone left. Called off.")); }
                    return;
                case Phase.Countdown:
                    foreach (Member m in r.Members)
                    {
                        EntityPlayer p = Player(w, m);
                        if (p == null || p.IsDead() || !InCamp(p.position))
                        {
                            Team.Chat(Players(w, r), string.Format(Loc("attritionRaidLeftCamp", "[ffd060]Raid:[-] {0} isn't in camp. Called off."), m.Name));
                            Raids.Remove(r); return;
                        }
                    }
                    r.T -= dt;
                    int s = Mathf.CeilToInt(r.T);
                    if (s != r.Said && (s == 5 || s == 3 || s == 2 || s == 1)) { r.Said = s; Team.Chat(Players(w, r), $"[ffd060]{s}...[-]"); }
                    if (r.T <= 0f) { r.Ph = Phase.Loading; GameManager.Instance.StartCoroutine(DropIn(w, r)); }
                    return;
                case Phase.Loading:
                    r.T -= dt;
                    if (r.T < -120f)
                    {
                        Team.Chat(Players(w, r), string.Format(Loc("attritionRaidStuck", "[ff8040]Raid:[-] {0} couldn't be got ready. Called off; try again."), r.Zone.Name));
                        Log.Warning($"[Attrition] Raid: {r.Zone.Name} reset took too long; called off");
                        Raids.Remove(r);
                    }
                    return;
                case Phase.Running:
                    if (r.Obs != null && Time.time > r.ObsUntil) { w.m_ChunkManager.RemoveChunkObserver(r.Obs); r.Obs = null; }
                    foreach (Member m in r.Members) Follow(w, r, m, dt);
                    Clock(w, r, dt);
                    if (!r.Live) End(w, r);
                    return;
            }
        }

        // ---------------------------------------------------------------- the raid clock

        /// <summary>How long a raid in this zone lasts: shorter the harder the zone. 0 = no clock.</summary>
        public static float RaidSeconds(RaidZone z)
        {
            if (Settings.RaidTime <= 0f) return -1f;
            float min = Mathf.Max(10f, Settings.RaidTime - (Mathf.Clamp(z.Tier, 1, 5) - 1) * Settings.RaidTimeTier);
            return min * 60f;
        }

        private static readonly int[] warnAt = { 600, 300, 120, 60, 30, 10 };

        private static void Clock(World w, Raid r, float dt)
        {
            if (r.Left < 0f) return;
            float before = r.Left;
            r.Left -= dt;
            r.Synced += dt;
            if (r.Synced >= 30f) Clocks(w, r);
            var inside = r.Members.Where(m => m.S == State.In).Select(m => Player(w, m)).Where(p => p != null).ToList();
            foreach (int s in warnAt)
                if (before > s && r.Left <= s)
                    Team.Chat(inside, s >= 60
                        ? string.Format(Loc("attritionRaidClockMin", "[ff8040]Raid:[-] {0} minutes left. Get to an exfil."), s / 60)
                        : string.Format(Loc("attritionRaidClockSec", "[ff6060]Raid:[-] {0} seconds left!"), s));
            if (r.Total > 0f && before > r.Total / 2f && r.Left <= r.Total / 2f && r.Rules.Contains(ExfilRule.Early))
            {
                var nums = r.Rules.Select((x, i) => (x, i)).Where(t => t.x == ExfilRule.Early).Select(t => (t.i + 1).ToString());
                Team.Chat(inside, string.Format(Loc("attritionExfilEarlyShut", "[ff8040]Raid:[-] halfway. Exfil {0} has closed."), string.Join(", ", nums)));
                Clocks(w, r);
            }
            if (r.Left <= 0f) TimeUp(w, r);
        }

        public static void ResendClocks(World w, Raid r) => Clocks(w, r);

        /// <summary>Time's up: everyone still in the zone is missing in action. They die there, and their gear stays with the zone.</summary>
        private static void TimeUp(World w, Raid r)
        {
            r.Left = -1f;
            foreach (Member m in r.Members)
            {
                if (m.S == State.In)
                {
                    m.S = State.MIA;
                    EntityPlayer p = Player(w, m);
                    if (p != null && !p.IsDead())
                    {
                        Team.Chat(p, Loc("attritionRaidMIA", "[ff6060]Missing in action.[-] You didn't get out in time, and everything you carried is lost."));
                        p.DamageEntity(new DamageSource(EnumDamageSource.Internal, EnumDamageTypes.Suicide), 99999, false);
                    }
                }
                else if (m.S == State.Away)
                {
                    m.S = State.MIA;
                    if (Bodies.TryGetValue(m.Pid, out Body b))
                    {
                        if (w.GetEntity(b.BodyId) != null) w.RemoveEntity(b.BodyId, EnumRemoveEntityReason.Despawned);
                        if (b.Obs != null) w.m_ChunkManager.RemoveChunkObserver(b.Obs);
                        Bodies.Remove(m.Pid);
                    }
                    lost.Add(m.Pid);
                }
                else continue;
                RaidLoot.Lost(m.Pid);
                Team.Chat(Players(w, r).Where(q => q.entityId != m.Id), string.Format(Loc("attritionRaidMIAMate", "[ff6060]Raid:[-] {0} is missing in action."), m.Name));
                Log.Out($"[Attrition] Raid: {m.Name} missing in action in {r.Zone.Name}");
            }
            Clocks(w, r);
        }

        /// <summary>Server: every member's on-screen clock: time left while they're in the zone, none once they're out.</summary>
        private static void Clocks(World w, Raid r)
        {
            r.Synced = 0f;
            foreach (Member m in r.Members)
            {
                EntityPlayer p = Player(w, m);
                if (p == null) continue;
                bool on = m.S == State.In;
                if (!on) { RaidClock.Send(p, 0f, r.Zone.Name, null, null, null); continue; }
                var open = r.Rules.Select((x, i) => ExfilRules.IsOpen(r, i)).ToList();
                RaidClock.Send(p, r.Left > 0f ? r.Left : -1f, r.Zone.Name, r.Rules, open, r.HasSwitch && !r.Power ? (Vector3i?)r.Switch : null);
            }
        }

        private static void Follow(World w, Raid r, Member m, float dt)
        {
            if (m.S != State.In && m.S != State.Out) return;
            EntityPlayer p = Player(w, m);
            if (p == null) return; // disconnects are handled by OnDisconnected
            if (p.IsDead())
            {
                m.S = State.Dead;
                RaidLoot.Lost(m.Pid);
                RaidClock.Send(p, 0f, r.Zone.Name, null, null, null);
                Team.Chat(Players(w, r).Where(q => q != p), string.Format(Loc("attritionRaidDied", "[ff6060]Raid:[-] {0} died in {1}. Their gear is where they fell."), m.Name, r.Zone.Name));
                Log.Out($"[Attrition] Raid: {m.Name} died in {r.Zone.Name}");
                return;
            }
            if (m.S == State.Out)
            {
                if (InCamp(p.position)) { m.S = State.Home; Team.Chat(p, Loc("attritionRaidHome", "[60ff60]Home.[-] You made it back alive.")); Log.Out($"[Attrition] Raid: {m.Name} walked home"); }
                return;
            }

            // At a gate? It may ask something of you first (ExfilRules).
            int gate = -1;
            for (int gi = 0; gi < r.Zone.Exfils.Count && gate < 0; gi++) if (Flat(p.position - r.Zone.Exfils[gi]) <= 4f) gate = gi;
            bool atGate = gate >= 0;
            if (atGate)
            {
                if (m.Gate != gate) { m.Gate = gate; m.AtGate = 0f; m.Asked = false; m.Told = false; }
                string why = ExfilRules.Blocked(w, r, gate, m, p);
                if (why != null)
                {
                    if (!m.Told && why.Length > 0) { m.Told = true; Team.Chat(p, why); }
                    if (m.AtGate > 0f) Team.Chat(p, Loc("attritionExfilStopped", "[ff8040]Exfil:[-] it stopped. Hold on."));
                    m.AtGate = 0f;
                    return;
                }
                int before = Mathf.CeilToInt(Settings.ExfilSeconds - m.AtGate);
                if (m.AtGate == 0f) Team.Chat(p, string.Format(Loc("attritionExfilHold", "[60ff60]Exfil:[-] hold here for {0} seconds."), Mathf.RoundToInt(Settings.ExfilSeconds)));
                m.AtGate += dt;
                int after = Mathf.CeilToInt(Settings.ExfilSeconds - m.AtGate);
                if (after != before && after > 0 && after <= 3) Team.Chat(p, $"[60ff60]{after}...[-]");
                if (m.AtGate >= Settings.ExfilSeconds) Exfil(w, r, m, p);
                return;
            }
            if (m.AtGate > 0f) { m.AtGate = 0f; Team.Chat(p, Loc("attritionExfilLeft", "[ff8040]Exfil:[-] you left the gate.")); }
            if (m.Gate >= 0) { m.Gate = -1; m.Asked = false; m.Told = false; }

            // Off the edge?
            if (r.Zone.Has(p.position)) { m.Outside = 0f; return; }
            m.Outside += dt;
            if (Time.time - m.Warned > 3f)
            {
                m.Warned = Time.time;
                Team.Chat(p, Loc("attritionRaidEdge", "[ff6060]Turn back.[-] The only way out is an exfil gate."));
            }
            if (m.Outside > Settings.EdgeGrace && Settings.EdgeDamage > 0f)
            {
                int dmg = Mathf.Max(1, Mathf.RoundToInt(Settings.EdgeDamage * dt));
                p.DamageEntity(new DamageSource(EnumDamageSource.Internal, EnumDamageTypes.Radiation), dmg, false);
            }
        }

        private static void Exfil(World w, Raid r, Member m, EntityPlayer p)
        {
            m.AtGate = 0f;
            RaidClock.Send(p, 0f, r.Zone.Name, null, null, null);
            RaidLoot.Ask(p, 1);
            Log.Out($"[Attrition] Raid: {m.Name} reached an exfil gate in {r.Zone.Name}");
            if ((Settings.ExfilHome || Settings.Sealed) && HasCamp)
            {
                m.S = State.Home;
                Send(p, CampSpot(w), false);
                Team.Chat(p, Loc("attritionRaidHomeGate", "[60ff60]Extracted.[-] You're back in camp with what you carried."));
            }
            else
            {
                m.S = State.Out;
                Team.Chat(p, Loc("attritionRaidOut", "[60ff60]You're out.[-] Now make it back to camp alive."));
            }
            Team.Chat(Players(w, r).Where(q => q != p), string.Format(Loc("attritionRaidMateOut", "[60ff60]Raid:[-] {0} got out."), m.Name));
        }

        private static void End(World w, Raid r)
        {
            double until = Time.time + Settings.ZoneCooldown * CampBase.CooldownScale(); // the base's intel desk shortens it
            foreach (Member m in r.Members) { cooldown[r.Zone.Name + "|" + m.Pid] = until; if (m.S == State.Out) walking[m.Pid] = m.Id; }
            if (r.Obs != null) { w.m_ChunkManager.RemoveChunkObserver(r.Obs); r.Obs = null; }
            ExfilRules.Clear(w, r);
            Raids.Remove(r);
            Wipe(w, r.Zone);
            Log.Out($"[Attrition] Raid over in {r.Zone.Name}: {string.Join(", ", r.Members.Select(m => m.Name + " " + m.S))}");
        }

        // ---------------------------------------------------------------- reset and drop in

        private static HashSetLong ChunksOf(RaidZone z)
        {
            var set = new HashSetLong();
            int r = Mathf.CeilToInt(z.Radius);
            for (int x = (int)z.Center.x - r; x <= (int)z.Center.x + r + 15; x += 16)
                for (int zz = (int)z.Center.z - r; zz <= (int)z.Center.z + r + 15; zz += 16)
                    set.Add(WorldChunkCache.MakeChunkKey(World.toChunkXZ(x), World.toChunkXZ(zz)));
            return set;
        }

        /// <summary>
        /// The full reset: the game regenerates these chunks from the map (ground, trees, buildings, loot,
        /// sleepers) at its next save once nobody has them loaded. Until then the building reset at drop-in covers it.
        /// </summary>
        public static int Wipe(World w, RaidZone z)
        {
            if (!(w.ChunkCache.ChunkProvider is ChunkProviderGenerateWorld gen)) return 0;
            var all = ChunksOf(z);
            foreach (PrefabInstance pi in BuildingsOf(z)) foreach (long k in pi.GetOccupiedChunks()) all.Add(k);
            foreach (long k in all) gen.RequestChunkReset(k);
            return all.Count;
        }

        private static List<PrefabInstance> BuildingsOf(RaidZone z)
        {
            var pois = new List<PrefabInstance>();
            DynamicPrefabDecorator dec = GameManager.Instance.GetDynamicPrefabDecorator();
            if (dec == null) return pois;
            foreach (PrefabInstance pi in dec.allPrefabs)
            {
                Vector3 mid = pi.boundingBoxPosition.ToVector3() + pi.boundingBoxSize.ToVector3() * 0.5f;
                if (Flat(mid - z.Center) <= z.Radius) pois.Add(pi);
            }
            return pois;
        }

        /// <summary>
        /// Loads the zone and every building in it, clears what's lying about, puts the ground and buildings back
        /// as the map made them. The game's building reset fails on a building with a part not loaded, so every
        /// chunk is loaded first and a building that still isn't is left alone (and the ground under it too).
        /// </summary>
        public static IEnumerator Reset(World w, RaidZone z, Action<ChunkManager.ChunkObserver> done)
        {
            List<PrefabInstance> pois = BuildingsOf(z);
            HashSetLong ground = ChunksOf(z), all = new HashSetLong();
            foreach (long k in ground) all.Add(k);
            foreach (PrefabInstance pi in pois) foreach (long k in pi.GetOccupiedChunks()) all.Add(k);
            float far = 0f;
            foreach (long k in all)
            {
                Vector3 c = new Vector3(WorldChunkCache.extractX(k) * 16 + 8, 0f, WorldChunkCache.extractZ(k) * 16 + 8);
                far = Mathf.Max(far, Mathf.Max(Mathf.Abs(c.x - z.Center.x), Mathf.Abs(c.z - z.Center.z)));
            }
            var obs = w.m_ChunkManager.AddChunkObserver(z.Center, false, Mathf.CeilToInt(far / 16f) + 1, -1);
            float waited = 0f;
            while (waited < 60f && all.Any(k => w.ChunkCache.GetChunkSync(k) == null)) { waited += 0.5f; yield return new WaitForSeconds(0.5f); }
            bool Loaded(long k) => w.ChunkCache.GetChunkSync(k) != null;

            var skipped = pois.Where(pi => !pi.GetOccupiedChunks().All(Loaded)).ToList();
            pois.RemoveAll(skipped.Contains);
            var keep = new HashSetLong(); // ground under a building that can't be reset stays as it is
            foreach (PrefabInstance pi in skipped) foreach (long k in pi.GetOccupiedChunks()) keep.Add(k);

            int removed = 0;
            foreach (Entity e in w.Entities.list.ToList())
            {
                if (e is EntityPlayer || !z.Has(e.position)) continue;
                if (e is EntityAlive a && a.EntityClass?.entityClassName == StandIn) continue;
                if (e is EntityEnemy || e is EntityAnimal || e is EntityItem || e is EntityBackpack || e is EntityLootContainer)
                { w.RemoveEntity(e.entityId, EnumRemoveEntityReason.Despawned); removed++; }
            }

            int rebuilt = 0;
            if (Settings.ResetTerrain)
            {
                var redo = new HashSetLong();
                foreach (long k in ground) if (Loaded(k) && !keep.Contains(k)) redo.Add(k);
                foreach (PrefabInstance pi in pois) foreach (long k in pi.GetOccupiedChunks()) if (!keep.Contains(k)) redo.Add(k);
                w.RebuildTerrain(redo, Vector3i.zero, Vector3i.zero, _bStopStabilityUpdate: false, _bRegenerateChunk: true, _bFillEmptyBlocks: true);
                w.m_ChunkManager.ResendChunksToClients(redo);
                rebuilt = redo.Count;
            }
            if (pois.Count > 0) yield return w.ResetPOIS(pois, QuestEventManager.manualResetTag, -1, null, null);
            Log.Out($"[Attrition] Raid: reset {z.Name}: ground {rebuilt} of {ground.Count} chunks, {pois.Count} buildings ({skipped.Count} not loaded, left alone), {removed} things cleared, waited {waited:0} s");
            done?.Invoke(obs);
        }

        private static IEnumerator DropIn(World w, Raid r)
        {
            ChunkManager.ChunkObserver obs = null;
            yield return Reset(w, r.Zone, o => obs = o);
            if (!Raids.Contains(r)) { if (obs != null) w.m_ChunkManager.RemoveChunkObserver(obs); yield break; }
            RaidLayout.MarkExfils(w, r.Zone);
            ExfilRules.Roll(w, r);
            r.Obs = obs; r.ObsUntil = Time.time + 30f;
            Vector3 entry = ClearOfBuildings(w, r.Zone, r.Zone.Entry == Vector3.zero ? r.Zone.Center : r.Zone.Entry);
            r.DroppedAt = Time.time;
            int i = 0;
            foreach (Member m in r.Members)
            {
                EntityPlayer p = Player(w, m);
                if (p == null) { m.S = State.Dead; continue; }
                m.S = State.In;
                CampBase.DroppedIn(p, m.Pid);
                RaidLoot.Ask(p, 0);
                float ang = i++ * 1.3f;
                Vector3 at = entry + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * (i == 1 ? 0f : 2f);
                Send(p, at, true);
            }
            r.Ph = Phase.Running;
            r.Left = RaidSeconds(r.Zone);
            r.Total = Mathf.Max(0f, r.Left);
            Clocks(w, r);
            Team.Chat(Players(w, r), string.Format(Loc("attritionRaidIn", "[ffd060]{0}[-] {1}. Find what you came for, then get to an exfil gate."), r.Zone.Name, r.Zone.Stars));
            int pouch = RaidLoot.PouchSlots();
            Team.Chat(Players(w, r), pouch == 1 ? Loc("attritionRaidPouch1", "[ffd060]Secure pouch:[-] the last slot of your toolbelt (the 0 key) is kept if you die.")
                : string.Format(Loc("attritionRaidPouchN", "[ffd060]Secure pouch:[-] the last {0} slots of your toolbelt are kept if you die."), pouch));
            if (r.Left > 0f) Team.Chat(Players(w, r), string.Format(Loc("attritionRaidClockStart", "[ffd060]Raid:[-] you have {0} minutes. Anyone still in the zone when time runs out is missing in action and loses everything."), Mathf.RoundToInt(r.Left / 60f)));
            Log.Out($"[Attrition] Raid: {string.Join(", ", r.Members.Select(m => m.Name))} dropped into {r.Zone.Name}");
        }

        /// <summary>
        /// Street zombies a raider may have about them (Streets): none for DropGrace seconds after the drop, then
        /// RaidZombies plus RaidZombiesTier a tier. -1 for anyone not in a running raid (no limit).
        /// </summary>
        public static int StreetLimit(EntityPlayer p)
        {
            if (!On || p == null) return -1;
            Raid r = RaidOf(Registry.PlayerId(p));
            if (r == null || r.Ph != Phase.Running) return -1;
            Member m = MemberOf(r, Registry.PlayerId(p));
            if (m == null || m.S != State.In) return -1;
            if (r.DroppedAt >= 0f && Time.time - r.DroppedAt < Settings.DropGrace) return 0;
            return Settings.RaidZombies + Settings.RaidZombiesTier * (Mathf.Clamp(r.Zone.Tier, 1, 5) - 1);
        }

        public const float CrowdReach = 160f; // a raider's crowd: open-world zombies this near (an 80 m spawn area's far corner can be 170 m from them)
        private static readonly Dictionary<int, (float at, int n)> crowd = new Dictionary<int, (float, int)>();

        /// <summary>Open-world zombies (the game's and Streets', not a building's sleepers) alive within CrowdReach of a player; counted once a second.</summary>
        private static int Crowd(World w, EntityPlayer p)
        {
            if (crowd.TryGetValue(p.entityId, out var c) && Time.time - c.at < 1f) return c.n;
            int n = 0;
            float r2 = CrowdReach * CrowdReach;
            foreach (Entity e in w.Entities.list)
                if (e is EntityEnemy z && !z.IsDead() && z.GetSpawnerSource() == EnumSpawnerSource.Biome && (z.position - p.position).sqrMagnitude <= r2) n++;
            crowd[p.entityId] = (Time.time, n);
            return n;
        }

        /// <summary>
        /// True if no more open-world zombies should come out near this spot: a raider is within CrowdReach of it
        /// who already has their raid's share about them (StreetLimit), or who dropped in less than DropGrace ago.
        /// </summary>
        public static bool RaidFull(World w, Vector3 pos)
        {
            if (!On || Raids.Count == 0 || w == null) return false;
            float r2 = CrowdReach * CrowdReach;
            foreach (Raid r in Raids)
                foreach (Member m in r.Members)
                {
                    if (m.S != State.In || !(w.GetEntity(m.Id) is EntityPlayer p) || Flat(p.position - pos) * Flat(p.position - pos) > r2) continue;
                    int limit = StreetLimit(p);
                    if (limit >= 0 && Crowd(w, p) >= limit) return true;
                }
            return false;
        }

        /// <summary>
        /// The drop point moved, if need be, to where no building stands within DropClear metres (its sleepers
        /// wake as you land otherwise), keeping inside the zone and as near the planned spot as it can.
        /// </summary>
        private static Vector3 ClearOfBuildings(World w, RaidZone z, Vector3 entry)
        {
            if (Settings.DropClear <= 0f) return entry;
            var boxes = new List<Rect>();
            DynamicPrefabDecorator dec = GameManager.Instance.GetDynamicPrefabDecorator();
            if (dec == null) return entry;
            float near = z.Radius + 120f;
            foreach (PrefabInstance pi in dec.allPrefabs)
            {
                Vector3 mid = pi.boundingBoxPosition.ToVector3() + pi.boundingBoxSize.ToVector3() * 0.5f;
                if (Flat(mid - z.Center) > near) continue;
                boxes.Add(new Rect(pi.boundingBoxPosition.x, pi.boundingBoxPosition.z, pi.boundingBoxSize.x, pi.boundingBoxSize.z));
            }
            float Clear(Vector3 v)
            {
                float best = float.MaxValue;
                foreach (Rect b in boxes)
                {
                    float dx = Mathf.Max(b.xMin - v.x, 0f, v.x - b.xMax), dz = Mathf.Max(b.yMin - v.z, 0f, v.z - b.yMax);
                    best = Mathf.Min(best, Mathf.Sqrt(dx * dx + dz * dz));
                }
                return best;
            }
            if (Clear(entry) >= Settings.DropClear) return entry;
            // the nearest spot DropClear from every building; failing that (a packed district), the nearest a little way out of them all
            float least = Mathf.Min(8f, Settings.DropClear);
            Vector3 fallback = entry;
            float fallbackRad = -1f, fallbackClear = Clear(entry);
            for (float rad = 8f; rad <= 80f; rad += 8f)
                for (int a = 0; a < 16; a++)
                {
                    float ang = a * Mathf.PI / 8f;
                    Vector3 v = entry + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * rad;
                    if (!z.Has(v)) continue;
                    float c = Clear(v);
                    if (c >= Settings.DropClear) { Log.Out($"[Attrition] Raid: drop in {z.Name} moved {rad:0} m to land {c:0} m from any building"); return v; }
                    if (fallbackRad < 0f && c >= least || fallbackRad < 0f && fallbackClear < least && c > fallbackClear) { fallback = v; fallbackClear = c; if (c >= least) fallbackRad = rad; }
                }
            if (fallback != entry) Log.Out($"[Attrition] Raid: drop in {z.Name} moved {(fallback - entry).magnitude:0} m to land {fallbackClear:0} m from any building");
            return fallback;
        }

        private static Vector3 CampSpot(World w)
        {
            if (Walls.width > 0 && BoardPlaced) // in the plaza, in front of the raid board and clear of the structure it's in
            {
                float front = BoardPart.size.x > 0 ? BoardPart.zMin - 3f : BoardAt.z - 4f;
                return new Vector3(BoardAt.x + UnityEngine.Random.Range(-4f, 4f), 0f, Mathf.Min(front, BoardAt.z - 3f) - UnityEngine.Random.Range(0f, 3f));
            }
            Vector2 o = UnityEngine.Random.insideUnitCircle * Mathf.Min(8f, CampRadius * 0.2f);
            return Camp + new Vector3(o.x, 0f, o.y);
        }

        /// <summary>Moves a player to x, z: loads the spot first so the ground height is known.</summary>
        public static void Send(EntityPlayer p, Vector3 at, bool dropIn) => GameManager.Instance.StartCoroutine(SendWhenLoaded(p, at, dropIn));

        private static IEnumerator SendWhenLoaded(EntityPlayer p, Vector3 at, bool dropIn)
        {
            World w = GameManager.Instance.World;
            ChunkManager.ChunkObserver obs = null;
            long key = WorldChunkCache.MakeChunkKey(World.toChunkXZ((int)at.x), World.toChunkXZ((int)at.z));
            if (w.ChunkCache.GetChunkSync(key) == null)
            {
                obs = w.m_ChunkManager.AddChunkObserver(at, false, 1, -1);
                for (float t = 0f; t < 20f && w.ChunkCache.GetChunkSync(key) == null; t += 0.25f) yield return new WaitForSeconds(0.25f);
            }
            at.y = w.GetHeight((int)at.x, (int)at.z) + 1.5f;
            if (p != null && w.GetEntity(p.entityId) == p)
            {
                Move(p, at, dropIn);
                // The game can put a player down before the ground's collision is there, half inside it; lift them out.
                for (int i = 0; i < 4; i++)
                {
                    yield return new WaitForSeconds(1.5f);
                    if (p == null || w.GetEntity(p.entityId) != p || p.IsDead()) break;
                    Vector3i b = World.worldToBlockPos(p.position);
                    float ground = w.GetHeight(b.x, b.z) + 1f;
                    bool stuck = p.position.y < ground - 0.3f && !w.GetBlock(b).isair;
                    if (!stuck) continue;
                    Log.Out($"[Attrition] Extraction: {p.EntityName} was put down inside the ground at {p.position}; lifting them out");
                    Move(p, new Vector3(p.position.x, ground + 0.5f, p.position.z), false);
                }
            }
            if (obs != null) { yield return new WaitForSeconds(15f); w.m_ChunkManager.RemoveChunkObserver(obs); }
        }

        private static void Move(EntityPlayer p, Vector3 at, bool dropIn)
        {
            if (dropIn) p.Buffs.AddBuff(DropBuff);
            ClientInfo ci = SingletonMonoBehaviour<ConnectionManager>.Instance.Clients.ForEntityId(p.entityId);
            if (ci != null) ci.SendPackage(NetPackageManager.GetPackage<NetPackageTeleportPlayer>().Setup(at));
            else if (p is EntityPlayerLocal) p.Teleport(at);
            else p.SetPosition(at);
        }

        // ---------------------------------------------------------------- deaths, respawns, disconnects

        public static void OnSpawned(ref ModEvents.SPlayerSpawnedInWorldData d)
        {
            if (!On || !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            World w = GameManager.Instance.World;
            if (!(w?.GetEntity(d.EntityId) is EntityPlayer p)) return;
            if (d.ClientInfo != null) { SendMap(d.ClientInfo); CampWorkshop.Push(d.ClientInfo); }
            RaidLoot.Push(p);
            Spawned(w, p, d.RespawnType);
        }

        public static void Spawned(World w, EntityPlayer p, RespawnType how)
        {
            string pid = Registry.PlayerId(p);
            if (how == RespawnType.Died || how == RespawnType.NewGame || how == RespawnType.JoinMultiplayer)
            {
                if (HasCamp && (!InCamp(p.position) || InTraderBuilding(p.position))) // a bed in a trader's building is no place to wake: their doors may not open
                {
                    if (Walls.width > 0 && !CampBuilt) waitingForCamp.Add(p.entityId); // brought in once it's built
                    else later.Add((Time.time + 1f, p.entityId, q => Send(q, CampSpot(w), false)));
                }
                if (how != RespawnType.Died) later.Add((Time.time + 8f, p.entityId, q => Team.Chat(q, Loc("attritionRaidHelp", "[ffd060]Extraction mode:[-] camp is safe. Raids start at the raid board in camp."))));
                return;
            }
            if (how != RespawnType.EnterMultiplayer && how != RespawnType.LoadedGame) return;
            if (RaidOf(pid) == null && !lost.Contains(pid) && !Bodies.ContainsKey(pid))
                later.Add((Time.time + 8f, p.entityId, q => Team.Chat(q, Loc("attritionRaidHelp", "[ffd060]Extraction mode:[-] camp is safe. Raids start at the raid board in camp."))));

            if (lost.Remove(pid))
            {
                later.Add((Time.time + 3f, p.entityId, q =>
                {
                    Team.Chat(q, Loc("attritionAwayLost", "[ff6060]You didn't make it.[-] Your body was left in the zone too long, or the zombies found it."));
                    q.DamageEntity(new DamageSource(EnumDamageSource.Internal, EnumDamageTypes.Suicide), 99999, false);
                }));
                Log.Out($"[Attrition] Raid: {p.EntityName} came back to a lost body");
                return;
            }
            if (!Bodies.TryGetValue(pid, out Body b)) return;
            Bodies.Remove(pid);
            int hurt = 0;
            if (w.GetEntity(b.BodyId) is EntityAlive body) { hurt = Mathf.Max(0, b.Health - body.Health); w.RemoveEntity(b.BodyId, EnumRemoveEntityReason.Despawned); }
            if (b.Obs != null) w.m_ChunkManager.RemoveChunkObserver(b.Obs);
            Member m = MemberOf(b.Raid, pid);
            if (m != null) { m.Id = p.entityId; m.S = State.In; m.Outside = 0f; m.AtGate = 0f; }
            if (m != null && b.Raid != null) { Raid br = b.Raid; later.Add((Time.time + 2f, p.entityId, q => Clocks(w, br))); }
            if (hurt > 0) later.Add((Time.time + 3f, p.entityId, q => q.DamageEntity(new DamageSource(EnumDamageSource.Internal, EnumDamageTypes.Bashing), hurt, false)));
            later.Add((Time.time + 2f, p.entityId, q => Team.Chat(q, string.Format(Loc("attritionAwayBack", "[ffd060]You're back in {0}.[-] Your body took {1} damage while you were gone."), b.Raid?.Zone?.Name ?? "the zone", hurt))));
            Log.Out($"[Attrition] Raid: {p.EntityName} came back to their body ({hurt} damage)");
        }

        public static void OnDisconnected(ref ModEvents.SPlayerDisconnectedData d)
        {
            if (!On || d.GameShuttingDown || d.ClientInfo == null) return;
            World w = GameManager.Instance.World;
            if (w?.GetEntity(d.ClientInfo.entityId) is EntityPlayer p) LeftGame(w, p);
        }

        /// <summary>A raider logged out: in a zone, a body stays for zombies to find, for a while.</summary>
        public static void LeftGame(World w, EntityPlayer p)
        {
            string pid = Registry.PlayerId(p);
            Raid r = RaidOf(pid);
            Member m = MemberOf(r, pid);
            if (r == null || m == null) return;
            if (r.Ph != Phase.Running) { Raids.Remove(r); Team.Chat(Players(w, r).Where(q => q != p), Loc("attritionRaidLeft", "[ffd060]Raid:[-] someone left. Called off.")); return; }
            if (m.S != State.In || p.IsDead()) return;

            m.S = State.Away;
            var e = EntityFactory.CreateEntity(EntityClass.FromString(StandIn), p.position, new Vector3(0f, p.rotation.y, 0f)) as EntityAlive;
            if (e == null) { m.S = State.Dead; lost.Add(pid); return; }
            e.SetSpawnerSource(EnumSpawnerSource.StaticSpawner); // the game never despawns these: it waits for us
            w.SpawnEntityInWorld(e);
            e.Health = Mathf.Max(1, p.Health);
            e.SetEntityName(p.EntityName);
            var b = new Body { Pid = pid, BodyId = e.entityId, Until = Time.time + Settings.AwayGrace, Health = e.Health, Raid = r };
            b.Obs = w.m_ChunkManager.AddChunkObserver(p.position, false, 2, -1);
            Bodies[pid] = b;
            Team.Chat(Players(w, r).Where(q => q != p), string.Format(Loc("attritionAwayMates", "[ffd060]Raid:[-] {0} lost connection. Their body is still here: keep it safe."), m.Name));
            Log.Out($"[Attrition] Raid: {m.Name} disconnected in {r.Zone.Name}; body {e.entityId} with {e.Health} health for {Settings.AwayGrace:0} s");
        }

        private static void Watch(World w, Body b)
        {
            var body = w.GetEntity(b.BodyId) as EntityAlive;
            if (body != null && !body.IsDead() && !b.Set) { b.Set = true; body.Health = b.Health; } // its own stats load a tick late
            bool dead = body == null || body.IsDead();
            if (!dead && Time.time < b.Until) return;
            if (!dead) w.RemoveEntity(b.BodyId, EnumRemoveEntityReason.Despawned);
            if (b.Obs != null) w.m_ChunkManager.RemoveChunkObserver(b.Obs);
            Bodies.Remove(b.Pid);
            lost.Add(b.Pid);
            RaidLoot.Lost(b.Pid);
            Member m = MemberOf(b.Raid, b.Pid);
            if (m != null) m.S = State.Dead;
            if (b.Raid != null) Team.Chat(Players(w, b.Raid), string.Format(dead
                ? Loc("attritionAwayKilled", "[ff6060]Raid:[-] {0}'s body was torn apart.")
                : Loc("attritionAwayGone", "[ff6060]Raid:[-] {0} didn't come back in time."), m?.Name ?? "?"));
            Log.Out($"[Attrition] Raid: body of {m?.Name ?? b.Pid} {(dead ? "killed" : "timed out")}");
        }

        // ---------------------------------------------------------------- one save a raid (the player's own game)

        private static bool sentDownUsed;

        /// <summary>Downed asks: may this player go down? Once per raid; home gives it back.</summary>
        public static bool MayGoDown(EntityPlayer p) => !On || ZoneAt(p.position) == null || !sentDownUsed;
        public static void WentDown(EntityPlayer p) { if (On && ZoneAt(p.position) != null) sentDownUsed = true; }

        public static void OnUpdate(ref ModEvents.SGameUpdateData _d)
        {
            if (!On || !sentDownUsed) return;
            EntityPlayerLocal p = GameManager.Instance?.World?.GetPrimaryPlayer();
            if (p != null && (InCamp(p.position) || p.IsDead())) sentDownUsed = false;
        }

        // ---------------------------------------------------------------- status for atraid

        public static IEnumerable<string> Status(World w)
        {
            yield return $"Extraction {(On ? "on" : "off")}; camp {(HasCamp ? V(Camp) + " r" + CampRadius.ToString("0", CultureInfo.InvariantCulture) : "not set")}";
            for (int i = 0; i < Zones.Count; i++)
            {
                RaidZone z = Zones[i];
                yield return $"{i + 1}. {z.Name} {z.Stars} at {V(z.Center)} r{z.Radius:0}, entry {V(z.Entry)}, exfils {string.Join(" ", z.Exfils.Select(V))}";
            }
            foreach (Raid r in Raids)
                yield return $"raid {r.Zone.Name} {r.Ph}: {string.Join(", ", r.Members.Select(m => m.Name + " " + m.S + (m.Ready ? " ready" : "")))}";
            foreach (Body b in Bodies.Values)
                yield return $"body of {b.Pid}: entity {b.BodyId}, {Mathf.Max(0f, b.Until - Time.time):0} s left";
            foreach (string l in lost) yield return "lost: " + l;
        }

        // ---------------------------------------------------------------- admin

        public static string Admin(World w, List<string> a, Vector3? here)
        {
            if (a.Count == 0 || a[0] == "status") return string.Join("\n", Status(w));
            Vector3 At(int i)
            {
                if (a.Count > i + 1 && float.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) && float.TryParse(a[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                    return new Vector3(x, 0f, z);
                if (here.HasValue) return here.Value;
                throw new ArgumentException("give x z (no player position from the server console)");
            }
            RaidZone Zone(int i) => (a.Count > i ? Named(a[i]) : null) ?? throw new ArgumentException("no zone '" + (a.Count > i ? a[i] : "") + "'");
            switch (a[0])
            {
                case "camp":
                {
                    // camp | camp <radius> | camp <x> <z> | camp <x> <z> <radius>
                    bool xz = a.Count >= 3;
                    Vector3 at = xz ? At(1) : (here ?? throw new ArgumentException("give x z (no player position from the server console)"));
                    int ri = xz ? 3 : 1;
                    float rad = CampRadius;
                    if (a.Count > ri && float.TryParse(a[ri], NumberStyles.Float, CultureInfo.InvariantCulture, out float rr)) rad = Mathf.Max(30f, rr);
                    RaidZone hit = Zones.FirstOrDefault(q => Flat(q.Center - at) < q.Radius + rad);
                    if (hit != null) return $"the camp would overlap {hit.Name}: move it or make it smaller";
                    Camp = at; HasCamp = true; CampRadius = rad; hand = true;
                    Save(); return $"camp at {V(Camp)} radius {CampRadius:0}";
                }
                case "zone":
                {
                    // atraid zone <name> [x z] <radius> <tier>
                    // zone <name> <radius> [tier] | zone <name> <x> <z> <radius> [tier]
                    if (a.Count < 3) return "atraid zone <name> [x z] <radius> [tier]";
                    string name = a[1];
                    bool xz = a.Count >= 5;
                    Vector3 c = xz ? At(2) : (here ?? throw new ArgumentException("give x z (no player position from the server console)"));
                    int ri = xz ? 4 : 2;
                    float radius = float.Parse(a[ri], CultureInfo.InvariantCulture);
                    int tier = a.Count > ri + 1 ? int.Parse(a[ri + 1], CultureInfo.InvariantCulture) : 1;
                    if (HasCamp && Flat(c - Camp) < CampRadius + radius) return $"{name} would overlap the camp: move it or make it smaller";
                    RaidZone other = Zones.FirstOrDefault(q => !q.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && Flat(q.Center - c) < q.Radius + radius);
                    if (other != null) return $"{name} would overlap {other.Name}: move it or make it smaller";
                    RaidZone z = Zones.FirstOrDefault(q => q.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (z == null) { z = new RaidZone { Name = name }; Zones.Add(z); }
                    z.Center = c; z.Radius = Mathf.Max(20f, radius); z.Tier = Mathf.Clamp(tier, 1, 5);
                    if (z.Entry == Vector3.zero || !z.Has(z.Entry))
                    {
                        Vector3 toward = HasCamp ? (Camp - c) : Vector3.forward; toward.y = 0f;
                        z.Entry = c + toward.normalized * z.Radius * 0.75f;
                    }
                    Save(); return $"zone {z.Name} {z.Stars} at {V(z.Center)} r{z.Radius:0}, entry {V(z.Entry)}";
                }
                case "entry": { RaidZone z = Zone(1); z.Entry = At(2); Save(); return $"{z.Name} entry {V(z.Entry)}"; }
                case "exfil":
                {
                    RaidZone z = Zone(1);
                    if (a.Count > 2 && a[2] == "clear") z.Exfils.Clear(); else z.Exfils.Add(At(2));
                    Save(); return $"{z.Name} exfils: {string.Join(" ", z.Exfils.Select(V))}";
                }
                case "auto":
                {
                    int n = a.Count > 1 && int.TryParse(a[1], out int k) ? Mathf.Clamp(k, 1, 30) : Settings.RaidZones;
                    if (Raids.Count > 0) return "not while a raid is on";
                    string done = RaidLayout.Build(w, n);
                    hand = false;
                    Save();
                    return done + ". The raid board goes up once someone is near the camp.";
                }
                case "workshop": return CampWorkshop.Admin(w, a);
                case "boardstyle":
                {
                    if (a.Count < 2) return "atraid boardstyle <" + string.Join("|", RaidCamp.Styles.Keys) + "|any prefab name> [turns 0-3]. Now: " + BoardStyle + " turned " + BoardTurn;
                    if (Walls.width == 0 || !CampBuilt) return "only for a walled camp that's been built";
                    string style = a[1];
                    int turn = a.Count > 2 && int.TryParse(a[2], out int t) ? ((t % 4) + 4) % 4 : 0;
                    if (int.TryParse(a[1], out int only)) { style = BoardStyle; turn = ((only % 4) + 4) % 4; } // just a turn: same style
                    string done = RaidCamp.PlaceBoard(w, style, turn, Level);
                    Save();
                    return done;
                }
                case "board":
                {
                    Vector3 at = At(1);
                    var bp = new Vector3i(Mathf.FloorToInt(at.x), Mathf.FloorToInt(at.y), Mathf.FloorToInt(at.z));
                    if (at.y <= 0f) bp.y = w.GetHeight(bp.x, bp.z) + 1;
                    if (w.GetChunkFromWorldPos(bp) == null) return "that spot isn't loaded: stand there, or give x z near a player";
                    w.SetBlockRPC(bp, Block.GetBlockValue(BlockAttritionRaidBoard.Name));
                    if (BoardPlaced && BoardAt != bp) OldBoards.Add(BoardAt);
                    BoardAt = bp; BoardPlaced = true; hand = true; Save();
                    return $"raid board at {bp}" + (InCamp(bp.ToVector3()) ? "" : " (outside the camp: it only works in camp)");
                }
                case "wipe": { RaidZone z = Zone(1); return $"{z.Name}: {Wipe(w, z)} chunks will be regenerated once nobody is near (at the next save)"; }
                case "remove": { RaidZone z = Zone(1); Zones.Remove(z); Save(); return "removed " + z.Name; }
                case "reset": { RaidZone z = Zone(1); GameManager.Instance.StartCoroutine(Reset(w, z, o => GameManager.Instance.StartCoroutine(Drop(w, o)))); return "resetting " + z.Name; }
                default: return "atraid [status] | auto [zones] | camp [x z] [radius] | board [x z] | boardstyle <style> [turns] | zone <name> [x z] <radius> <tier> | entry <zone> [x z] | exfil <zone> [x z|clear] | remove <zone> | reset <zone> | wipe <zone>";
            }
        }

        private static IEnumerator Drop(World w, ChunkManager.ChunkObserver o)
        {
            yield return new WaitForSeconds(10f);
            if (o != null) w.m_ChunkManager.RemoveChunkObserver(o);
        }
    }

    // ---------------------------------------------------------------- patches

    /// <summary>No building in raid zones: blocks, crates, bedrolls, claims, vehicles.</summary>
    [HarmonyPatch(typeof(World), nameof(World.CanPlaceBlockAt))]
    public static class Patch_RaidNoBuild
    {
        public static void Postfix(Vector3i blockPos, ref bool __result)
        {
            if (__result && Extraction.On && (Extraction.ZoneAt(blockPos.ToVector3()) != null || !RaidCamp.MayBuild(blockPos))) __result = false;
        }
    }

    [HarmonyPatch(typeof(World), nameof(World.CanPlaceLandProtectionBlockAt))]
    public static class Patch_RaidNoClaim
    {
        public static void Postfix(Vector3i blockPos, ref bool __result)
        {
            if (__result && Extraction.On && (Extraction.ZoneAt(blockPos.ToVector3()) != null || !RaidCamp.MayBuild(blockPos))) __result = false;
        }
    }

    // ---------------------------------------------------------------- packets and command

    /// <summary>Server to players: the camp and the zones.</summary>
    [Preserve]
    public class NetPackageAttritionRaidMap : NetPackage
    {
        private bool hasCamp;
        private Vector3 camp;
        private float campRadius;
        private Vector3i boardAt;
        private bool boardPlaced, on;
        private RectInt yard;
        private RectInt walls;
        private int level;
        private readonly List<CampPiece> pieces = new List<CampPiece>();
        private readonly List<RaidZone> zones = new List<RaidZone>();

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionRaidMap Setup()
        {
            hasCamp = Extraction.HasCamp; camp = Extraction.Camp; campRadius = Extraction.CampRadius;
            boardAt = Extraction.BoardAt; boardPlaced = Extraction.BoardPlaced; on = Extraction.On;
            yard = Extraction.BuildArea; walls = Extraction.Walls; level = Extraction.Level; pieces.Clear(); pieces.AddRange(Extraction.Pieces);
            zones.Clear(); zones.AddRange(Extraction.Zones);
            return this;
        }

        private static void W(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        private static Vector3 R(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

        public override void read(PooledBinaryReader br)
        {
            on = br.ReadBoolean();
            hasCamp = br.ReadBoolean(); camp = R(br); campRadius = br.ReadSingle();
            boardPlaced = br.ReadBoolean(); boardAt = new Vector3i(br.ReadInt32(), br.ReadInt32(), br.ReadInt32());
            yard = new RectInt(br.ReadInt32(), br.ReadInt32(), br.ReadInt32(), br.ReadInt32());
            walls = new RectInt(br.ReadInt32(), br.ReadInt32(), br.ReadInt32(), br.ReadInt32());
            pieces.Clear();
            int hn = Mathf.Clamp(br.ReadInt32(), 0, 16);
            for (int i = 0; i < hn; i++) pieces.Add(new CampPiece { Trader = br.ReadString(), At = new Vector3i(br.ReadInt32(), br.ReadInt32(), br.ReadInt32()), Crop = new RectInt(0, 0, br.ReadInt32(), br.ReadInt32()), YOffset = br.ReadInt32() });
            zones.Clear();
            int n = br.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                var z = new RaidZone { Name = br.ReadString(), Center = R(br), Entry = R(br), Radius = br.ReadSingle(), Tier = br.ReadInt32() };
                int e = br.ReadInt32();
                for (int j = 0; j < e; j++) z.Exfils.Add(R(br));
                zones.Add(z);
            }
            level = br.ReadInt32();
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            BinaryWriter w = bw;
            w.Write(on);
            w.Write(hasCamp); W(w, camp); w.Write(campRadius);
            w.Write(boardPlaced); w.Write(boardAt.x); w.Write(boardAt.y); w.Write(boardAt.z);
            w.Write(yard.x); w.Write(yard.y); w.Write(yard.width); w.Write(yard.height);
            w.Write(walls.x); w.Write(walls.y); w.Write(walls.width); w.Write(walls.height);
            w.Write(pieces.Count);
            foreach (CampPiece h in pieces) { w.Write(h.Trader ?? ""); w.Write(h.At.x); w.Write(h.At.y); w.Write(h.At.z); w.Write(h.Crop.width); w.Write(h.Crop.height); w.Write(h.YOffset); }
            w.Write(zones.Count);
            foreach (RaidZone z in zones)
            {
                w.Write(z.Name ?? ""); W(w, z.Center); W(w, z.Entry); w.Write(z.Radius); w.Write(z.Tier);
                w.Write(z.Exfils.Count);
                foreach (Vector3 e in z.Exfils) W(w, e);
            }
            w.Write(level);
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            Extraction.FromServer(on);
            Extraction.HasCamp = hasCamp; Extraction.Camp = camp; Extraction.CampRadius = campRadius;
            Extraction.BoardAt = boardAt; Extraction.BoardPlaced = boardPlaced;
            Extraction.BuildArea = yard; Extraction.Walls = walls; Extraction.Level = level; Extraction.Pieces.Clear(); Extraction.Pieces.AddRange(pieces);
            Extraction.Zones.Clear(); Extraction.Zones.AddRange(zones);
            Log.Out($"[Attrition] Extraction map: camp {(hasCamp ? camp.ToString() : "none")}, {zones.Count} zones");
        }
    }

    /// <summary>Console: atraid. Sets the camp and zones; shows raids in progress.</summary>
    public class ConsoleCmdAtRaid : ConsoleCmdAbstract
    {
        public override string[] getCommands() => new[] { "atraid" };
        public override string getDescription() => "Attrition extraction: camp, zones, exfils and raids";
        public override string getHelp() => "atraid [status] | auto [zones] | camp [x z] [radius] | board [x z] | zone <name> [x z] <radius> <tier> | entry <zone> [x z] | exfil <zone> [x z|clear] | remove <zone> | reset <zone> | wipe <zone>\nWithout x z, uses where you stand.";

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            World w = GameManager.Instance.World;
            Vector3? here = null;
            if (_senderInfo.RemoteClientInfo != null && w.GetEntity(_senderInfo.RemoteClientInfo.entityId) is EntityPlayer rp) here = rp.position;
            else if (w.GetPrimaryPlayer() is EntityPlayerLocal lp) here = lp.position;
            try { foreach (string line in Extraction.Admin(w, _params, here).Split('\n')) SingletonMonoBehaviour<SdtdConsole>.Instance.Output(line); }
            catch (Exception e) { SingletonMonoBehaviour<SdtdConsole>.Instance.Output("atraid: " + e.Message); }
        }
    }
}
