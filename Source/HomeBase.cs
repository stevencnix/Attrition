using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEngine;
using UnityEngine.Scripting;

namespace Attrition
{
    /// <summary>A town on the town board: one of the map's biggest towns, with its tier. The server keeps them (attowns) and sends them to every player.</summary>
    public class RaidZone
    {
        public string Name = "";
        public Vector3 Center;
        public float Radius = 80f;
        public int Tier = 1;
        public string Boss = ""; // what the base's intel desk knows of a boss there ("" nothing, "?" one, else its name)

        public bool Has(Vector3 p) => HomeBase.Flat(p - Center) <= Radius;
        public string Stars => "(tier " + Mathf.Clamp(Tier, 1, 5) + ")";
    }

    /// <summary>
    /// The group's base and the town board. The base is theirs to build in a land claim, with base modules (CampBase)
    /// in rooms they build round the modules' cores. The board (a block they craft) lists the map's biggest towns by
    /// tier, and with an intel desk which of them a boss holds. Server-authoritative: the server keeps the towns and the
    /// modules and sends them to every player.
    /// </summary>
    public static class HomeBase
    {
        private static bool IsServer => SingletonMonoBehaviour<ConnectionManager>.Instance == null || SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer;

        /// <summary>Leaving a world: forget its towns and base.</summary>
        public static void OnWorldShuttingDown(ref ModEvents.SWorldShuttingDownData _d) => Clear();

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
            RaidLayout.Forget();
            CampWorkshop.Clear();
        }

        /// <summary>Server, at game start: the towns and the base.</summary>
        public static void Begin(World w)
        {
            if (!IsServer) return;
            // An older version turned the blood moon off and the world kept day 0 (never): it comes back on the next one due.
            if (AIDirectorBloodMoonComponent.BloodMoonFrequency > 0 && GameStats.GetInt(EnumGameStats.BloodMoonDay) < GameUtils.WorldTimeToDays(w.worldTime))
                try { w.aiDirector?.BloodMoonComponent?.CalcNextDay(); Log.Out("[Attrition] Base: the blood moon is back, next on day " + GameStats.GetInt(EnumGameStats.BloodMoonDay)); }
                catch (Exception e) { Log.Warning("[Attrition] Base: blood moon: " + e.Message); }
            string dir = GameIO.GetSaveGameDir();
            file = Path.Combine(dir, "Attrition_base.xml");
            string old = Path.Combine(dir, "Attrition_extraction.xml"); // what it was called before
            if (!File.Exists(file) && File.Exists(old)) try { File.Move(old, file); } catch (Exception e) { Log.Warning("[Attrition] Base: " + e.Message); }
            Load();
            if (!laidOut)
            {
                Log.Out("[Attrition] Base: the town board's towns, from the map: " + RaidLayout.Build(w, Settings.BoardTowns));
                Save();
            }
            Log.Out($"[Attrition] Base: {Zones.Count} towns on the board");
        }

        private static string V(Vector3 v) => string.Format(CultureInfo.InvariantCulture, "{0:0.#},{1:0.#},{2:0.#}", v.x, v.y, v.z);
        private static Vector3 P(string s)
        {
            string[] a = (s ?? "").Split(',');
            float F(int i) => a.Length > i && float.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0f;
            return new Vector3(F(0), F(1), F(2));
        }

