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
    /// <summary>A district worth raiding: a town on the map, with its tier. The server keeps them (atraid) and sends them to every player.</summary>
    public class RaidZone
    {
        public string Name = "";
        public Vector3 Center;
        public float Radius = 80f;
        public int Tier = 1;
        public string Boss = ""; // what the base's intel desk knows of a boss there ("" nothing, "?" one, else its name)

        public bool Has(Vector3 p) => Extraction.Flat(p - Center) <= Radius;
        public string Stars => "(tier " + Mathf.Clamp(Tier, 1, 5) + ")";
    }

    /// <summary>
    /// Extraction mode. A walled camp with no zombies, the traders and a base the group builds; the towns round it are
    /// districts by tier, listed on the district board. You go out to them on foot or by vehicle and come home with
    /// what you found: there's no teleport in or out, and the world doesn't reset. Server-authoritative except building
    /// (checked on the placing player's game from the districts the server sent) and the one save a trip (the player's own game).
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

        private static readonly List<(float at, int id, Action<EntityPlayer> act)> later = new List<(float, int, Action<EntityPlayer>)>();
        private static float sweep;
        private static string file;

        public static string Loc(string key, string fallback) => Attrition.Loc.Get(key, fallback);

        // ---------------------------------------------------------------- start, load, save

        public static void Clear()
        {
            Zones.Clear(); HasCamp = false; later.Clear(); ExfilCleanup.Spots.Clear();
            sentDownUsed = false;
            waitingForCamp.Clear();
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
            Log.Out($"[Attrition] Extraction mode: camp {(HasCamp ? Camp.ToString() : "not set")}, {Zones.Count} districts. PvP off, drop everything, no revenants, no blood moon.");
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
            Zones.Clear(); ExfilCleanup.Spots.Clear(); HasCamp = false; CampRadius = Settings.CampRadius; CampWorkshop.Clear();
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
                        Radius = float.Parse((string)z.Attribute("radius") ?? "80", CultureInfo.InvariantCulture),
                        Tier = int.Parse((string)z.Attribute("tier") ?? "1", CultureInfo.InvariantCulture),
                    };
                    Zones.Add(zone);
                    foreach (XElement e in z.Elements("exfil")) ExfilCleanup.Spots.Add(P((string)e.Attribute("at"))); // from before exfils were taken out
                }
                foreach (XElement e in root.Elements("oldExfil")) ExfilCleanup.Spots.Add(P((string)e.Attribute("at")));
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
            foreach (Vector3 e in ExfilCleanup.Spots) root.Add(new XElement("oldExfil", new XAttribute("at", V(e))));
            foreach (RaidZone z in Zones)
                root.Add(new XElement("zone", new XAttribute("name", z.Name), new XAttribute("at", V(z.Center)),
                    new XAttribute("radius", z.Radius.ToString(CultureInfo.InvariantCulture)), new XAttribute("tier", z.Tier)));
            try { root.Save(file); } catch (Exception e) { Log.Error("[Attrition] Extraction: could not save: " + e.Message); }
            SendMap(null);
        }

        // ---------------------------------------------------------------- the map, to players

        public static void SendMap(ClientInfo to)
        {
            if (!On) return;
            CampBase.KnowBosses(Zones);
            var pkg = NetPackageManager.GetPackage<NetPackageAttritionRaidMap>().Setup();
            if (to != null) to.SendPackage(pkg);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(pkg, _onlyClientsAttachedToAnEntity: true);
        }

        // ---------------------------------------------------------------- the server's clock

        public static void Tick(World w, float dt)
        {
            if (!On) return;
            for (int i = later.Count - 1; i >= 0; i--)
                if (Time.time >= later[i].at) { var (_, id, act) = later[i]; later.RemoveAt(i); if (w.GetEntity(id) is EntityPlayer lp) act(lp); }

            sweep += dt;
            if (sweep >= 0.5f) { sweep = 0f; ClearCamp(w); }
            boardCheck += dt;
            if (boardCheck >= 2f) { boardCheck = 0f; PlaceBoard(w); }

            tick += dt;
            if (tick < 0.25f) return;
            float step = tick; tick = 0f;
            CampWorkshop.ServerTick(w, step);
            ExfilCleanup.Tick(w, step);
            bossCheck += step;
            if (bossCheck >= 60f) { bossCheck = 0f; if (CampBase.KnowBosses(Zones)) SendMap(null); } // a boss moved, died or the intel desk grew
        }

        private static float tick, bossCheck;
        private static readonly HashSet<int> waitingForCamp = new HashSet<int>();

        /// <summary>Server: the camp has just been built: bring in everyone who was waiting for it.</summary>
        public static void CampReady(World w)
        {
            foreach (int id in waitingForCamp)
                if (w.GetEntity(id) is EntityPlayer p && !p.IsDead() && !InCamp(p.position)) later.Add((Time.time + 1f, id, q => Send(q, CampSpot(w))));
            waitingForCamp.Clear();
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
                if (!(e is EntityEnemy || e is EntityAnimal)) continue;
                if (!InCamp(e.position)) continue;
                (gone ?? (gone = new List<int>())).Add(e.entityId);
            }
            if (gone == null) return;
            foreach (int id in gone) w.RemoveEntity(id, EnumRemoveEntityReason.Despawned);
        }

        private static Vector3 CampSpot(World w)
        {
            if (Walls.width > 0 && BoardPlaced) // in the plaza, in front of the district board and clear of the structure it's in
            {
                float front = BoardPart.size.x > 0 ? BoardPart.zMin - 3f : BoardAt.z - 4f;
                return new Vector3(BoardAt.x + UnityEngine.Random.Range(-4f, 4f), 0f, Mathf.Min(front, BoardAt.z - 3f) - UnityEngine.Random.Range(0f, 3f));
            }
            Vector2 o = UnityEngine.Random.insideUnitCircle * Mathf.Min(8f, CampRadius * 0.2f);
            return Camp + new Vector3(o.x, 0f, o.y);
        }

        /// <summary>Moves a player to x, z: loads the spot first so the ground height is known.</summary>
        public static void Send(EntityPlayer p, Vector3 at) => GameManager.Instance.StartCoroutine(SendWhenLoaded(p, at));

        private static IEnumerator SendWhenLoaded(EntityPlayer p, Vector3 at)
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
                Move(p, at);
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
                    Move(p, new Vector3(p.position.x, ground + 0.5f, p.position.z));
                }
            }
            if (obs != null) { yield return new WaitForSeconds(15f); w.m_ChunkManager.RemoveChunkObserver(obs); }
        }

        private static void Move(EntityPlayer p, Vector3 at)
        {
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
            Spawned(w, p, d.RespawnType);
        }

        public static void Spawned(World w, EntityPlayer p, RespawnType how)
        {
            if (how == RespawnType.Died || how == RespawnType.NewGame || how == RespawnType.JoinMultiplayer)
            {
                if (HasCamp && (!InCamp(p.position) || InTraderBuilding(p.position))) // a bed in a trader's building is no place to wake: their doors may not open
                {
                    if (Walls.width > 0 && !CampBuilt) waitingForCamp.Add(p.entityId); // brought in once it's built
                    else later.Add((Time.time + 1f, p.entityId, q => Send(q, CampSpot(w))));
                }
                if (how != RespawnType.Died) later.Add((Time.time + 8f, p.entityId, q => Team.Chat(q, Loc("attritionRaidHelp", "[ffd060]Extraction mode:[-] camp is safe. The district board in camp shows the towns worth raiding."))));
                return;
            }
            if (how == RespawnType.EnterMultiplayer || how == RespawnType.LoadedGame)
                later.Add((Time.time + 8f, p.entityId, q => Team.Chat(q, Loc("attritionRaidHelp", "[ffd060]Extraction mode:[-] camp is safe. The district board in camp shows the towns worth raiding."))));
        }

        // ---------------------------------------------------------------- one save a trip out (the player's own game)

        private static bool sentDownUsed;

        /// <summary>Downed asks: may this player go down? Once per trip into a district; home gives it back.</summary>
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
                yield return $"{i + 1}. {z.Name} {z.Stars} at {V(z.Center)} r{z.Radius:0}" + (z.Boss != "" ? ", boss " + z.Boss : "");
            }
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
                    Save(); return $"district {z.Name} {z.Stars} at {V(z.Center)} r{z.Radius:0}";
                }
                case "auto":
                {
                    int n = a.Count > 1 && int.TryParse(a[1], out int k) ? Mathf.Clamp(k, 1, 30) : Settings.RaidZones;
                    string done = RaidLayout.Build(w, n);
                    hand = false;
                    Save();
                    return done + ". The district board goes up once someone is near the camp.";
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
                    return $"district board at {bp}" + (InCamp(bp.ToVector3()) ? "" : " (outside the camp)");
                }
                case "remove": { RaidZone z = Zone(1); Zones.Remove(z); Save(); return "removed " + z.Name; }
                default: return "atraid [status] | auto [districts] | camp [x z] [radius] | board [x z] | boardstyle <style> [turns] | zone <name> [x z] <radius> <tier> | remove <zone>";
            }
        }
    }

    // ---------------------------------------------------------------- patches

    /// <summary>No building in the districts: blocks, crates, bedrolls, claims, vehicles.</summary>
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
                zones.Add(new RaidZone { Name = br.ReadString(), Center = R(br), Radius = br.ReadSingle(), Tier = br.ReadInt32(), Boss = br.ReadString() });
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
                w.Write(z.Name ?? ""); W(w, z.Center); w.Write(z.Radius); w.Write(z.Tier); w.Write(z.Boss ?? "");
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
            Log.Out($"[Attrition] Extraction map: camp {(hasCamp ? camp.ToString() : "none")}, {zones.Count} districts");
            RaidBoardView.Dirty = true;
        }
    }

    /// <summary>Console: atraid. Sets the camp and zones; shows raids in progress.</summary>
    public class ConsoleCmdAtRaid : ConsoleCmdAbstract
    {
        public override string[] getCommands() => new[] { "atraid" };
        public override string getDescription() => "Attrition extraction: the camp and the districts";
        public override string getHelp() => "atraid [status] | auto [districts] | camp [x z] [radius] | board [x z] | boardstyle <style> [turns] | zone <name> [x z] <radius> <tier> | remove <zone>\nWithout x z, uses where you stand.";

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
