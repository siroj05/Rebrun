using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace Rts.Ui
{
    internal sealed class GalanganPathTest : MonoBehaviour
    {
        private const string Assets = "PathTest/";
        private const int SampleRate = 30;
        // cameraScale = half the view height at the focus, in metres. The camera is a real perspective
        // camera that dollies in and out: its distance is cameraScale / tan(FieldOfView / 2).
        private const float MinCameraScale = 4.5f;
        private const float FieldOfView = 30f;
        // Zooming in close tilts the view down towards the horizon by up to this much.
        private const float ZoomTilt = 22f;
        private const float MinCameraPitch = 16f;
        private const float MaxCameraPitch = 85f;
        // Wheel contact centers from the RiotTankF2 test mesh, in meters from its origin.
        private const float HalfWheelGauge = 1.464f;
        private const float AxleSpacing = 1.613f;
        private static readonly float[] WheelAxles = { -1.885f, -.272f, 1.341f };

        [Serializable] private sealed class Recording { public float[] terrain; public Route[] cases; public Gate gate; }
        [Serializable] private sealed class TerrainData { public int width, depth, grid; public bool scannedSurface; public float[] heights; }
        [Serializable] private sealed class Gate { public float x, y, width, depth; }
        [Serializable] private sealed class Route
        {
            public bool closed;
            public Track[] tracks;
            public float duration, minGap, brakeStart, brakeEnd;
        }
        [Serializable] private sealed class Track { public Sample[] samples; }
        [Serializable] private sealed class Sample { public float x, y, time, heading; }

        private readonly List<UnityEngine.Object> assets = new();
        private Camera matchCamera;
        private Recording recording;
        private string mapKey;
        private TerrainData terrainData;
        private int heightColumns, heightRows;
        // Level ground under buildings. Editor maps only: the older maps come with ready-made terrain meshes.
        private BuildingGround ground;
        private MapTerrainChunks groundChunks;
        private FloraRenderer kitFlora;
        private Battlefield battlefield;
        private readonly List<(BuildingGround.Area Area, bool Still)> groundChanges = new();
        private readonly List<(Transform Place, Mesh Mesh, Vector3[] Flat)> draped = new();
        private float halfWidth, halfDepth;
        private GameObject gate, vehicleModel;
        private GameObject ironDepositSource;
        private Transform[] vehicles;
        private Transform[] moveMarkers;
        private LineRenderer[] slotOutlines;
        private float[] slotShownAt;
        private bool[] attackingSlots;
        private readonly List<int> orderedTanks = new();
        private LineRenderer orderBearing, orderTip;
        private float bearingAt;
        private Transform ping;
        private LineRenderer pingRing, pingCore;
        private float pingAt = -10f;
        private Texture2D cursorNormal, cursorMove, cursorFight;
        private int cursorShown = -1;
        private GameObject[] selectionRings;
        private bool[] selected;
        private Vector3[] livePositions;
        private float[] liveHeadings;
        private Transform[] enemies;
        private Vector3[] enemyPositions;
        private float[] enemyHeadings;
        private (float Current, float Max)[] playerHealth, enemyHealth;
        private Material battleLines;
        private readonly List<LineRenderer> shellLines = new();
        private readonly List<(Vector3 position, Vector3 velocity)> shells = new();
        private float shellSampleTime;
        private int playerAlive, enemyAlive;
        private bool receivedEnemyPose;
        private readonly List<MeshCollider> groundColliders = new();
        private LineRenderer routeLine;
        private RecoilMoveSession live;
        private string liveStatus;
        private int orderNumber;
        private bool latestOrderAttacks;
        private bool receivedLivePose, suspended;
        private Route route;
        private Vector3 cameraTarget;
        private float cameraScale, cameraPitch, cameraYaw;
        // Smoothed wheel zoom. A negative goal means no zoom is in flight.
        private float zoomGoal = -1f;
        private Vector3 zoomAnchor;
        private Vector2 zoomScreen;
        private bool zoomAnchored;
        // Ground height under the focus, eased so hills do not bob the camera.
        private float focusHeight;
        private bool focusHeightSet;
        private Transform followedTank;
        private bool playing;
        private bool terrainOnly;
        private float elapsed, leadDistance;

        internal float PlaybackSpeed { get; set; } = 4f;
        internal bool IsLive => live != null;
        internal bool HasConvoyReplay => recording != null;
        internal bool AttackMoveArmed { get; private set; }
        internal bool Suspended
        {
            get => suspended;
            set
            {
                if (suspended == value) return;
                suspended = value;
                if (value) CancelAttackMove();
                live?.Send(value ? "PAUSE" : "RESUME");
            }
        }
        internal string Status => IsLive
            ? live.Error != null ? "Recoil could not start. See Console."
                : !live.Ready ? "Starting local Recoil…"
                : AttackMoveArmed ? "Attack Move · Left-click a destination · Esc cancels" : liveStatus
            : $"{(route.closed ? "Blocked gate" : "Open gate")} · {leadDistance:0} m lead path · {elapsed:0.0} / {route.duration:0.0} s" +
              (elapsed >= route.duration ? $" · {vehicles.Length}/{vehicles.Length} crossed" : playing ? "" : " · Paused");
        internal int SelectedCount { get; private set; }
        internal int TankCount => vehicles.Length;
        internal (float Speed, float Range, float Reload, float LightDamage, float HeavyDamage)? TankStats { get; private set; }
        internal string BattleStatus => !receivedEnemyPose ? ""
            : enemyAlive == 0 ? $"Victory · {playerAlive} tanks remaining"
            : playerAlive == 0 ? $"Defeat · {enemyAlive} enemy tanks remaining"
            : $"Your tanks {playerAlive}/{vehicles.Length}   ·   Expert AI {enemyAlive}/{enemies.Length}";
        internal string ElevationStatus
        {
            get
            {
                if (followedTank == null || !followedTank.gameObject.activeSelf) return "";
                float pitch = Mathf.Asin(followedTank.forward.y) * Mathf.Rad2Deg;
                float roll = Mathf.Asin(followedTank.right.y) * Mathf.Rad2Deg;
                return $"Elevation {followedTank.position.y:0.00} m   ·   Pitch {pitch:+0.0;-0.0;0.0}°   ·   Roll {roll:+0.0;-0.0;0.0}°";
            }
        }
        // Set by the HUD: true while the pointer is over the map rather than a panel.
        internal bool PointerOverWorld { get; set; }
        internal string ConvoyStatus => IsLive
            ? SelectedCount == 0
                ? $"0/{vehicles.Length} selected · Left-click or drag a box to select test tanks"
                : $"{SelectedCount}/{vehicles.Length} selected · Right-click terrain to move · Shift adds"
            : $"Min. body gap: {route.minGap:0.00} m" +
              (elapsed >= route.brakeStart && elapsed < route.brakeEnd ? " · Lead tank braking test" : "");

        internal Camera View => matchCamera;
        internal bool LetterPan { get; set; } = true;
        internal float HalfWidth => halfWidth;
        internal float HalfDepth => halfDepth;
        internal bool GroundPoint(Vector2 screen, out Vector3 point)
        {
            var ray = matchCamera.ScreenPointToRay(screen);
            bool hitGround = false;
            float best = matchCamera.farClipPlane;
            point = default;
            for (int i = 0; i < groundColliders.Count; i++)
            {
                if (groundColliders[i].Raycast(ray, out var hit, best))
                {
                    best = hit.distance;
                    point = hit.point;
                    hitGround = true;
                }
            }
            return hitGround;
        }

        internal float SurfaceHeight(Vector3 position) => HeightAt(position.x, position.z);

        internal bool LevelsGround => ground != null;
        /// <summary>The drawn ground changed inside this rectangle (x, z in metres).</summary>
        internal event Action<Rect> GroundMoved;
        internal float FloorHeight(Rect footprint) => ground.HeightFor(footprint);
        internal float LevelGround(Rect footprint, Rect covered, bool glide)
        {
            const float edge = .5f;
            var area = Rect.MinMaxRect(Mathf.Min(footprint.xMin, covered.xMin) - edge, Mathf.Min(footprint.yMin, covered.yMin) - edge,
                Mathf.Max(footprint.xMax, covered.xMax) + edge, Mathf.Max(footprint.yMax, covered.yMax) + edge);
            kitFlora.Clear(area);
            if (battlefield != null) battlefield.Clear(area);
            return ground.Level(footprint, covered, glide);
        }
        internal int TestPlants(Rect area) => (kitFlora != null ? kitFlora.TestCount(area) : 0) + (battlefield != null ? battlefield.TestCount(area) : 0);
        internal Battlefield Battlefield => battlefield;

        // The ground over a shaft is not drawn while its hatch is open (Faction2Match.Hatch). reach: from the centre to the edge of the
        // hole in eight directions, clockwise from the front of the building. Clicks and heights still find the ground.
        private readonly List<(int, int)> squares = new();
        internal void OpenGround(Vector3 centre, float yaw, float[] reach, bool open)
        {
            if (groundChunks == null) return;
            squares.Clear();
            float grid = terrainData.grid, west = -terrainData.width * .5f - centre.x, south = -terrainData.depth * .5f - centre.z;
            float far = Mathf.Max(reach) * 1.1f;
            for (int r = Mathf.FloorToInt((-far - south) / grid); r <= Mathf.FloorToInt((far - south) / grid); r++)
            for (int c = Mathf.FloorToInt((-far - west) / grid); c <= Mathf.FloorToInt((far - west) / grid); c++)
            {
                float x = west + c * grid, z = south + r * grid;
                bool apart = false;
                for (int i = 0; i < 8 && !apart; i++)
                {
                    // The corner of the square that is nearest in this direction.
                    float angle = (yaw + i * 45f) * Mathf.Deg2Rad, right = Mathf.Sin(angle), front = Mathf.Cos(angle);
                    apart = Mathf.Min(x * right, (x + grid) * right) + Mathf.Min(z * front, (z + grid) * front) >= reach[i];
                }
                if (!apart) squares.Add((c, r));
            }
            groundChunks.Open(squares, open);
        }
        internal int TestOpenSquares => groundChunks?.TestOpen ?? 0;
        internal void LeaveGround(Rect footprint) => ground?.Leave(footprint);
        /// <summary>Recoil's ground: the map without the level ground under buildings.</summary>
        internal float NaturalHeight(Vector3 position) => HeightIn(ground?.Natural ?? terrainData.heights, position.x, position.z);
        /// <summary>How far the drawn ground lies above Recoil's (below: negative). Zero at a building: both have its floor.</summary>
        internal float GroundShift(Vector3 position)
        {
            if (ground == null) return 0f;
            float shift = SurfaceHeight(position) - NaturalHeight(position);
            return shift != 0f && ground.Built(position.x, position.z) ? 0f : shift;
        }

        // Once per frame, before anything is put on the ground.
        internal void StepGround(float deltaTime)
        {
            if (ground == null) return;
            ground.Step(deltaTime, groundChanges);
            foreach (var (area, still) in groundChanges)
            {
                groundChunks.Reshape(area.C0, area.R0, area.C1, area.R1);
                if (still) groundChunks.Cook(area.C0, area.R0, area.C1, area.R1);
                var metres = ground.Metres(area);
                kitFlora.Reseat(metres);
                if (battlefield != null) battlefield.Reseat(metres);
                foreach (var (place, mesh, flat) in draped)
                {
                    var bounds = mesh.bounds;
                    var at = place.position;
                    if (metres.Overlaps(Rect.MinMaxRect(at.x + bounds.min.x, at.z + bounds.min.z, at.x + bounds.max.x, at.z + bounds.max.z)))
                        Drape(place, mesh, flat);
                }
                GroundMoved?.Invoke(metres);
            }
            groundChunks.TakeCooked();
        }

        // Lays a flat mesh on the ground around its place.
        private void Drape(Transform place, Mesh mesh, Vector3[] flat)
        {
            var at = place.position;
            at.y = SurfaceHeight(at);
            place.position = at;
            var vertices = new Vector3[flat.Length];
            for (int i = 0; i < flat.Length; i++)
            {
                vertices[i] = flat[i];
                vertices[i].y += HeightAt(at.x + flat[i].x, at.z + flat[i].z) - at.y;
            }
            mesh.vertices = vertices;
            mesh.RecalculateBounds();
        }

        internal GameObject AddIronDeposit(Vector3 position)
        {
            if (ironDepositSource == null)
            {
                ironDepositSource = new GameObject("Iron deposit source");
                ironDepositSource.transform.SetParent(transform, false);
                ReadMeshes("IronDeposit", ironDepositSource.transform, null, surface: IronSurface);
                ironDepositSource.SetActive(false);
            }
            var deposit = Instantiate(ironDepositSource, transform);
            deposit.name = "Iron Deposit";
            position.y = SurfaceHeight(position);
            deposit.transform.position = position;
            foreach (var filter in deposit.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = Instantiate(filter.sharedMesh);
                assets.Add(mesh);
                filter.sharedMesh = mesh;
                var flat = mesh.vertices;
                draped.Add((deposit.transform, mesh, flat));
                Drape(deposit.transform, mesh, flat);
                if (filter.name != "ore")
                    filter.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            }
            deposit.SetActive(true);
            return deposit;
        }

        private Material IronSurface(string name, Color color)
        {
            if (name.StartsWith("marker-", StringComparison.Ordinal))
            {
                var marker = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                bool light = name.EndsWith("empat siku", StringComparison.Ordinal)
                    || name.EndsWith("tiga batang besi", StringComparison.Ordinal);
                marker.SetColor("_BaseColor", light ? new Color(1.8f, 1.55f, .30f) : color);
                assets.Add(marker);
                return marker;
            }

            var material = Material(Color.white, 0f, name == "ore" ? 1f : .08f);
            if (name == "ore")
            {
                material.SetTexture("_BaseMap", Resources.Load<Texture2D>(Assets + "IronOre"));
                material.SetTexture("_BumpMap", Resources.Load<Texture2D>(Assets + "IronOreNormal"));
                material.SetTexture("_MetallicGlossMap", Resources.Load<Texture2D>(Assets + "IronOreMetal"));
                material.EnableKeyword("_NORMALMAP");
                material.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            else
            {
                material.SetTexture("_BaseMap", Resources.Load<Texture2D>(Assets + "IronSoil"));
                material.SetFloat("_Surface", 1);
                material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                material.SetInt("_ZWrite", 0);
                material.SetOverrideTag("RenderType", "Transparent");
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)RenderQueue.Transparent;
                material.SetShaderPassEnabled("ShadowCaster", false);
            }
            return material;
        }
        // Minimap click: move the view to a point and keep the zoom.
        internal void PanTo(Vector3 location)
        {
            cameraTarget = location;
            focusHeightSet = false;
            UpdateCamera();
        }

        // The point the player looks at (BattleAudio hears from here).
        internal Vector3 CameraFocus => cameraTarget;

        internal void TestScale(float scale) { cameraScale = scale; zoomGoal = -1f; UpdateCamera(); }   // editor check

        internal void Focus(Vector3 location)
        {
            cameraTarget = location;
            cameraScale = 47f;
            zoomGoal = -1f;
            focusHeightSet = false;
            UpdateCamera();
        }

        internal static GalanganPathTest Create(string key, string title, bool terrainOnly = false,
            bool hideIron = false)
        {
            var world = new GameObject(title + " | native path test");
            var test = world.AddComponent<GalanganPathTest>();
            try
            {
                test.terrainOnly = terrainOnly;
                test.Initialize(key, hideIron);
                return test;
            }
            catch
            {
                Destroy(world);
                throw;
            }
        }

        private void Initialize(string key, bool hideIron)
        {
            mapKey = key;
            if (mapKey == "galangan")
            {
                var source = Resources.Load<TextAsset>(Assets + "NativeRoutes");
                recording = JsonUtility.FromJson<Recording>(source.text);
                terrainData = new TerrainData { width = 384, depth = 320, grid = 2, heights = recording.terrain };
            }
            else
            {
                var source = Resources.Load<TextAsset>(Assets + mapKey + "/Map");
                terrainData = JsonUtility.FromJson<TerrainData>(source.text);
            }
            halfWidth = terrainData.width * .5f;
            halfDepth = terrainData.depth * .5f;
            heightColumns = terrainData.width / terrainData.grid + 1;
            heightRows = terrainData.depth / terrainData.grid + 1;
            string groundKey = mapKey == "galangan" ? "Ground" : mapKey + "/Ground";
            string meshKey = mapKey == "galangan" ? "Galangan" : mapKey + "/Terrain";
            if (!BuildEditorMap())
            {
                ReadMeshes(meshKey, transform, Resources.Load<Texture2D>(Assets + groundKey), hideIron);
                if (mapKey != "galangan") PuncakFlora.Attach(this, Assets + mapKey + "/");
            }
            CreateCamera();
            if (terrainOnly) return;
            vehicleModel = new GameObject("Riot Tank Faction II source");
            vehicleModel.transform.SetParent(transform, false);
            ReadMeshes("RiotTankF2", vehicleModel.transform, null);
            vehicleModel.SetActive(false);
            vehicles = new Transform[recording?.cases[0].tracks.Length ?? 20];
            for (int i = 0; i < vehicles.Length; i++)
            {
                var instance = Instantiate(vehicleModel, transform);
                instance.name = $"Riot Tank Faction II {i + 1}";
                instance.SetActive(true);
                vehicles[i] = instance.transform;
            }
            livePositions = new Vector3[vehicles.Length];
            liveHeadings = new float[vehicles.Length];
            CreateMoveMarkers();
            CreateOrderPing();
            CreateSelectionRings();
            CreateBattleVisuals();
            cursorNormal = LoadCursor("normal");
            cursorMove = LoadCursor("move");
            cursorFight = Resources.Load<Texture2D>("RtsUi/Cursors/fight");

            if (recording?.gate != null) CreateGate(recording.gate);

            var ribbon = new GameObject("Native QTPFS route");
            ribbon.transform.SetParent(transform, false);
            routeLine = ribbon.AddComponent<LineRenderer>();
            routeLine.material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            assets.Add(routeLine.material);
            routeLine.widthMultiplier = .68f;
            routeLine.receiveShadows = false;
            routeLine.shadowCastingMode = ShadowCastingMode.Off;

            StartLive(false);
        }

        private void CreateCamera()
        {
            // Use a separate camera so returning to the menu restores the scene camera.
            var view = new GameObject("Path test camera");
            view.transform.SetParent(transform, false);
            matchCamera = view.AddComponent<Camera>();
            matchCamera.depth = 99;
            matchCamera.orthographic = false;
            matchCamera.fieldOfView = FieldOfView;
            matchCamera.clearFlags = CameraClearFlags.SolidColor;
            matchCamera.backgroundColor = new Color(.11f, .14f, .13f);
            matchCamera.nearClipPlane = .3f;
            matchCamera.farClipPlane = 1050f * Mathf.Max(terrainData.width / 384f, terrainData.depth / 320f);
            RtsGraphics.Look = Daylight.Of(mapKey);
            view.AddComponent<RtsGraphics>();
            ShowOverview();
        }

        private void CreateGate(Gate dimensions)
        {
            gate = new GameObject("Temporary barrier");
            gate.transform.SetParent(transform, false);
            float blockWidth = dimensions.width / 8f;
            var barrier = Material(new Color(.29f, .26f, .20f), .07f, .16f);
            var warning = Material(new Color(.76f, .52f, .13f), .26f, .25f);
            for (int i = 0; i < 8; i++)
            {
                float x = dimensions.x + (i - 3.5f) * blockWidth;
                float y = HeightAt(x, dimensions.y);
                Cube(gate.transform, new Vector3(x, y + 1.15f, dimensions.y),
                    new Vector3(blockWidth - .1f, 2.5f, dimensions.depth), barrier);
                Cube(gate.transform, new Vector3(x, y + 2.45f, dimensions.y),
                    new Vector3(blockWidth - .2f, .15f, .85f), warning);
            }
        }

        private void StartLive(bool closed)
        {
            live?.Dispose();
            SetScenario(closed);
            playing = false;
            routeLine.enabled = false;
            orderNumber = 0;
            receivedLivePose = false;
            liveStatus = "Expert force approaching from the east.";
            live = new RecoilMoveSession(Path.GetFullPath(Path.Combine(Application.dataPath, "..")), mapKey, closed);
            live.Message += ReceiveLiveMessage;
        }

        internal void ToggleMode()
        {
            if (!HasConvoyReplay) return;
            if (IsLive)
            {
                live.Dispose();
                live = null;
                SelectRoute(route.closed);
            }
            else
            {
                StartLive(route.closed);
            }
        }

        internal void SelectGate(bool closed)
        {
            if (IsLive) StartLive(closed);
            else SelectRoute(closed);
        }

        internal void RestartBattle() => StartLive(false);

        private void SetScenario(bool closed)
        {
            route = recording == null ? null : Array.Find(recording.cases, item => item.closed == closed);
            CancelAttackMove();
            if (gate != null) gate.SetActive(closed);
            elapsed = 0f;
            foreach (Transform marker in moveMarkers) marker.gameObject.SetActive(false);
            foreach (Transform tank in vehicles) tank.gameObject.SetActive(route != null);
            foreach (Transform tank in enemies) tank.gameObject.SetActive(false);
            Array.Clear(playerHealth, 0, playerHealth.Length);
            Array.Clear(enemyHealth, 0, enemyHealth.Length);
            TankStats = null;
            shells.Clear();
            foreach (LineRenderer line in shellLines) line.enabled = false;
            receivedEnemyPose = false;
            ClearOrderBearing();
            ping.gameObject.SetActive(false);
            if (route != null) Pose();
            else
            {
                Array.Clear(selected, 0, selected.Length);
                RefreshSelection();
            }
        }

        private void SelectRoute(bool closed)
        {
            SetScenario(closed);
            playing = true;
            routeLine.enabled = true;
            Vector3[] points = LeadTrack(route.tracks[0].samples);
            routeLine.material.SetColor("_BaseColor", closed ? new Color(1f, .68f, .22f) : new Color(.23f, .95f, .83f));
            routeLine.positionCount = points.Length;
            routeLine.SetPositions(points);
        }

        internal void TogglePlayback()
        {
            if (IsLive) return;
            if (elapsed >= route.duration)
                SelectRoute(route.closed);
            else
                playing = !playing;
        }

        internal void InspectTank()
        {
            Transform tank = Array.Find(vehicles, unit => unit.gameObject.activeSelf);
            int chosen = Array.IndexOf(selected, true);
            if (chosen >= 0) tank = vehicles[chosen];
            if (tank == null) return;
            followedTank = tank;
            cameraScale = 7.5f;
            zoomGoal = -1f;
            focusHeightSet = false;
            cameraPitch = 27f;
            cameraYaw = PlanarHeading(tank) - 135f;
            UpdateCamera();
        }

        internal void ShowOverview()
        {
            followedTank = null;
            cameraTarget = mapKey == "galangan" ? new Vector3(-2f, 0f, 1f) : Vector3.zero;
            cameraScale = mapKey == "galangan" ? 123f
                : Mathf.Max(123f * (terrainData.width / 384f), halfDepth * .88f);
            zoomGoal = -1f;
            focusHeightSet = false;
            cameraPitch = 55f;
            cameraYaw = 0f;
            UpdateCamera();
        }

        internal void TiltCamera(float degrees)
        {
            cameraPitch = Mathf.Clamp(cameraPitch + degrees, MinCameraPitch, MaxCameraPitch);
            UpdateCamera();
        }

        private void Update()
        {
            if (terrainOnly)
            {
                if (!Suspended)
                {
                    ReadCameraInput();
                    UpdateCamera();
                }
                return;
            }
            live?.Tick();
            UpdateCursor();
            if (Suspended) return;
            if (IsLive)
            {
                float blend = 1f - Mathf.Exp(-14f * Time.deltaTime);
                if (receivedLivePose) InterpolateTanks(vehicles, livePositions, liveHeadings, blend);
                if (receivedEnemyPose) InterpolateTanks(enemies, enemyPositions, enemyHeadings, blend);
                DrawShells();
            }
            else if (playing)
            {
                elapsed = Mathf.Min(route.duration, elapsed + Time.deltaTime * PlaybackSpeed);
                Pose();
                if (elapsed >= route.duration) playing = false;
            }

            ReadCameraInput();
            UpdateCamera();
            AnimateOrderFeedback();
        }

        private void InterpolateTanks(Transform[] tanks, Vector3[] positions, float[] headings, float blend)
        {
            for (int i = 0; i < tanks.Length; i++)
            {
                Transform tank = tanks[i];
                if (!tank.gameObject.activeSelf) continue;
                Vector3 p = Vector3.Lerp(tank.position, positions[i], blend);
                float yaw = Mathf.LerpAngle(PlanarHeading(tank), headings[i], blend);
                SeatTank(tank, p.x, p.z, yaw, blend);
            }
        }

        private static float PlanarHeading(Transform tank)
        {
            Vector3 forward = tank.forward;
            return Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        }

        private void SeatTank(Transform tank, float x, float z, float heading, float blend = 1f)
        {
            var center = new Vector3(x, 0f, z);
            float yaw = heading * Mathf.Deg2Rad;
            var forward = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
            var right = new Vector3(forward.z, 0f, -forward.x);
            Vector3 side = right * HalfWheelGauge;
            float across = 0f, along = 0f;
            for (int i = 0; i < WheelAxles.Length; i++)
            {
                Vector3 axle = center + forward * WheelAxles[i];
                float left = HeightAt(axle.x - side.x, axle.z - side.z);
                float rightHeight = HeightAt(axle.x + side.x, axle.z + side.z);
                across += rightHeight - left;
                along += (i - 1) * (left + rightHeight);
            }
            float crossSlope = across / (2f * HalfWheelGauge * WheelAxles.Length);
            float forwardSlope = along / (4f * AxleSpacing);
            Vector3 normal = (Vector3.up - right * crossSlope - forward * forwardSlope).normalized;
            Vector3 up = Vector3.Slerp(tank.up, normal, blend);
            // Preserve the native compass heading even when the chassis pitches or rolls.
            forward.y = -Vector3.Dot(forward, up) / up.y;
            Quaternion rotation = Quaternion.LookRotation(forward, up);

            // Use the highest of the six rotated wheel contacts to clear convex terrain.
            float seat = float.NegativeInfinity;
            foreach (float axle in WheelAxles)
            {
                Vector3 left = rotation * new Vector3(-HalfWheelGauge, 0f, axle);
                Vector3 wheelRight = rotation * new Vector3(HalfWheelGauge, 0f, axle);
                seat = Mathf.Max(seat, HeightAt(x + left.x, z + left.z) - left.y);
                seat = Mathf.Max(seat, HeightAt(x + wheelRight.x, z + wheelRight.z) - wheelRight.y);
            }
            center.y = seat + .04f;
            tank.SetPositionAndRotation(center, rotation);
        }

        internal void ArmAttackMove()
        {
            if (!IsLive || Suspended || !live.Ready || live.Error != null) return;
            if (SelectedCount == 0) liveStatus = "Select test tanks first.";
            else AttackMoveArmed = true;
        }

        internal bool CancelAttackMove()
        {
            if (!AttackMoveArmed) return false;
            AttackMoveArmed = false;
            return true;
        }

        internal void OrderAtScreenPosition(Vector2 screenPosition, bool attackMove)
        {
            if (!IsLive || Suspended || live.Error != null) return;
            if (SelectedCount == 0)
            {
                liveStatus = "Select test tanks first.";
                return;
            }
            if (!GroundPoint(screenPosition, out Vector3 hitPoint)) return;
            var chosen = new List<int>(SelectedCount);
            for (int i = 0; i < selected.Length; i++)
                if (selected[i]) chosen.Add(i + 1);
            if (live.PositionOrder(orderNumber + 1, (hitPoint.x + halfWidth) * 8f, (hitPoint.z + halfDepth) * 8f, chosen, attackMove))
            {
                CancelAttackMove();
                latestOrderAttacks = attackMove;
                orderNumber++;
                ClearOrderBearing();
                pingAt = Time.time;
                ping.position = new Vector3(hitPoint.x, HeightAt(hitPoint.x, hitPoint.z) + .25f, hitPoint.z);
                ping.gameObject.SetActive(true);
                liveStatus = attackMove ? "Sending Attack Move…"
                    : chosen.Count == 1 ? "Moving 1 test tank…" : $"Finding slots for {chosen.Count} test tanks…";
            }
        }

        // Click: the tank under the cursor. Empty ground clears the selection unless additive.
        internal void SelectAtScreenPosition(Vector2 screenPosition, bool additive)
        {
            if (Suspended) return;
            int best = TankAt(screenPosition);
            if (!additive) Array.Clear(selected, 0, selected.Length);
            if (best >= 0) selected[best] = !additive || !selected[best];
            RefreshSelection();
        }

        // Box: every tank whose center projects inside the rectangle.
        internal void SelectInScreenRect(Vector2 a, Vector2 b, bool additive)
        {
            if (Suspended) return;
            var box = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
            if (!additive) Array.Clear(selected, 0, selected.Length);
            for (int i = 0; i < vehicles.Length; i++)
                if (vehicles[i].gameObject.activeSelf &&
                    ScreenPoint(vehicles[i].position + Vector3.up * 1.2f, out Vector2 point) && box.Contains(point))
                    selected[i] = true;
            RefreshSelection();
        }

        internal void SelectAll()
        {
            for (int i = 0; i < selected.Length; i++) selected[i] = vehicles[i].gameObject.activeSelf;
            RefreshSelection();
        }

        // Index of the tank under a screen point, or -1.
        private int TankAt(Vector2 screenPosition)
        {
            int best = -1;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < vehicles.Length; i++)
            {
                if (!vehicles[i].gameObject.activeSelf ||
                    !ScreenPoint(vehicles[i].position + Vector3.up * 1.2f, out Vector2 center)) continue;
                // Pick radius follows the tank's on-screen size, with a floor for far zoom.
                ScreenPoint(vehicles[i].position + Vector3.up * 1.2f + matchCamera.transform.right * 3.2f, out Vector2 edge);
                float radius = Mathf.Max(12f, Vector2.Distance(center, edge));
                float distance = Vector2.Distance(center, screenPosition);
                if (distance <= radius && distance < bestDistance) (best, bestDistance) = (i, distance);
            }
            return best;
        }

        internal static Texture2D LoadCursor(string name)
        {
            // Stored as .bytes so the PNG stays readable and uncompressed, as Cursor.SetCursor requires.
            var source = Resources.Load<TextAsset>("RtsUi/Cursors/" + name);
            if (source == null) return null;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "Cursor " + name };
            texture.LoadImage(source.bytes);
            return texture;
        }

        private void UpdateCursor()
        {
            var mouse = Mouse.current;
            int want = 0;
            if (IsLive && !Suspended && SelectedCount > 0 && PointerOverWorld && mouse != null)
            {
                if (AttackMoveArmed) want = 2;
                else if (TankAt(mouse.position.ReadValue()) < 0) want = 1;
            }
            if (want == cursorShown) return;
            cursorShown = want;
            Texture2D texture = want == 2 ? cursorFight : want == 1 ? cursorMove : cursorNormal;
            Vector2 hotspot = want != 0 && texture != null ? new Vector2(texture.width, texture.height) * .5f : Vector2.zero;
            Cursor.SetCursor(texture, hotspot, CursorMode.Auto);
        }

        private const float PingSeconds = .65f;
        private const float BearingSeconds = 2f;
        private static readonly Color MoveBlue = new(.67f, .86f, 1f);
        private static readonly Color FightAmber = new(1f, .68f, .28f);
        private Color OrderColor => latestOrderAttacks ? FightAmber : MoveBlue;

        private void AnimateOrderFeedback()
        {
            float now = Time.time;
            float metersPerPixel = 2f * cameraScale / Mathf.Max(1, matchCamera.pixelHeight);

            if (ping.gameObject.activeSelf)
            {
                float t = (now - pingAt) / PingSeconds;
                if (t >= 1f)
                {
                    ping.gameObject.SetActive(false);
                }
                else
                {
                    float radius = Mathf.Lerp(8f, 26f, Mathf.SmoothStep(0f, 1f, t)) * metersPerPixel;
                    for (int j = 0; j < pingRing.positionCount; j++)
                    {
                        float angle = j * 2f * Mathf.PI / pingRing.positionCount;
                        Vector3 local = new(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                        Vector3 world = ping.position + local;
                        local.y = HeightAt(world.x, world.z) + .25f - ping.position.y;
                        pingRing.SetPosition(j, local);
                    }
                    Tint(pingRing, WithAlpha(OrderColor, .68f * (1f - t)), 1.5f * metersPerPixel);
                    SetDiamond(pingCore, 6f * metersPerPixel);
                    Tint(pingCore, WithAlpha(OrderColor, 1f - t * t), 1.4f * metersPerPixel);
                }
            }

            DrawOrderBearing(now, metersPerPixel);
            for (int i = 0; i < moveMarkers.Length; i++)
            {
                Transform marker = moveMarkers[i];
                if (!marker.gameObject.activeSelf) continue;
                float age = now - slotShownAt[i];
                if (age < 0f)
                {
                    slotOutlines[i].enabled = false;
                    continue;
                }

                Vector3 difference = marker.position - vehicles[i].position;
                difference.y = 0f;
                if (age > .35f && difference.sqrMagnitude < 9f)
                {
                    marker.gameObject.SetActive(false);
                    continue;
                }

                slotOutlines[i].enabled = selected[i];
                if (!selected[i]) continue;

                float intro = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(age / .18f));
                float settle = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((age - .18f) / .5f));
                float radius = Mathf.Clamp(6f * metersPerPixel, .55f, 4.5f);
                marker.localScale = Vector3.one * (radius * Mathf.Lerp(.72f, 1f, intro));
                float opacity = intro * Mathf.Lerp(.88f, .48f, settle);
                Tint(slotOutlines[i], WithAlpha(attackingSlots[i] ? FightAmber : MoveBlue, opacity), 1.3f * metersPerPixel);
            }
        }

        private void DrawOrderBearing(float now, float metersPerPixel)
        {
            if (orderedTanks.Count == 0) return;
            float age = now - bearingAt;
            if (age >= BearingSeconds)
            {
                ClearOrderBearing();
                return;
            }

            Vector3 center = Vector3.zero;
            int visibleCount = 0;
            foreach (int index in orderedTanks)
            {
                if (!selected[index]) continue;
                center += vehicles[index].position;
                visibleCount++;
            }
            if (visibleCount == 0)
            {
                orderBearing.enabled = false;
                orderTip.enabled = false;
                return;
            }
            center /= visibleCount;
            Vector3 target = ping.position;
            Vector3 heading = target - center;
            heading.y = 0f;
            float length = heading.magnitude;
            if (length < 24f * metersPerPixel)
            {
                orderBearing.enabled = false;
                orderTip.enabled = false;
                return;
            }

            heading /= length;
            Vector3 start = center + heading * (7f * metersPerPixel);
            Vector3 end = target - heading * (7f * metersPerPixel);
            float opacity = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.38f, BearingSeconds, age));
            int points = Mathf.Max(2, Mathf.CeilToInt(length / 3f));
            orderBearing.positionCount = points;
            for (int i = 0; i < points; i++)
                orderBearing.SetPosition(i, OnGround(Vector3.Lerp(start, end, i / (float)(points - 1))));
            orderBearing.textureScale = new Vector2(1f / (13f * metersPerPixel), 1f);
            orderBearing.widthMultiplier = 1.5f * metersPerPixel;
            orderBearing.startColor = WithAlpha(OrderColor, opacity * .46f);
            orderBearing.endColor = WithAlpha(OrderColor, opacity * .85f);
            orderBearing.enabled = true;

            Vector3 back = end - heading * (9f * metersPerPixel);
            Vector3 wing = Vector3.Cross(Vector3.up, heading) * (5f * metersPerPixel);
            orderTip.SetPosition(0, OnGround(back - wing));
            orderTip.SetPosition(1, OnGround(end));
            orderTip.SetPosition(2, OnGround(back + wing));
            Tint(orderTip, WithAlpha(OrderColor, opacity * .93f), 1.6f * metersPerPixel);
            orderTip.enabled = true;
        }

        private Vector3 OnGround(Vector3 point)
        {
            point.y = HeightAt(point.x, point.z) + .25f;
            return point;
        }

        private void ClearOrderBearing()
        {
            orderedTanks.Clear();
            orderBearing.enabled = false;
            orderTip.enabled = false;
        }

        private static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }

        private static void Tint(LineRenderer line, Color color, float width)
        {
            line.startColor = line.endColor = color;
            line.widthMultiplier = width;
        }

        // Vertex-colored, alpha-blended material for order feedback lines.
        private Material FeedbackMaterial()
        {
            Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var material = new Material(shader);
            assets.Add(material);
            return material;
        }

        private LineRenderer FeedbackLine(Transform parent, string name, int points, bool loop, Material material)
        {
            var item = new GameObject(name);
            item.transform.SetParent(parent, false);
            var line = item.AddComponent<LineRenderer>();
            line.sharedMaterial = material;
            line.useWorldSpace = false;
            line.loop = loop;
            line.positionCount = points;
            line.numCapVertices = 2;
            line.numCornerVertices = 2;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        private void CreateOrderPing()
        {
            var material = FeedbackMaterial();
            ping = new GameObject("Move order ping").transform;
            ping.SetParent(transform, false);
            pingRing = FeedbackLine(ping, "Ring", 40, true, material);
            pingCore = FeedbackDiamond(ping, "Click point", material);
            ping.gameObject.SetActive(false);

            var dash = new Texture2D(32, 1, TextureFormat.RGBA32, false)
            {
                name = "Move dash", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear
            };
            var texels = new Color32[32];
            for (int i = 0; i < texels.Length; i++)
                texels[i] = new Color32(255, 255, 255, i > 1 && i < 19 ? (byte)255 : (byte)0);
            dash.SetPixels32(texels);
            dash.Apply(false, true);
            assets.Add(dash);
            var dashMaterial = new Material(material) { mainTexture = dash };
            assets.Add(dashMaterial);

            orderBearing = FeedbackLine(transform, "Move direction", 2, false, dashMaterial);
            orderBearing.useWorldSpace = true;
            orderBearing.textureMode = LineTextureMode.Tile;
            orderTip = FeedbackLine(transform, "Move arrowhead", 3, false, material);
            orderTip.useWorldSpace = true;
            ClearOrderBearing();
        }

        private bool ScreenPoint(Vector3 world, out Vector2 screen)
        {
            Vector3 p = matchCamera.WorldToScreenPoint(world);
            screen = p;
            return p.z > 0f;
        }

        private void RefreshSelection()
        {
            SelectedCount = 0;
            for (int i = 0; i < selected.Length; i++)
            {
                selectionRings[i].SetActive(selected[i]);
                if (selected[i]) SelectedCount++;
            }
            if (SelectedCount == 0)
            {
                CancelAttackMove();
                ping.gameObject.SetActive(false);
            }
            AnimateOrderFeedback();
        }

        private void CreateSelectionRings()
        {
            var ringMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            ringMaterial.SetColor("_BaseColor", new Color(.55f, 1f, .42f));
            assets.Add(ringMaterial);
            selected = new bool[vehicles.Length];
            selectionRings = new GameObject[vehicles.Length];
            for (int i = 0; i < vehicles.Length; i++)
            {
                var ring = new GameObject("Selection ring");
                ring.transform.SetParent(vehicles[i], false);
                ring.transform.localPosition = Vector3.up * .22f;
                var circle = ring.AddComponent<LineRenderer>();
                circle.material = ringMaterial;
                circle.useWorldSpace = false;
                circle.loop = true;
                circle.widthMultiplier = .22f;
                circle.shadowCastingMode = ShadowCastingMode.Off;
                circle.receiveShadows = false;
                circle.positionCount = 32;
                for (int j = 0; j < circle.positionCount; j++)
                {
                    float angle = j * 2f * Mathf.PI / circle.positionCount;
                    circle.SetPosition(j, new Vector3(Mathf.Cos(angle) * 3.6f, 0f, Mathf.Sin(angle) * 3.6f));
                }
                ring.SetActive(false);
                selectionRings[i] = ring;
            }
        }

        private void CreateBattleVisuals()
        {
            int count = vehicles.Length;
            enemies = new Transform[count];
            enemyPositions = new Vector3[count];
            enemyHeadings = new float[count];
            playerHealth = new (float, float)[count];
            enemyHealth = new (float, float)[count];
            battleLines = FeedbackMaterial();
            Color enemyColor = new(.98f, .34f, .27f);
            var redArmor = Material(new Color(.47f, .17f, .13f), .37f, .31f);

            for (int i = 0; i < count; i++)
            {
                GameObject instance = Instantiate(vehicleModel, transform);
                instance.name = $"Expert AI Riot Tank {i + 1}";
                enemies[i] = instance.transform;
                foreach (var renderer in instance.GetComponentsInChildren<MeshRenderer>(true))
                    if (renderer.gameObject.name == "Cube.001") renderer.sharedMaterial = redArmor;

                // A red bracket remains readable at the overview zoom.
                var marker = FeedbackLine(enemies[i], "Enemy marker", 3, false, battleLines);
                marker.SetPosition(0, new Vector3(-.9f, 3.4f, .55f));
                marker.SetPosition(1, new Vector3(0f, 3.4f, -.4f));
                marker.SetPosition(2, new Vector3(.9f, 3.4f, .55f));
                Tint(marker, enemyColor, .28f);
            }
        }

        internal bool TryGetHealthBar(int index, bool opponent, out Vector2 point, out float fraction)
        {
            point = default;
            fraction = 0f;
            if (!IsLive || !(opponent ? receivedEnemyPose : receivedLivePose)) return false;
            var health = opponent ? enemyHealth[index] : playerHealth[index];
            Transform tank = opponent ? enemies[index] : vehicles[index];
            if (!tank.gameObject.activeSelf || health.Max <= 0f) return false;
            fraction = Mathf.Clamp01(health.Current / health.Max);
            if (fraction >= 1f && (opponent || !selected[index])) return false;
            Vector3 projected = matchCamera.WorldToScreenPoint(tank.position + Vector3.up * 4.1f);
            point = new Vector2(projected.x, projected.y);
            return projected.z > 0f && matchCamera.pixelRect.Contains(point);
        }

        internal (float Current, float Max, int Damaged) SelectedHealth()
        {
            float current = 0f, max = 0f;
            int damaged = 0;
            for (int i = 0; i < selected.Length; i++)
            {
                if (!selected[i] || !vehicles[i].gameObject.activeSelf) continue;
                var health = playerHealth[i];
                current += health.Current;
                max += health.Max;
                if (health.Current < health.Max) damaged++;
            }
            return (current, max, damaged);
        }

        private int ReceiveArmy(string payload, Transform[] tanks, Vector3[] positions,
            float[] headings, (float Current, float Max)[] health, bool own, bool first)
        {
            string[] records = payload.Split(';');
            if (records.Length != tanks.Length) return own ? playerAlive : enemyAlive;
            int alive = 0;
            bool changedSelection = false;
            for (int i = 0; i < tanks.Length; i++)
            {
                if (records[i] == "-")
                {
                    tanks[i].gameObject.SetActive(false);
                    health[i] = default;
                    if (own)
                    {
                        changedSelection |= selected[i];
                        selected[i] = false;
                        moveMarkers[i].gameObject.SetActive(false);
                    }
                    continue;
                }
                string[] fields = records[i].Split(',');
                positions[i] = NativePosition(fields);
                headings[i] = NativeFloat(fields[2]) * (360f / 65536f);
                if (first)
                    SeatTank(tanks[i], positions[i].x, positions[i].z, headings[i]);
                tanks[i].gameObject.SetActive(true);
                alive++;
                float max = NativeFloat(fields[4]);
                health[i] = (Mathf.Clamp(NativeFloat(fields[3]), 0f, max), max);
            }
            if (changedSelection) RefreshSelection();
            return alive;
        }

        private void ReceiveShells(string payload)
        {
            shells.Clear();
            shellSampleTime = Time.time;
            if (payload.Length == 0) return;
            foreach (string record in payload.Split(';'))
            {
                string[] fields = record.Split(',');
                var position = new Vector3(NativeFloat(fields[0]) / 8f - halfWidth,
                    NativeFloat(fields[1]) / 8f - 1f, NativeFloat(fields[2]) / 8f - halfDepth);
                var velocity = new Vector3(NativeFloat(fields[3]), NativeFloat(fields[4]), NativeFloat(fields[5]))
                    * (SampleRate / 8f);
                shells.Add((position, velocity));
                if (shells.Count > shellLines.Count)
                {
                    var tracer = FeedbackLine(transform, "Recoil projectile", 2, false, battleLines);
                    tracer.useWorldSpace = true;
                    tracer.startColor = new Color(1f, .43f, .1f, .42f);
                    tracer.endColor = new Color(1f, .86f, .42f);
                    tracer.widthMultiplier = .18f;
                    shellLines.Add(tracer);
                }
            }
        }

        private void DrawShells()
        {
            float age = Time.time - shellSampleTime;
            int visible = age < .18f ? shells.Count : 0;
            for (int i = 0; i < shellLines.Count; i++)
            {
                LineRenderer line = shellLines[i];
                line.enabled = i < visible;
                if (!line.enabled) continue;
                var shell = shells[i];
                Vector3 tip = shell.position + shell.velocity * Mathf.Min(age, .09f);
                line.SetPosition(0, tip - shell.velocity.normalized * 1.8f);
                line.SetPosition(1, tip);
            }
        }

        private void ReceiveLiveMessage(string message)
        {
            if (message.StartsWith("STATE ", StringComparison.Ordinal))
            {
                playerAlive = ReceiveArmy(message.Substring(6), vehicles, livePositions, liveHeadings,
                    playerHealth, true, !receivedLivePose);
                receivedLivePose = true;
            }
            else if (message.StartsWith("ENEMY ", StringComparison.Ordinal))
            {
                enemyAlive = ReceiveArmy(message.Substring(6), enemies, enemyPositions, enemyHeadings,
                    enemyHealth, false, !receivedEnemyPose);
                receivedEnemyPose = true;
            }
            else if (message.StartsWith("SHELLS ", StringComparison.Ordinal))
            {
                ReceiveShells(message.Substring(7));
            }
            else if (message.StartsWith("UNIT_STATS ", StringComparison.Ordinal))
            {
                string[] values = message.Substring(11).Split(',');
                if (values.Length == 5)
                    TankStats = (NativeFloat(values[0]), NativeFloat(values[1]), NativeFloat(values[2]),
                        NativeFloat(values[3]), NativeFloat(values[4]));
            }
            else if (message.StartsWith("PLAN ", StringComparison.Ordinal))
            {
                // PLAN seq;index,x,z;… — slots for the tanks of the latest order only.
                string[] records = message.Substring(5).Split(';');
                if (records[0] != orderNumber.ToString(CultureInfo.InvariantCulture)) return;
                // Slots of other groups that are still travelling stay visible.
                ClearOrderBearing();
                bearingAt = Time.time;
                for (int r = 1; r < records.Length; r++)
                {
                    string[] fields = records[r].Split(',');
                    int i = int.Parse(fields[0], CultureInfo.InvariantCulture) - 1;
                    if (i < 0 || i >= moveMarkers.Length || !vehicles[i].gameObject.activeSelf) continue;
                    moveMarkers[i].position = NativePosition(new[] { fields[1], fields[2] }) + Vector3.up * .14f;
                    moveMarkers[i].gameObject.SetActive(true);
                    slotOutlines[i].enabled = false;
                    attackingSlots[i] = latestOrderAttacks;
                    orderedTanks.Add(i);
                    // A quick reveal in the order that Recoil assigned the slots.
                    slotShownAt[i] = Time.time + (r - 1) * .012f;
                }
                int count = records.Length - 1;
                liveStatus = latestOrderAttacks ? $"Attack Move issued · {count} tank(s)."
                    : count == 1 ? "Moving 1 test tank." : $"Moving to {count} formation slots.";
            }
            else if (message.StartsWith("ARRIVED ", StringComparison.Ordinal))
            {
                string[] fields = message.Substring(8).Split(',');
                if (fields[0] != orderNumber.ToString(CultureInfo.InvariantCulture)) return;
                if (latestOrderAttacks && fields[1] != fields[2])
                    liveStatus = $"Attack Move · {fields[1]}/{fields[2]} tanks at their slots.";
                else
                    liveStatus = $"{fields[1]}/{fields[2]} test tanks at their slots.";
            }
            else if (message.StartsWith("ERROR ", StringComparison.Ordinal))
            {
                liveStatus = message.Substring(6);
            }
        }

        private Vector3 NativePosition(string[] fields)
        {
            float x = NativeFloat(fields[0]) / 8f - halfWidth;
            float z = NativeFloat(fields[1]) / 8f - halfDepth;
            return new Vector3(x, HeightAt(x, z), z);
        }

        private static float NativeFloat(string field) => float.Parse(field, CultureInfo.InvariantCulture);

        private LineRenderer FeedbackDiamond(Transform parent, string name, Material material)
        {
            var line = FeedbackLine(parent, name, 4, true, material);
            SetDiamond(line, 1f);
            return line;
        }

        private static void SetDiamond(LineRenderer line, float radius)
        {
            line.SetPosition(0, Vector3.forward * radius);
            line.SetPosition(1, Vector3.right * radius);
            line.SetPosition(2, Vector3.back * radius);
            line.SetPosition(3, Vector3.left * radius);
        }

        private void CreateMoveMarkers()
        {
            var markerMaterial = FeedbackMaterial();
            moveMarkers = new Transform[vehicles.Length];
            slotOutlines = new LineRenderer[vehicles.Length];
            slotShownAt = new float[vehicles.Length];
            attackingSlots = new bool[vehicles.Length];
            for (int i = 0; i < moveMarkers.Length; i++)
            {
                var outline = FeedbackDiamond(transform, $"Move slot {i + 1}", markerMaterial);
                outline.gameObject.SetActive(false);
                moveMarkers[i] = outline.transform;
                slotOutlines[i] = outline;
            }
        }

        // Edge band in pixels (scaled for high-resolution screens) and the pan direction it asks for (x right,
        // z up the screen), 0..1 per axis: full speed at the edge, nothing at the inner side of the band.
        private const float EdgeSpeed = 2.2f;

        private static Vector3 EdgePan(Mouse mouse)
        {
            if (mouse == null || !Application.isFocused || mouse.leftButton.isPressed || mouse.middleButton.isPressed
                || mouse.rightButton.isPressed)
                return Vector3.zero;
            Vector2 p = mouse.position.ReadValue();
            float w = Screen.width, h = Screen.height;
            // Outside the window (windowed mode, editor game view): no panning.
            if (p.x < -1f || p.y < -1f || p.x > w + 1f || p.y > h + 1f) return Vector3.zero;
            float band = Mathf.Max(10f, 18f * h / 1080f);
            // Reaches full speed halfway into the band.
            float x = Mathf.Clamp01(2f * (p.x - (w - band)) / band) - Mathf.Clamp01(2f * (band - p.x) / band);
            float z = Mathf.Clamp01(2f * (p.y - (h - band)) / band) - Mathf.Clamp01(2f * (band - p.y) / band);
            var pan = new Vector3(x, 0f, z);
            return pan.sqrMagnitude > 1f ? pan.normalized : pan;
        }

        internal static bool TestLockCamera;   // editor check: the mouse must not move the measured view

        private void ReadCameraInput()
        {
            if (TestLockCamera) return;
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            {
                float x = 0f, z = 0f;
                if (keyboard != null)
                {
                    // In a match the letters are order hotkeys (Recoil's defaults): arrows only, like v3.
                    bool letters = LetterPan;
                    x = (letters && keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed ? 1f : 0f)
                        - (letters && keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ? 1f : 0f);
                    z = (letters && keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ? 1f : 0f)
                        - (letters && keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ? 1f : 0f);
                }
                var movement = new Vector3(x, 0f, z);
                if (movement.sqrMagnitude > 1f) movement.Normalize();
                // Edge scrolling: the cursor at a screen edge pans that way, faster the closer it is to the edge.
                // Not while dragging (box select / camera turn) or when the window is not focused.
                // Edge pan runs at EdgeSpeed times the keyboard pan (Shift doubles both).
                Vector3 edge = EdgePan(mouse) * EdgeSpeed;
                if (edge.sqrMagnitude > movement.sqrMagnitude) movement = edge;
                if (keyboard != null && keyboard.shiftKey.isPressed) movement *= 2f;
                if (movement.sqrMagnitude > 0f)
                {
                    followedTank = null;
                    zoomAnchored = false;
                    cameraTarget += Quaternion.Euler(0f, cameraYaw, 0f) * movement
                        * (cameraScale * .55f * Time.deltaTime);
                    float maxX = Mathf.Max(4f, halfWidth - 4f), maxZ = Mathf.Max(4f, halfDepth - 4f);
                    cameraTarget.x = Mathf.Clamp(cameraTarget.x, -maxX, maxX);
                    cameraTarget.z = Mathf.Clamp(cameraTarget.z, -maxZ, maxZ);
                }
            }

            if (mouse == null) return;
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > .001f)
            {
                // Same feel as the Recoil overhead camera in rts-pc-v3: about 17.5% per notch,
                // Shift zooms three times faster, zooming in heads for the ground under the
                // cursor and zooming out pulls back from the middle of the screen.
                bool fast = keyboard != null && keyboard.shiftKey.isPressed;
                float goal = zoomGoal > 0f ? zoomGoal : cameraScale;
                float maxZoom = Mathf.Max(terrainData.width * (180f / 384f), terrainData.depth * (180f / 320f));
                zoomGoal = Mathf.Clamp(goal * Mathf.Pow(fast ? 1.6f : 1.22f, -scroll),
                    MinCameraScale, maxZoom);
                if (scroll < 0f) zoomAnchored = false;
                else
                {
                    Vector2 screen = mouse.position.ReadValue();
                    if (GroundPoint(screen, out var point)) (zoomAnchor, zoomScreen, zoomAnchored) = (point, screen, true);
                }
            }
            // Ease the focus height so driving the view over hills glides instead of bobbing.
            float ground = HeightAt(cameraTarget.x, cameraTarget.z);
            focusHeight = focusHeightSet ? Mathf.Lerp(focusHeight, ground, 1f - Mathf.Exp(-7f * Time.unscaledDeltaTime)) : ground;
            focusHeightSet = true;
            if (zoomGoal > 0f)
            {
                // Glide in log space: every notch takes the same short time, near or far.
                float k = 1f - Mathf.Exp(-16f * Mathf.Min(Time.unscaledDeltaTime, .05f));
                float next = Mathf.Exp(Mathf.Lerp(Mathf.Log(cameraScale), Mathf.Log(zoomGoal), k));
                if (Mathf.Abs(next / zoomGoal - 1f) < .002f) next = zoomGoal;
                cameraScale = next;
                if (zoomAnchored && followedTank == null)
                {
                    // Perspective and the zoom tilt both move the ground under the cursor, so place the
                    // camera, look where the cursor now points and slide the focus back onto the anchor.
                    UpdateCamera();
                    if (GroundPoint(zoomScreen, out var under))
                    {
                        float maxX = Mathf.Max(4f, halfWidth - 4f), maxZ = Mathf.Max(4f, halfDepth - 4f);
                        cameraTarget.x = Mathf.Clamp(cameraTarget.x + zoomAnchor.x - under.x, -maxX, maxX);
                        cameraTarget.z = Mathf.Clamp(cameraTarget.z + zoomAnchor.z - under.z, -maxZ, maxZ);
                    }
                }
                if (next == zoomGoal) (zoomGoal, zoomAnchored) = (-1f, false);
            }
            if (mouse.middleButton.isPressed && !mouse.middleButton.wasPressedThisFrame)
            {
                Vector2 drag = mouse.delta.ReadValue();
                cameraYaw = Mathf.Repeat(cameraYaw + drag.x * .2f, 360f);
                cameraPitch = Mathf.Clamp(cameraPitch - drag.y * .2f, MinCameraPitch, MaxCameraPitch);
            }
        }

        private void UpdateCamera()
        {
            if (followedTank != null && followedTank.gameObject.activeSelf) cameraTarget = followedTank.position;
            Vector3 focus = cameraTarget;
            if (followedTank != null || !focusHeightSet)
                (focusHeight, focusHeightSet) = (HeightAt(focus.x, focus.z), true);
            focus.y = focusHeight + (followedTank != null ? 1.75f : 0f);
            var rotation = Quaternion.Euler(ViewPitch, cameraYaw, 0f);
            float distance = cameraScale / Mathf.Tan(FieldOfView * .5f * Mathf.Deg2Rad);
            Vector3 position = focus - rotation * Vector3.forward * distance;
            position.y = Mathf.Max(position.y, HeightAt(position.x, position.z) + 1.5f);
            matchCamera.fieldOfView = FieldOfView;
            // Not used by a perspective camera: kept as "metres of half view height at the focus" for the
            // HUD pieces that size lines in screen pixels (rings, ranges, order marks, tracers, shadows).
            matchCamera.orthographicSize = cameraScale;
            matchCamera.farClipPlane = distance + 2.2f * Mathf.Max(halfWidth, halfDepth) * 2f;
            matchCamera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(focus - position));
        }

        // Check hook: the same as wheel zoom towards a screen point (anchored when zooming in).
        internal void TestZoom(float goal, Vector2 screen)
        {
            followedTank = null;
            zoomGoal = Mathf.Max(MinCameraScale, goal);
            zoomAnchored = goal < cameraScale && GroundPoint(screen, out zoomAnchor);
            zoomScreen = screen;
        }

        // Close in, the view leans towards the horizon (up to ZoomTilt); from mid zoom out it is the set pitch.
        private float ViewPitch
        {
            get
            {
                if (followedTank != null) return cameraPitch;
                float t = Mathf.InverseLerp(Mathf.Log(MinCameraScale), Mathf.Log(MinCameraScale * 7f), Mathf.Log(cameraScale));
                return Mathf.Max(MinCameraPitch, cameraPitch - ZoomTilt * (1f - Mathf.SmoothStep(0f, 1f, t)));
            }
        }

        private void Pose()
        {
            for (int i = 0; i < vehicles.Length; i++)
            {
                Sample[] samples = route.tracks[i].samples;
                int frame = Mathf.Min((int)(elapsed * SampleRate), samples.Length - 2);
                Sample a = samples[frame], b = samples[frame + 1];
                float blend = Mathf.InverseLerp(a.time, b.time, elapsed);
                float x = Mathf.Lerp(a.x, b.x, blend), z = Mathf.Lerp(a.y, b.y, blend);
                SeatTank(vehicles[i], x, z, Mathf.LerpAngle(a.heading, b.heading, blend));
            }
        }

        private Vector3[] LeadTrack(Sample[] samples)
        {
            var points = new Vector3[samples.Length];
            leadDistance = 0f;
            for (int i = 0; i < points.Length; i++)
            {
                Sample sample = samples[i];
                points[i] = new Vector3(sample.x, HeightAt(sample.x, sample.y) + .28f, sample.y);
                if (i > 0)
                    leadDistance += Vector2.Distance(new Vector2(sample.x, sample.y),
                        new Vector2(samples[i - 1].x, samples[i - 1].y));
            }
            return points;
        }

        private float HeightAt(float x, float z) => HeightIn(terrainData.heights, x, z);

        private float HeightIn(float[] heights, float x, float z)
        {
            float column = Mathf.Clamp((x + halfWidth) / terrainData.grid, 0f, heightColumns - 1f);
            float row = Mathf.Clamp((z + halfDepth) / terrainData.grid, 0f, heightRows - 1f);
            int c = Mathf.Min((int)column, heightColumns - 2), r = Mathf.Min((int)row, heightRows - 2);
            int a = r * heightColumns + c, b = a + heightColumns;
            float u = column - c, v = row - r;
            // The terrain mesh splits each quad along the southwest-to-northeast diagonal.
            return u >= v
                ? (1f - u) * heights[a] + (u - v) * heights[a + 1] + v * heights[b + 1]
                : (1f - v) * heights[a] + (v - u) * heights[b] + u * heights[b + 1];
        }

        private void ReadMeshes(string key, Transform parent, Texture2D firstTexture, bool hideIron = false,
            Func<string, Color, Material> surface = null)
        {
            var source = Resources.Load<TextAsset>(Assets + key);
            using var stream = new MemoryStream(source.bytes);
            using var input = new BinaryReader(stream);
            int count = input.ReadInt32();
            Material sharedGround = null;
            bool sharedScanned = false;
            for (int i = 0; i < count; i++)
            {
                string name = Encoding.UTF8.GetString(input.ReadBytes(input.ReadInt32()));
                Color color = new(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                float metallic = input.ReadSingle(), smoothness = input.ReadSingle();
                int vertexCount = input.ReadInt32(), indexCount = input.ReadInt32();
                if (hideIron && name.StartsWith("Bijih besi", StringComparison.Ordinal))
                {
                    stream.Seek((vertexCount * 8L + indexCount) * sizeof(float), SeekOrigin.Current);
                    continue;
                }
                bool ground = firstTexture != null && (i == 0 || name.StartsWith("Medan", StringComparison.Ordinal));
                Material material;
                bool needsTangents = false;
                if (ground)
                {
                    if (sharedGround == null)
                    {
                        var scanned = terrainData.scannedSurface ? ScannedGroundMaterial() : null;
                        sharedScanned = scanned != null;
                        sharedGround = scanned ?? surface?.Invoke(name, color) ?? Material(color, metallic, smoothness);
                        if (scanned == null) sharedGround.SetTexture("_BaseMap", firstTexture);
                    }
                    material = sharedGround;
                    needsTangents = sharedScanned;
                }
                else
                {
                    material = surface?.Invoke(name, color) ?? Material(color, metallic, smoothness);
                    needsTangents = surface != null && name == "ore";
                }
                var vertices = new Vector3[vertexCount];
                var normals = new Vector3[vertexCount];
                var uv = new Vector2[vertexCount];
                for (int j = 0; j < vertexCount; j++)
                {
                    vertices[j] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                    normals[j] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                    uv[j] = new Vector2(input.ReadSingle(), input.ReadSingle());
                }
                var triangles = new int[indexCount];
                for (int j = 0; j < indexCount; j++) triangles[j] = input.ReadInt32();
                var mesh = new Mesh { name = name, indexFormat = vertexCount > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                assets.Add(mesh);
                mesh.vertices = vertices;
                mesh.normals = normals;
                mesh.uv = uv;
                mesh.triangles = triangles;
                if (needsTangents) mesh.RecalculateTangents();
                var item = new GameObject(name);
                item.transform.SetParent(parent, false);
                item.AddComponent<MeshFilter>().sharedMesh = mesh;
                item.AddComponent<MeshRenderer>().sharedMaterial = material;
                if (ground)
                {
                    var collider = item.AddComponent<MeshCollider>();
                    collider.sharedMesh = mesh;
                    groundColliders.Add(collider);
                }
            }
        }

        // Maps from the map editor (MapDocument): terrain from the height grid, kit layers, kit flora.
        private bool BuildEditorMap()
        {
            if (mapKey == "galangan") return false;
            string path = Assets + mapKey + "/";
            var splat1 = Resources.Load<Texture2D>(path + "Splat1");
            var splat2 = Resources.Load<Texture2D>(path + "Splat2");
            if (splat1 == null || splat2 == null) return false;
            var material = MapKit.TerrainMaterial(splat1, splat2, mapKey);
            if (material == null) return false;
            assets.Add(material);
            groundChunks = new MapTerrainChunks(transform, terrainData.width, terrainData.depth, terrainData.grid,
                terrainData.heights, material, true);
            ground = new BuildingGround(terrainData.width, terrainData.depth, terrainData.grid, terrainData.heights);
            groundColliders.AddRange(groundChunks.Colliders);
            assets.AddRange(groundChunks.Meshes);
            var instances = Resources.Load<TextAsset>(path + "Instances");
            var flora = instances == null ? new List<FloraInstance>() : FloraInstance.Read(instances.bytes, out _);
            kitFlora = FloraRenderer.Attach(gameObject, flora, HeightAt, () => matchCamera);
            battlefield = Battlefield.Attach(transform, mapKey, terrainData.width, terrainData.depth, HeightAt, groundChunks);
            return true;
        }

        private Material ScannedGroundMaterial()
        {
            string path = Assets + mapKey + "/";
            // Puncak Hijau: the Blender ground material (photo layers + 25 cm land-cover masks), see puncak_unity_detail.py.
            var detailShader = Resources.Load<Shader>(path + "PuncakTerrain");
            if (detailShader != null && detailShader.isSupported)
            {
                string[] detailNames = { "GrassA", "GrassAN", "GrassAR", "GrassB", "GrassBN", "GrassBR", "Soil", "SoilN",
                    "Sand", "SandN", "Stones", "Rocks", "Ledge", "Mask1", "Mask2" };
                var detailMaterial = new Material(detailShader);
                bool complete = true;
                foreach (string name in detailNames)
                {
                    var texture = Resources.Load<Texture2D>(path + "Detail/" + name);
                    if (texture == null) { complete = false; break; }
                    detailMaterial.SetTexture("_" + name, texture);
                }
                if (complete)
                {
                    assets.Add(detailMaterial);
                    return detailMaterial;
                }
                Destroy(detailMaterial);
            }
            var greenShader = Resources.Load<Shader>(path + "GreenTerrain");
            if (greenShader != null && greenShader.isSupported)
            {
                string[] greenNames = { "GrassSurface", "DirtSurface", "RockSurface", "GrassNormal", "DirtNormal", "RockNormal", "SurfaceMask" };
                var greenTextures = new Texture2D[greenNames.Length];
                bool ok = true;
                for (int i = 0; i < greenNames.Length; i++)
                {
                    greenTextures[i] = Resources.Load<Texture2D>(path + greenNames[i]);
                    if (greenTextures[i] == null) { ok = false; break; }
                }
                if (ok)
                {
                    var greenMaterial = new Material(greenShader);
                    for (int i = 0; i < greenNames.Length; i++) greenMaterial.SetTexture("_" + greenNames[i], greenTextures[i]);
                    assets.Add(greenMaterial);
                    return greenMaterial;
                }
            }
            var shader = Resources.Load<Shader>(path + "WadiTerrain");
            if (shader == null || !shader.isSupported) return null;
            string[] names = { "SandSurface", "MudSurface", "SandNormal", "MudNormal", "SurfaceMask" };
            var textures = new Texture2D[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                textures[i] = Resources.Load<Texture2D>(path + names[i]);
                if (textures[i] == null) return null;
            }
            var material = new Material(shader);
            for (int i = 0; i < names.Length; i++) material.SetTexture("_" + names[i], textures[i]);
            assets.Add(material);
            return material;
        }

        private Material Material(Color color, float metallic, float smoothness)
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Metallic", metallic);
            material.SetFloat("_Smoothness", smoothness);
            assets.Add(material);
            return material;
        }

        private static void Cube(Transform parent, Vector3 position, Vector3 size, Material material)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.transform.SetParent(parent, false);
            cube.transform.position = position;
            cube.transform.localScale = size;
            Destroy(cube.GetComponent<BoxCollider>());
            cube.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        private void OnDestroy()
        {
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
            if (cursorNormal != null) Destroy(cursorNormal);
            if (cursorMove != null) Destroy(cursorMove);
            live?.Dispose();
            groundChunks?.StopCooking();
            foreach (var asset in assets) Destroy(asset);
        }
    }
}