        private const int LayoutVersion = 5; // 5: towns named from the middle of the map, no camp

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
                if (!laidOut) return; // an older world's towns were named from its camp: laid out again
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
            catch (Exception e) { Log.Error("[Attrition] Base: could not read " + file + ": " + e.Message); }
        }

        private static bool byHand;

        public static void SaveNow() => Save();

        private static void Save()
        {
            if (file == null) return;
            var root = new XElement("base", new XAttribute("layout", LayoutVersion), new XAttribute("byHand", byHand ? "true" : "false"), CampWorkshop.Save());
            foreach (RaidZone z in Zones)
                root.Add(new XElement("zone", new XAttribute("name", z.Name), new XAttribute("at", V(z.Center)),
                    new XAttribute("radius", z.Radius.ToString(CultureInfo.InvariantCulture)), new XAttribute("tier", z.Tier)));
            try { root.Save(file); } catch (Exception e) { Log.Error("[Attrition] Base: could not save: " + e.Message); }
            SendMap(null);
        }

        // ---------------------------------------------------------------- the map, to players

        public static void SendMap(ClientInfo to)
        {
            CampBase.KnowBosses(Zones);
            var pkg = NetPackageManager.GetPackage<NetPackageAttritionRaidMap>().Setup();
            if (to != null) to.SendPackage(pkg);
            else SingletonMonoBehaviour<ConnectionManager>.Instance.SendPackage(pkg, _onlyClientsAttachedToAnEntity: true);
        }

        // ---------------------------------------------------------------- the server's clock

        public static void Tick(World w, float dt)
        {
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
            if (!IsServer) return;
            World w = GameManager.Instance.World;
            if (!(w?.GetEntity(d.EntityId) is EntityPlayer p)) return;
            if (d.ClientInfo != null) { SendMap(d.ClientInfo); CampWorkshop.Push(d.ClientInfo); }
            if (d.RespawnType == RespawnType.NewGame)
                later.Add((Time.time + 8f, p.entityId, q => Team.Chat(q, Loc("attritionBaseHelp", "[ffd060]Your base:[-] build it in a land claim. Base modules (med station, rest area, workshop, intel desk, secure case) and a town board are in your crafting menu."))));
        }

        // ---------------------------------------------------------------- status for attowns

        public static IEnumerable<string> Status(World w)
        {
            yield return $"{Zones.Count} towns on the board" + (byHand ? " (set by hand)" : "") + $"; base claims: {CampBase.HomeClaims().Count}";
            for (int i = 0; i < Zones.Count; i++)
            {
                RaidZone z = Zones[i];
                yield return $"{i + 1}. {z.Name} {z.Stars} at {V(z.Center)} r{z.Radius:0}" + (z.Boss != "" ? ", boss " + z.Boss : "");
            }
        }

        // ---------------------------------------------------------------- admin

        public const string Help = "attowns [status] | auto [towns] | town <name> [x z] <radius> <tier> | remove <town> | base [level <module> <n>]";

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
            RaidZone Zone(int i) => (a.Count > i ? Named(a[i]) : null) ?? throw new ArgumentException("no town '" + (a.Count > i ? a[i] : "") + "'");
            switch (a[0])
            {
                case "town": case "zone":
                {
                    // town <name> <radius> [tier] | town <name> <x> <z> <radius> [tier]
                    if (a.Count < 3) return "attowns town <name> [x z] <radius> [tier]";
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
                    Save(); return $"town {z.Name} {z.Stars} at {V(z.Center)} r{z.Radius:0}";
                }
                case "auto":
                {
                    int n = a.Count > 1 && int.TryParse(a[1], out int k) ? Mathf.Clamp(k, 1, 30) : Settings.BoardTowns;
                    string done = RaidLayout.Build(w, n);
                    byHand = false; laidOut = true;
                    Save();
                    return done;
                }
                case "base": case "workshop": return CampWorkshop.Admin(w, a);
                case "remove": { RaidZone z = Zone(1); Zones.Remove(z); byHand = true; Save(); return "removed " + z.Name; }
                default: return Help;
            }
        }
    }

    // ---------------------------------------------------------------- packets and command

    /// <summary>Server to players: the town board's towns.</summary>
    [Preserve]
    public class NetPackageAttritionRaidMap : NetPackage
    {
        private readonly List<RaidZone> zones = new List<RaidZone>();

        public override NetPackageDirection PackageDirection => NetPackageDirection.ToClient;

        public NetPackageAttritionRaidMap Setup()
        {
            zones.Clear(); zones.AddRange(HomeBase.Zones);
            return this;
        }

        private static void W(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        private static Vector3 R(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

        public override void read(PooledBinaryReader br)
        {
            zones.Clear();
            int n = Mathf.Clamp(br.ReadInt32(), 0, 64);
            for (int i = 0; i < n; i++)
                zones.Add(new RaidZone { Name = br.ReadString(), Center = R(br), Radius = br.ReadSingle(), Tier = br.ReadInt32(), Boss = br.ReadString() });
        }

        public override void write(PooledBinaryWriter bw)
        {
            base.write(bw);
            BinaryWriter w = bw;
            w.Write(zones.Count);
            foreach (RaidZone z in zones) { w.Write(z.Name ?? ""); W(w, z.Center); w.Write(z.Radius); w.Write(z.Tier); w.Write(z.Boss ?? ""); }
        }

        public override void ProcessPackage(World _world, GameManager _callbacks)
        {
            if (SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer) return;
            HomeBase.Zones.Clear(); HomeBase.Zones.AddRange(zones);
            Log.Out($"[Attrition] Town board: {zones.Count} towns");
            RaidBoardView.Dirty = true;
        }
    }

    /// <summary>Console: attowns (atraid before). Lays out the town board's towns; shows the base.</summary>
    public class ConsoleCmdAtRaid : ConsoleCmdAbstract
    {
        public override string[] getCommands() => new[] { "attowns", "atraid" };
        public override string getDescription() => "Attrition: the town board's towns and the base";
        public override string getHelp() => HomeBase.Help + "\nWithout x z, uses where you stand.";

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            World w = GameManager.Instance.World;
            Vector3? here = null;
            if (_senderInfo.RemoteClientInfo != null && w.GetEntity(_senderInfo.RemoteClientInfo.entityId) is EntityPlayer rp) here = rp.position;
            else if (w.GetPrimaryPlayer() is EntityPlayerLocal lp) here = lp.position;
            try { foreach (string line in HomeBase.Admin(w, _params, here).Split('\n')) SingletonMonoBehaviour<SdtdConsole>.Instance.Output(line); }
            catch (Exception e) { SingletonMonoBehaviour<SdtdConsole>.Instance.Output("attowns: " + e.Message); }
        }
    }
}
