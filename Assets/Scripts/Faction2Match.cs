using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace Rts.Ui
{
    internal sealed partial class Faction2Match : MonoBehaviour
    {
        private const string LightTank = "tank_ringan_f2";
        private static readonly HashSet<string> DefenseTowers = new() { "menara_pertahanan", "menara_pertahanan_f2" };
        // Both factions. Faction I's engineer is a robot; Faction II's is a tank.
        private static readonly HashSet<string> Engineers = new() { "robot_insinyur", "tank_insinyur_f2" };
        // Units that play their Blender demo walk (RobotGait.UseClip) instead of the procedural gait.
        private static readonly HashSet<string> GaitClips = new() { "robot_artileri", "robot_raider", "robot_penyerbu", "robot_penyerbu_f2", "robot_assault_t2_f2", "robot_assault_t2_f1", "robot_mg_t2_f1", "robot_sniper_t2_f1", "robot_riot_f2", "robot_anti_swarm_f2", "robot_skirmisher_f2", "robot_anti_armor_t2_f2" };
        // Machine guns that fire a round every second snapshot, and the eight rockets a second of the Anti-Armour Mech F2. Showing the unit at the newest snapshot for each round (see
        // LaunchSnapshot) would make it stutter all burst long; the flash comes out of the drawn barrel instead (DrawnMuzzle).
        private static readonly HashSet<string> RapidGuns = new() { "robot_riot_f2", "raider_f2", "robot_anti_swarm_f2", "robot_penyerbu_f2", "robot_anti_armor_t2_f2" };
        // Robot & tank shoulder/turret rocket pods and roof missile rails using the dedicated pod-rocket launch VFX.
        // Rocket artillery (artileri_roket_t2_f1 and _f2) is intentionally excluded.
        private static readonly HashSet<string> PodRocketUnits = new() { "robot_assault_t2_f2", "tank_mbt_t2_f2", "tank_mbt_t2_f1" };
        // Small rockets out of open tubes, without fire at the rear.
        private static readonly HashSet<string> TubeRocketUnits = new() { "robot_penyerbu_f2" };

        // Maps cannon/artillery unit keys to the 4 baked natural cannon firing tiers (T1 Light -> T4 Tech 2 MBT / Siege).
        private static int CannonTierOf(string key, string style)
        {
            if (style != "meriam" && style != "artileri") return 0;
            return key switch
            {
                "tank_ringan"
                    or "riot_tank"
                    or "menara_pertahanan" or "menara_pertahanan_f2" => 1,
                "medium_tank" or "medium_tank_f2"
                    or "tank_ringan_f2"   // a short howitzer: the light flash is narrower than its 45 cm muzzle
                    or "robot_penyerbu" or "robot_assault_t2_f1" => 2,
                "heavy_tank"
                    or "medium_tank_destroyer" or "medium_tank_destroyer_f2"
                    or "artileri_ringan" or "artileri_ringan_f2" or "robot_artileri" => 3,
                "tank_mbt_t2_f2" or "tank_destroyer_t2_f1" or "medium_artileri" or "medium_artileri_f2" => 4,
                _ => style == "artileri" ? 3 : 2,
            };
        }
        // Size of a ground explosion as sent by recoil_unity_faction2_fx.lua (blastOf): tier * 10 + variation.
        private static int BlastOf(string[] p, int at, int otherwise) =>
            p.Length > at && int.TryParse(p[at], out int blast) ? blast : otherwise;
        private static string ScarOf(int blast) => blast < 10 ? "small" : "tier" + blast / 10;
        // Models whose mask carries Blender's own roughness (G) and metallic (B) instead of Recoil's reflection strength.
        private static readonly HashSet<string> PbrModels = new() { "medium_tank_f2", "medium_tank_destroyer_f2", "pengintai_f2", "tank_insinyur_f2", "medium_artileri_f2",
            "artileri_ringan_f2", LightTank, "robot_riot_f2", "raider_f2", "robot_anti_swarm_f2", "robot_skirmisher_f2", "robot_penyerbu_f2", "robot_anti_armor_t2_f2", "heavy_tank_f2", "artileri_roket_t2_f2", "inti_komando_f2", "pabrik_robot_f2", "pabrik_kendaraan_f2", "pabrik_t2_robot_f2", "pabrik_t2_kendaraan_f2", "prajurit_f2", "bazooka_f2", "mg_f2", "elit_f2" };
        private static readonly HashSet<string> MobileUnits = new()
        {
            "tank_insinyur_f2", "pengintai_f2", LightTank, "medium_tank_f2", "heavy_tank_f2",
            "medium_tank_destroyer_f2", "artileri_ringan_f2", "medium_artileri_f2", "robot_riot_f2",
            "robot_infanteri_f2", "robot_roket_f2", "robot_mg_f2", "robot_elit_t2_f2", "robot_anti_swarm_f2", "robot_skirmisher_f2",
            "raider_f2",
            "robot_insinyur", "pengintai", "tank_ringan", "medium_tank", "heavy_tank",
            "medium_tank_destroyer", "riot_tank", "artileri_ringan", "medium_artileri",
            "robot_infanteri", "robot_roket", "robot_anti_swarm", "robot_skirmisher", "robot_artileri", "robot_raider", "robot_penyerbu", "robot_penyerbu_f2", "robot_assault_t2_f2", "robot_anti_armor_t2_f2", "robot_assault_t2_f1", "robot_mg_t2_f1", "robot_sniper_t2_f1", "tank_mbt_t2_f2", "tank_mbt_t2_f1", "tank_destroyer_t2_f1",
            "artileri_roket_t2_f1", "artileri_roket_t2_f2"
        };

        // Archived pre-configuration Light Tank captures are still replayable in the Editor.
        private static TrackedVehicleMotion.Track ArchivedLightTrack(string side, float gauge) => new()
        {
            Wheels = Enumerable.Range(0, 8).Select(index =>
                ($"roda_{index}_{side}", (index == 0 || index == 7 ? 2.052732f : 3.2265568f) / 8f)).ToArray(),
            Phases = Enumerable.Range(0, 8).Select(index =>
                index == 0 ? $"track_{side}" : $"track_{side}_{index}").ToArray(),
            Pitch = 2.0441864f / 8f,
            HalfGauge = gauge / 8f,
        };

        internal sealed class Definition
        {
            internal int Id, Iron, Energy;
            internal string Key, Name;
            internal float Speed;
            // Metres: weapon range, artillery minimum range, sight, radar jammer.
            internal float Range, MinRange, Sight, Jammer;
            // Atlas cell of the strategic icon shown at far zoom (UnitIcons).
            internal int Icon;
            // Troopers in one squad unit (customParams.regu), 0 = not a squad; the trooper type per slot (1-based,
            // regu_jenis) and the model per type (regu_model). Mixed squads: user 2026-12-12.
            internal int Squad;
            internal int[] SquadKinds = Array.Empty<int>();
            internal string[] SquadModels = Array.Empty<string>();
            internal float SquadWidth = 1f;   // formation scale (customParams.regu_lebar)
            internal string CrewGun = "";     // model of the gun the whole squad serves (customParams.regu_awak), WeaponCrew.cs
            internal string InfantryModel = "";
            internal Vector2 Footprint;     // metres, x and z at heading 0; zero in archived captures
            internal Rect? Covered;         // ground its model covers (GroundCover)
            internal int[] Options;
            internal TrackedVehicleMotion.Rig Rig;
            internal WalkerMotion.Rig Gait;
            internal UnitSound Sound;   // Faction2MatchSound.cs
            internal int Symbol = -1;   // in the badge atlas (BattleOverlay)
            internal Shape Shape;       // Faction2MatchOverlay.cs
        }
        private sealed class Unit
        {
            internal int Id, Team, Seen;
            internal int LaunchSnapshot = -1;
            internal int LastSalvoFrame = -1000;    // Rocket Artillery T2: last rocket of the current salvo
            internal int LastPelletFrame = -1000;   // Heavy Robot F2: last shot of its shotgun
            // Faction2MatchSound.cs: state at the last sound scan, footfalls heard, last frame a factory was building.
            internal float SoundBuild = -1f, SoundHp, SoundSpeed;
            internal Vector3 SoundAt;
            internal int SoundWorked = -1000;
            internal Definition Definition;
            internal Transform Model;
            internal BoxCollider Hit;
            // Faction2MatchOverlay.cs: selected and since when, control group, distance from the middle that surely holds the click
            // box, health as its bar still shows it, place of the badge, and when a slow gun can fire again.
            internal bool Picked;
            internal float PickedAt = -10f, Reach, ShownAt = -10f;
            internal int Group, ReadyAt, LoadFrames = 1;
            internal float[] Shown;
            internal Vector2 Badge;
            // Fog of war: an enemy seen only on radar shows as a blip instead of its model.
            internal bool Visible = true;
            internal int VisibleSince;   // Recoil frame the model last came into sight
            internal GameObject Blip;
            internal Vector3 Position, PreviousPosition;
            internal Quaternion Rotation, PreviousRotation;
            internal float Hp, MaxHp, Build;
            internal float SlopePitch, SlopeRoll;
            internal bool Grounded;
            internal string Line;       // last UNIT line (RepeatedUnit)
            internal float BiasOffset;  // Recoil's ground minus Unity's (as made) at the unit
            internal bool Settled;      // building already standing at its final spot
            internal float Floor = float.NaN;   // building: height of the ground levelled under it (SettleGround)
            internal Rect Footprint;
            internal bool Covered;      // far zoom: hidden behind its own icon
            internal MeshRenderer[] Meshes;
            internal bool PosesStale;   // out of view: pieces hold an older snapshot pose
            internal bool KeepPosed;    // an effect follows one of its pieces: always pose it
            internal Dictionary<string, Transform> Parts;
            internal TrackedVehicleMotion TrackedMotion;
            internal WalkerMotion WalkerMotion;
            internal RobotGait RobotGait;
            internal SquadTroopers Squad;
            internal SoloInfantryMotion Infantry;
            internal string Roster;   // REGU digits from Tools/recoil_regu.lua, one per trooper
            internal string Facing;   // REGUYAW: trooper yaws in 3-degree steps
            internal string Magazines;   // REGUISI: rockets left per trooper (Bazooka F2)
            internal string Crew;        // REGUAWAK: gun and crew of a squad that serves one (Tools/recoil_awak.lua)
            internal BuildingCycle BuildingCycle;
            internal RailGunParts Rail;     // a railgun whose barrel glows while it charges (Rail Skirmisher F2)
            internal LockParts Lock;        // a lens that has to hold its target before the rockets leave (Anti-Armour Mech F2)
            internal Hatch Hatch;           // a factory in the ground
            internal Unit Host;             // being made on the lift of this factory
            internal float Sunk;            // how far below the ground it still stands (0 or less)
            // Not done yet, down on that lift: the hatch is shut, or still open for the one before it (user 2026-12-26: "kalau
            // udah beres baru kebuka bukan kebuka saat dibuat"). Tools/recoil_pabrik_lift_f2.lua opens it at .9992.
            internal bool Veiled => Host != null && Build < .999f;
            internal readonly Dictionary<Transform, (PartPose Previous, PartPose Current, int Frame)> Poses = new();
        }

        // The lift of a factory sunk into the ground and the leaves over it (Barracks T2 F2, Vehicle Factory T2 F2). Recoil moves them:
        // Tools/recoil_pabrik_lift_f2.lua.
        private sealed class Hatch
        {
            internal Transform Lift, Leaf;
            internal readonly float[] Reach = new float[8];   // from the pivot of the lift to the edge of the hole, clockwise from the front
            internal bool Open;                               // the ground over it is not drawn
            private Vector3 middle;                           // that pivot; buildings do not move
            private Quaternion turn;                          // from the world to the building
            private Bounds above;                             // what stands on the slab, in the building's own axes

            internal void Place() => (middle, turn) = (Lift.position, Quaternion.Inverse(Lift.parent.rotation));

            // Is this point over the hole, or less than so many metres beside it?
            internal bool Covers(Vector3 at, float margin)
            {
                at -= middle;
                if (at.x * at.x + at.z * at.z > 400f) return false;
                at = turn * at;
                for (int i = 0; i < 8; i++)
                    if (Vector3.Dot(at, Way(i)) > Reach[i] + margin) return false;
                return true;
            }

            // A click on what stands on the slab; the click box of the unit is only as high as the shut leaves.
            internal bool Raycast(Ray ray, out float distance)
            {
                var model = Lift.parent;
                return above.IntersectRay(new Ray(model.InverseTransformPoint(ray.origin), model.InverseTransformDirection(ray.direction)), out distance);
            }

            private static Vector3 Way(int i) => Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward;

            internal static Hatch Of(Dictionary<string, Transform> parts)
            {
                if (!parts.TryGetValue("lift", out var lift) || !parts.TryGetValue("pintu_kanan", out var leaf)) return null;
                var hatch = new Hatch { Lift = lift, Leaf = leaf };
                var plate = lift.GetComponent<MeshFilter>().sharedMesh.vertices;
                for (int i = 0; i < 8; i++)
                {
                    var way = Way(i);
                    hatch.Reach[i] = plate.Max(point => Vector3.Dot(point, way)) + .2f;
                }
                float slab = leaf.GetComponent<MeshRenderer>().bounds.max.y + .3f;   // the new model still stands at the origin
                var tall = parts["badan"].GetComponent<MeshFilter>().sharedMesh.vertices.Where(point => point.y > slab).ToArray();
                if (tall.Length > 0) hatch.above = GeometryUtility.CalculateBounds(tall, Matrix4x4.identity);
                return hatch;
            }
        }

        private readonly struct PartPose
        {
            internal readonly Vector3 Position;
            internal readonly Quaternion Rotation;
            internal readonly bool Visible;

            internal PartPose(Vector3 position, Quaternion rotation, bool visible)
            {
                Position = position;
                Rotation = rotation;
                Visible = visible;
            }
        }

        private readonly Dictionary<int, Definition> definitions = new();
        private readonly Dictionary<int, Unit> units = new();
        // Click boxes of buildings: squad troopers keep out of them (SquadTroopers.Reachable).
        private readonly HashSet<BoxCollider> buildingBoxes = new();
        private readonly List<Unit> lifts = new();   // factories with a Hatch
        private readonly HashSet<string> squadKeys = new();
        private readonly HashSet<string> trooperModels = new();
        private bool Mobile(string key) => MobileUnits.Contains(key) || squadKeys.Contains(key);
        private readonly Collider[] overlap = new Collider[8];
        private readonly Dictionary<Vector2, GameObject> deposits = new();
        private readonly HashSet<Vector2> occupiedDeposits = new();
        private readonly Dictionary<string, GameObject> prefabs = new();
        private readonly Dictionary<string, Dictionary<string, WalkerMotion.Binding>> modelBindings = new();
        private readonly Dictionary<int, (GameObject model, int frame)> wrecks = new();
        // A final Recoil FX batch can follow the snapshot that removed the unit.
        private readonly Dictionary<int, (CombatEffects.ScoutPose pose, int frame)> departingScouts = new();
        // Destroyed models stay a moment longer: a vehicle until its own explosion covers it, a building while it falls into
        // its dust. The death event comes in the snapshot that lacks the unit, or up to a few frames after it.
        private sealed class Leaving
        {
            internal int Id;
            internal bool Dead;   // its death was heard: it goes with its explosion
            internal Transform Model;
            internal Vector3 Place, Axis;
            internal Quaternion Turn;
            internal float Blast = -1f, Gone, Height, Rate;
            internal float Slab;   // a factory in the ground: the slab around its hatch is only this high
            internal bool Building;
        }
        // One entry per model, not per unit: on the edge of the fog a unit can go, come back and go again before its first model is due.
        private readonly List<Leaving> leaving = new();
        // Squads that left the match, and when: the event that tells a death from a walk into the fog often comes a few frames later.
        private readonly Dictionary<int, (int Frame, SquadTroopers Squad)> departedSquads = new();
        private readonly Dictionary<int, (float Clock, float Size)> felled = new();   // deaths heard before the unit was gone
        private readonly List<string> snapshot = new();
        private readonly HashSet<int> selection = new();
        private readonly List<UnityEngine.Object> assets = new();
        private GalanganPathTest terrain;
        private RecoilMoveSession live;
        private OrderFeedback feedback;
        private RangeRings ranges;
        private UnitIcons icons;
        private ConstructionEffects construction;
        private LaserBeams lasers;
        private TrackMarks trackMarks;
        private ScarMap scars;
        // BEAM lines of the snapshot being received: builder, B/R/C, target unit (or wreck for C).
        private readonly List<(int Builder, string Kind, int Target)> pendingBeams = new();
        private readonly List<UnitIcons.Icon> iconList = new();
        private readonly List<int> iconIds = new();
        private FogOfWar fog;
        private Material blipMaterial;
        private readonly List<RangeRings.Circle> rangeCircles = new(), jammerCircles = new();
        private Texture2D cursorNormal, cursorMove, cursorFight;
        private int cursorShown = -1;
        private CombatEffects combat;
        private bool nativeEffects;
        private int frame, builder, building;
        // Complete snapshots received; the loading screen waits for the first ones with units.
        private int snapshots;
        private float firstUnitsAt = -1f;
        private float snapshotTime;
        // Squad rounds waiting for their first tracer sample: projectile id -> squad and trooper (SquadLog accounting).
        private readonly Dictionary<int, (SquadTroopers squad, int trooper)> squadRounds = new();
        // Recoil reports positions above the Unity terrain by a constant (1 m on Galangan).
        // Learned from ground units and removed from effect positions.
        private float groundBias = float.NaN;
        private bool consecutiveSnapshot;
        private bool focusedBase, fight, focusedSlope;
        // HUD command waiting for a click on the map (Move, Attack, Patrol, Guard, Repair, Reclaim); Spring CMD ids.
        private int armedCommand;
        private bool unityMotion = true;
        private string notice = "";
        private string bank = "";
        private Vector3? lastImpact;
        internal event Action SelectionChanged;
        internal bool ProductionTest { get; private set; }
        internal bool FireTest { get; private set; }
        internal bool Spectator { get; private set; }
        /// <summary>Slope test scenario (Skirmish menu): Recoil spawns Riot Robots F2 and Artillery Robots F1 at a climb.</summary>
        internal bool SlopeTest { get; private set; }
        /// <summary>Sandbox (Skirmish menu): spawn any unit for either team, free resources, no opponent AI.</summary>
        internal bool Sandbox { get; private set; }
        private int spawnDef, spawnTeam, spawnCount = 1;
        internal int SpawnDef => spawnDef;

        /// <summary>Every unit and building Recoil knows, for the sandbox spawn list.</summary>
        internal IEnumerable<(int Id, string Key, string Name, bool Mobile)> SandboxCatalog() =>
            definitions.Values.Select(d => (d.Id, d.Key, d.Name, d.Speed > 0f));

        /// <summary>Sandbox: the next left-clicks on the ground spawn this unit (0 = stop).</summary>
        internal void ArmSpawn(int defId, int team, int count)
        {
            if (!Sandbox) return;
            Cancel();
            spawnDef = definitions.ContainsKey(defId) ? defId : 0;
            spawnTeam = team;
            spawnCount = Mathf.Clamp(count, 1, 20);
        }

        internal void SandboxRemoveSelected()
        {
            if (!Sandbox || selection.Count == 0) return;
            live.Send("REMOVE " + string.Join(",", selection));
            selection.Clear();
            RefreshSelection();
        }

        internal void SandboxKill(params int[] ids)
        {
            if (Sandbox && ids.Length > 0) live.Send("KILL " + string.Join(",", ids));
        }

        internal void SandboxClear(int team)
        {
            if (Sandbox) live.Send($"CLEAR {team}");
        }
        internal int Players { get; private set; } = 2;
        // Set by the HUD: the pointer is over the map, not over a panel.
        internal bool PointerOverWorld { get; set; }
        // Attack move or building placement waits for a left click: no selection box then.
        internal bool Armed => fight || building != 0 || armedCommand != 0 || spawnDef != 0;

        // Same defaults as the skirmish menu: you blue, opponent red, ally teal, second opponent orange; 4v4 adds
        // gold, violet, pink and white (teams 4-7).
        private static readonly Color[] TeamColors =
        {
            new(.25f, .65f, 1f), new(1f, .24f, .18f), new(.10f, .80f, .72f), new(1f, .56f, .14f),
            new(.98f, .84f, .22f), new(.62f, .40f, .98f), new(1f, .45f, .72f), new(.93f, .94f, .96f)
        };
        internal string MatchClock => $"{frame / 1800:00}:{frame / 30 % 60:00}";
        internal bool HasImpact => lastImpact.HasValue;
        internal string MotionModeText => unityMotion ? "Unit motion: Unity" : "Unit motion: Recoil";
        internal string ResourcesText => bank;
        internal string Notice => notice;
        // Loading screen: everything is in once Recoil is connected, units have arrived and their models had a
        // moment to settle (first instantiation hitches), or the session failed.
        internal bool Loaded => live != null && live.Ready && firstUnitsAt >= 0f && Time.unscaledTime - firstUnitsAt > .6f;
        internal string LoadError => live?.Error;
        internal (string text, float progress, float seconds) Loading
        {
            get
            {
                if (live == null) return ("", 0f, 0f);
                var (text, progress) = live.Stage;
                if (live.Ready && !Loaded) (text, progress) = snapshots == 0 ? ("Waiting for the first game frame", .94f)
                    : ("Placing units", .98f);
                return (text, progress, live.Elapsed);
            }
        }
        internal string Status => live.Error ?? (!live.Ready ? "Starting Recoil v3..."
            : spawnDef != 0 ? $"Spawn {definitions[spawnDef].Name} ({(spawnTeam == 0 ? "yours" : "enemy")}) · Left-click the map · Right-click stops"
            : building != 0 ? $"Place {definitions[building].Name} · Right-click cancels"
            : fight ? "Attack Move · Left-click a destination" : notice);
        internal string SelectionText
        {
            get
            {
                if (selection.Count == 0) return "Select a unit or building";
                if (selection.Count > 1) return $"{selection.Count} selected";
                var unit = units[selection.First()];
                return $"{unit.Definition.Name}   {unit.Hp:0}/{unit.MaxHp:0} HP"
                    + (unit.Build < 1f ? $"   {unit.Build:P0} built" : "");
            }
        }
        internal IEnumerable<Definition> BuildOptions => selection.Count == 1
            ? units[selection.First()].Definition.Options.Where(definitions.ContainsKey).Select(id => definitions[id])
            : Enumerable.Empty<Definition>();

        internal static Faction2Match Create(bool productionTest, bool connect = true, bool fireTest = false,
            bool spectator = false, string mapKey = "galangan", string mapTitle = "Galangan Runtuh", int players = 2,
            string factions = null, bool slopeTest = false, bool sandbox = false)
        {
            var world = GalanganPathTest.Create(mapKey, mapTitle, terrainOnly: true,
                hideIron: true);
            var match = world.gameObject.AddComponent<Faction2Match>();
            match.terrain = world;
            world.LetterPan = false;
            match.ProductionTest = productionTest;
            match.FireTest = fireTest;
            match.Spectator = spectator;
            match.SlopeTest = slopeTest;
            match.Sandbox = sandbox;
            match.Players = players;
            // Cursors and order feedback in the style of the Galangan path test.
            match.cursorNormal = GalanganPathTest.LoadCursor("normal");
            match.cursorMove = GalanganPathTest.LoadCursor("move");
            match.cursorFight = Resources.Load<Texture2D>("RtsUi/Cursors/fight");
            if (match.cursorNormal != null) match.assets.Add(match.cursorNormal);
            if (match.cursorMove != null) match.assets.Add(match.cursorMove);
            match.feedback = OrderFeedback.Attach(world, match.SelectionCentre);
            match.ranges = RangeRings.Attach(world);
            match.marks = GroundMarks.Attach(world);
            match.icons = UnitIcons.Attach(world.transform, world.View);
            match.construction = ConstructionEffects.Attach(world.transform, world.View);
            match.lasers = LaserBeams.Attach(world.transform, world.View);
            match.trackMarks = TrackMarks.Attach(world);
            world.GroundMoved += match.trackMarks.Reseat;
            match.scars = ScarMap.Attach(world);
            if (world.Battlefield != null) world.Battlefield.Stamp(match.scars);
            CloudShadows.Attach(match.gameObject, wideSky: MapKit.LargeMap(mapKey));
            match.fog = new FogOfWar(-world.HalfWidth, -world.HalfDepth, world.Battlefield == null ? null : world.Battlefield.Houses);
            match.blipMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "Radar blip" };
            match.blipMaterial.SetColor("_BaseColor", new Color(1.3f, .22f, .16f));
            match.assets.Add(match.blipMaterial);
            match.combat = world.gameObject.AddComponent<CombatEffects>();
            match.combat.Initialize(world);
            match.AttachSound(mapKey);
            if (connect)
            {
                string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                match.live = new RecoilMoveSession(project, mapKey, false, faction2: true, productionTest: productionTest,
                    fireTest: fireTest, spectator: spectator, players: players, factions: factions, slopeTest: slopeTest, sandbox: sandbox);
                match.live.Message += match.Receive;
            }
            return match;
        }

        private bool halted;                 // the match itself, not only the camera
        internal static bool TestMoveHeld;   // editor check: robots move their legs while the camera is held

        internal void SetPaused(bool paused)
        {
            terrain.Suspended = halted = paused;
            combat.Pause(paused);
            sound?.Pause(paused);
            live.Send(paused ? "PAUSE" : "RESUME");
        }

        // The loading page keeps the camera still until the match is in.
        internal void HoldCamera(bool hold) => terrain.Suspended = hold;
        internal void Overview() => terrain.ShowOverview();
        internal void FocusAction()
        {
            if (lastImpact is Vector3 point) terrain.Focus(point);
        }
        internal void SetSpectatorSpeed(int speed) => live.Send($"SPEED {speed}");
        internal void ArmFight() { building = 0; fight = selection.Count > 0; }
        internal void Stop() => live.Send("STOP " + string.Join(",", selection));
        internal void Toggle() => live.Send("TOGGLE " + string.Join(",", selection));
        internal void ToggleMotionMode() => live.Send(unityMotion ? "POSEMODE RECOIL" : "POSEMODE UNITY");
        internal bool Cancel()
        {
            bool active = fight || building != 0 || armedCommand != 0 || spawnDef != 0;
            spawnDef = 0;
            fight = false;
            armedCommand = 0;
            building = 0;
            return active;
        }

        internal void Build(int option)
        {
            if (selection.Count != 1) return;
            var unit = units[selection.First()];
            if (!unit.Definition.Options.Contains(option)) return;
            fight = false;
            notice = "";
            if (unit.Definition.Speed == 0)
                live.Send($"BUILD {unit.Id} {option} 0 0");
            else
            {
                builder = unit.Id;
                building = option;
            }
        }

        // Test hooks (MapEditorCheck "match" stage).
        internal void TestSelectAll()
        {
            selection.Clear();
            foreach (var unit in units.Values)
                if (unit.Team == 0 && unit.Visible) selection.Add(unit.Id);
            RefreshSelection();
        }

        // Check hooks for the blocker test: own mobile units, and a plain move order to a world point.
        internal void TestMobile(List<(int Id, Vector3 Position)> into)
        {
            into.Clear();
            foreach (var unit in units.Values)
                if (unit.Team == 0 && unit.Definition.Speed > 0) into.Add((unit.Id, unit.Model.position));
        }
        // ---------------------------------------------------------------- v3 HUD (MatchHud draws it)

        internal const int CmdStop = 0, CmdWait = 5, CmdMove = 10, CmdPatrol = 15, CmdFight = 16, CmdAttack = 20,
            CmdGuard = 25, CmdRepair = 40, CmdFireState = 45, CmdMoveState = 50, CmdOnOff = 85, CmdReclaim = 90,
            CmdRepeat = 115;

        internal sealed class Card
        {
            internal string Role, Range, Short, Title, Subtitle, TypeIcon;
            internal (string Label, string Value)[] Rows;
        }

        internal sealed class HudCommand
        {
            internal int Id, State, States;
            internal bool Disabled;
        }

        internal sealed class HudState
        {
            internal int Frame;
            internal float IronStock, IronIn, IronOut, IronNeed, EnergyStock, EnergyIn, EnergyOut, EnergyNeed;
            internal int[] Left = new int[2], Start = { 1, 1 };
            internal int Winner = -1;
            internal int Seats, SeatCap;  // a squad takes one seat per trooper
            internal readonly List<HudCommand> Commands = new();
            internal bool Factory;
            internal readonly List<(int Def, bool Disabled)> Builds = new();
            internal readonly Dictionary<int, int> Queue = new();
            internal int ActivityDef = -1;
            internal float ActivityProgress;
            internal bool ActivityOwn;
            internal Vector3? Rally;

            internal static HudState Parse(string[] p)
            {
                var h = new HudState { Frame = int.Parse(p[1]) };
                h.IronStock = F(p[2]); h.IronIn = F(p[3]); h.IronOut = F(p[4]); h.IronNeed = F(p[5]);
                h.EnergyStock = F(p[6]); h.EnergyIn = F(p[7]); h.EnergyOut = F(p[8]); h.EnergyNeed = F(p[9]);
                h.Left[0] = (int)F(p[10]); h.Start[0] = (int)F(p[11]); h.Left[1] = (int)F(p[12]); h.Start[1] = (int)F(p[13]);
                h.Winner = (int)F(p[14]);
                foreach (var entry in Items(p[15]))
                    h.Commands.Add(new HudCommand { Id = int.Parse(entry[0]), State = int.Parse(entry[1]),
                        States = int.Parse(entry[2]), Disabled = entry[3] == "1" });
                h.Factory = p[16] == "1";
                foreach (var entry in Items(p[17])) h.Builds.Add((int.Parse(entry[0]), entry[1] == "1"));
                foreach (var entry in Items(p[18])) h.Queue[int.Parse(entry[0])] = int.Parse(entry[1]);
                if (p[19].Length > 0)
                {
                    var a = p[19].Split('~');
                    h.ActivityDef = int.Parse(a[0]); h.ActivityProgress = F(a[1]); h.ActivityOwn = a[2] == "1";
                }
                if (p.Length > 20 && p[20].Length > 0)
                {
                    var r = p[20].Split('~');
                    h.Rally = new Vector3(F(r[0]), F(r[1]), F(r[2]));
                }
                if (p.Length > 21)
                {
                    var seats = p[21].Split('~');
                    h.Seats = (int)F(seats[0]); h.SeatCap = (int)F(seats[1]);
                }
                return h;
            }

            private static IEnumerable<string[]> Items(string field) =>
                field.Length == 0 ? Enumerable.Empty<string[]>() : field.Split(';').Select(item => item.Split('~'));
        }

        private readonly Dictionary<int, Card> cards = new();
        internal HudState Hud { get; private set; }
        // int.MinValue = nothing armed (0 is CMD.STOP).
        internal int ArmedCommand => fight ? CmdFight : building != 0 ? -building : armedCommand != 0 ? armedCommand : int.MinValue;
        internal Card CardFor(int defId) => cards.TryGetValue(defId, out var card) ? card : null;
        internal string DefinitionName(int defId) => definitions.TryGetValue(defId, out var def) ? def.Name : "";
        internal string DefinitionKey(int defId) => definitions.TryGetValue(defId, out var def) ? def.Key : "";
        internal (int Iron, int Energy) DefinitionCost(int defId) =>
            definitions.TryGetValue(defId, out var def) ? (def.Iron, def.Energy) : (0, 0);
        internal Color TeamColor(int team) => TeamColors[team % TeamColors.Length];
        internal IReadOnlyCollection<int> Selection => selection;
        internal float MapWidth => terrain.HalfWidth * 2f;
        internal float MapDepth => terrain.HalfDepth * 2f;
        internal float Seconds => frame / 30f;

        private void ReceiveCard(string[] p)
        {
            cards[int.Parse(p[1])] = new Card
            {
                Role = p[2], Range = p[3], Short = p[4], Title = p[5], Subtitle = p[6], TypeIcon = p[7],
                Rows = p[8].Length == 0 ? Array.Empty<(string, string)>()
                    : p[8].Split(';').Select(row => row.Split('~')).Select(row => (row[0], row.Length > 1 ? row[1] : "")).ToArray()
            };
        }

        // Selection summary for the v3 selection card: (def, count) per type, total HP and max HP.
        internal (int Def, int Count)[] SelectionTypes(out float hp, out float maxHp)
        {
            float h = 0f, m = 0f;
            var types = new SortedDictionary<int, int>();
            foreach (int id in selection)
            {
                if (!units.TryGetValue(id, out var unit)) continue;
                h += unit.Hp; m += unit.MaxHp;
                types[unit.Definition.Id] = types.TryGetValue(unit.Definition.Id, out int n) ? n + 1 : 1;
            }
            hp = h; maxHp = m;
            return types.Select(entry => (entry.Key, entry.Value)).ToArray();
        }

        internal void SelectType(int defId)
        {
            selection.RemoveWhere(id => !units.TryGetValue(id, out var unit) || unit.Definition.Id != defId);
            RefreshSelection();
        }

        // A grid button: instant orders and states go straight to Recoil, the rest wait for a map click.
        internal void Command(int cmd, bool right)
        {
            if (selection.Count == 0) return;
            string ids = string.Join(",", selection);
            var item = Hud?.Commands.FirstOrDefault(c => c.Id == cmd);
            switch (cmd)
            {
                case CmdStop:
                case CmdWait:
                    live.Send($"ORDER {cmd} -1 {ids}");
                    return;
                case CmdOnOff:
                case CmdFireState:
                case CmdMoveState:
                case CmdRepeat:
                    if (item == null || item.States == 0) return;
                    int next = ((item.State - 1) + (right ? item.States - 1 : 1)) % item.States;
                    live.Send($"ORDER {cmd} {next} {ids}");
                    return;
                case CmdFight:
                    Cancel();
                    fight = true;
                    return;
                default:
                    Cancel();
                    armedCommand = cmd;
                    return;
            }
        }

        // Build grid: a factory queues (right click removes; shift 5, ctrl 20 like Recoil), a builder places.
        internal void BuildOption(int defId, bool right, int count)
        {
            if (Hud != null && Hud.Factory && selection.Count == 1)
            {
                live.Send($"QUEUE {selection.First()} {defId} {(right ? -count : count)}");
                return;
            }
            if (right) return;
            var worker = selection.Select(id => units[id]).FirstOrDefault(unit => unit.Definition.Speed > 0
                && unit.Definition.Options.Contains(defId));
            if (worker == null) return;
            Cancel();
            notice = "";
            builder = worker.Id;
            building = defId;
        }

        private void ClickArmed(Vector2 screen)
        {
            int cmd = armedCommand;
            // Shift keeps the command armed for the next waypoint, as in Recoil.
            if (!QueueHeld) armedCommand = 0;
            if (selection.Count == 0 || !terrain.GroundPoint(screen, out var point)) return;
            float x = (point.x + terrain.HalfWidth) * 8f, z = (point.z + terrain.HalfDepth) * 8f;
            string ids = string.Join(",", selection);
            string ground = FormattableString.Invariant($"{x:0.000} {z:0.000}");
            switch (cmd)
            {
                case CmdMove:
                    Order($"MOVE {ground} {ids}");
                    feedback.Show(point, false);
                    break;
                case CmdPatrol:
                    Order($"ORDERPOS {cmd} {ground} {ids}");
                    feedback.Show(point, false);
                    break;
                case CmdAttack:
                    var enemy = HitUnit(screen, own: false);
                    Order(enemy != null ? $"TARGET {enemy.Id} {ids}" : $"ORDERPOS {cmd} {ground} {ids}");
                    feedback.Show(enemy != null ? enemy.Model.position : point, true);
                    break;
                case CmdGuard:
                case CmdRepair:
                    // Own units and allies (2v2) can be guarded or repaired.
                    var friend = HitUnit(screen, own: true, allies: true);
                    if (friend != null && !selection.Contains(friend.Id))
                    {
                        Order(cmd == CmdRepair ? $"REPAIR {friend.Id} {ids}" : $"ORDERUNIT {cmd} {friend.Id} {ids}");
                        feedback.Show(friend.Model.position, false);
                    }
                    break;
                case CmdReclaim:
                    if (NearestWreck(point, 5f) is int wreck)
                    {
                        Order($"RECLAIM {wreck} {ids}");
                        feedback.Show(point, false);
                    }
                    break;
            }
        }

        // Shift held: orders join the queue (Recoil's shift) instead of replacing it.
        internal static bool TestShift;
        private static bool QueueHeld => TestShift || Keyboard.current?.shiftKey.isPressed == true;
        private void Order(string message)
        {
            bool queue = QueueHeld;
            if (queue) live.Send("SHIFT 1");
            live.Send(message);
            if (queue) live.Send("SHIFT 0");
        }

        private int? NearestWreck(Vector3 point, float radius)
        {
            int? best = null;
            float bestDistance = radius * radius;
            foreach (var entry in wrecks)
            {
                float d = (Planar(entry.Value.model.transform.position) - Planar(point)).sqrMagnitude;
                if (d <= bestDistance) { best = entry.Key; bestDistance = d; }
            }
            return best;
        }

        // Keyboard shortcut for a grid command, only when the selection has it (Recoil's default keys).
        internal void Hotkey(int cmd)
        {
            var item = Hud?.Commands.FirstOrDefault(c => c.Id == cmd);
            if (item == null || item.Disabled) return;
            Command(cmd, false);
        }

        // Minimap: map-space (0..1) positions and team of every visible unit, own selection flagged.
        internal void MinimapUnits(List<(Vector2 Point, int Team, bool Selected)> into)
        {
            into.Clear();
            float w = terrain.HalfWidth * 2f, d = terrain.HalfDepth * 2f;
            foreach (var unit in units.Values)
            {
                if (!unit.Visible) continue;
                var q = unit.Model.position;
                into.Add((new Vector2((q.x + terrain.HalfWidth) / w, (q.z + terrain.HalfDepth) / d), unit.Team,
                    selection.Contains(unit.Id)));
            }
        }

        // Ground footprint of the camera as map-space corners (bottom-left, bottom-right, top-right, top-left).
        internal bool CameraFootprint(Vector2[] corners)
        {
            float w = terrain.HalfWidth * 2f, d = terrain.HalfDepth * 2f;
            var screen = new[] { new Vector2(0, 0), new Vector2(Screen.width, 0), new Vector2(Screen.width, Screen.height),
                new Vector2(0, Screen.height) };
            for (int i = 0; i < 4; i++)
            {
                if (!terrain.GroundPoint(screen[i], out var q))
                {
                    // Sky corner: a far point along the ray at ground height.
                    var ray = terrain.View.ScreenPointToRay(screen[i]);
                    q = ray.origin + ray.direction * 4000f;
                }
                corners[i] = new Vector2((q.x + terrain.HalfWidth) / w, (q.z + terrain.HalfDepth) / d);
            }
            return true;
        }

        internal void MinimapFocus(Vector2 mapPoint)
        {
            float w = terrain.HalfWidth * 2f, d = terrain.HalfDepth * 2f;
            var q = new Vector3(mapPoint.x * w - terrain.HalfWidth, 0f, mapPoint.y * d - terrain.HalfDepth);
            q.y = terrain.SurfaceHeight(q);
            terrain.PanTo(q);
        }

        internal void MinimapOrder(Vector2 mapPoint)
        {
            if (selection.Count == 0) return;
            float x = mapPoint.x * terrain.HalfWidth * 2f * 8f, z = mapPoint.y * terrain.HalfDepth * 2f * 8f;
            Order(FormattableString.Invariant($"MOVE {x:0.000} {z:0.000} {string.Join(",", selection)}"));
        }

        // ---------------------------------------------------------------- placement silhouettes and rally flag

        private static readonly Color GhostValid = new(.30f, 1f, .80f, 1f), GhostBlocked = new(1f, .22f, .16f, 1f),
            GhostQueued = new(.30f, 1f, .80f, .55f), RallyBlue = new(.24f, .56f, .84f, 1f);
        private Material ghostMaterial, rallyMaterial;
        private GameObject placementGhost, rallyFlag;
        private Transform rallyCloth;
        private int placementDef;
        private Vector3 ghostAsked = new(float.NaN, 0, 0);
        private float ghostAskedAt;
        private readonly Dictionary<string, GameObject> siteGhosts = new();

        private GameObject Ghost(int defId, Color color)
        {
            ghostMaterial ??= new Material(Resources.Load<Shader>("Faction2/PlacementGhost"));
            var ghost = Instantiate(LoadModel(ModelKey(definitions[defId])), transform);
            ghost.name = "Ghost " + definitions[defId].Key;
            var block = new MaterialPropertyBlock();
            block.SetColor("_Color", color);
            foreach (var renderer in ghost.GetComponentsInChildren<MeshRenderer>(true))
            {
                var shared = renderer.sharedMaterials;
                for (int i = 0; i < shared.Length; i++) shared[i] = ghostMaterial;
                renderer.sharedMaterials = shared;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.SetPropertyBlock(block);
            }
            ghost.SetActive(true);
            return ghost;
        }

        private static void Tint(GameObject ghost, Color color)
        {
            var block = new MaterialPropertyBlock();
            block.SetColor("_Color", color);
            foreach (var renderer in ghost.GetComponentsInChildren<MeshRenderer>()) renderer.SetPropertyBlock(block);
        }

        // Elmo position from Recoil on the Unity terrain.
        private Vector3 Ground(float x, float z)
        {
            var q = new Vector3(x / 8f - terrain.HalfWidth, 0f, z / 8f - terrain.HalfDepth);
            q.y = terrain.SurfaceHeight(q);
            return q;
        }

        // Where a building would stand: on the floor it gets there (SettleGround), not on the ground in its middle.
        private Vector3 Site(int def, Vector3 at)
        {
            var size = definitions[def].Footprint;
            at.y = terrain.LevelsGround && size.x > 0f ? terrain.FloorHeight(new Rect(at.x - size.x * .5f, at.z - size.y * .5f, size.x, size.y))
                : terrain.SurfaceHeight(at);
            return at;
        }

        // Building chosen: its silhouette follows the cursor, snapped where Recoil would put it, teal or red.
        private void UpdatePlacement()
        {
            var mouse = Mouse.current;
            bool show = building != 0 && definitions.ContainsKey(building) && (mouse != null || TestPointer != null)
                && (PointerOverWorld || TestPointer != null) && !Spectator;
            if (!show)
            {
                if (placementGhost != null) placementGhost.SetActive(false);
                return;
            }
            if (placementDef != building || placementGhost == null)
            {
                if (placementGhost != null) Destroy(placementGhost);
                placementDef = building;
                placementGhost = Ghost(building, GhostValid);
                ghostAsked = new Vector3(float.NaN, 0, 0);
                placementGhost.SetActive(false);
            }
            if (!terrain.GroundPoint(TestPointer ?? mouse.position.ReadValue(), out var point)) return;
            if (float.IsNaN(ghostAsked.x) || ((point - ghostAsked).sqrMagnitude > .25f && Time.unscaledTime - ghostAskedAt > .05f))
            {
                ghostAsked = point;
                ghostAskedAt = Time.unscaledTime;
                float x = (point.x + terrain.HalfWidth) * 8f, z = (point.z + terrain.HalfDepth) * 8f;
                live.Send(FormattableString.Invariant($"GHOST {building} {x:0.0} {z:0.0}"));
                if (!placementGhost.activeSelf)
                {
                    // Until Recoil answers: Recoil's 16-elmo (2 m) build grid.
                    var snapped = Site(building, new Vector3(Mathf.Round(point.x / 2f) * 2f, 0f, Mathf.Round(point.z / 2f) * 2f));
                    placementGhost.transform.SetPositionAndRotation(snapped, Quaternion.identity);
                    placementGhost.SetActive(true);
                }
            }
        }

        private void ReceiveGhost(string[] p)
        {
            if (placementGhost == null || int.Parse(p[1]) != placementDef || building != placementDef) return;
            placementGhost.transform.SetPositionAndRotation(Site(placementDef, Ground(F(p[2]), F(p[4]))), Quaternion.identity);
            Tint(placementGhost, p[5] == "1" ? GhostValid : GhostBlocked);
            placementGhost.SetActive(PointerOverWorld || TestPointer != null);
        }

        // Queued buildings: dim silhouettes until construction starts (then the real unit shows the build).
        private void ReceiveSites(string[] p)
        {
            var seen = new HashSet<string>();
            if (p.Length > 1 && p[1].Length > 0)
                foreach (var entry in p[1].Split(';'))
                {
                    var f = entry.Split('~');
                    int def = int.Parse(f[0]);
                    if (!definitions.ContainsKey(def)) continue;
                    var at = Ground(F(f[1]), F(f[3]));
                    bool started = units.Values.Any(u => u.Definition.Id == def && (Planar(u.Model.position) - Planar(at)).sqrMagnitude < 2.25f);
                    if (started) continue;
                    string key = $"{def}~{f[1]}~{f[3]}";
                    seen.Add(key);
                    if (!siteGhosts.ContainsKey(key))
                    {
                        var ghost = Ghost(def, GhostQueued);
                        ghost.transform.SetPositionAndRotation(Site(def, at), Quaternion.identity);
                        siteGhosts[key] = ghost;
                    }
                }
            foreach (var key in siteGhosts.Keys.Where(k => !seen.Contains(k)).ToArray())
            {
                Destroy(siteGhosts[key]);
                siteGhosts.Remove(key);
            }
        }

        // Factory rally point: a blue flag with a ground ring while the factory is selected.
        private void UpdateRally()
        {
            bool factory = selection.Count == 1 && units.TryGetValue(selection.First(), out var unit) && unit.Definition.Speed == 0;
            if (!factory || Hud?.Rally is not Vector3 rally)
            {
                if (rallyFlag != null) rallyFlag.SetActive(false);
                return;
            }
            if (rallyFlag == null) rallyFlag = RallyFlag();
            rallyFlag.transform.position = Ground(rally.x, rally.z);
            // The pennant turns to face the camera (from the RTS view a pennant seen edge-on is a line), with a light flutter.
            rallyCloth.rotation = Quaternion.Euler(0f, terrain.View.transform.eulerAngles.y + 12f * Mathf.Sin(Time.unscaledTime * 2.3f), 0f);
            rallyFlag.SetActive(true);
        }

        private GameObject RallyFlag()
        {
            rallyMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            rallyMaterial.SetColor("_BaseColor", RallyBlue);
            assets.Add(rallyMaterial);
            var flag = new GameObject("Rally flag");
            flag.transform.SetParent(transform, false);
            var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(pole.GetComponent<Collider>());
            pole.transform.SetParent(flag.transform, false);
            pole.transform.localPosition = new Vector3(0f, 2.1f, 0f);
            pole.transform.localScale = new Vector3(.14f, 2.1f, .14f);
            pole.GetComponent<MeshRenderer>().sharedMaterial = rallyMaterial;
            // Cloth: a triangle pennant from the top of the pole, both faces.
            var cloth = new GameObject("Cloth");
            cloth.transform.SetParent(flag.transform, false);
            cloth.transform.localPosition = new Vector3(0f, 4.15f, 0f);
            var mesh = new Mesh { name = "Pennant" };
            mesh.vertices = new[] { new Vector3(0, 0, 0), new Vector3(0, -1.6f, 0), new Vector3(2.5f, -.8f, 0) };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 1 };
            mesh.RecalculateNormals();
            assets.Add(mesh);
            cloth.AddComponent<MeshFilter>().sharedMesh = mesh;
            cloth.AddComponent<MeshRenderer>().sharedMaterial = rallyMaterial;
            rallyCloth = cloth.transform;
            var ring = RingLine("Rally ring", flag.transform, rallyMaterial, 15f / 8f, .25f);
            ring.widthMultiplier = .22f;
            return flag;
        }

        // ---------------------------------------------------------------- order queue lines

        private readonly List<(int Unit, int Cmd, Vector3 Point, int Target)> paths = new();   // Target: the unit it is about, 0 = none

        private static Color PathColor(int cmd) => cmd switch
        {
            CmdMove => new Color(.35f, 1f, .45f),
            CmdFight => new Color(1f, .58f, .18f),
            CmdAttack => new Color(1f, .25f, .2f),
            CmdPatrol => new Color(.35f, .62f, 1f),
            CmdGuard => new Color(.35f, .9f, 1f),
            CmdRepair => new Color(1f, .85f, .3f),
            CmdReclaim => new Color(.8f, .45f, 1f),
            < 0 => new Color(.92f, .92f, .95f),
            _ => new Color(.7f, .7f, .7f),
        };

        private void ReceivePaths(string[] p)
        {
            paths.Clear();
            if (p.Length < 2 || p[1].Length == 0) return;
            foreach (var entry in p[1].Split(';'))
            {
                var f = entry.Split('~');
                paths.Add((int.Parse(f[0]), int.Parse(f[1]), Ground(F(f[2]), F(f[3])), f.Length > 4 ? int.Parse(f[4]) : 0));
            }
        }

        internal int[] TestQueue(int unitId) => paths.Where(q => q.Unit == unitId).Select(q => q.Cmd).ToArray();
        internal int[] TestIds(string key) => units.Values.Where(u => u.Team == 0 && u.Definition.Key == key).Select(u => u.Id).OrderBy(i => i).ToArray();
        internal int TestIdsAnyTeam(string key) => units.Values.Count(u => u.Definition.Key == key);
        internal int[] TestUnitsPerTeam(int teams) { var n = new int[teams]; foreach (var u in units.Values) if (u.Team >= 0 && u.Team < teams) n[u.Team]++; return n; }
        internal string TestSquadInfo() => string.Join(" | ", units.Values.Where(u => u.Squad != null)
            .Select(u => $"{u.Id} hp {u.Hp:0}/{u.MaxHp:0}: {u.Squad.Describe()}"));
        // Check hook: the unit with the most neighbours within 45 m, and how many.
        internal (Vector3 at, int count) TestCrowd()
        {
            var all = units.Values.Where(u => u.Definition.Speed > 0).Select(u => u.Model.position).ToArray();
            (Vector3 at, int count) best = (Vector3.zero, 0);
            foreach (var a in all)
            {
                int n = all.Count(o => Planar(o - a).sqrMagnitude < 2025f);
                if (n > best.count) best = (a, n);
            }
            return best;
        }
        internal string TestCovered() => $"{units.Values.Count(u => u.Covered)} of {units.Count} units hidden behind their icon";
        internal void TestFocus(Vector3 at) => terrain.Focus(at);
        internal Vector3 TestPosition(int id) => units.TryGetValue(id, out var u) ? u.Model.position : Vector3.zero;
        internal string TestOptions(string key) => definitions.Values.FirstOrDefault(d => d.Key == key) is { } d
            ? $"{key} [{d.Iron} iron, {d.Energy} energy]: " + string.Join(", ", (d.Options ?? Array.Empty<int>()).Where(definitions.ContainsKey).Select(i => definitions[i].Key))
            : key + " missing";
        internal LockParts TestLock(int id) => units.TryGetValue(id, out var u) ? u.Lock : null;
        internal Transform TestModel(int id) => units.TryGetValue(id, out var u) ? u.Model : null;
        internal Vector3[] TestTroopers(int id) => units.TryGetValue(id, out var u) && u.Squad != null ? u.Squad.TestPositions() : Array.Empty<Vector3>();
        internal SquadTroopers[] TestEnemySquads() => units.Values.Where(u => u.Team == 1 && u.Squad != null).Select(u => u.Squad).ToArray();
        internal SquadTroopers TestSquad(int id) => units.TryGetValue(id, out var u) ? u.Squad : null;
        internal int TestHitUnit(Vector2 screen, bool own) => HitUnit(screen, own)?.Id ?? 0;
        internal bool TestSquadInside(int id) => units.TryGetValue(id, out var u) && u.Squad != null && u.Squad.AnyInside();
        // Squad test hook (sandbox): kill one trooper in Recoil (Tools/recoil_regu.lua).
        internal void TestKillTrooper(int unit, int slot) => live?.Send($"REGUKILL {unit} {slot}");
        internal float TestRange(int id) => units.TryGetValue(id, out var u) ? u.Definition.Range : 0f;
        internal float TestBuild(int id) => units.TryGetValue(id, out var u) ? u.Build : -1f;
        internal bool TestDrawn(int id) => units.TryGetValue(id, out var u) && u.Visible && !u.Covered;
        internal void TestSelectIds(params int[] ids)
        {
            selection.Clear();
            foreach (int id in ids) if (units.ContainsKey(id)) selection.Add(id);
            RefreshSelection();
        }
        internal void TestClick(Vector3 world, bool right = false) => Click(terrain.View.WorldToScreenPoint(world), right, false);
        internal int TestPathLines => marks != null ? marks.Lines : 0;
        internal Vector2? TestPointer;
        internal IEnumerable<Vector2> TestDeposits => deposits.Keys;
        internal Vector3? TestGhostPosition => placementGhost != null && placementGhost.activeSelf ? placementGhost.transform.position : null;
        internal int TestSiteGhosts => siteGhosts.Count;
        internal bool TestRallyShown => rallyFlag != null && rallyFlag.activeSelf;
        internal bool TestGhostShown => placementGhost != null && placementGhost.activeSelf;
        internal void TestSelect(string key)
        {
            selection.Clear();
            foreach (var unit in units.Values)
                if (unit.Team == 0 && (key == null || unit.Definition.Key == key)) selection.Add(unit.Id);
            RefreshSelection();
        }
        internal void TestUnits(List<(string Key, int Team, Vector3 Position, bool Visible)> into)
        {
            into.Clear();
            foreach (var unit in units.Values)
                into.Add((unit.Definition.Key, unit.Team, unit.Model.position, unit.Visible && unit.Model.gameObject.activeInHierarchy));
        }
        // Buildings in sight with the ground levelled for them (no floor: NaN).
        internal IEnumerable<(string Key, Rect Footprint, float Floor, float Build)> TestFloors() =>
            units.Values.Where(u => u.Visible && u.Definition.Speed <= 0f && !Mobile(u.Definition.Key))
                .Select(u => (u.Definition.Key, u.Footprint, u.Floor, u.Build));
        internal void TestAttack(string key, string enemyKey)
        {
            var enemy = units.Values.First(unit => unit.Team == 1 && unit.Definition.Key == enemyKey);
            live.Send($"TARGET {enemy.Id} {string.Join(",", TestIds(key))}");
        }
        internal void TestAttackGround(Vector3 point, IEnumerable<int> ids) =>
            live.Send(FormattableString.Invariant(
                $"ORDERPOS {CmdAttack} {(point.x + terrain.HalfWidth) * 8f:0.000} {(point.z + terrain.HalfDepth) * 8f:0.000} {string.Join(",", ids)}"));
        internal void TestMove(Vector3 point, IEnumerable<int> ids) =>
            live.Send(FormattableString.Invariant(
                $"MOVE {(point.x + terrain.HalfWidth) * 8f:0.000} {(point.z + terrain.HalfDepth) * 8f:0.000} {string.Join(",", ids)}"));

        // Group test (user 2026-12-15): the skirmish AI's way of moving a group, one shared FIGHT point per unit.
        internal void TestAiMove(Vector3 point, IEnumerable<int> ids) =>
            live.Send(FormattableString.Invariant(
                $"SAMA {(point.x + terrain.HalfWidth) * 8f:0.000} {(point.z + terrain.HalfDepth) * 8f:0.000} {string.Join(",", ids)}"));
        internal bool TestPose(int id, out Vector3 position, out Quaternion rotation)
        {
            bool found = units.TryGetValue(id, out var unit);
            position = found ? unit.Model.position : Vector3.zero;
            rotation = found ? unit.Model.rotation : Quaternion.identity;
            return found;
        }

        internal string TestReport()
        {
            var armed = selection.Select(id => units[id]).Where(u => u.Definition.Range > 0f)
                .Select(u => $"{u.Definition.Key} {u.Definition.Range:0}/{u.Definition.MinRange:0} m");
            int enemies = units.Values.Count(u => u.Team % 2 == 1), blips = units.Values.Count(u => !u.Visible);
            return $"selected {selection.Count}, armed [{string.Join(", ", armed)}], enemies sent {enemies}, " +
                   $"radar blips {blips}, fog on {Shader.GetGlobalFloat("_FogOfWarOn")}";
        }

        internal void SelectArmy()
        {
            Cancel();
            selection.Clear();
            foreach (var unit in units.Values)
                if (unit.Team == 0 && unit.Definition.Speed > 0) selection.Add(unit.Id);
            RefreshSelection();
            SoundSelect();
        }

        internal bool MoveFacing(Vector2 start, Vector2 end)
        {
            if (Armed || !selection.Any(id => units.TryGetValue(id, out var unit) && unit.Squad != null))
                return false;
            if (!terrain.GroundPoint(start, out var goal) || !terrain.GroundPoint(end, out var facing))
                return false;
            Vector3 delta = facing - goal;
            if (Planar(delta).sqrMagnitude < .01f) return false;
            int yaw = Mathf.RoundToInt(Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg + 360f) % 360;
            float x = (goal.x + terrain.HalfWidth) * 8f, z = (goal.z + terrain.HalfDepth) * 8f;
            Order(FormattableString.Invariant($"ORIENT {yaw} {x:0.000} {z:0.000} {string.Join(",", selection)}"));
            feedback.Show(goal, false);
            return true;
        }

        internal void Click(Vector2 screen, bool right, bool additive)
        {
            if (right && Cancel()) return;
            if (!right && !Armed && overlay?.CallAt(screen) is Vector3 fightAt) { terrain.PanTo(fightAt); return; }
            if (!right && spawnDef != 0)
            {
                if (!terrain.GroundPoint(screen, out var at)) return;
                float sx = (at.x + terrain.HalfWidth) * 8f, sz = (at.z + terrain.HalfDepth) * 8f;
                live.Send(FormattableString.Invariant($"SPAWN {spawnDef} {spawnTeam} {sx:0.0} {sz:0.0} {spawnCount}"));
                feedback.Show(at, spawnTeam % 2 == 1);
                return;
            }
            if (!right && armedCommand != 0)
            {
                ClickArmed(screen);
                return;
            }
            if (right || fight || building != 0)
            {
                if (!terrain.GroundPoint(screen, out var point)) return;
                float x = (point.x + terrain.HalfWidth) * 8f, z = (point.z + terrain.HalfDepth) * 8f;
                if (building != 0)
                {
                    Order(FormattableString.Invariant($"BUILD {builder} {building} {x:0.000} {z:0.000}"));
                    GameAudio.Ui("ui_tempatkan");
                    if (!QueueHeld) building = 0;
                }
                else if (selection.Count > 0)
                {
                    var enemy = right ? HitUnit(screen, own: false) : null;
                    string ids = string.Join(",", selection);
                    string context = enemy != null ? $"TARGET {enemy.Id} {ids}" : null;
                    if (right && context == null && selection.Any(id =>
                        Engineers.Contains(units[id].Definition.Key)))
                    {
                        var ally = HitUnit(screen, own: true);
                        if (ally != null && ally.Hp < ally.MaxHp && !selection.Contains(ally.Id))
                            context = $"REPAIR {ally.Id} {ids}";
                    }
                    Order(context ?? FormattableString.Invariant($"{(fight ? "FIGHT" : "MOVE")} {x:0.000} {z:0.000} {ids}"));
                    bool attackOrder = fight || enemy != null;
                    feedback.Show(enemy != null ? enemy.Model.position : point, attackOrder);
                    if (!QueueHeld) fight = false;
                }
                return;
            }
            var selected = HitUnit(screen, own: true);
            if (!additive) selection.Clear();
            if (selected != null && !selection.Add(selected.Id) && additive) selection.Remove(selected.Id);
            if (ClickedTwice(selected) || selected != null && Keyboard.current?.ctrlKey.isPressed == true) SelectKind(selected.Definition);
            RefreshSelection();
            if (selected != null) SoundSelect();
        }

        internal void SelectRectangle(Vector2 origin, Vector2 end, bool additive)
        {
            if (fight || building != 0) { Click(end, false, additive); return; }
            if (!additive) selection.Clear();
            var bounds = Rect.MinMaxRect(Mathf.Min(origin.x, end.x), Mathf.Min(origin.y, end.y),
                Mathf.Max(origin.x, end.x), Mathf.Max(origin.y, end.y));
            foreach (var unit in units.Values)
                if (unit.Team == 0 && unit.Definition.Speed > 0 && bounds.Contains(terrain.View.WorldToScreenPoint(unit.Model.position)))
                    selection.Add(unit.Id);
            RefreshSelection();
            SoundSelect();
        }

        private Unit HitUnit(Vector2 screen, bool own, bool allies = false)
        {
            bool Mine(Unit u) => own ? (allies ? u.Team % 2 == 0 : u.Team == 0) : u.Team % 2 == 1;
            // A badge counts as its unit.
            if (overlay != null && units.TryGetValue(overlay.Hit(screen), out var badged) && Mine(badged)) return badged;
            Physics.SyncTransforms();
            var ray = terrain.View.ScreenPointToRay(screen);
            Unit best = null;
            float distance = terrain.View.farClipPlane, far = distance;
            bool body = false;
            foreach (var unit in units.Values)
            {
                // Own = the player's team 0. Enemies are the odd teams; even teams 2+ are allies (2v2).
                if (!Mine(unit)) continue;
                // A model under the pointer counts before the open ground inside a squad's click box.
                float at = 0f;
                bool touched = unit.Squad != null && unit.Hit.enabled && unit.Squad.Raycast(ray, out at);
                if (!touched)
                {
                    if (unit.Hit.Raycast(ray, out var hit, far)) at = hit.distance;
                    else if (unit.Hatch == null || !unit.Hatch.Raycast(ray, out at)) continue;
                    touched = unit.Squad == null;
                }
                if (body && !touched || body == touched && at >= distance) continue;
                (best, distance, body) = (unit, at, touched);
            }
            // Far out the models are a few pixels: the icon is what the player clicks.
            if (best == null && icons.Hit(screen) is int index and >= 0 && units.TryGetValue(iconIds[index], out var iconUnit)
                && Mine(iconUnit))
                best = iconUnit;
            return best;
        }

        private void RefreshSelection()
        {
            live?.Send("SELECT " + string.Join(",", selection));
            MarkSelection();
            if (selection.Count == 0) feedback.Clear();
            SelectionChanged?.Invoke();
        }

        private static LineRenderer RingLine(string name, Transform parent, Material material, float radius, float y)
        {
            var ring = new GameObject(name).AddComponent<LineRenderer>();
            ring.transform.SetParent(parent, false);
            ring.useWorldSpace = false;
            ring.loop = true;
            ring.sharedMaterial = material;
            ring.receiveShadows = false;
            ring.shadowCastingMode = ShadowCastingMode.Off;
            ring.numCornerVertices = 2;
            ring.positionCount = 48;
            for (int i = 0; i < ring.positionCount; i++)
            {
                float angle = 2f * Mathf.PI * i / ring.positionCount;
                ring.SetPosition(i, new Vector3(Mathf.Cos(angle) * radius, y, Mathf.Sin(angle) * radius));
            }
            return ring;
        }

        private void UpdateBeams()
        {
            construction.BeginBeams();
            foreach (var (builderId, kind, targetId) in pendingBeams)
            {
                if (!units.TryGetValue(builderId, out var builder) || !builder.Visible) continue;
                Transform target = null;
                if (kind == "C") { if (wrecks.TryGetValue(targetId, out var wreck)) target = wreck.model.transform; }
                else if (units.TryGetValue(targetId, out var unit) && unit.Visible)
                {
                    target = unit.Model;
                    if (unit.Host != null)
                    {
                        // Under a hatch the factory's own lasers are out of sight; helpers work on the building over it.
                        if (unit.Veiled && unit.Host != builder)
                            construction.AddBeam(builder.Model, unit.Host.Model, ConstructionEffects.Work.Repair);
                        continue;
                    }
                }
                if (target != null)
                    construction.AddBeam(builder.Model, target, kind == "B" ? ConstructionEffects.Work.Build
                        : kind == "C" ? ConstructionEffects.Work.Reclaim : ConstructionEffects.Work.Repair);
            }
            construction.EndBeams();
        }

        // Check hook: our engineer starts the first building it can make, 14 m beside itself. Returns the site.
        internal (string Name, Vector3 Site) TestBuild()
        {
            var engineer = units.Values.FirstOrDefault(u => u.Team == 0 && u.Definition.Speed > 0 && u.Definition.Options.Length > 0);
            if (engineer == null) return (null, default);
            int option = engineer.Definition.Options.Where(definitions.ContainsKey)
                .OrderBy(o => definitions[o].Iron)
                .Where(o => definitions[o].Speed == 0 && !definitions[o].Key.Contains("ekstraktor"))
                .OrderBy(o => definitions[o].Key.Contains("pabrik") ? 0 : 1).FirstOrDefault();
            // Check hook: EXPERIMENTAL_BUILD_KEY picks a specific building (for example a Tech 2 factory).
            string wanted = Environment.GetEnvironmentVariable("EXPERIMENTAL_BUILD_KEY");
            if (!string.IsNullOrEmpty(wanted))
                option = engineer.Definition.Options.FirstOrDefault(o => definitions.ContainsKey(o) && definitions[o].Key == wanted);
            if (option == 0) return (null, default);
            var site = engineer.Model.position + engineer.Model.right * (string.IsNullOrEmpty(wanted) ? 22f : 40f);
            live.Send(FormattableString.Invariant(
                $"BUILD {engineer.Id} {option} {(site.x + terrain.HalfWidth) * 8f:0.000} {(site.z + terrain.HalfDepth) * 8f:0.000}"));
            return (definitions[option].Name, site);
        }

        // Check hooks: one builder starts one building at a place; what it works on now; where its lasers end; stop.
        internal string TestBuildAt(int id, string key, Vector3 site)
        {
            int option = units[id].Definition.Options.FirstOrDefault(o => definitions.TryGetValue(o, out var d) && d.Key == key);
            if (option == 0) return "not an option";
            live.Send(FormattableString.Invariant($"BUILD {id} {option} {(site.x + terrain.HalfWidth) * 8f:0.000} {(site.z + terrain.HalfDepth) * 8f:0.000}"));
            return "ordered";
        }
        internal bool TestProduceKey(int factory, string key)
        {
            int option = units[factory].Definition.Options.FirstOrDefault(o => definitions.TryGetValue(o, out var d) && d.Key == key);
            if (option != 0) live.Send($"QUEUE {factory} {option} 1");
            return option != 0;
        }
        internal Transform TestBuildTarget(int id)
        {
            foreach (var beam in pendingBeams)
                if (beam.Builder == id && beam.Kind == "B" && units.TryGetValue(beam.Target, out var target)) return target.Model;
            return null;
        }
        internal Vector3[] TestLaserEnds(int id) => construction.TestLaserEnds(units[id].Model);
        internal void TestStop(int id) => live.Send($"STOP {id}");
        internal void TestHelp(int id, int factory) => live.Send($"ORDERUNIT 25 {factory} {id}");   // CMD.GUARD

        // Check hook: sites being printed and lasers active.
        internal string TestLasers() => $"laser shots {lasers?.Fired ?? 0}, beams {lasers?.Active ?? 0}";
        internal string TestConstruction() => $"sites {construction.ActiveSites}, lasers {construction.ActiveBeams}";

        // Team-coloured icons over every unit we can see (radar-only enemies keep their blip).
        private void UpdateIcons()
        {
            iconList.Clear();
            iconIds.Clear();
            foreach (var unit in units.Values)
            {
                if (!unit.Visible) continue;
                var at = unit.Model.position;
                if (unit.Host != null) at.y -= unit.Sunk;   // over its factory, not down in the shaft
                iconList.Add(new UnitIcons.Icon
                {
                    Position = at, Type = unit.Definition.Icon,
                    Color = TeamColors[unit.Team % TeamColors.Length], Selected = selection.Contains(unit.Id),
                });
                iconIds.Add(unit.Id);
            }
            icons.Draw(iconList);
        }

        private void UpdateRanges()
        {
            rangeCircles.Clear();
            jammerCircles.Clear();
            foreach (int id in selection)
            {
                if (!units.TryGetValue(id, out var unit)) continue;
                if (unit.Definition.Jammer > 0f && unit.Build >= 1f)
                    jammerCircles.Add(new RangeRings.Circle { Centre = unit.Model.position, Range = unit.Definition.Jammer });
                if (unit.Definition.Range <= 0f) continue;
                rangeCircles.Add(new RangeRings.Circle
                {
                    Centre = unit.Model.position, Range = unit.Definition.Range, Minimum = unit.Definition.MinRange
                });
            }
            ranges.Draw(rangeCircles, jammerCircles);
        }

        private void LateUpdate()
        {
            if (live == null) return;
            UpdateLeaving();
            UpdateCovered();
            CatchUpPoses();
            using (MarkRanges.Auto()) UpdateRanges();
            using (MarkGroundMarks.Auto()) UpdateGroundMarks();
            using (MarkIcons.Auto()) UpdateIcons();
            using (MarkTracks.Auto()) UpdateTrackMarks();
        }

        // Profiler labels read by the ai4v4 editor check.
        private static readonly Unity.Profiling.ProfilerMarker MarkRanges = new("RTS.Ranges"), MarkIcons = new("RTS.Icons"),
            MarkTracks = new("RTS.TrackMarks"), MarkFog = new("RTS.Fog"), MarkTick = new("RTS.Snapshots"),
            MarkGroundMarks = new("RTS.GroundMarks"), MarkHover = new("RTS.Hover"), MarkPresent = new("RTS.PresentUnits"), MarkCombat = new("RTS.PresentCombat"), MarkUi = new("RTS.Overlays"), MarkSound = new("RTS.Sound");

        // Tracked vehicles we can see leave a mark under each belt (finished units only, not in the factory).
        private void UpdateTrackMarks()
        {
            foreach (var unit in units.Values)
            {
                var def = unit.Definition;
                var rig = def.Rig;
                if (!unit.Visible || unit.Build < 1f || def.Speed <= 0) continue;
                // On a lift a vehicle or a squad leaves no marks: they would stay in the air when the lift goes down.
                if ((rig != null || unit.Squad != null) && lifts.Count > 0 && OverShaft(unit.Model.position)) continue;
                if (rig != null && rig.Tracks.Count > 0)
                {
                    var track = rig.Tracks[0];
                    unit.Parts.TryGetValue(track.Phases[0], out var belt);
                    trackMarks.Drive(unit.Id, unit.Model, track.HalfGauge, belt);
                }
                else if (rig != null && rig.Tires.Count > 0)
                {
                    // Wheeled: one rut per side, at the outermost tire.
                    var tire = rig.Tires[0];
                    foreach (var t in rig.Tires) if (Mathf.Abs(t.X) > Mathf.Abs(tire.X)) tire = t;
                    unit.Parts.TryGetValue(tire.Name, out var wheel);
                    trackMarks.Drive(unit.Id, unit.Model, Mathf.Abs(tire.X), wheel);
                }
                else if (unit.RobotGait != null && unityMotion)
                {
                    // Footprints where the robot's feet actually landed.
                    foreach (var (at, yaw, width, length) in unit.RobotGait.Landings)
                        if (!OverShaft(at)) trackMarks.Stamp(at, yaw, width, length);
                    unit.RobotGait.Landings.Clear();
                }
                else
                {
                    // Legs (and anything else that moves): alternating footprints sized from the hit box.
                    float width = unit.Hit != null ? unit.Hit.size.x : 1.2f;
                    trackMarks.Step(unit.Id, unit.Model, width);
                }
            }
        }

        // Check hook: number of track mark points alive.
        internal int TestTrackPoints() => trackMarks.PointCount;
        // Check hook: those over the hole of a factory in the ground.
        internal int TestTracksOverShafts() => trackMarks.TestCount(at => lifts.Any(host => host.Hatch.Covers(at, 0f)));
        internal string TestGaitInfo() => string.Join(", ", units.Values.Where(u => u.Team == 0 && u.Definition.Speed > 0)
            .Select(u => $"{u.Definition.Key}:{(u.RobotGait != null ? "gait " + u.RobotGait.Describe() + " | " : u.WalkerMotion != null ? "walker" : u.TrackedMotion != null ? "tracked" : "none")}"));
        internal float TestStoop(int id) => units.TryGetValue(id, out var u) && u.RobotGait != null ? u.RobotGait.Stoop : 0f;
        // Check hook: mobile kinds and their drive rig (tracks / tires / none).
        internal string TestDriveRigs() => string.Join(", ", definitions.Values.Where(d => d.Speed > 0).OrderBy(d => d.Key)
            .Select(d => $"{d.Key}={(d.Rig == null ? "none" : $"t{d.Rig.Tracks.Count}/b{d.Rig.Tires.Count}")}{(d.Gait != null ? "+walk" : "")}"));
        internal int TestScarCount() => scars.Count;
        internal int TestLeaving() => leaving.Count;
        // Check hook: the game hears nothing more about these units, as about an enemy that walks into the fog.
        internal HashSet<int> TestHide;
        private bool TestHidden(string line) => line.StartsWith("UNIT|", StringComparison.Ordinal) && TestHide.Contains(int.Parse(line.Split('|')[1]));
        internal int[] TestNear(int team, Vector3 at, float radius) => units.Values
            .Where(u => u.Team == team && Vector2.Distance(new Vector2(u.Position.x, u.Position.z), new Vector2(at.x, at.z)) < radius).Select(u => u.Id).ToArray();
        // Check hook: models and squads that stand on the map although the match has no such unit (any more), or has it a second time.
        internal string TestStray()
        {
            var owned = new HashSet<Transform>(units.Values.Select(u => u.Model));
            owned.UnionWith(leaving.Select(m => m.Model));
            foreach (var u in units.Values) if (u.Squad != null) owned.Add(u.Squad.transform);
            foreach (var past in departedSquads.Values) if (past.Squad != null) owned.Add(past.Squad.transform);
            return string.Join(", ", transform.Cast<Transform>().Where(t => !owned.Contains(t) && t.gameObject.activeInHierarchy
                && (t.TryGetComponent(out SquadTroopers squad) ? squad.TestStanding > 0
                    : t.TryGetComponent(out BoxCollider _) && !(t.TryGetComponent(out SoloInfantryMotion solo) && solo.Dying))).Select(t => t.name));
        }
        internal int TestCopies(int id) => transform.Cast<Transform>().Count(t => t.gameObject.activeInHierarchy
            && (t.TryGetComponent(out SquadTroopers squad) ? squad.UnitId == id && squad.TestStanding > 0
                : t.TryGetComponent(out BoxCollider _) && t.name.EndsWith(" " + id, StringComparison.Ordinal)
                    && !(units.TryGetValue(id, out var u) && u.Squad != null)));
        internal Color TestScarPeak() => scars.TestPeak();
        internal string TestScarInfo() => $"soot centre {scars.TestSootCentre} rect {scars.TestRect} on {Shader.GetGlobalFloat("_ScarOn")}";
        internal void TestScar(Vector3 point, string kind, int seed) => scars.Hit(point, kind, 1f, seed);

        // Middle of the selected mobile units (start of the order arrow).
        private Vector3? SelectionCentre()
        {
            Vector3 sum = Vector3.zero;
            int count = 0;
            foreach (int id in selection)
            {
                if (!units.TryGetValue(id, out var unit) || unit.Definition.Speed <= 0) continue;
                sum += unit.Model.position;
                count++;
            }
            return count == 0 ? null : sum / count;
        }

        // Normal arrow; move cursor with units selected over open ground; crosshair while attack move is armed, and over an enemy
        // that the selected units would shoot at.
        private void UpdateCursor()
        {
            var mouse = Mouse.current;
            int want = 0;
            if (!terrain.Suspended && PointerOverWorld && mouse != null && !Spectator)
            {
                if (fight || armedCommand == CmdAttack) want = 2;
                else if (building == 0 && selection.Count > 0)
                    want = !units.TryGetValue(hovered, out var under) ? 1 : under.Team == 0 ? 0 : under.Team % 2 == 1 && armedSelection ? 2 : 1;
            }
            if (want == cursorShown) return;
            cursorShown = want;
            Texture2D texture = want == 2 ? cursorFight : want == 1 ? cursorMove : cursorNormal;
            Vector2 hotspot = want != 0 && texture != null ? new Vector2(texture.width, texture.height) * .5f : Vector2.zero;
            Cursor.SetCursor(texture, hotspot, CursorMode.Auto);
        }

        // Unit and building textures stream their sizes in with the camera. Unity's budget also counts every texture that
        // does not stream (map, effects, UI), so it follows that amount plus room for the units.
        private float nextTextureBudget;
        private void FitTextureBudget()
        {
            if (Time.unscaledTime < nextTextureBudget || !QualitySettings.streamingMipmapsActive) return;
            nextTextureBudget = Time.unscaledTime + 2f;
            Texture.streamingTextureDiscardUnusedMips = true;    // zoomed out = the big sizes leave the memory
            float room = Mathf.Clamp(SystemInfo.graphicsMemorySize * .15f, 384f, 1536f);
            float budget = Mathf.Ceil((Texture.nonStreamingTextureMemory / 1048576f + room) / 64f) * 64f;
            if (!Mathf.Approximately(budget, QualitySettings.streamingMipmapsMemoryBudget)) QualitySettings.streamingMipmapsMemoryBudget = budget;
        }

        private static readonly Unity.Profiling.ProfilerMarker MarkGround = new("RTS.Ground");

        private void Update()
        {
            FitTextureBudget();
            if (live == null) return;
            using (MarkHover.Auto()) UpdateHover();
            UpdateCursor();
            using (MarkFog.Auto()) fog.Update(Time.unscaledDeltaTime);
            using (MarkTick.Auto()) live.Tick();
            using (MarkGround.Auto()) terrain.StepGround(Time.unscaledDeltaTime);
            // Interpolate between authoritative ticks. Blending from a lagging wheel
            // transform can take the shortest arc in the wrong direction.
            float blend = consecutiveSnapshot
                ? Mathf.Clamp01((Time.unscaledTime - snapshotTime) * TrackedVehicleMotion.SampleRate) : 1f;
            using (MarkPresent.Auto()) Present(blend, terrain.Suspended && (halted || !TestMoveHeld) ? 0f : Time.unscaledDeltaTime);
            using (MarkCombat.Auto()) combat.Present(blend);
            using (MarkSound.Auto()) SoundScan();
            using var overlays = MarkUi.Auto();
            UpdatePlacement();
            UpdateRally();
            UpdateOverlay();
        }

        internal void Present(float blend, float deltaTime)
        {
            float renderFrame = consecutiveSnapshot ? frame - 1 + blend : frame;
            (presentedBlend, presentedFrame) = (blend, renderFrame);
            SquadTroopers.View = terrain.View;
            SquadTroopers.RefreshView();
            PresentLifts(blend);
            foreach (var unit in units.Values)
            {
                var t = unit.Model;
                // The launch already uses the current Recoil tick's muzzle pose.
                bool launching = unit.LaunchSnapshot == frame;
                float unitBlend = launching ? 1f : blend;
                // A building that has not moved is already seated: leave its transform (and renderers) alone.
                bool still = unit.PreviousPosition.Equals(unit.Position) && unit.PreviousRotation.Equals(unit.Rotation);
                bool settled = still && unit.Settled;
                if (!settled)
                    t.SetPositionAndRotation(Vector3.Lerp(unit.PreviousPosition, unit.Position, unitBlend),
                        Quaternion.Slerp(unit.PreviousRotation, unit.Rotation, unitBlend));
                if (!unit.Visible)
                {
                    if (unit.Blip != null) unit.Blip.transform.position = t.position;
                    continue;
                }
                if (!settled) Seat(unit, deltaTime);
                unit.Settled = still && !Mobile(unit.Definition.Key);
                if (unit.Squad != null) unit.Squad.Blend = unitBlend;
                if (unit.KeepPosed || launching || !unit.Covered && SquadTroopers.InView(t.position))
                    using (MarkPoses.Auto()) ApplyPoses(unit, unitBlend);
                else unit.PosesStale = true;
                bool draw = !unit.PosesStale || TestGaitAll;
                using (MarkGait.Auto())
                {
                    unit.TrackedMotion?.Present(deltaTime, launching ? frame : renderFrame, draw);
                    unit.WalkerMotion?.Present(deltaTime, draw);
                    unit.RobotGait?.Present(deltaTime, draw);
                }
                if (unit.Rail != null)
                {
                    if (draw) combat.RailGun(unit.Rail);
                    SoundCharge(unit);
                }
                if (unit.Lock != null && draw && unit.Poses.TryGetValue(unit.Lock.Spot, out var lockAt))
                {
                    float step = lockAt.Frame == frame ? unitBlend : 1f;
                    combat.Lock(unit.Lock, Vector3.Lerp(lockAt.Previous.Position, lockAt.Current.Position, step),
                        Quaternion.Slerp(lockAt.Previous.Rotation, lockAt.Current.Rotation, step));
                }
                unit.Infantry?.Present(deltaTime, (unit.Position - unit.PreviousPosition).sqrMagnitude > .00005f, unit.Build >= 1f);
                unit.BuildingCycle?.Present(renderFrame);
            }
        }

        private static readonly Unity.Profiling.ProfilerMarker MarkPoses = new("RTS.UnitPoses"), MarkGait = new("RTS.UnitGait");

        // Before the units: the robot on a lift takes its height from it (Seat). The ground over the shaft is gone while the leaves are open.
        private void PresentLifts(float blend)
        {
            foreach (var host in lifts)
            {
                if (host.Visible) ApplyPoses(host, blend);
                OpenHatch(host, host.Visible && !host.Covered && Quaternion.Angle(host.Hatch.Leaf.localRotation, Quaternion.identity) > .5f);
            }
        }

        private void OpenHatch(Unit host, bool open)
        {
            if (host.Hatch.Open == open) return;
            host.Hatch.Open = open;
            terrain.OpenGround(host.Hatch.Lift.position, host.Model.eulerAngles.y, host.Hatch.Reach, open);
        }

        private bool OverShaft(Vector3 at)
        {
            foreach (var host in lifts)
                if (host.Hatch.Covers(at, 1f)) return true;
            return false;
        }

        // The factory on whose lift a unit is being made, if any.
        private Unit LiftUnder(Vector3 at)
        {
            foreach (var host in lifts)
                if ((Planar(host.Hatch.Lift.position) - Planar(at)).sqrMagnitude < 1f) return host;
            return null;
        }

        // The snapshot pose of every piece. Units well outside the view skip it until they come into view or a
        // piece position is needed (death, laser): the pose depends only on the last two snapshots.
        private void ApplyPoses(Unit unit, float unitBlend)
        {
            unit.PosesStale = false;
            foreach (var pair in unit.Poses)
            {
                var motion = pair.Value;
                float step = motion.Frame == frame ? unitBlend : 1f;
                pair.Key.SetLocalPositionAndRotation(
                    Vector3.Lerp(motion.Previous.Position, motion.Current.Position, step),
                    Quaternion.Slerp(motion.Previous.Rotation, motion.Current.Rotation, step));
                bool visible = step < .5f ? motion.Previous.Visible : motion.Current.Visible;
                if (pair.Key.gameObject.activeSelf != visible) pair.Key.gameObject.SetActive(visible);
            }
        }

        // Far zoom (user 2026-12-22: "sembunyiin aja kalau tertutup penuh icon dikamera jauh"): a model that fits
        // behind its own icon is not drawn and casts no shadow. Larger buildings keep showing around their icon.
        internal static bool TestNoCover;   // editor check: compare with the models drawn

        private void UpdateCovered()
        {
            foreach (var unit in units.Values)
            {
                bool cover = unit.Veiled;
                if (!cover && unit.Visible && !TestNoCover)
                {
                    Vector3 size = unit.Hit.size;
                    cover = icons.Covers(unit.Model.position, unit.Definition.Icon, Mathf.Max(size.x, Mathf.Max(size.y, size.z)));
                }
                SetCovered(unit, cover);
            }
        }

        private static void SetCovered(Unit unit, bool cover)
        {
            if (unit.Covered == cover) return;
            unit.Covered = cover;
            unit.Meshes ??= unit.Model.GetComponentsInChildren<MeshRenderer>(true);
            foreach (var part in unit.Meshes) if (part != null) part.forceRenderingOff = cover;
            if (unit.Squad != null) unit.Squad.Cover(cover);
        }

        // The camera may have jumped after Present (minimap click): finish units that are in view now.
        private void CatchUpPoses()
        {
            SquadTroopers.RefreshView();
            foreach (var unit in units.Values)
            {
                if (!unit.PosesStale || !unit.Visible || unit.Covered || !SquadTroopers.InView(unit.Model.position)) continue;
                PoseNow(unit);
            }
        }

        // Every piece of a unit that was left unposed out of view, as Present would have placed it this frame.
        private void PoseNow(Unit unit)
        {
            ApplyPoses(unit, presentedBlend);
            unit.TrackedMotion?.Present(0f, presentedFrame);
            unit.WalkerMotion?.Present(0f);
            unit.RobotGait?.Redraw();
        }

        internal static bool TestGaitAll;   // editor check: compare with every unit's wheels and legs moved

        private float presentedBlend = 1f, presentedFrame;

        private bool InsideBuilding(Vector3 point)
        {
            point.y = terrain.SurfaceHeight(point) + 1f;
            int count = Physics.OverlapSphereNonAlloc(point, .6f, overlap);
            for (int i = 0; i < count; i++)
                if (overlap[i] is BoxCollider box && buildingBoxes.Contains(box)) { SquadTroopers.LastInside = box.name; return true; }
            return false;
        }

        private static float F(string value) => float.Parse(value, CultureInfo.InvariantCulture);
        private static Vector2 Planar(Vector3 point) => new(point.x, point.z);

        private void SyncIronDeposits()
        {
            foreach (var deposit in deposits)
            {
                bool free = !occupiedDeposits.Contains(deposit.Key);
                foreach (Transform child in deposit.Value.transform)
                {
                    if (child.name == "soil") continue;
                    if (child.gameObject.activeSelf != free) child.gameObject.SetActive(free);
                }
            }
        }

        internal void Receive(string line)
        {
            if (line.StartsWith("FRAME|", StringComparison.Ordinal)) snapshot.Clear();
            else if (snapshot.Count == 0)
            {
                Apply(line);
                return;
            }

            snapshot.Add(line);
            if (line != "END") return;
            foreach (string packet in snapshot) Apply(packet);
            snapshot.Clear();
        }

        // Most UNIT lines repeat word for word (buildings, waiting vehicles). Same result as ReceiveUnit, unparsed.
        private bool RepeatedUnit(string line)
        {
            if (!line.StartsWith("UNIT|", StringComparison.Ordinal)) return false;
            int id = 0;
            for (int i = 5; i < line.Length && line[i] != '|'; i++) id = id * 10 + (line[i] - '0');
            if (!units.TryGetValue(id, out var unit)) return false;
            if (unit.Squad != null || unit.Infantry != null || !string.Equals(unit.Line, line)) { unit.Line = line; return false; }
            if (Mobile(unit.Definition.Key) && unit.Host == null)
                groundBias = float.IsNaN(groundBias) ? unit.BiasOffset : Mathf.Lerp(groundBias, unit.BiasOffset, .02f);
            if (unit.Definition.Key == "ekstraktor_besi") occupiedDeposits.Add(Planar(unit.Position));
            unit.PreviousPosition = unit.Position;
            unit.PreviousRotation = unit.Rotation;
            unit.Seen = frame;
            if (unit.Host == null) construction.Progress(unit.Model, unit.Build);
            return true;
        }

        private void Apply(string line)
        {
            if (TestHide != null && TestHidden(line)) return;
            if (RepeatedUnit(line)) return;
            var p = line.Split('|');
            switch (p[0])
            {
                case "DEF":
                    int id = int.Parse(p[1]);
                    definitions[id] = new Definition
                    {
                        Id = id, Key = p[2], Name = p[3], Speed = F(p[4]), Iron = Mathf.RoundToInt(F(p[5])),
                        Energy = Mathf.RoundToInt(F(p[6])),
                        Options = p[7].Length == 0 ? Array.Empty<int>() : Array.ConvertAll(p[7].Split(','), int.Parse),
                        Range = p.Length > 8 ? F(p[8]) / 8f : 0f,
                        MinRange = p.Length > 9 ? F(p[9]) / 8f : 0f,
                        Sight = p.Length > 10 ? F(p[10]) / 8f : 0f,
                        Icon = icons.TypeIndex(p.Length > 12 ? p[12] : ""),
                        Squad = p.Length > 13 ? int.Parse(p[13]) : 0,
                        SquadKinds = p.Length > 14 && p[14].Length > 0 ? Array.ConvertAll(p[14].Split(','), int.Parse) : Array.Empty<int>(),
                        InfantryModel = p.Length > 16 ? p[16].Replace('-', '_') : "",
                        SquadModels = p.Length > 15 && p[15].Length > 0 ? p[15].Split(',') : Array.Empty<string>(),
                        SquadWidth = p.Length > 17 && p[17].Length > 0 ? F(p[17]) : 1f,
                        Jammer = p.Length > 18 ? F(p[18]) / 8f : 0f,
                        Footprint = p.Length > 20 ? new Vector2(F(p[19]), F(p[20])) : Vector2.zero,
                        CrewGun = p.Length > 21 ? p[21].Replace('-', '_') : "",
                        Symbol = BattleOverlay.SymbolOf(p[2]),
                    };
                    if (definitions[id].CrewGun.Length > 0) trooperModels.Add(definitions[id].CrewGun);
                    if (definitions[id].InfantryModel.Length > 0)
                        trooperModels.Add(definitions[id].InfantryModel);
                    // Infantry squads (customParams.regu): one Recoil unit, that many troopers drawn by SquadTroopers.
                    if (definitions[id].Squad > 0)
                    {
                        squadKeys.Add(p[2]);
                        foreach (string stem in definitions[id].SquadModels)
                            trooperModels.Add(stem.Replace('-', '_'));
                    }
                    break;
                case "FOG": fog.Receive(p); break;
                case "WEAPON": SoundWeapon(p); break;
                case "TRACKRIG":
                    RigFor(definitions[int.Parse(p[1])]).Tracks.Add(new TrackedVehicleMotion.Track
                    {
                        Pitch = F(p[2]) / 8f,
                        HalfGauge = F(p[3]) / 8f,
                        Phases = p[4].Split(','),
                        // Light Tank F2: the wheels are behind covers, so the list is empty.
                        Wheels = p[5].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(wheel =>
                        {
                            var entry = wheel.Split(',');
                            return (entry[0], F(entry[1]) / 8f);
                        }).ToArray(),
                        Grounded = p.Length > 6 && p[6] == "1"
                    });
                    break;
                case "TIRERIG":
                    RigFor(definitions[int.Parse(p[1])]).Tires.Add(
                        new TrackedVehicleMotion.Tire(p[2], p[3], F(p[4]) / 8f, F(p[7]), F(p[5]) / 8f, p.Length > 8 ? F(p[8]) / 8f : 0f));
                    break;
                case "SPINRIG":
                    var spin = RigFor(definitions[int.Parse(p[1])]);
                    (spin.SpinCarrier, spin.SpinParts, spin.SpinSpeed) = (p[2], p[3].Split(','), F(p[4]));
                    break;
                case "ARMRIG":
                    var arms = RigFor(definitions[int.Parse(p[1])]);
                    arms.Arms = p[2].Split(';').Select(arm => arm.Split(',')).ToArray();
                    arms.ArmAngle = F(p[3]);
                    arms.CabEdge = new Vector2(F(p[4]), F(p[5])) / 8f;
                    arms.CabRoof = new Vector3(F(p[7]), F(p[8]), F(p[9])) / 8f;
                    arms.ChassisParts = arms.ChassisParts.Concat(p[6].Split(',')).Concat(arms.Arms.SelectMany(arm => arm)).ToArray();
                    break;
                case "HULLRIG":
                    var riders = RigFor(definitions[int.Parse(p[1])]);
                    riders.ChassisParts = riders.ChassisParts.Concat(p[2].Split(',')).ToArray();
                    break;
                case "RECOILRIG":
                    var kick = RigFor(definitions[int.Parse(p[1])]);
                    kick.Barrel = p[2];
                    kick.RecoilDistance = F(p[3]) / 8f;
                    kick.RecoilAttack = F(p[4]);
                    kick.RecoilReturn = F(p[5]);
                    break;
                case "WALKRIG":
                    var walker = definitions[int.Parse(p[1])];
                    walker.Gait ??= new WalkerMotion.Rig { Stride = F(p[3]) / 8f };
                    walker.Gait.Joints.Add(p[2], p[4].Length == 0 ? Array.Empty<float>() : Array.ConvertAll(p[4].Split(','), F));
                    break;
                case "FRAME":
                    int nextFrame = int.Parse(p[1]);
                    consecutiveSnapshot = nextFrame == frame + 1;
                    SquadLog.Frame = nextFrame;
                    snapshotTime = Time.unscaledTime;
                    frame = nextFrame;
                    combat.BeginSnapshot(frame);
                    pendingBeams.Clear();
                    occupiedDeposits.Clear();
                    break;
                case "DEPOSIT":
                    var site = World(p, 2);
                    deposits.Add(Planar(site), terrain.AddIronDeposit(site));
                    SyncIronDeposits();
                    break;
                case "BANK":
                    bank = $"Iron {p[1]} ({F(p[3]):+0.0;-0.0;0})    Energy {p[2]} ({F(p[4]):+0.0;-0.0;0})";
                    break;
                case "UNIT": ReceiveUnit(p); break;
                case "REGU":
                    if (units.TryGetValue(int.Parse(p[1]), out var squadUnit))
                    {
                        squadUnit.Roster = p[2];
                        // Troopers that fell out of sight just vanish; only deaths seen happening play a fall.
                        squadUnit.Squad?.Roster(p[2], frame - squadUnit.VisibleSince <= 2);
                    }
                    break;
                case "REGUYAW":
                    if (units.TryGetValue(int.Parse(p[1]), out var facingUnit))
                    {
                        facingUnit.Facing = p[2];
                        facingUnit.Squad?.Facing(p[2]);
                    }
                    break;
                case "REGUISI":
                    if (units.TryGetValue(int.Parse(p[1]), out var launcherUnit))
                    {
                        launcherUnit.Magazines = p[2];
                        launcherUnit.Squad?.Magazines(p[2]);
                    }
                    break;
                case "REGUAWAK":
                    if (units.TryGetValue(int.Parse(p[1]), out var crewUnit))
                    {
                        crewUnit.Crew = p[2];
                        crewUnit.Squad?.Crewed(p[2]);
                    }
                    break;
                case "BEAM": pendingBeams.Add((int.Parse(p[1]), p[2], int.Parse(p[3]))); break;
                case "CYCLE":
                    if (units.TryGetValue(int.Parse(p[1]), out var buildingUnit))
                        buildingUnit.BuildingCycle?.SetActive(p[2] == "1");
                    break;
                case "POSEMODE":
                    SwitchMotionMode(p[1] == "UNITY");
                    break;
                case "FXMODE": nativeEffects = p[1] == "V3"; break;
                case "COMBATFX": ReceiveCombatEffect(p); break;
                case "FIRE":
                    if (units.TryGetValue(int.Parse(p[3]), out var shooter))
                        shooter.TrackedMotion?.Fire(int.Parse(p[2]), p.Length > 7 ? int.Parse(p[7]) : 0);
                    break;
                case "PIECE":
                    if (units.TryGetValue(int.Parse(p[1]), out var owner) && owner.Parts.TryGetValue(p[2], out var part)
                        && (owner.RobotGait == null || !owner.RobotGait.Owns(part))
                        && (owner.Infantry == null || p[2] == "akar"))
                    {
                        float xBasis = ModelXBasis(owner.Definition.Key);
                        Vector3 forward = new(xBasis * F(p[6]), F(p[7]), F(p[8]));
                        Vector3 up = new(xBasis * F(p[9]), F(p[10]), F(p[11]));
                        if (forward.sqrMagnitude <= .01f || up.sqrMagnitude <= .01f) break;
                        var pose = new PartPose(new Vector3(xBasis * F(p[3]), F(p[4]), F(p[5])),
                            Quaternion.LookRotation(forward, up), p[12] == "0");
                        var previous = owner.Poses.TryGetValue(part, out var motion) ? motion.Current : pose;
                        owner.Poses[part] = (previous, pose, frame);
                    }
                    break;
                case "WRECK":
                    int wreckId = int.Parse(p[1]);
                    if (!wrecks.TryGetValue(wreckId, out var wreck))
                    {
                        if (Resources.Load<TextAsset>("Faction2/Models/" + p[2].Replace('_', '-')) == null) break;
                        wreck.model = Instantiate(LoadModel(p[2]), transform);
                        wreck.model.name = p[2];
                        wreck.model.SetActive(true);
                        var wreckPosition = World(p, 3);
                        wreckPosition.y = terrain.SurfaceHeight(wreckPosition);
                        wreck.model.transform.SetPositionAndRotation(wreckPosition,
                            Quaternion.Euler(0f, F(p[6]) * (360f / 65536f), 0f));
                    }
                    wrecks[wreckId] = (wreck.model, frame);
                    break;
                case "WRECKGONE":
                    // Recoil sends a wreck once and this line when it is gone (snapshot optimisation 2026-12-19).
                    if (wrecks.Remove(int.Parse(p[1]), out var gone) && gone.model != null) Destroy(gone.model);
                    break;
                case "SHOT":
                    if (p.Length > 7 && squadRounds.Count > 0 && squadRounds.Remove(int.Parse(p[7]), out var round) && round.squad != null)
                        round.squad.TracerSeen(round.trooper);
                    Vector3 shotAt = World(p, 1), shotVelocity = Vector(p, 4);
                    combat.Projectile(shotAt, shotVelocity, p.Length > 7 ? int.Parse(p[7]) : -1,
                        p.Length > 8 ? p[8] : "", p.Length > 9 ? F(p[9]) : 1f);
                    if (p.Length > 8) SoundFlight(int.Parse(p[7]), p[8], shotAt, shotVelocity);
                    break;
                case "HIT":
                    var impact = Struck(p, 1);
                    if (Spectator) lastImpact = impact;
                    // Archived captures predate the original v3 effect events.
                    if (!nativeEffects)
                    {
                        combat.FallbackImpact(impact, true, false, frame);
                        scars.Hit(impact, "small", 1f, frame);
                    }
                    break;
                case "NOTICE":
                    notice = p[1];
                    if (notice.StartsWith("Cannot", StringComparison.Ordinal)) GameAudio.Ui("ui_gagal");
                    break;
                case "CARD": ReceiveCard(p); break;
                case "GHOST": ReceiveGhost(p); break;
                case "SITES": ReceiveSites(p); break;
                case "PATHS": ReceivePaths(p); break;
                case "PROD": ReceiveProduction(p); break;
                case "LOAD": ReceiveLoad(p); break;
                case "HUD": Hud = HudState.Parse(p); break;
                case "END":
                    snapshots++;
                    if (departingScouts.Count != 0)
                        foreach (int expiredScout in departingScouts.Where(x => frame - x.Value.frame > 12).Select(x => x.Key).ToArray())
                            departingScouts.Remove(expiredScout);
                    if (departedSquads.Count != 0)
                        foreach (int past in departedSquads.Where(x => frame - x.Value.Frame > 12).Select(x => x.Key).ToArray())
                            if (departedSquads.Remove(past, out var alive) && alive.Squad != null) alive.Squad.Leave();
                    if (firstUnitsAt < 0f && units.Count > 0) firstUnitsAt = Time.unscaledTime;
                    bool changed = false;
                    foreach (int unitId in units.Where(entry => entry.Value.Seen != frame).Select(entry => entry.Key).ToArray())
                    {
                        var removed = units[unitId];
                        SetCovered(removed, false);   // the fall or the bodies outlive the icon
                        if (removed.Hatch != null)
                        {
                            OpenHatch(removed, false);
                            lifts.Remove(removed);
                            foreach (var rider in units.Values) if (rider.Host == removed) rider.Host = null;
                        }
                        if (VehicleFx(removed))
                            departingScouts[unitId] = (ScoutPose(removed), frame);
                        if (removed.Squad != null) departedSquads[unitId] = (frame, removed.Squad);
                        if (removed.Infantry != null && removed.Infantry.Dying && removed.Visible)
                        {
                            removed.Hit.enabled = false;
                            removed.Infantry.PlayDeath();
                        }
                        else if (!Linger(unitId, removed)) Destroy(removed.Model.gameObject);
                        if (!float.IsNaN(removed.Floor)) terrain.LeaveGround(removed.Footprint);
                        if (units[unitId].Blip != null) Destroy(units[unitId].Blip);
                        units.Remove(unitId);
                        changed |= selection.Remove(unitId);
                        if (unitId == builder) building = 0;
                    }
                    combat.EndSnapshot();
                    UpdateBeams();
                    SyncIronDeposits();
                    if (changed) RefreshSelection();
                    break;
            }
        }

        // Keeps the model of a unit that is gone from the match for the blast that destroyed it. False: remove it now.
        private bool Linger(int id, Unit unit)
        {
            bool heard = felled.Remove(id, out var death), structure = unit.Definition != null && unit.Definition.Speed <= 0f;
            if (!combat.Recorded || !unit.Visible || unit.Build < 1f || !structure && !VehicleFx(unit)) return false;
            unit.Hit.enabled = false;
            float height = unit.Hit.size.y, slab = height;
            if (unit.Hatch != null)   // its posts and open leaves stand far above that
                foreach (var part in unit.Model.GetComponentsInChildren<MeshRenderer>()) height = Mathf.Max(height, part.bounds.max.y - unit.Model.position.y);
            var model = new Leaving
            {
                Id = id, Model = unit.Model, Place = unit.Model.position, Turn = unit.Model.rotation, Height = height, Slab = slab,
                Building = structure, Gone = combat.Clock + .25f,
            };
            leaving.Add(model);
            if (heard) Fell(model, death.Clock, death.Size);
            return true;
        }

        // A unit that comes back out of the fog at once: what still stands where it was last seen goes now, or it would be there twice.
        private void ComeBack(int id)
        {
            for (int i = leaving.Count - 1; i >= 0; i--)
            {
                if (leaving[i].Id != id || leaving[i].Dead) continue;
                if (leaving[i].Model != null) Destroy(leaving[i].Model.gameObject);
                leaving.RemoveAt(i);
            }
            if (departedSquads.Remove(id, out var gone) && gone.Squad != null) gone.Squad.Leave();
        }

        // size: footprint of a building (m), or the bulk of a vehicle (CombatEffects.DeathOf).
        private static void Fell(Leaving model, float clock, float size)
        {
            model.Dead = true;
            if (!model.Building)
            {
                model.Gone = clock + CombatEffects.DeathOf(size, 1f).Class switch { 0 => .07f, 1 => .10f, _ => .13f };
                return;
            }
            model.Rate = CombatEffects.CollapseOf(size).Rate * 30f;    // frames of the recording per second
            (model.Blast, model.Gone) = (clock, clock + 18f / model.Rate);
            model.Axis = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.right;
        }

        private void UpdateLeaving()
        {
            for (int i = leaving.Count - 1; i >= 0; i--)
            {
                var model = leaving[i];
                if (model.Model == null || combat.Clock >= model.Gone)
                {
                    if (model.Model != null) Destroy(model.Model.gameObject);
                    leaving.RemoveAt(i);
                }
                else if (model.Blast >= 0f)
                {
                    // Gives way slowly, then drops with a lean. A slab would be gone before the dust is over it: that one falls faster and faster.
                    float at = (combat.Clock - model.Blast) * model.Rate, fall = Mathf.Clamp01((at - 8f) / 9f);
                    if (model.Slab < model.Height) fall *= fall;
                    float drop = Mathf.Lerp(.22f * model.Slab * Mathf.InverseLerp(2f, 8f, at), 1.02f * model.Height, fall);
                    model.Model.SetPositionAndRotation(model.Place + Vector3.down * drop,
                        Quaternion.AngleAxis(7f * Mathf.InverseLerp(2f, 17f, at), model.Axis) * model.Turn);
                }
            }
        }

        private static TrackedVehicleMotion.Rig RigFor(Definition def) => def.Rig ??= new TrackedVehicleMotion.Rig
        {
            ChassisParts = new[] { "badan" },
            Barrel = def.Key == LightTank ? "laras" : null,
            RecoilDistance = .18f,
            RecoilAttack = .04f,
            RecoilReturn = .18f
        };

        private void SwitchMotionMode(bool useUnity)
        {
            if (unityMotion == useUnity) return;
            unityMotion = useUnity;
            foreach (var unit in units.Values)
            {
                if (unit.TrackedMotion != null)
                {
                    foreach (var part in unit.TrackedMotion.DriveParts) unit.Poses.Remove(part);
                    unit.TrackedMotion.SetMode(useUnity);
                }
                if (unit.WalkerMotion != null)
                {
                    foreach (var part in unit.WalkerMotion.DriveParts) unit.Poses.Remove(part);
                    unit.WalkerMotion.SetMode(useUnity);
                }
                if (unit.RobotGait != null)
                {
                    if (useUnity) foreach (var part in unit.RobotGait.DriveParts) unit.Poses.Remove(part);
                    unit.RobotGait.SetMode(useUnity);
                }
            }
        }

        private Vector3 World(string[] values, int index) =>
            new(F(values[index]) / 8f - terrain.HalfWidth, F(values[index+1]) / 8f - (float.IsNaN(groundBias) ? 0f : groundBias),
                F(values[index+2]) / 8f - terrain.HalfDepth);

        // A place on a unit in Recoil -> the same place on the unit as drawn: next to a building it stands higher or lower and
        // tilts another way, because the drawn ground was levelled there.
        private Vector3 OnDrawn(Unit unit, Vector3 at)
        {
            if (!terrain.LevelsGround) return at;
            if (!float.IsNaN(unit.Floor))
            {
                at.y += unit.Floor - (terrain.NaturalHeight(unit.Position) + unit.BiasOffset - (float.IsNaN(groundBias) ? 0f : groundBias));
                return at;
            }
            float yaw = unit.Rotation.eulerAngles.y;
            var drawn = Stand(unit, unit.Position, yaw, false);
            var made = Stand(unit, unit.Position, yaw, true);
            if (drawn == made) return at;
            Vector3 foot = unit.Position;
            foot.y = made.Y;
            at = Quaternion.Inverse(Quaternion.Euler(made.Pitch, yaw, made.Roll)) * (at - foot);
            foot.y = drawn.Y;
            return foot + Quaternion.Euler(drawn.Pitch, yaw, drawn.Roll) * at;
        }

        // Where something hit: next to a building the drawn ground lies a little above or below Recoil's.
        private Vector3 Struck(string[] values, int index)
        {
            var at = World(values, index);
            at.y += terrain.GroundShift(at);
            return at;
        }

        // Metres around the pivot that a model covers on the ground: everything lower than half a metre. Mostly less than its
        // footprint, but the Iron Extractor is 10 m wide on 8 m.
        private Rect GroundCover(Definition def)
        {
            if (def.Covered is Rect known) return known;
            var min = Vector2.zero;
            var max = Vector2.zero;
            foreach (var filter in LoadModel(ModelKey(def)).GetComponentsInChildren<MeshFilter>(true))
                foreach (var vertex in filter.sharedMesh.vertices)
                {
                    var p = filter.transform.localPosition + vertex;
                    if (p.y > .5f) continue;
                    min = Vector2.Min(min, new Vector2(p.x, p.z));
                    max = Vector2.Max(max, new Vector2(p.x, p.z));
                }
            def.Covered = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            return def.Covered.Value;
        }

        // The ground under a building in sight becomes level (BuildingGround). It glides there while the building goes up in view.
        private void SettleGround(Unit unit)
        {
            var def = unit.Definition;
            if (!float.IsNaN(unit.Floor) || !unit.Visible || !terrain.LevelsGround || def.Footprint.x <= 0f || def.Speed > 0f || Mobile(def.Key)) return;
            var cover = GroundCover(def);
            Vector3 a = unit.Rotation * new Vector3(cover.xMin, 0f, cover.yMin), b = unit.Rotation * new Vector3(cover.xMax, 0f, cover.yMax);
            var size = Mathf.Abs((unit.Rotation * Vector3.forward).x) > .7f ? new Vector2(def.Footprint.y, def.Footprint.x) : def.Footprint;
            var at = Planar(unit.Position);
            unit.Footprint = new Rect(at - size * .5f, size);
            unit.Floor = terrain.LevelGround(unit.Footprint, Rect.MinMaxRect(at.x + Mathf.Min(a.x, b.x), at.y + Mathf.Min(a.z, b.z),
                at.x + Mathf.Max(a.x, b.x), at.y + Mathf.Max(a.z, b.z)), unit.Build < 1f && SquadTroopers.InView(unit.Position));
            unit.Settled = false;
        }

        // Puts a unit on the Unity terrain. Vehicles tilt with the ground under their footprint, walkers stay upright, and
        // buildings stand on the ground levelled for them (older maps: on the lowest footprint corner, so no edge floats).
        private void Seat(Unit unit, float deltaTime)
        {
            var t = unit.Model;
            Vector3 p = t.position;
            if (!float.IsNaN(unit.Floor))
            {
                p.y = unit.Floor;
                t.position = p;
                return;
            }
            float yaw = t.eulerAngles.y;
            if (!Mobile(unit.Definition.Key))
            {
                var heading = Quaternion.Euler(0f, yaw, 0f);
                Vector3 size = unit.Hit.size;
                Vector3 forward = heading * Vector3.forward * Mathf.Max(.5f, size.z * .4f);
                Vector3 right = heading * Vector3.right * Mathf.Max(.5f, size.x * .4f);
                p.y = Mathf.Min(terrain.SurfaceHeight(p), Mathf.Min(
                    Mathf.Min(terrain.SurfaceHeight(p + forward - right), terrain.SurfaceHeight(p + forward + right)),
                    Mathf.Min(terrain.SurfaceHeight(p - forward - right), terrain.SurfaceHeight(p - forward + right))));
                t.position = p;
                return;
            }
            float pitch, roll;
            (p.y, pitch, roll) = Stand(unit, p, yaw, false);
            // On the lift that brings it up; the plate is 5 cm below the lift's pivot. Finished before the lift was up: the last bit alone.
            if (unit.Host != null) unit.Sunk = Mathf.Min(0f, unit.Host.Hatch.Lift.position.y - .05f - p.y);
            else if (unit.Sunk < 0f) unit.Sunk = Mathf.MoveTowards(unit.Sunk, 0f, 4f * deltaTime);
            p.y += unit.Sunk;
            if (unit.Squad != null) unit.Squad.Sunk = unit.Sunk;
            if (unit.Definition.Gait != null || unit.RobotGait != null)
            {
                t.position = p;
                return;
            }
            float follow = unit.Grounded ? 1f - Mathf.Exp(-12f * deltaTime) : 1f;
            unit.SlopePitch = Mathf.Lerp(unit.SlopePitch, pitch, follow);
            unit.SlopeRoll = Mathf.Lerp(unit.SlopeRoll, roll, follow);
            unit.Grounded = true;
            t.SetPositionAndRotation(p, Quaternion.Euler(unit.SlopePitch, yaw, unit.SlopeRoll));
        }

        // Height and tilt (degrees) of a unit that moves, at p on the drawn ground or on the map as made (Recoil's ground).
        private (float Y, float Pitch, float Roll) Stand(Unit unit, Vector3 p, float yaw, bool made)
        {
            float Height(Vector3 at) => made ? terrain.NaturalHeight(at) : terrain.SurfaceHeight(at);
            float center = Height(p);
            if (unit.Definition.Gait != null || unit.RobotGait != null) return (center, 0f, 0f);
            var heading = Quaternion.Euler(0f, yaw, 0f);
            Vector3 size = unit.Hit.size;
            Vector3 forward = heading * Vector3.forward * Mathf.Max(.5f, size.z * .4f);
            Vector3 right = heading * Vector3.right * Mathf.Max(.5f, size.x * .4f);
            float frontLeft = Height(p + forward - right), frontRight = Height(p + forward + right);
            float backLeft = Height(p - forward - right), backRight = Height(p - forward + right);
            return (Mathf.Max(center, (frontLeft + frontRight + backLeft + backRight) * .25f),
                -Mathf.Atan((frontLeft + frontRight - backLeft - backRight) / (4f * forward.magnitude)) * Mathf.Rad2Deg,
                Mathf.Atan((frontRight + backRight - frontLeft - backLeft) / (4f * right.magnitude)) * Mathf.Rad2Deg);
        }

        private static Vector3 Vector(string[] values, int index) =>
            new(F(values[index]), F(values[index + 1]), F(values[index + 2]));

        // Vehicles and robots share the Scout F1 hit and death effect (user 2026-12-19); squads, infantry and
        // buildings keep their own.
        private static bool VehicleFx(Unit unit) =>
            unit != null && unit.Visible && unit.Squad == null && unit.Infantry == null && unit.Definition != null
            && unit.Definition.Speed > 0f && unit.Parts != null;

        private CombatEffects.ScoutPose ScoutPose(Unit unit)
        {
            if (unit.PosesStale) PoseNow(unit);
            // The scout's baked breakup (hull plates) is no longer used: every unit throws its own charred parts.
            return new(unit.Model, unit.Parts, TeamColor(unit.Team), false,
                unit.Definition.Key.EndsWith("_t2_f1"));
        }

        // The end of the drawn barrel a round leaves. The Raider Car has a gun on each side: the one nearer to the shot. The Heavy Robot
        // F2 has a machine gun on its right arm, a shotgun on the left one, and rocket tubes on the roof; the Anti-Armour Mech F2 has
        // only tubes.
        private static Vector3 DrawnMuzzle(Unit shooter, Vector3 shot, string style)
        {
            if (style.StartsWith("roket", StringComparison.Ordinal) && shooter.Parts.ContainsKey("roket_1"))
            {
                var (nearest, best) = (shot, 1f);
                for (int i = 1; shooter.Parts.TryGetValue("roket_" + i, out var tube); i++)
                {
                    float away = (tube.position - shot).sqrMagnitude;
                    if (away < best) (nearest, best) = (tube.position, away);
                }
                return nearest;
            }
            if (shooter.Parts.TryGetValue("moncong_kiri", out var left) && shooter.Parts.TryGetValue("moncong_kanan", out var right))
                return (style == "gentel" ? left : right).position;
            if (!shooter.Parts.TryGetValue("moncong", out var first)) return shot;
            return shooter.Parts.TryGetValue("moncong_2", out var second)
                && (second.position - shot).sqrMagnitude < (first.position - shot).sqrMagnitude ? second.position : first.position;
        }

        internal Action<string[]> TestCombatEvent;   // editor check: every effect event as Recoil sent it
        internal (int Shooter, Vector3 Drawn, Vector3 Native) TestMuzzle;   // editor check: where the last flash was put
        private void ReceiveCombatEffect(string[] p)
        {
            TestCombatEvent?.Invoke(p);
            int seed = int.Parse(p[1]);
            switch (p[2])
            {
                case "v2_muzzle":
                    bool rapidGun = units.TryGetValue(int.Parse(p[10]), out var shooter) && RapidGuns.Contains(shooter.Definition.Key);
                    if (shooter != null && !rapidGun) shooter.LaunchSnapshot = frame;
                    // A squad's burst comes out of its troopers' guns, one trooper per shot.
                    // Each shot leaves the barrel of the trooper firing it; its tracer joins Recoil's real path by the
                    // end of the weapon's range. The same for a unit that stands on ground levelled for a building (OnDrawn).
                    Vector3 source = World(p, 3), muzzle = source;
                    int trooperIndex = -1;
                    int explicitSlot = p.Length > 15 && int.TryParse(p[15], out int parsedSlot) ? parsedSlot : -1;
                    // Launcher with a magazine (Bazooka F2): "T" and the tube the rocket leaves from.
                    int tube = p.Length > 16 && p[16].Length == 2 && p[16][0] == 'T' ? p[16][1] - '0' : 0;
                    bool squadShot = shooter?.Squad != null && shooter.Squad.Shot(Vector(p, 6), source, out muzzle, out trooperIndex, explicitSlot, tube);
                    if (squadShot)
                    {
                        if (squadRounds.Count > 4000) squadRounds.Clear();
                        squadRounds[int.Parse(p[13])] = (shooter.Squad, trooperIndex);
                    }
                    Vector3 shift = squadShot || shooter == null ? Vector3.zero : OnDrawn(shooter, source) - source;
                    if (shift.magnitude < .03f) shift = Vector3.zero;
                    if (!squadShot)
                        muzzle = shooter?.Infantry != null || rapidGun && shooter.Visible && !shooter.PosesStale
                            ? DrawnMuzzle(shooter, source + shift, p[14]) : source + shift;
                    shooter?.Infantry?.Fire();
                    if (p[14] == "gentel" && shooter != null)
                    {
                        // Eight pellets leave in the same frame: one shot, eight tracers.
                        bool first = shooter.LastPelletFrame != int.Parse(p[11]);
                        shooter.LastPelletFrame = int.Parse(p[11]);
                        if (!first)
                        {
                            combat.Pellet(int.Parse(p[13]), muzzle, F(p[9]));
                            combat.OffsetProjectile(int.Parse(p[13]), muzzle - source, Mathf.Max(8f, shooter.Definition.Range));
                            break;
                        }
                    }
                    bool rotary = p.Length > 16 && p[16] == "rotary";
                    SoundShot(p, shooter, trooperIndex, muzzle);
                    bool roketT2F2 = p[14] == "roket_t2" && shooter?.Definition?.Key == "artileri_roket_t2_f2";
                    if (p[14] == "roket_t2" && shooter != null)
                    {
                        // One baked launch per salvo (F1: 15 rockets, F2: 12 rockets, 0.2 s apart); next salvo 20 s later.
                        int salvoFrame = int.Parse(p[11]);
                        if (salvoFrame - shooter.LastSalvoFrame > 45 && shooter.Visible)
                            combat.RocketLaunch(shooter.Model, roketT2F2);
                        shooter.LastSalvoFrame = salvoFrame;
                    }
                    bool bazooka = squadShot && p[14] == "roket";
                    bool podRocket = !bazooka && shooter?.Definition != null
                        && (p[14] == "roket" || p[14] == "roket_kecil")
                        && PodRocketUnits.Contains(shooter.Definition.Key);
                    bool tubeRocket = p[14] == "roket_kecil" && shooter?.Definition != null && TubeRocketUnits.Contains(shooter.Definition.Key);
                    var vent = squadShot ? shooter.Squad.Vent : null;   // its fire comes out at the rear, as in the Blender demo
                    bool mechRocket = p[14] == "roket_mech";            // out of the rear of its pod too
                    Transform rocketBox = null;                         // and of the box of the Rocket Artillery F2, along its tubes
                    if (roketT2F2 && shooter.Parts.TryGetValue("pod", out rocketBox) && shooter.PosesStale) PoseNow(shooter);
                    string muzzleStyle = roketT2F2 ? "roket_t2_f2" : bazooka ? vent != null ? "bazooka_f2" : "bazooka" : podRocket ? "roket_pod"
                        : tubeRocket ? "roket_tabung" : p[14];
                    float muzzleScale = podRocket
                        ? (shooter.Definition.Key == "tank_mbt_t2_f1" ? 1.12f : .88f)
                        : F(p[9]);
                    int cannonTier = CannonTierOf(shooter?.Definition?.Key, muzzleStyle);
                    combat.Muzzle(int.Parse(p[13]), muzzle, rocketBox != null ? rocketBox.forward : Vector(p, 6), muzzleScale, muzzleStyle, seed,
                        squadShot ? .12f : rotary || rapidGun ? .25f : 1f, cannonTier, rapid: shooter?.Definition?.Key == "riot_tank", light: rapidGun ? .22f : 1f,
                        vent: vent != null ? vent.position : mechRocket ? muzzle - Vector(p, 6).normalized * CombatEffects.MechPod
                            : rocketBox != null ? muzzle - rocketBox.forward * CombatEffects.RocketBox : null);
                    if (shooter != null) TestMuzzle = (shooter.Id, muzzle, source);
                    if (p[14] == "gentel" || tubeRocket || mechRocket) shift = muzzle - source;
                    if (shift != Vector3.zero)
                        combat.OffsetProjectile(int.Parse(p[13]), shift, Mathf.Max(8f, shooter.Definition.Range));
                    if (squadShot)
                    {
                        // Recoil starts the shot at the trooper's hit box (a few tenths of a metre from the barrel).
                        // The gap closes over the weapon's range: the tracer is a straight line out of the barrel.
                        // Closing it within 3 m was invisible: a round is already ~4 m out by its first snapshot.
                        combat.OffsetProjectile(int.Parse(p[13]), muzzle - source, Mathf.Max(8f, shooter.Definition.Range));
                        Vector3 aim = Vector(p, 6);
                        SquadLog.Write($"squad {p[10]} projectile {p[13]} recoilMuzzle=({source.x:0.0},{source.y:0.0},{source.z:0.0}) " +
                                       $"dir=({aim.x:0.00},{aim.y:0.00},{aim.z:0.00}) offset={(muzzle - source).magnitude:0.0}m");
                    }
                    break;
                case "laser":
                    // Sniper Mech F1 (recoil_unity_faction2_fx.lua): owner, Recoil muzzle xyz, hit xyz. The beam starts
                    // at the Unity `moncong` when the shooter shows, else at Recoil's muzzle.
                    {
                        Transform laserMuzzle = null;
                        if (units.TryGetValue(int.Parse(p[3]), out var laserShooter) && laserShooter.Visible)
                        {
                            laserShooter.KeepPosed = true;
                            if (laserShooter.PosesStale) PoseNow(laserShooter);
                            laserShooter.Parts.TryGetValue("moncong", out laserMuzzle);
                        }
                        lasers?.Fire(laserMuzzle, World(p, 4), Struck(p, 7));
                        SoundLaser(laserMuzzle != null ? laserMuzzle.position : World(p, 4), World(p, 7));
                    }
                    break;
                case "rel":
                    // Railgun (recoil_unity_faction2_fx.lua, recoil_tembus.lua): owner, weapon, muzzle, end, frame, what it met (0
                    // nothing, 1 a unit or building, 2 open ground, 3 a house of the map), size of the hit, look. It arrives at once:
                    // no projectile, one event per shot.
                    {
                        int met = int.Parse(p[12]);
                        bool heavySlug = p.Length > 14 && p[14] == "berat";
                        Vector3 railFrom = World(p, 5), railTo = met == 0 ? World(p, 8) : Struck(p, 8);
                        RailGunParts railGun = null;
                        if (units.TryGetValue(int.Parse(p[3]), out var railShooter) && railShooter.Visible && railShooter.Rail != null)
                        {
                            if (railShooter.PosesStale) PoseNow(railShooter);
                            railGun = railShooter.Rail;
                            // The long gun of the Heavy Tank reaches over a target right in front of it: then the line starts at the gun.
                            if (!heavySlug || (railGun.Muzzle.position - railFrom).sqrMagnitude < 2.25f) railFrom = railGun.Muzzle.position;
                        }
                        combat.RailShot(railGun, railFrom, railTo, met == 0, seed, heavySlug);
                        int railBlast = BlastOf(p, 13, 20);
                        bool railStone = false;
                        if (met == 2)
                        {
                            if (!combat.GroundHit(railTo, railBlast, seed)) combat.FallbackImpact(railTo, false, true, seed);
                            scars.Hit(railTo, ScarOf(railBlast), 1f, seed);
                        }
                        else if (met == 1)
                        {
                            var struck = ClassifyImpactTarget(railTo, out Vector3 railNormal, out railStone, out bool railTrooper);
                            if (!combat.SurfaceImpact(-1, railTo, railNormal, railTo - railFrom, 1f, railStone, seed,
                                CombatEffects.ImpactClass.Meriam, struck, railBlast, railTrooper))
                                combat.FallbackImpact(railTo, false, false, seed);
                            combat.RailSplinters(railTo, railTo - railFrom, seed, heavySlug ? 34 : 22);
                        }
                        else if (met == 3)
                        {
                            railStone = true;
                            combat.WallHit(-1, railTo, railTo - railFrom, 1f, seed, CombatEffects.ImpactClass.Meriam, railBlast);
                        }
                        SoundRail(int.Parse(p[4]), railShooter, railFrom, railTo, met == 3 ? 1 : met, railStone);
                    }
                    break;
                case "tembus":
                    // A slug went through a body and flew on (recoil_tembus.lua): owner, weapon, where it went in, its direction, the
                    // way through (elmos), unit, trooper or -1, frame, size of the hit. One event per body, before the "rel" of the shot.
                    {
                        Vector3 wayIn = Struck(p, 5), along = Vector(p, 8).normalized;
                        bool man = int.Parse(p[13]) >= 0;
                        var hole = ClassifyImpactTarget(wayIn, out Vector3 holeNormal, out _, out _);
                        int holeSeed = seed + int.Parse(p[12]) * 7 + int.Parse(p[13]);
                        // A shell would burst here; a slug that leaves a soldier behind only strikes sparks off him.
                        if (!combat.SurfaceImpact(-1, wayIn, holeNormal, along, man ? .45f : 1f, false, holeSeed,
                            man ? CombatEffects.ImpactClass.Senapan : CombatEffects.ImpactClass.Meriam, hole, man ? 0 : BlastOf(p, 15, 30), man))
                            combat.FallbackImpact(wayIn, man, false, holeSeed);
                        combat.RailSplinters(wayIn + along * (F(p[11]) / 8f), -along, holeSeed, man ? 12 : 30);
                        SoundPierce(int.Parse(p[4]), wayIn, man);
                    }
                    break;
                case "rts_benturan":
                    int surfaceProj = int.Parse(p[7]);
                    Vector3 surfaceHit = Struck(p, 4);
                    float surfaceScale = F(p[9]);
                    combat.FinishProjectile(surfaceProj, surfaceHit);
                    if (p.Length > 12 && p[12] == "wall")
                    {
                        SoundHit(surfaceProj, surfaceHit, false, true, surfaceScale < .6f);
                        combat.WallHit(surfaceProj, surfaceHit, new Vector3(F(p[10]), 0, F(p[11])), surfaceScale, seed, p[3] == "artileri"
                            ? CombatEffects.ImpactClass.Artileri : surfaceScale < .6f ? CombatEffects.ImpactClass.Senapan : CombatEffects.ImpactClass.Meriam, BlastOf(p, 13, 0));
                        break;
                    }
                    bool openGround = p[3] != "baja" && p.Length > 12 && p[12] == "true";
                    if (openGround)
                    {
                        SoundHit(surfaceProj, surfaceHit, true, false, surfaceScale < .6f);
                        int shellBlast = BlastOf(p, 13, p[3] == "artileri" ? 40 : 30);
                        if (!combat.GroundHit(surfaceHit, shellBlast, seed)
                            && !combat.GroundImpact(surfaceHit, p[3] == "artileri" ? 1.1f : .85f * surfaceScale))
                            combat.Impact(p[3], surfaceHit, new Vector3(F(p[10]), 0, F(p[11])), surfaceScale, seed);
                        scars.Hit(surfaceHit, ScarOf(shellBlast), 1f, seed);
                    }
                    else
                    {
                        var scout = ClassifyImpactTarget(surfaceHit, out Vector3 surfNorm, out bool isBldg, out bool trooper);
                        SoundHit(surfaceProj, surfaceHit, false, isBldg, surfaceScale < .6f);
                        var fallbackKind = p[3] == "artileri"
                            ? CombatEffects.ImpactClass.Artileri
                            : surfaceScale < .6f ? CombatEffects.ImpactClass.Senapan : CombatEffects.ImpactClass.Meriam;
                        if (!combat.SurfaceImpact(surfaceProj, surfaceHit, surfNorm, new Vector3(F(p[10]), 0, F(p[11])),
                            surfaceScale, isBldg, seed, fallbackKind, scout, BlastOf(p, 13, 0), trooper))
                            combat.Impact(p[3], surfaceHit, new Vector3(F(p[10]), 0, F(p[11])), surfaceScale, seed);
                    }
                    break;
                case "v2_impact":
                    int projectile = int.Parse(p[6]);
                    Vector3 hit = Struck(p, 3);
                    bool small = p[7] == "true", ground = p[8] == "true";
                    combat.FinishProjectile(projectile, hit);
                    if (p.Length > 10 && p[10] == "wall")
                    {
                        SoundHit(projectile, hit, false, true, small);
                        combat.WallHit(projectile, hit, Vector3.zero, small ? .45f : 1f, seed,
                            small ? CombatEffects.ImpactClass.Senapan : CombatEffects.ImpactClass.Meriam, BlastOf(p, 11, 0));
                        break;
                    }
                    bool openTerrain = ground && p.Length > 10 && p[10] == "true";
                    if (openTerrain)
                    {
                        SoundHit(projectile, hit, true, false, small);
                        int blast = BlastOf(p, 11, small ? 0 : 20);
                        if (!combat.GroundHit(hit, blast, seed)
                            && !combat.GroundImpact(hit, combat.GroundImpactScale(projectile, small))
                            && !combat.RocketImpact(projectile, hit, seed))
                            combat.FallbackImpact(hit, small, ground, seed);
                        if (blast >= 10) scars.Hit(hit, ScarOf(blast), 1f, seed);   // bullets only raise dust
                    }
                    else
                    {
                        var scout = ClassifyImpactTarget(hit, out Vector3 surfNorm, out bool isBldg, out bool trooper);
                        SoundHit(projectile, hit, false, isBldg, small);
                        var fallbackKind = small ? CombatEffects.ImpactClass.Senapan : CombatEffects.ImpactClass.Meriam;
                        if (!combat.SurfaceImpact(projectile, hit, surfNorm, Vector3.zero, small ? .45f : 1f,
                            isBldg, seed, fallbackKind, scout, BlastOf(p, 11, 0), trooper) && !combat.RocketImpact(projectile, hit, seed))
                            combat.FallbackImpact(hit, small, ground, seed);
                    }
                    break;
                case "v2_hit_unit":
                    int artProj = int.Parse(p[12]);
                    Vector3 artHit = Struck(p, 3);
                    combat.FinishProjectile(artProj, artHit);
                    if (p.Length > 14 && p[14] == "wall")
                    {
                        SoundHit(artProj, artHit, false, true, false);
                        combat.WallHit(artProj, artHit, Vector(p, 9), 1f, seed, CombatEffects.ImpactClass.Artileri, BlastOf(p, 13, 40));
                        break;
                    }
                    var artScout = ClassifyImpactTarget(artHit, out _, out bool artBldg, out bool artTrooper);
                    SoundHit(artProj, artHit, false, artBldg, false);
                    if (!combat.SurfaceImpact(artProj, artHit, Vector(p, 6), Vector(p, 9), 1f, artBldg, seed,
                        CombatEffects.ImpactClass.Artileri, artScout, BlastOf(p, 13, 40), artTrooper))
                        combat.ArtilleryUnitImpact(artHit, Vector(p, 6), Vector(p, 9), seed);
                    break;
                case "v2_death":
                    bool building = p[9] == "true";
                    // Faction 1 T2 machines carry the secret energy core: teal paket-5 blast.
                    bool known = int.TryParse(p[7], out int deadId) & units.TryGetValue(deadId, out var dying);
                    // A squad has no vehicle blast: its last troopers fall or explode one by one (SquadTroopers).
                    if (known && dying.Squad != null) { dying.Squad.Health(0f, 1f); break; }
                    if (!known && departedSquads.Remove(deadId, out var fallen))
                    {
                        if (fallen.Squad != null) fallen.Squad.Health(0f, 1f);
                        break;
                    }
                    if (known && dying.Infantry != null) { dying.Infantry.Dying = true; SoundTrooperDeath(World(p, 3)); break; }
                    SoundDeath(known ? dying : null, World(p, 3), F(p[6]), building);
                    if (leaving.Find(m => m.Id == deadId && !m.Dead) is { } stays) Fell(stays, combat.Clock, F(p[building ? 10 : 6]));
                    else if (known) felled[deadId] = (combat.Clock, F(p[building ? 10 : 6]));
                    if (!building)
                    {
                        CombatEffects.ScoutPose pose = default;
                        if (known && VehicleFx(dying)) pose = ScoutPose(dying);
                        else if (!known && departingScouts.Remove(deadId, out var previous)) pose = previous.pose;
                        if (combat.ScoutDeath(pose, seed, F(p[6])))
                        {
                            scars.Hit(pose.Position, "scout", combat.Recorded
                                ? CombatEffects.DeathOf(F(p[6]), pose.Size).Scorch / 3.1f : pose.Baked ? 1f : pose.Size, seed);
                            break;
                        }
                    }
                    else scars.Hit(World(p, 3), "bangunan", CombatEffects.CollapseOf(F(p[10])).Scale, seed);
                    bool energy = known && dying.Definition != null && dying.Definition.Key.EndsWith("_t2_f1");
                    combat.Death(World(p, 3), building ? .55f * F(p[10]) : 3.8f * F(p[6]), building, seed, energy);
                    break;
            }
        }

        // What a round has struck: the visible parts of a vehicle or of an armoured trooper, for sparks on their surface.
        private Dictionary<string, Transform> ClassifyImpactTarget(Vector3 point, out Vector3 normal, out bool isBuilding, out bool trooper)
        {
            normal = Vector3.up;
            isBuilding = trooper = false;
            float bestDist = 4.5f * 4.5f;
            Unit best = null;
            foreach (var u in units.Values)
            {
                if (u.Hit == null) continue;
                Bounds b = u.Hit.bounds;
                Vector3 closest = b.ClosestPoint(point);
                float d2 = (closest - point).sqrMagnitude;
                // A squad's box spans the ground between its troopers as well.
                if (u.Squad != null && d2 < bestDist) d2 = Mathf.Max(d2, u.Squad.Near(point));
                if (d2 < bestDist)
                {
                    bestDist = d2;
                    best = u;
                    if (d2 < .01f) break;
                }
            }
            if (best == null) return null;
            isBuilding = best.Definition != null && best.Definition.Speed <= 0f;
            Bounds bounds = best.Hit.bounds;
            Vector3 fromCenter = point - bounds.center;
            if (point.y >= bounds.max.y - Mathf.Min(.8f, bounds.size.y * .22f))
            {
                Vector3 h = new(fromCenter.x, 0f, fromCenter.z);
                normal = (Vector3.up + (h.sqrMagnitude > .01f ? h.normalized * .25f : Vector3.zero)).normalized;
            }
            else
            {
                Vector3 flat = new(fromCenter.x, 0f, fromCenter.z);
                normal = flat.sqrMagnitude > .01f ? (flat.normalized + Vector3.up * .25f).normalized : Vector3.up;
            }
            if (best.Squad != null)
            {
                trooper = true;
                return best.Visible ? best.Squad.BodyAt(point) : null;
            }
            // The broad 4.5 m fallback above only estimates a normal. A nearby miss must never
            // snap onto a Scout. Test against its oriented selection box, including on slopes.
            return VehicleFx(best) && best.Hit.enabled
                && (best.Hit.ClosestPoint(point) - point).sqrMagnitude < .64f ? best.Parts : null;
        }

        private void ReceiveUnit(string[] p)
        {
            int id = int.Parse(p[1]), type = int.Parse(p[2]), team = int.Parse(p[3]);
            if (!definitions.TryGetValue(type, out var def)) return;
            Vector3 position = World(p, 4);
            float surface = terrain.SurfaceHeight(position);
            float bias = F(p[5]) / 8f - terrain.NaturalHeight(position);
            // A unit down in a shaft says nothing about the ground.
            var host = Mobile(def.Key) && F(p[10]) < 1f ? LiftUnder(position) : null;
            if (Mobile(def.Key) && host == null) groundBias = float.IsNaN(groundBias) ? bias : Mathf.Lerp(groundBias, bias, .02f);
            position.y = surface;
            if (def.Key == "ekstraktor_besi") occupiedDeposits.Add(Planar(position));
            Quaternion rotation = Quaternion.Euler(0f, F(p[7]) * (360f / 65536f), 0f);
            if (!units.TryGetValue(id, out var unit))
            {
                ComeBack(id);
                var model = Instantiate(LoadModel(ModelKey(def)), transform);
                model.name = def.Name + " " + id;
                model.SetActive(true);
                var hit = model.AddComponent<BoxCollider>();
                var renderers = model.GetComponentsInChildren<MeshRenderer>();
                Bounds bounds = new(Vector3.zero, Vector3.zero);
                foreach (var renderer in renderers)
                {
                    renderer.sharedMaterial = TeamMaterial(renderer.sharedMaterial, team);
                    bounds.Encapsulate(renderer.bounds);
                }
                hit.center = bounds.center;
                hit.size = Vector3.Max(bounds.size, Vector3.one);
                bool squad = def.Squad > 0;
                if (squad)
                {
                    // The model is only Recoil's aiming dummy; the click box covers the whole formation.
                    var area = def.CrewGun.Length > 0 ? SquadTroopers.CrewFootprint : SquadTroopers.Footprint(def.Squad, def.SquadWidth);
                    hit.center = new Vector3(area.center.x, 1.2f, area.center.y);
                    hit.size = new Vector3(area.width + 2f, 2.4f, area.height + 2f);
                    foreach (var renderer in renderers) renderer.enabled = false;
                }
                def.Shape ??= shapes[ModelKey(def)];
                var parts = new Dictionary<string, Transform>();
                foreach (Transform part in model.transform) parts[part.name] = part;
                if (def.Speed <= 0f) buildingBoxes.Add(hit);
                unit = units[id] = new Unit
                {
                    Id = id, Team = team, Model = model.transform, Hit = hit, Definition = def, Parts = parts,
                    Rail = RailGunParts.Of(parts, def.Key), Lock = LockParts.Of(parts), Hatch = Mobile(def.Key) ? null : Hatch.Of(parts)
                };
                if (unit.Hatch != null)
                {
                    lifts.Add(unit);
                    // Clicks and hits: the slab up to the shut leaves, without the shaft. Clicks also find what stands on it: Hatch.Raycast.
                    float top = unit.Hatch.Leaf.GetComponent<MeshRenderer>().bounds.max.y;
                    (hit.center, hit.size) = (new Vector3(hit.center.x, top * .5f, hit.center.z), new Vector3(hit.size.x, top, hit.size.z));
                }
                unit.Reach = hit.center.magnitude + hit.size.magnitude * .5f + (squad ? 8f : 0f);   // men wander off
                model.transform.SetPositionAndRotation(position, rotation);
                unit.Hatch?.Place();
                if (def.Key == LightTank && def.Rig == null)
                {
                    var archived = RigFor(def);
                    archived.Tracks.Add(ArchivedLightTrack("kanan", 10.141686f));
                    archived.Tracks.Add(ArchivedLightTrack("kiri", 10.141687f));
                }
                if (squad)
                {
                    var troopers = new GameObject($"{def.Name} {id} troopers").AddComponent<SquadTroopers>();
                    troopers.transform.SetParent(transform, false);
                    troopers.UnitId = id;
                    var slotKeys = new string[def.Squad];
                    var slotPrefabs = new GameObject[def.Squad];
                    for (int slot = 0; slot < def.Squad; slot++)
                    {
                        int kind = slot < def.SquadKinds.Length ? def.SquadKinds[slot] - 1 : 0;
                        string stem = kind >= 0 && kind < def.SquadModels.Length ? def.SquadModels[kind]
                            : def.SquadModels.Length > 0 ? def.SquadModels[0] : def.Key;
                        slotKeys[slot] = stem.Replace('-', '_');
                        slotPrefabs[slot] = LoadModel(slotKeys[slot]);
                    }
                    if (troopers.Configure(slotKeys, slotPrefabs, model.transform, terrain.SurfaceHeight,
                            InsideBuilding, material => TeamMaterial(material, team), id,
                            (at, trooperSeed, explodes) =>
                            {
                                if (!explodes) { combat.TrooperDeath(at, trooperSeed); SoundTrooperDeath(at); return; }
                                combat.TrooperBlast(at, trooperSeed);
                                scars.Hit(at, "prajurit", 1f, trooperSeed);
                                SoundTrooperBlast(at);
                            }, def.SquadWidth))
                    {
                        unit.Squad = troopers;
                        if (def.CrewGun.Length > 0)
                            troopers.Serve(def.CrewGun, LoadModel(def.CrewGun), material => TeamMaterial(material, team), new Vector3(-terrain.HalfWidth, 0f, -terrain.HalfDepth));
                        // The rocket in flight is the one that stood in the tube.
                        foreach (var prefab in slotPrefabs) combat.TubeRocket(prefab.transform, material => TeamMaterial(material, team));
                    }
                    else
                    {
                        Debug.LogWarning("Squad clips missing for " + def.Key);
                        Destroy(troopers.gameObject);
                        foreach (var renderer in renderers) renderer.enabled = true;
                    }
                }
                else if (def.InfantryModel.Length > 0)
                {
                    unit.Infantry = model.AddComponent<SoloInfantryMotion>();
                    unit.Infantry.Configure(parts, def.InfantryModel, def.Speed / 8f);
                }
                // Every legged robot (no tracks or tires) walks with the shared procedural gait.
                else if (MobileUnits.Contains(def.Key) && (def.Rig == null || def.Rig.Tracks.Count + def.Rig.Tires.Count == 0))
                {
                    var gait = model.AddComponent<RobotGait>();
                    var owner = unit;
                    if (gait.Configure(parts, def.Speed / 8f, terrain.SurfaceHeight, part => owner.Poses.ContainsKey(part), unityMotion))
                    {
                        unit.RobotGait = gait;
                        // A walk exported from the unit's Blender demo replaces the procedural one (played 1:1), for the
                        // keys in GaitClips (user 2026-12-09: both artillery robots, the procedural legs looked bad; both Raider Robots too).
                        var clip = GaitClips.Contains(def.Key) ? Resources.Load<TextAsset>("Faction2/Gaits/" + def.Key.Replace('_', '-')) : null;
                        if (clip != null && !gait.UseClip(clip.text)) Debug.LogWarning("Gait clip does not fit " + def.Key);
                    }
                    else
                        Destroy(gait);
                }
                // A squad replacing a robot (Rocket Robot -> Anti-Armour Squad, 2026-12-13) keeps that robot's rig and walk
                // data in Recoil; its troopers move by SquadTroopers, so the robot rigs never apply (the binding lookup by
                // unit key threw and dropped the Recoil session).
                if (def.Rig != null && unit.RobotGait == null && !squad && unit.Infantry == null)
                {
                    unit.TrackedMotion = model.AddComponent<TrackedVehicleMotion>();
                    unit.TrackedMotion.Configure(def.Rig, parts, modelBindings[def.Key], unityMotion);
                }
                if (def.Gait != null && unit.RobotGait == null && !squad && unit.Infantry == null)
                {
                    unit.WalkerMotion = model.AddComponent<WalkerMotion>();
                    unit.WalkerMotion.Configure(def.Gait, modelBindings[def.Key], parts, unityMotion);
                }
                unit.BuildingCycle = BuildingCycle.Create(def.Key, parts);
                if (!Spectator && !focusedBase && team == 0 && (FireTest ? def.Key == LightTank : def.Key is "inti_komando_f2" or "inti_komando"))
                {
                    terrain.Focus(position);
                    focusedBase = true;
                }
                // Slope test (Tools/prepare_recoil_live.py prepare_slope_walk): look at the first test walker.
                if (SlopeTest && !focusedSlope && team == 0 && def.Key == "robot_riot_f2")
                {
                    terrain.Focus(position);
                    focusedSlope = true;
                }
            }
            unit.Host = host;
            unit.BiasOffset = bias;
            unit.PreviousPosition = unit.Seen > 0 ? unit.Position : position;
            unit.PreviousRotation = unit.Seen > 0 ? unit.Rotation : rotation;
            unit.Seen = frame;
            unit.Position = position;
            unit.Rotation = rotation;
            float hp = F(p[8]);
            if (unit.Infantry != null)
            {
                unit.Infantry.Aiming = p.Length > 13 && p[13] == "1";
                if (unit.Build >= 1f && hp < unit.Hp) unit.Infantry.Hit();
            }
            unit.Hp = hp;
            unit.MaxHp = F(p[9]);
            unit.Build = F(p[10]);
            if (unit.Squad != null)
            {
                // On a lift the troopers show while it brings them up; the last thousandth of the work is done at the top.
                unit.Squad.Hidden = unit.Host != null ? unit.Veiled : unit.Build < 1f;
                if (p.Length > 12 && p[12].Length > 0)
                    unit.Squad.Offsets(p[12]);
                // UNIT precedes REGU. Construction HP is progress, never a casualty count.
                if (!unit.Squad.Hidden && p.Length <= 12)
                    unit.Squad.Health(unit.Hp, unit.MaxHp);
                if (unit.Roster != null) unit.Squad.Roster(unit.Roster);
                if (unit.Facing != null) unit.Squad.Facing(unit.Facing);
                if (unit.Magazines != null) unit.Squad.Magazines(unit.Magazines);
                if (unit.Crew != null) unit.Squad.Crewed(unit.Crew);
            }
            if (unit.Host == null) construction.Progress(unit.Model, unit.Build);
            SetVisible(unit, p.Length <= 11 || p[11] != "0");
            SettleGround(unit);
        }

        private void SetVisible(Unit unit, bool visible)
        {
            if (unit.Visible == visible) return;
            unit.Visible = visible;
            if (visible) unit.VisibleSince = frame;
            unit.Model.gameObject.SetActive(visible);
            if (!visible && unit.Blip == null)
            {
                var blip = new GameObject("Radar blip " + unit.Id).AddComponent<LineRenderer>();
                blip.transform.SetParent(transform, false);
                blip.sharedMaterial = blipMaterial;
                blip.useWorldSpace = false;
                blip.loop = true;
                blip.positionCount = 4;
                blip.widthMultiplier = .6f;
                blip.shadowCastingMode = ShadowCastingMode.Off;
                blip.receiveShadows = false;
                for (int i = 0; i < 4; i++)
                {
                    float angle = i * Mathf.PI * .5f;
                    blip.SetPosition(i, new Vector3(Mathf.Cos(angle) * 2.4f, .5f, Mathf.Sin(angle) * 2.4f));
                }
                unit.Blip = blip.gameObject;
            }
            if (unit.Blip != null) unit.Blip.SetActive(!visible);
            if (!visible && selection.Remove(unit.Id)) RefreshSelection();
        }

        // A squad's own Unity model is its first trooper type (Recoil's unit is only an aiming dummy).
        private static string ModelKey(Definition def) =>
            def.Squad > 0 && def.SquadModels.Length > 0 ? def.SquadModels[0].Replace('-', '_') :
            def.InfantryModel.Length > 0 ? def.InfantryModel : def.Key;

        // One copy of a model's material per team. A property block per renderer kept units out of the SRP Batcher.
        private readonly Dictionary<(Material, int), Material> teamMaterials = new();

        private Material TeamMaterial(Material source, int team)
        {
            team %= TeamColors.Length;
            if (source == null) return null;
            if (teamMaterials.TryGetValue((source, team), out var copy)) return copy;
            copy = new Material(source) { name = $"{source.name} team {team}" };
            copy.SetColor("_Team", TeamColors[team]);
            assets.Add(copy);
            return teamMaterials[(source, team)] = copy;
        }

        private GameObject LoadModel(string key)
        {
            if (prefabs.TryGetValue(key, out var prefab)) return prefab;
            string path = "Faction2/Models/" + key.Replace('_', '-');
            var source = Resources.Load<TextAsset>(path);
            if (source == null) throw new IOException("Missing Faction II mesh " + key);
            var material = new Material(Resources.Load<Shader>("Faction2/V3Material"));
            material.SetTexture("_BaseMap", Resources.Load<Texture2D>(path + "-t1"));
            material.SetTexture("_Mask", Resources.Load<Texture2D>(path + "-t2"));
            if (PbrModels.Contains(key)) material.SetFloat("_Pbr", 1f);
            assets.Add(material);
            prefab = new GameObject(key + " source");
            prefab.transform.SetParent(transform, false);
            prefab.SetActive(false);
            using var stream = new BinaryReader(new MemoryStream(source.bytes));
            float xBasis = ModelXBasis(key);
            int count = stream.ReadInt32();
            var parts = new Transform[count];
            var parents = new int[count];
            for (int i = 0; i < count; i++)
            {
                int nameLength = stream.ReadInt32();
                parents[i] = stream.ReadInt32();
                Vector3 pivot = new(xBasis * stream.ReadSingle(), stream.ReadSingle(), stream.ReadSingle());
                var part = new GameObject(Encoding.UTF8.GetString(stream.ReadBytes(nameLength)));
                parts[i] = part.transform;
                part.transform.localPosition = pivot;
                int numVertices = stream.ReadInt32(), numIndices = stream.ReadInt32();
                if (numIndices == 0) continue;
                var vertices = new Vector3[numVertices];
                var normals = new Vector3[numVertices];
                var uv = new Vector2[numVertices];
                var indices = new int[numIndices];
                for (int j = 0; j < numVertices; j++)
                {
                    vertices[j] = new Vector3(xBasis * stream.ReadSingle(), stream.ReadSingle(), stream.ReadSingle());
                    normals[j] = new Vector3(xBasis * stream.ReadSingle(), stream.ReadSingle(), stream.ReadSingle());
                    uv[j] = new Vector2(stream.ReadSingle(), stream.ReadSingle());
                }
                for (int j = 0; j < indices.Length; j++) indices[j] = stream.ReadInt32();
                if (xBasis < 0f)
                    for (int j = 0; j < indices.Length; j += 3)
                        (indices[j + 1], indices[j + 2]) = (indices[j + 2], indices[j + 1]);
                var mesh = new Mesh { name = part.name, indexFormat = numVertices > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.vertices = vertices;
                mesh.normals = normals;
                mesh.uv = uv;
                mesh.triangles = indices;
                mesh.RecalculateUVDistributionMetrics();   // mipmap streaming picks the texture size from this
                assets.Add(mesh);
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                part.AddComponent<MeshRenderer>().sharedMaterial = material;
            }
            for (int i = 0; i < count; i++)
                parts[i].SetParent(parents[i] == -1 ? prefab.transform : parts[parents[i]], false);
            if (Mobile(key))
            {
                var binding = modelBindings[key] = new Dictionary<string, WalkerMotion.Binding>();
                for (int i = 0; i < count; i++)
                    binding.Add(parts[i].name, new WalkerMotion.Binding(
                        parents[i] < 0 ? null : parts[parents[i]].name, parts[i].localPosition));
            }
            // Recoil sends model-space matrices, so each mesh uses the model as its parent.
            foreach (var part in parts) part.SetParent(prefab.transform, true);
            shapes[key] = ShapeOf(parts);
            return prefabs[key] = prefab;
        }

        // World positions and headings already use Recoil's map axes. Reflect tracked
        // and walking units, plus the tower's entire rig, together with their native poses.
        private float ModelXBasis(string key)
        {
            const string wreck = "_bangkai";
            string model = key.EndsWith(wreck, StringComparison.Ordinal) ? key[..^wreck.Length] : key;
            // Infantry troopers (squad & solo) keep Blender's (+X right, +Y up, +Z forward) handedness so weapons stay right-handed.
            if (trooperModels.Contains(model)) return 1f;
            return DefenseTowers.Contains(model) || Mobile(model) ? -1f : 1f;
        }

        private void OnDestroy()
        {
            if (ghostMaterial != null) Destroy(ghostMaterial);
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
            fog?.Dispose();
            if (scars != null) Destroy(scars);
            live?.Dispose();
            foreach (var asset in assets) Destroy(asset);
        }
    }
}
