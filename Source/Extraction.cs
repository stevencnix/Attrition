using System;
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
    /// Extraction mode. The group's own base is home: they build it in a land claim, with base modules (CampBase) in
    /// rooms they build round the modules' cores. The towns are districts by tier, listed on the district board (a block
    /// they craft). They go out on foot or by vehicle and come home with what they found; the world doesn't reset, and
    /// the blood moon hits the base. Server-authoritative except building (checked on the placing player's game from the
    /// districts the server sent) and the one save a trip (the player's own game).
    /// </summary>
    public static class Extraction
    {
        /// <summary>
        /// The server's settings decide: a joined player's own settings.xml doesn't matter. The server says so in the
        /// district map it sends on joining.
        /// </summary>
        public static bool On => IsServer ? Settings.Extraction : fromServer;
        private static bool IsServer => SingletonMonoBehaviour<ConnectionManager>.Instance == null || SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer;
        private static bool fromServer;
        private static string before;

        /// <summary>The rules the mode changes on every side (the respawn screen asks about deaths on the player's side).</summary>
        private static void Rules()
        {
            if (before == null) before = Settings.DeathMode;
            Settings.DeathMode = "practice"; // no revenants: what you carried stays where you fell
        }

        /// <summary>Client: the server's mode arrived with its district map.</summary>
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
            if (before != null) Settings.DeathMode = before;
            before = null;
            Clear();
        }

        public static readonly List<RaidZone> Zones = new List<RaidZone>();

        public static float Flat(Vector3 d) => new Vector2(d.x, d.z).magnitude;
        public static RaidZone ZoneAt(Vector3 p) { foreach (RaidZone z in Zones) if (z.Has(p)) return z; return null; }
        public static RaidZone Named(string n)
        {
            if (int.TryParse(n, out int i) && i >= 1 && i <= Zones.Count) return Zones[i - 1];
            return Zones.FirstOrDefault(z => string.Equals(z.Name, n, StringComparison.OrdinalIgnoreCase))
                ?? Zones.FirstOrDefault(z => z.Name.StartsWith(n, StringComparison.OrdinalIgnoreCase));
        }

        private static readonly List<(float at, int id, Action<EntityPlayer> act)> later = new List<(float, int, Action<EntityPlayer>)>();
        private static string file;
        private static bool laidOut;

        public static string Loc(string key, string fallback) => Attrition.Loc.Get(key, fallback);

        // ---------------------------------------------------------------- start, load, save

        public static void Clear()
        {
            Zones.Clear(); later.Clear(); laidOut = false;
            sentDownUsed = false;
            RaidLayout.Forget();
            CampWorkshop.Clear();
        }

        /// <summary>Server, at game start: the rules the mode needs, and the districts.</summary>
        public static void Begin(World w)
        {
            if (!On) return;
            Rules();
            if (!IsServer) return;
            GameStats.Set(EnumGameStats.PlayerKillingMode, (int)EnumPlayerKillingMode.NoKilling);
            GameStats.Set(EnumGameStats.DropOnDeath, 1); // everything
            // An older version turned the blood moon off and the world kept day 0 (never): it comes back on the next one due.
            if (AIDirectorBloodMoonComponent.BloodMoonFrequency > 0 && GameStats.GetInt(EnumGameStats.BloodMoonDay) < GameUtils.WorldTimeToDays(w.worldTime))
                try { w.aiDirector?.BloodMoonComponent?.CalcNextDay(); Log.Out("[Attrition] Extraction: the blood moon is back, next on day " + GameStats.GetInt(EnumGameStats.BloodMoonDay)); }
                catch (Exception e) { Log.Warning("[Attrition] Extraction: blood moon: " + e.Message); }
            file = Path.Combine(GameIO.GetSaveGameDir(), "Attrition_extraction.xml");
            Load();
            if (!laidOut)
            {
                Log.Out("[Attrition] Extraction: laying out the districts from the map: " + RaidLayout.Build(w, Settings.RaidZones));
                Save();
            }
            Log.Out($"[Attrition] Extraction mode: {Zones.Count} districts. PvP off, drop everything, no revenants; the base is yours to build and the blood moon comes for it.");
        }

        private static string V(Vector3 v) => string.Format(CultureInfo.InvariantCulture, "{0:0.#},{1:0.#},{2:0.#}", v.x, v.y, v.z);
        private static Vector3 P(string s)
        {
            string[] a = (s ?? "").Split(',');
            float F(int i) => a.Length > i && float.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0f;
            return new Vector3(F(0), F(1), F(2));
        }

        private const int LayoutVersion = 5; // 5: districts named from the middle of the map, no camp

        private static void Load()
        {
            Zones.Clear(); CampWorkshop.Clear(); laidOut = false;
            if (file == null || !File.Exists(file)) return;
            try
            {
                XElement root = XElement.Load(file);
                // the base's modules: saved under <base>, or in an older world under its camp
                CampWorkshop.Load(root.Element("base") ?? root.Element("camp")?.Element("workshop"));
                laidOut = ((int?)root.Attribute("layout") ?? 0) >= LayoutVersion || (string)root.Attribute("byHand") == "true";
                if (!laidOut) return; // an older world's districts were named from its camp: laid out again
                foreach (XElement z in root.Elements("zone"))
                {
                    Zones.Add(new RaidZone
                    {
                        Name = (string)z.Attribute("name") ?? "Zone",
                        Center = P((string)z.Attribute("at")),
                        Radius = float.Parse((string)z.Attribute("radius") ?? "80", CultureInfo.InvariantCulture),
                        Tier = int.Parse((string)z.Attribute("tier") ?? "1", CultureInfo.InvariantCulture),
                    });
                }
            }
            catch (Exception e) { Log.Error("[Attrition] Extraction: could not read " + file + ": " + e.Message); }
        }

        private static bool byHand;

        public static void SaveNow() => Save();

        private static void Save()
        {
            if (file == null) return;
            var root = new XElement("extraction", new XAttribute("layout", LayoutVersion), new XAttribute("byHand", byHand ? "true" : "false"), CampWorkshop.Save());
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

            tick += dt;
            if (tick < 0.25f) return;
            float step = tick; tick = 0f;
            CampWorkshop.ServerTick(w, step);
            bossCheck += step;
            if (bossCheck >= 60f) { bossCheck = 0f; if (CampBase.KnowBosses(Zones)) SendMap(null); } // a boss moved, died or the intel desk grew
        }

        private static float tick, bossCheck;

        // ---------------------------------------------------------------- joining

        public static void OnSpawned(ref ModEvents.SPlayerSpawnedInWorldData d)
        {
            if (!On || !SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            World w = GameManager.Instance.World;
            if (!(w?.GetEntity(d.EntityId) is EntityPlayer p)) return;
            if (d.ClientInfo != null) { SendMap(d.ClientInfo); CampWorkshop.Push(d.ClientInfo); }
            if (d.RespawnType == RespawnType.NewGame || d.RespawnType == RespawnType.JoinMultiplayer || d.RespawnType == RespawnType.EnterMultiplayer || d.RespawnType == RespawnType.LoadedGame)
                later.Add((Time.time + 8f, p.entityId, q => Team.Chat(q, Loc("attritionRaidHelp", "[ffd060]Extraction mode:[-] your base is home: build it in a land claim, and get it ready for the blood moon. Craft a district board to see the towns worth raiding."))));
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
            if (p != null && (CampBase.AtHome(p.position) || p.IsDead())) sentDownUsed = false;
        }

        // ---------------------------------------------------------------- status for atraid

        public static IEnumerable<string> Status(World w)
        {
            yield return $"Extraction {(On ? "on" : "off")}; {Zones.Count} districts" + (byHand ? " (set by hand)" : "") + $"; base claims: {CampBase.HomeClaims().Count}";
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
                case "zone":
                {
                    // zone <name> <radius> [tier] | zone <name> <x> <z> <radius> [tier]
                    if (a.Count < 3) return "atraid zone <name> [x z] <radius> [tier]";
                    string name = a[1];
                    bool xz = a.Count >= 5;
                    Vector3 c = xz ? At(2) : (here ?? throw new ArgumentException("give x z (no player position from the server console)"));
                    int ri = xz ? 4 : 2;
                    float radius = float.Parse(a[ri], CultureInfo.InvariantCulture);
                    int tier = a.Count > ri + 1 ? int.Parse(a[ri + 1], CultureInfo.InvariantCulture) : 1;
                    RaidZone other = Zones.FirstOrDefault(q => !q.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && Flat(q.Center - c) < q.Radius + radius);
                    if (other != null) return $"{name} would overlap {other.Name}: move it or make it smaller";
                    RaidZone z = Zones.FirstOrDefault(q => q.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (z == null) { z = new RaidZone { Name = name }; Zones.Add(z); }
                    z.Center = c; z.Radius = Mathf.Max(20f, radius); z.Tier = Mathf.Clamp(tier, 1, 5);
                    byHand = true; laidOut = true;
                    Save(); return $"district {z.Name} {z.Stars} at {V(z.Center)} r{z.Radius:0}";
                }
                case "auto":
                {
                    int n = a.Count > 1 && int.TryParse(a[1], out int k) ? Mathf.Clamp(k, 1, 30) : Settings.RaidZones;
                    string done = RaidLayout.Build(w, n);
                    byHand = false; laidOut = true;
                    Save();
                    return done;
                }
                case "base": case "workshop": return CampWorkshop.Admin(w, a);
                case "remove": { RaidZone z = Zone(1); Zones.Remove(z); byHand = true; Save(); return "removed " + z.Name; }
                default: return "atraid [status] | auto [districts] | zone <name> [x z] <radius> <tier> | remove <zone> | base [level <module> <n>]";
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
            if (__result && Extraction.On && Extraction.ZoneAt(blockPos.ToVector3()) != null) __result = false;
        }
    }

    [HarmonyPatch(typeof(World), nameof(World.CanPlaceLandProtectionBlockAt))]
    public static class Patch_RaidNoClaim
    {
        public static void Postfix(Vector3i blockPos, ref bool __result)
        {
            if (__result && Extraction.On && Extraction.ZoneAt(blockPos.ToVector3()) != null) __result = false;
        }
    }

    // ---------------------------------------------------------------- packets and command

    /// <summary>Server to players: the mode and the districts.</summary>
    [Preserve]
    public class NetPackageAttritionRaidMap : NetPackage
    {
        private bool on;
        private readonly List<RaidZone> zones = new List<RaidZone>();

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionRaidMap Setup()
        {
            on = Extraction.On;
            zones.Clear(); zones.AddRange(Extraction.Zones);
            return this;
        }

        private static void W(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        private static Vector3 R(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

        public override void read(PooledBinaryReader br)
        {
            on = br.ReadBoolean();
            zones.Clear();
            int n = Mathf.Clamp(br.ReadInt32(), 0, 64);
            for (int i = 0; i < n; i++)
                zones.Add(new RaidZone { Name = br.ReadString(), Center = R(br), Radius = br.ReadSingle(), Tier = br.ReadInt32(), Boss = br.ReadString() });
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            BinaryWriter w = bw;
            w.Write(on);
            w.Write(zones.Count);
            foreach (RaidZone z in zones) { w.Write(z.Name ?? ""); W(w, z.Center); w.Write(z.Radius); w.Write(z.Tier); w.Write(z.Boss ?? ""); }
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            Extraction.FromServer(on);
            Extraction.Zones.Clear(); Extraction.Zones.AddRange(zones);
            Log.Out($"[Attrition] Extraction map: {zones.Count} districts");
            RaidBoardView.Dirty = true;
        }
    }

    /// <summary>Console: atraid. Lays out the districts; shows the base.</summary>
    public class ConsoleCmdAtRaid : ConsoleCmdAbstract
    {
        public override string[] getCommands() => new[] { "atraid" };
        public override string getDescription() => "Attrition extraction: the districts and the base";
        public override string getHelp() => "atraid [status] | auto [districts] | zone <name> [x z] <radius> <tier> | remove <zone> | base [level <module> <n>]\nWithout x z, uses where you stand.";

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
