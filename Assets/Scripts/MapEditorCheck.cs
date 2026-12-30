#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;

namespace Rts.Ui
{
    /// <summary>
    /// Editor-only automated check of the map editor and of editor maps in the game view.
    /// Runs when Logs/RtsUiCheck/editor-check-request.json exists: enters Play Mode, writes screenshots and
    /// editor-check-report.txt next to the request, then quits Unity if the request asks for it.
    /// </summary>
    [InitializeOnLoad]
    internal sealed partial class MapEditorCheck : MonoBehaviour
    {
        [Serializable] private sealed class Request { public string stage = "all"; public bool quit = true; public string map = ""; public string unit = ""; }

        private const int ShotWidth = 960, ShotHeight = 540;
        private static string Folder => Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/RtsUiCheck"));
        private static string RequestPath => Path.Combine(Folder, "editor-check-request.json");

        private Request request;
        // Squad unit for regucampur / regupalung (default the Anti-Armour Squad); e.g. "robot_skirmisher" (Sniper Team).
        private string SquadKey => string.IsNullOrEmpty(request?.unit) ? "robot_roket" : request.unit;
        private readonly List<string> report = new();
        private readonly List<string> errors = new();

        static MapEditorCheck()
        {
            EditorApplication.delayCall += StartIfAsked;
            // Tools/ceklis/unity.py queues several stages for one launch: the next one starts once Play Mode has ended.
            EditorApplication.playModeStateChanged += change =>
            {
                if (change == PlayModeStateChange.EnteredEditMode) EditorApplication.delayCall += StartIfAsked;
            };
        }

        private static void StartIfAsked()
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode && File.Exists(RequestPath))
            {
                // Headless launches can start in an empty scene without the game's sun.
                if (Application.isBatchMode && JsonUtility.FromJson<Request>(File.ReadAllText(RequestPath)).stage is "ai3v3" or "district")
                    UnityEditor.SceneManagement.EditorSceneManager.playModeStartScene =
                        AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.unity");
                EditorApplication.isPlaying = true;
            }
        }

        // Makes the first line of the queue the next request.
        private static bool NextRequest()
        {
            string queue = Path.Combine(Folder, "editor-check-queue.txt");
            var lines = File.Exists(queue) ? File.ReadAllLines(queue).Where(line => line.Length > 0).ToArray() : Array.Empty<string>();
            if (lines.Length == 0) return false;
            File.WriteAllText(RequestPath, lines[0]);
            File.WriteAllLines(queue, lines.Skip(1));
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Schedule()
        {
            if (!File.Exists(RequestPath)) return;
            var host = new GameObject("Map editor check");
            DontDestroyOnLoad(host);
            var run = host.AddComponent<MapEditorCheck>();
            run.request = JsonUtility.FromJson<Request>(File.ReadAllText(RequestPath));
            File.Delete(RequestPath);
        }

        private void OnEnable() => Application.logMessageReceived += Log;
        private void OnDisable() => Application.logMessageReceived -= Log;

        private void Log(string message, string stack, LogType type)
        {
            if (type is LogType.Error or LogType.Exception or LogType.Assert)
                errors.Add($"{type}: {message} | {stack.Split('\n')[0]}");
        }

        private void Note(string line)
        {
            report.Add(line);
            File.WriteAllLines(Path.Combine(Folder, "editor-check-report.txt"), report);
        }

        private IEnumerator Start()
        {
            // The checks read the squad logs; normal play leaves them off (SquadLog).
            if (Environment.GetEnvironmentVariable("EXPERIMENTAL_REGU_LOG") != "0")
            {
                Environment.SetEnvironmentVariable("EXPERIMENTAL_REGU_LOG", "1");
                SquadLog.Enabled = true;
            }
            Application.runInBackground = true;   // the project setting is off: without this the check stands still while another window is in front
            yield return null;
            var ui = FindAnyObjectByType<RtsInterface>();
            if (ui != null && request.stage is not ("tanah" or "loading" or "mainmenu" or "menusizes" or "hud" or "orders" or "sandbox" or "regu" or "antiswarm" or "reguslot" or "regucampur" or "regu4" or "regubanyak" or "regumundur" or "airegu" or "regubelok" or "regujalan" or "regupalung" or "sniper" or "t2shells" or "artileriroket" or "arc" or "kamuflase" or "rombongan" or "efeksenapan" or "efekbazooka" or "efekroketpod" or "efekbenturan" or "efekmeriam" or "efektingkat" or "efektempur" or "efeksinematik" or "riotf2" or "raiderf2" or "swarmf2" or "railf2" or "heavyf2" or "mechf2" or "tankberatf2" or "roketf2" or "rumah" or "kabut" or "lapangan" or "hqf2" or "barracksf2" or "vehiclef2" or "vehiclet2" or "barrackst2" or "prajuritf2" or "bazookaf2" or "elitf2" or "mgf2" or "mgregu" or "poseinfanteri" or "suara" or "suara1" or "suara2")) ui.gameObject.SetActive(false);
            Note($"START stage={request.stage} unity={Application.unityVersion} gpu={SystemInfo.graphicsDeviceName} screen={Screen.width}x{Screen.height}");
            yield return Guarded(Stages(ui));
            // No model may stand on the map without its unit (2026-12-30: enemies stayed behind on the edge of the fog).
            var last = ui != null ? ui.TestMatch : null;
            string stray = last != null && last.Loaded ? last.TestStray() : "";
            if (stray.Length > 0) Note("ERROR models without a unit: " + stray);
            foreach (string error in errors) Note("ERROR " + error);
            int bad = report.Count(line => line.StartsWith("ERROR"));   // with those the stages write themselves: they were left out until 2026-12-26
            Note(bad == 0 ? "DONE no errors" : $"DONE {bad} errors");
            File.WriteAllLines(Path.Combine(Folder, $"laporan-{request.stage}.txt"), report);
            Destroy(gameObject);
            if (request.quit && !NextRequest()) EditorApplication.Exit(bad == 0 ? 0 : 3);
            else EditorApplication.isPlaying = false;
        }

        // Runs the stages. An exception inside one ends the check with an error; before, Unity stayed open and waited forever.
        private IEnumerator Guarded(IEnumerator stages)
        {
            var calls = new Stack<IEnumerator>();
            calls.Push(stages);
            while (calls.Count > 0)
            {
                object wait;
                try
                {
                    if (!calls.Peek().MoveNext()) { calls.Pop(); continue; }
                    wait = calls.Peek().Current;
                }
                catch (Exception e) { errors.Add(e.ToString().Replace("\r", "").Replace("\n", " | ")); yield break; }
                if (wait is IEnumerator inner) calls.Push(inner);
                else yield return wait;
            }
        }

        private IEnumerator Stages(RtsInterface ui)
        {
            if (request.stage is "diag") yield return Diagnose();
            if (request.stage is "look" or "visual") yield return Looks();
            if (request.stage is "all" or "game" or "visual") yield return GameViews();
            if (request.stage is "editor" && request.unit == MapKit.CinderReachKey) yield return BattlefieldEditor();
            else if (request.stage is "all" or "editor") yield return EditorRun();
            if (request.stage is "match") yield return MatchRun();
            if (request.stage is "shots") yield return ShotsRun();
            if (request.stage is "t2shells" && ui != null) yield return HeavyShellsRun(ui);
            if (request.stage is "artileriroket" && ui != null) yield return RocketArtilleryRun(ui);
            if (request.stage is "arc" && ui != null) yield return ArtilleryArcRun(ui);
            if (request.stage is "efeksenapan" && ui != null) yield return RifleFxRun(ui);
            if (request.stage is "efekbazooka" && ui != null) yield return BazookaFxRun(ui);
            if (request.stage is "efekroketpod" && ui != null) yield return PodRocketFxRun(ui);
            if (request.stage is "efekbenturan" && ui != null) yield return ImpactFxRun(ui);
            if (request.stage is "efekmeriam" && ui != null) yield return CannonFxRun(ui);
            if (request.stage is "efektingkat" && ui != null) yield return BlastTierRun(ui);
            if (request.stage is "efektempur" && ui != null) yield return LiveFireRun(ui);
            if (request.stage is "efeksinematik" && ui != null) yield return CinematicFxRun(ui);
            if (request.stage is "poseinfanteri" && ui != null) yield return InfantryPoseRun(ui);
            if (request.stage is "suara" or "suara1" or "suara2" && ui != null) yield return SoundRun(ui);
            if (request.stage is "anginpohon") yield return TreeWindRun();
            if (request.stage is "kamuflase" && ui != null) yield return CamoRun(ui);
            if (request.stage is "rombongan" && ui != null) yield return GroupRun(ui);
            if (request.stage is "ledakan") yield return BlastRun();
            if (request.stage is "scoutfx") yield return ScoutImpactRun();
            if (request.stage is "unitfx") yield return UnitFxRun();
            if (request.stage is "zoom") yield return ZoomRun();
            if (request.stage is "loading") yield return LoadingRun(ui);
            if (request.stage is "rocks") yield return RocksRun();
            if (request.stage is "icons") yield return IconsRun();
            if (request.stage is "build") yield return BuildRun();
            if (request.stage is "tracks") yield return TracksRun();
            if (request.stage is "marks") yield return MarksRun();
            if (request.stage is "gait") yield return GaitRun();
            if (request.stage is "slope") yield return SlopeRun();
            if (request.stage is "scars") yield return ScarsRun();
            if (request.stage is "release") yield return ReleaseRun();
            if (request.stage is "faction1") yield return Faction1Run();
            if (request.stage is "hud" && ui != null) yield return HudRun(ui);
            if (request.stage is "orders" && ui != null) yield return OrdersRun(ui);
            if (request.stage is "sandbox" && ui != null) yield return SandboxRun(ui);
            if (request.stage is "sniper" && ui != null) yield return SniperRun(ui);
            if (request.stage is "regu" && ui != null) yield return SquadRun(ui);
            if (request.stage is "antiswarm" && ui != null) yield return SquadRun(ui, "robot_anti_swarm", "antiswarm-");
            if (request.stage is "reguslot" && ui != null) yield return SlotHoldRun(ui);
            if (request.stage is "regucampur" && ui != null) yield return MixedSquadRun(ui);
            if (request.stage is "riottank" && ui != null) yield return RiotTankRun(ui);
            if (request.stage is "mediumf2") yield return MediumF2Run();
            if (request.stage is "destroyerf2") yield return DestroyerF2Run();
            if (request.stage is "scoutf2") yield return ScoutF2Run();
            if (request.stage is "mipmap") yield return MipmapRun();
            if (request.stage is "engineerf2") yield return EngineerF2Run();
            if (request.stage is "stripf2") yield return StripF2Run();
            if (request.stage is "artilleryf2") yield return ArtilleryF2Run(false);
            if (request.stage is "artilleryringanf2") yield return ArtilleryF2Run(true);
            if (request.stage is "lightf2") yield return LightTankF2Run();
            if (request.stage is "riotf2" && ui != null) yield return RiotRobotF2Run(ui);
            if (request.stage is "raiderf2" && ui != null) yield return RaiderF2Run(ui);
            if (request.stage is "swarmf2" && ui != null) yield return SwarmRobotF2Run(ui);
            if (request.stage is "railf2" && ui != null) yield return RailSkirmisherF2Run(ui);
            if (request.stage is "heavyf2" && ui != null) yield return HeavyRobotF2Run(ui);
            if (request.stage is "mechf2" && ui != null) yield return MechF2Run(ui);
            if (request.stage is "tankberatf2" && ui != null) yield return HeavyTankF2Run(ui);
            if (request.stage is "roketf2" && ui != null) yield return RocketTruckF2Run(ui);
            if (request.stage is "lapangan" && ui != null) yield return OverlayRun(ui);
            if (request.stage is "hqf2" && ui != null) yield return HqF2Run(ui);
            if (request.stage is "barracksf2" && ui != null) yield return BarracksF2Run(ui);
            if (request.stage is "vehiclef2" && ui != null) yield return VehicleFactoryF2Run(ui);
            if (request.stage is "barrackst2" && ui != null) yield return LiftFactoryRun(ui, BarracksT2F2);
            if (request.stage is "vehiclet2" && ui != null) yield return LiftFactoryRun(ui, VehicleFactoryT2F2);
            if (request.stage is "prajuritf2" && ui != null) yield return SquadF2Run(ui, "robot_infanteri_f2", "regu-f2", "prajurit-f2-demo.json");
            if (request.stage is "bazookaf2" && ui != null) yield return SquadF2Run(ui, "robot_roket_f2", "bazooka-f2", "bazooka-f2-demo.json");
            if (request.stage is "elitf2" && ui != null) yield return SquadF2Run(ui, "robot_elit_t2_f2", "elit-f2", "elit-f2-demo.json", 1.45f);
            if (request.stage is "mgf2" && ui != null) yield return CrewF2Run(ui);
            if (request.stage is "mgregu" && ui != null) yield return SquadF2Run(ui, "robot_mg_f2", "mg-f2", "mg-f2-demo.json");
            if (request.stage is "tanah" && ui != null) yield return BuildingGroundRun(ui);
            if (request.stage is "tanahlaga") yield return BuildingGroundBattle();
            if (request.stage is "mediumtank" && ui != null) yield return RiotTankRun(ui, "medium_tank", "mg", "medium-f1");
            if (request.stage is "heavytank" && ui != null) yield return RiotTankRun(ui, "heavy_tank", "mg", "heavy-f1");
            // Tech 2 tank F1 with the user's Super Heavy model (2026-12-19): second part = front right MG station.
            if (request.stage is "lighttank" && ui != null) yield return RiotTankRun(ui, "tank_ringan", "smg", "light-f1");
            // Gatling Walker F1 (2026-12-20): torso badan, left gun senapan_kiri, Blender run clip.
            if (request.stage is "gatling" && ui != null) yield return RiotTankRun(ui, "robot_mg_t2_f1", "senapan_kiri", "gatling-f1", "badan");
            if (request.stage is "sniper" && ui != null) yield return SniperRun();
            // Elite squads F1 Tech 2 (2026-12-20): run, fight, then one trooper breaks apart close up.
            if (request.stage is "eliteraider" && ui != null) yield return EliteRun("elite_raider_f1", "robot_infanteri_f2", "elite-raider");
            if (request.stage is "eliteat" && ui != null) yield return EliteRun("elite_anti_tank_f1", "tank_mbt_t2_f2", "elite-at");
            // Heavy Tank Destroyer F1 T2 (2026-12-20): casemate gun, the stopped hull turns to the target; 3 team colours.
            if (request.stage is "td" && ui != null) yield return TankDestroyerRun();
            // Scale line-up (user 2026-12-21: "jejerin di game skalanya segede apa?").
            if (request.stage is "jejer" && ui != null) yield return LineUpRun();
            if (request.stage is "superheavy" && ui != null) yield return RiotTankRun(ui, "tank_mbt_t2_f1", "mg_kanan", "superheavy-f1");
            // Rear gun (user 2026-12-19: "uji ulang, gua mau liat tracer nya"): enemy behind, a burst of captures.
            if (request.stage is "superheavyrear" && ui != null) yield return RiotTankRun(ui, "tank_mbt_t2_f1", "belakang", "superheavy-rear");
            // Scout F1 with the user's tracked model (2026-12-19): turret gun plus the hull gun (piece smg).
            if (request.stage is "scout" && ui != null) yield return RiotTankRun(ui, "pengintai", "smg", "scout-f1");
            if (request.stage is "mgf1" && ui != null) yield return BarrelKickRun();
            if (request.stage is "regubelok" && ui != null) yield return TurnSquadRun(ui);
            if (request.stage is "regujalan" && ui != null) yield return LooseWalkRun(ui);
            if (request.stage is "regupalung" && ui != null) yield return TrenchSquadRun(ui);
            if (request.stage is "regu4" && ui != null) yield return FourSquadsRun(ui);
            if (request.stage is "regubanyak" && ui != null) yield return ManySquadsRun(ui);
            if (request.stage is "regumundur" && ui != null) yield return RetreatRun(ui);
            if (request.stage is "airegu" && ui != null) yield return AiSquadsRun(ui);
            if (request.stage is "ait2" && ui != null) yield return AiTech2Run(ui);
            if (request.stage is "ai3v3" or "district") yield return RiverMapRun(request.stage == "ai3v3");
            if (request.stage is "rumah" && ui != null) yield return HouseRun(ui);
            if (request.stage is "kabut" && ui != null) yield return FogEdgeRun(ui);
            if (request.stage is "ai4v4" && ui != null) yield return AiFourVsFourRun();
            if (request.stage is "mainmenu" && ui != null)
                foreach (var page in new[] { "main", "settings", "credits", "skirmish" })
                {
                    ui.TestPage(page);
                    yield return new WaitForSecondsRealtime(.6f);
                    yield return ScreenShot($"menu-{page}.png");
                }
            // Menu at common desktop sizes (user 2026-12-19: "responsive di segala ukuran desktop").
            if (request.stage is "menusizes" && ui != null)
            {
                var sizes = new[] { (1280, 720), (1366, 768), (1920, 1080), (1920, 1200), (1280, 1024), (1024, 768), (2560, 1080), (3440, 1440), (3840, 2160) };
                ui.TestSelectMap(string.IsNullOrEmpty(request.map) ? "puncakedit" : request.map);
                foreach (var (w, h) in sizes)
                    foreach (var page in new[] { "skirmish", "main", "settings", "credits" })
                    {
                        var area = ui.TestEmulateWindow(w, h);
                        ui.TestPage(page);
                        yield return new WaitForSecondsRealtime(.4f);
                        yield return new WaitForEndOfFrame();
                        var screen = ScreenCapture.CaptureScreenshotAsTexture();
                        // Screen capture rows start at the bottom; the UI rectangle is anchored top-left.
                        var shot = new Texture2D(area.width, area.height, TextureFormat.RGBA32, false);
                        shot.SetPixels(screen.GetPixels(area.x, screen.height - area.height, area.width, area.height));
                        shot.Apply();
                        var scaled = Downscale(shot, Mathf.Min(ShotWidth, area.width));
                        File.WriteAllBytes(Path.Combine(Folder, $"size-{w}x{h}-{page}.png"), scaled.EncodeToPNG());
                        Note($"SHOT size-{w}x{h}-{page} (game view {screen.width}x{screen.height}, ui {area.width}x{area.height})");
                        ui.TestEmulateWindow(0, 0);
                        Destroy(screen); Destroy(shot); Destroy(scaled);
                    }
            }
        }

        // Live Play Mode check for baked Blender rifle firing VFX (star flash, backlit smoke, amber ground glow, 3D brass casings).
        private IEnumerator RifleFxRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 120 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded)
                throw new InvalidOperationException("Rifle VFX test could not load: " + match?.LoadError);

            var world = match.GetComponent<GalanganPathTest>();
            var combat = match.GetComponent<CombatEffects>();
            int Def(string key) => match.SandboxCatalog().First(entry => entry.Key == key).Id;
            Vector2 ScreenOf(Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                return new Vector2(screen.x, screen.y);
            }
            void Spawn(string key, int team, Vector3 point)
            {
                match.ArmSpawn(Def(key), team, 1);
                match.Click(ScreenOf(point), false, false);
                match.Click(ScreenOf(point), true, false);
            }

            var squadA = new Vector3(-362f, 0f, -129.5f);
            var squadB = squadA + Vector3.right * 15f;
            Pose(world.View, world.SurfaceHeight, (squadA + squadB) * .5f, 18f, 55f, 15f);
            yield return new WaitForSecondsRealtime(.6f);
            Spawn("robot_infanteri", 0, squadA);
            Spawn("robot_infanteri_f2", 1, squadB);

            // Wait until BOTH squads are actively exchanging full bursts
            var deadline = Time.realtimeSinceStartup + 20f;
            (int TotalShots, int ActiveFlashes, int ActiveSmokes, int ActiveCasings) stats = default;
            while (Time.realtimeSinceStartup < deadline)
            {
                stats = combat.TestRifleFx();
                if (stats.TotalShots >= 6 && stats.ActiveFlashes >= 2) break;
                yield return null;
            }
            Note($"SENAPAN RTS stats: total={stats.TotalShots}, flashes={stats.ActiveFlashes}, smokes={stats.ActiveSmokes}, casings={stats.ActiveCasings}");
            if (stats.TotalShots == 0 || stats.ActiveCasings == 0)
                throw new InvalidOperationException("Rifle VFX did not fire in Play Mode");
            world.Suspended = true;
            int[] ids = match.TestIds("robot_infanteri");
            int[] ids2 = match.TestIds("robot_infanteri_f2");
            Vector3 mid = (ids.Length > 0 && ids2.Length > 0)
                ? (match.TestPosition(ids[0]) + match.TestPosition(ids2[0])) * .5f
                : (squadA + squadB) * .5f;
            Pose(world.View, world.SurfaceHeight, mid, 16f, 52f, 20f);
            deadline = Time.realtimeSinceStartup + 6f;
            while (Time.realtimeSinceStartup < deadline)
            {
                stats = combat.TestRifleFx();
                if (stats.ActiveFlashes >= 2) break;
                yield return null;
            }
            Note($"SENAPAN RTS FRAMED stats: total={stats.TotalShots}, flashes={stats.ActiveFlashes}, smokes={stats.ActiveSmokes}, casings={stats.ActiveCasings}");
            yield return Capture(world.View, "efek-senapan-rts.png");

            // Zoom right in on F1 squad during active burst to inspect star muzzle flash, backlit smoke & tumbling casings!
            Vector3 focus = ids.Length > 0 ? match.TestPosition(ids[0]) : squadA;
            Pose(world.View, world.SurfaceHeight, focus + Vector3.right * 1.8f, 6.2f, 40f, 35f);
            deadline = Time.realtimeSinceStartup + 8f;
            while (Time.realtimeSinceStartup < deadline)
            {
                stats = combat.TestRifleFx();
                if (stats.ActiveFlashes >= 2) break;
                yield return null;
            }
            Note($"SENAPAN CLOSE stats: total={stats.TotalShots}, flashes={stats.ActiveFlashes}, smokes={stats.ActiveSmokes}, casings={stats.ActiveCasings}");
            yield return Capture(world.View, "efek-senapan-dekat.png");

            // Also snap 0.16 s later to verify backlit gunsmoke & scattered brass casings on the ground!
            yield return new WaitForSecondsRealtime(.16f);
            stats = combat.TestRifleFx();
            Note($"SENAPAN SMOKE stats: total={stats.TotalShots}, flashes={stats.ActiveFlashes}, smokes={stats.ActiveSmokes}, casings={stats.ActiveCasings}");
            yield return Capture(world.View, "efek-senapan-asap.png");
            world.Suspended = false;
        }

        // Live Play Mode visual check of all 8 updated infantry models (F1 & F2 squads aiming, firing, and moving cleanly).
        private IEnumerator InfantryPoseRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 120 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded)
                throw new InvalidOperationException("Infantry pose check could not load: " + match?.LoadError);

            var world = match.GetComponent<GalanganPathTest>();
            int Def(string key) => match.SandboxCatalog().First(entry => entry.Key == key).Id;
            Vector2 ScreenOf(Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                return new Vector2(screen.x, screen.y);
            }
            void Spawn(string key, int team, Vector3 point)
            {
                match.ArmSpawn(Def(key), team, 1);
                match.Click(ScreenOf(point), false, false);
                match.Click(ScreenOf(point), true, false);
            }

            var origin = new Vector3(-362f, 0f, -129.5f);
            Pose(world.View, world.SurfaceHeight, origin + Vector3.right * 9f, 26f, 52f, 10f);
            yield return new WaitForSecondsRealtime(.6f);

            // Spawn all 3 F1 squads (MG+Rifle, Bazooka+Rifle, Sniper) on team 0 facing both F2 squads on team 1.
            Spawn("robot_infanteri", 0, origin + new Vector3(0f, 0f, -4f));
            Spawn("robot_roket", 0, origin + new Vector3(0f, 0f, 3f));
            Spawn("robot_skirmisher", 0, origin + new Vector3(-4f, 0f, 0f));

            Spawn("robot_infanteri_f2", 1, origin + new Vector3(18f, 0f, -4f));
            Spawn("robot_roket_f2", 1, origin + new Vector3(18f, 0f, 3f));

            // Wait for squads to settle into aiming & firing stances
            yield return new WaitForSecondsRealtime(2.2f);
            world.Suspended = true;

            int[] f1Inf = match.TestIds("robot_infanteri");
            int[] f1At = match.TestIds("robot_roket");
            int[] f1Sn = match.TestIds("robot_skirmisher");
            int[] f2Inf = match.TestIds("robot_infanteri_f2");
            int[] f2At = match.TestIds("robot_roket_f2");
            Note($"POSE INFANTERI spawned: f1=({f1Inf.Length},{f1At.Length},{f1Sn.Length}) f2=({f2Inf.Length},{f2At.Length})");

            // 1. RTS overview of both sides engaging
            Pose(world.View, world.SurfaceHeight, origin + new Vector3(9f, 0f, 0f), 22f, 52f, 15f);
            yield return new WaitForSecondsRealtime(.25f);
            yield return Capture(world.View, "pose-infanteri-rts.png");

            // 2. Close-up F1 Infantry + Bazooka aiming right (east)
            Vector3 pF1 = f1Inf.Length > 0 ? match.TestPosition(f1Inf[0]) : origin;
            Pose(world.View, world.SurfaceHeight, pF1 + new Vector3(0.8f, 0f, 1.5f), 7.5f, 34f, 45f);
            yield return new WaitForSecondsRealtime(.25f);
            yield return Capture(world.View, "pose-infanteri-f1-close.png");

            // 3. Close-up F2 SMG + Bazooka + Rifle aiming left (west)
            Vector3 pF2 = f2Inf.Length > 0 ? match.TestPosition(f2Inf[0]) : origin + new Vector3(18f, 0f, 0f);
            Pose(world.View, world.SurfaceHeight, pF2 + new Vector3(-0.8f, 0f, 1.5f), 7.5f, 34f, -45f);
            yield return new WaitForSecondsRealtime(.25f);
            yield return Capture(world.View, "pose-infanteri-f2-close.png");

            // 4. Close-up F1 Sniper
            Vector3 pSn1 = f1Sn.Length > 0 ? match.TestPosition(f1Sn[0]) : origin + new Vector3(-4f, 0f, 0f);
            Pose(world.View, world.SurfaceHeight, pSn1 + new Vector3(0.4f, 0f, 0f), 5.5f, 32f, 45f);
            yield return new WaitForSecondsRealtime(.25f);
            yield return Capture(world.View, "pose-infanteri-sniper-f1.png");

            world.Suspended = false;
        }

        // Live Play Mode check for baked Blender bazooka VFX: fiery backblast + front jet, 3D anti-tank rocket,
        // continuous smoke trail, and surface-illuminating GroundFlash lights (backblast + moving rocket motor).
        private IEnumerator BazookaFxRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 120 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded)
                throw new InvalidOperationException("Bazooka VFX test could not load: " + match?.LoadError);

            var world = match.GetComponent<GalanganPathTest>();
            var combat = match.GetComponent<CombatEffects>();
            int Def(string key) => match.SandboxCatalog().First(entry => entry.Key == key).Id;
            Vector2 ScreenOf(Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                return new Vector2(screen.x, screen.y);
            }
            void Spawn(string key, int team, Vector3 point)
            {
                match.ArmSpawn(Def(key), team, 1);
                match.Click(ScreenOf(point), false, false);
                match.Click(ScreenOf(point), true, false);
            }

            var squadAt = new Vector3(-362f, 0f, -129.5f);
            var targetAt = squadAt + Vector3.right * 22f;
            Pose(world.View, world.SurfaceHeight, (squadAt + targetAt) * .5f, 22f, 55f, 15f);
            yield return new WaitForSecondsRealtime(.6f);
            Spawn("robot_roket", 0, squadAt);
            Spawn("medium_tank_f2", 1, targetAt);

            world.Suspended = true;
            var deadline = Time.realtimeSinceStartup + 22f;
            (int TotalShots, int ActiveBlasts, int ActiveSmokes, int FlyingRockets, int GroundFlashes) stats = default;
            while (Time.realtimeSinceStartup < deadline)
            {
                stats = combat.TestBazookaFx();
                if (stats.TotalShots >= 1 && stats.ActiveBlasts >= 1 && stats.GroundFlashes >= 1) break;
                yield return null;
            }
            Note($"BAZOOKA LAUNCH stats: total={stats.TotalShots}, blasts={stats.ActiveBlasts}, smokes={stats.ActiveSmokes}, rockets={stats.FlyingRockets}, groundLights={stats.GroundFlashes}");
            if (stats.TotalShots == 0 || stats.GroundFlashes == 0)
                throw new InvalidOperationException("Bazooka VFX or ground lights did not trigger in Play Mode");
            yield return Capture(world.View, "efek-bazooka-rts.png");

            // Close-up right on the F1 Anti-Armour Squad waiting for the next bazooka salvo (~2.5 s reload)
            int[] ids = match.TestIds("robot_roket");
            Vector3 focus = ids.Length > 0 ? match.TestPosition(ids[0]) : squadAt;
            Pose(world.View, world.SurfaceHeight, focus + Vector3.right * 1.5f, 7.5f, 42f, 25f);
            int seenBefore = stats.TotalShots;
            deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline)
            {
                stats = combat.TestBazookaFx();
                if (stats.TotalShots > seenBefore && stats.ActiveBlasts >= 1) break;
                yield return null;
            }
            Note($"BAZOOKA CLOSE stats: total={stats.TotalShots}, blasts={stats.ActiveBlasts}, smokes={stats.ActiveSmokes}, rockets={stats.FlyingRockets}, groundLights={stats.GroundFlashes}");
            yield return Capture(world.View, "efek-bazooka-dekat.png");

            // Snap 0.14 s later to show the 3D bazooka rocket zipping out with moving ground light & curling smoke ribbon!
            yield return new WaitForSecondsRealtime(.14f);
            stats = combat.TestBazookaFx();
            Note($"BAZOOKA FLIGHT stats: total={stats.TotalShots}, blasts={stats.ActiveBlasts}, smokes={stats.ActiveSmokes}, rockets={stats.FlyingRockets}, groundLights={stats.GroundFlashes}");
            yield return Capture(world.View, "efek-bazooka-terbang.png");
            world.Suspended = false;
        }

        // Live Play Mode check for Robot & Tank pod/rail homing rocket launch VFX (robot_assault_t2_f2 + tank_mbt_t2_f1):
        // verifies baked starburst + rear vent + airy smoke, 3D homing missiles, curving smoke ribbons, and GroundFlash lights.
        private IEnumerator PodRocketFxRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 120 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded)
                throw new InvalidOperationException("Pod rocket VFX test could not load: " + match?.LoadError);

            var world = match.GetComponent<GalanganPathTest>();
            var combat = match.GetComponent<CombatEffects>();
            int Def(string key) => match.SandboxCatalog().First(entry => entry.Key == key).Id;
            Vector2 ScreenOf(Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                return new Vector2(screen.x, screen.y);
            }
            void Spawn(string key, int team, Vector3 point)
            {
                match.ArmSpawn(Def(key), team, 1);
                match.Click(ScreenOf(point), false, false);
                match.Click(ScreenOf(point), true, false);
            }

            var robotAt = new Vector3(-363f, 0f, -126.5f);
            var tankAt = new Vector3(-363f, 0f, -135.5f);
            var targetAt = new Vector3(-332f, 0f, -131.0f);
            Pose(world.View, world.SurfaceHeight, new Vector3(-350f, 0f, -131.0f), 28f, 55f, 15f);
            yield return new WaitForSecondsRealtime(.6f);
            Spawn("robot_assault_t2_f2", 0, robotAt);
            Spawn("tank_mbt_t2_f1", 0, tankAt);
            Spawn("pabrik_t2_kendaraan_f2", 1, targetAt);

            world.Suspended = true;
            float spawnedAt = Time.realtimeSinceStartup;
            Pose(world.View, world.SurfaceHeight, (robotAt + tankAt) * .5f + Vector3.right * 3.0f, 12.5f, 42f, 28f);
            var deadline = Time.realtimeSinceStartup + 25f;
            (int TotalShots, int ActiveBlasts, int ActiveSmokes, int FlyingMissiles, int GroundFlashes) stats = default;
            while (Time.realtimeSinceStartup < deadline)
            {
                stats = combat.TestPodRocketFx();
                if (stats.TotalShots >= 1 && stats.ActiveBlasts >= 1 && stats.GroundFlashes >= 1) break;
                yield return null;
            }
            float waitSec = Time.realtimeSinceStartup - spawnedAt;
            Note($"POD_ROCKET FIRST_SHOT after={waitSec:0.00}s stats: total={stats.TotalShots}, blasts={stats.ActiveBlasts}, smokes={stats.ActiveSmokes}, missiles={stats.FlyingMissiles}, groundLights={stats.GroundFlashes}");
            if (stats.TotalShots == 0 || stats.GroundFlashes == 0)
                throw new InvalidOperationException("Pod rocket VFX or ground lights did not trigger in Play Mode");
            yield return Capture(world.View, "efek-roketpod-dekat.png");

            // Capture 0.45 s later to verify BOTH units fire straight out of aligned pods/rails with smoke ribbons!
            yield return new WaitForSecondsRealtime(.45f);
            stats = combat.TestPodRocketFx();
            Note($"POD_ROCKET FLIGHT stats: total={stats.TotalShots}, blasts={stats.ActiveBlasts}, smokes={stats.ActiveSmokes}, missiles={stats.FlyingMissiles}, groundLights={stats.GroundFlashes}");
            yield return Capture(world.View, "efek-roketpod-terbang.png");

            // Wide RTS view during active rocket salvo
            Pose(world.View, world.SurfaceHeight, new Vector3(-350f, 0f, -131.0f), 28f, 55f, 15f);
            yield return new WaitForSecondsRealtime(.20f);
            stats = combat.TestPodRocketFx();
            Note($"POD_ROCKET RTS stats: total={stats.TotalShots}, blasts={stats.ActiveBlasts}, smokes={stats.ActiveSmokes}, missiles={stats.FlyingMissiles}, groundLights={stats.GroundFlashes}");
            yield return Capture(world.View, "efek-roketpod-rts.png");
            world.Suspended = false;
        }

        // Live Play Mode check for 4-class baked Blender impact VFX (senapan, meriam, roket, artileri) on units & buildings.
        private IEnumerator ImpactFxRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 120 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded)
                throw new InvalidOperationException("Impact VFX test could not load: " + match?.LoadError);

            var world = match.GetComponent<GalanganPathTest>();
            var combat = match.GetComponent<CombatEffects>();
            int Def(string key) => match.SandboxCatalog().First(entry => entry.Key == key).Id;
            Vector2 ScreenOf(Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                return new Vector2(screen.x, screen.y);
            }
            void Spawn(string key, int team, Vector3 point)
            {
                match.ArmSpawn(Def(key), team, 1);
                match.Click(ScreenOf(point), false, false);
                match.Click(ScreenOf(point), true, false);
            }

            // Frame full engagement zone to spawn both enemy targets (tanks + T2 building) and all 4 attacker classes
            Pose(world.View, world.SurfaceHeight, new Vector3(-348f, 0f, -131.5f), 42f, 55f, 15f);
            yield return new WaitForSecondsRealtime(.6f);

            // Targets (Team 1): two heavy T2 tanks + two T2 factories (one right beside shooters for building hits)
            var tankA = new Vector3(-335f, 0f, -126.5f);
            var tankB = new Vector3(-335f, 0f, -136.5f);
            var bldgA = new Vector3(-318f, 0f, -124.0f);
            var bldgB = new Vector3(-318f, 0f, -141.0f);
            Spawn("tank_mbt_t2_f2", 1, tankA);
            Spawn("tank_mbt_t2_f1", 1, tankB);
            Spawn("pabrik_t2_robot_f2", 1, bldgA);
            Spawn("pabrik_t2_kendaraan_f2", 1, bldgB);

            // Attackers (Team 0): Senapan (infantry), Meriam (medium tanks), Roket (bazooka + pod walker), Artileri (artillery walkers)
            Spawn("robot_infanteri_f2", 0, new Vector3(-352f, 0f, -124.0f));
            Spawn("robot_infanteri_f2", 0, new Vector3(-352f, 0f, -139.0f));
            Spawn("medium_tank_f2", 0, new Vector3(-357f, 0f, -127.5f));
            Spawn("medium_tank_f2", 0, new Vector3(-357f, 0f, -135.5f));
            Spawn("robot_roket_f2", 0, new Vector3(-354f, 0f, -120.5f));
            Spawn("robot_penyerbu_f2", 0, new Vector3(-355f, 0f, -141.5f));
            Spawn("robot_artileri", 0, new Vector3(-374f, 0f, -128.0f));
            Spawn("robot_artileri", 0, new Vector3(-374f, 0f, -135.0f));
            // Second squad + medium tank + artillery positioned directly in front of building B to guarantee building hits
            Spawn("robot_infanteri_f2", 0, new Vector3(-318f, 0f, -158.0f));
            Spawn("medium_tank_f2", 0, new Vector3(-310f, 0f, -162.0f));
            Spawn("robot_roket_f2", 0, new Vector3(-326f, 0f, -161.0f));
            Spawn("robot_artileri", 0, new Vector3(-318f, 0f, -178.0f));

            world.Suspended = true;
            // 1) Close 3/4 view on the armoured tanks taking mixed fire
            Pose(world.View, world.SurfaceHeight, new Vector3(-335f, 0f, -131.5f), 14f, 44f, 22f);
            var deadline = Time.realtimeSinceStartup + 28f;
            (int Senapan, int Meriam, int Roket, int Artileri, int UnitHits, int BuildingHits, int ActiveApi, int ActiveAsap, int GroundFlashes) stats = default;
            bool capturedUnit = false;
            while (Time.realtimeSinceStartup < deadline)
            {
                stats = combat.TestImpactFx();
                if (!capturedUnit && stats.UnitHits >= 6 && stats.ActiveApi >= 1 && (stats.Meriam + stats.Roket + stats.Artileri) >= 3)
                {
                    Note($"BENTURAN UNIT stats: senapan={stats.Senapan} meriam={stats.Meriam} roket={stats.Roket} artileri={stats.Artileri} unit={stats.UnitHits} bldg={stats.BuildingHits} activeApi={stats.ActiveApi} activeAsap={stats.ActiveAsap} lights={stats.GroundFlashes}");
                    yield return Capture(world.View, "efek-benturan-unit.png");
                    capturedUnit = true;
                    // Move camera to Building B taking direct hits from south attackers
                    Pose(world.View, world.SurfaceHeight, bldgB + Vector3.back * 3f, 16f, 45f, 18f);
                }
                if (capturedUnit && stats.Senapan >= 1 && stats.Meriam >= 1 && stats.Roket >= 1 && stats.Artileri >= 1 && stats.BuildingHits >= 4 && stats.ActiveApi >= 1)
                    break;
                yield return null;
            }
            stats = combat.TestImpactFx();
            if (!capturedUnit) yield return Capture(world.View, "efek-benturan-unit.png");
            Note($"BENTURAN BLDG stats: senapan={stats.Senapan} meriam={stats.Meriam} roket={stats.Roket} artileri={stats.Artileri} unit={stats.UnitHits} bldg={stats.BuildingHits} activeApi={stats.ActiveApi} activeAsap={stats.ActiveAsap} lights={stats.GroundFlashes}");
            yield return Capture(world.View, "efek-benturan-bangunan.png");

            // 3) Wide 55-deg RTS camera framing full engagement
            Pose(world.View, world.SurfaceHeight, new Vector3(-332f, 0f, -138f), 30f, 55f, 15f);
            yield return new WaitForSecondsRealtime(.40f);
            stats = combat.TestImpactFx();
            Note($"BENTURAN RTS stats: senapan={stats.Senapan} meriam={stats.Meriam} roket={stats.Roket} artileri={stats.Artileri} unit={stats.UnitHits} bldg={stats.BuildingHits} activeApi={stats.ActiveApi} activeAsap={stats.ActiveAsap} lights={stats.GroundFlashes}");
            yield return Capture(world.View, "efek-benturan-rts.png");

            if (stats.Senapan == 0 || stats.Meriam == 0 || stats.Roket == 0 || stats.Artileri == 0)
                throw new InvalidOperationException($"Not all 4 impact classes fired: S={stats.Senapan} M={stats.Meriam} R={stats.Roket} A={stats.Artileri}");
            if (stats.UnitHits == 0 || stats.BuildingHits == 0)
                throw new InvalidOperationException($"Missing unit or building impacts: unit={stats.UnitHits} bldg={stats.BuildingHits}");
            world.Suspended = false;
        }

        // Recorded explosions (SmokeCards): the five sizes side by side, each variation at five moments of a hand-held clock, then
        // close-ups, muzzle blasts around the compass and the cost of a crowded screen.
        private IEnumerator BlastTierRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 120 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded)
                throw new InvalidOperationException("Blast tier test could not load: " + match?.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var combat = match.GetComponent<CombatEffects>();
            Note($"TINGKAT loaded after {watch.Elapsed.TotalSeconds:0} s, cards={combat.TestCards().Alive}");
            if (combat.TestCards().Alive < 0) throw new InvalidOperationException("Recorded cards are missing.");
            long memory = 0;
            foreach (var texture in Resources.FindObjectsOfTypeAll<Texture2D>())
                if (texture.name.StartsWith("efek3") || texture.name.StartsWith("meriam-") || texture.name.StartsWith("senapan-")
                    || texture.name.StartsWith("ledakan-") || texture.name.StartsWith("benturan-") || texture.name.StartsWith("roket-")
                    || texture.name.StartsWith("bazooka-") || texture.name.StartsWith("artileri-"))
                {
                    long size = UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(texture);
                    memory += size;
                    if (texture.name.StartsWith("efek3")) Note($"TINGKAT {texture.name} {texture.width}x{texture.height} {texture.format} {size >> 20} MB");
                }
            Note($"TINGKAT effect textures {memory >> 20} MB");
            Vector3 centre = new(-348f, 0f, -136f);
            yield return new WaitForSecondsRealtime(2f);   // the match start sets Suspended itself
            world.Suspended = true;
            void SpawnAt(string key, Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                match.ArmSpawn(match.SandboxCatalog().First(entry => entry.Key == key).Id, 0, 1);
                match.Click(new Vector2(screen.x, screen.y), false, false);
                match.Click(new Vector2(screen.x, screen.y), true, false);
            }
            Pose(world.View, world.SurfaceHeight, centre, 34f, 55f, 0f);
            yield return new WaitForSecondsRealtime(.6f);
            string[] reference = { "riot_tank", "tank_ringan_f2", "medium_tank", "heavy_tank", "tank_mbt_t2_f1" };
            float[] across = { -47f, -36f, -21f, 0f, 30f };
            for (int i = 0; i < 5; i++) SpawnAt(reference[i], centre + new Vector3(across[i], 0f, -15f));
            yield return new WaitForSecondsRealtime(1.2f);
            float[] moments = { .05f, .16f, .42f, .95f, 1.9f };
            combat.TestAdvance(0f);
            for (int variation = 1; variation <= 3; variation++)
            {
                for (int tier = 1; tier <= 5; tier++)
                    combat.GroundHit(centre + new Vector3(across[tier - 1], 0f, 4f), tier * 10 + variation, tier);
                float at = 0f;
                for (int m = 0; m < moments.Length; m++)
                {
                    combat.TestAdvance(moments[m] - at);
                    at = moments[m];
                    yield return Capture(world.View, $"tingkat-{variation}-{m}.png");
                }
                combat.TestAdvance(6f);
                yield return null;
            }
            // From close by, at the shallow camera of a full zoom-in.
            (int Blast, float Half, float Pitch, float At)[] near = { (51, 13f, 40f, .30f), (52, 13f, 40f, .55f), (22, 5.5f, 34f, .22f),
                (33, 8f, 38f, .30f), (41, 9f, 36f, .60f) };
            for (int i = 0; i < near.Length; i++)
            {
                Vector3 point = centre + new Vector3(8f, 0f, 9f);
                Pose(world.View, world.SurfaceHeight, point, near[i].Half, near[i].Pitch, 0f);
                yield return null;
                combat.GroundHit(point, near[i].Blast, 3);
                combat.TestAdvance(near[i].At);
                yield return Capture(world.View, $"tingkat-dekat-{i}.png");
                combat.TestAdvance(6f);
                yield return null;
            }
            // Muzzle blasts: eight directions, a light and a heavy gun, a machine gun and bullets.
            Pose(world.View, world.SurfaceHeight, centre + Vector3.forward * 6f, 17f, 55f, 0f);
            yield return null;
            for (int i = 0; i < 8; i++)
            {
                Vector3 aim = Quaternion.Euler(0f, i * 45f + 10f, 0f) * Vector3.forward;
                Vector3 at = centre + new Vector3(0f, 0f, 6f) + aim * 9f;
                at.y = world.SurfaceHeight(at) + 2.4f;
                combat.Muzzle(-1, at, aim, 1f, "meriam", i, 1f, 2);
                Vector3 far = centre + new Vector3(i * 3.4f - 26f, 0f, 14f);
                far.y = world.SurfaceHeight(far) + 1.4f;
                combat.Muzzle(-1, far, aim, .42f, i % 3 == 2 ? "smg_merah" : "kecil", i);
                combat.GroundHit(centre + new Vector3(i * 2.4f + 12f, 0f, 13f), 0, i);
            }
            float[] shots = { .02f, .07f, .18f, .5f, 1.0f };
            float since = 0f;
            for (int m = 0; m < shots.Length; m++)
            {
                combat.TestAdvance(shots[m] - since);
                since = shots[m];
                yield return Capture(world.View, $"tingkat-laras-{m}.png");
            }
            combat.TestAdvance(6f);
            // The same shot all over the screen, a rod along every barrel: the fire must lie along it at the edges too.
            foreach (float heading in new[] { 0f, 40f, 180f })
            {
                Pose(world.View, world.SurfaceHeight, centre, 14f, 55f, 0f);
                yield return null;
                Vector3 aim = Quaternion.Euler(0f, heading, 0f) * Vector3.forward;
                var rods = new List<GameObject>();
                for (int i = 0; i < 9; i++)
                {
                    var ray = world.View.ViewportPointToRay(new Vector3(.1f + .4f * (i % 3), .15f + .35f * (i / 3), 0f));
                    Vector3 at = ray.GetPoint((world.SurfaceHeight(centre) + 2.3f - ray.origin.y) / ray.direction.y);
                    var rod = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    rod.transform.SetPositionAndRotation(at, Quaternion.LookRotation(aim));
                    rod.transform.localScale = new Vector3(.1f, .1f, 7f);
                    rods.Add(rod);
                    combat.Muzzle(-1, at, aim, 1f, "meriam", i, 1f, 2);
                }
                combat.TestAdvance(.06f);
                yield return Capture(world.View, $"tingkat-tepi-{heading:0}-a.png");
                combat.TestAdvance(.4f);
                yield return Capture(world.View, $"tingkat-tepi-{heading:0}-b.png");
                foreach (var rod in rods) Destroy(rod);
                combat.TestAdvance(6f);
            }
            combat.Pause(false);
            // Cost of a crowded screen: 60 explosions, 40 guns and 60 bullets alive at the default zoom.
            Pose(world.View, world.SurfaceHeight, centre, 47f, 55f, 0f);
            yield return null;
            using var recorder = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Scripts, "RTS.CombatFx", 90);
            var random = new System.Random(5);
            var frames = Stopwatch.StartNew();
            int drawn = 0, count = 0;
            while (frames.Elapsed.TotalSeconds < 3)
            {
                for (int i = 0; i < 1; i++)
                {
                    Vector3 point = centre + new Vector3((float)random.NextDouble() * 120f - 60f, 0f, (float)random.NextDouble() * 70f - 35f);
                    combat.GroundHit(point, random.Next(6) * 10, count);
                    point.y = world.SurfaceHeight(point) + 2.2f;
                    combat.Muzzle(-1, point, Quaternion.Euler(0, count * 37f, 0) * Vector3.forward, 1f, count % 2 == 0 ? "meriam" : "kecil", count, 1f, 1 + count % 4);
                }
                drawn = Mathf.Max(drawn, combat.TestCards().Drawn);
                count++;
                yield return null;
            }
            double total = 0;
            for (int i = 0; i < recorder.Count; i++) total += recorder.GetSample(i).Value;
            Note($"TINGKAT crowded: {drawn} cards drawn at most, {count / frames.Elapsed.TotalSeconds:0} fps, CombatFx {total / Math.Max(1, recorder.Count) / 1e6:0.00} ms per frame");
            yield return Capture(world.View, "tingkat-ramai.png");
            world.Suspended = false;
        }

        // Real firing: every armed unit shells its own patch of open ground (ATTACK on the ground, as a player can order it).
        // Reports the explosion size each weapon got from Recoil and films the lanes from the game's camera.
        private IEnumerator LiveFireRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 120 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded) throw new InvalidOperationException("Live fire could not load: " + match?.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var combat = match.GetComponent<CombatEffects>();
            yield return new WaitForSecondsRealtime(2f);   // the match start sets Suspended itself
            GalanganPathTest.TestLockCamera = true;
            world.Suspended = true;
            // Lanes 11 m apart, firing north. Range: metres to the ground that is shelled.
            (string Key, float Range)[][] groups =
            {
                new[] { ("tank_ringan_f2", 22f), ("medium_tank_f2", 24f), ("medium_tank", 24f), ("heavy_tank", 24f), ("tank_mbt_t2_f1", 25f), ("riot_tank", 17f), ("robot_riot_f2", 20f) },
                new[] { ("medium_tank_destroyer_f2", 25f), ("tank_destroyer_t2_f1", 26f), ("tank_mbt_t2_f2", 26f), ("heavy_tank_f2", 24f), ("robot_penyerbu", 25f), ("robot_assault_t2_f1", 25f), ("tank_ringan", 21f) },
                new[] { ("robot_infanteri", 17f), ("robot_roket_f2", 19f), ("robot_mg_t2_f1", 20f), ("robot_penyerbu_f2", 23f), ("raider_f2", 17f), ("pengintai_f2", 14f), ("robot_assault_t2_f2", 24f) },
            };
            Vector3 centre = new(-348f, 0f, -150f);
            const float Lane = 11f;
            for (int g = 0; g < groups.Length; g++)
            {
                var lanes = groups[g];
                var hits = new Dictionary<int, SortedDictionary<int, int>>();
                var events = new SortedDictionary<string, int>();
                var samples = new List<string>();
                match.TestCombatEvent = p =>
                {
                    string kind = p[2] switch
                    {
                        "v2_impact" => $"v2_impact small={p[7]} ground={p[8]} open={(p.Length > 10 ? p[10] : "-")}",
                        "rts_benturan" => $"rts_benturan {p[3]} open={(p.Length > 12 ? p[12] : "-")}",
                        _ => p[2],
                    };
                    events[kind] = events.TryGetValue(kind, out int n) ? n + 1 : 1;
                    if (p[2] == "v2_impact" && samples.Count < 6)
                        samples.Add(string.Join("|", p) + $" ground={world.SurfaceHeight(new Vector3(float.Parse(p[3], System.Globalization.CultureInfo.InvariantCulture) / 8f - world.HalfWidth, 0f, float.Parse(p[5], System.Globalization.CultureInfo.InvariantCulture) / 8f - world.HalfDepth)):0.00}");
                };
                float At(int lane) => centre.x + (lane - (lanes.Length - 1) * .5f) * Lane;
                combat.TestGroundHit = (point, blast) =>
                {
                    int lane = Mathf.RoundToInt((point.x - centre.x) / Lane + (lanes.Length - 1) * .5f);
                    if (!hits.TryGetValue(lane, out var list)) hits[lane] = list = new SortedDictionary<int, int>();
                    list[blast] = list.TryGetValue(blast, out int n) ? n + 1 : 1;
                };
                Pose(world.View, world.SurfaceHeight, centre + Vector3.forward * 10f, 30f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.4f);
                for (int i = 0; i < lanes.Length; i++)
                {
                    var point = new Vector3(At(i), 0f, centre.z);
                    point.y = world.SurfaceHeight(point);
                    var screen = world.View.WorldToScreenPoint(point);
                    match.ArmSpawn(match.SandboxCatalog().First(entry => entry.Key == lanes[i].Key).Id, 0, 1);
                    match.Click(new Vector2(screen.x, screen.y), false, false);
                    match.Click(new Vector2(screen.x, screen.y), true, false);
                }
                yield return new WaitForSecondsRealtime(1.3f);
                for (int i = 0; i < lanes.Length; i++)
                    match.TestAttackGround(new Vector3(At(i), 0f, centre.z + lanes[i].Range), match.TestIds(lanes[i].Key));
                var clock = Stopwatch.StartNew();
                int shot = 0;
                while (clock.Elapsed.TotalSeconds < 9)
                {
                    // Four bursts of three pictures in a row: flash, fireball and smoke of the same shots.
                    if (shot < 12 && clock.Elapsed.TotalSeconds > 1.2 + shot / 3 * 1.7 + shot % 3 * .13)
                        yield return Capture(world.View, $"tempur-{g}-{shot++:00}.png");
                    else yield return null;
                }
                for (int i = 0; i < lanes.Length; i++)
                    Note($"TEMPUR {lanes[i].Key}: " + (hits.TryGetValue(i, out var list)
                        ? string.Join(", ", list.Select(pair => $"blast {pair.Key} x{pair.Value}")) : "no ground hit"));
                Note($"TEMPUR group {g}: cards {combat.TestCards()}; events " + string.Join(", ", events.Select(pair => $"{pair.Key} x{pair.Value}")));
                foreach (string sample in samples) Note("TEMPUR sample " + sample);
                match.SandboxClear(0);
                yield return new WaitForSecondsRealtime(1.5f);
            }
            combat.TestGroundHit = null;
            match.TestCombatEvent = null;
            GalanganPathTest.TestLockCamera = false;
            world.Suspended = false;
        }

        // Live Play Mode check for 4-tier baked natural tank cannon firing VFX (T1 Light, T2 Medium, T3 Heavy, T4 MBT).
        private IEnumerator CannonFxRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 120 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded)
                throw new InvalidOperationException("Cannon VFX test could not load: " + match?.LoadError);

            var world = match.GetComponent<GalanganPathTest>();
            var combat = match.GetComponent<CombatEffects>();
            int Def(string key) => match.SandboxCatalog().First(entry => entry.Key == key).Id;
            Vector2 ScreenOf(Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                return new Vector2(screen.x, screen.y);
            }
            void Spawn(string key, int team, Vector3 point)
            {
                match.ArmSpawn(Def(key), team, 1);
                match.Click(ScreenOf(point), false, false);
                match.Click(ScreenOf(point), true, false);
            }

            // Frame firing line cleanly so all 4 cannon tiers spawn side-by-side facing NORTH straight at the targets!
            Pose(world.View, world.SurfaceHeight, new Vector3(-348f, 0f, -132f), 46f, 55f, 0f);
            yield return new WaitForSecondsRealtime(.6f);

            // Durable Team 1 factory targets ~26 m NORTH of the firing line (all 5 tanks spawn facing +Z / North)
            Spawn("pabrik_t2_kendaraan_f2", 1, new Vector3(-360f, 0f, -116f));
            Spawn("pabrik_t2_robot_f2", 1, new Vector3(-338f, 0f, -116f));

            // Team 0 firing lineup spaced 9-10 m apart along X so heavy tanks have full clearance:
            // T1 Light -> T2 Medium -> T3 Heavy F1 -> T3 Heavy F2 -> T4 Tech 2 MBT F2
            Spawn("tank_ringan_f2", 0, new Vector3(-368f, 0f, -142f));
            Spawn("medium_tank", 0, new Vector3(-359f, 0f, -142f));
            Spawn("heavy_tank", 0, new Vector3(-349f, 0f, -142f));
            Spawn("heavy_tank_f2", 0, new Vector3(-339f, 0f, -142f));
            Spawn("tank_mbt_t2_f2", 0, new Vector3(-329f, 0f, -142f));

            world.Suspended = true;
            // 1) Close 3/4 view framing the 4-tier lineup as cannons open fire
            Pose(world.View, world.SurfaceHeight, new Vector3(-348f, 0f, -139f), 22f, 44f, 26f);
            var deadline = Time.realtimeSinceStartup + 24f;
            (int T1, int T2, int T3, int T4, int ActiveApi, int ActiveAsap, int GroundFlashes) stats = default;
            bool gotClose = false;
            while (Time.realtimeSinceStartup < deadline)
            {
                stats = combat.TestCannonFx();
                if (!gotClose && stats.T1 >= 1 && stats.T2 >= 1 && stats.T3 >= 1 && stats.T4 >= 1 && stats.ActiveApi >= 1)
                {
                    Note($"MERIAM DEKAT stats: T1={stats.T1} T2={stats.T2} T3={stats.T3} T4={stats.T4} activeApi={stats.ActiveApi} activeAsap={stats.ActiveAsap} lights={stats.GroundFlashes}");
                    yield return Capture(world.View, "efek-meriam-dekat.png");
                    gotClose = true;
                    // Pause slightly for post-fire sunlit gunsmoke visibility
                    yield return new WaitForSecondsRealtime(.24f);
                    stats = combat.TestCannonFx();
                    Note($"MERIAM ASAP stats: T1={stats.T1} T2={stats.T2} T3={stats.T3} T4={stats.T4} activeApi={stats.ActiveApi} activeAsap={stats.ActiveAsap} lights={stats.GroundFlashes}");
                    yield return Capture(world.View, "efek-meriam-asap.png");
                    break;
                }
                yield return null;
            }
            if (!gotClose) yield return Capture(world.View, "efek-meriam-dekat.png");

            // 2) Close-up specifically on F2 Heavy Tank (T3) + F2 Tech 2 MBT (T4) firing
            Pose(world.View, world.SurfaceHeight, new Vector3(-334f, 0f, -139f), 14f, 44f, 24f);
            int prevT3 = combat.TestCannonFx().T3;
            int prevT4 = combat.TestCannonFx().T4;
            deadline = Time.realtimeSinceStartup + 8f;
            while (Time.realtimeSinceStartup < deadline)
            {
                stats = combat.TestCannonFx();
                if ((stats.T3 > prevT3 || stats.T4 > prevT4) && stats.ActiveApi >= 1) break;
                yield return null;
            }
            Note($"MERIAM F2_HEAVY stats: T1={stats.T1} T2={stats.T2} T3={stats.T3} T4={stats.T4} activeApi={stats.ActiveApi} activeAsap={stats.ActiveAsap} lights={stats.GroundFlashes}");
            yield return Capture(world.View, "efek-meriam-t4-dekat.png");

            // 3) Wide 55-deg RTS camera framing all 4 cannon tiers together
            Pose(world.View, world.SurfaceHeight, new Vector3(-348f, 0f, -136f), 32f, 55f, 10f);
            deadline = Time.realtimeSinceStartup + 8f;
            int prevTotal = stats.T1 + stats.T2 + stats.T3 + stats.T4;
            while (Time.realtimeSinceStartup < deadline)
            {
                stats = combat.TestCannonFx();
                if (stats.T1 + stats.T2 + stats.T3 + stats.T4 > prevTotal + 1 && stats.ActiveApi >= 1) break;
                yield return null;
            }
            Note($"MERIAM RTS stats: T1={stats.T1} T2={stats.T2} T3={stats.T3} T4={stats.T4} activeApi={stats.ActiveApi} activeAsap={stats.ActiveAsap} lights={stats.GroundFlashes}");
            yield return Capture(world.View, "efek-meriam-rts.png");

            if (stats.T1 == 0 || stats.T2 == 0 || stats.T3 == 0 || stats.T4 == 0)
                throw new InvalidOperationException($"Not all 4 cannon tiers fired: T1={stats.T1} T2={stats.T2} T3={stats.T3} T4={stats.T4}");
            world.Suspended = false;
        }

        // ---------------------------------------------------------------- game views

        // Riot Tank F1 with the user's tracked model (2026-12-17): drives toward an enemy F2 infantry squad, the turret
        // and the hull machine gun (weapon 2, front arc) must turn and the squad must lose troopers. Shots: driving,
        // firing. Also run for the Medium Tank F1 (user model 2026-12-17): second part "mg" is the cupola gun on the
        // turret, so its turn is measured in world space (it also turns with the turret).
        private IEnumerator RiotTankRun(RtsInterface ui, string key = "riot_tank", string second = "smg", string tag = "riot-f1", string turretName = "turret")
        {
            bool onTurret = second == "mg";
            // Created directly (not through the menu's UI scheduler, which did not tick in this editor session).
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", sandbox: true); }
            catch (Exception exception) { throw new InvalidOperationException("Riot tank test could not start: " + exception.Message); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 300 && !match.Loaded && match.LoadError == null) yield return null;
            if (!match.Loaded)
                throw new InvalidOperationException("Riot tank test could not load: " + match.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var tankAt = new Vector3(-362f, 0f, -129.5f);
            // Heavy tank: enemy off the drive line, so the turret has to turn (and its aim can be watched). A tank sees 35 m.
            var enemyAt = tankAt + Vector3.right * 28f + (key == "heavy_tank" ? Vector3.forward * 16f
                : key == "tank_mbt_t2_f1" ? Vector3.forward * 8f : Vector3.zero);
            if (second == "belakang") enemyAt = tankAt + Vector3.left * 16f + Vector3.forward * 7f;
            int Definition(string key) => match.SandboxCatalog().First(entry => entry.Key == key).Id;
            Vector2 ScreenOf(Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                return new Vector2(screen.x, screen.y);
            }
            void Spawn(string key, int team, Vector3 point)
            {
                match.ArmSpawn(Definition(key), team, 1);
                match.Click(ScreenOf(point), false, false);
                match.Click(ScreenOf(point), true, false);
            }
            Pose(world.View, world.SurfaceHeight, (tankAt + enemyAt) * .5f, 40f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            Spawn(key, 0, tankAt);
            yield return new WaitForSecondsRealtime(1.5f);
            int tank = match.TestIds(key).Single();
            Note($"RIOT drive rigs: {match.TestDriveRigs()}");
            Transform Part(string name) => match.TestPose(tank, out _, out _)
                ? match.GetComponentsInChildren<Transform>(true).Where(t => t.name == name)
                    .OrderBy(t => Vector3.Distance(t.position, match.TestPosition(tank))).FirstOrDefault()
                : null;
            var turret = Part(turretName);
            var smg = Part(second);
            if (turret == null || smg == null) throw new InvalidOperationException($"{key} model lacks turret/{second} parts");
            var turretRest = turret.localRotation;
            var smgRest = onTurret ? smg.rotation : smg.localRotation;
            Vector3 start = match.TestPosition(tank);
            match.TestMove(tankAt + Vector3.right * 14f, new[] { tank });
            // Track phases (track_kiri, track_kiri_1..): count how often the shown one changes while driving.
            var phases = new[] { "track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3" }.Select(Part).ToArray();
            int phaseSwaps = 0, shown = -1;
            for (var driveEnd = Time.realtimeSinceStartup + 3f; Time.realtimeSinceStartup < driveEnd;)
            {
                int now = Array.FindIndex(phases, t => t != null && t.gameObject.activeInHierarchy);
                if (now != shown) { if (shown >= 0) phaseSwaps++; shown = now; }
                yield return null;
            }
            Note($"RIOT track phases found {phases.Count(t => t != null)}/4, swaps while driving {phaseSwaps}");
            Pose(world.View, world.SurfaceHeight, match.TestPosition(tank), 12f, 40f, 200f);
            yield return new WaitForSecondsRealtime(.3f);
            yield return Capture(world.View, tag + "-jalan.png");
            Note($"RIOT drove {Vector3.Distance(start, match.TestPosition(tank)):0.0} m in 3 s");
            Note($"RIOT gait: {match.TestGaitInfo()}");
            Spawn("robot_infanteri_f2", 1, enemyAt);
            int enemies0 = 0;
            float turretMax = 0f, smgMax = 0f;
            // Turret yaw / barrel pitch / left and right barrel kick every 0.1 s while fighting (heavytank: "main canon geter geter").
            var aimLog = key is "heavy_tank" or "tank_mbt_t2_f1" ? new System.Text.StringBuilder() : null;
            var barrel = Part("laras");
            // Twin gun barrels sit on the trunnion: their distance from laras is the recoil kick.
            float KickOf(string name) { var b = Part(name); return b == null ? -1f : Vector3.Distance(b.position, barrel.position); }
            var fightEnd = Time.realtimeSinceStartup + 25f;
            bool shot = false;
            while (Time.realtimeSinceStartup < fightEnd)
            {
                enemies0 = Math.Max(enemies0, match.TestIdsAnyTeam("robot_infanteri_f2"));
                if (turret == null || smg == null)
                {
                    Note($"RIOT parts gone during the fight: turret {turret == null} {second} {smg == null}, {key} alive {match.TestIds(key).Count()}");
                    break;
                }
                if (aimLog != null && barrel != null)
                    aimLog.Append($" {turret.localEulerAngles.y:0.0}/{barrel.localEulerAngles.x:0.0}/{KickOf("laras_kiri"):0.00}/{KickOf("laras_kanan"):0.00}");
                turretMax = Mathf.Max(turretMax, Quaternion.Angle(turretRest, turret.localRotation));
                smgMax = Mathf.Max(smgMax, Quaternion.Angle(smgRest, onTurret ? smg.rotation : smg.localRotation));
                if (!shot && smgMax > 5f && turretMax > 5f && Time.realtimeSinceStartup > fightEnd - 20f)
                {
                    shot = true;
                    match.SetPaused(true);
                    var at = match.TestPosition(tank);
                    Pose(world.View, world.SurfaceHeight, Vector3.Lerp(at, enemyAt, .3f), 16f, 45f, 180f);
                    yield return new WaitForSecondsRealtime(.4f);
                    yield return Capture(world.View, tag + "-tembak.png");
                    if (onTurret || key == "tank_mbt_t2_f1")
                    {
                        var toEnemy = enemyAt - at;
                        float Bearing(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
                        Note($"MG yaw vs turret {Mathf.DeltaAngle(Bearing(turret.forward), Bearing(smg.forward)):0} deg, " +
                             $"turret vs target {Mathf.DeltaAngle(Bearing(toEnemy), Bearing(turret.forward)):0} deg, " +
                             $"mg vs target {Mathf.DeltaAngle(Bearing(toEnemy), Bearing(smg.forward)):0} deg");
                        Pose(world.View, world.SurfaceHeight, at, 7f, 40f, 150f);
                        yield return new WaitForSecondsRealtime(.4f);
                        yield return Capture(world.View, tag + "-dekat.png");
                    }
                    match.SetPaused(false);
                    if (second == "belakang")
                    {
                        // Rear gun reloads in 3 s and a tracer lives about 0.3 s: 16 frames 0.2 s apart catch a shot.
                        Pose(world.View, world.SurfaceHeight, Vector3.Lerp(at, enemyAt, .45f), 22f, 50f, 180f);
                        for (int frame = 0; frame < 16; frame++)
                        {
                            yield return Capture(world.View, $"{tag}-tracer-{frame:00}.png");
                            yield return new WaitForSecondsRealtime(.2f);
                        }
                    }
                }
                yield return new WaitForSecondsRealtime(.1f);
            }
            if (aimLog != null) Note("AIM yaw/pitch:" + aimLog);
            Note($"RIOT turret turned up to {turretMax:0} deg, hull gun up to {smgMax:0} deg; squad {match.TestSquadInfo()}");
            // Notes, not throws: an exception inside this coroutine leaves the editor open (it never quits).
            if (turretMax < 5f) Note("ERROR Riot tank turret never turned");
            if (smgMax < 3f) Note($"ERROR {key} {second} never turned");
        }

        // Light Tank, Scout and Riot Tank F1 (user 2026-12-23): a machine-gun round must not kick the main barrel. The
        // three stand in a row and fire both guns at engineers in front; the time between two kicks of a barrel must be
        // the reload of its main gun.
        private IEnumerator BarrelKickRun()
        {
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", sandbox: true); }
            catch (Exception exception) { throw new InvalidOperationException("Barrel kick test could not start: " + exception.Message); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 300 && !match.Loaded && match.LoadError == null) yield return null;
            if (!match.Loaded) throw new InvalidOperationException("Barrel kick test could not load: " + match.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            void Spawn(string key, int team, int count, Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                Vector2 screen = world.View.WorldToScreenPoint(point);
                match.ArmSpawn(match.SandboxCatalog().First(entry => entry.Key == key).Id, team, count);
                match.Click(screen, false, false);
                match.Click(screen, true, false);
            }
            // Main gun reload (s) and barrel travel (m) of each tank.
            var tanks = new[] { ("tank_ringan", 1.65f, .102f), ("pengintai", .267f, .125f), ("riot_tank", .167f, .019f) };
            var middle = new Vector3(-362f, 0f, -129.5f);
            Pose(world.View, world.SurfaceHeight, middle, 34f, 55f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            for (int i = 0; i < 3; i++) Spawn(tanks[i].Item1, 0, 1, middle + Vector3.right * (8f * (i - 1)));
            yield return new WaitForSecondsRealtime(2f);
            var turret = new Transform[3];
            var barrel = new Transform[3];
            var rest = new Vector3[3];
            var ahead = new Vector3[3];
            for (int i = 0; i < 3; i++)
            {
                int id = match.TestIds(tanks[i].Item1).Single();
                match.TestPose(id, out var at, out var facing);
                Transform Part(string name) => match.GetComponentsInChildren<Transform>(true).Where(t => t.name == name)
                    .OrderBy(t => Vector3.Distance(t.position, at)).First();
                (turret[i], barrel[i]) = (Part("turret"), Part("laras"));
                rest[i] = Socket(i);
                ahead[i] = at + facing * Vector3.forward * 11f;
            }
            Vector3 Socket(int i) => Quaternion.Inverse(turret[i].rotation) * (barrel[i].position - turret[i].position);
            foreach (var point in ahead) Spawn("robot_insinyur", 1, 4, point);
            var kicks = new int[3];
            var kicking = new bool[3];
            var first = new float[3];
            var last = new float[3];
            var most = new float[3];
            float begin = Time.realtimeSinceStartup;
            int photos = 0, foes = -1;
            while (Time.realtimeSinceStartup < begin + 14f && (foes != 0 || Time.realtimeSinceStartup < begin + 3f))
            {
                yield return null;
                foes = match.TestIdsAnyTeam("robot_insinyur");
                for (int i = 0; i < 3; i++)
                {
                    float kick = Vector3.Distance(Socket(i), rest[i]), size = tanks[i].Item3;
                    most[i] = Mathf.Max(most[i], kick);
                    if (kick > size * .4f && !kicking[i])
                    {
                        last[i] = Time.realtimeSinceStartup;
                        if (kicks[i]++ == 0) first[i] = last[i];
                    }
                    kicking[i] = kick > size * .4f || (kicking[i] && kick > size * .2f);
                }
                if (photos < 2 && foes > 0 && Time.realtimeSinceStartup > begin + 1.6f + photos * .5f)
                {
                    match.SetPaused(true);
                    Pose(world.View, world.SurfaceHeight, Vector3.Lerp(middle, ahead[1], .4f), 17f, 40f, 215f);
                    yield return Capture(world.View, $"mg-f1-{++photos}.png");
                    match.SetPaused(false);
                }
            }
            for (int i = 0; i < 3; i++)
            {
                float every = kicks[i] > 1 ? (last[i] - first[i]) / (kicks[i] - 1) : 0f;
                Note($"MGF1 {tanks[i].Item1}: barrel kicked {kicks[i]} times, every {every:0.00} s (main gun reload {tanks[i].Item2:0.00} s), at most {most[i]:0.000} m");
                if (kicks[i] < 2) Note($"ERROR MGF1 {tanks[i].Item1} main gun hardly fired");
                else if (every < tanks[i].Item2 * .8f) Note($"ERROR MGF1 {tanks[i].Item1} machine gun kicks the main barrel");
            }
            Note($"MGF1 {Time.realtimeSinceStartup - begin:0.0} s, engineers left {foes}");
        }

        // Medium Tank F2 "138" (2026-12-22): close-ups against the Blender render, drive in a curve (wheels, steering,
        // radar), then an enemy off to the side: turret, alternating barrels and their kick.
        private IEnumerator MediumF2Run()
        {
            const string key = "medium_tank_f2", tag = "medium-f2";
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", sandbox: true); }
            catch (Exception exception) { throw new InvalidOperationException("Medium F2 test could not start: " + exception.Message); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 300 && !match.Loaded && match.LoadError == null) yield return null;
            if (!match.Loaded) throw new InvalidOperationException("Medium F2 test could not load: " + match.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var tankAt = new Vector3(-362f, 0f, -129.5f);
            void Spawn(string k, int team, Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                Vector2 screen = world.View.WorldToScreenPoint(point);
                match.ArmSpawn(match.SandboxCatalog().First(entry => entry.Key == k).Id, team, 1);
                match.Click(screen, false, false);
                match.Click(screen, true, false);
            }
            Pose(world.View, world.SurfaceHeight, tankAt, 40f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            Spawn(key, 0, tankAt);
            yield return new WaitForSecondsRealtime(1.5f);
            var ids = match.TestIds(key).ToArray();
            if (ids.Length != 1) { Note($"ERROR MEDF2 spawned {ids.Length}"); yield break; }
            int tank = ids[0];
            var model = match.TestModel(tank);
            Transform Part(string name) => model.GetComponentsInChildren<Transform>(true).First(t => t.name == name);
            Note($"MEDF2 triangles {model.GetComponentsInChildren<MeshFilter>(true).Sum(f => f.sharedMesh == null ? 0 : f.sharedMesh.triangles.Length / 3)}, "
                + $"texture {model.GetComponentInChildren<MeshRenderer>().sharedMaterial.GetTexture("_BaseMap").width} {((Texture2D)model.GetComponentInChildren<MeshRenderer>().sharedMaterial.GetTexture("_BaseMap")).format} + {((Texture2D)model.GetComponentInChildren<MeshRenderer>().sharedMaterial.GetTexture("_Mask")).format}, pbr {model.GetComponentInChildren<MeshRenderer>().sharedMaterial.GetFloat("_Pbr")}");
            foreach (string name in new[] { "roda_kiri_01", "roda_kanan_02", "turret", "laras_kiri", "moncong", "radar_elevasi" })
                Note($"MEDF2 {name} at {model.InverseTransformPoint(Part(name).position):F3}");
            float yaw0 = model.eulerAngles.y;
            var shots = new[] { ("depan", 7.5f, 24f, 128f), ("samping", 8f, 12f, 90f), ("belakang", 8f, 28f, 320f), ("rts", 32f, 55f, 150f) };
            match.SetPaused(true);
            foreach (var (name, distance, pitch, yaw) in shots)
            {
                Pose(world.View, world.SurfaceHeight, match.TestPosition(tank), distance, pitch, yaw0 + yaw);
                yield return new WaitForSecondsRealtime(.6f);
                yield return Capture(world.View, $"{tag}-{name}.png");
            }
            match.SetPaused(false);
            Transform wheel = Part("roda_kiri_01"), steer = Part("kemudi_kiri"), radar = Part("radar_putar"), dish = Part("radar_elevasi"), turret = Part("turret");
            Vector3 start = match.TestPosition(tank), last = start;
            float steerMax = 0f, speedMax = 0f, dishGap = 0f, dishRest = Vector3.Distance(dish.position, radar.position);
            float radar0 = radar.localEulerAngles.y, wheelTurn = 0f;
            var wheelLast = wheel.localRotation;
            match.TestMove(tankAt + new Vector3(24f, 0f, 14f), new[] { tank });
            bool photographed = false;
            float begun = Time.realtimeSinceStartup, clock = begun;
            while (Time.realtimeSinceStartup < begun + 5f)
            {
                yield return new WaitForSecondsRealtime(.1f);
                var now = match.TestPosition(tank);
                speedMax = Mathf.Max(speedMax, Vector3.Distance(now, last) / (Time.realtimeSinceStartup - clock));
                (last, clock) = (now, Time.realtimeSinceStartup);
                steerMax = Mathf.Max(steerMax, Mathf.Abs(Mathf.DeltaAngle(0f, steer.localEulerAngles.y)));
                wheelTurn += Quaternion.Angle(wheelLast, wheel.localRotation);
                wheelLast = wheel.localRotation;
                dishGap = Mathf.Max(dishGap, Mathf.Abs(Vector3.Distance(dish.position, radar.position) - dishRest));
                if (!photographed && Time.realtimeSinceStartup > begun + 1.2f)
                {
                    photographed = true;
                    match.SetPaused(true);
                    yield return new WaitForSecondsRealtime(.3f);
                    Pose(world.View, world.SurfaceHeight, match.TestPosition(tank), 9f, 30f, model.eulerAngles.y + 128f);
                    yield return new WaitForSecondsRealtime(.3f);
                    yield return Capture(world.View, tag + "-jalan.png");
                    match.SetPaused(false);
                }
            }
            Note($"MEDF2 drove {Vector3.Distance(start, last):0.0} m, top {speedMax:0.0} m/s, steering {steerMax:0.0} deg, wheel turned {wheelTurn:0} deg, "
                + $"radar {Mathf.DeltaAngle(radar0, radar.localEulerAngles.y):0} deg, dish gap {dishGap:0.0000} m");
            var at = match.TestPosition(tank);
            var enemyAt = at + new Vector3(6f, 0f, 28f);
            Pose(world.View, world.SurfaceHeight, (at + enemyAt) * .5f, 40f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.5f);
            Spawn("tank_mbt_t2_f1", 1, enemyAt);
            Transform[] guns = { Part("laras_kiri"), Part("laras_kanan") }, mounts = { Part("elevasi_kiri"), Part("elevasi_kanan") };
            float[] rest = guns.Select((g, i) => Vector3.Distance(g.position, mounts[i].position)).ToArray(), max = new float[2];
            var kicked = new bool[2];
            var order = new System.Text.StringBuilder();
            photographed = false;
            float turretMax = 0f, end = Time.realtimeSinceStartup + 12f, firstKick = 0f, lastKick = 0f;
            while (Time.realtimeSinceStartup < end && guns[0] != null)
            {
                turretMax = Mathf.Max(turretMax, Mathf.Abs(Mathf.DeltaAngle(0f, turret.localEulerAngles.y)));
                for (int i = 0; i < 2; i++)
                {
                    float kick = rest[i] - Vector3.Distance(guns[i].position, mounts[i].position);
                    max[i] = Mathf.Max(max[i], kick);
                    if (kick > .03f && !kicked[i])
                    {
                        order.Append(i == 0 ? "L" : "R");
                        lastKick = Time.realtimeSinceStartup;
                        if (firstKick == 0f) firstKick = lastKick;
                    }
                    kicked[i] = kick > .03f || (kicked[i] && kick > .005f);
                }
                if (!photographed && order.Length > 1 && kicked.Any(k => k))
                {
                    photographed = true;
                    match.SetPaused(true);
                    Pose(world.View, world.SurfaceHeight, match.TestPosition(tank), 10f, 32f, 60f);
                    yield return Capture(world.View, tag + "-tembak.png");
                    match.SetPaused(false);
                }
                yield return null;
            }
            Note($"MEDF2 turret {turretMax:0} deg, shots {order} every {(order.Length > 1 ? (lastKick - firstKick) / (order.Length - 1) : 0f):0.00} s, kick {max[0]:0.000}/{max[1]:0.000} m, gait {match.TestGaitInfo()}");
        }

        // Tank Destroyer F2 "139" (2026-12-23): close-ups against the Blender render, track phases, then an enemy 60 degrees
        // off the hull: the stopped hull turns, the gun traverses, fires and kicks back.
        private IEnumerator DestroyerF2Run()
        {
            const string key = "medium_tank_destroyer_f2", tag = "destroyer-f2";
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", sandbox: true); }
            catch (Exception exception) { throw new InvalidOperationException("Destroyer F2 test could not start: " + exception.Message); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 300 && !match.Loaded && match.LoadError == null) yield return null;
            if (!match.Loaded) throw new InvalidOperationException("Destroyer F2 test could not load: " + match.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var tankAt = new Vector3(-362f, 0f, -129.5f);
            void Spawn(string k, int team, Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                Vector2 screen = world.View.WorldToScreenPoint(point);
                match.ArmSpawn(match.SandboxCatalog().First(entry => entry.Key == k).Id, team, 1);
                match.Click(screen, false, false);
                match.Click(screen, true, false);
            }
            Pose(world.View, world.SurfaceHeight, tankAt, 40f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            Spawn(key, 0, tankAt);
            yield return new WaitForSecondsRealtime(1.5f);
            var ids = match.TestIds(key).ToArray();
            if (ids.Length != 1) { Note($"ERROR DESF2 spawned {ids.Length}"); yield break; }
            int tank = ids[0];
            var model = match.TestModel(tank);
            Transform Part(string name) => model.GetComponentsInChildren<Transform>(true).First(t => t.name == name);
            int Triangles(bool all) => model.GetComponentsInChildren<MeshFilter>(all).Sum(f => f.sharedMesh == null ? 0 : f.sharedMesh.triangles.Length / 3);
            var material = model.GetComponentInChildren<MeshRenderer>().sharedMaterial;
            var textures = new[] { "_BaseMap", "_Mask" }.Select(n => (Texture2D)material.GetTexture(n)).ToArray();
            Note($"DESF2 triangles shown {Triangles(false)} (file {Triangles(true)}), pbr {material.GetFloat("_Pbr")}, textures "
                + string.Join(", ", textures.Select(t => $"{t.width} {t.format} mips {t.mipmapCount}")));
            foreach (string name in new[] { "roda_kiri_01", "roda_kanan_06", "putar_meriam", "laras", "moncong", "optik" })
                Note($"DESF2 {name} at {model.InverseTransformPoint(Part(name).position):F3}");
            float yaw0 = model.eulerAngles.y;
            var shots = new[] { ("depan", 8.5f, 14f, 137f), ("samping", 8.5f, 12f, 90f), ("belakang", 8.5f, 30f, 320f), ("rts", 32f, 55f, 150f) };
            match.SetPaused(true);
            foreach (var (name, distance, pitch, yaw) in shots)
            {
                Pose(world.View, world.SurfaceHeight, match.TestPosition(tank), distance, pitch, yaw0 + yaw);
                yield return new WaitForSecondsRealtime(.6f);
                yield return Capture(world.View, $"{tag}-{name}.png");
            }
            match.SetPaused(false);
            Vector3 start = match.TestPosition(tank);
            var phases = new[] { "track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3" }.Select(Part).ToArray();
            var wheel = Part("roda_kiri_02");
            var wheelLast = wheel.localRotation;
            int swaps = 0, forward = 0, shown = 0, worst = 1;
            float wheelTurn = 0f;
            bool photographed = false;
            match.TestMove(start + model.forward * 16f, new[] { tank });
            for (float begun = Time.realtimeSinceStartup; Time.realtimeSinceStartup < begun + 5f;)
            {
                int visible = phases.Count(t => t.gameObject.activeInHierarchy && t.GetComponent<MeshRenderer>().enabled);
                if (visible != 1) worst = visible;
                int now = Array.FindIndex(phases, t => t.gameObject.activeInHierarchy && t.GetComponent<MeshRenderer>().enabled);
                if (now != shown) { swaps++; if (now == (shown + 1) % 4) forward++; shown = now; }
                wheelTurn += Quaternion.Angle(wheelLast, wheel.localRotation);
                wheelLast = wheel.localRotation;
                if (!photographed && now == 2 && Time.realtimeSinceStartup > begun + 1.5f)
                {
                    photographed = true;
                    match.SetPaused(true);
                    yield return new WaitForSecondsRealtime(.3f);
                    Pose(world.View, world.SurfaceHeight, match.TestPosition(tank), 6f, 8f, model.eulerAngles.y + 137f);
                    yield return new WaitForSecondsRealtime(.3f);
                    yield return Capture(world.View, tag + "-jalan.png");
                    match.SetPaused(false);
                }
                yield return null;
            }
            var at = match.TestPosition(tank);
            Note($"DESF2 drove {Vector3.Distance(start, at):0.0} m, track swaps {swaps} ({forward} forward), visible phases {(worst == 1 ? "always 1" : "ERROR " + worst)}, wheel turned {wheelTurn:0} deg");
            var enemyAt = at + Quaternion.Euler(0f, 60f, 0f) * model.forward * 34f;
            Pose(world.View, world.SurfaceHeight, (at + enemyAt) * .5f, 45f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.5f);
            Spawn("pabrik_kendaraan", 1, enemyAt);   // unarmed: only this gun is measured
            Transform gun = Part("laras"), mount = Part("putar_meriam"), sight = Part("optik"), muzzle = Part("moncong");
            float gunRest = Vector3.Distance(gun.position, mount.position);   // the parts are siblings in Unity
            float kickMax = 0f, yawMax = 0f, sightMax = 0f, missMax = 0f, first = 0f, last = 0f, heading0 = model.eulerAngles.y;
            int kicks = 0;
            bool kicking = false;
            photographed = false;
            float fightStart = Time.realtimeSinceStartup;
            var log = new System.Text.StringBuilder();
            int foes = -1;
            for (float end = Time.realtimeSinceStartup + 16f; Time.realtimeSinceStartup < end && gun != null;)
            {
                float kick = gunRest - Vector3.Distance(gun.position, mount.position);
                int alive = match.TestIdsAnyTeam("pabrik_kendaraan");
                if (alive != foes) log.Append($" {Time.realtimeSinceStartup - fightStart:0.0}s factories {foes = alive};");
                kickMax = Mathf.Max(kickMax, kick);
                yawMax = Mathf.Max(yawMax, Mathf.Abs(Mathf.DeltaAngle(0f, mount.localEulerAngles.y)));
                sightMax = Mathf.Max(sightMax, Mathf.Abs(Mathf.DeltaAngle(0f, sight.localEulerAngles.y)));
                if (kick > .05f && !kicking)
                {
                    kicks++;
                    log.Append($" {Time.realtimeSinceStartup - fightStart:0.0}s shot;");
                    last = Time.realtimeSinceStartup;
                    if (first == 0f) first = last;
                    Vector3 aim = muzzle.position - mount.position, want = enemyAt - mount.position;
                    aim.y = want.y = 0f;
                    missMax = Mathf.Max(missMax, Vector3.Angle(aim, want));
                }
                kicking = kick > .05f || (kicking && kick > .01f);
                if (!photographed && kicking)
                {
                    photographed = true;
                    match.SetPaused(true);
                    Pose(world.View, world.SurfaceHeight, match.TestPosition(tank), 14f, 32f, model.eulerAngles.y + 100f);
                    yield return Capture(world.View, tag + "-tembak.png");
                    match.SetPaused(false);
                }
                yield return null;
            }
            if (gun == null) { Note("ERROR DESF2 destroyed during the fight"); yield break; }
            Note($"DESF2 hull turned {Mathf.Abs(Mathf.DeltaAngle(heading0, model.eulerAngles.y)):0} deg, gun traverse max {yawMax:0.0}, sight max {sightMax:0}, shots {kicks} every {(kicks > 1 ? (last - first) / (kicks - 1) : 0f):0.00} s, "
                + $"barrel off target at most {missMax:0.0} deg, kick {kickMax:0.000} m");
            Note("DESF2 log:" + log);
            if (kicks == 0) Note("ERROR DESF2 gun never fired");
        }

        // Medium Artillery F2 "141" (2026-12-23): close-ups against the Blender render, track phases, the gun staying in its slot
        // while the hull rocks, then an enemy 60 m away and 100 degrees off the hull, seen by a scout: the hull turns to it.
        // light = Light Artillery F2 "155": the same, plus three enemies close by for its machine guns.
        private IEnumerator ArtilleryF2Run(bool light)
        {
            string key = light ? "artileri_ringan_f2" : "medium_artileri_f2", tag = light ? "artillery-light-f2" : "artillery-f2";
            string label = light ? "LARF2" : "ARTF2", pivot = light ? "elevasi_utama" : "putar_meriam";
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", sandbox: true); }
            catch (Exception exception) { throw new InvalidOperationException("Artillery F2 test could not start: " + exception.Message); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 300 && !match.Loaded && match.LoadError == null) yield return null;
            if (!match.Loaded) throw new InvalidOperationException("Artillery F2 test could not load: " + match.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var tankAt = new Vector3(-362f, 0f, -129.5f);
            void Spawn(string k, int team, Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                Vector2 screen = world.View.WorldToScreenPoint(point);
                match.ArmSpawn(match.SandboxCatalog().First(entry => entry.Key == k).Id, team, 1);
                match.Click(screen, false, false);
                match.Click(screen, true, false);
            }
            Pose(world.View, world.SurfaceHeight, tankAt, 40f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            Spawn(key, 0, tankAt);
            yield return new WaitForSecondsRealtime(1.5f);
            var ids = match.TestIds(key).ToArray();
            if (ids.Length != 1) { Note($"ERROR {label} spawned {ids.Length}"); yield break; }
            int tank = ids[0];
            var model = match.TestModel(tank);
            Transform Part(string name) => model.GetComponentsInChildren<Transform>(true).First(t => t.name == name);
            int Triangles(bool all) => model.GetComponentsInChildren<MeshFilter>(all).Sum(f => f.sharedMesh == null ? 0 : f.sharedMesh.triangles.Length / 3);
            var material = model.GetComponentInChildren<MeshRenderer>().sharedMaterial;
            var textures = new[] { "_BaseMap", "_Mask" }.Select(n => (Texture2D)material.GetTexture(n)).ToArray();
            Note($"{label} triangles shown {Triangles(false)} (file {Triangles(true)}), pbr {material.GetFloat("_Pbr")}, textures "
                + string.Join(", ", textures.Select(t => $"{t.width} {t.format} mips {t.mipmapCount}")));
            foreach (string name in light ? new[] { "roda_kiri_01", "roda_kanan_05", pivot, "laras", "moncong", "optik", "mg_kiri", "moncong_mg_kiri" }
                    : new[] { "roda_kiri_01", "roda_kanan_06", pivot, "laras", "moncong", "optik", "palka" })
                Note($"{label} {name} at {model.InverseTransformPoint(Part(name).position):F3}");
            float yaw0 = model.eulerAngles.y;
            var shots = new[] { ("depan", 9f, 20f, 220f), ("samping", 9f, 10f, 270f), ("belakang", 9f, 30f, 320f), ("rts", 32f, 55f, 150f) };
            match.SetPaused(true);
            foreach (var (name, distance, pitch, yaw) in shots)
            {
                Pose(world.View, world.SurfaceHeight, match.TestPosition(tank) + model.forward * 2f, distance, pitch, yaw0 + yaw);
                world.View.transform.position += Vector3.up * 1.6f;
                yield return new WaitForSecondsRealtime(.6f);
                yield return Capture(world.View, $"{tag}-{name}.png");
            }
            match.SetPaused(false);
            Vector3 start = match.TestPosition(tank);
            var phases = new[] { "track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3" }.Select(Part).ToArray();
            var wheel = Part("roda_kiri_02");
            var wheelLast = wheel.localRotation;
            int swaps = 0, forward = 0, shown = 0, worst = 1;
            float wheelTurn = 0f, rock = 0f, slip = 0f;
            Transform hull = Part("badan"), slot = Part(pivot);
            Vector3 slotAt = hull.InverseTransformPoint(slot.position);
            bool photographed = false;
            match.TestMove(start + model.forward * 16f, new[] { tank });
            for (float begun = Time.realtimeSinceStartup; Time.realtimeSinceStartup < begun + 5f;)
            {
                int visible = phases.Count(t => t.gameObject.activeInHierarchy && t.GetComponent<MeshRenderer>().enabled);
                if (visible != 1) worst = visible;
                int now = Array.FindIndex(phases, t => t.gameObject.activeInHierarchy && t.GetComponent<MeshRenderer>().enabled);
                if (now != shown) { swaps++; if (now == (shown + 1) % 4) forward++; shown = now; }
                wheelTurn += Quaternion.Angle(wheelLast, wheel.localRotation);
                wheelLast = wheel.localRotation;
                rock = Mathf.Max(rock, Quaternion.Angle(Quaternion.identity, hull.parent.localRotation));
                slip = Mathf.Max(slip, Vector3.Distance(slotAt, hull.InverseTransformPoint(slot.position)));
                if (!photographed && now == 2 && Time.realtimeSinceStartup > begun + 1.5f)
                {
                    photographed = true;
                    match.SetPaused(true);
                    yield return new WaitForSecondsRealtime(.3f);
                    Pose(world.View, world.SurfaceHeight, match.TestPosition(tank), 6f, 8f, model.eulerAngles.y + 137f);
                    yield return new WaitForSecondsRealtime(.3f);
                    yield return Capture(world.View, tag + "-jalan.png");
                    match.SetPaused(false);
                }
                yield return null;
            }
            var at = match.TestPosition(tank);
            Note($"{label} drove {Vector3.Distance(start, at):0.0} m, track swaps {swaps} ({forward} forward), visible phases {(worst == 1 ? "always 1" : "ERROR " + worst)}, wheel turned {wheelTurn:0} deg, hull rocks {rock:0.0} deg, gun slips in its slot {slip * 100f:0.0} cm");
            var enemyAt = at + Quaternion.Euler(0f, 100f, 0f) * model.forward * 60f;
            Pose(world.View, world.SurfaceHeight, (at + enemyAt) * .5f, 60f, 55f, 0f);
            yield return new WaitForSecondsRealtime(.5f);
            Spawn("pengintai_f2", 0, enemyAt + Vector3.Cross(enemyAt - at, Vector3.up).normalized * 27f);   // spotter, too far to shoot
            Spawn("pabrik_kendaraan", 1, enemyAt);   // unarmed: only this gun is measured
            Transform gun = Part("laras"), mount = Part(pivot), sight = Part("optik"), muzzle = Part("moncong");
            float gunRest = Vector3.Distance(gun.position, mount.position);   // the parts are siblings in Unity
            float elevation = 0f, kickMax = 0f, yawMax = 0f, sightMax = 0f, missMax = 0f, first = 0f, last = 0f, heading0 = model.eulerAngles.y;
            int kicks = 0;
            bool kicking = false;
            photographed = false;
            float fightStart = Time.realtimeSinceStartup;
            var log = new System.Text.StringBuilder();
            int foes = -1;
            for (float end = Time.realtimeSinceStartup + 16f; Time.realtimeSinceStartup < end && gun != null;)
            {
                float kick = gunRest - Vector3.Distance(gun.position, mount.position);
                int alive = match.TestIdsAnyTeam("pabrik_kendaraan");
                if (alive != foes) log.Append($" {Time.realtimeSinceStartup - fightStart:0.0}s factories {foes = alive};");
                kickMax = Mathf.Max(kickMax, kick);
                yawMax = Mathf.Max(yawMax, Mathf.Abs(Mathf.DeltaAngle(0f, mount.localEulerAngles.y)));
                sightMax = Mathf.Max(sightMax, Mathf.Abs(Mathf.DeltaAngle(0f, sight.localEulerAngles.y)));
                if (kick > .05f && !kicking)
                {
                    kicks++;
                    log.Append($" {Time.realtimeSinceStartup - fightStart:0.0}s shot;");
                    last = Time.realtimeSinceStartup;
                    if (first == 0f) first = last;
                    Vector3 aim = muzzle.position - mount.position, want = enemyAt - mount.position;
                    aim.y = want.y = 0f;
                    missMax = Mathf.Max(missMax, Vector3.Angle(aim, want));
                    elevation = Mathf.Asin(Mathf.Clamp((muzzle.position - mount.position).normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
                }
                kicking = kick > .05f || (kicking && kick > .01f);
                if (!photographed && kicking)
                {
                    photographed = true;
                    match.SetPaused(true);
                    Pose(world.View, world.SurfaceHeight, match.TestPosition(tank) + model.forward * 3f, 13f, 22f, model.eulerAngles.y + 250f);
                    world.View.transform.position += Vector3.up * 3f;
                    yield return Capture(world.View, tag + "-tembak.png");
                    match.SetPaused(false);
                }
                yield return null;
            }
            if (gun == null) { Note($"ERROR {label} destroyed during the fight"); yield break; }
            Note($"{label} hull turned {Mathf.Abs(Mathf.DeltaAngle(heading0, model.eulerAngles.y)):0} deg, gun traverse max {yawMax:0.0}, sight max {sightMax:0}, shots {kicks} every {(kicks > 1 ? (last - first) / (kicks - 1) : 0f):0.00} s, "
                + $"barrel off target at most {missMax:0.0} deg, elevation {elevation:0} deg, kick {kickMax:0.000} m");
            Note($"{label} log:" + log);
            if (kicks == 0) Note($"ERROR {label} gun never fired");
            if (light)
            {
                // Machine guns: one unarmed enemy in front, left and right, inside the howitzer's minimum range.
                at = match.TestPosition(tank);
                Pose(world.View, world.SurfaceHeight, at, 38f, 60f, model.eulerAngles.y);
                yield return new WaitForSecondsRealtime(.5f);
                var sides = new[] { "mg_depan", "mg_kiri", "mg_kanan" }.Select(name =>
                    (name, Vector3.ProjectOnPlane(Part("moncong_" + name).position - Part(name).position, Vector3.up).normalized)).ToArray();
                Note($"{label} guns at rest, degrees from the front: {string.Join(", ", sides.Select(side => $"{side.Item1} {Vector3.SignedAngle(model.forward, side.Item2, Vector3.up):0}"))}");
                foreach (var (_, way) in sides) Spawn("robot_insinyur", 1, at + way * 15f);
                float close = Time.realtimeSinceStartup;
                var best = new float[3];
                var least = new float[] { 180f, 180f, 180f };
                int shot = 0, barrelKicks = 0;   // only the howitzer may kick the barrel, never a machine gun
                kicking = false;
                foes = -1;
                log.Clear();
                while (Time.realtimeSinceStartup < close + 25f && (foes != 0 || Time.realtimeSinceStartup < close + 2f))   // they appear a moment after the click
                {
                    yield return null;
                    int alive = match.TestIdsAnyTeam("robot_insinyur");
                    if (alive != foes) log.Append($" {Time.realtimeSinceStartup - close:0.0}s enemies {foes = alive};");
                    float kick = gunRest - Vector3.Distance(gun.position, mount.position);
                    if (kick > .05f && !kicking) barrelKicks++;
                    kicking = kick > .05f || (kicking && kick > .01f);
                    for (int k = 0; k < 3; k++)
                    {
                        Transform ball = Part(sides[k].Item1), tip = Part("moncong_" + sides[k].Item1);
                        Vector3 way = tip.position - ball.position;
                        best[k] = way.magnitude;
                        least[k] = Mathf.Min(least[k], Vector3.Angle(way, at + sides[k].Item2 * 15f - ball.position));
                    }
                    if (shot < 2 && Time.realtimeSinceStartup > close + 1.2f + shot * .6f)
                    {
                        match.SetPaused(true);
                        Pose(world.View, world.SurfaceHeight, at, shot == 0 ? 15f : 30f, shot == 0 ? 35f : 55f, model.eulerAngles.y + (shot == 0 ? 215f : 150f));
                        yield return Capture(world.View, $"{tag}-mg{++shot}.png");
                        match.SetPaused(false);
                    }
                }
                Note($"{label} machine guns: barrel to its enemy at best {string.Join(", ", sides.Select((side, k) => $"{side.Item1} {least[k]:0.0} deg ({best[k]:0.00} m)"))};{log} barrel kicks {barrelKicks}");
                if (barrelKicks > (Time.realtimeSinceStartup - close) / 4f + 2f) Note($"ERROR {label} machine guns kick the main barrel");
                if (foes != 0) Note($"ERROR {label} {foes} enemies left");
            }
            // From the factory: the barrel stays level under the door and goes up outside.
            var plantAt = tankAt + new Vector3(-45f, 0f, 25f);
            Pose(world.View, world.SurfaceHeight, plantAt, 40f, 55f, 0f);
            yield return new WaitForSecondsRealtime(.5f);
            Spawn("pabrik_kendaraan_f2", 0, plantAt);
            yield return new WaitForSecondsRealtime(1.5f);
            var plants = match.TestIds("pabrik_kendaraan_f2");
            if (plants.Length == 0) { Note($"ERROR {label} no factory"); yield break; }
            var plant = match.TestModel(plants[^1]);
            var before = new HashSet<int>(match.TestIds(key));
            Note($"{label} factory queued {match.TestProduceKey(plants[^1], key)}");
            int stage = 0;
            for (float end = Time.realtimeSinceStartup + 75f; Time.realtimeSinceStartup < end && stage < 3;)
            {
                yield return null;
                int made = match.TestIds(key).FirstOrDefault(id => !before.Contains(id));
                if (made == 0) continue;
                var body = match.TestModel(made);
                float ahead = Vector3.Dot(match.TestPosition(made) - plant.position, plant.forward);
                if (stage == 0 ? match.TestBuild(made) < .7f : ahead < (stage == 1 ? 5f : 11f)) continue;   // at 5 m the gun cradle and the sight are in the doorway
                Transform tip = null, root = null;
                foreach (var t in body.GetComponentsInChildren<Transform>()) { if (t.name == "moncong") tip = t; if (t.name == pivot) root = t; }
                Note($"{label} factory: built {match.TestBuild(made):0.00}, tank {ahead:0.0} m ahead, barrel {Mathf.Asin((tip.position - root.position).normalized.y) * Mathf.Rad2Deg:0} deg");
                match.SetPaused(true);   // also takes the camera from the match, so Pose holds
                Pose(world.View, world.SurfaceHeight, plant.position + plant.forward * 7f, 6f, 12f, plant.eulerAngles.y + 222f);
                world.View.transform.position += Vector3.up * 2f;
                yield return new WaitForSecondsRealtime(.2f);
                yield return Capture(world.View, $"{tag}-pabrik{++stage}.png");
                match.SetPaused(false);
            }
            if (stage < 3) Note($"ERROR {label} factory stage {stage}");
        }

        // Light Tank F2 "01" (2026-12-23): close-ups against the Blender render, track phases, gun and machine guns riding on the
        // hull, an unarmed enemy 22 m away and 130 degrees off the hull (the hull turns to it, no turret), then enemies left, right
        // and behind for the two machine guns, and out of the factory.
        private IEnumerator LightTankF2Run()
        {
            const string key = "tank_ringan_f2", tag = "light-f2";
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", sandbox: true); }
            catch (Exception exception) { throw new InvalidOperationException("Light Tank F2 test could not start: " + exception.Message); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 300 && !match.Loaded && match.LoadError == null) yield return null;
            if (!match.Loaded) throw new InvalidOperationException("Light Tank F2 test could not load: " + match.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var tankAt = new Vector3(-362f, 0f, -129.5f);
            void Spawn(string k, int team, Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                Vector2 screen = world.View.WorldToScreenPoint(point);
                match.ArmSpawn(match.SandboxCatalog().First(entry => entry.Key == k).Id, team, 1);
                match.Click(screen, false, false);
                match.Click(screen, true, false);
            }
            Pose(world.View, world.SurfaceHeight, tankAt, 40f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            Spawn(key, 0, tankAt);
            yield return new WaitForSecondsRealtime(1.5f);
            var ids = match.TestIds(key).ToArray();
            if (ids.Length != 1) { Note($"ERROR LITF2 spawned {ids.Length}"); yield break; }
            int tank = ids[0];
            var model = match.TestModel(tank);
            Transform Part(string name) => model.GetComponentsInChildren<Transform>(true).First(t => t.name == name);
            int Triangles(bool all) => model.GetComponentsInChildren<MeshFilter>(all).Sum(f => f.sharedMesh == null ? 0 : f.sharedMesh.triangles.Length / 3);
            var material = model.GetComponentInChildren<MeshRenderer>().sharedMaterial;
            var textures = new[] { "_BaseMap", "_Mask" }.Select(n => (Texture2D)material.GetTexture(n)).ToArray();
            Note($"LITF2 triangles shown {Triangles(false)} (file {Triangles(true)}), pbr {material.GetFloat("_Pbr")}, textures "
                + string.Join(", ", textures.Select(t => $"{t.width} {t.format} mips {t.mipmapCount}")));
            var riders = new[] { "elevasi_utama", "laras", "moncong", "optik", "mg_kiri", "moncong_mg_kiri", "mg_kanan", "moncong_mg_kanan" };
            foreach (string name in riders) Note($"LITF2 {name} at {model.InverseTransformPoint(Part(name).position):F3}");
            float yaw0 = model.eulerAngles.y;
            float gap = float.MaxValue;
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>().Where(f => f.name.StartsWith("track_")))
                foreach (var vertex in filter.sharedMesh.vertices)
                {
                    var point = filter.transform.TransformPoint(vertex);
                    gap = Mathf.Min(gap, point.y - world.SurfaceHeight(point));
                }
            Note($"LITF2 lowest track point {gap * 100f:0.0} cm above the ground");
            var shots = new[] { ("depan", 4.4f, 22f, 217f), ("samping", 4.4f, 10f, 270f), ("belakang", 4.4f, 28f, 325f), ("rts", 32f, 55f, 150f) };
            match.SetPaused(true);
            foreach (var (name, distance, pitch, yaw) in shots)
            {
                Pose(world.View, world.SurfaceHeight, match.TestPosition(tank), distance, pitch, yaw0 + yaw);
                world.View.transform.position += Vector3.up * .9f;
                yield return new WaitForSecondsRealtime(.6f);
                yield return Capture(world.View, $"{tag}-{name}.png");
            }
            match.SetPaused(false);
            Vector3 start = match.TestPosition(tank);
            var phases = new[] { "track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3" }.Select(Part).ToArray();
            Transform hull = Part("badan");
            var seats = riders.Select(name => hull.InverseTransformPoint(Part(name).position)).ToArray();
            int swaps = 0, forward = 0, shown = 0, worst = 1;
            float rock = 0f, slip = 0f, fastest = 0f, before = Time.time;
            Vector3 was = model.position;
            bool photographed = false;
            match.TestMove(start - model.forward * 24f, new[] { tank });   // about turn first, away from the base and its tower
            for (float begun = Time.realtimeSinceStartup; Time.realtimeSinceStartup < begun + 5f;)
            {
                int visible = phases.Count(t => t.gameObject.activeInHierarchy && t.GetComponent<MeshRenderer>().enabled);
                if (visible != 1) worst = visible;
                int now = Array.FindIndex(phases, t => t.gameObject.activeInHierarchy && t.GetComponent<MeshRenderer>().enabled);
                if (now != shown) { swaps++; if (now == (shown + 1) % 4) forward++; shown = now; }
                rock = Mathf.Max(rock, Quaternion.Angle(Quaternion.identity, hull.parent.localRotation));
                for (int i = 0; i < riders.Length; i++) slip = Mathf.Max(slip, Vector3.Distance(seats[i], hull.InverseTransformPoint(Part(riders[i]).position)));
                if (Time.time > before + .5f)
                {
                    fastest = Mathf.Max(fastest, Vector3.Distance(was, model.position) / (Time.time - before));
                    (was, before) = (model.position, Time.time);
                }
                if (!photographed && now == 2 && Time.realtimeSinceStartup > begun + 1.5f)
                {
                    photographed = true;
                    match.SetPaused(true);
                    yield return new WaitForSecondsRealtime(.3f);
                    Pose(world.View, world.SurfaceHeight, match.TestPosition(tank), 6f, 8f, model.eulerAngles.y + 137f);
                    yield return new WaitForSecondsRealtime(.3f);
                    yield return Capture(world.View, tag + "-jalan.png");
                    match.SetPaused(false);
                }
                yield return null;
            }
            var at = match.TestPosition(tank);
            Note($"LITF2 drove {Vector3.Distance(start, at):0.0} m, up to {fastest:0.0} m/s, track swaps {swaps} ({forward} forward), visible phases {(worst == 1 ? "always 1" : "ERROR " + worst)}, hull rocks {rock:0.0} deg, parts slip {slip * 100f:0.0} cm");
            var enemyAt = at + Quaternion.Euler(0f, 130f, 0f) * model.forward * 22f;
            Pose(world.View, world.SurfaceHeight, (at + enemyAt) * .5f, 40f, 55f, 0f);
            yield return new WaitForSecondsRealtime(.5f);
            Spawn("pabrik_kendaraan", 1, enemyAt);   // unarmed, out of the machine guns' reach: only the cannon is measured
            Transform gun = Part("laras"), mount = Part("elevasi_utama"), sight = Part("optik"), muzzle = Part("moncong");
            float gunRest = Vector3.Distance(gun.position, mount.position);   // the parts are siblings in Unity
            float Kick() => Mathf.Abs(gunRest - Vector3.Distance(gun.position, mount.position));
            float kickMax = 0f, sightMax = 0f, missMax = 0f, first = 0f, last = 0f, heading0 = model.eulerAngles.y, fight = Time.realtimeSinceStartup;
            int kicks = 0, photos = 0;
            bool kicking = false;
            for (float end = fight + 10f; Time.realtimeSinceStartup < end && gun != null;)
            {
                float kick = Kick();
                kickMax = Mathf.Max(kickMax, kick);
                sightMax = Mathf.Max(sightMax, Mathf.Abs(Mathf.DeltaAngle(0f, sight.localEulerAngles.y)));
                bool started = kick > .05f && !kicking;
                kicking = kick > .05f || (kicking && kick > .01f);
                if (started)
                {
                    kicks++;
                    last = Time.realtimeSinceStartup;
                    if (first == 0f) first = last;
                    Vector3 aim = muzzle.position - mount.position, want = enemyAt - mount.position;
                    aim.y = want.y = 0f;
                    missMax = Mathf.Max(missMax, Vector3.Angle(aim, want));
                    if (photos < 2)
                    {
                        match.SetPaused(true);
                        if (photos == 0) Pose(world.View, world.SurfaceHeight, match.TestPosition(tank) + model.forward * 1.5f, 8f, 52f, model.eulerAngles.y + 270f);   // the baked flash is made for the RTS pitch
                        else Pose(world.View, world.SurfaceHeight, match.TestPosition(tank) + model.forward * 6f, 32f, 55f, 0f);
                        yield return Capture(world.View, $"{tag}-tembak{++photos}.png");
                        match.SetPaused(false);
                    }
                }
                yield return null;
            }
            if (gun == null) { Note("ERROR LITF2 destroyed during the fight"); yield break; }
            Note($"LITF2 hull turned {Mathf.Abs(Mathf.DeltaAngle(heading0, model.eulerAngles.y)):0} deg, sight max {sightMax:0}, first shot {first - fight:0.0} s, shots {kicks} every {(kicks > 1 ? (last - first) / (kicks - 1) : 0f):0.00} s, "
                + $"barrel off target at most {missMax:0.0} deg, kick {kickMax:0.000} m");
            if (kicks == 0) Note("ERROR LITF2 gun never fired");
            // Machine guns: one unarmed enemy left, right and right behind.
            at = match.TestPosition(tank);
            Pose(world.View, world.SurfaceHeight, at, 38f, 60f, model.eulerAngles.y);
            yield return new WaitForSecondsRealtime(.5f);
            foreach (string name in new[] { "mg_kiri", "mg_kanan" })
                Note($"LITF2 {name} at rest {Vector3.SignedAngle(model.forward, Vector3.ProjectOnPlane(Part("moncong_" + name).position - Part(name).position, Vector3.up), Vector3.up):0} deg from the front");
            foreach (var way in new[] { -model.right, model.right, -model.forward }) Spawn("robot_insinyur", 1, at + way * 14f);
            float close = Time.realtimeSinceStartup;
            int foes = -1, barrelKicks = 0;
            photos = 0;
            kicking = false;
            var log = new System.Text.StringBuilder();
            var sweep = new float[2];
            while (Time.realtimeSinceStartup < close + 25f && (foes != 0 || Time.realtimeSinceStartup < close + 2f))   // they appear a moment after the click
            {
                yield return null;
                int alive = match.TestIdsAnyTeam("robot_insinyur");
                if (alive != foes) log.Append($" {Time.realtimeSinceStartup - close:0.0}s enemies {foes = alive};");
                float kick = Kick();
                if (kick > .05f && !kicking) barrelKicks++;
                kicking = kick > .05f || (kicking && kick > .01f);
                for (int k = 0; k < 2; k++)
                    sweep[k] = Mathf.Max(sweep[k], Mathf.Abs(Mathf.DeltaAngle(0f, Part(k == 0 ? "mg_kiri" : "mg_kanan").localEulerAngles.y)));
                if (photos < 3 && Time.realtimeSinceStartup > close + 1.1f + photos * .5f)
                {
                    match.SetPaused(true);
                    var (distance, pitch, yaw) = photos == 0 ? (6f, 35f, 325f) : photos == 1 ? (8f, 40f, 180f) : (32f, 55f, 0f);
                    Pose(world.View, world.SurfaceHeight, at, distance, pitch, (photos == 2 ? 0f : model.eulerAngles.y) + yaw);
                    yield return Capture(world.View, $"{tag}-mg{++photos}.png");
                    match.SetPaused(false);
                }
            }
            Note($"LITF2 machine guns turned up to {sweep[0]:0}/{sweep[1]:0} deg;{log} barrel kicks {barrelKicks}");
            if (barrelKicks > (Time.realtimeSinceStartup - close) / 1.5f + 2f) Note("ERROR LITF2 machine guns kick the main barrel");
            if (foes != 0) Note($"ERROR LITF2 {foes} enemies left");
            // Out of the factory.
            var plantAt = tankAt + new Vector3(-45f, 0f, 25f);
            Pose(world.View, world.SurfaceHeight, plantAt, 40f, 55f, 0f);
            yield return new WaitForSecondsRealtime(.5f);
            Spawn("pabrik_kendaraan_f2", 0, plantAt);
            yield return new WaitForSecondsRealtime(1.5f);
            var plants = match.TestIds("pabrik_kendaraan_f2");
            if (plants.Length == 0) { Note("ERROR LITF2 no factory"); yield break; }
            var plant = match.TestModel(plants[^1]);
            var old = new HashSet<int>(match.TestIds(key));
            Note($"LITF2 factory queued {match.TestProduceKey(plants[^1], key)}");
            int stage = 0;
            for (float end = Time.realtimeSinceStartup + 60f; Time.realtimeSinceStartup < end && stage < 2;)
            {
                yield return null;
                int made = match.TestIds(key).FirstOrDefault(id => !old.Contains(id));
                if (made == 0) continue;
                float ahead = Vector3.Dot(match.TestPosition(made) - plant.position, plant.forward);
                if (stage == 0 ? match.TestBuild(made) < .7f : ahead < 4f) continue;
                Note($"LITF2 factory: built {match.TestBuild(made):0.00}, tank {ahead:0.0} m ahead");
                match.SetPaused(true);   // also takes the camera from the match, so Pose holds
                Pose(world.View, world.SurfaceHeight, plant.position + plant.forward * 6f, 6f, 12f, plant.eulerAngles.y + 222f);
                world.View.transform.position += Vector3.up * 2f;
                yield return new WaitForSecondsRealtime(.2f);
                yield return Capture(world.View, $"{tag}-pabrik{++stage}.png");
                match.SetPaused(false);
            }
            if (stage < 2) Note($"ERROR LITF2 factory stage {stage}");
        }

        // Scout F2 "140" (2026-12-23): same run as the Destroyer 139, enemy 150 degrees off the hull: only the turret turns.
        private IEnumerator ScoutF2Run()
        {
            const string key = "pengintai_f2", tag = "scout-f2";
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", sandbox: true); }
            catch (Exception exception) { throw new InvalidOperationException("Scout F2 test could not start: " + exception.Message); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 300 && !match.Loaded && match.LoadError == null) yield return null;
            if (!match.Loaded) throw new InvalidOperationException("Scout F2 test could not load: " + match.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var tankAt = new Vector3(-362f, 0f, -129.5f);
            void Spawn(string k, int team, Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                Vector2 screen = world.View.WorldToScreenPoint(point);
                match.ArmSpawn(match.SandboxCatalog().First(entry => entry.Key == k).Id, team, 1);
                match.Click(screen, false, false);
                match.Click(screen, true, false);
            }
            Pose(world.View, world.SurfaceHeight, tankAt, 40f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            Spawn(key, 0, tankAt);
            yield return new WaitForSecondsRealtime(1.5f);
            var ids = match.TestIds(key).ToArray();
            if (ids.Length != 1) { Note($"ERROR SCOF2 spawned {ids.Length}"); yield break; }
            int tank = ids[0];
            var model = match.TestModel(tank);
            Transform Part(string name) => model.GetComponentsInChildren<Transform>(true).First(t => t.name == name);
            int Triangles(bool all) => model.GetComponentsInChildren<MeshFilter>(all).Sum(f => f.sharedMesh == null ? 0 : f.sharedMesh.triangles.Length / 3);
            var material = model.GetComponentInChildren<MeshRenderer>().sharedMaterial;
            var textures = new[] { "_BaseMap", "_Mask" }.Select(n => (Texture2D)material.GetTexture(n)).ToArray();
            Note($"SCOF2 triangles shown {Triangles(false)} (file {Triangles(true)}), pbr {material.GetFloat("_Pbr")}, textures "
                + string.Join(", ", textures.Select(t => $"{t.width} {t.format} mips {t.mipmapCount}")));
            foreach (string name in new[] { "roda_kiri_01", "roda_kanan_06", "turret", "laras", "moncong", "palka" })
                Note($"SCOF2 {name} at {model.InverseTransformPoint(Part(name).position):F3}");
            float yaw0 = model.eulerAngles.y;
            var shots = new[] { ("depan", 6f, 38f, 32f), ("samping", 6.5f, 12f, 90f), ("belakang", 6.5f, 30f, 220f), ("rts", 32f, 55f, 150f) };
            match.SetPaused(true);
            foreach (var (name, distance, pitch, yaw) in shots)
            {
                Pose(world.View, world.SurfaceHeight, match.TestPosition(tank), distance, pitch, yaw0 + yaw);
                yield return new WaitForSecondsRealtime(.6f);
                yield return Capture(world.View, $"{tag}-{name}.png");
            }
            match.SetPaused(false);
            Vector3 start = match.TestPosition(tank);
            var phases = new[] { "track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3" }.Select(Part).ToArray();
            var wheel = Part("roda_kiri_02");
            var wheelLast = wheel.localRotation;
            int swaps = 0, forward = 0, shown = 0, worst = 1;
            float wheelTurn = 0f;
            bool photographed = false;
            match.TestMove(start + model.forward * 16f, new[] { tank });
            for (float begun = Time.realtimeSinceStartup; Time.realtimeSinceStartup < begun + 4f;)
            {
                int visible = phases.Count(t => t.gameObject.activeInHierarchy && t.GetComponent<MeshRenderer>().enabled);
                if (visible != 1) worst = visible;
                int now = Array.FindIndex(phases, t => t.gameObject.activeInHierarchy && t.GetComponent<MeshRenderer>().enabled);
                if (now != shown) { swaps++; if (now == (shown + 1) % 4) forward++; shown = now; }
                wheelTurn += Quaternion.Angle(wheelLast, wheel.localRotation);
                wheelLast = wheel.localRotation;
                if (!photographed && now == 2 && Time.realtimeSinceStartup > begun + 1.5f)
                {
                    photographed = true;
                    match.SetPaused(true);
                    yield return new WaitForSecondsRealtime(.3f);
                    Pose(world.View, world.SurfaceHeight, match.TestPosition(tank), 6f, 8f, model.eulerAngles.y + 137f);
                    yield return new WaitForSecondsRealtime(.3f);
                    yield return Capture(world.View, tag + "-jalan.png");
                    match.SetPaused(false);
                }
                yield return null;
            }
            var at = match.TestPosition(tank);
            Note($"SCOF2 drove {Vector3.Distance(start, at):0.0} m, track swaps {swaps} ({forward} forward), visible phases {(worst == 1 ? "always 1" : "ERROR " + worst)}, wheel turned {wheelTurn:0} deg");
            var enemyAt = at + Quaternion.Euler(0f, 150f, 0f) * model.forward * 17f;
            Pose(world.View, world.SurfaceHeight, (at + enemyAt) * .5f, 45f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.5f);
            Spawn("pabrik_kendaraan", 1, enemyAt);   // unarmed: only this gun is measured
            Transform gun = Part("laras"), mount = Part("turret"), sight = Part("elevasi_mg"), muzzle = Part("moncong");
            float gunRest = Vector3.Distance(gun.position, mount.position);   // the parts are siblings in Unity
            float kickMax = 0f, yawMax = 0f, sightMax = 0f, missMax = 0f, first = 0f, last = 0f, heading0 = model.eulerAngles.y;
            int kicks = 0;
            bool kicking = false;
            photographed = false;
            float fightStart = Time.realtimeSinceStartup;
            var log = new System.Text.StringBuilder();
            int foes = -1;
            for (float end = Time.realtimeSinceStartup + 7f; Time.realtimeSinceStartup < end && gun != null;)
            {
                float kick = gunRest - Vector3.Distance(gun.position, mount.position);
                int alive = match.TestIdsAnyTeam("pabrik_kendaraan");
                if (alive != foes) log.Append($" {Time.realtimeSinceStartup - fightStart:0.0}s factories {foes = alive};");
                kickMax = Mathf.Max(kickMax, kick);
                yawMax = Mathf.Max(yawMax, Mathf.Abs(Mathf.DeltaAngle(0f, mount.localEulerAngles.y)));
                sightMax = Mathf.Max(sightMax, Mathf.Abs(Mathf.DeltaAngle(0f, sight.localEulerAngles.y)));
                if (kick > .025f && !kicking)
                {
                    kicks++;
                    log.Append($" {Time.realtimeSinceStartup - fightStart:0.0}s shot;");
                    last = Time.realtimeSinceStartup;
                    if (first == 0f) first = last;
                    Vector3 aim = muzzle.position - mount.position, want = enemyAt - mount.position;
                    aim.y = want.y = 0f;
                    missMax = Mathf.Max(missMax, Vector3.Angle(aim, want));
                }
                kicking = kick > .025f || (kicking && kick > .012f);
                if (!photographed && kicking)
                {
                    photographed = true;
                    match.SetPaused(true);
                    Pose(world.View, world.SurfaceHeight, match.TestPosition(tank), 14f, 32f, model.eulerAngles.y + 100f);
                    yield return Capture(world.View, tag + "-tembak.png");
                    match.SetPaused(false);
                }
                yield return null;
            }
            if (gun == null) { Note("ERROR SCOF2 destroyed during the fight"); yield break; }
            Note($"SCOF2 hull turned {Mathf.Abs(Mathf.DeltaAngle(heading0, model.eulerAngles.y)):0} deg, gun traverse max {yawMax:0.0}, mount yaw max {sightMax:0}, shots {kicks} every {(kicks > 1 ? (last - first) / (kicks - 1) : 0f):0.00} s, "
                + $"barrel off target at most {missMax:0.0} deg, kick {kickMax:0.000} m");
            Note("SCOF2 log:" + log);
            if (kicks == 0) Note("ERROR SCOF2 gun never fired");
        }

        // Mipmap streaming (2026-12-23): texture memory and loaded sizes far, at the RTS camera and close, how long the sharp
        // texture takes after a jump to close-up, then the frame cost with a crowd (streaming on/off in turns).
        private IEnumerator MipmapRun()
        {
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", sandbox: true); }
            catch (Exception exception) { throw new InvalidOperationException("Mipmap test could not start: " + exception.Message); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 300 && !match.Loaded && match.LoadError == null) yield return null;
            if (!match.Loaded) throw new InvalidOperationException("Mipmap test could not load: " + match.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var origin = new Vector3(-362f, 0f, -129.5f);
            void Spawn(string k, Vector3 point, int amount = 1)
            {
                point.y = world.SurfaceHeight(point);
                Vector2 screen = world.View.WorldToScreenPoint(point);
                match.ArmSpawn(match.SandboxCatalog().First(entry => entry.Key == k).Id, 0, amount);
                match.Click(screen, false, false);
                match.Click(screen, true, false);
            }
            string[] keys = { "medium_tank_f2", "medium_tank_destroyer_f2", "pengintai_f2", "medium_tank", "heavy_tank" };
            Pose(world.View, world.SurfaceHeight, origin, 45f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            for (int i = 0; i < keys.Length; i++) { Spawn(keys[i], origin + new Vector3(i * 9f - 18f, 0f, 0f)); yield return new WaitForSecondsRealtime(.3f); }
            yield return new WaitForSecondsRealtime(1.5f);
            Texture2D Skin(string k) => (Texture2D)match.TestModel(match.TestIds(k).First()).GetComponentInChildren<MeshRenderer>().sharedMaterial.GetTexture("_BaseMap");
            var skins = keys.Select(Skin).ToArray();
            string Mb(ulong bytes) => (bytes / 1048576f).ToString("0");
            string Sizes() => string.Join(" ", skins.Select((t, i) => $"{keys[i]}:{t.width >> t.loadedMipmapLevel}"));
            void Memory(string at) => Note($"MIP {at}: textures {Mb(Texture.currentTextureMemory)} MB (all mips {Mb(Texture.totalTextureMemory)}, wanted {Mb(Texture.desiredTextureMemory)}, not streamed {Mb(Texture.nonStreamingTextureMemory)}, streamed count {Texture.streamingTextureCount}, budget {QualitySettings.streamingMipmapsMemoryBudget:0}); {Sizes()}");
            bool Sharp() => skins.All(t => !t.streamingMipmaps || t.loadedMipmapLevel <= t.desiredMipmapLevel);
            Note($"MIP active {QualitySettings.streamingMipmapsActive}, streaming flag {string.Join(",", skins.Select(t => t.streamingMipmaps))}");
            match.SetPaused(true);
            foreach (bool discard in new[] { true, true })
            {
                                foreach (var (name, distance) in new[] { ("far", 160f), ("rts", 45f), ("close", 9f), ("far again", 160f) })
                {
                    var tank = match.TestPosition(match.TestIds(keys[1]).First());
                    Pose(world.View, world.SurfaceHeight, tank, distance, name == "close" ? 25f : 50f, 137f);
                    float begun = Time.realtimeSinceStartup, ready = -1f;
                    int frames = 0;
                    float slowest = 0f;
                    if (name == "close") yield return Capture(world.View, $"mip-{(discard ? "buang" : "simpan")}-awal.png");
                    var trail = new System.Text.StringBuilder();
                    int last = -1;
                    while (Time.realtimeSinceStartup < begun + 3f)
                    {
                        yield return null;
                        frames++;
                        if (frames > 1) slowest = Mathf.Max(slowest, Time.unscaledDeltaTime * 1000f);
                        int now = skins[1].width >> skins[1].loadedMipmapLevel;
                        if (now != last) trail.Append($" {(Time.realtimeSinceStartup - begun) * 1000f:0}ms:{last = now}");
                        if (ready < 0f && frames > 3 && Sharp()) ready = Time.realtimeSinceStartup - begun;
                    }
                    Memory($"discard {discard} {name}, ready {ready * 1000f:0} ms, slowest frame {slowest:0} ms, destroyer{trail}");
                    if (name == "close") yield return Capture(world.View, $"mip-{(discard ? "buang" : "simpan")}-akhir.png");
                }
            }
            match.SetPaused(false);
            for (int i = 0; i < 24; i++)
            {
                Spawn(keys[i % keys.Length], origin + new Vector3(i % 6 * 14f - 35f, 0f, i / 6 * 13f - 20f), 5);
                yield return new WaitForSecondsRealtime(.12f);
            }
            Pose(world.View, world.SurfaceHeight, origin, 60f, 50f, 0f);
            yield return new WaitForSecondsRealtime(4f);
            Note($"MIP crowd {keys.Sum(k => match.TestIds(k).Length)} tanks");
            var cost = new List<float>[] { new(), new() };
            for (int round = 0; round < 8; round++)
            {
                QualitySettings.streamingMipmapsActive = round % 2 == 0;
                yield return new WaitForSecondsRealtime(.7f);
                for (float end = Time.realtimeSinceStartup + 2f; Time.realtimeSinceStartup < end;) { yield return null; cost[round % 2].Add(Time.unscaledDeltaTime * 1000f); }
            }
            QualitySettings.streamingMipmapsActive = true;
            foreach (var list in cost) list.Sort();
            Note($"MIP frame median: streaming {cost[0][cost[0].Count / 2]:0.00} ms, off {cost[1][cost[1].Count / 2]:0.00} ms");
            Memory("crowd");
        }

        // Team strips of the green F2 units (2026-12-23): both teams side by side, at the RTS camera and close.
        private IEnumerator StripF2Run()
        {
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", sandbox: true); }
            catch (Exception exception) { throw new InvalidOperationException("Strip test could not start: " + exception.Message); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 300 && !match.Loaded && match.LoadError == null) yield return null;
            if (!match.Loaded) throw new InvalidOperationException("Strip test could not load: " + match.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var origin = new Vector3(-362f, 0f, -129.5f);
            world.Suspended = true;
            Pose(world.View, world.SurfaceHeight, origin, 30f, 55f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            var keys = new[] { "medium_tank_f2", "medium_tank_destroyer_f2", "pengintai_f2", "tank_insinyur_f2", "medium_artileri_f2", "artileri_ringan_f2", "tank_ringan_f2", "robot_riot_f2", "raider_f2" };
            match.SetPaused(false);
            for (int team = 0; team < 2; team++)
                for (int i = 0; i < keys.Length; i++)
                {
                    var point = origin + new Vector3((i - (keys.Length - 1) * .5f) * 9f, 0f, team == 0 ? -6f : 6f);
                    point.y = world.SurfaceHeight(point);
                    Vector2 screen = world.View.WorldToScreenPoint(point);
                    match.ArmSpawn(match.SandboxCatalog().First(entry => entry.Key == keys[i]).Id, team, 1);
                    match.Click(screen, false, false);
                    match.Click(screen, true, false);
                }
            for (float end = Time.realtimeSinceStartup + 4f; Time.realtimeSinceStartup < end && match.TestIds(keys[^1]).Length == 0;) yield return null;
            yield return new WaitForSecondsRealtime(.25f);
            match.SetPaused(true);
            foreach (string key in keys) Note($"STRIP {key} {match.TestIds(key).Length}");
            foreach (var (name, scale, pitch, yaw) in new[] { ("dekat", 11f, 42f, 25f), ("rts", 47f, 55f, 0f), ("jauh", 75f, 58f, 0f) })
            {
                Pose(world.View, world.SurfaceHeight, origin, scale, pitch, yaw);
                yield return new WaitForSecondsRealtime(.8f);
                yield return Capture(world.View, $"strip-{name}.png");
            }
            // Radar jammer ring of the Medium Tank F2 (dashed violet, 40 m) with its weapon range (38 m).
            match.TestSelectIds(match.TestIds(keys[0])[0]);
            Pose(world.View, world.SurfaceHeight, origin, 47f, 55f, 0f);
            yield return new WaitForSecondsRealtime(.8f);
            Note($"STRIP selected: {match.SelectionText}");
            yield return Capture(world.View, "strip-jammer.png");
        }

        // Engineer F2 "73" (2026-12-23): close-ups, drive, then buildings of different width: both arms must point forward at the
        // work, with neither laser through the cab or hull; at rest again afterwards.
        private IEnumerator EngineerF2Run()
        {
            const string key = "tank_insinyur_f2", tag = "engineer-f2";
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", sandbox: true); }
            catch (Exception exception) { throw new InvalidOperationException("Engineer F2 test could not start: " + exception.Message); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 300 && !match.Loaded && match.LoadError == null) yield return null;
            if (!match.Loaded) throw new InvalidOperationException("Engineer F2 test could not load: " + match.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var origin = new Vector3(-362f, 0f, -129.5f);
            Pose(world.View, world.SurfaceHeight, origin, 40f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            var known = new HashSet<int>(match.TestIds(key));
            var spot = origin; spot.y = world.SurfaceHeight(spot);
            Vector2 screen = world.View.WorldToScreenPoint(spot);
            match.ArmSpawn(match.SandboxCatalog().First(entry => entry.Key == key).Id, 0, 1);
            match.Click(screen, false, false);
            match.Click(screen, true, false);
            yield return new WaitForSecondsRealtime(1.5f);
            var fresh = match.TestIds(key).Where(id => !known.Contains(id)).ToArray();
            if (fresh.Length != 1) { Note($"ERROR ENGF2 spawned {fresh.Length}"); yield break; }
            int unit = fresh[0];
            var model = match.TestModel(unit);
            Transform Part(string name) => model.GetComponentsInChildren<Transform>(true).First(t => t.name == name);
            var skin = model.GetComponentInChildren<MeshRenderer>().sharedMaterial;
            Note($"ENGF2 triangles {model.GetComponentsInChildren<MeshFilter>(true).Sum(f => f.sharedMesh == null ? 0 : f.sharedMesh.triangles.Length / 3)}, "
                + $"{((Texture2D)skin.GetTexture("_BaseMap")).format} {skin.GetTexture("_BaseMap").width}, pbr {skin.GetFloat("_Pbr")}");
            foreach (string name in new[] { "roda_kiri_depan", "kabin", "nano", "nano_kanan" }) Note($"ENGF2 {name} at {model.InverseTransformPoint(Part(name).position):F3}");
            world.Suspended = true;   // the match camera stays off: only Pose moves the view
            foreach (var (name, pitch, yaw) in new[] { ("depan", 18f, 215f), ("belakang", 28f, 40f) })
            {
                Pose(world.View, world.SurfaceHeight, match.TestPosition(unit) + Vector3.up * 1.4f, 9f, pitch, model.eulerAngles.y + yaw);
                yield return new WaitForSecondsRealtime(.6f);
                yield return Capture(world.View, $"{tag}-{name}.png");
            }
            var wheel = Part("roda_kiri_depan"); var wheelLast = wheel.localRotation; float turned = 0f;
            Vector3 start = match.TestPosition(unit);
            match.TestMove(start + model.forward * 10f, new[] { unit });
            for (float end = Time.realtimeSinceStartup + 3.5f; Time.realtimeSinceStartup < end;)
            { yield return null; turned += Quaternion.Angle(wheelLast, wheel.localRotation); wheelLast = wheel.localRotation; }
            Note($"ENGF2 drove {Vector3.Distance(start, match.TestPosition(unit)):0.0} m, wheel turned {turned:0} deg");
            // Hull and cab as colliders: a ray along each laser must not hit them.
            var solid = new[] { "badan", "kabin" }.Select(n => { var c = Part(n).gameObject.AddComponent<MeshCollider>(); c.sharedMesh = Part(n).GetComponent<MeshFilter>().sharedMesh; return c; }).ToArray();
            var tips = new[] { "nano", "nano_kanan" }.Select(Part).ToArray();
            var barrels = new[] { "laras_laser_kiri", "laras_laser_kanan" }.Select(Part).ToArray();
            var sites = new[] { ("menara_pertahanan_f2", new Vector3(20f, 0f, 6f)), ("konverter_besi_f2", new Vector3(-6f, 0f, -20f)), ("pabrik_robot_f2", new Vector3(-24f, 0f, -22f)) };
            // Only the building that is asked for, from three sides.
            bool around = !string.IsNullOrEmpty(request.unit);
            if (around) sites = new[] { (-24f, -22f), (24f, -22f), (24f, 22f) }.Select(at => (request.unit, new Vector3(at.Item1, 0f, at.Item2))).ToArray();
            int photos = 0;
            foreach (var (building, away) in sites)
            {
                var site = match.TestPosition(unit) + away;
                string placed = match.TestBuildAt(unit, building, site);
                float begun = Time.realtimeSinceStartup;
                while (match.TestBuildTarget(unit) == null && Time.realtimeSinceStartup < begun + 14f) yield return null;
                if (match.TestBuildTarget(unit) == null) { Note($"ERROR ENGF2 never started {building} ({placed})"); continue; }
                yield return new WaitForSecondsRealtime(1.2f);
                int frames = 0, behind = 0; var hits = new int[4]; var where = new List<string>(); float yawMax = 0f, offMax = 0f; bool photographed = false; float width = 0f;
                for (float end = Time.realtimeSinceStartup + 5f; Time.realtimeSinceStartup < end;)
                {
                    yield return null;
                    var target = match.TestBuildTarget(unit);
                    if (target == null) break;
                    var lasers = match.TestLaserEnds(unit);
                    if (lasers == null) continue;
                    Physics.SyncTransforms();
                    for (int i = 0; i < 2; i++)
                    {
                        frames++;
                        var ray = new Ray(tips[i].position, lasers[i] - tips[i].position);
                        for (int c = 0; c < 2; c++)
                            if (solid[c].Raycast(ray, out var hit, Vector3.Distance(lasers[i], tips[i].position)) && hits[i * 2 + c]++ % 60 == 0 && where.Count < 8)
                                where.Add($"{(i == 0 ? "+x" : "-x")} {solid[c].name} hit {model.InverseTransformPoint(hit.point):F2} tip {model.InverseTransformPoint(tips[i].position):F2} end {model.InverseTransformPoint(lasers[i]):F1}");
                        if (Vector3.Dot(barrels[i].forward, model.forward) <= 0f) behind++;
                        yawMax = Mathf.Max(yawMax, Mathf.Abs(Mathf.DeltaAngle(model.eulerAngles.y, barrels[i].eulerAngles.y)));
                        offMax = Mathf.Max(offMax, Vector3.Angle(barrels[i].forward, ray.direction));
                    }
                    if (around && Time.realtimeSinceStartup > end - (photos % 2 == 0 ? 4f : .4f) && photos / 2 == Array.IndexOf(sites, (building, away)))
                    {
                        Vector3 from = match.TestPosition(unit), to = target.position;
                        Pose(world.View, world.SurfaceHeight, Vector3.Lerp(from, to, .6f) + Vector3.up * 2f, 11f, 38f, Quaternion.LookRotation(to - from).eulerAngles.y + 70f);
                        yield return Capture(world.View, $"{tag}-keliling-{++photos}.png");
                    }
                    else if (!around && !photographed && Time.realtimeSinceStartup > end - 3.5f)
                    {
                        photographed = true;
                        Vector3 at = match.TestPosition(unit);
                        width = Vector3.Distance(at, target.position);
                        Pose(world.View, world.SurfaceHeight, Vector3.Lerp(at, target.position, .45f) + Vector3.up, 9f, 30f, model.eulerAngles.y + 130f);
                        yield return Capture(world.View, $"{tag}-{building}.png");
                    }
                }
                Note($"ENGF2 {building}: distance {width:0.0} m, laser frames {frames}, hits +x hull/cab {hits[0]}/{hits[1]}, -x hull/cab {hits[2]}/{hits[3]}, pointing back {behind}, yaw max {yawMax:0} deg, barrel off laser {offMax:0.0} deg");
                foreach (string line in where) Note("ENGF2   " + line);
                if (frames == 0 || behind > 0) Note("ERROR ENGF2 lasers");
                match.TestStop(unit);
                yield return new WaitForSecondsRealtime(1f);
            }
            Note($"ENGF2 rest again: nano at {model.InverseTransformPoint(tips[0].position):F3}");
        }

        // Heavy Tank Destroyer F1 T2 (2026-12-20): drive (track phases), close-ups in three team colours, then an enemy
        // tank 90 degrees off the hull: the hull must turn while stopped, the casemate gun fires and kicks back.
        private IEnumerator TankDestroyerRun()
        {
            const string key = "tank_destroyer_t2_f1", tag = "td-t2-f1";
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", sandbox: true); }
            catch (Exception exception) { throw new InvalidOperationException("TD test could not start: " + exception.Message); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 300 && !match.Loaded && match.LoadError == null) yield return null;
            if (!match.Loaded) throw new InvalidOperationException("TD test could not load: " + match.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var tankAt = new Vector3(-362f, 0f, -129.5f);
            int Definition(string k) => match.SandboxCatalog().First(entry => entry.Key == k).Id;
            Vector2 ScreenOf(Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                return new Vector2(screen.x, screen.y);
            }
            void Spawn(string k, int team, Vector3 point)
            {
                match.ArmSpawn(Definition(k), team, 1);
                match.Click(ScreenOf(point), false, false);
                match.Click(ScreenOf(point), true, false);
            }
            Pose(world.View, world.SurfaceHeight, tankAt, 40f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            Spawn(key, 0, tankAt);
            yield return new WaitForSecondsRealtime(1.5f);
            var ids = match.TestIds(key).ToArray();
            if (ids.Length != 1) { Note($"ERROR TD spawned {ids.Length}"); yield break; }
            int tank = ids[0];
            var model = match.TestModel(tank);
            Transform Part(string name) => model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);
            Note($"TD drive rigs: {match.TestDriveRigs()}");
            var renderers = model.GetComponentsInChildren<MeshRenderer>(true);
            Note($"TD model renderers {renderers.Length}, triangles {model.GetComponentsInChildren<MeshFilter>(true).Sum(f => f.sharedMesh == null ? 0 : f.sharedMesh.triangles.Length / 3)} (all phases)");
            Vector3 start = match.TestPosition(tank);
            match.TestMove(tankAt + Vector3.right * 14f, new[] { tank });
            var phases = new[] { "track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3" }.Select(Part).ToArray();
            int phaseSwaps = 0, shown = -1;
            for (var driveEnd = Time.realtimeSinceStartup + 4f; Time.realtimeSinceStartup < driveEnd;)
            {
                int now = Array.FindIndex(phases, t => t != null && t.gameObject.activeInHierarchy);
                if (now != shown) { if (shown >= 0) phaseSwaps++; shown = now; }
                yield return null;
            }
            Note($"TD track phases found {phases.Count(t => t != null)}/4, swaps while driving {phaseSwaps}; drove {Vector3.Distance(start, match.TestPosition(tank)):0.0} m");
            Pose(world.View, world.SurfaceHeight, match.TestPosition(tank), 12f, 40f, 200f);
            yield return new WaitForSecondsRealtime(.4f);
            yield return Capture(world.View, tag + "-jalan.png");
            // Team colours: blue (team 0), red, teal, set on the model's renderers like Faction2Match does at spawn.
            var at = match.TestPosition(tank);
            var colours = new[] { ("biru", new Color(.25f, .65f, 1f)), ("merah", new Color(1f, .24f, .18f)), ("teal", new Color(.10f, .80f, .72f)) };
            match.SetPaused(true);
            foreach (var (name, colour) in colours)
            {
                foreach (var renderer in renderers)
                {
                    var block = new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(block);
                    block.SetColor("_Team", colour);
                    renderer.SetPropertyBlock(block);
                }
                Pose(world.View, world.SurfaceHeight, at, 7f, 35f, 230f);
                yield return new WaitForSecondsRealtime(.6f);
                yield return Capture(world.View, $"{tag}-tim-{name}.png");
            }
            foreach (var renderer in renderers)
            {
                var block = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(block);
                block.SetColor("_Team", match.TeamColor(0));
                renderer.SetPropertyBlock(block);
            }
            match.SetPaused(false);
            // Enemy straight "north" of the tank (+Z) while the tank faces east: 90 degrees off the casemate gun. A tank sees 35 m.
            var enemyAt = at + Vector3.forward * 32f;
            Spawn("tank_mbt_t2_f2", 1, enemyAt);
            var barrel = Part("laras");
            var smg = Part("smg");
            var hull = model;
            var barrelRest = barrel.localPosition;
            float Bearing(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
            float heading0 = Bearing(hull.forward), kickMax = 0f, smgMax = 0f;
            var log = new System.Text.StringBuilder();
            bool photographed = false;
            int kicks = 0;
            bool kicking = false;
            for (var end = Time.realtimeSinceStartup + 30f; Time.realtimeSinceStartup < end;)
            {
                if (barrel == null || match.TestIds(key).Length == 0) { Note("TD destroyed during the fight"); break; }
                float kick = Vector3.Distance(barrel.localPosition, barrelRest);
                kickMax = Mathf.Max(kickMax, kick);
                if (kick > .05f && !kicking) kicks++;
                kicking = kick > .05f;
                smgMax = Mathf.Max(smgMax, Mathf.Abs(Mathf.DeltaAngle(0f, smg.localEulerAngles.y)));
                float off = Mathf.DeltaAngle(Bearing(enemyAt - match.TestPosition(tank)), Bearing(hull.forward));
                log.Append($" {off:0}/{kick:0.00}");
                if (kick > .08f && !photographed)
                {
                    photographed = true;
                    match.SetPaused(true);
                    var now = match.TestPosition(tank);
                    Pose(world.View, world.SurfaceHeight, Vector3.Lerp(now, enemyAt, .3f), 16f, 45f, 200f);
                    yield return new WaitForSecondsRealtime(.4f);
                    yield return Capture(world.View, tag + "-tembak.png");
                    Pose(world.View, world.SurfaceHeight, now, 7f, 35f, 230f);
                    yield return new WaitForSecondsRealtime(.4f);
                    yield return Capture(world.View, tag + "-dekat.png");
                    match.SetPaused(false);
                }
                yield return new WaitForSecondsRealtime(.25f);
            }
            Note("TD hull-vs-target deg / barrel kick m every .25 s:" + log);
            Note($"TD hull turned {Mathf.Abs(Mathf.DeltaAngle(heading0, Bearing(hull.forward))):0} deg, kicks {kicks}, kick max {kickMax:0.00} m, MG yaw max {smgMax:0} deg; enemy alive {match.TestIdsAnyTeam("tank_mbt_t2_f2")}");
            if (kicks == 0) Note("ERROR TD main gun never fired");
        }

        // F1 vehicles side by side, small to large, all facing the same way; logs each model's size in metres.
        private IEnumerator LineUpRun()
        {
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", sandbox: true); }
            catch (Exception exception) { throw new InvalidOperationException("Line-up could not start: " + exception.Message); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 300 && !match.Loaded && match.LoadError == null) yield return null;
            if (!match.Loaded) throw new InvalidOperationException("Line-up could not load: " + match.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var origin = new Vector3(-362f, 0f, -129.5f);
            int Definition(string k) => match.SandboxCatalog().First(entry => entry.Key == k).Id;
            Vector2 ScreenOf(Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                return new Vector2(screen.x, screen.y);
            }
            var keys = new[] { "pengintai", "tank_ringan", "medium_tank", "medium_tank_destroyer", "heavy_tank",
                "tank_destroyer_t2_f1", "tank_mbt_t2_f1" };
            float spacing = 11f;
            var centre = origin + Vector3.right * spacing * (keys.Length - 1) * .5f;
            Pose(world.View, world.SurfaceHeight, centre, 45f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            for (int i = 0; i < keys.Length; i++)
            {
                var point = origin + Vector3.right * spacing * i;
                match.ArmSpawn(Definition(keys[i]), 0, 1);
                match.Click(ScreenOf(point), false, false);
                match.Click(ScreenOf(point), true, false);
                yield return new WaitForSecondsRealtime(.4f);
            }
            yield return new WaitForSecondsRealtime(2f);
            foreach (var k in keys)
            {
                var id = match.TestIds(k).FirstOrDefault();
                var model = id == 0 ? null : match.TestModel(id);
                if (model == null) { Note($"LINEUP {k} missing"); continue; }
                var b = new Bounds(model.position, Vector3.zero);
                foreach (var r in model.GetComponentsInChildren<MeshRenderer>()) if (r.enabled && r.gameObject.activeInHierarchy) b.Encapsulate(r.bounds);
                var local = model.InverseTransformVector(b.size);
                Note($"LINEUP {k}: {Mathf.Abs(local.x):0.0} wide x {Mathf.Abs(local.z):0.0} long x {b.size.y:0.0} tall m (world box)");
            }
            foreach (var k in new[] { "pabrik_kendaraan", "pabrik_t2_kendaraan", "pabrik_kendaraan_f2", "pabrik_t2_kendaraan_f2", "heavy_tank", "heavy_tank_f2" })
                Note("OPTIONS " + match.TestOptions(k));
            match.SetPaused(true);
            Pose(world.View, world.SurfaceHeight, centre, 32f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.6f);
            yield return Capture(world.View, "jejer-rts.png");
            Pose(world.View, world.SurfaceHeight, centre, 24f, 20f, 160f);
            yield return new WaitForSecondsRealtime(.6f);
            yield return Capture(world.View, "jejer-samping.png");
            // Close-ups: tracks from low and near, then the Light Tank in three team colours (2026-12-21).
            foreach (var k in new[] { "tank_ringan", "medium_tank", "heavy_tank", "medium_tank_destroyer", "tank_mbt_t2_f1" })
            {
                var id = match.TestIds(k).FirstOrDefault();
                if (id == 0) continue;
                Pose(world.View, world.SurfaceHeight, match.TestPosition(id), k == "tank_mbt_t2_f1" ? 11f : 8f, 25f, 120f);
                yield return new WaitForSecondsRealtime(.6f);
                yield return Capture(world.View, $"jejer-track-{k}.png");
            }
            var light = match.TestIds("tank_ringan").FirstOrDefault();
            if (light != 0)
            {
                var lightRenderers = match.TestModel(light).GetComponentsInChildren<MeshRenderer>(true);
                foreach (var (name, colour) in new[] { ("biru", new Color(.25f, .65f, 1f)), ("merah", new Color(1f, .24f, .18f)), ("teal", new Color(.10f, .80f, .72f)) })
                {
                    foreach (var renderer in lightRenderers)
                    {
                        var block = new MaterialPropertyBlock();
                        renderer.GetPropertyBlock(block);
                        block.SetColor("_Team", colour);
                        renderer.SetPropertyBlock(block);
                    }
                    Pose(world.View, world.SurfaceHeight, match.TestPosition(light), 6f, 35f, 230f);
                    yield return new WaitForSecondsRealtime(.6f);
                    yield return Capture(world.View, $"jejer-light-tim-{name}.png");
                }
            }
            match.SetPaused(false);
        }

        // Sniper Mech F1 (2026-12-20): run with the Blender gait clip, then fire the laser at an F2 squad off to the side
        // and photograph the beam while it shows (LaserBeams: about 0.34 s).
        private IEnumerator SniperRun()
        {
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", sandbox: true); }
            catch (Exception exception) { throw new InvalidOperationException("Sniper test could not start: " + exception.Message); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 300 && !match.Loaded && match.LoadError == null) yield return null;
            if (!match.Loaded) throw new InvalidOperationException("Sniper test could not load: " + match.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var at0 = new Vector3(-362f, 0f, -129.5f);
            var enemyAt = at0 + Vector3.right * 40f + Vector3.forward * 30f;
            int Definition(string key) => match.SandboxCatalog().First(entry => entry.Key == key).Id;
            Vector2 ScreenOf(Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                return new Vector2(screen.x, screen.y);
            }
            void Spawn(string key, int team, Vector3 point)
            {
                match.ArmSpawn(Definition(key), team, 1);
                match.Click(ScreenOf(point), false, false);
                match.Click(ScreenOf(point), true, false);
            }
            Pose(world.View, world.SurfaceHeight, at0, 40f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            Spawn("robot_sniper_t2_f1", 0, at0);
            yield return new WaitForSecondsRealtime(1.5f);
            var ids = match.TestIds("robot_sniper_t2_f1").ToArray();
            if (ids.Length != 1) { Note($"ERROR sniper spawned {ids.Length}"); yield break; }
            int mech = ids[0];
            Vector3 start = match.TestPosition(mech);
            match.TestMove(at0 + Vector3.right * 24f, new[] { mech });
            yield return new WaitForSecondsRealtime(1.6f);
            Pose(world.View, world.SurfaceHeight, match.TestPosition(mech), 14f, 35f, 200f);
            yield return new WaitForSecondsRealtime(.4f);
            yield return Capture(world.View, "sniper-f1-lari.png");
            yield return new WaitForSecondsRealtime(1.2f);
            Note($"SNIPER drove {Vector3.Distance(start, match.TestPosition(mech)):0.0} m in 3 s; gait {match.TestGaitInfo()}");
            Spawn("robot_infanteri_f2", 1, enemyAt);
            // Camera set before the first shot: it needs a few frames to settle and the beam lasts 0.34 s.
            Pose(world.View, world.SurfaceHeight, Vector3.Lerp(match.TestPosition(mech), enemyAt, .45f), 26f, 50f, 150f);
            yield return new WaitForSecondsRealtime(.4f);
            int shotsBefore = 0;
            bool photographed = false;
            for (var end = Time.realtimeSinceStartup + 30f; Time.realtimeSinceStartup < end;)
            {
                string lasers = match.TestLasers();
                int shots = int.Parse(lasers.Split(' ')[2].TrimEnd(','));
                if (shots > shotsBefore && !photographed)
                {
                    photographed = true;
                    yield return Capture(world.View, "sniper-f1-laser.png");
                    Note($"SNIPER first laser: {lasers}; squad {match.TestSquadInfo()}");
                }
                shotsBefore = shots;
                if (match.TestIds("robot_sniper_t2_f1").Count() == 0) { Note("SNIPER died"); break; }
                yield return null;
            }
            Note($"SNIPER after 30 s: {match.TestLasers()}; squad {match.TestSquadInfo()}");
            if (match.TestIds("robot_sniper_t2_f1").Length == 1)
            {
                match.SetPaused(true);
                Pose(world.View, world.SurfaceHeight, match.TestPosition(mech), 5f, 35f, 150f);
                yield return new WaitForSecondsRealtime(.5f);
                yield return Capture(world.View, "sniper-f1-dekat.png");
            }
            if (!photographed) Note("ERROR sniper never fired a laser");
        }

        // Elite squad F1 (2026-12-20): sprint with the Blender run clip, fight an F2 enemy, then kill one trooper in
        // Recoil and photograph it breaking into pieces.
        private IEnumerator EliteRun(string key, string enemyKey, string prefix)
        {
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", sandbox: true); }
            catch (Exception exception) { throw new InvalidOperationException("Elite test could not start: " + exception.Message); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 300 && !match.Loaded && match.LoadError == null) yield return null;
            if (!match.Loaded) throw new InvalidOperationException("Elite test could not load: " + match.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var at0 = new Vector3(-362f, 0f, -129.5f);
            var enemyAt = at0 + Vector3.right * 46f + Vector3.forward * 8f;
            int Definition(string k) => match.SandboxCatalog().First(entry => entry.Key == k).Id;
            Vector2 ScreenOf(Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                return new Vector2(screen.x, screen.y);
            }
            void Spawn(string k, int team, Vector3 point)
            {
                match.ArmSpawn(Definition(k), team, 1);
                match.Click(ScreenOf(point), false, false);
                match.Click(ScreenOf(point), true, false);
            }
            // The match camera wins over Pose while the game runs; paused (as SniperRun's close-up) it holds.
            IEnumerator Shot(Vector3 point, float scale, float pitch, float yaw, string name)
            {
                match.SetPaused(true);
                Pose(world.View, world.SurfaceHeight, point, scale, pitch, yaw);
                yield return new WaitForSecondsRealtime(.4f);
                yield return Capture(world.View, name);
                match.SetPaused(false);
            }
            Pose(world.View, world.SurfaceHeight, at0, 40f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            Spawn(key, 0, at0);
            yield return new WaitForSecondsRealtime(1.5f);
            var ids = match.TestIds(key).ToArray();
            if (ids.Length != 1) { Note($"ERROR {key} spawned {ids.Length}"); yield break; }
            int squad = ids[0];
            Vector3 start = match.TestPosition(squad);
            match.TestMove(at0 + Vector3.right * 22f, new[] { squad });
            yield return new WaitForSecondsRealtime(1.4f);
            yield return Shot(match.TestPosition(squad), 12f, 40f, 200f, prefix + "-lari.png");
            yield return new WaitForSecondsRealtime(1.2f);
            Note($"ELITE {key} moved {Vector3.Distance(start, match.TestPosition(squad)):0.0} m in 3 s; {match.TestSquadInfo()}");
            Spawn(enemyKey, 1, enemyAt);
            // Attack-move at the enemy like a player or the AI: the squad stops at its engage range (Raider: 20 m).
            match.TestAiMove(enemyAt, new[] { squad });
            for (int s = 1; s <= 24; s++)
            {
                yield return new WaitForSecondsRealtime(1f);
                if (s is 4 or 9) yield return Shot(Vector3.Lerp(match.TestPosition(squad), enemyAt, .45f), 20f, 50f, 170f, $"{prefix}-tempur{s}.png");
                if (s % 4 == 0) Note($"ELITE t+{s}s {match.TestSquadInfo()} enemy alive {match.TestIds(enemyKey).Count()}");
                if (match.TestIds(key).Length == 0) { Note($"ELITE {key} wiped out at t+{s}s"); break; }
            }
            if (match.TestIds(key).Length == 1)
            {
                match.TestKillTrooper(squad, 0);
                yield return new WaitForSecondsRealtime(.3f);
                yield return Shot(match.TestPosition(squad), 9f, 40f, 160f, prefix + "-pecah1.png");
                yield return new WaitForSecondsRealtime(1.6f);
                yield return Shot(match.TestPosition(squad), 9f, 40f, 160f, prefix + "-pecah2.png");
                Note($"ELITE after kill {match.TestSquadInfo()}");
            }
        }

        // Fire test (10 Light Tanks shooting): are tracers moving every rendered frame, or in steps?
        private IEnumerator HeavyShellsRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 120 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded)
                throw new InvalidOperationException("Super-heavy tank test could not load: " + match?.LoadError);

            var world = match.GetComponent<GalanganPathTest>();
            var combat = match.GetComponent<CombatEffects>();
            var tankAt = new Vector3(-362f, 0f, -129.5f);
            var targetAt = tankAt + Vector3.right * 36f;
            int Definition(string key) => match.SandboxCatalog().First(entry => entry.Key == key).Id;
            Vector2 ScreenOf(Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                return new Vector2(screen.x, screen.y);
            }
            void Spawn(string key, int team, Vector3 point)
            {
                match.ArmSpawn(Definition(key), team, 1);
                match.Click(ScreenOf(point), false, false);
                match.Click(ScreenOf(point), true, false);
            }

            foreach (string faction in new[] { "f1", "f2" })
            {
                string key = "tank_mbt_t2_" + faction;
                Pose(world.View, world.SurfaceHeight, (tankAt + targetAt) * .5f, 30f, 50f, 0f);
                yield return new WaitForSecondsRealtime(.7f);
                if (faction == "f1") Spawn("inti_komando_f2", 1, targetAt);
                Spawn(key, 0, tankAt);
                var timeout = Time.realtimeSinceStartup + 15f;
                Vector3 head;
                float width, length;
                int shells;
                int needed = faction == "f1" ? 4 : 1;
                while ((shells = combat.TestEnlargedTracers(out head, out width, out length)) < needed)
                {
                    if (Time.realtimeSinceStartup >= timeout)
                        throw new InvalidOperationException("Too few enlarged tracers seen from " + key);
                    yield return null;
                }

                if (faction == "f1" && !match.GetComponentsInChildren<AudioSource>().Any())
                    throw new InvalidOperationException("Rotary burst did not start its audio source");
                match.SetPaused(true);
                var shooter = match.TestPosition(match.TestIds(key).Single());
                Pose(world.View, world.SurfaceHeight, Vector3.Lerp(shooter, head, .56f), 12f, 46f, 0f);
                Note($"T2SHELL {faction}: {shells} tracers in flight, width={width:0.00} m length={length:0.00} m");
                yield return Capture(world.View, $"super-heavy-rotary-{faction}.png");
                match.SetPaused(false);
                match.TestSelect(key);
                match.SandboxRemoveSelected();
                yield return new WaitForSecondsRealtime(1.5f);
            }
        }

        // Rocket Artillery T2 F1: spawned beside an enemy Command Core 120 m to its right, the stopped hull must turn,
        // raise the launcher and fire its 15-rocket salvo. Shots: launch, rockets in flight, impact area.
        // Grey camo check: every F1 vehicle and robot in a row on open grass, seen from the RTS camera.
        private IEnumerator CamoRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 120 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded)
                throw new InvalidOperationException("Camo test could not load: " + match?.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            string[] stems = { "tank-ringan", "medium-tank", "medium-tank-destroyer", "heavy-tank", "riot-tank", "artileri-ringan",
                "medium-artileri", "pengintai", "tank-mbt-t2-f1", "artileri-roket-t2-f1", "robot-infanteri", "robot-insinyur", "robot-roket",
                "robot-anti-swarm", "robot-skirmisher", "robot-artileri", "robot-penyerbu", "robot-raider", "robot-assault-t2-f1", "robot-mg-t2-f1", "robot-sniper-t2-f1" };
            var catalog = match.SandboxCatalog().ToList();
            var keys = new List<string>();
            foreach (string stem in stems)
            {
                string key = stem.Replace('-', '_');
                var hit = catalog.FirstOrDefault(e => e.Key == key || e.Key == key + "_f1");
                if (hit.Key != null) keys.Add(hit.Key); else Note($"CAMO no catalog key for {stem}");
            }
            Note($"CAMO catalog F1 keys: {string.Join(", ", keys)}");
            var origin = new Vector3(-450f, 0f, -200f);
            Vector2 ScreenOf(Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                return new Vector2(screen.x, screen.y);
            }
            Vector3 Slot(int i) => origin + new Vector3(i % 5 * 14f, 0f, -(i / 5) * 14f);
            for (int i = 0; i < keys.Count; i++)
            {
                var at = Slot(i);
                Pose(world.View, world.SurfaceHeight, at, 20f, 60f, 0f);
                yield return new WaitForSecondsRealtime(.3f);
                match.ArmSpawn(catalog.First(e => e.Key == keys[i]).Id, 0, 1);
                match.Click(ScreenOf(at), false, false);
                match.Click(ScreenOf(at), true, false);
                yield return new WaitForSecondsRealtime(.3f);
            }
            yield return new WaitForSecondsRealtime(3f);
            match.SetPaused(true);
            Note($"CAMO spawned: {string.Join(", ", keys.Select(k => $"{k} {match.TestIds(k).Length}"))}");
            var centre = origin + new Vector3(28f, 0f, -21f);
            Pose(world.View, world.SurfaceHeight, centre, 34f, 55f, 0f);
            yield return Capture(world.View, "kamuflase-semua.png");
            Pose(world.View, world.SurfaceHeight, origin + new Vector3(28f, 0f, -4f), 18f, 50f, 20f);
            yield return Capture(world.View, "kamuflase-kendaraan.png");
            // Close-ups (user 2026-12-19: Scout F1 looks worse in game than in Blender): scout and the Heavy Tank F1.
            foreach (var (closeKey, closeName) in new[] { ("pengintai", "kamuflase-dekat-pengintai.png"), ("heavy_tank", "kamuflase-dekat-heavy.png"), ("tank_ringan", "kamuflase-dekat-light.png"), ("robot_mg_t2_f1", "kamuflase-dekat-gatling.png"), ("robot_sniper_t2_f1", "kamuflase-dekat-sniper.png") })
            {
                int closeAt = keys.IndexOf(closeKey);
                if (closeAt < 0) continue;
                Pose(world.View, world.SurfaceHeight, Slot(closeAt), 9f, 45f, 200f);
                yield return Capture(world.View, closeName);
            }
            Pose(world.View, world.SurfaceHeight, origin + new Vector3(28f, 0f, -32f), 18f, 50f, 20f);
            yield return Capture(world.View, "kamuflase-robot.png");
            match.SetPaused(false);
        }

        // AI group movement baseline (user 2026-12-15: two tanks drive side by side leaning apart "/ \" while they fight
        // for the same path). Orders go the AI's way: every unit gets the same FIGHT point, no formation. Measures the
        // angle between hull and travel direction ("crab"), "/ \" pairs, close contacts and arrival time.
        private IEnumerator GroupRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 240 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded)
                throw new InvalidOperationException("Group test could not load: " + match?.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var catalog = match.SandboxCatalog().ToList();
            var start = new Vector3(-490f, 0f, -175f);
            var goal = new Vector3(-350f, 0f, -175f);
            yield return new WaitForSecondsRealtime(2f);   // the match start sets Suspended itself
            world.Suspended = true;                        // or the game's camera control moves the pictures away
            Vector2 ScreenOf(Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                return new Vector2(screen.x, screen.y);
            }
            IEnumerator Spawn(string key, Vector3 at, int team = 0)
            {
                Pose(world.View, world.SurfaceHeight, at, 20f, 60f, 0f);
                yield return new WaitForSecondsRealtime(.3f);
                match.ArmSpawn(catalog.First(e => e.Key == key).Id, team, 1);
                match.Click(ScreenOf(at), false, false);
                match.Click(ScreenOf(at), true, false);
                yield return new WaitForSecondsRealtime(.3f);
            }
            string[] group = { "tank_ringan", "tank_ringan", "tank_ringan", "tank_ringan", "medium_tank", "medium_tank", "riot_tank", "heavy_tank" };
            var keys = group.Distinct().ToArray();
            int[] Ids() => keys.SelectMany(k => match.TestIds(k)).OrderBy(i => i).ToArray();
            float axis = 0f; // hull yaw offset found by the lone-tank control run

            IEnumerator Scenario(string name, string[] kinds, float seconds, string shot)
            {
                var before = new HashSet<int>(Ids());
                for (int i = 0; i < kinds.Length; i++)
                    yield return Spawn(kinds[i], start + new Vector3(-(i / 3) * 8f, 0f, (i % 3 - 1) * 8f));
                yield return new WaitForSecondsRealtime(2f);
                var ids = Ids().Where(id => !before.Contains(id)).ToArray();
                Note($"GROUP {name}: {ids.Length} units ({string.Join(", ", kinds)})");
                Pose(world.View, world.SurfaceHeight, (start + goal) * .5f, 46f, 60f, 0f);
                match.TestAiMove(goal, ids);
                var last = new Dictionary<int, Vector3>();
                var crabs = new List<float>();
                var raw = new List<float>();
                int pairs = 0, leaning = 0, contacts = 0;
                float arrived = -1f, t0 = Time.realtimeSinceStartup, lastT = t0;
                bool shotTaken = false;
                while (Time.realtimeSinceStartup - t0 < seconds)
                {
                    yield return new WaitForSecondsRealtime(.1f);
                    float now = Time.realtimeSinceStartup, dt = now - lastT;
                    lastT = now;
                    var moving = new List<(Vector3 P, Vector3 V, float Crab)>();
                    bool all = true;
                    foreach (int id in ids)
                    {
                        if (!match.TestPose(id, out var p, out var r)) continue;
                        if (new Vector2(p.x - goal.x, p.z - goal.z).magnitude > 30f) all = false;
                        if (last.TryGetValue(id, out var q) && dt > 0f)
                        {
                            var v = (p - q) / dt;
                            v.y = 0f;
                            if (v.magnitude > 1f)
                            {
                                var f = Quaternion.Euler(0f, axis, 0f) * (r * Vector3.forward);
                                f.y = 0f;
                                float crab = Vector3.SignedAngle(v, f, Vector3.up);
                                raw.Add(crab);
                                crabs.Add(Mathf.Abs(crab));
                                moving.Add((p, v, crab));
                            }
                        }
                        last[id] = p;
                    }
                    for (int a = 0; a < moving.Count; a++)
                        for (int b = a + 1; b < moving.Count; b++)
                        {
                            float d = new Vector2(moving[a].P.x - moving[b].P.x, moving[a].P.z - moving[b].P.z).magnitude;
                            if (d > 9f) continue;
                            pairs++;
                            if (d < 5f) contacts++;
                            if (Mathf.Abs(moving[a].Crab) > 10f && Mathf.Abs(moving[b].Crab) > 10f &&
                                Mathf.Sign(moving[a].Crab) != Mathf.Sign(moving[b].Crab)) leaning++;
                        }
                    if (!shotTaken && now - t0 > 9f)
                    {
                        shotTaken = true;
                        Pose(world.View, world.SurfaceHeight, (start + goal) * .5f, 46f, 60f, 0f);
                        match.TestPose(ids[0], out var seen, out _);
                        Note($"GROUP {name} shot: camera {world.View.transform.position} looks at {(start + goal) * .5f}, first unit at {seen}, main camera {(Camera.main == world.View ? "same" : Camera.main?.name)}");
                        yield return Capture(world.View, shot);
                    }
                    if (all && arrived < 0f) arrived = now - t0;
                    if (all && now - t0 > arrived + 3f) break;
                }
                crabs.Sort();
                raw.Sort();
                float P(List<float> list, float q) => list.Count == 0 ? -1f : list[Mathf.Min(list.Count - 1, (int)(list.Count * q))];
                Note($"GROUP {name}: arrived {(arrived < 0 ? "no" : arrived.ToString("0.0") + " s")}, crab mean {(crabs.Count == 0 ? -1 : crabs.Average()):0.0} p50 {P(crabs, .5f):0.0} " +
                     $"p90 {P(crabs, .9f):0.0} >15deg {(crabs.Count == 0 ? 0 : crabs.Count(c => c > 15f) * 100f / crabs.Count):0}% (samples {crabs.Count}, signed p50 {P(raw, .5f):0.0}), " +
                     $"near pairs {pairs}, leaning-apart {(pairs == 0 ? 0 : leaning * 100f / pairs):0}% , contacts<5m {contacts}");
                match.TestSelectIds(ids);
                match.SandboxRemoveSelected();
                yield return new WaitForSecondsRealtime(1.5f);
            }

            // Infantry meets parked tanks (user 2026-12-22: "infantry menghindari tank tidak maksa sampai menggeser
            // tank"): six tanks stand in the lane, two squads cross it. Notes how far the tanks were moved and how
            // close a trooper came to the middle of a hull.
            IEnumerator Parked()
            {
                var middle = (start + goal) * .5f;
                string[] tanks = { "medium_tank", "medium_tank", "medium_tank", "heavy_tank", "heavy_tank", "heavy_tank" };
                string[] foot = { "robot_infanteri", "robot_roket" };
                var before = new HashSet<int>(Ids());
                for (int i = 0; i < tanks.Length; i++)
                    yield return Spawn(tanks[i], middle + new Vector3(i / 3 * 9f - 4.5f, 0f, (i % 3 - 1) * 7f));
                for (int i = 0; i < foot.Length; i++)
                    yield return Spawn(foot[i], middle + new Vector3(-30f, 0f, i * 9f - 4.5f));
                yield return new WaitForSecondsRealtime(2f);
                var parked = Ids().Where(id => !before.Contains(id)).ToDictionary(id => id, id => match.TestPosition(id));
                int[] squads = foot.SelectMany(k => match.TestIds(k)).ToArray();
                Pose(world.View, world.SurfaceHeight, middle, 30f, 60f, 0f);
                match.TestAiMove(middle + new Vector3(32f, 0f, 0f), squads);
                float closest = 99f, t0 = Time.realtimeSinceStartup, across = -1f;
                bool shotTaken = false;
                while (Time.realtimeSinceStartup - t0 < 30f && across < 0f)
                {
                    yield return new WaitForSecondsRealtime(.1f);
                    foreach (int squad in squads)
                        foreach (var man in match.TestTroopers(squad))
                            if (!float.IsNaN(man.x))
                                foreach (int id in parked.Keys)
                                {
                                    var hull = match.TestPosition(id);
                                    closest = Mathf.Min(closest, new Vector2(man.x - hull.x, man.z - hull.z).magnitude);
                                }
                    float x = squads.Average(id => match.TestPosition(id).x);
                    if (!shotTaken && x > middle.x - 3f)
                    {
                        shotTaken = true;
                        yield return Capture(world.View, "rombongan-parkir.png");
                    }
                    if (squads.All(id => match.TestPosition(id).x > middle.x + 20f)) across = Time.realtimeSinceStartup - t0;
                }
                float moved = parked.Max(e => Vector3.Distance(e.Value, match.TestPosition(e.Key)));
                Note($"GROUP parked: {parked.Count} tanks, {squads.Length} squads across after {(across < 0f ? "no" : across.ToString("0.0") + " s")}, " +
                     $"tanks moved at most {moved:0.00} m, closest trooper to a hull centre {closest:0.00} m");
                match.TestSelectIds(parked.Keys.Concat(squads).ToArray());
                match.SandboxRemoveSelected();
                yield return new WaitForSecondsRealtime(1.5f);
            }

            // Control: one tank alone. Its hull must line up with its travel, which fixes the model's yaw axis.
            yield return Scenario("control", new[] { "tank_ringan" }, 40f, "rombongan-kontrol.png");
            Note($"GROUP control note: signed p50 above is the hull offset; axis kept at {axis}");
            yield return Scenario("open", group, 70f, "rombongan-terbuka.png");
            yield return Parked();
            // Narrow gap halfway: two factories (about 25 m deep) leaving about 10 m across the lane.
            string wall = catalog.Any(e => e.Key == "pabrik_kendaraan") ? "pabrik_kendaraan" : "inti_komando";
            var mid = (start + goal) * .5f;
            yield return Spawn(wall, mid + new Vector3(0f, 0f, 17.5f));
            yield return Spawn(wall, mid + new Vector3(0f, 0f, -17.5f));
            yield return new WaitForSecondsRealtime(2f);
            Note($"GROUP gap walls: {wall} x{match.TestIds(wall).Length}");
            yield return Scenario("gap", group, 80f, "rombongan-celah.png");
        }

        // Artillery arc on any map (user 2026-12-22: "di map 2v2 normal, di 4v4 pelurunya tidak kinetik"): request.map
        // picks the sandbox map. Logs the drawn shell's height over the gun and takes side views of one flight.
        private IEnumerator ArtilleryArcRun(RtsInterface ui)
        {
            string map = string.IsNullOrEmpty(request.map) ? "sunderingpass" : request.map;
            ui.TestStartSandbox(map);
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 120 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded) throw new InvalidOperationException("Arc test could not load: " + match?.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var combat = match.GetComponent<CombatEffects>();
            GalanganPathTest.TestLockCamera = true;
            yield return new WaitForSecondsRealtime(2f);
            var units = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
            match.TestUnits(units);
            var gunAt = units.First(u => u.Team == 0 && u.Key.StartsWith("inti_komando")).Position + new Vector3(35f, 0f, 25f);
            var targetAt = gunAt + Vector3.right * 110f;
            void Spawn(string name, int team, Vector3 point)
            {
                match.ArmSpawn(match.SandboxCatalog().First(entry => entry.Key == name).Id, team, 1);
                point.y = world.SurfaceHeight(point);
                Vector2 screen = world.View.WorldToScreenPoint(point);
                match.Click(screen, false, false);
                match.Click(screen, true, false);
            }
            Pose(world.View, world.SurfaceHeight, targetAt, 40f, 60f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            Spawn("inti_komando_f2", 1, targetAt);
            Spawn("pengintai", 0, targetAt - Vector3.right * 28f);
            Pose(world.View, world.SurfaceHeight, gunAt, 26f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            Spawn("medium_artileri", 0, gunAt);
            yield return new WaitForSecondsRealtime(1.5f);
            match.TestUnits(units);
            Note($"ARC {map}: gun wanted {gunAt}, target wanted {targetAt}, units " + string.Join(" ", units.Select(u => $"{u.Key}/{u.Team}@({u.Position.x:0},{u.Position.z:0})")));
            match.TestAttack("medium_artileri", "inti_komando_f2");   // the idle gun faces north
            Pose(world.View, world.SurfaceHeight, (gunAt + targetAt) / 2f, 50f, 12f, 0f);
            var heads = new List<Vector3>();
            float ground = world.SurfaceHeight(gunAt), peak = 0f, next = 0f, log = 0f;
            int shots = 0;
            var clock = Stopwatch.StartNew();
            var path = new List<string>();
            while (clock.Elapsed.TotalSeconds < 35 && shots < 4)
            {
                combat.TestTracers(heads);
                if (clock.Elapsed.TotalSeconds >= log)
                {
                    log += 4f;
                    match.TestUnits(units);
                    Note($"ARC t={clock.Elapsed.TotalSeconds:0} f={SquadLog.Frame} tracers {heads.Count} " + string.Join(" ", units.Where(u => u.Key is "medium_artileri" or "pengintai" or "inti_komando_f2").Select(u => $"{u.Key}/{u.Team}@({u.Position.x:0},{u.Position.z:0}){(u.Visible ? "" : "hidden")}")));
                }
                var high = heads.Where(p => p.y - ground > 6f).OrderByDescending(p => p.y).ToList();
                if (high.Count > 0)
                {
                    peak = Mathf.Max(peak, high[0].y - ground);
                    if (Time.realtimeSinceStartup >= next)
                    {
                        next = Time.realtimeSinceStartup + .4f;
                        path.Add($"({high[0].x - gunAt.x:0},{high[0].y - ground:0})");
                        Pose(world.View, world.SurfaceHeight, (gunAt + targetAt) / 2f, 50f, 12f, 0f);
                        if (shots == 0 && path.Count is 1 or 5) yield return Capture(world.View, $"arc-{map}-{path.Count}.png");
                    }
                }
                else if (path.Count > 0)
                {
                    Note($"ARC {map} shot {++shots}: peak {peak:0.0} m, path {string.Join(" ", path)}");
                    path.Clear();
                    peak = 0f;
                }
                yield return null;
            }
            Pose(world.View, world.SurfaceHeight, gunAt, 26f, 30f, 0f);
            yield return Capture(world.View, $"arc-{map}-end.png");
            Note($"ARC {map} done, {shots} shots");
            GalanganPathTest.TestLockCamera = false;
        }

        private IEnumerator RocketArtilleryRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 120 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded)
                throw new InvalidOperationException("Rocket artillery test could not load: " + match?.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var combat = match.GetComponent<CombatEffects>();
            // ROCKET_KEY=artileri_roket_t2_f2 runs the same test on the F2 battery (no SMGs, own image names).
            string key = Environment.GetEnvironmentVariable("ROCKET_KEY") ?? "artileri_roket_t2_f1";
            string tag = key == "artileri_roket_t2_f1" ? "roket-t2" : key.Replace("artileri_roket_t2_", "roket-t2-");
            // Open grass west of the sandbox base (the base building stands on -362, -129.5).
            var tankAt = new Vector3(-420f, 0f, -175f);
            var targetAt = tankAt + Vector3.right * 120f;
            int Definition(string name) => match.SandboxCatalog().First(entry => entry.Key == name).Id;
            Vector2 ScreenOf(Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                return new Vector2(screen.x, screen.y);
            }
            void Spawn(string name, int team, Vector3 point)
            {
                match.ArmSpawn(Definition(name), team, 1);
                match.Click(ScreenOf(point), false, false);
                match.Click(ScreenOf(point), true, false);
            }
            Note($"ROCKET in catalog: {match.SandboxCatalog().Any(entry => entry.Key == key)}");
            Pose(world.View, world.SurfaceHeight, targetAt, 40f, 60f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            Spawn("inti_komando_f2", 1, targetAt);
            // The battery sees only 35 m: a scout 30 m short of the target spots for it. ROCKET_SPOT=radar puts a
            // friendly radar beside the battery instead, so the target is a radar contact only.
            if (Environment.GetEnvironmentVariable("ROCKET_SPOT") == "radar")
            {
                Spawn("radar", 0, tankAt - Vector3.right * 25f);
                yield return new WaitForSecondsRealtime(2f);
                Note($"ROCKET spotter: radar x{match.TestIds("radar").Length}");
            }
            else if (Environment.GetEnvironmentVariable("ROCKET_SPOT") != "none")      // none: control, no spotter
                Spawn("pengintai", 0, targetAt - Vector3.right * 30f);
            Pose(world.View, world.SurfaceHeight, tankAt, 26f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            Spawn(key, 0, tankAt);
            yield return new WaitForSecondsRealtime(1.5f);
            if (match.TestIds(key).Length == 0) throw new InvalidOperationException($"{key} did not spawn");
            var start = match.TestPosition(match.TestIds(key).Single());
            match.SetPaused(true);
            Pose(world.View, world.SurfaceHeight, start, 18f, 45f, 30f);
            yield return Capture(world.View, $"{tag}-spawn.png");
            match.SetPaused(false);
            var heads = new List<Vector3>();
            var timeout = Time.realtimeSinceStartup + 40f;
            while (combat.TestTracers(heads) == 0)
            {
                if (Time.realtimeSinceStartup >= timeout)
                    throw new InvalidOperationException($"{key} never fired");
                yield return null;
            }
            Note($"ROCKET first rocket after {watch.Elapsed.TotalSeconds:0} s");
            if (Environment.GetEnvironmentVariable("ROCKET_SWITCH") == "1")
            {
                // Salvo lock check: a visible enemy tower appears 40 m to the side right after the first rocket.
                // Rockets heading at it (closer in bearing to B than to A) are counted for the rest of this salvo
                // (first 3 s) and after it.
                var battery0 = match.TestPosition(match.TestIds(key).Single());
                var towerAt = battery0 + Vector3.forward * 40f;
                Spawn("menara_pertahanan_f2", 1, towerAt);
                Vector3 toA = (targetAt - battery0); toA.y = 0; toA.Normalize();
                Vector3 toB = (towerAt - battery0); toB.y = 0; toB.Normalize();
                int salvoA = 0, salvoB = 0, laterA = 0, laterB = 0;
                float begin = Time.realtimeSinceStartup;
                var seen = new HashSet<Vector3Int>();
                while (Time.realtimeSinceStartup - begin < 25f)
                {
                    combat.TestTracers(heads);
                    foreach (var h in heads)
                    {
                        Vector3 d = h - battery0; d.y = 0;
                        if (d.magnitude < 12f) continue;          // still at the launcher
                        bool towardB = Vector3.Dot(d.normalized, toB) > Vector3.Dot(d.normalized, toA);
                        bool early = Time.realtimeSinceStartup - begin < 3f;
                        if (early) { if (towardB) salvoB++; else salvoA++; }
                        else { if (towardB) laterB++; else laterA++; }
                    }
                    yield return null;
                }
                var units = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
                match.TestUnits(units);
                Note($"ROCKET switch test: rest of salvo 1 samples toward A {salvoA} toward B {salvoB}; later toward A {laterA} toward B {laterB}; tower alive {units.Any(u => u.Key == "menara_pertahanan_f2")}, A alive {units.Any(u => u.Key == "inti_komando_f2")}");
                yield break;
            }
            yield return new WaitForSecondsRealtime(.5f);
            match.SetPaused(true);
            var shooter = match.TestPosition(match.TestIds(key).Single());
            // Side-on and close: the rocket trails must leave along the raised launcher.
            Pose(world.View, world.SurfaceHeight, shooter + Vector3.right * 3f, 7f, 8f, 0f);
            yield return Capture(world.View, $"{tag}-launch.png");
            // Gemini's baked launch from the RTS angle, behind-left and front-right (the left side is mirrored).
            Note($"ROCKET launch effects playing: {combat.TestLaunches()}, 3D rockets visible: {combat.TestRockets()}");
            Pose(world.View, world.SurfaceHeight, shooter, 30f, 55f, 0f);
            yield return Capture(world.View, $"{tag}-fx-a.png");
            Pose(world.View, world.SurfaceHeight, shooter, 30f, 55f, 135f);
            yield return Capture(world.View, $"{tag}-fx-b.png");
            match.SetPaused(false);
            yield return new WaitForSecondsRealtime(2.5f);
            match.SetPaused(true);
            Note($"ROCKET mid-salvo 3D rockets visible: {combat.TestRockets()}");
            Pose(world.View, world.SurfaceHeight, shooter, 30f, 55f, 0f);
            yield return Capture(world.View, $"{tag}-fx-c.png");
            Pose(world.View, world.SurfaceHeight, (shooter + targetAt) * .5f, 90f, 45f, 0f);
            yield return Capture(world.View, $"{tag}-flight.png");
            match.SetPaused(false);
            int most = 0;
            timeout = Time.realtimeSinceStartup + 14f;
            while (Time.realtimeSinceStartup < timeout)
            {
                most = Math.Max(most, combat.TestTracers(heads));
                yield return null;
            }
            Note($"ROCKET most rockets in flight at once: {most}, scars {match.TestScarCount()}");
            var end = match.TestPosition(match.TestIds(key).Single());
            Note($"ROCKET battery moved {Vector3.Distance(start, end):0.0} m (start {start}, now {end}), target at {targetAt}");
            match.SetPaused(true);
            Pose(world.View, world.SurfaceHeight, targetAt, 30f, 60f, 0f);
            yield return Capture(world.View, $"{tag}-impact.png");
            match.SetPaused(false);
            var list = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
            match.TestUnits(list);
            Note($"ROCKET target alive: {list.Any(u => u.Key == "inti_komando_f2")}");
            if (key != "artileri_roket_t2_f1") yield break;      // only the F1 battery has the SMGs
            // Passive front SMGs: two enemy scouts ahead-left and ahead-right, inside 30 m (under the rocket minimum).
            var battery = match.TestPosition(match.TestIds(key).Single());
            Vector3 ahead = (targetAt - battery); ahead.y = 0; ahead.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, ahead);
            Pose(world.View, world.SurfaceHeight, battery + ahead * 12f, 40f, 60f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            Spawn("pengintai_f2", 1, battery + ahead * 18f - side * 9f);
            Spawn("pengintai_f2", 1, battery + ahead * 22f + side * 10f);
            var origins = new List<Vector3>();
            int left = 0, right = 0, mostBlue = 0;
            bool shot = false;
            timeout = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < timeout)
            {
                int blue = combat.TestBlueTracers(origins);
                mostBlue = Math.Max(mostBlue, blue);
                foreach (var o in origins)
                    if (Vector3.Dot(o - battery, side) < 0) left++; else right++;
                if (blue > 0 && !shot && left > 0 && right > 0)
                {
                    shot = true;
                    match.SetPaused(true);
                    Pose(world.View, world.SurfaceHeight, battery + ahead * 10f, 22f, 55f, 0f);
                    yield return Capture(world.View, $"{tag}-smg.png");
                    match.SetPaused(false);
                }
                yield return null;
            }
            match.TestUnits(list);
            Note($"ROCKET SMG blue tracer samples left {left} right {right}, most at once {mostBlue}, scouts left alive {list.Count(u => u.Key == "pengintai_f2")}");
        }

        private IEnumerator ShotsRun()
        {
            Faction2Match match;
            try { match = Faction2Match.Create(false, fireTest: true, mapKey: "galangan", mapTitle: "Galangan"); }
            catch (Exception exception) { Note($"FAIL fire test: {exception.Message}"); yield break; }
            var combat = match.GetComponent<CombatEffects>();
            var world = match.GetComponent<GalanganPathTest>();
            var heads = new List<Vector3>();
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 120 && combat.TestTracers(heads) == 0) yield return null;
            Note($"SHOTS first tracer after {watch.Elapsed.TotalSeconds:0} s");
            var previous = new List<Vector3>();
            Vector3? lastHead = null;
            var steps = new List<float>();
            int frames = 0;
            watch.Restart();
            while (watch.Elapsed.TotalSeconds < 4)
            {
                yield return null;
                frames++;
                combat.TestTracers(heads);
                if (heads.Count > 0) lastHead = heads[0];
                foreach (var head in heads)
                {
                    float best = 15f;
                    foreach (var before in previous) best = Mathf.Min(best, Vector3.Distance(head, before));
                    if (best < 15f) steps.Add(best);
                }
                previous.Clear();
                previous.AddRange(heads);
            }
            if (steps.Count > 0)
            {
                steps.Sort();
                float still = steps.FindAll(d => d < .01f).Count / (float)steps.Count;
                float mean = 0f;
                foreach (float d in steps) mean += d;
                mean /= steps.Count;
                Note($"SHOTS {frames} frames in 4 s ({frames / 4f:0} fps), {steps.Count} tracer steps: " +
                     $"standing still {still:P0}, median {steps[steps.Count / 2]:0.00} m, mean {mean:0.00} m, " +
                     $"p90 {steps[steps.Count * 9 / 10]:0.00} m, max {steps[^1]:0.00} m");
            }
            else Note("SHOTS no tracer steps measured");
            // One shell in flight, frozen and seen up close: its dash shape and colour.
            watch.Restart();
            while (watch.Elapsed.TotalSeconds < 30 && combat.TestTracers(heads) == 0) yield return null;
            // A little later, so the shell is well clear of the muzzle (the dash grows to full length as it leaves).
            yield return new WaitForSecondsRealtime(.1f);
            combat.TestTracers(heads);
            if (heads.Count > 0)
            {
                world.Suspended = true;
                Pose(world.View, world.SurfaceHeight, heads[0], 6f, 40f, 25f);
                yield return new WaitForSecondsRealtime(.6f);
                yield return Capture(world.View, "shots-dash.png");
                world.Suspended = false;
            }
            yield return Capture(world.View, "shots.png");
            // Close look at the firing line: gun smoke left at the muzzles.
            if (lastHead is Vector3 near)
            {
                world.Suspended = true;
                Pose(world.View, world.SurfaceHeight, near, 14f, 42f, 25f);
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Capture(world.View, "shots-mid.png");
                yield return new WaitForSecondsRealtime(.3f);
                yield return Capture(world.View, "shots-close.png");
            }
            match.gameObject.SetActive(false);
            Destroy(match.gameObject);
            yield return new WaitForSecondsRealtime(1f);
        }

        // V5 terrain impacts at two scales plus the tank, building and F1 energy effects.
        // Live Recoil, no synthetic FX: keep the camera on the F1 scout as the other faction fires.
        private IEnumerator ScoutImpactRun()
        {
            var match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", sandbox: true);
            var watch = Stopwatch.StartNew();
            while (!match.Loaded && match.LoadError == null && watch.Elapsed.TotalSeconds < 160) yield return null;
            if (!match.Loaded) { errors.Add("Sandbox failed to start " + match.LoadError); yield break; }
            var world = match.GetComponent<GalanganPathTest>();
            var combat = match.GetComponent<CombatEffects>();
            var catalog = match.SandboxCatalog().ToList();
            Note($"Scout FX sandbox ready, {catalog.Count} definitions, {catalog.Count(u => u.Mobile)} mobile");
            void Spawn(string key, int team, Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                match.ArmSpawn(catalog.First(u => u.Key == key).Id, team, 1);
                match.TestClick(point);
                match.TestClick(point, true);
            }
            var pos = new Vector3(-362, 0, -129.5f);
            match.HoldCamera(true);
            Pose(world.View, world.SurfaceHeight, pos + Vector3.right * 14f, 34, 50, 0);
            yield return new WaitForSecondsRealtime(.6f);
            Spawn("pengintai", 0, pos);
            yield return new WaitForSecondsRealtime(1.4f);
            int id = match.TestIds("pengintai").DefaultIfEmpty(-1).First();
            if (id < 0) { errors.Add("Scout did not spawn"); yield break; }
            pos = match.TestPosition(id);
            Spawn("pengintai_f2", 1, pos + Vector3.right * 24);
            yield return new WaitForSecondsRealtime(.2f);
            Spawn("robot_infanteri_f2", 1, pos + Vector3.right * 19 + Vector3.forward * 9);
            int hits = 0;
            watch.Restart();
            while (combat.ScoutDeaths == 0 && watch.Elapsed.TotalSeconds < 48)
            {
                if (watch.Elapsed.TotalSeconds > 4 && match.TestIdsAnyTeam("medium_tank_f2") == 0)
                {
                    Pose(world.View, world.SurfaceHeight, pos + Vector3.right * 14f, 34, 50, 0);
                    Spawn("medium_tank_f2", 1, pos + Vector3.right * 32 + Vector3.forward * 10);
                    yield return new WaitForSecondsRealtime(.18f);
                }
                var current = match.TestPosition(id);
                if (current != Vector3.zero) pos = current;
                Pose(world.View, world.SurfaceHeight, pos, 5.8f, 36, 235);
                if (combat.ScoutHits > hits && hits < 3)
                {
                    hits = combat.ScoutHits;
                    Note($"Scout hit {hits} at {combat.ScoutContact} model {pos}");
                    yield return new WaitForSecondsRealtime(.045f);
                    yield return Capture(world.View, $"scout-hit-{hits}.png");
                }
                yield return null;
            }
            Note($"Scout hits {combat.ScoutHits}, deaths {combat.ScoutDeaths}, alive {match.TestIds("pengintai").Length}");
            if (combat.ScoutHits == 0) errors.Add("No Scout strikes");
            if (combat.ScoutDeaths != 1) { errors.Add("Expected one Scout death"); yield break; }
            Pose(world.View, world.SurfaceHeight, pos, 8.6f, 46, 215);
            yield return Capture(world.View, "scout-flash.png");
            foreach (float age in new[] { .37f, .62f, 1.39f, 2.2f, 4.1f })
            {
                while (combat.ScoutAge < age && combat.ScoutAge < 3.91f && watch.Elapsed.TotalSeconds < 60) yield return null;
                Note($"Scout age {combat.ScoutAge:0.00}, fragments {combat.ScoutDrawn}");
                if (age < 1f && combat.ScoutDrawn < 20) errors.Add("Scout breakup missing");
                if (age > 4f && combat.ScoutDrawn == 0) errors.Add("Fragments gone too early");     // they rest for 10 s, then sink
                yield return Capture(world.View, $"scout-death-{age:0.00}.png");
            }
        }

        // Scout F1 hit + death on every vehicle and robot (user 2026-12-19). Each unit is spawned alone, hit by an
        // enemy tank for a moment (contact sparks), then killed through the sandbox (a real Recoil death).
        private IEnumerator UnitFxRun()
        {
            var match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", sandbox: true);
            var watch = Stopwatch.StartNew();
            while (!match.Loaded && match.LoadError == null && watch.Elapsed.TotalSeconds < 160) yield return null;
            if (!match.Loaded) { errors.Add("Sandbox failed to start " + match.LoadError); yield break; }
            var world = match.GetComponent<GalanganPathTest>();
            var combat = match.GetComponent<CombatEffects>();
            var catalog = match.SandboxCatalog().ToList();
            void Spawn(string key, int team, Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                match.ArmSpawn(catalog.First(u => u.Key == key).Id, team, 1);
                match.TestClick(point);
                match.TestClick(point, true);
            }
            var home = new Vector3(-362, 0, -129.5f);
            match.HoldCamera(true);
            string[] keys = request.unit.Length > 0 ? request.unit.Split(',')
                : new[] { "pengintai", "heavy_tank", "tank_mbt_t2_f1", "robot_penyerbu", "medium_tank_f2" };
            for (int n = 0; n < keys.Length; n++)
            {
                string key = keys[n];
                var pos = home + Vector3.forward * (n * 40f);
                Pose(world.View, world.SurfaceHeight, pos, 14f, 50, 215);
                yield return new WaitForSecondsRealtime(.6f);
                Spawn(key, 0, pos);
                watch.Restart();
                int id = -1;
                while (id < 0 && watch.Elapsed.TotalSeconds < 6)
                {
                    id = match.TestIds(key).DefaultIfEmpty(-1).First();
                    yield return null;
                }
                if (id < 0) { errors.Add(key + " did not spawn"); continue; }
                yield return new WaitForSecondsRealtime(1f);
                pos = match.TestPosition(id);
                if (n == 1)
                {
                    // Contact sparks on a big hull: an enemy medium tank shoots for a few seconds.
                    Spawn("medium_tank_f2", 1, pos + Vector3.right * 26f);
                    int hits = combat.ScoutHits;
                    watch.Restart();
                    while (combat.ScoutHits == hits && watch.Elapsed.TotalSeconds < 25)
                    {
                        Pose(world.View, world.SurfaceHeight, match.TestPosition(id), 10f, 40, 235);
                        yield return null;
                    }
                    yield return new WaitForSecondsRealtime(.045f);
                    yield return Capture(world.View, $"unitfx-hit-{key}.png");
                    Note($"UNITFX {key} hits {combat.ScoutHits - hits}");
                    match.SandboxClear(1);
                    yield return new WaitForSecondsRealtime(1f);
                    pos = match.TestPosition(id);
                }
                Pose(world.View, world.SurfaceHeight, pos, 16f, 50, 215);
                int deaths = combat.ScoutDeaths;
                match.SandboxKill(id);
                watch.Restart();
                while (combat.ScoutDeaths == deaths && watch.Elapsed.TotalSeconds < 5) yield return null;
                if (combat.ScoutDeaths == deaths) { errors.Add(key + ": no unit death effect"); continue; }
                foreach (float age in new[] { .35f, 1.2f, 2.6f })
                {
                    while (combat.ScoutAge < age && watch.Elapsed.TotalSeconds < 12) yield return null;
                    Note($"UNITFX {key} age {combat.ScoutAge:0.00} pieces {combat.ScoutDrawn}");
                    yield return Capture(world.View, $"unitfx-{key}-{age:0.00}.png");
                }
                if (n == 0)
                {
                    // Charred parts rest on the ground, then sink out of sight (10 s + 4 s).
                    while (combat.ScoutAge < 12f && watch.Elapsed.TotalSeconds < 20) yield return null;
                    Note($"UNITFX {key} sinking age {combat.ScoutAge:0.00} pieces {combat.ScoutDrawn}");
                    yield return Capture(world.View, $"unitfx-{key}-sink.png");
                }
                watch.Restart();
                while (combat.ScoutDrawn != 0 && watch.Elapsed.TotalSeconds < 16) yield return null;
                Note($"UNITFX {key} gone after {watch.Elapsed.TotalSeconds:0.0} s more, {combat.ScoutDrawn} pieces left");
                if (combat.ScoutDrawn != 0) errors.Add(key + ": pieces left behind");
            }
        }

        private IEnumerator BlastRun()
        {
            Faction2Match match;
            try { match = Faction2Match.Create(false, fireTest: true, mapKey: "galangan", mapTitle: "Galangan"); }
            catch (Exception exception) { Note($"FAIL blast test: {exception.Message}"); yield break; }
            var combat = match.GetComponent<CombatEffects>();
            var world = match.GetComponent<GalanganPathTest>();
            var heads = new List<Vector3>();
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 120 && combat.TestTracers(heads) == 0) yield return null;
            Note($"LEDAKAN match ready after {watch.Elapsed.TotalSeconds:0} s");
            Vector3 centre = world.View.transform.position + world.View.transform.forward * 60f;
            centre.y = world.SurfaceHeight(centre);
            world.Suspended = true;   // holds the camera; the effect clock keeps running
            Pose(world.View, world.SurfaceHeight, centre, 35f, 55f, 0f);
            yield return new WaitForSecondsRealtime(.5f);
            Vector3 right = world.View.transform.right;
            right.y = 0;
            right.Normalize();
            // Check both animated contact points off-centre where perspective used to move them.
            var scars = world.GetComponent<ScarMap>();
            Pose(world.View, world.SurfaceHeight, centre, 13f, 55f, 18f);
            yield return Capture(world.View, "v5-before.png");
            for (int kind = 0; kind < 2; kind++)
            {
                Vector3 point = centre + right * ((kind - .5f) * 14f);
                point.y = world.SurfaceHeight(point);
                scars.Hit(point, "artileri", 1f, 7 + kind);
                combat.TestBlast(kind, point);
            }
            yield return Capture(world.View, "v5-flash.png");
            float flashCount = Shader.GetGlobalFloat("_GroundFlashCount");
            Note($"V5 active ground lights: {flashCount}");
            if (flashCount < 2) errors.Add("Missing ground impact flash.");
            yield return new WaitForSecondsRealtime(.25f);
            yield return Capture(world.View, "v5-dust.png");
            foreach (float pitch in new[] { 30f, 55f, 68f })
            {
                Pose(world.View, world.SurfaceHeight, centre, 13f, pitch, 18f);
                yield return null;
                var (count, maxPixels) = combat.TestGroundPivots(world.View);
                Note($"GROUND PIVOT pitch={pitch:0}° count={count} max error={maxPixels:0.000}px");
                // The recorded cards are placed by the shader exactly on the contact point; only the older atlases need this.
                if (combat.TestCards().Alive < 0 && (count < 2 || maxPixels > .1f))
                    errors.Add("Terrain explosion atlas moved away from its ground contact.");
                yield return Capture(world.View, $"ledakan-kontak-{pitch:0}.png");
            }
            Pose(world.View, world.SurfaceHeight, centre, 35f, 55f, 0f);
            for (int kind = 0; kind < 5; kind++)
                combat.TestBlast(kind, centre + right * ((kind - 2) * 22f));
            var since = Stopwatch.StartNew();
            foreach (float at in new[] { .35f, .9f, 1.8f, 3f })
            {
                while (since.Elapsed.TotalSeconds < at) yield return null;
                yield return Capture(world.View, $"ledakan-{at:0.00}s.png");
            }
            world.Suspended = false;
            match.gameObject.SetActive(false);
            Destroy(match.gameObject);
            yield return new WaitForSecondsRealtime(1f);
        }

        // Start a match through the real menu UI: log each loading stage with its time, screenshot the page
        // (screen capture, so the UI Toolkit page is included) and the first frame after it closes.
        private IEnumerator LoadingRun(RtsInterface ui)
        {
            if (ui == null) { Note("FAIL no RtsInterface"); yield break; }
            yield return null;
            var watch = Stopwatch.StartNew();
            ui.TestStartMatch("puncakedit");
            string last = null;
            bool early = false, mid = false;
            while (watch.Elapsed.TotalSeconds < 240)
            {
                yield return new WaitForSecondsRealtime(.1f);
                var match = ui.TestMatch;
                if (match == null) continue;
                if (match.LoadError != null) { Note($"LOADING error after {watch.Elapsed.TotalSeconds:0.0} s: {match.LoadError}"); break; }
                var (text, progress, _) = match.Loading;
                if (text != last) Note($"LOADING {watch.Elapsed.TotalSeconds,5:0.0} s  {progress:P0}  {text}");
                last = text;
                if (!early && watch.Elapsed.TotalSeconds > 2) { early = true; yield return ScreenShot("loading-early.png"); }
                if (!mid && progress > .55f) { mid = true; yield return ScreenShot("loading-mid.png"); }
                if (match.Loaded) break;
            }
            Note($"LOADING loaded={ui.TestMatch?.Loaded} after {watch.Elapsed.TotalSeconds:0.0} s");
            yield return new WaitForSecondsRealtime(1f);
            yield return ScreenShot("loading-done.png");
        }

        // Do rocks block in Recoil? Drive our mobile units straight through the biggest rock cluster near the base
        // and measure how deep any unit centre gets inside a rock's blocking radius.
        private IEnumerator RocksRun()
        {
            string text = Resources.Load<TextAsset>("PathTest/puncakedit/Map").text;
            int start = text.IndexOf("\"trees\":[", StringComparison.Ordinal) + 9, end = text.IndexOf(",\"heights\":", StringComparison.Ordinal);
            var rocks = new List<Vector3>();   // x, z, radius; trees block 2.2 / 1.606 m
            foreach (string entry in text.Substring(start, end - start - 1).Split(new[] { "],[" }, StringSplitOptions.RemoveEmptyEntries))
            {
                var v = Array.ConvertAll(entry.Trim('[', ']').Split(','), s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
                if (Mathf.Abs(v[2] - 2.2f) > .001f && Mathf.Abs(v[2] - 1.606f) > .001f) rocks.Add(new Vector3(v[0], v[1], v[2]));
            }
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak"); }
            catch (Exception exception) { Note($"FAIL match: {exception.Message}"); yield break; }
            var world = match.GetComponent<GalanganPathTest>();
            var mobile = new List<(int Id, Vector3 Position)>();
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 150 && !match.Loaded) yield return new WaitForSecondsRealtime(.25f);
            yield return new WaitForSecondsRealtime(1f);
            match.TestMobile(mobile);
            Note($"ROCKS {rocks.Count} rocks, loaded after {watch.Elapsed.TotalSeconds:0} s, {mobile.Count} mobile units");
            if (mobile.Count == 0) yield break;
            var from = new Vector2(mobile[0].Position.x, mobile[0].Position.z);
            // Biggest rock within 200 m, aim 45 m past it so the straight line crosses it.
            Vector3 best = default;
            foreach (var r in rocks)
                if (Vector2.Distance(new Vector2(r.x, r.y), from) < 200f && r.z > best.z) best = r;
            var centre = new Vector2(best.x, best.y);
            var goal2 = centre + (centre - from).normalized * 45f;
            var goal = new Vector3(goal2.x, 0f, goal2.y);
            int crossed = 0;
            foreach (var r in rocks)
            {
                var p = new Vector2(r.x, r.y);
                float t = Mathf.Clamp01(Vector2.Dot(p - from, goal2 - from) / (goal2 - from).sqrMagnitude);
                if (Vector2.Distance(from + (goal2 - from) * t, p) < r.z) crossed++;
            }
            Note($"ROCKS order from ({from.x:0},{from.y:0}) to ({goal.x:0},{goal.z:0}) through rock r={best.z:0.0} m; straight line crosses {crossed} rocks");
            match.TestMove(goal, mobile.ConvertAll(m => m.Id));
            float deepest = 0f;
            int samples = 0, inside = 0;
            watch.Restart();
            while (watch.Elapsed.TotalSeconds < 75)
            {
                yield return new WaitForSecondsRealtime(.1f);
                match.TestMobile(mobile);
                foreach (var (_, position) in mobile)
                {
                    samples++;
                    var p = new Vector2(position.x, position.z);
                    foreach (var r in rocks)
                    {
                        float depth = r.z - Vector2.Distance(p, new Vector2(r.x, r.y));
                        if (depth > deepest) deepest = depth;
                        if (depth > .75f) { inside++; break; }
                    }
                }
                if (mobile.Count > 0 && Vector2.Distance(new Vector2(mobile[0].Position.x, mobile[0].Position.z), goal2) < 6f) break;
            }
            match.TestMobile(mobile);
            float left = mobile.Count > 0 ? Vector2.Distance(new Vector2(mobile[0].Position.x, mobile[0].Position.z), goal2) : -1f;
            Note($"ROCKS after {watch.Elapsed.TotalSeconds:0} s: {left:0.0} m from goal, deepest inside a rock radius {deepest:0.00} m, " +
                 $"samples deeper than 0.75 m: {inside}/{samples}");
            world.Suspended = true;
            Pose(world.View, world.SurfaceHeight, new Vector3(best.x, 0f, best.y), 40f, 60f, 0f);
            yield return new WaitForSecondsRealtime(.3f);
            yield return Capture(world.View, "rocks.png");
            match.gameObject.SetActive(false);
            Destroy(match.gameObject);
            yield return new WaitForSecondsRealtime(1f);
        }

        // Strategic icons: the base at close, mid and far zoom (the match's own camera, wheel-zoom path).
        private IEnumerator IconsRun()
        {
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak"); }
            catch (Exception exception) { Note($"FAIL match: {exception.Message}"); yield break; }
            var world = match.GetComponent<GalanganPathTest>();
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 150 && !match.Loaded) yield return new WaitForSecondsRealtime(.25f);
            // Let the AI build a little so there are several unit types.
            yield return new WaitForSecondsRealtime(25f);
            match.SelectArmy();
            Note($"ICONS loaded after {watch.Elapsed.TotalSeconds:0} s, selection '{match.SelectionText}'");
            var view = world.View;
            var centre = new Vector2(view.pixelWidth * .5f, view.pixelHeight * .5f);
            foreach (var (name, scale) in new[] { ("close", 40f), ("mid", 100f), ("far", 320f) })
            {
                world.TestZoom(scale, centre);
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Capture(view, $"icons-{name}.png");
            }
            match.gameObject.SetActive(false);
            Destroy(match.gameObject);
            yield return new WaitForSecondsRealtime(1f);
        }

        // Engineer builds next to the base: printing look and build laser, a close shot every few seconds.
        private IEnumerator BuildRun()
        {
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak",
                factions: Environment.GetEnvironmentVariable("EXPERIMENTAL_BUILD_FACTIONS")); }
            catch (Exception exception) { Note($"FAIL match: {exception.Message}"); yield break; }
            var world = match.GetComponent<GalanganPathTest>();
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 150 && !match.Loaded) yield return new WaitForSecondsRealtime(.25f);
            yield return new WaitForSecondsRealtime(1f);
            var (name, site) = match.TestBuild();
            Note($"BUILD order '{name}' at ({site.x:0},{site.z:0})");
            if (name == null) yield break;
            world.Suspended = true;
            for (int shot = 0; shot < 8; shot++)
            {
                yield return new WaitForSecondsRealtime(shot == 0 ? 5f : 3f);
                Pose(world.View, world.SurfaceHeight, site + new Vector3(-6f, 0f, -4f), string.IsNullOrEmpty(Environment.GetEnvironmentVariable("EXPERIMENTAL_BUILD_KEY")) ? 18f : 45f, 36f, 35f);
                Note($"BUILD t={watch.Elapsed.TotalSeconds:0} s {match.TestConstruction()} · {match.SelectionText}");
                yield return Capture(world.View, $"build-{shot}.png");
            }
            match.gameObject.SetActive(false);
            Destroy(match.gameObject);
            yield return new WaitForSecondsRealtime(1f);
        }

        // Procedural robot walk: every legged kind is spawned beside our base and drives back and forth;
        // a sequence of close shots per kind while it walks.
        private IEnumerator GaitRun()
        {
            const string kinds = "robot_infanteri,robot_infanteri_f2,robot_roket,robot_roket_f2,robot_skirmisher,robot_skirmisher_f2,robot_anti_swarm,robot_anti_swarm_f2,robot_artileri,robot_raider,robot_penyerbu,robot_penyerbu_f2,robot_assault_t2_f2,robot_assault_t2_f1";
            Environment.SetEnvironmentVariable("EXPERIMENTAL_PARADE", kinds);
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak"); }
            catch (Exception exception) { Note($"FAIL match: {exception.Message}"); yield break; }
            finally { Environment.SetEnvironmentVariable("EXPERIMENTAL_PARADE", null); }
            var world = match.GetComponent<GalanganPathTest>();
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 150 && !match.Loaded && match.LoadError == null) yield return null;
            Note($"GAIT loaded={match.Loaded} error={match.LoadError}");
            if (!match.Loaded) yield break;
            yield return new WaitForSecondsRealtime(13f);
            Note($"GAIT robots: {match.TestGaitInfo()}");
            world.Suspended = true;
            var list = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
            foreach (var key in kinds.Split(','))
            {
                for (int shot = 0; shot < 3; shot++)
                {
                    match.TestUnits(list);
                    var found = list.FirstOrDefault(u => u.Key == key && u.Team == 0);
                    if (found.Key == null) { Note($"GAIT missing {key}"); break; }
                    // The four-legged Artillery Robot is 2.2 m tall and steps slowly: wider frame, longer gap.
                    bool big = key is "robot_artileri" or "robot_raider" or "robot_penyerbu" or "robot_penyerbu_f2" or "robot_assault_t2_f2" or "robot_assault_t2_f1";
                    Pose(world.View, world.SurfaceHeight, found.Position + Vector3.up * (big ? 1f : .6f), big ? 3.6f : 1.6f, big ? 24f : 14f, 90f);
                    yield return new WaitForSecondsRealtime(big ? .6f : .13f);
                    yield return Capture(world.View, $"gait-{key}-{shot}.png");
                }
            }
            Note($"GAIT footprints {match.TestTrackPoints()}");
            match.gameObject.SetActive(false);
            Destroy(match.gameObject);
            yield return new WaitForSecondsRealtime(1f);
        }

        // Slope test scenario (Skirmish menu SLOPE TEST): Riot Robots F2 and Artillery Robots F1 climb the biggest slope on Green Peak.
        // Side shots at three moments of the climb, plus the camera position the match starts with.
        private IEnumerator SlopeRun()
        {
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak", slopeTest: true); }
            catch (Exception exception) { Note($"FAIL match: {exception.Message}"); yield break; }
            var world = match.GetComponent<GalanganPathTest>();
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 150 && !match.Loaded && match.LoadError == null) yield return null;
            Note($"SLOPE loaded={match.Loaded} error={match.LoadError}");
            if (!match.Loaded) yield break;
            yield return new WaitForSecondsRealtime(4f);
            yield return Capture(world.View, "slope-start.png");
            var list = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
            foreach (float wait in new[] { 25f, 30f, 30f })
            {
                yield return new WaitForSecondsRealtime(wait);
                match.TestUnits(list);
                Note($"SLOPE t={watch.Elapsed.TotalSeconds:0} gait {match.TestGaitInfo()}");
                foreach (var key in new[] { "robot_riot_f2", "robot_artileri" })
                {
                    var found = list.FirstOrDefault(u => u.Key == key && u.Team == 0);
                    if (found.Key == null) { Note($"SLOPE missing {key}"); continue; }
                    world.Suspended = true;
                    Pose(world.View, world.SurfaceHeight, found.Position + Vector3.up, 4f, 10f, 90f);
                    yield return new WaitForSecondsRealtime(.4f);
                    yield return Capture(world.View, $"slope-{key}-{(int)watch.Elapsed.TotalSeconds}.png");
                    world.Suspended = false;
                }
            }
            match.gameObject.SetActive(false);
            Destroy(match.gameObject);
            yield return new WaitForSecondsRealtime(1f);
        }

        // Ground marks for every drive type: tracked, wheeled and legged units spawned beside our base
        // (prepare_recoil_live parade gadget) drive back and forth; close shot of each kind.
        private IEnumerator MarksRun()
        {
            const string kinds = "medium_tank,riot_tank,robot_riot_f2,robot_infanteri,robot_skirmisher,robot_anti_swarm,robot_roket_f2,tank_mbt_t2_f2,tank_mbt_t2_f1";
            Environment.SetEnvironmentVariable("EXPERIMENTAL_PARADE", kinds);
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak"); }
            catch (Exception exception) { Note($"FAIL match: {exception.Message}"); yield break; }
            finally { Environment.SetEnvironmentVariable("EXPERIMENTAL_PARADE", null); }
            var world = match.GetComponent<GalanganPathTest>();
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 150 && !match.Loaded && match.LoadError == null) yield return null;
            Note($"MARKS loaded={match.Loaded} error={match.LoadError}");
            if (!match.Loaded) yield break;
            yield return new WaitForSecondsRealtime(30f);
            Note($"MARKS drive rigs: {match.TestDriveRigs()}");
            Note($"MARKS mark points {match.TestTrackPoints()}");
            world.Suspended = true;
            var list = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
            match.TestUnits(list);
            foreach (var key in kinds.Split(','))
            {
                var found = list.FirstOrDefault(u => u.Key == key && u.Team == 0);
                if (found.Key == null) { Note($"MARKS missing {key}"); continue; }
                Pose(world.View, world.SurfaceHeight, found.Position, 12f, 55f, 20f);
                yield return new WaitForSecondsRealtime(.4f);
                yield return Capture(world.View, $"marks-{key}.png");
            }
            match.gameObject.SetActive(false);
            Destroy(match.gameObject);
            yield return new WaitForSecondsRealtime(1f);
        }

        // Our engineer drives a curve away from the base: track marks behind it, close shot.
        private IEnumerator TracksRun()
        {
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak"); }
            catch (Exception exception) { Note($"FAIL match: {exception.Message}"); yield break; }
            var world = match.GetComponent<GalanganPathTest>();
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 150 && !match.Loaded) yield return new WaitForSecondsRealtime(.25f);
            yield return new WaitForSecondsRealtime(1f);
            var mobile = new List<(int Id, Vector3 Position)>();
            match.TestMobile(mobile);
            if (mobile.Count == 0) { Note("TRACKS no mobile unit"); yield break; }
            var from = mobile[0].Position;
            var ids = mobile.ConvertAll(m => m.Id);
            match.TestMove(from + new Vector3(-26f, 0f, -14f), ids);
            yield return new WaitForSecondsRealtime(7f);
            match.TestMove(from + new Vector3(-40f, 0f, 12f), ids);
            yield return new WaitForSecondsRealtime(8f);
            match.TestMobile(mobile);
            Note($"TRACKS engineer drove {Vector3.Distance(from, mobile[0].Position):0} m, {match.TestTrackPoints()} mark points");
            world.Suspended = true;
            Pose(world.View, world.SurfaceHeight, from + new Vector3(-22f, 0f, -2f), 22f, 50f, 20f);
            yield return new WaitForSecondsRealtime(.4f);
            yield return Capture(world.View, "tracks.png");
            Pose(world.View, world.SurfaceHeight, from + new Vector3(-24f, 0f, -10f), 8f, 40f, 30f);
            yield return new WaitForSecondsRealtime(.4f);
            yield return Capture(world.View, "tracks-close.png");
            match.gameObject.SetActive(false);
            Destroy(match.gameObject);
            yield return new WaitForSecondsRealtime(1f);
        }

        // Permanent explosion scars: stamp a mix of hits beside the start units (engineer also drives, so its
        // track marks show up too), then look from the RTS camera and close up.
        private IEnumerator ScarsRun()
        {
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak"); }
            catch (Exception exception) { Note($"FAIL match: {exception.Message}"); yield break; }
            var world = match.GetComponent<GalanganPathTest>();
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 150 && !match.Loaded) yield return new WaitForSecondsRealtime(.25f);
            yield return new WaitForSecondsRealtime(1f);
            var mobile = new List<(int Id, Vector3 Position)>();
            match.TestMobile(mobile);
            if (mobile.Count == 0) { Note("SCARS no mobile unit"); yield break; }
            var from = mobile[0].Position;
            match.TestMove(from + new Vector3(-26f, 0f, -14f), mobile.ConvertAll(m => m.Id));
            var centre = from + new Vector3(-36f, 0f, 26f);
            var random = new System.Random(7);
            float Spread() => (float)(random.NextDouble() * 2 - 1);
            match.TestScar(centre, "artileri", 1);
            match.TestScar(centre + new Vector3(7f, 0f, 4f), "artileri", 2);
            for (int i = 0; i < 8; i++)
                match.TestScar(centre + new Vector3(Spread() * 12f, 0f, Spread() * 9f), "", 10 + i);
            for (int i = 0; i < 20; i++)
                match.TestScar(centre + new Vector3(-6f + Spread() * 5f, 0f, -7f + Spread() * 3f), "small", 40 + i);
            // Same spot hit again: marks must pile up, not replace each other.
            match.TestScar(centre + new Vector3(.6f, 0f, .4f), "", 99);
            yield return new WaitForSecondsRealtime(8f);
            Note($"SCARS stamped {match.TestScarCount()}, peak {match.TestScarPeak()}, at {centre}, {match.TestScarInfo()}, track points {match.TestTrackPoints()}");
            world.Suspended = true;
            Pose(world.View, world.SurfaceHeight, centre, 24f, 52f, 20f);
            yield return new WaitForSecondsRealtime(.5f);
            yield return Capture(world.View, "scars.png");
            Pose(world.View, world.SurfaceHeight, centre + new Vector3(2f, 0f, 1f), 7f, 38f, 30f);
            yield return new WaitForSecondsRealtime(.4f);
            yield return Capture(world.View, "scars-close.png");
            Pose(world.View, world.SurfaceHeight, centre, 110f, 55f, 20f);
            yield return new WaitForSecondsRealtime(.4f);
            yield return Capture(world.View, "clouds.png");
            yield return new WaitForSecondsRealtime(4f);
            yield return Capture(world.View, "clouds-later.png");
            match.gameObject.SetActive(false);
            Destroy(match.gameObject);
            yield return new WaitForSecondsRealtime(1f);
        }

        // The packaged Recoil (StreamingAssets/Recoil, no Python) as a standalone build would run it.
        private IEnumerator ReleaseRun()
        {
            RecoilMoveSession.ForceRelease = true;
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncakedit", mapTitle: "Green Peak"); }
            catch (Exception exception) { Note($"FAIL match: {exception.Message}"); RecoilMoveSession.ForceRelease = false; yield break; }
            var world = match.GetComponent<GalanganPathTest>();
            var watch = Stopwatch.StartNew();
            string last = null;
            while (watch.Elapsed.TotalSeconds < 150 && !match.Loaded && match.LoadError == null)
            {
                var (text, _, _) = match.Loading;
                if (text != last) Note($"RELEASE {watch.Elapsed.TotalSeconds,5:0.0} s  {text}");
                last = text;
                yield return new WaitForSecondsRealtime(.25f);
            }
            Note($"RELEASE loaded={match.Loaded} error={match.LoadError} after {watch.Elapsed.TotalSeconds:0.0} s");
            var mobile = new List<(int Id, Vector3 Position)>();
            match.TestMobile(mobile);
            if (mobile.Count > 0)
            {
                var from = mobile[0].Position;
                match.TestMove(from + new Vector3(-20f, 0f, -10f), mobile.ConvertAll(m => m.Id));
                yield return new WaitForSecondsRealtime(8f);
                match.TestMobile(mobile);
                Note($"RELEASE {mobile.Count} own mobile units, first moved {Vector3.Distance(from, mobile[0].Position):0.0} m (Recoil pathfinding)");
            }
            else Note("RELEASE no mobile units");
            yield return new WaitForSecondsRealtime(20f);
            Note($"RELEASE after 28 s: {match.TestReport()}");
            yield return Capture(world.View, "release.png");
            match.gameObject.SetActive(false);
            Destroy(match.gameObject);
            RecoilMoveSession.ForceRelease = false;
            yield return new WaitForSecondsRealtime(1f);
        }

        // Faction I (team 0) against Faction II (team 1), AI against AI at 8x: which unit kinds appear, are they
        // drawn, and a close shot of the first of each kind.
        private IEnumerator Faction1Run()
        {
            Faction2Match match;
            try { match = Faction2Match.Create(false, spectator: true, mapKey: "puncakedit", mapTitle: "Green Peak", factions: "12"); }
            catch (Exception exception) { Note($"FAIL match: {exception.Message}"); yield break; }
            var world = match.GetComponent<GalanganPathTest>();
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 150 && !match.Loaded && match.LoadError == null) yield return null;
            Note($"F1 loaded={match.Loaded} error={match.LoadError} after {watch.Elapsed.TotalSeconds:0.0} s");
            if (!match.Loaded) yield break;
            match.SetSpectatorSpeed(8);
            var list = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
            var seen = new Dictionary<string, int>();
            for (int step = 1; step <= 9; step++)
            {
                yield return new WaitForSecondsRealtime(20f);
                match.TestUnits(list);
                foreach (var u in list) seen[u.Key] = seen.TryGetValue(u.Key, out int n) ? Math.Max(n, 0) + 1 : 1;
                var now = new SortedDictionary<string, int>();
                foreach (var u in list) now[$"{u.Team}:{u.Key}"] = now.TryGetValue($"{u.Team}:{u.Key}", out int c) ? c + 1 : 1;
                Note($"F1 t={step * 20} s units {list.Count}: " + string.Join(", ", now.Select(kv => $"{kv.Key} {kv.Value}")));
            }
            yield return Capture(world.View, "f1-overview.png");
            match.SetSpectatorSpeed(1);
            world.Suspended = true;
            match.TestUnits(list);
            var done = new HashSet<string>();
            foreach (var u in list)
            {
                if (u.Team != 0 || !done.Add(u.Key)) continue;
                Pose(world.View, world.SurfaceHeight, u.Position, u.Key.StartsWith("pabrik") || u.Key.StartsWith("inti") ? 22f : 11f, 45f, 30f);
                yield return new WaitForSecondsRealtime(.5f);
                yield return Capture(world.View, $"f1-{u.Key}.png");
            }
            Note($"F1 team 0 kinds shot: {string.Join(", ", done)}");
            Note($"F1 drive rigs: {match.TestDriveRigs()}");
            match.gameObject.SetActive(false);
            Destroy(match.gameObject);
            yield return new WaitForSecondsRealtime(1f);
        }

        // v3 HUD in a real skirmish started from the menu: screen captures (UI included) for several selections.
        // Sandbox (Skirmish menu SANDBOX): spawn our Rail Skirmishers and an enemy tank with clicks, walk the
        // robots (procedural legs), remove them again. Screenshots with the sandbox panel.
        // Mixed squad (2 rockets + 3 machine guns, test unit uji_regu_campuran) in the sandbox: fight, lose both rocket
        // troopers (test hook), walk to the Command Core and check they come back as rocket troopers.
        // 2 vs 2 Heavy Infantry Squads (user 2026-12-12: "frame pelurunya patah patah"): how evenly do the tracer heads
        // move per rendered frame, with the old per-arrival blend and with the tracer clock?
        private IEnumerator FourSquadsRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 150 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            Note($"FOUR loaded={match?.Loaded} error={match?.LoadError}");
            if (match == null || !match.Loaded) yield break;
            yield return new WaitForSecondsRealtime(3f);
            var world = match.GetComponent<GalanganPathTest>();
            var combat = match.GetComponent<CombatEffects>();
            var catalog = match.SandboxCatalog().ToList();
            int squad = catalog.FirstOrDefault(c => c.Key == "robot_infanteri").Id;
            var centre = new Vector2(Screen.width * .5f, Screen.height * .45f);
            Vector2 ScreenOf(Vector3 point)
            {
                var sp = world.View.WorldToScreenPoint(point);
                return new Vector2(sp.x, sp.y);
            }
            Physics.Raycast(world.View.ScreenPointToRay(centre), out var ground, 2000f);
            Vector3 origin = (ground.collider != null ? ground.point : world.View.transform.position) + new Vector3(-30f, 0f, -28f);
            match.ArmSpawn(squad, 0, 2);
            match.Click(ScreenOf(origin), false, false);
            match.Click(centre, true, false);
            yield return new WaitForSecondsRealtime(1f);
            match.ArmSpawn(squad, 1, 2);
            match.Click(ScreenOf(origin + new Vector3(-20f, 0f, -4f)), false, false);
            match.Click(centre, true, false);
            yield return new WaitForSecondsRealtime(2f);
            Note($"FOUR squads {match.TestIdsAnyTeam("robot_infanteri")}");
            var heads = new List<Vector3>();
            var previous = new List<Vector3>();
            foreach (bool arrival in new[] { true, false, true, false })
            {
                CombatEffects.TestArrivalTiming = arrival;
                var speeds = new List<float>();
                var frames = new List<float>();
                int stalls = 0;
                float start = Time.realtimeSinceStartup;
                previous.Clear();
                while (Time.realtimeSinceStartup - start < 3f)
                {
                    yield return null;
                    float dt = Time.unscaledDeltaTime;
                    frames.Add(dt * 1000f);
                    combat.TestTracers(heads);
                    foreach (var h in heads)
                    {
                        float best = float.MaxValue;
                        foreach (var q in previous) best = Mathf.Min(best, (h - q).sqrMagnitude);
                        if (best > 64f) continue;                       // a new round, not one seen last frame
                        float v = Mathf.Sqrt(best) / Mathf.Max(dt, 1e-4f);
                        speeds.Add(v);
                        if (v < 30f) stalls++;                          // stood still this frame
                    }
                    previous.Clear();
                    previous.AddRange(heads);
                }
                speeds.Sort();
                frames.Sort();
                float P(List<float> l, float q) => l.Count == 0 ? 0 : l[Mathf.Min(l.Count - 1, (int)(l.Count * q))];
                float mean = speeds.Count == 0 ? 0 : speeds.Average();
                float sd = speeds.Count == 0 ? 0 : Mathf.Sqrt(speeds.Average(v => (v - mean) * (v - mean)));
                Note($"FOUR {(arrival ? "old arrival blend" : "tracer clock    ")}: {speeds.Count} head steps, speed m/s " +
                     $"p10 {P(speeds, .1f):0} median {P(speeds, .5f):0} p90 {P(speeds, .9f):0}, spread (sd/mean) {sd / Mathf.Max(mean, 1):0.00}, " +
                     $"stalled {stalls}; frame ms median {P(frames, .5f):0.0} p95 {P(frames, .95f):0.0} max {frames.LastOrDefault():0.0}");
            }
            CombatEffects.TestArrivalTiming = false;
            Pose(world.View, world.SurfaceHeight, origin + new Vector3(-10f, 0f, -2f), 14f, 50f, 30f);
            yield return new WaitForSecondsRealtime(.4f);
            yield return Capture(world.View, "regu4.png");
            Note($"FOUR end: squads {match.TestIdsAnyTeam("robot_infanteri")}");
        }

        // More and more squads fighting (user 2026-12-12: "makin banyak regu makin turun pelurunya"): Recoil frames per
        // second, Unity frame time, tracers on screen and tracer stalls at 2v2, 4v4 and 6v6.
        private IEnumerator ManySquadsRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 150 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            Note($"MANY loaded={match?.Loaded} error={match?.LoadError}");
            if (match == null || !match.Loaded) yield break;
            yield return new WaitForSecondsRealtime(3f);
            var world = match.GetComponent<GalanganPathTest>();
            var combat = match.GetComponent<CombatEffects>();
            int squad = match.SandboxCatalog().FirstOrDefault(c => c.Key == "robot_infanteri").Id;
            var centre = new Vector2(Screen.width * .5f, Screen.height * .45f);
            Vector2 ScreenOf(Vector3 point)
            {
                var sp = world.View.WorldToScreenPoint(point);
                return new Vector2(sp.x, sp.y);
            }
            Physics.Raycast(world.View.ScreenPointToRay(centre), out var ground, 2000f);
            Vector3 origin = (ground.collider != null ? ground.point : world.View.transform.position) + new Vector3(-30f, 0f, -28f);
            var heads = new List<Vector3>();
            var previous = new List<Vector3>();
            int line = 0;
            foreach (int pass in new[] { 2, 4, 6, 60, 61 })
            {
                // 60: 6v6 again with the squad log off, 61: back on.
                int pairs = pass > 6 ? 6 : pass;
                SquadLog.Enabled = pass != 60;
                // Fresh fighters each round: two more per side along the line, facing each other 20 m apart.
                while (match.TestIdsAnyTeam("robot_infanteri") < pairs * 2)
                {
                    Vector3 at = origin + new Vector3(0f, 0f, line * 9f);
                    match.ArmSpawn(squad, 0, 1);
                    match.Click(ScreenOf(at), false, false);
                    match.Click(centre, true, false);
                    yield return new WaitForSecondsRealtime(.3f);
                    match.ArmSpawn(squad, 1, 1);
                    match.Click(ScreenOf(at + new Vector3(-20f, 0f, 0f)), false, false);
                    match.Click(centre, true, false);
                    yield return new WaitForSecondsRealtime(.3f);
                    line++;
                    if (line > 40) break;
                }
                yield return new WaitForSecondsRealtime(1.5f);
                var frames = new List<float>();
                var gaps = new List<float>();
                int stalls = 0, steps = 0, startFrame = SquadLog.Frame, lastFrame = SquadLog.Frame, bunched = 0;
                float lastArrival = Time.realtimeSinceStartup;
                CombatEffects.TestDrawn = CombatEffects.TestHeld = 0;
                SquadTroopers.TestTime.Reset();
                using var mainThread = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "Main Thread", 400);
                using var renderThread = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "Render Thread", 400);
                using var drawCalls = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Draw Calls Count", 400);
                using var shadowCasters = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Shadow Casters Count", 400);
                using var gcAlloc = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame", 400);
                // Where the main thread goes: a few engine markers, found by name.
                var wanted = new HashSet<string> { "GC.Collect", "BehaviourUpdate", "LateBehaviourUpdate", "ParticleSystem.EndUpdateAll",
                    "ParticleSystem.Update", "ParticleSystem.ScheduleJobs", "MeshSkinning.Update", "Inl_RenderCameraStack",
                    "UniversalRenderPipeline.RenderSingleCameraInternal", "Culling", "CullScriptable", "ShadowCulling",
                    "Gfx.WaitForPresentOnGfxThread", "Gfx.WaitForRenderThread", "LineRenderer.Update", "PostLateUpdate.UpdateAllRenderers",
                    "PostLateUpdate.UpdateAllSkinnedMeshes", "Update.ScriptRunBehaviourUpdate", "PreLateUpdate.ScriptRunBehaviourLateUpdate",
                    "PostLateUpdate.FinishFrameRendering", "PreLateUpdate.ParticleSystemBeginUpdateAll", "PostLateUpdate.ParticleSystemEndUpdateAll" };
                var handles = new List<Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle>();
                Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle.GetAvailable(handles);
                var markers = new List<(string name, Unity.Profiling.ProfilerRecorder rec)>();
                if (pairs == 6 && pass == 6)
                    foreach (var h in handles)
                    {
                        var d = Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle.GetDescription(h);
                        if (wanted.Contains(d.Name) && !markers.Exists(m => m.name == d.Name))
                            markers.Add((d.Name, Unity.Profiling.ProfilerRecorder.StartNew(d.Category, d.Name, 400)));
                    }
                long tracerSum = 0;
                float start = Time.realtimeSinceStartup;
                previous.Clear();
                while (Time.realtimeSinceStartup - start < 3f)
                {
                    yield return null;
                    float dt = Time.unscaledDeltaTime;
                    frames.Add(dt * 1000f);
                    tracerSum += combat.TestTracers(heads);
                    if (SquadLog.Frame != lastFrame)
                    {
                        if (SquadLog.Frame - lastFrame > 1) bunched++;
                        gaps.Add((Time.realtimeSinceStartup - lastArrival) * 1000f);
                        lastArrival = Time.realtimeSinceStartup;
                        lastFrame = SquadLog.Frame;
                    }
                    foreach (var h in heads)
                    {
                        float best = float.MaxValue;
                        foreach (var q in previous) best = Mathf.Min(best, (h - q).sqrMagnitude);
                        if (best > 64f) continue;
                        steps++;
                        if (Mathf.Sqrt(best) / Mathf.Max(dt, 1e-4f) < 30f) stalls++;
                    }
                    previous.Clear();
                    previous.AddRange(heads);
                }
                float seconds = Time.realtimeSinceStartup - start;
                frames.Sort();
                float P(float q) => frames[Mathf.Min(frames.Count - 1, (int)(frames.Count * q))];
                Note($"MANY {pairs}v{pairs}{(pass == 60 ? " LOG OFF" : pass == 61 ? " log on" : "")} (alive {match.TestIdsAnyTeam("robot_infanteri")}): Recoil {(SquadLog.Frame - startFrame) / seconds:0.0} " +
                     $"frames/s, tracers on screen avg {tracerSum / (float)frames.Count:0.0}, head steps {steps} stalled {stalls}, " +
                     $"Unity frame ms median {P(.5f):0.0} p95 {P(.95f):0.0} max {frames[^1]:0.0}");
                double Avg(Unity.Profiling.ProfilerRecorder r)
                {
                    if (!r.Valid || r.Count == 0) return -1;
                    double sum = 0;
                    for (int i = 0; i < r.Count; i++) sum += r.GetSample(i).Value;
                    return sum / r.Count;
                }
                Note($"MANY {pairs}v{pairs} cost: squad scripts {SquadTroopers.TestTime.Elapsed.TotalMilliseconds / frames.Count:0.00} ms/frame, " +
                     $"main thread {Avg(mainThread) / 1e6:0.0} ms, render thread {Avg(renderThread) / 1e6:0.0} ms, draw calls {Avg(drawCalls):0}, " +
                     $"shadow casters {Avg(shadowCasters):0}, GC alloc {Avg(gcAlloc) / 1024:0} KB/frame");
                if (markers.Count > 0)
                {
                    var parts = markers.Select(m => (m.name, ms: Avg(m.rec) / 1e6)).OrderByDescending(m => m.ms)
                        .Select(m => $"{m.name} {m.ms:0.00}");
                    Note($"MANY {pairs}v{pairs} markers ms/frame: {string.Join(", ", parts)}");
                    foreach (var m in markers) m.rec.Dispose();
                }
                gaps.Sort();
                float G(float q) => gaps.Count == 0 ? 0 : gaps[Mathf.Min(gaps.Count - 1, (int)(gaps.Count * q))];
                Note($"MANY {pairs}v{pairs} snapshots: gap ms median {G(.5f):0} p90 {G(.9f):0} p99 {G(.99f):0} max {(gaps.Count > 0 ? gaps[^1] : 0):0}, " +
                     $"{bunched} rendered frames got 2+ snapshots; tracers held at the ahead limit {CombatEffects.TestHeld} of {CombatEffects.TestDrawn}");
            }
            Pose(world.View, world.SurfaceHeight, origin + new Vector3(-10f, 0f, 10f), 22f, 50f, 30f);
            yield return new WaitForSecondsRealtime(.4f);
            yield return Capture(world.View, "regubanyak.png");
        }

        // Facing (user 2026-12-12): fight, run away (enemies behind: no fire), turn back and advance (fire again).
        // The Recoil frame of each phase goes in the report; Tools/recoil_regu.lua logs every round and every HELD one.
        private IEnumerator RetreatRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 150 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            Note($"BACK loaded={match?.Loaded} error={match?.LoadError}");
            if (match == null || !match.Loaded) yield break;
            yield return new WaitForSecondsRealtime(3f);
            var world = match.GetComponent<GalanganPathTest>();
            var catalog = match.SandboxCatalog().ToList();
            int Def(string key) => catalog.FirstOrDefault(c => c.Key == key).Id;
            var centre = new Vector2(Screen.width * .5f, Screen.height * .45f);
            Vector2 ScreenOf(Vector3 point)
            {
                var sp = world.View.WorldToScreenPoint(point);
                return new Vector2(sp.x, sp.y);
            }
            Physics.Raycast(world.View.ScreenPointToRay(centre), out var ground, 2000f);
            Vector3 origin = (ground.collider != null ? ground.point : world.View.transform.position) + new Vector3(-30f, 0f, -28f);
            match.ArmSpawn(Def("robot_infanteri"), 0, 1);
            match.Click(ScreenOf(origin), false, false);
            match.Click(centre, true, false);
            yield return new WaitForSecondsRealtime(3f);
            int[] ids = match.TestIds("robot_infanteri");
            if (ids.Length == 0) { Note("BACK no squad"); yield break; }
            Vector3 squadAt = match.TestPosition(ids[0]);
            match.ArmSpawn(Def("robot_infanteri_f2"), 1, 8);
            match.Click(ScreenOf(squadAt + new Vector3(-19f, 0f, 0f)), false, false);
            match.Click(centre, true, false);
            IEnumerator Shot(string name)
            {
                world.Suspended = true;
                Pose(world.View, world.SurfaceHeight, match.TestPosition(ids[0]), 9f, 50f, 30f);
                yield return new WaitForSecondsRealtime(.4f);
                yield return Capture(world.View, name);
                world.Suspended = false;
            }
            Note($"BACK phase fight from f={SquadLog.Frame}");
            yield return new WaitForSecondsRealtime(3f);
            yield return Shot("mundur-tembak.png");
            // Run away from the enemies (they are to the -x side).
            match.TestSelect("robot_infanteri");
            match.Click(ScreenOf(match.TestPosition(ids[0]) + new Vector3(28f, 0f, 0f)), true, false);
            Note($"BACK phase retreat from f={SquadLog.Frame}");
            yield return new WaitForSecondsRealtime(1.5f);
            yield return Shot("mundur-lari.png");
            yield return new WaitForSecondsRealtime(2.5f);
            // Turn back and advance toward them.
            if (match.TestIds("robot_infanteri").Length == 0) { Note("BACK squad lost"); yield break; }
            match.TestSelect("robot_infanteri");
            match.Click(ScreenOf(match.TestPosition(ids[0]) + new Vector3(-12f, 0f, 0f)), true, false);
            Note($"BACK phase advance from f={SquadLog.Frame}");
            yield return new WaitForSecondsRealtime(2f);
            yield return Shot("mundur-maju.png");
            yield return new WaitForSecondsRealtime(2f);
            Note($"BACK end f={SquadLog.Frame}: {match.TestSquadInfo()}");
        }

        // AI vs AI with squads (user 2026-12-13: "hasil ai vs ai kacau bgt yang regu"): 1v1 on Green Peak at 8x for
        // four real minutes; the Recoil infolog [regu] lines are read afterwards (held rounds, wiped squads).
        // AI Tech 2 robots (user 2026-12-20: AI builds the Gatling Walker and Sniper Mech): spectate AI vs AI fast and
        // count the Tech 2 robots of every kind each real minute.
        private IEnumerator RiverMapRun(bool connect)
        {
            var match = Faction2Match.Create(false, connect: connect, spectator: true, mapKey: MapKit.CinderReachKey,
                mapTitle: "Cinder Reach", players: 6, factions: "112212");
            var world = match.GetComponent<GalanganPathTest>();
            if (connect)
            {
                var watch = Stopwatch.StartNew();
                while (watch.Elapsed.TotalSeconds < 940 && !match.Loaded && match.LoadError == null) yield return null;
                if (!match.Loaded) { Note($"ERROR 3v3 load failed {match.LoadError}"); yield break; }
                Note($"3v3 connected after {watch.Elapsed.TotalSeconds:0.0} s");
            }
            Note($"Sun count {FindObjectsByType<Light>().Count(l => l.type == LightType.Directional)}");
            match.Overview();
            world.TestScale(690f);
            yield return new WaitForSecondsRealtime(1f);
            yield return Capture(world.View, "cinder-overview.png", 1920, 1080);
            yield return BattlefieldShots(world, request.unit == "live");
            if (connect)
            {
                var teams = match.TestUnitsPerTeam(6);
                Note($"3v3 units per team [{string.Join(",", teams)}]");
                if (teams.Any(n => n == 0)) Note("ERROR 3v3 empty team");
                world.Suspended = false;
                yield return BattlefieldWar(match, world);
            }
        }

        // Sundering Pass 4v4 (user 2026-12-21: new 3000 m map "masukin ke game"): eight Expert AIs, both factions,
        // spectator speed 8. Logs load time, Unity fps, sim progress and units per team each minute.
        private IEnumerator AiFourVsFourRun()
        {
            string key = string.IsNullOrEmpty(request.map) ? "sunderingpass" : request.map;
            var match = Faction2Match.Create(false, spectator: true, mapKey: key, mapTitle: "Sundering Pass", players: 8, factions: "11221122");
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 900 && !match.Loaded && match.LoadError == null) yield return null;
            Note($"AI4V4 loaded={match?.Loaded} error={match?.LoadError} after {watch.Elapsed.TotalSeconds:0} s");
            if (match == null || !match.Loaded) yield break;
            yield return new WaitForSecondsRealtime(2f);
            match.Overview();
            yield return ScreenShot("ai4v4-start.png", true);
            // Recorded explosions (SmokeCards): sizes sent by Recoil in a real war and the busiest screen.
            var combat = match.GetComponent<CombatEffects>();
            var blasts = new SortedDictionary<int, int>();
            int mostAlive = 0, mostDrawn = 0;
            combat.TestGroundHit = (_, blast) =>
            {
                blasts[blast] = blasts.TryGetValue(blast, out int n) ? n + 1 : 1;
                var (alive, drawn, _, _) = combat.TestCards();
                (mostAlive, mostDrawn) = (Mathf.Max(mostAlive, alive), Mathf.Max(mostDrawn, drawn));
            };
            match.SetSpectatorSpeed(8);
            int lastFrame = SquadLog.Frame;
            // EXPERIMENTAL_AI_MINUTES=2: a short rules check, without the frame cost part.
            bool brief = int.TryParse(Environment.GetEnvironmentVariable("EXPERIMENTAL_AI_MINUTES"), out int minutes);
            for (int minute = 1; minute <= (brief ? minutes : 6); minute++)
            {
                int frames = 0;
                var clock = Stopwatch.StartNew();
                float worst = 0f;
                while (clock.Elapsed.TotalSeconds < 60) { frames++; worst = Mathf.Max(worst, Time.unscaledDeltaTime); yield return null; }
                int sim = SquadLog.Frame - lastFrame;
                lastFrame = SquadLog.Frame;
                Note($"AI4V4 minute {minute}: game {SquadLog.Frame / 30f / 60f:0.0} min (x{sim / 30f / 60f:0.0} speed), " +
                     $"unity {frames / clock.Elapsed.TotalSeconds:0} fps (worst frame {worst * 1000:0} ms, focused {Application.isFocused}), units per team [{string.Join(",", match.TestUnitsPerTeam(8))}], " +
                     $"factories {match.TestIdsAnyTeam("pabrik_robot") + match.TestIdsAnyTeam("pabrik_robot_f2") + match.TestIdsAnyTeam("pabrik_kendaraan") + match.TestIdsAnyTeam("pabrik_kendaraan_f2")}");
            }
            Note("SOUND " + match.TestSound());
            NoteUnheard("the AI match");
            Note($"KARTU ground hits by size: {string.Join(", ", blasts.Select(pair => $"{pair.Key} x{pair.Value}"))}; most alive {mostAlive}, most drawn {mostDrawn}");
            if (brief) yield break;
            (mostAlive, mostDrawn) = (0, 0);
            // The crowded armies at normal play speed (user 2026-12-22: "melambat ketika udah rame").
            match.SetSpectatorSpeed(1);
            GalanganPathTest.TestLockCamera = true;
            SquadLog.Enabled = false;   // as in normal play
            yield return new WaitForSecondsRealtime(4f);
            match.Overview();
            yield return CostPair("far 1x", match);
            yield return ScreenShot("ai4v4-end.png");
            // Around the icon threshold: big buildings must still show around their icon.
            match.TestFocus(match.TestCrowd().at);
            match.GetComponent<GalanganPathTest>().TestScale(130f);
            yield return new WaitForSecondsRealtime(1f);
            yield return ScreenShot("ai4v4-mid.png");
            Note($"COVER {match.TestCovered()}");
            var crowd = match.TestCrowd();
            // The very frame the camera jumps in: units left unposed out of view must already stand right.
            match.TestFocus(crowd.at);
            match.GetComponent<GalanganPathTest>().TestScale(18f);
            yield return ScreenShot("ai4v4-jump.png");
            match.TestFocus(crowd.at);
            yield return CostPair($"near 1x ({crowd.count} units within 45 m)", match);
            yield return ScreenShot("ai4v4-near.png");
            Note($"KARTU at normal speed: most alive {mostAlive}, most drawn {mostDrawn}");
            // The fight itself, three moments at the default zoom.
            for (int i = 0; i < 6; i++)
            {
                match.TestFocus(match.TestCrowd().at);
                match.GetComponent<GalanganPathTest>().TestScale(i < 3 ? 47f : 28f);
                yield return new WaitForSecondsRealtime(1.1f);
                yield return ScreenShot($"ai4v4-perang-{i}.png");
            }
            combat.TestGroundHit = null;
            GalanganPathTest.TestLockCamera = false;
        }

        // The same battle with the old per-frame cost (all troopers posed, squad log on), then the new one, twice.
        private IEnumerator CostPair(string label, Faction2Match match)
        {
            for (int round = 0; round < 2; round++)
                foreach (bool old in new[] { true, false })
                {
                    Faction2Match.TestGaitAll = old;
                    yield return null; yield return null;
                    yield return FrameCost($"{label} {(old ? "gait ALL" : "gait in view")}, {match.TestCovered()}, {match.TestUnitsPerTeam(8).Sum()} units, view {Camera.main?.orthographicSize:0}");
                }
        }

        // Unity frame time split: main thread, render thread, GPU, and the most expensive profiler markers.
        private IEnumerator FrameCost(string label)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            int startFrame = SquadLog.Frame, frames = 0;
            var frameMs = new List<float>();
            double cpuMain = 0, cpuRender = 0, gpu = 0;
            int timed = 0;
            var timing = new FrameTiming[1];
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < 6)
            {
                yield return null;
                frames++;
                frameMs.Add(Time.unscaledDeltaTime * 1000f);
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, timing) == 0) continue;
                timed++;
                cpuMain += timing[0].cpuMainThreadFrameTime;
                cpuRender += timing[0].cpuRenderThreadFrameTime;
                gpu += timing[0].gpuFrameTime;
            }
            double seconds = clock.Elapsed.TotalSeconds;
            frameMs.Sort();
            timed = Mathf.Max(1, timed);
            Note($"COST {label}: {frames / seconds:0.0} fps at {Screen.width}x{Screen.height}, frame ms median {frameMs[frameMs.Count / 2]:0.0} " +
                 $"p95 {frameMs[(int)(frameMs.Count * .95f)]:0.0} max {frameMs[^1]:0.0}; cpu main {cpuMain / timed:0.0} render {cpuRender / timed:0.0} " +
                 $"gpu {gpu / timed:0.0} ms; Recoil {(SquadLog.Frame - startFrame) / seconds:0.0} frames/s");

            var handles = new List<Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle>();
            Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle.GetAvailable(handles);
            var recorders = new List<(string name, bool time, Unity.Profiling.ProfilerRecorder rec)>();
            var counters = new HashSet<string> { "Draw Calls Count", "SetPass Calls Count", "Batches Count", "Triangles Count",
                "Shadow Casters Count", "Visible Skinned Meshes Count", "GC Allocated In Frame" };
            const Unity.Profiling.ProfilerRecorderOptions options = Unity.Profiling.ProfilerRecorderOptions.Default |
                Unity.Profiling.ProfilerRecorderOptions.CollectOnlyOnCurrentThread;
            foreach (var h in handles)
            {
                var d = Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle.GetDescription(h);
                bool time = d.UnitType == Unity.Profiling.ProfilerMarkerDataUnit.TimeNanoseconds;
                if (time) recorders.Add((d.Name, true, new Unity.Profiling.ProfilerRecorder(h, 60, options)));
                else if (counters.Contains(d.Name)) recorders.Add((d.Name, false, new Unity.Profiling.ProfilerRecorder(h, 60)));
            }
            foreach (var r in recorders) r.rec.Start();
            for (int i = 0; i < 40; i++) yield return null;
            double Mean(Unity.Profiling.ProfilerRecorder r)
            {
                double sum = 0;
                for (int i = 0; i < r.Count; i++) sum += r.GetSample(i).Value;
                return r.Count == 0 ? 0 : sum / r.Count;
            }
            Note($"COST {label} counts: " + string.Join(", ", recorders.Where(r => !r.time).Select(r => $"{r.name} {Mean(r.rec):0}")));
            Note($"COST {label} main-thread ms ({recorders.Count} markers): " + string.Join(", ", recorders.Where(r => r.time)
                .Select(r => (r.name, ms: Mean(r.rec) / 1e6)).Where(r => r.ms < 1000).OrderByDescending(r => r.ms).Where((r, i) => i < 28 || r.name.StartsWith("RTS.")).Select(r => $"{r.name} {r.ms:0.00}")));
            foreach (var r in recorders) r.rec.Dispose();
        }

        private IEnumerator AiTech2Run(RtsInterface ui)
        {
            // Created directly: the menu's UI scheduler does not tick in a batch editor session.
            var match = Faction2Match.Create(false, spectator: true, mapKey: "puncakedit", mapTitle: "Green Peak", factions: "11");
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 300 && !match.Loaded && match.LoadError == null) yield return null;
            Note($"AIT2 loaded={match?.Loaded} error={match?.LoadError}");
            if (match == null || !match.Loaded) yield break;
            yield return new WaitForSecondsRealtime(2f);
            match.SetSpectatorSpeed(8);   // the gadget accepts 1, 4 or 8
            int most = 0, elite = 0, heavyT1 = 0, heavy = 0, td = 0;
            for (int minute = 1; minute <= 7; minute++)
            {
                yield return new WaitForSecondsRealtime(60f);
                string Count(string key) => $"{key} {match.TestIdsAnyTeam(key)}";
                Note($"AIT2 minute {minute}: game {SquadLog.Frame / 30f / 60f:0.0} min; {Count("pabrik_t2_robot")}, {Count("pabrik_t2_robot_f2")}, " +
                     $"{Count("robot_assault_t2_f1")}, {Count("robot_mg_t2_f1")}, {Count("robot_sniper_t2_f1")}, {Count("robot_assault_t2_f2")}, " +
                     $"{Count("elite_raider_f1")}, {Count("elite_anti_tank_f1")}; {Count("pabrik_t2_kendaraan")}, {Count("pabrik_t2_kendaraan_f2")}, " +
                     $"{Count("heavy_tank")}, {Count("heavy_tank_f2")}, {Count("tank_destroyer_t2_f1")}, {Count("tank_mbt_t2_f1")}, {Count("tank_mbt_t2_f2")}");
                // Heavy Tank is Tech 2 since 2026-12-21: none may appear before a Tech 2 vehicle factory stands.
                if (match.TestIdsAnyTeam("pabrik_t2_kendaraan") + match.TestIdsAnyTeam("pabrik_t2_kendaraan_f2") == 0)
                    heavyT1 += match.TestIdsAnyTeam("heavy_tank") + match.TestIdsAnyTeam("heavy_tank_f2");
                heavy = Math.Max(heavy, match.TestIdsAnyTeam("heavy_tank") + match.TestIdsAnyTeam("heavy_tank_f2"));
                td = Math.Max(td, match.TestIdsAnyTeam("tank_destroyer_t2_f1"));
                most = Math.Max(most, match.TestIdsAnyTeam("robot_mg_t2_f1") + match.TestIdsAnyTeam("robot_sniper_t2_f1"));
                elite = Math.Max(elite, match.TestIdsAnyTeam("elite_raider_f1") + match.TestIdsAnyTeam("elite_anti_tank_f1"));
            }
            if (most == 0) Note("ERROR AI built no Gatling Walker or Sniper Mech");
            if (elite == 0) Note("ERROR AI built no Elite squad");
            if (heavyT1 > 0) Note("ERROR Heavy Tank seen before any Tech 2 vehicle factory");
            if (heavy == 0) Note("ERROR AI built no Heavy Tank at Tech 2");
            if (td == 0) Note("ERROR AI built no Heavy Tank Destroyer");
        }

        private IEnumerator AiSquadsRun(RtsInterface ui)
        {
            ui.TestStartSpectator("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 150 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            Note($"AI loaded={match?.Loaded} error={match?.LoadError}");
            if (match == null || !match.Loaded) yield break;
            yield return new WaitForSecondsRealtime(2f);
            match.SetSpectatorSpeed(8);
            for (int minute = 1; minute <= 4; minute++)
            {
                yield return new WaitForSecondsRealtime(60f);
                Note($"AI minute {minute}: frame {SquadLog.Frame} (game {SquadLog.Frame / 30f / 60f:0.0} min), " +
                     $"squads {match.TestIdsAnyTeam("robot_infanteri") + match.TestIdsAnyTeam("robot_roket")}, error {match.LoadError ?? "none"}");
            }
        }

        // Squad walking round a building and turning sharply (user 2026-12-13: "kurang luwes saat regu melewati
        // object ... saat belok udah kaya kendaraan"). The Anti-Armour Squad walks round the Command Core, turns back
        // and passes along its side; Logs/regu.log status lines carry the gait numbers (stall, surge, jerk, inside).
        // Loose walking (user 2026-12-22: "polanya jangan rapih banget ketika jalan, offset nya juga dinamis, samain kaya
        // squad di game company of heroes"): four kinds of squads stand, set off, walk, turn a corner and stop.
        private IEnumerator LooseWalkRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 150 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            Note($"WALK loaded={match?.Loaded} error={match?.LoadError}");
            if (match == null || !match.Loaded) yield break;
            yield return new WaitForSecondsRealtime(2f);
            var world = match.GetComponent<GalanganPathTest>();
            var catalog = match.SandboxCatalog().ToList();
            world.Suspended = true;
            // Flat open ground, in metres from the map corner (the area of the headless test).
            Vector3 At(float x, float z)
            {
                var q = new Vector3(x - world.HalfWidth, 0f, z - match.MapDepth * .5f);
                q.y = world.SurfaceHeight(q);
                return q;
            }
            var spots = new (string Key, float X, float Z)[]
            {
                ("robot_infanteri", 150f, 360f), ("robot_infanteri_f2", 163f, 360f), ("robot_roket", 150f, 347f), ("elite_raider_f1", 163f, 347f),
            };
            foreach (var spot in spots)
            {
                Vector3 at = At(spot.X, spot.Z);
                Pose(world.View, world.SurfaceHeight, at, 30f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.3f);
                match.ArmSpawn(catalog.FirstOrDefault(c => c.Key == spot.Key).Id, 0, 1);
                match.TestClick(at);
                match.TestClick(at, true);
                yield return new WaitForSecondsRealtime(.4f);
            }
            yield return new WaitForSecondsRealtime(4f);
            int[] ids = spots.Select(s => match.TestIds(s.Key).FirstOrDefault()).Where(i => i != 0).ToArray();
            Note($"WALK spawned {ids.Length} of {spots.Length}: {match.TestSquadInfo()}");
            if (ids.Length == 0) yield break;
            Vector3 Middle() => ids.Select(match.TestPosition).Aggregate(Vector3.zero, (a, q) => a + q) / ids.Length;
            void Order(float dx, float dz)
            {
                for (int k = 0; k < ids.Length; k++) match.TestMove(At(spots[k].X + dx, spots[k].Z + dz), new[] { ids[k] });
            }
            IEnumerator Shot(string name)
            {
                Pose(world.View, world.SurfaceHeight, Middle(), 13f, 52f, 0f);
                yield return Capture(world.View, $"jalan-{name}.png");
            }
            yield return Shot("0-diam");
            Order(0f, 75f);
            yield return new WaitForSecondsRealtime(.8f);
            yield return Shot("1-mulai");
            yield return new WaitForSecondsRealtime(3f);
            yield return Shot("2-jalan");
            yield return new WaitForSecondsRealtime(5f);
            yield return Shot("3-jalan");
            Order(60f, 75f);
            yield return new WaitForSecondsRealtime(1.2f);
            yield return Shot("4-belok");
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 40f)
            {
                yield return new WaitForSecondsRealtime(.25f);
                bool all = true;
                for (int k = 0; k < ids.Length; k++)
                    all &= Vector3.Distance(match.TestPosition(ids[k]), At(spots[k].X + 60f, spots[k].Z + 75f)) < 4f;
                if (all) break;
            }
            yield return new WaitForSecondsRealtime(3f);
            yield return Shot("5-tiba");
            Note($"WALK end after {Time.realtimeSinceStartup - start:0.0} s: {match.TestSquadInfo()}");
            // Clicking any trooper picks its own squad, also outside the squad's box.
            int right = 0, wrong = 0;
            foreach (int id in ids)
                foreach (var p in match.TestTroopers(id))
                {
                    if (float.IsNaN(p.x)) continue;
                    var at = new Vector3(p.x, world.SurfaceHeight(p) + 1f, p.z);
                    if (match.TestHitUnit(world.View.WorldToScreenPoint(at), true) == id) right++; else wrong++;
                }
            Note($"WALK clicks on troopers: {right} pick their squad, {wrong} do not");
        }

        private IEnumerator TurnSquadRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 150 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            Note($"TURN loaded={match?.Loaded} error={match?.LoadError}");
            if (match == null || !match.Loaded) yield break;
            yield return new WaitForSecondsRealtime(3f);
            var world = match.GetComponent<GalanganPathTest>();
            var catalog = match.SandboxCatalog().ToList();
            int Def(string key) => catalog.FirstOrDefault(c => c.Key == key).Id;
            int[] cores = match.TestIds("inti_komando");
            if (cores.Length == 0) cores = match.TestIds("inti_komando_f2");
            if (cores.Length == 0) { Note("TURN no Command Core"); yield break; }
            Vector3 core = match.TestPosition(cores[0]);
            Vector2 ScreenOf(Vector3 point)
            {
                var p = world.View.WorldToScreenPoint(point);
                return new Vector2(p.x, p.y);
            }
            var centre = new Vector2(Screen.width * .5f, Screen.height * .45f);
            Pose(world.View, world.SurfaceHeight, core, 30f, 55f, 30f);
            yield return new WaitForSecondsRealtime(.5f);
            match.ArmSpawn(Def("robot_roket"), 0, 1);
            match.Click(ScreenOf(core + new Vector3(-24f, 0f, -24f)), false, false);
            match.Click(centre, true, false);
            yield return new WaitForSecondsRealtime(4f);
            int[] ids = match.TestIds("robot_roket");
            Note($"TURN spawned {ids.Length}: {match.TestSquadInfo()}");
            if (ids.Length == 0) yield break;
            var legs = new (string Name, Vector3 Goal)[]
            {
                ("round the core", core + new Vector3(22f, 0f, 22f)),
                ("sharp turn back", core + new Vector3(24f, 0f, -26f)),
                ("along its side", core + new Vector3(-26f, 0f, 14f)),
            };
            int shot = 0;
            bool insideShot = false;
            foreach (var leg in legs)
            {
                match.TestSelectIds(ids);
                Pose(world.View, world.SurfaceHeight, core, 30f, 55f, 30f);
                yield return new WaitForSecondsRealtime(.3f);
                match.Click(ScreenOf(leg.Goal), true, false);
                float start = Time.realtimeSinceStartup;
                bool captured = false;
                while (Time.realtimeSinceStartup - start < 25f)
                {
                    yield return new WaitForSecondsRealtime(.5f);
                    Vector3 at = match.TestPosition(ids[0]);
                    float left = Vector2.Distance(new Vector2(at.x, at.z), new Vector2(leg.Goal.x, leg.Goal.z));
                    if (!captured && Time.realtimeSinceStartup - start > 3.5f)
                    {
                        captured = true;
                        world.Suspended = true;
                        Pose(world.View, world.SurfaceHeight, at, 14f, 55f, 30f);
                        yield return new WaitForSecondsRealtime(.4f);
                        yield return Capture(world.View, $"belok-{++shot}.png");
                        world.Suspended = false;
                    }
                    if (match.TestSquadInside(ids[0]) && !insideShot)
                    {
                        insideShot = true;
                        world.Suspended = true;
                        Pose(world.View, world.SurfaceHeight, at, 10f, 60f, 30f);
                        yield return new WaitForSecondsRealtime(.4f);
                        yield return Capture(world.View, "belok-dalam.png");
                        world.Suspended = false;
                        Note($"TURN inside a building box: {SquadTroopers.LastInside} at {at}");
                    }
                    if (left < 4f && Time.realtimeSinceStartup - start > 3f) break;
                }
                Note($"TURN leg '{leg.Name}' {Time.realtimeSinceStartup - start:0.0} s: {match.TestSquadInfo()}");
                yield return new WaitForSecondsRealtime(2.5f);
            }
            world.Suspended = true;
            Pose(world.View, world.SurfaceHeight, match.TestPosition(ids[0]), 14f, 55f, 30f);
            yield return new WaitForSecondsRealtime(.4f);
            yield return Capture(world.View, "belok-tiba.png");
        }

        // Squad crossing the trench where troopers were left behind for good in the user's game (2026-12-13, squad
        // 24153 near x -205, z 156): east across it and back. Every trooper must stay with the squad.
        private IEnumerator TrenchSquadRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 150 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            Note($"TRENCH loaded={match?.Loaded} error={match?.LoadError}");
            if (match == null || !match.Loaded) yield break;
            yield return new WaitForSecondsRealtime(3f);
            var world = match.GetComponent<GalanganPathTest>();
            var catalog = match.SandboxCatalog().ToList();
            int Def(string key) => catalog.FirstOrDefault(c => c.Key == key).Id;
            var profile = new System.Text.StringBuilder();
            for (float px = -260f; px <= -140f; px += 6f)
                profile.Append($" {px:0}:{world.SurfaceHeight(new Vector3(px, 0f, 156f)):0.0}");
            Note($"TRENCH ground height along z=156:{profile}");
            Vector2 ScreenOf(Vector3 point)
            {
                var p = world.View.WorldToScreenPoint(point);
                return new Vector2(p.x, p.y);
            }
            var centre = new Vector2(Screen.width * .5f, Screen.height * .45f);
            var start = new Vector3(-252f, 0f, 153f);
            Pose(world.View, world.SurfaceHeight, start, 30f, 55f, 30f);
            yield return new WaitForSecondsRealtime(.5f);
            match.ArmSpawn(Def(SquadKey), 0, 1);
            match.Click(ScreenOf(start), false, false);
            match.Click(centre, true, false);
            yield return new WaitForSecondsRealtime(4f);
            int[] ids = match.TestIds(SquadKey);
            Note($"TRENCH spawned {ids.Length}: {match.TestSquadInfo()}");
            if (ids.Length == 0) yield break;
            var legs = new (string Name, Vector3 Goal)[]
            {
                ("east across", new Vector3(-150f, 0f, 165f)),
                ("back west", new Vector3(-255f, 0f, 150f)),
            };
            int shot = 0;
            foreach (var leg in legs)
            {
                match.TestSelectIds(ids);
                Pose(world.View, world.SurfaceHeight, leg.Goal, 40f, 55f, 30f);
                yield return new WaitForSecondsRealtime(.3f);
                match.Click(ScreenOf(leg.Goal), true, false);
                float begin = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - begin < 50f)
                {
                    yield return new WaitForSecondsRealtime(1f);
                    Vector3 at = match.TestPosition(ids[0]);
                    if (Mathf.Abs(at.x + 205f) < 6f && shot < 2 * (legs.Length) && Time.realtimeSinceStartup - begin > 2f)
                    {
                        world.Suspended = true;
                        Pose(world.View, world.SurfaceHeight, at, 12f, 50f, 30f);
                        yield return new WaitForSecondsRealtime(.4f);
                        yield return Capture(world.View, $"palung-{++shot}.png");
                        world.Suspended = false;
                    }
                    float left = Vector2.Distance(new Vector2(at.x, at.z), new Vector2(leg.Goal.x, leg.Goal.z));
                    if (left < 4f) break;
                }
                yield return new WaitForSecondsRealtime(4f);
                Note($"TRENCH leg '{leg.Name}' {Time.realtimeSinceStartup - begin:0.0} s at {match.TestPosition(ids[0])}: {match.TestSquadInfo()}");
            }
        }

        private IEnumerator SniperRun(RtsInterface ui)
        {
            const string key = "robot_skirmisher_f2";
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 120 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded)
                throw new InvalidOperationException("Sniper test failed to load: " + match?.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var start = new Vector3(-252f, 0f, 153f);
            var goal = start + Vector3.left * 12f;
            Vector2 ScreenOf(Vector3 point)
            {
                point.y = world.SurfaceHeight(point);
                var screen = world.View.WorldToScreenPoint(point);
                return new Vector2(screen.x, screen.y);
            }
            Pose(world.View, world.SurfaceHeight, start, 24f, 55f, 30f);
            yield return new WaitForSecondsRealtime(.5f);
            match.ArmSpawn(match.SandboxCatalog().First(c => c.Key == key).Id, 0, 1);
            match.Click(ScreenOf(start), false, false);
            match.Click(ScreenOf(start), true, false);
            yield return new WaitForSecondsRealtime(2f);
            int id = match.TestIds(key).Single();
            // One walking robot since 2026-12-25 (stage "railf2"), one infantryman before.
            if (match.TestSquad(id) != null) throw new InvalidOperationException("Sniper spawned a squad");
            var spawn = match.TestPosition(id);
            match.TestSelectIds(id);
            match.Click(ScreenOf(goal), true, false);
            yield return new WaitForSecondsRealtime(2.5f);
            var travelled = Vector3.Distance(spawn, match.TestPosition(id));
            if (travelled < 2f) throw new InvalidOperationException("Sniper did not move");
            Note($"SNIPER one unit moved {travelled:0.0} m");
            Pose(world.View, world.SurfaceHeight, match.TestPosition(id), 6f, 48f, 35f);
            yield return new WaitForSecondsRealtime(.5f);
            yield return Capture(world.View, "sniper-f2.png");
        }

        // A fallen trooper's spot stays empty while the squad holds; it closes up once the squad walks (user 2026-12-18).
        private IEnumerator SlotHoldRun(RtsInterface ui)
        {
            const string key = "robot_infanteri";
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 150 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded) throw new InvalidOperationException("SLOT load failed: " + match?.LoadError);
            yield return new WaitForSecondsRealtime(3f);
            var world = match.GetComponent<GalanganPathTest>();
            var centre = new Vector2(Screen.width * .5f, Screen.height * .45f);
            // Well away from the Command Core: its repair zone brings a fallen trooper straight back.
            Physics.Raycast(world.View.ScreenPointToRay(centre), out var ground, 2000f);
            Vector3 spawnAt = (ground.collider != null ? ground.point : world.View.transform.position) + new Vector3(-30f, 0f, -28f);
            var spawnScreen = world.View.WorldToScreenPoint(spawnAt);
            match.ArmSpawn(match.SandboxCatalog().First(c => c.Key == key).Id, 0, 1);
            match.Click(new Vector2(spawnScreen.x, spawnScreen.y), false, false);
            match.Click(centre, true, false);
            yield return new WaitForSecondsRealtime(6f);
            int id = match.TestIds(key).Single();
            var squad = match.GetComponentsInChildren<SquadTroopers>().Single();
            static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
            IEnumerator Close(string name)
            {
                world.Suspended = true;
                Pose(world.View, world.SurfaceHeight, match.TestPosition(id), 7f, 55f, 30f);
                yield return new WaitForSecondsRealtime(.4f);
                yield return Capture(world.View, name);
                world.Suspended = false;
            }
            yield return Close("slot-sebelum.png");
            IEnumerator Watch(float[] result)
            {
                var start = squad.TestPositions();
                for (int step = 0; step < 15; step++)
                {
                    yield return new WaitForSecondsRealtime(.2f);
                    var now = squad.TestPositions();
                    for (int i = 0; i < now.Length; i++)
                        if (!float.IsNaN(now[i].x) && !float.IsNaN(start[i].x))
                            result[0] = Mathf.Max(result[0], Vector3.Distance(Flat(now[i]), Flat(start[i])));
                }
            }
            var calm = new float[1];
            yield return Watch(calm);
            Note($"SLOT holding, nobody hurt: troopers moved at most {calm[0]:0.00} m in 3 s (idle wander)");
            match.TestKillTrooper(id, 1);
            var hit = new float[1];
            yield return Watch(hit);
            Note($"SLOT after a death while holding: survivors moved at most {hit[0]:0.00} m in 3 s ({match.TestSquadInfo()})");
            yield return Close("slot-sesudah.png");
            if (hit[0] > calm[0] + .8f) Note($"ERROR SLOT survivors slid {hit[0]:0.00} m into the gap (idle {calm[0]:0.00} m)");
            var goal = match.TestPosition(id) + new Vector3(-20f, 0f, -6f);
            match.TestSelectIds(id);
            var screen = world.View.WorldToScreenPoint(goal);
            match.Click(new Vector2(screen.x, screen.y), true, false);
            yield return new WaitForSecondsRealtime(9f);
            var after = squad.TestPositions();
            var unit = match.TestPosition(id);
            float far = 0f;
            foreach (var p in after) if (!float.IsNaN(p.x)) far = Mathf.Max(far, Vector3.Distance(Flat(p), Flat(unit)));
            Note($"SLOT after walking: farthest trooper {far:0.0} m from the centre ({match.TestSquadInfo()})");
            yield return Close("slot-jalan.png");
        }

        private IEnumerator MixedSquadRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 150 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            Note($"MIX loaded={match?.Loaded} error={match?.LoadError}");
            if (match == null || !match.Loaded) yield break;
            yield return new WaitForSecondsRealtime(3f);
            var world = match.GetComponent<GalanganPathTest>();
            var catalog = match.SandboxCatalog().ToList();
            int Def(string key) => catalog.FirstOrDefault(c => c.Key == key).Id;
            Note($"MIX in catalog: mixed {Def(SquadKey) != 0}, infantry squad {Def("robot_infanteri") != 0}");
            var centre = new Vector2(Screen.width * .5f, Screen.height * .45f);
            Vector2 ScreenOf(Vector3 point)
            {
                var sp = world.View.WorldToScreenPoint(point);
                return new Vector2(sp.x, sp.y);
            }
            Physics.Raycast(world.View.ScreenPointToRay(centre), out var ground, 2000f);
            Vector3 origin = ground.collider != null ? ground.point : world.View.transform.position;
            match.ArmSpawn(Def(SquadKey), 0, 1);
            match.Click(ScreenOf(origin + new Vector3(-30f, 0f, -28f)), false, false);
            match.Click(centre, true, false);
            yield return new WaitForSecondsRealtime(4f);
            int[] ids = match.TestIds(SquadKey);
            Note($"MIX spawned {ids.Length}: {match.TestSquadInfo()} recoil error: {match.LoadError ?? "none"}");
            if (ids.Length == 0) yield break;
            IEnumerator Close(string name, float scale = 9f, float yaw = 30f)
            {
                world.Suspended = true;
                Pose(world.View, world.SurfaceHeight, match.TestPosition(ids[0]), scale, 50f, yaw);
                yield return new WaitForSecondsRealtime(.4f);
                yield return Capture(world.View, name);
                world.Suspended = false;
            }
            // Fight three enemy Infantry Robots: both weapons must fire.
            match.ArmSpawn(Def("robot_infanteri_f2"), 1, 3);
            Vector3 enemyAt = match.TestPosition(ids[0]) + new Vector3(-17f, 0f, -8f);
            Vector3 screen = world.View.WorldToScreenPoint(enemyAt);
            match.Click(new Vector2(screen.x, screen.y), false, false);
            match.Click(centre, true, false);
            yield return new WaitForSecondsRealtime(3f);
            Note($"MIX fighting: {match.TestSquadInfo()}");
            yield return Close("campur-tembak.png", 9f);
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 20f && match.TestIdsAnyTeam("robot_infanteri_f2") > 0)
                yield return new WaitForSecondsRealtime(.5f);
            Note($"MIX after fight: enemies {match.TestIdsAnyTeam("robot_infanteri_f2")}: {match.TestSquadInfo()}");
            if (match.TestIds(SquadKey).Length == 0) yield break;
            // Both rear rocket troopers fall (slots 3 & 4; slots 0..2 are the front/flank rifle escorts).
            match.TestKillTrooper(ids[0], 3);
            match.TestKillTrooper(ids[0], 4);
            yield return new WaitForSecondsRealtime(2f);
            Note($"MIX rockets down: {match.TestSquadInfo()}");
            yield return Close("campur-gugur.png", 9f);
            // Walk to the Command Core.
            int[] cores = match.TestIds("inti_komando");
            if (cores.Length == 0) cores = match.TestIds("inti_komando_f2");
            Note($"MIX command cores: {cores.Length}");
            if (cores.Length == 0) yield break;
            Vector3 core = match.TestPosition(cores[0]) + new Vector3(8f, 0f, -8f);
            match.TestSelect(SquadKey);
            match.Click(ScreenOf(core), true, false);
            start = Time.realtimeSinceStartup;
            string info = "";
            while (Time.realtimeSinceStartup - start < 60f)
            {
                yield return new WaitForSecondsRealtime(2f);
                info = match.TestSquadInfo();
                Note($"MIX healing ({Time.realtimeSinceStartup - start:0} s): {info}");
                int open = info.IndexOf('['), close = info.IndexOf(']');
                if (open >= 0 && close > open + 5 && info[open + 4] != '0' && info[open + 5] != '0') break;
            }
            Note($"MIX result: {info}");
            yield return Close("campur-kembali.png", 9f);
        }

        // Heavy Infantry Squad F1 in the sandbox: spawn, walk, then fight enemy Infantry Robots; close shots of each.
        private IEnumerator SquadRun(RtsInterface ui, string own = "robot_infanteri", string tag = "")
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 150 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            Note($"REGU loaded={match?.Loaded} error={match?.LoadError}");
            if (match == null || !match.Loaded) yield break;
            yield return new WaitForSecondsRealtime(3f);
            var world = match.GetComponent<GalanganPathTest>();
            var catalog = match.SandboxCatalog().ToList();
            int Def(string key) => catalog.FirstOrDefault(c => c.Key == key).Id;
            Note($"REGU in catalog: {Def(own) != 0}");
            foreach (int n in new[] { 1, 3, 4, 6, 8, 10 })
                Note($"REGU wedge {n}: {string.Join(" ", SquadTroopers.Slots(n).Select(v => $"({v.x:0.0},{v.z:0.0})"))} " +
                     $"area {SquadTroopers.Footprint(n).size}");
            var centre = new Vector2(Screen.width * .5f, Screen.height * .45f);
            // Open ground away from the HQ (the view starts on it).
            Vector2 ScreenOf(Vector3 point)
            {
                var s = world.View.WorldToScreenPoint(point);
                return new Vector2(s.x, s.y);
            }
            var hq = world.View.transform.position + world.View.transform.forward * 30f;
            Physics.Raycast(world.View.ScreenPointToRay(centre), out var ground, 2000f);
            Vector3 origin = ground.collider != null ? ground.point : hq;
            Vector3 spawnAt = origin + new Vector3(-30f, 0f, -28f);
            match.ArmSpawn(Def(own), 0, 1);
            match.Click(ScreenOf(spawnAt), false, false);
            match.Click(centre, true, false);
            yield return new WaitForSecondsRealtime(4f);
            int[] ids = match.TestIds(own);
            Note($"REGU spawned {ids.Length}: {match.TestSquadInfo()}");
            if (ids.Length == 0) yield break;

            IEnumerator Close(string name, float scale = 9f, float yaw = 30f)
            {
                world.Suspended = true;   // holds the camera only; Recoil keeps running
                Pose(world.View, world.SurfaceHeight, match.TestPosition(ids[0]), scale, 50f, yaw);
                yield return new WaitForSecondsRealtime(.4f);
                yield return Capture(world.View, name);
                world.Suspended = false;
            }
            yield return Close(tag + "regu-diam.png");
            match.TestSelect(own);
            var marchGoal = match.TestPosition(ids[0]) + new Vector3(-22f, 0f, -6f);
            if (!match.MoveFacing(ScreenOf(marchGoal), ScreenOf(marchGoal + Vector3.right * 4f)))
                throw new InvalidOperationException("REGU failed to issue a facing order");
            yield return new WaitForSecondsRealtime(2.5f);
            Note($"REGU walking: {match.TestSquadInfo()}");
            yield return Close(tag + "regu-jalan.png", 11f);
            yield return new WaitForSecondsRealtime(1.2f);
            yield return Close(tag + "regu-jalan-2.png", 6f, 80f);
            yield return new WaitForSecondsRealtime(6f);
            // Enemies a little ahead of where the squad stopped.
            match.ArmSpawn(Def("robot_infanteri_f2"), 1, own == "robot_infanteri" ? 4 : 1);
            var squadAt = match.TestPosition(ids[0]);
            Vector3 enemyAt = squadAt + new Vector3(-17f, 0f, -8f);
            Vector3 screen = world.View.WorldToScreenPoint(enemyAt);
            Note($"REGU squad at {squadAt}, enemies at {enemyAt} (screen {screen})");
            match.Click(new Vector2(screen.x, screen.y), false, false);
            match.Click(centre, true, false);
            float fightStart = Time.realtimeSinceStartup;
            yield return new WaitForSecondsRealtime(3.5f);
            Note($"REGU fighting: {match.TestSquadInfo()}");
            yield return Close(tag + "regu-tembak.png", 12f);
            yield return new WaitForSecondsRealtime(.25f);
            yield return Close(tag + "regu-tembak-dekat.png", 5f, 60f);
            while (Time.realtimeSinceStartup - fightStart < 25f && match.TestIdsAnyTeam("robot_infanteri_f2") > 0)
                yield return new WaitForSecondsRealtime(.5f);
            Note($"REGU after fight ({Time.realtimeSinceStartup - fightStart:0} s): enemies {match.TestIdsAnyTeam("robot_infanteri_f2")}, " +
                 $"squads {match.TestIds(own).Length}: {match.TestSquadInfo()}");
            if (match.TestIds(own).Length > 0) yield return Close(tag + "regu-sesudah.png", 10f);
            // Second, bigger wave: troopers must fall one by one (per-trooper health, Tools/recoil_regu.lua).
            if (match.TestIds(own).Length == 0) yield break;
            match.ArmSpawn(Def("robot_infanteri_f2"), 1, own == "robot_infanteri" ? 12 : 2);
            squadAt = match.TestPosition(ids[0]);
            screen = world.View.WorldToScreenPoint(squadAt + new Vector3(-17f, 0f, -8f));
            match.Click(new Vector2(screen.x, screen.y), false, false);
            match.Click(centre, true, false);
            yield return new WaitForSecondsRealtime(1.5f);
            Note($"REGU wave 2 spawned: enemies {match.TestIdsAnyTeam("robot_infanteri_f2")}");
            fightStart = Time.realtimeSinceStartup;
            bool shot = false;
            while (Time.realtimeSinceStartup - fightStart < 40f && match.TestIds(own).Length > 0
                   && match.TestIdsAnyTeam("robot_infanteri_f2") > 0)
            {
                yield return new WaitForSecondsRealtime(2f);
                if (match.TestIds(own).Length == 0) break;
                Note($"REGU wave 2 ({Time.realtimeSinceStartup - fightStart:0} s): enemies {match.TestIdsAnyTeam("robot_infanteri_f2")}: " +
                     match.TestSquadInfo());
                if (!shot && match.TestSquadInfo().Contains("dead")) { shot = true; yield return Close(tag + "regu-gugur.png", 8f, 60f); }
            }
            Note($"REGU wave 2 end: enemies {match.TestIdsAnyTeam("robot_infanteri_f2")}, squads {match.TestIds(own).Length}");
        }

        private IEnumerator SandboxRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 150 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            Note($"SANDBOX loaded={match?.Loaded} error={match?.LoadError} sandbox={match?.Sandbox}");
            if (match == null || !match.Loaded) yield break;
            yield return new WaitForSecondsRealtime(3f);
            var catalog = match.SandboxCatalog().ToList();
            Note($"SANDBOX catalog {catalog.Count}: {string.Join(", ", catalog.Select(c => c.Key))}");
            int Def(string key) => catalog.FirstOrDefault(c => c.Key == key).Id;
            var centre = new Vector2(Screen.width * .5f, Screen.height * .45f);
            match.ArmSpawn(Def("robot_skirmisher_f2"), 0, 2);
            match.Click(centre, false, false);
            match.ArmSpawn(Def("medium_tank_f2"), 1, 1);
            match.Click(centre + new Vector2(Screen.width * .18f, 0f), false, false);
            match.Click(centre, true, false);   // right-click stops spawning
            yield return new WaitForSecondsRealtime(5f);
            var list = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
            match.TestUnits(list);
            Note($"SANDBOX spawned: ours {list.Count(u => u.Key == "robot_skirmisher_f2" && u.Team == 0)} robot_skirmisher_f2, "
                + $"enemy {list.Count(u => u.Key == "medium_tank_f2" && u.Team == 1)} medium_tank_f2, armed {match.SpawnDef}");
            yield return ScreenShot("sandbox-spawn.png", true);
            match.TestSelect("robot_skirmisher_f2");
            match.Click(centre - new Vector2(Screen.width * .2f, Screen.height * .1f), true, false);
            yield return new WaitForSecondsRealtime(3f);
            Note($"SANDBOX walking: {match.TestGaitInfo()}");
            yield return ScreenShot("sandbox-walk.png", true);
            match.TestSelect("robot_skirmisher_f2");
            match.SandboxRemoveSelected();
            match.SandboxClear(1);
            yield return new WaitForSecondsRealtime(3f);
            match.TestUnits(list);
            Note($"SANDBOX after remove: ours {list.Count(u => u.Key == "robot_skirmisher_f2" && u.Team == 0)}, "
                + $"enemy {list.Count(u => u.Team == 1)} units ({string.Join(",", list.Where(u => u.Team == 1).Select(u => u.Key))})");
        }

        private IEnumerator HudRun(RtsInterface ui)
        {
            ui.TestStartMatch("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 150 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            Note($"HUD loaded={match?.Loaded} error={match?.LoadError} after {watch.Elapsed.TotalSeconds:0.0} s");
            if (match == null || !match.Loaded) yield break;
            yield return new WaitForSecondsRealtime(3f);
            var list = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
            match.TestUnits(list);
            Note("HUD own units: " + string.Join(", ", list.Where(u => u.Team == 0).Select(u => u.Key)));
            foreach (var (shot, key) in new[] { ("none", "-"), ("hq", "inti_komando_f2"), ("engineer", "tank_insinyur_f2"), ("all", null) })
            {
                if (key == "-") match.TestSelect("nothing"); else match.TestSelect(key);
                yield return new WaitForSecondsRealtime(1.2f);
                Note($"HUD {shot}: {ui.TestHudLayout()}");
                yield return ScreenShot($"hud-{shot}.png", true);
            }
            // The dot of the Command Core lies where the map card has the start, and a click on it means that place.
            var (drawn, place, meant, start) = ui.TestMinimap(list.First(u => u.Team == 0 && u.Key == "inti_komando_f2").Position);
            Note($"{(Vector2.Distance(drawn, start) < .03f && Vector2.Distance(place, meant) < .003f ? "PASS" : "ERROR")} peta kecil: "
                + $"the Command Core is drawn at {drawn:0.000}, the map card has it at {start:0.000}; a click there means {meant:0.000}, it stands at {place:0.000}");
            string Commands() => match.Hud == null ? "-" : string.Join(" ", match.Hud.Commands.Select(c => $"{c.Id}:{c.State}"));
            // HQ queue from the grid: two Engineer Bots, then Repeat on.
            match.TestSelect("inti_komando_f2");
            yield return new WaitForSecondsRealtime(1f);
            int option = match.Hud?.Builds.Count > 0 ? match.Hud.Builds[0].Def : -1;
            match.BuildOption(option, false, 2);
            match.Command(Faction2Match.CmdRepeat, false);
            yield return new WaitForSecondsRealtime(1.5f);
            Note($"HUD hq queue {string.Join(",", match.Hud.Queue.Select(q => $"{match.DefinitionKey(q.Key)}x{q.Value}"))} activity {match.Hud.ActivityDef}/{match.Hud.ActivityProgress:0.00} cmds {Commands()}");
            yield return ScreenShot("hud-hq-queue.png", true);
            // Engineer: Fire Stance and Move Stance cycle, then Move through the button and a map click.
            match.TestSelect("tank_insinyur_f2");
            yield return new WaitForSecondsRealtime(1f);
            string before = Commands();
            match.Command(Faction2Match.CmdMoveState, false);
            yield return new WaitForSecondsRealtime(1f);
            match.TestSelect("inti_komando_f2");
            yield return new WaitForSecondsRealtime(.5f);
            match.Command(Faction2Match.CmdRepeat, false);
            match.TestSelect("tank_insinyur_f2");
            yield return new WaitForSecondsRealtime(.5f);
            Note($"HUD engineer stance before {before} after {Commands()}");
            var mobile = new List<(int Id, Vector3 Position)>();
            match.TestMobile(mobile);
            var from = mobile.Count > 0 ? mobile[0].Position : Vector3.zero;
            match.Command(Faction2Match.CmdMove, false);
            Note($"HUD armed {match.ArmedCommand}");
            var world = match.GetComponent<GalanganPathTest>();
            var screen = world.View.WorldToScreenPoint(from + new Vector3(-18f, 0f, 10f));
            match.Click(screen, false, false);
            yield return new WaitForSecondsRealtime(6f);
            match.TestMobile(mobile);
            Note($"HUD move button: engineer moved {(mobile.Count > 0 ? Vector3.Distance(from, mobile[0].Position) : -1):0.0} m");
            yield return ScreenShot("hud-after.png", true);
            // Placement silhouette, queued site, factory rally flag.
            match.TestSelect("tank_insinyur_f2");
            yield return new WaitForSecondsRealtime(1f);
            int factory = match.Hud.Builds.Select(b => b.Def).FirstOrDefault(d => match.DefinitionKey(d) == "pabrik_kendaraan_f2");
            match.TestUnits(list);
            var hq = list.First(u => u.Team == 0 && u.Key == "inti_komando_f2").Position;
            Pose(world.View, world.SurfaceHeight, hq, 40f, 55f, 0f);
            world.Suspended = true;
            match.BuildOption(factory, false, 1);
            var site = hq + new Vector3(-26f, 0f, -22f);
            var blocked = hq + new Vector3(22f, 0f, -6f);
            match.TestPointer = world.View.WorldToScreenPoint(site);
            yield return new WaitForSecondsRealtime(1.5f);
            Note($"GHOST shown {match.TestGhostShown}");
            yield return ScreenShot("ghost-place.png", true);
            match.TestPointer = world.View.WorldToScreenPoint(blocked);
            yield return new WaitForSecondsRealtime(1.5f);
            yield return ScreenShot("ghost-blocked.png", true);
            // Iron Extractor: cursor 9 m beside a deposit snaps onto it.
            int extractor = match.Hud.Builds.Select(b => b.Def).FirstOrDefault(d => match.DefinitionKey(d) == "ekstraktor_besi");
            var deposit2 = match.TestDeposits.OrderBy(d => (d - new Vector2(hq.x, hq.z)).sqrMagnitude).First();
            var depositAt = new Vector3(deposit2.x, world.SurfaceHeight(new Vector3(deposit2.x, 0f, deposit2.y)), deposit2.y);
            match.BuildOption(extractor, false, 1);
            match.TestPointer = world.View.WorldToScreenPoint(depositAt + new Vector3(9f, 0f, 0f));
            yield return new WaitForSecondsRealtime(1.5f);
            var snappedAt = match.TestGhostPosition;
            Note($"SNAP extractor ghost {snappedAt} deposit {depositAt} offset {(snappedAt is Vector3 g ? Vector2.Distance(new Vector2(g.x, g.z), deposit2) : -1):0.00} m");
            match.TestPointer = world.View.WorldToScreenPoint(depositAt + new Vector3(16f, 0f, 0f));
            yield return new WaitForSecondsRealtime(1.5f);
            Note($"SNAP 16 m away: ghost {match.TestGhostPosition}");
            match.BuildOption(factory, false, 1);
            match.TestPointer = null;
            match.Click(world.View.WorldToScreenPoint(site), false, false);
            yield return new WaitForSecondsRealtime(1.0f);
            Note($"GHOST queued sites {match.TestSiteGhosts}");
            yield return ScreenShot("ghost-queued.png", true);
            var wait = Stopwatch.StartNew();
            while (wait.Elapsed.TotalSeconds < 120)
            {
                match.TestUnits(list);
                if (list.Any(u => u.Team == 0 && u.Key == "pabrik_kendaraan_f2") && match.Hud != null) break;
                yield return new WaitForSecondsRealtime(1f);
            }
            yield return new WaitForSecondsRealtime(30f);
            match.TestSelect("pabrik_kendaraan_f2");
            yield return new WaitForSecondsRealtime(1f);
            match.Click(world.View.WorldToScreenPoint(site + new Vector3(-6f, 0f, -16f)), true, false);
            yield return new WaitForSecondsRealtime(2f);
            Note($"RALLY rally {match.Hud?.Rally} flag {match.TestRallyShown} after factory wait {wait.Elapsed.TotalSeconds:0} s");
            yield return ScreenShot("rally.png", true);
            if (match.Hud?.Rally is Vector3 r)
            {
                Pose(world.View, world.SurfaceHeight, new Vector3(r.x / 8f - match.MapWidth / 2f, 0f, r.z / 8f - match.MapDepth / 2f), 14f, 50f, 20f);
                yield return new WaitForSecondsRealtime(1f);
                yield return ScreenShot("rally-close.png", true);
            }
        }

        // Every grid command through the HUD path (Command / Hotkey + map click), checked in Recoil's own queue
        // (PATHS) or state (HUD line). Shift queue simulated with Faction2Match.TestShift.
        private IEnumerator OrdersRun(RtsInterface ui)
        {
            ui.TestStartMatch("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 150 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded) { Note("ORDERS FAIL not loaded"); yield break; }
            var world = match.GetComponent<GalanganPathTest>();
            yield return new WaitForSecondsRealtime(2f);
            int passed = 0, failed = 0;
            void Check(string name, bool ok, string detail)
            {
                if (ok) passed++; else failed++;
                Note($"{(ok ? "PASS" : "ERROR")} {name}: {detail}");
            }
            string Q(int id) => string.Join(",", match.TestQueue(id));
            string States() => match.Hud == null ? "-" : string.Join(" ", match.Hud.Commands.Select(c => $"{c.Id}:{c.State}"));
            int engineer = match.TestIds("tank_insinyur_f2")[0], hq = match.TestIds("inti_komando_f2")[0];
            int tower = match.TestIds("menara_pertahanan_f2")[0];
            var home = match.TestPosition(hq);
            var camera = home + new Vector3(0f, 0f, 0f);

            // HQ: a second engineer for the Repair test, Repeat stays off.
            match.TestSelectIds(hq);
            yield return new WaitForSecondsRealtime(1f);
            match.BuildOption(match.Hud.Builds[0].Def, false, 1);

            // 1. Move with Shift: two waypoints queue, the command stays armed.
            match.TestSelectIds(engineer);
            yield return new WaitForSecondsRealtime(1f);
            Faction2Match.TestShift = true;
            match.Hotkey(Faction2Match.CmdMove);
            match.TestClick(home + new Vector3(-20f, 0f, 14f));
            bool stillArmed = match.ArmedCommand == Faction2Match.CmdMove;
            match.TestClick(home + new Vector3(-34f, 0f, -6f));
            Faction2Match.TestShift = false;
            match.Cancel();
            yield return new WaitForSecondsRealtime(.8f);
            Check("Move + Shift queue", Q(engineer) == "10,10" && stillArmed, $"queue {Q(engineer)} armed after 1st {stillArmed} lines {match.TestPathLines}");
            yield return ScreenShot("orders-queue.png", true);

            // 2. Patrol replaces the queue.
            match.Hotkey(Faction2Match.CmdPatrol);
            match.TestClick(home + new Vector3(-10f, 0f, 20f));
            yield return new WaitForSecondsRealtime(.8f);
            Check("Patrol", match.TestQueue(engineer).Contains(15), $"queue {Q(engineer)}");

            // 3. Stop clears it.
            match.Hotkey(Faction2Match.CmdStop);
            yield return new WaitForSecondsRealtime(.8f);
            Check("Stop", Q(engineer) == "", $"queue {Q(engineer)}");

            // 4. Attack Move.
            match.Hotkey(Faction2Match.CmdFight);
            match.TestClick(home + new Vector3(-16f, 0f, -16f));
            yield return new WaitForSecondsRealtime(.8f);
            Check("Attack Move", match.TestQueue(engineer).Contains(16), $"queue {Q(engineer)}");

            // 5. Guard the HQ.
            match.Hotkey(Faction2Match.CmdGuard);
            match.TestClick(home);
            yield return new WaitForSecondsRealtime(.8f);
            Check("Guard", match.TestQueue(engineer).Contains(25), $"queue {Q(engineer)}");

            // 6. Wait holds a move.
            match.Hotkey(Faction2Match.CmdMove);
            match.TestClick(home + new Vector3(-40f, 0f, 30f));
            yield return new WaitForSecondsRealtime(.5f);
            match.Hotkey(Faction2Match.CmdWait);
            yield return new WaitForSecondsRealtime(.5f);
            var held = match.TestPosition(engineer);
            yield return new WaitForSecondsRealtime(3f);
            float drift = Vector3.Distance(held, match.TestPosition(engineer));
            match.Hotkey(Faction2Match.CmdWait);
            yield return new WaitForSecondsRealtime(3f);
            float resumed = Vector3.Distance(held, match.TestPosition(engineer));
            Check("Wait", drift < .5f && resumed > 2f, $"moved {drift:0.0} m while waiting, {resumed:0.0} m after resume");

            // 7. Move Stance and Repeat states.
            string before = States();
            match.Command(Faction2Match.CmdMoveState, false);
            match.Command(Faction2Match.CmdRepeat, false);
            yield return new WaitForSecondsRealtime(1f);
            Check("Move Stance + Repeat", before != States(), $"{before} -> {States()}");
            match.Command(Faction2Match.CmdRepeat, false);

            // 8. Build an extractor with the snap, then Repair (assist) it with the second engineer.
            match.Hotkey(Faction2Match.CmdStop);
            int extractor = match.Hud.Builds.Select(b => b.Def).First(d => match.DefinitionKey(d) == "ekstraktor_besi");
            var deposit = match.TestDeposits.OrderBy(d => (d - new Vector2(home.x, home.z)).sqrMagnitude).First();
            var depositAt = new Vector3(deposit.x, 0f, deposit.y);
            match.BuildOption(extractor, false, 1);
            match.TestClick(depositAt + new Vector3(5f, 0f, 3f));
            var wait = Stopwatch.StartNew();
            while (wait.Elapsed.TotalSeconds < 60 && (match.TestIds("ekstraktor_besi").Length == 0 || match.TestIds("tank_insinyur_f2").Length < 2))
                yield return new WaitForSecondsRealtime(.5f);
            int site = match.TestIds("ekstraktor_besi").FirstOrDefault();
            int helper = match.TestIds("tank_insinyur_f2").FirstOrDefault(id => id != engineer);
            Check("Build extractor", site != 0, $"extractor {site} build {match.TestBuild(site):0.00} after {wait.Elapsed.TotalSeconds:0} s");
            if (site != 0 && helper != 0)
            {
                match.TestSelectIds(helper);
                yield return new WaitForSecondsRealtime(1f);
                match.Hotkey(Faction2Match.CmdRepair);
                match.TestClick(match.TestPosition(site));
                yield return new WaitForSecondsRealtime(.8f);
                Check("Repair (assist build)", Q(helper).StartsWith("40") || match.TestBuild(site) >= .999f, $"queue {Q(helper)} build {match.TestBuild(site):0.00}");
            }
            else Check("Repair (assist build)", false, $"no site {site} or helper {helper}");
            wait.Restart();
            while (wait.Elapsed.TotalSeconds < 60 && site != 0 && match.TestBuild(site) < .999f) yield return new WaitForSecondsRealtime(.5f);

            // 9. Power on the finished extractor.
            if (site != 0)
            {
                match.TestSelectIds(site);
                yield return new WaitForSecondsRealtime(1f);
                before = States();
                match.Command(Faction2Match.CmdOnOff, false);
                yield return new WaitForSecondsRealtime(1f);
                Check("Power", before != States() && before.Contains("85:"), $"{before} -> {States()}");
                match.Command(Faction2Match.CmdOnOff, false);
            }

            // 10. Tower: Fire Stance and Attack (ground).
            match.TestSelectIds(tower);
            yield return new WaitForSecondsRealtime(1f);
            before = States();
            match.Command(Faction2Match.CmdFireState, false);
            yield return new WaitForSecondsRealtime(1f);
            Check("Fire Stance", before != States(), $"{before} -> {States()}");
            match.Command(Faction2Match.CmdFireState, true);
            match.Hotkey(Faction2Match.CmdAttack);
            match.TestClick(match.TestPosition(tower) + new Vector3(12f, 0f, 8f));
            yield return new WaitForSecondsRealtime(.8f);
            Check("Attack", Q(tower).StartsWith("20"), $"queue {Q(tower)}");

            // 11. No reclaim (user 2026-12-19): the hotkey arms nothing and the engineer has no reclaim command.
            match.TestSelectIds(engineer);
            yield return new WaitForSecondsRealtime(1f);
            match.Hotkey(Faction2Match.CmdReclaim);
            bool reclaimArmed = match.ArmedCommand == Faction2Match.CmdReclaim;
            yield return new WaitForSecondsRealtime(.3f);
            Check("No reclaim", !reclaimArmed && !Q(engineer).Contains("90"), $"armed {reclaimArmed} queue {Q(engineer)}");
            Note($"ORDERS DONE {passed} pass, {failed} fail");
        }

        private IEnumerator ScreenShot(string name, bool full = false)
        {
            yield return new WaitForEndOfFrame();
            var shot = ScreenCapture.CaptureScreenshotAsTexture();
            var scaled = full ? shot : Downscale(shot, ShotWidth);
            File.WriteAllBytes(Path.Combine(Folder, name), scaled.EncodeToPNG());
            Destroy(shot);
            if (scaled != shot) Destroy(scaled);
            Note($"SHOT {name} {shot.width}x{shot.height}");
        }

        // Wheel zoom of the game camera: does it glide every frame, and how far / close does it look?
        private IEnumerator ZoomRun()
        {
            var map = GalanganPathTest.Create("puncakedit", "Green Peak", terrainOnly: true);
            yield return null;
            yield return null;
            var camera = map.View;
            yield return Capture(camera, "zoom-overview.png");
            var centre = new Vector2(camera.pixelWidth * .6f, camera.pixelHeight * .45f);
            map.GroundPoint(centre, out var anchor);
            foreach (var (name, goal) in new[] { ("mid", 60f), ("close", 4.5f), ("out", 200f) })
            {
                map.TestZoom(goal, centre);
                var scales = new List<float> { camera.orthographicSize };
                var heights = new List<float> { camera.transform.position.y };
                var watch = Stopwatch.StartNew();
                while (watch.Elapsed.TotalSeconds < 1.2)
                {
                    yield return null;
                    scales.Add(camera.orthographicSize);
                    heights.Add(camera.transform.position.y);
                }
                // Per-frame zoom steps in log space: smooth = no frame stands still before arriving, no spikes.
                int settle = scales.FindIndex(s => Mathf.Abs(s / goal - 1f) < .01f);
                float biggest = 0f;
                int still = 0;
                for (int i = 2; i < scales.Count && (settle < 0 || i <= settle); i++)
                {
                    float step = Mathf.Abs(Mathf.Log(scales[i] / scales[i - 1]));
                    biggest = Mathf.Max(biggest, step);
                    if (step < 1e-5f) still++;
                }
                float drift = map.GroundPoint(centre, out var under) && goal < 100f ? Vector2.Distance(
                    new Vector2(under.x, under.z), new Vector2(anchor.x, anchor.z)) : -1f;
                Note($"ZOOM {name}: {scales[0]:0.0} -> {camera.orthographicSize:0.0} in {(settle < 0 ? -1 : settle)} frames " +
                     $"({scales.Count - 1} frames / 1.2 s), largest step {biggest * 100f:0.0}%, still frames {still}, " +
                     $"camera y {heights[0]:0.0} -> {heights[^1]:0.0}, pitch {camera.transform.eulerAngles.x:0.0}, " +
                     $"cursor drift {drift:0.00} m");
                yield return Capture(camera, $"zoom-{name}.png");
            }
            map.gameObject.SetActive(false);
            Destroy(map.gameObject);
            yield return new WaitForSecondsRealtime(.5f);
        }

        // Faction II match on Puncak with Recoil: selection ring and move-order feedback (ping + dashed arrow).
        private IEnumerator MatchRun()
        {
            Faction2Match match;
            try { match = Faction2Match.Create(false, mapKey: "puncak", mapTitle: "Puncak Hijau"); }
            catch (Exception exception) { Note($"FAIL match: {exception.Message}"); yield break; }
            var world = match.GetComponent<GalanganPathTest>();
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 150)
            {
                match.SelectArmy();
                if (match.SelectionText != "Select a unit or building") break;
                yield return new WaitForSecondsRealtime(.5f);
            }
            Note($"MATCH status '{match.Status}' after {watch.Elapsed.TotalSeconds:0} s, selection '{match.SelectionText}'");
            yield return new WaitForSecondsRealtime(1f);
            yield return Capture(world.View, "match-selected.png");
            match.PointerOverWorld = true;
            var view = world.View;
            match.Click(new Vector2(view.pixelWidth * .7f, view.pixelHeight * .62f), true, false);
            yield return new WaitForSecondsRealtime(.15f);
            yield return Capture(world.View, "match-order-ping.png");
            yield return new WaitForSecondsRealtime(.8f);
            yield return Capture(world.View, "match-order-arrow.png");
            Note($"MATCH after order: '{match.Status}'");
            // Weapon ranges of everything we own, and the fog of war from further out.
            match.TestSelectAll();
            yield return new WaitForSecondsRealtime(1.5f);
            Note($"MATCH ranges/fog: {match.TestReport()}");
            yield return Capture(world.View, "match-ranges.png");
            world.Suspended = true;   // stops the RTS camera from overriding the pose (no game pause here)
            Pose(world.View, world.SurfaceHeight, Vector3.zero, 470f, 60f, 0f);
            yield return new WaitForSecondsRealtime(.5f);
            yield return Capture(world.View, "match-fog.png");
            match.gameObject.SetActive(false);
            Destroy(match.gameObject);
            yield return new WaitForSecondsRealtime(1f);
        }

        // Live Play Mode check for gentle GPU-instanced tree wind sway on both FloraRenderer (puncakedit) and PuncakFlora (puncak).
        private IEnumerator TreeWindRun()
        {
            var shader = Resources.Load<Shader>(MapKit.Folder + "FloraWind");
            Note($"WIND shader loaded={shader != null} supported={shader != null && shader.isSupported} name={(shader != null ? shader.name : "null")}");
            if (shader == null || !shader.isSupported)
            {
                errors.Add("FloraWind shader missing or unsupported");
                yield break;
            }
            var maps = new[] { ("puncakedit", "Green Peak"), ("puncak", "Puncak Hijau") };
            foreach (var (key, title) in maps)
            {
                GalanganPathTest map = null;
                try { map = GalanganPathTest.Create(key, title, terrainOnly: true); }
                catch (Exception exception) { Note($"FAIL {key} create: {exception.Message}"); continue; }
                map.Suspended = true;
                yield return null;
                yield return null;
                var camera = map.View;
                foreach (var (tag, focus, size, pitch, yaw) in new[]
                {
                    ("close", new Vector3(-272f, 0f, 88f), 26f, 36f, 15f),
                    ("mid", new Vector3(-300f, 0f, 40f), 85f, 52f, 0f),
                })
                {
                    Pose(camera, map.SurfaceHeight, focus, size, pitch, yaw);
                    yield return null;
                    yield return null;
                    Color32[] frameA = null, frameB = null;
                    float tA = Time.time;
                    yield return CaptureWithPixels(camera, $"angin-{key}-{tag}-a.png", p => frameA = p);
                    yield return new WaitForSeconds(2.2f);
                    float tB = Time.time;
                    yield return CaptureWithPixels(camera, $"angin-{key}-{tag}-b.png", p => frameB = p);
                    if (frameA != null && frameB != null && frameA.Length == frameB.Length)
                    {
                        int changed = 0, maxDelta = 0;
                        var diff = new Color32[frameA.Length];
                        for (int i = 0; i < frameA.Length; i++)
                        {
                            int dr = Mathf.Abs(frameA[i].r - frameB[i].r);
                            int dg = Mathf.Abs(frameA[i].g - frameB[i].g);
                            int db = Mathf.Abs(frameA[i].b - frameB[i].b);
                            int d = Mathf.Max(dr, Mathf.Max(dg, db));
                            if (d > maxDelta) maxDelta = d;
                            if (d >= 12) changed++;
                            byte bgR = (byte)(frameA[i].r * 4 / 10);
                            byte bgG = (byte)(frameA[i].g * 4 / 10);
                            byte bgB = (byte)(frameA[i].b * 4 / 10);
                            byte glow = (byte)Mathf.Min(255, d * 5);
                            diff[i] = d >= 10
                                ? new Color32((byte)Mathf.Min(255, bgR + glow / 3), (byte)Mathf.Min(255, bgG + glow), (byte)Mathf.Min(255, bgB + glow), 255)
                                : new Color32(bgR, bgG, bgB, 255);
                        }
                        float pct = 100f * changed / frameA.Length;
                        Note($"WIND {key}/{tag} dt={tB - tA:0.00}s changed={changed} ({pct:0.00}%) maxDelta={maxDelta}");
                        var diffTex = new Texture2D(ShotWidth, ShotHeight, TextureFormat.RGB24, false);
                        diffTex.SetPixels32(diff);
                        diffTex.Apply();
                        File.WriteAllBytes(Path.Combine(Folder, $"angin-{key}-{tag}-diff.png"), diffTex.EncodeToPNG());
                        Destroy(diffTex);
                    }
                }
                if (key == "puncakedit")
                {
                    Pose(camera, map.SurfaceHeight, new Vector3(-300f, 0f, 40f), 120f, 50f, 0f);
                    yield return Benchmark(camera, fps => Note($"FPS {key} wind mid 1080p {fps:0.0}"));
                }
                map.gameObject.SetActive(false);
                Destroy(map.gameObject);
                yield return null;
            }
        }

        private IEnumerator CaptureWithPixels(Camera camera, string name, Action<Color32[]> onPixels)
        {
            var previous = camera.targetTexture;
            float aspect = camera.aspect;
            var target = new RenderTexture(ShotWidth, ShotHeight, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            target.Create();
            camera.targetTexture = target;
            camera.aspect = ShotWidth / (float)ShotHeight;
            yield return null;
            if (!Application.isBatchMode) yield return new WaitForEndOfFrame();
            var active = RenderTexture.active;
            RenderTexture.active = target;
            var image = new Texture2D(ShotWidth, ShotHeight, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, ShotWidth, ShotHeight), 0, 0);
            RenderTexture.active = active;
            onPixels?.Invoke(image.GetPixels32());
            File.WriteAllBytes(Path.Combine(Folder, name), image.EncodeToPNG());
            Note($"SHOT {name}");
            Destroy(image);
            camera.targetTexture = previous;
            camera.aspect = aspect;
            target.Release();
            Destroy(target);
        }

        private IEnumerator GameViews()
        {
            // "map": shoot only that map (e.g. a colour calibration map made with Tools/map_mcp.py).
            var maps = string.IsNullOrEmpty(request.map)
                ? new[] { ("puncak", "Puncak Hijau"), ("puncakedit", "Green Peak") }
                : new[] { (request.map, request.map) };
            foreach (var (key, title) in maps)
            {
                GalanganPathTest map = null;
                var watch = Stopwatch.StartNew();
                try { map = GalanganPathTest.Create(key, title, terrainOnly: true); }
                catch (Exception exception) { Note($"FAIL {key} create: {exception.Message}"); continue; }
                map.Suspended = true;
                Note($"MAP {key} created in {watch.ElapsedMilliseconds} ms");
                yield return null;
                yield return null;
                var camera = map.View;
                bool custom = !string.IsNullOrEmpty(request.map);
                foreach (var (name, focus, size, pitch, yaw) in new[]
                {
                    ("overview", Vector3.zero, 445f, 55f, 0f),
                    ("mid", custom ? new Vector3(-95f, 0f, 0f) : new Vector3(-300f, 0f, 40f), 120f, 50f, 0f),
                    ("close", custom ? new Vector3(-95f, 0f, 0f) : new Vector3(-384f, 0f, -60f), 42f, 46f, 20f),
                })
                {
                    Pose(camera, map.SurfaceHeight, focus, size, pitch, yaw);
                    yield return null;
                    yield return null;
                    yield return Capture(camera, $"game-{key}-{name}.png");
                }
                Pose(camera, map.SurfaceHeight, new Vector3(-300f, 0f, 40f), 120f, 50f, 0f);
                yield return Benchmark(camera, fps => Note($"FPS {key} mid 1080p {fps:0.0}"));
                map.gameObject.SetActive(false);
                Destroy(map.gameObject);
                yield return null;
            }
        }

        // ---------------------------------------------------------------- daylight candidates

        // Looks compared by the "look" stage: the old default and the current one.
        internal static Daylight[] Candidates() => new[] { Daylight.Clean, Daylight.Sanctuary };

        // Why is the editor terrain darker than expected? Same pose, original vs editor map, shadows on/off.
        private IEnumerator Diagnose()
        {
            var look = Daylight.Sanctuary;
            foreach (var key in new[] { "puncak", "puncakedit" })
            {
                var map = GalanganPathTest.Create(key, key, terrainOnly: true);
                map.Suspended = true;
                yield return null;
                var camera = map.View;
                var graphics = camera.GetComponent<RtsGraphics>();
                graphics.Apply(look);
                var sun = RenderSettings.sun;
                if (sun == null)
                    foreach (var light in FindObjectsByType<Light>())
                        if (light.type == LightType.Directional) { sun = light; break; }
                var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                Pose(camera, map.SurfaceHeight, new Vector3(-300f, 0f, 40f), 120f, 50f, 0f);
                yield return null;
                yield return null;
                Note($"DIAG {key} sun={(sun != null ? sun.name : "none")} on={sun?.isActiveAndEnabled} i={sun?.intensity} " +
                     $"shadows={sun?.shadows} mask={sun?.cullingMask} layers={sun?.renderingLayerMask} " +
                     $"dist={pipeline?.shadowDistance} casc={pipeline?.shadowCascadeCount} cam={camera.name} " +
                     $"far={camera.farClipPlane} near={camera.nearClipPlane} ortho={camera.orthographic}");
                yield return Capture(camera, $"diag-{key}-shadow.png");
                if (sun != null)
                {
                    sun.shadows = LightShadows.None;
                    yield return null;
                    yield return Capture(camera, $"diag-{key}-noshadow.png");
                    sun.shadows = LightShadows.Soft;
                    sun.intensity = 0f;
                    yield return null;
                    yield return Capture(camera, $"diag-{key}-nosun.png");
                    sun.intensity = look.SunIntensity;
                }
                RtsGraphics.Look = Daylight.Sanctuary;
                map.gameObject.SetActive(false);
                Destroy(map.gameObject);
                yield return null;
            }
        }

        private IEnumerator Looks()
        {
            var map = GalanganPathTest.Create("puncakedit", "Green Peak", terrainOnly: true);
            map.Suspended = true;
            yield return null;
            var camera = map.View;
            var graphics = camera.GetComponent<RtsGraphics>();
            foreach (var look in Candidates())
            {
                graphics.Apply(look);
                foreach (var (name, focus, size, pitch, yaw) in new[]
                {
                    ("mid", new Vector3(-300f, 0f, 40f), 120f, 50f, 0f),
                    ("close", new Vector3(-384f, 0f, 200f), 45f, 46f, 20f),
                    ("wide", new Vector3(-120f, 0f, 0f), 260f, 38f, 30f),
                })
                {
                    Pose(camera, map.SurfaceHeight, focus, size, pitch, yaw);
                    yield return null;
                    yield return null;
                    yield return Capture(camera, $"look-{look.Name}-{name}.png");
                }
            }
            RtsGraphics.Look = Daylight.Sanctuary;
            map.gameObject.SetActive(false);
            Destroy(map.gameObject);
            yield return null;
        }

        // ---------------------------------------------------------------- editor

        private IEnumerator EditorRun()
        {
            MapEditor editor = null;
            string closedWith = "none";
            editor = MapEditor.Open(key => closedWith = key ?? "menu");
            yield return null;
            yield return null;
            Note($"EDITOR opened: {editor.Status}");

            var watch = Stopwatch.StartNew();
            editor.TestLoad("puncakedit");
            Note($"EDITOR load puncakedit {watch.ElapsedMilliseconds} ms: {editor.Status}");
            yield return null;
            editor.TestLook(new Vector3(-330f, 0f, 60f), 140f, 55f, 0f);
            yield return null;
            yield return null;
            yield return Shot("editor-puncakedit.png");
            watch.Restart();
            editor.TestStroke(1, 3, new Vector2(-330f, 60f), 1f, 18f);
            Note($"EDITOR paint 18 m on 1024 map, 30 steps: {watch.ElapsedMilliseconds} ms");
            editor.TestUndo();

            // A fresh 512 m map exercising every tool with 180 degree symmetry.
            editor.TestNew(512);
            var map = editor.Document;
            watch.Restart();
            editor.TestStroke(0, 0, new Vector2(0f, 0f), 2.5f, 70f, 1f);          // hill in the middle
            editor.TestStroke(0, 0, new Vector2(-120f, 140f), 2f, 40f, 1f);      // side hill (+ twin)
            editor.TestStroke(0, 5, new Vector2(-60f, 40f), 2f, 50f, 1f);        // roughen
            editor.TestStroke(0, 2, new Vector2(0f, 0f), 1f, 60f, 1f);           // smooth the top
            editor.TestStroke(0, 3, new Vector2(-180f, -40f), 2f, 45f, 1f);      // flatten the west base
            Note($"EDITOR height strokes {watch.ElapsedMilliseconds} ms, peak {map.HeightAt(0f, 0f):0.0} m, " +
                 $"symmetric {Mathf.Abs(map.HeightAt(-120f, 140f) - map.HeightAt(120f, -140f)) < .01f}");
            watch.Restart();
            for (int i = 0; i < 9; i++)
                editor.TestStroke(1, 3, new Vector2(-200f + i * 22f, -40f + i * 4f), .5f, 6f, 1.5f);   // dirt road
            editor.TestStroke(1, 4, new Vector2(-40f, -170f), 1f, 30f, 1.5f);  // sand
            editor.TestStroke(1, 2, new Vector2(-120f, 140f), 1f, 45f, 1f);    // dry grass on the hill
            editor.TestStroke(1, 7, new Vector2(80f, 170f), 1f, 50f, 1.5f);    // forest floor
            Note($"EDITOR paint strokes {watch.ElapsedMilliseconds} ms, road weight {map.Weight(3, -112f, -20f):0.00}, " +
                 $"mirrored {map.Weight(3, 112f, 20f):0.00}");
            editor.TestStroke(3, 0, new Vector2(-180f, -40f), .1f, 10f);       // start 1 (+ start 2)
            editor.TestStroke(3, 2, new Vector2(-180f, 120f), .1f, 10f);       // start 3 (+ start 4)
            foreach (var p in new[] { new Vector2(-150f, -80f), new Vector2(-210f, -10f), new Vector2(-150f, 0f),
                         new Vector2(-60f, 150f), new Vector2(-20f, -60f) })
                editor.TestStroke(4, 0, p, .1f, 10f);
            watch.Restart();
            editor.TestStroke(2, 1, new Vector2(80f, 170f), 2f, 50f, .5f);      // forest
            editor.TestStroke(2, 1, new Vector2(-40f, 60f), 1.5f, 35f, .5f);
            editor.TestStroke(2, 2, new Vector2(10f, 10f), 1f, 40f, .5f);       // rocks on the hill
            Note($"EDITOR flora strokes {watch.ElapsedMilliseconds} ms, {map.Flora.Count} instances");
            int before = map.Flora.Count;
            editor.TestStroke(2, -1, new Vector2(80f, 170f), .3f, 15f);         // erase a gap
            Note($"EDITOR erase removed {before - map.Flora.Count}, undo steps {editor.UndoCount}");
            editor.TestUndo();
            Note($"EDITOR undo restored flora: {map.Flora.Count == before}");
            Note($"EDITOR starts {map.StartCount}, deposits {map.Iron.Count}");
            editor.TestValidate();
            foreach (var issue in editor.Issues) Note($"  ISSUE {(issue.Error ? "error" : "warn")} {issue.Text}");
            Note($"EDITOR validate: {editor.Status}");

            editor.TestLook(Vector3.zero, 290f, 55f, 0f);
            yield return null;
            yield return null;
            yield return Shot("editor-new-overview.png");
            editor.TestLook(new Vector3(-150f, 0f, -40f), 80f, 48f, 25f);
            yield return null;
            yield return null;
            yield return Shot("editor-new-close.png");

            watch.Restart();
            editor.TestSave("ujieditor", "Uji Editor");
            Note($"EDITOR save {watch.ElapsedMilliseconds} ms: {editor.Status}");
            int flora = map.Flora.Count, iron = map.Iron.Count;
            float peak = map.HeightAt(0f, 0f);
            editor.TestLoad("ujieditor");
            var loaded = editor.Document;
            Note($"EDITOR reload flora {loaded.Flora.Count}/{flora} iron {loaded.Iron.Count}/{iron} " +
                 $"peak {loaded.HeightAt(0f, 0f):0.00}/{peak:0.00} road {loaded.Weight(3, -112f, -20f):0.00}");
            Destroy(editor.gameObject);
            yield return null;

            // The saved map as the game draws it (Resources after AssetDatabase.Refresh).
            GalanganPathTest game = null;
            try { game = GalanganPathTest.Create("ujieditor", "Uji Editor", terrainOnly: true); }
            catch (Exception exception) { Note($"FAIL ujieditor in game: {exception.Message}"); }
            if (game != null)
            {
                game.Suspended = true;
                yield return null;
                yield return null;
                Pose(game.View, game.SurfaceHeight, Vector3.zero, 290f, 55f, 0f);
                yield return null;
                yield return Capture(game.View, "game-ujieditor-overview.png");
                Pose(game.View, game.SurfaceHeight, new Vector3(-150f, 0f, -40f), 80f, 48f, 25f);
                yield return null;
                yield return Capture(game.View, "game-ujieditor-close.png");
                Note($"GAME ujieditor editor terrain: {game.GetComponent<FloraRenderer>() != null}");
                Destroy(game.gameObject);
            }
            Note($"EDITOR closed with {closedWith}");
        }

        // Full game view including the IMGUI panel.
        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            var scaled = Downscale(texture, ShotWidth);
            File.WriteAllBytes(Path.Combine(Folder, name), scaled.EncodeToPNG());
            Note($"SHOT {name} (screen {texture.width}x{texture.height})");
            Destroy(texture);
            Destroy(scaled);
        }

        private static Texture2D Downscale(Texture2D source, int width)
        {
            int height = Mathf.Max(1, Mathf.RoundToInt(width * source.height / (float)source.width));
            // Linear: the screenshot holds sRGB bytes already; an sRGB target would encode them twice.
            var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            Graphics.Blit(source, target);
            var previous = RenderTexture.active;
            RenderTexture.active = target;
            var result = new Texture2D(width, height, TextureFormat.RGB24, false);
            result.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            result.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            return result;
        }

        private static void Pose(Camera camera, Func<Vector3, float> height, Vector3 target, float scale, float pitch, float yaw)
        {
            target.y = height(target);
            var rotation = Quaternion.Euler(pitch, yaw, 0f);
            float distance = camera.orthographic
                ? Mathf.Max(11f, scale * Mathf.Max(1.95f, 1.1f / Mathf.Sin(pitch * Mathf.Deg2Rad)))
                : scale / Mathf.Tan(camera.fieldOfView * .5f * Mathf.Deg2Rad);
            camera.orthographicSize = scale;
            if (!camera.orthographic) camera.farClipPlane = Mathf.Max(camera.farClipPlane, distance + 2000f);
            camera.transform.SetPositionAndRotation(target - rotation * Vector3.forward * distance, rotation);
        }

        // Through the camera's normal frame, so instanced flora and post-processing are included.
        private IEnumerator Capture(Camera camera, string name, int width = ShotWidth, int height = ShotHeight)
        {
            var previous = camera.targetTexture;
            float aspect = camera.aspect;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            target.Create();
            camera.targetTexture = target;
            camera.aspect = width / (float)height;
            yield return null;
            // Batch mode never resumes WaitForEndOfFrame. The camera already rendered to target.
            if (!Application.isBatchMode) yield return new WaitForEndOfFrame();
            var active = RenderTexture.active;
            RenderTexture.active = target;
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            RenderTexture.active = active;
            File.WriteAllBytes(Path.Combine(Folder, name), image.EncodeToPNG());
            Note($"SHOT {name}");
            Destroy(image);
            camera.targetTexture = previous;
            camera.aspect = aspect;
            target.Release();
            Destroy(target);
        }

        private static IEnumerator Benchmark(Camera camera, Action<double> done)
        {
            var previous = camera.targetTexture;
            float aspect = camera.aspect;
            var target = new RenderTexture(1920, 1080, 24, RenderTextureFormat.DefaultHDR) { antiAliasing = 4 };
            target.Create();
            camera.targetTexture = target;
            camera.aspect = 1920f / 1080f;
            for (int i = 0; i < 15; i++) yield return null;
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 60; i++) yield return null;
            done(60 / watch.Elapsed.TotalSeconds);
            camera.targetTexture = previous;
            camera.aspect = aspect;
            target.Release();
            Destroy(target);
        }
    }
}
#endif
