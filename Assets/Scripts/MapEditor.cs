using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using Random = System.Random;

namespace Rts.Ui
{
    // Dev-only map editor (IMGUI). Kit from Blender (MapKit), maps saved as MapDocument.
    internal sealed class MapEditor : MonoBehaviour
    {
        private enum Tool { Height, Paint, Flora, Start, Deposit }
        private enum HeightMode { Raise, Lower, Smooth, Flatten, Set, Roughen }
        private enum Symmetry { None, Rotate, MirrorX, MirrorZ }

        private const int Tile = 64;
        private const float SlopeLimit = 28f; // Recoil movedefs (rts-pc-v3 gamedata), vehicles and robots
        private const float StartClear = 36f, DepositClear = 12f;
        private static readonly Color[] TeamColors =
        {
            new(.25f, .65f, 1f), new(1f, .24f, .18f), new(.10f, .80f, .72f), new(1f, .56f, .14f),
            new(.98f, .84f, .22f), new(.62f, .40f, .98f), new(1f, .45f, .72f), new(.93f, .94f, .96f)
        };
        private static readonly string[] ToolNames = { "Tinggi", "Cat", "Flora", "Start", "Deposit" };
        private static readonly string[] HeightNames = { "Naik", "Turun", "Halus", "Ratakan", "Set", "Kasar" };
        private static readonly string[] SymmetryNames = { "Bebas", "Putar 180°", "Cermin X", "Cermin Z" };

        private Action<string> onClose;
        private MapDocument map;
        private Camera view;
        private MapTerrainChunks terrain;
        private Material terrainMaterial;
        private Texture2D splatTexture1, splatTexture2;
        private FloraRenderer flora;
        private Battlefield battlefield;
        private GameObject markers;
        private readonly List<UnityEngine.Object> owned = new();

        // Camera
        private Vector3 target;
        private float yaw, pitch = 55f, scale = 160f;
        private bool topView;

        // Tools
        private Tool tool = Tool.Paint;
        private HeightMode heightMode = HeightMode.Raise;
        private Symmetry symmetry = Symmetry.Rotate;
        private float radius = 14f, strength = .5f, setHeight = 12f, density = .6f;
        private int layer = 3, startSlot;
        private bool[] floraEnabled;
        private bool floraErase, depositRemove, slopeOverlay, hideFlora, keepRoadsClear = true;
        private float flattenHeight, floraTimer, floraRebuildTimer;
        private bool stroking, hasCursor;
        private Vector3 cursor;
        private readonly Random rng = new();

        // Splat upload
        private readonly HashSet<int> dirtyTiles = new();
        private readonly List<Texture2D> stages = new();
        private readonly Color32[] tilePixels = new Color32[Tile * Tile];

        // Flora spacing grid
        private readonly Dictionary<long, List<int>> floraGrid = new();
        private const float FloraCell = 8f;

        // Undo
        private sealed class Step
        {
            internal float[] Heights;
            internal Dictionary<int, (Color32[] A, Color32[] B)> Tiles;
            internal List<FloraInstance> Flora;
            internal Vector2?[] Starts;
            internal List<Vector2> Iron;
        }
        private readonly List<Step> undo = new();
        private Step current;

        // UI state
        private string keyField = "", titleField = "", status = "", confirm;
        private bool showOpen, unsaved;
        private List<string> openable = new();
        private Vector2 issueScroll, logScroll, panelScroll;
        private readonly List<(string Text, Vector2 Where, bool Error)> issues = new();
        private bool validated;
        private float uiScale = 1f;
        private Rect panelRect;
        private GUIStyle swatchStyle;
        private Texture2D[] swatches;

        // Recoil path test
        private Process test;
        private readonly ConcurrentQueue<string> testOutput = new();
        private readonly List<string> testLog = new();
        private string testResult;

        internal static MapEditor Open(Action<string> onClose)
        {
            var host = new GameObject("Map editor");
            var editor = host.AddComponent<MapEditor>();
            editor.onClose = onClose;
            return editor;
        }

        private void Start()
        {
            if (!MapKit.Available)
            {
                status = "Kit belum ada: jalankan python Tools/kit_peta.py export";
                return;
            }
            floraEnabled = new bool[MapKit.FloraTypes.Length];
            for (int i = 0; i < floraEnabled.Length; i++) floraEnabled[i] = MapKit.FloraTypes[i].kind == "tree";
            swatches = new Texture2D[MapKit.LayerCount];
            for (int i = 0; i < swatches.Length; i++)
            {
                swatches[i] = new Texture2D(1, 1);
                swatches[i].SetPixel(0, 0, MapKit.LayerColor(i).gamma * 1.6f);
                swatches[i].Apply();
                owned.Add(swatches[i]);
            }
            var cameraHost = new GameObject("Map editor camera");
            cameraHost.transform.SetParent(transform, false);
            view = cameraHost.AddComponent<Camera>();
            view.depth = 99;
            view.orthographic = true;
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = new Color(.11f, .14f, .13f);
            view.nearClipPlane = .3f;
            view.farClipPlane = 8000f;
            cameraHost.AddComponent<RtsGraphics>();
            openable = MapDocument.EditorMaps();
            string last = PlayerPrefs.GetString("MapEditor.last", "");
            if (openable.Contains(last)) LoadMap(last);
            else NewMap(768, 768);
        }

        // ---------------------------------------------------------------- map lifetime

        private void NewMap(int width, int depth)
        {
            string key = "peta" + DateTime.Now.ToString("MMddHHmm");
            Show(MapDocument.CreateNew(key, "Peta Baru " + DateTime.Now.ToString("dd-MM HH.mm"), width, depth));
            unsaved = true;
            status = $"Peta baru {width} × {depth} m (belum disimpan)";
        }

        private void LoadMap(string key)
        {
            try
            {
                Show(MapDocument.Load(key));
                unsaved = false;
                status = $"Dibuka: {map.Title} ({map.Width} × {map.Depth} m, {map.Flora.Count} flora)";
                PlayerPrefs.SetString("MapEditor.last", key);
            }
            catch (Exception exception)
            {
                status = "Gagal membuka " + key + ": " + exception.Message;
                if (map == null) NewMap(768, 768);
            }
        }

        private void Show(MapDocument document)
        {
            Clear();
            map = document;
            if (map.Key == MapKit.CinderReachKey) symmetry = Symmetry.MirrorX;
            keyField = map.Key;
            titleField = map.Title;
            undo.Clear();
            issues.Clear();
            validated = false;
            splatTexture1 = SplatTexture(map.Splat1, "Splat1");
            splatTexture2 = SplatTexture(map.Splat2, "Splat2");
            terrainMaterial = MapKit.TerrainMaterial(splatTexture1, splatTexture2, map.Key);
            if (terrainMaterial == null)
            {
                status = "Shader MapTerrain tidak ada / tidak didukung.";
                terrainMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            }
            owned.Add(terrainMaterial);
            terrain = new MapTerrainChunks(transform, map.Width, map.Depth, MapDocument.Grid, map.Heights, terrainMaterial, false);
            flora = FloraRenderer.Attach(gameObject, map.Flora, map.HeightAt, () => view);
            battlefield = Battlefield.Attach(transform, map.Key, map.Width, map.Depth, map.HeightAt, terrain);
            view.GetComponent<RtsGraphics>().Apply(Daylight.Of(map.Key));
            flora.Visible = !hideFlora;
            RebuildFloraGrid();
            RebuildMarkers();
            FrameMap();
        }

        private Texture2D SplatTexture(Color32[] pixels, string name)
        {
            var texture = new Texture2D(map.SplatWidth, map.SplatHeight, TextureFormat.RGBA32, false, true)
            {
                name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        private void Clear()
        {
            if (battlefield != null) Destroy(battlefield.gameObject);
            terrain?.Destroy();
            terrain = null;
            if (flora != null) Destroy(flora);
            flora = null;
            if (markers != null) Destroy(markers);
            if (splatTexture1 != null) Destroy(splatTexture1);
            if (splatTexture2 != null) Destroy(splatTexture2);
            if (terrainMaterial != null) Destroy(terrainMaterial);
            owned.Remove(terrainMaterial);
            dirtyTiles.Clear();
        }

        private void Save()
        {
            string key = keyField.Trim().ToLowerInvariant();
            if (!MapDocument.ValidKey(key))
            {
                status = "Kunci peta: huruf kecil/angka, 2–24 karakter, diawali huruf.";
                return;
            }
            if (key is "galangan" or "wadi" or "pasir" or "puncak")
            {
                status = $"'{key}' peta bawaan, pakai kunci lain.";
                return;
            }
            if (key != map.Key && Directory.Exists(Path.Combine(MapDocument.MapsFolder, key)) && confirm != "save:" + key)
            {
                confirm = "save:" + key;
                status = $"Folder '{key}' sudah ada. Klik Simpan sekali lagi untuk menimpa.";
                return;
            }
            confirm = null;
            map.Key = key;
            MapKit.SetTerrainStyle(terrainMaterial, map.Key);
            map.Title = SafeTitle(titleField);
            titleField = map.Title;
            if (!map.Starts[0].HasValue || !map.Starts[1].HasValue)
                status = "Peringatan: start 1 dan 2 belum ada. Tetap disimpan.";
            try
            {
                var watch = Stopwatch.StartNew();
                map.Save();
                unsaved = false;
                PlayerPrefs.SetString("MapEditor.last", key);
                openable = MapDocument.EditorMaps();
                status = $"Tersimpan {DateTime.Now:HH.mm.ss} ({watch.ElapsedMilliseconds} ms): {key}";
            }
            catch (Exception exception)
            {
                status = "Gagal menyimpan: " + exception.Message;
            }
        }

        private static string SafeTitle(string title)
        {
            var clean = new System.Text.StringBuilder();
            foreach (char c in title.Trim())
                if (char.IsLetterOrDigit(c) || c == ' ' || c == '-') clean.Append(c);
            return clean.Length == 0 ? "Peta" : clean.ToString();
        }

        private void Close(bool play)
        {
            if (unsaved && !play && confirm != "close")
            {
                confirm = "close";
                status = "Ada perubahan belum disimpan. Klik Menu sekali lagi untuk keluar tanpa simpan.";
                return;
            }
            if (play)
            {
                Save();
                if (unsaved) return;
            }
            string key = map?.Key;
            Destroy(gameObject);
            onClose?.Invoke(play ? key : null);
        }

        private void OnDestroy()
        {
            Clear();
            foreach (var stage in stages) Destroy(stage);
            foreach (var item in owned) if (item != null) Destroy(item);
            if (test != null && !test.HasExited)
            {
                try { test.Kill(); } catch (InvalidOperationException) { }
            }
            test?.Dispose();
        }

        // ---------------------------------------------------------------- camera and input

        private void FrameMap()
        {
            target = Vector3.zero;
            scale = Mathf.Max(map.Width, map.Depth) * .55f;
            yaw = 0f;
        }

        private bool PointerOverPanel(Vector2 mouse) =>
            panelRect.Contains(new Vector2(mouse.x, Screen.height - mouse.y));

        private void Update()
        {
            if (map == null || view == null) return;
            PumpTest();
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
            bool typing = GUIUtility.keyboardControl != 0;
            if (keyboard != null && !typing) Shortcuts(keyboard, dt);

            Vector2 pointer = mouse?.position.ReadValue() ?? Vector2.zero;
            bool overPanel = PointerOverPanel(pointer);
            if (mouse != null)
            {
                float scroll = mouse.scroll.ReadValue().y;
                if (!overPanel && Mathf.Abs(scroll) > .01f)
                {
                    bool alt = keyboard != null && (keyboard.altKey.isPressed || keyboard.leftCtrlKey.isPressed);
                    if (alt) radius = Mathf.Clamp(radius * Mathf.Pow(1.12f, Mathf.Sign(scroll)), 1f, 120f);
                    else
                    {
                        float before = scale;
                        scale = Mathf.Clamp(scale * Mathf.Pow(1.18f, -Mathf.Sign(scroll)), 8f, Mathf.Max(map.Width, map.Depth) * .75f);
                        if (scroll > 0 && Pick(pointer, out var anchor))
                        {
                            target.x = anchor.x + (target.x - anchor.x) * scale / before;
                            target.z = anchor.z + (target.z - anchor.z) * scale / before;
                        }
                    }
                }
                if (mouse.rightButton.isPressed && !mouse.rightButton.wasPressedThisFrame)
                {
                    Vector2 delta = mouse.delta.ReadValue();
                    float perPixel = 2f * scale / Screen.height;
                    var right = Quaternion.Euler(0, yaw, 0) * Vector3.right;
                    var forward = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
                    target -= (right * delta.x + forward * delta.y / Mathf.Max(.3f, Mathf.Sin(pitch * Mathf.Deg2Rad))) * perPixel;
                }
                if (mouse.middleButton.isPressed && !mouse.middleButton.wasPressedThisFrame)
                {
                    Vector2 delta = mouse.delta.ReadValue();
                    yaw = Mathf.Repeat(yaw + delta.x * .25f, 360f);
                    if (!topView) pitch = Mathf.Clamp(pitch - delta.y * .2f, 20f, 89f);
                }
            }
            target.x = Mathf.Clamp(target.x, -map.Width * .5f, map.Width * .5f);
            target.z = Mathf.Clamp(target.z, -map.Depth * .5f, map.Depth * .5f);
            PlaceCamera();

            // Clicking the map releases the IMGUI text field focus so WASD moves the camera again.
            if (mouse != null && mouse.leftButton.wasPressedThisFrame && !overPanel) GUIUtility.keyboardControl = 0;
            hasCursor = !overPanel && Pick(pointer, out cursor);
            bool pressed = mouse != null && mouse.leftButton.wasPressedThisFrame && hasCursor;
            bool held = mouse != null && mouse.leftButton.isPressed;
            if (pressed) BeginStroke(keyboard);
            if (stroking && held && hasCursor) Brush(dt, keyboard);
            if (stroking && (!held || mouse == null)) EndStroke();

            UploadTiles();
            UpdateBrushCursor();
        }

        private void Shortcuts(Keyboard keyboard, float dt)
        {
            float x = (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed ? 1f : 0f)
                - (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ? 1f : 0f);
            float z = (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ? 1f : 0f)
                - (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ? 1f : 0f);
            bool ctrl = keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed;
            if (!ctrl && (x != 0f || z != 0f))
                target += Quaternion.Euler(0f, yaw, 0f) * new Vector3(x, 0f, z).normalized * (scale * 1.1f * dt);
            if (keyboard.qKey.isPressed) yaw = Mathf.Repeat(yaw - 90f * dt, 360f);
            if (keyboard.eKey.isPressed) yaw = Mathf.Repeat(yaw + 90f * dt, 360f);
            if (ctrl && keyboard.zKey.wasPressedThisFrame) Undo();
            if (ctrl && keyboard.sKey.wasPressedThisFrame) Save();
            if (keyboard.tKey.wasPressedThisFrame) topView = !topView;
            if (keyboard.fKey.wasPressedThisFrame) FrameMap();
            if (keyboard.leftBracketKey.wasPressedThisFrame) radius = Mathf.Max(1f, radius / 1.2f);
            if (keyboard.rightBracketKey.wasPressedThisFrame) radius = Mathf.Min(120f, radius * 1.2f);
            if (keyboard.digit1Key.wasPressedThisFrame) tool = Tool.Height;
            if (keyboard.digit2Key.wasPressedThisFrame) tool = Tool.Paint;
            if (keyboard.digit3Key.wasPressedThisFrame) tool = Tool.Flora;
            if (keyboard.digit4Key.wasPressedThisFrame) tool = Tool.Start;
            if (keyboard.digit5Key.wasPressedThisFrame) tool = Tool.Deposit;
        }

        private void PlaceCamera()
        {
            float p = topView ? 89.9f : pitch;
            var focus = new Vector3(target.x, map.HeightAt(target.x, target.z), target.z);
            var rotation = Quaternion.Euler(p, yaw, 0f);
            // Same distance as the game camera: RtsGraphics fits shadows and haze to it.
            float distance = Mathf.Max(11f, scale * Mathf.Max(1.95f, 1.1f / Mathf.Sin(p * Mathf.Deg2Rad)));
            Vector3 position = focus - rotation * Vector3.forward * distance;
            position.y = Mathf.Max(position.y, map.HeightAt(position.x, position.z) + .7f);
            view.orthographicSize = scale;
            view.transform.SetPositionAndRotation(position, Quaternion.LookRotation(focus - position));
        }

        // Ray-march the height field (no colliders, so painting heights stays cheap).
        private bool Pick(Vector2 screen, out Vector3 point)
        {
            point = default;
            var ray = view.ScreenPointToRay(screen);
            float t = 0f, step = 1f;
            Vector3 previous = ray.origin;
            for (int i = 0; i < 4000 && t < 9000f; i++)
            {
                Vector3 p = ray.origin + ray.direction * t;
                float above = p.y - map.HeightAt(p.x, p.z);
                if (above <= 0f)
                {
                    Vector3 a = previous, b = p;
                    for (int k = 0; k < 12; k++)
                    {
                        Vector3 m = (a + b) * .5f;
                        if (m.y - map.HeightAt(m.x, m.z) > 0f) a = m; else b = m;
                    }
                    point = (a + b) * .5f;
                    return Mathf.Abs(point.x) <= map.Width * .5f && Mathf.Abs(point.z) <= map.Depth * .5f;
                }
                previous = p;
                step = Mathf.Clamp(above * .6f, .25f, 12f);
                t += step;
            }
            return false;
        }

        private void UpdateBrushCursor()
        {
            if (terrainMaterial == null) return;
            float shown = tool switch { Tool.Start => StartClear, Tool.Deposit => 8f, _ => radius };
            terrainMaterial.SetVector("_Brush", new Vector4(cursor.x, cursor.z, shown, hasCursor ? 1f : 0f));
            terrainMaterial.SetColor("_BrushColor", tool switch
            {
                Tool.Start => TeamColors[startSlot],
                Tool.Deposit => new Color(1f, .62f, .2f),
                Tool.Flora when floraErase => new Color(1f, .3f, .25f),
                _ => new Color(1f, .88f, .35f),
            });
            terrainMaterial.SetVector("_Slope", new Vector4(slopeOverlay ? 1f : 0f, Mathf.Cos(SlopeLimit * Mathf.Deg2Rad)));
        }

        // ---------------------------------------------------------------- symmetry

        private Vector2 Mirror(Vector2 p) => symmetry switch
        {
            Symmetry.Rotate => -p,
            Symmetry.MirrorX => new Vector2(-p.x, p.y),
            Symmetry.MirrorZ => new Vector2(p.x, -p.y),
            _ => p,
        };

        private Quaternion Mirror(Quaternion q) => symmetry switch
        {
            Symmetry.Rotate => Quaternion.Euler(0f, 180f, 0f) * q,
            Symmetry.MirrorX => new Quaternion(q.x, -q.y, -q.z, q.w),
            Symmetry.MirrorZ => new Quaternion(-q.x, -q.y, q.z, q.w),
            _ => q,
        };

        // Grid cell (column, row) of an n x m lattice mirrored the same way.
        private (int, int) Mirror(int c, int r, int columns, int rows) => symmetry switch
        {
            Symmetry.Rotate => (columns - 1 - c, rows - 1 - r),
            Symmetry.MirrorX => (columns - 1 - c, r),
            Symmetry.MirrorZ => (c, rows - 1 - r),
            _ => (c, r),
        };

        // ---------------------------------------------------------------- strokes

        private void BeginStroke(Keyboard keyboard)
        {
            stroking = true;
            confirm = null;
            current = new Step();
            bool shift = keyboard != null && keyboard.shiftKey.isPressed;
            switch (tool)
            {
                case Tool.Height:
                    current.Heights = (float[])map.Heights.Clone();
                    flattenHeight = heightMode == HeightMode.Set ? setHeight : map.HeightAt(cursor.x, cursor.z);
                    break;
                case Tool.Paint:
                    current.Tiles = new Dictionary<int, (Color32[], Color32[])>();
                    break;
                case Tool.Flora:
                    current.Flora = new List<FloraInstance>(map.Flora);
                    floraTimer = 0f;
                    break;
                case Tool.Start:
                    current.Starts = (Vector2?[])map.Starts.Clone();
                    PlaceStart(new Vector2(cursor.x, cursor.z));
                    break;
                case Tool.Deposit:
                    current.Iron = new List<Vector2>(map.Iron);
                    if (depositRemove || shift) RemoveDeposit(new Vector2(cursor.x, cursor.z));
                    else AddDeposit(new Vector2(cursor.x, cursor.z));
                    break;
            }
            PushUndo(current);
        }

        private void EndStroke()
        {
            stroking = false;
            if (tool == Tool.Height) flora.MarkDirty();
            if (tool == Tool.Flora) RebuildFloraGrid();
            validated = false;
        }

        private void PushUndo(Step step)
        {
            undo.Add(step);
            if (undo.Count > 40) undo.RemoveAt(0);
            unsaved = true;
        }

        private void Undo()
        {
            if (undo.Count == 0) { status = "Tidak ada yang bisa di-undo."; return; }
            var step = undo[^1];
            undo.RemoveAt(undo.Count - 1);
            if (step.Heights != null)
            {
                Array.Copy(step.Heights, map.Heights, map.Heights.Length);
                terrain.Rebuild(0, 0, map.Columns - 1, map.Rows - 1);
                flora.MarkDirty();
            }
            if (step.Tiles != null)
                foreach (var pair in step.Tiles)
                {
                    WriteTile(pair.Key, pair.Value.A, map.Splat1);
                    WriteTile(pair.Key, pair.Value.B, map.Splat2);
                    dirtyTiles.Add(pair.Key);
                }
            if (step.Flora != null)
            {
                map.Flora = step.Flora;
                flora.SetInstances(map.Flora);
                RebuildFloraGrid();
            }
            if (step.Starts != null)
            {
                Array.Copy(step.Starts, map.Starts, 4);
                RebuildMarkers();
            }
            if (step.Iron != null)
            {
                map.Iron.Clear();
                map.Iron.AddRange(step.Iron);
                RebuildMarkers();
            }
            validated = false;
            status = $"Undo ({undo.Count} tersisa)";
        }

        private void Brush(float dt, Keyboard keyboard)
        {
            switch (tool)
            {
                case Tool.Height:
                    HeightBrush(dt);
                    floraRebuildTimer -= dt;
                    if (floraRebuildTimer <= 0f) { flora.MarkDirty(); floraRebuildTimer = .2f; }
                    break;
                case Tool.Paint:
                    PaintBrush(dt);
                    break;
                case Tool.Flora:
                    floraTimer -= dt;
                    if (floraTimer > 0f) break;
                    floraTimer = .05f;
                    bool erase = floraErase || (keyboard != null && keyboard.shiftKey.isPressed);
                    if (erase) EraseFlora(new Vector2(cursor.x, cursor.z));
                    else ScatterFlora(new Vector2(cursor.x, cursor.z));
                    break;
            }
        }

        private static float Falloff(float distance, float r)
        {
            float t = distance / r;
            if (t >= 1f) return 0f;
            float s = 1f - t * t;
            return s * s;
        }

        private void HeightBrush(float dt)
        {
            int columns = map.Columns, rows = map.Rows;
            float half = map.Width * .5f, halfDepth = map.Depth * .5f;
            int c0 = Mathf.Max(0, Mathf.FloorToInt((cursor.x - radius + half) / MapDocument.Grid));
            int c1 = Mathf.Min(columns - 1, Mathf.CeilToInt((cursor.x + radius + half) / MapDocument.Grid));
            int r0 = Mathf.Max(0, Mathf.FloorToInt((cursor.z - radius + halfDepth) / MapDocument.Grid));
            int r1 = Mathf.Min(rows - 1, Mathf.CeilToInt((cursor.z + radius + halfDepth) / MapDocument.Grid));
            float[] h = map.Heights;
            float[] before = null;
            if (heightMode == HeightMode.Smooth)
            {
                before = new float[(c1 - c0 + 3) * (r1 - r0 + 3)];
                for (int r = r0 - 1; r <= r1 + 1; r++)
                for (int c = c0 - 1; c <= c1 + 1; c++)
                    before[(r - r0 + 1) * (c1 - c0 + 3) + (c - c0 + 1)] =
                        h[Mathf.Clamp(r, 0, rows - 1) * columns + Mathf.Clamp(c, 0, columns - 1)];
            }
            float rate = strength * 8f * dt; // metres per second at full strength
            for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
            {
                float x = c * MapDocument.Grid - half, z = r * MapDocument.Grid - halfDepth;
                float f = Falloff(Mathf.Sqrt((x - cursor.x) * (x - cursor.x) + (z - cursor.z) * (z - cursor.z)), radius);
                if (f <= 0f) continue;
                int i = r * columns + c;
                switch (heightMode)
                {
                    case HeightMode.Raise: h[i] += rate * f; break;
                    case HeightMode.Lower: h[i] -= rate * f; break;
                    case HeightMode.Smooth:
                    {
                        int w = c1 - c0 + 3, k = (r - r0 + 1) * w + (c - c0 + 1);
                        float average = (before[k - w - 1] + before[k - w] + before[k - w + 1] + before[k - 1] + before[k]
                            + before[k + 1] + before[k + w - 1] + before[k + w] + before[k + w + 1]) / 9f;
                        h[i] = Mathf.Lerp(h[i], average, Mathf.Min(1f, f * strength * 12f * dt));
                        break;
                    }
                    case HeightMode.Flatten:
                    case HeightMode.Set:
                        h[i] = Mathf.Lerp(h[i], flattenHeight, Mathf.Min(1f, f * strength * 6f * dt));
                        break;
                    case HeightMode.Roughen:
                        h[i] += (Mathf.PerlinNoise(x * .09f + 31.7f, z * .09f + 11.3f) - .5f) * rate * f * 2f
                              + (Mathf.PerlinNoise(x * .31f + 7.1f, z * .31f + 3.9f) - .5f) * rate * f * .8f;
                        break;
                }
                h[i] = Mathf.Clamp(h[i], MapDocument.MinHeight, MapDocument.MaxHeight);
            }
            if (symmetry != Symmetry.None)
            {
                for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    var (mc, mr) = Mirror(c, r, columns, rows);
                    h[mr * columns + mc] = h[r * columns + c];
                }
                var (a, b) = Mirror(c0, r0, columns, rows);
                var (d, e) = Mirror(c1, r1, columns, rows);
                terrain.Rebuild(Mathf.Min(a, d), Mathf.Min(b, e), Mathf.Max(a, d), Mathf.Max(b, e));
            }
            terrain.Rebuild(c0, r0, c1, r1);
            unsaved = true;
        }

        private int TilesX => map.SplatWidth / Tile;

        private void TouchTiles(int x0, int y0, int x1, int y1)
        {
            for (int ty = y0 / Tile; ty <= y1 / Tile; ty++)
            for (int tx = x0 / Tile; tx <= x1 / Tile; tx++)
            {
                int key = ty * TilesX + tx;
                dirtyTiles.Add(key);
                if (current?.Tiles == null || current.Tiles.ContainsKey(key)) continue;
                current.Tiles[key] = (ReadTile(key, map.Splat1), ReadTile(key, map.Splat2));
            }
        }

        private Color32[] ReadTile(int key, Color32[] source)
        {
            var copy = new Color32[Tile * Tile];
            int tx = key % TilesX, ty = key / TilesX;
            for (int y = 0; y < Tile; y++)
                Array.Copy(source, (ty * Tile + y) * map.SplatWidth + tx * Tile, copy, y * Tile, Tile);
            return copy;
        }

        private void WriteTile(int key, Color32[] data, Color32[] target)
        {
            int tx = key % TilesX, ty = key / TilesX;
            for (int y = 0; y < Tile; y++)
                Array.Copy(data, y * Tile, target, (ty * Tile + y) * map.SplatWidth + tx * Tile, Tile);
        }

        private void PaintBrush(float dt)
        {
            int ppm = map.SplatPerMeter, sw = map.SplatWidth, sh = map.SplatHeight;
            float half = map.Width * .5f, halfDepth = map.Depth * .5f;
            int x0 = Mathf.Max(0, Mathf.FloorToInt((cursor.x - radius + half) * ppm));
            int x1 = Mathf.Min(sw - 1, Mathf.CeilToInt((cursor.x + radius + half) * ppm));
            int y0 = Mathf.Max(0, Mathf.FloorToInt((cursor.z - radius + halfDepth) * ppm));
            int y1 = Mathf.Min(sh - 1, Mathf.CeilToInt((cursor.z + radius + halfDepth) * ppm));
            if (x0 > x1 || y0 > y1) return;
            TouchTiles(x0, y0, x1, y1);
            Span<float> w = stackalloc float[8];
            Span<int> bytes = stackalloc int[8];
            float rate = strength * 4f * dt;
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float wx = (x + .5f) / ppm - half, wz = (y + .5f) / ppm - halfDepth;
                float f = Falloff(Mathf.Sqrt((wx - cursor.x) * (wx - cursor.x) + (wz - cursor.z) * (wz - cursor.z)), radius);
                if (f <= 0f) continue;
                int i = y * sw + x;
                Color32 a = map.Splat1[i], b = map.Splat2[i];
                w[0] = a.r; w[1] = a.g; w[2] = a.b; w[3] = a.a; w[4] = b.r; w[5] = b.g; w[6] = b.b; w[7] = b.a;
                float sum = 0f;
                for (int k = 0; k < 8; k++) sum += w[k];
                if (sum <= 0f) { w[0] = 1f; sum = 1f; }
                for (int k = 0; k < 8; k++) w[k] /= sum;
                float old = w[layer], next = old + Mathf.Min(1f, rate * f) * (1f - old);
                float keep = old >= .9999f ? 0f : (1f - next) / (1f - old);
                int total = 0;
                for (int k = 0; k < 8; k++)
                {
                    float value = k == layer ? next : w[k] * keep;
                    bytes[k] = Mathf.RoundToInt(value * 255f);
                    total += bytes[k];
                }
                bytes[layer] = Mathf.Clamp(bytes[layer] + 255 - total, 0, 255);
                map.Splat1[i] = new Color32((byte)bytes[0], (byte)bytes[1], (byte)bytes[2], (byte)bytes[3]);
                map.Splat2[i] = new Color32((byte)bytes[4], (byte)bytes[5], (byte)bytes[6], (byte)bytes[7]);
            }
            if (symmetry != Symmetry.None)
            {
                var (a, b) = Mirror(x0, y0, sw, sh);
                var (d, e) = Mirror(x1, y1, sw, sh);
                TouchTiles(Mathf.Min(a, d), Mathf.Min(b, e), Mathf.Max(a, d), Mathf.Max(b, e));
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var (mx, my) = Mirror(x, y, sw, sh);
                    map.Splat1[my * sw + mx] = map.Splat1[y * sw + x];
                    map.Splat2[my * sw + mx] = map.Splat2[y * sw + x];
                }
            }
            unsaved = true;
        }

        // Changed 64 px tiles go to the GPU through small staging textures (no full 4K upload per frame).
        private void UploadTiles()
        {
            if (dirtyTiles.Count == 0) return;
            int used = 0;
            foreach (int key in dirtyTiles)
            {
                int tx = key % TilesX, ty = key / TilesX;
                for (int which = 0; which < 2; which++)
                {
                    if (stages.Count <= used)
                        stages.Add(new Texture2D(Tile, Tile, TextureFormat.RGBA32, false, true));
                    var stage = stages[used++];
                    var source = which == 0 ? map.Splat1 : map.Splat2;
                    for (int y = 0; y < Tile; y++)
                        Array.Copy(source, (ty * Tile + y) * map.SplatWidth + tx * Tile, tilePixels, y * Tile, Tile);
                    stage.SetPixels32(tilePixels);
                    stage.Apply(false);
                    Graphics.CopyTexture(stage, 0, 0, 0, 0, Tile, Tile, which == 0 ? splatTexture1 : splatTexture2, 0, 0,
                        tx * Tile, ty * Tile);
                }
            }
            dirtyTiles.Clear();
        }

        // ---------------------------------------------------------------- flora

        private static long CellKey(int x, int z) => ((long)x << 32) ^ (uint)z;

        private void RebuildFloraGrid()
        {
            floraGrid.Clear();
            for (int i = 0; i < map.Flora.Count; i++) GridAdd(i);
        }

        private void GridAdd(int index)
        {
            var item = map.Flora[index];
            long key = CellKey(Mathf.FloorToInt(item.X / FloraCell), Mathf.FloorToInt(item.Z / FloraCell));
            if (!floraGrid.TryGetValue(key, out var list)) floraGrid[key] = list = new List<int>();
            list.Add(index);
        }

        private bool Crowded(Vector2 p, float spacing)
        {
            int reach = Mathf.CeilToInt(spacing / FloraCell);
            int cx = Mathf.FloorToInt(p.x / FloraCell), cz = Mathf.FloorToInt(p.y / FloraCell);
            for (int z = cz - reach; z <= cz + reach; z++)
            for (int x = cx - reach; x <= cx + reach; x++)
            {
                if (!floraGrid.TryGetValue(CellKey(x, z), out var list)) continue;
                foreach (int i in list)
                {
                    var other = map.Flora[i];
                    float need = Mathf.Min(spacing, MapKit.FloraTypes[other.Type].spacing);
                    if ((new Vector2(other.X, other.Z) - p).sqrMagnitude < need * need) return true;
                }
            }
            return false;
        }

        private bool Allowed(Vector2 p, MapKit.Flora type)
        {
            if (Mathf.Abs(p.x) > map.Width * .5f - 4f || Mathf.Abs(p.y) > map.Depth * .5f - 4f) return false;
            bool tree = type.kind == "tree";
            float slope = Vector3.Angle(Vector3.up, map.NormalAt(p.x, p.y));
            if (slope > (tree ? 26f : 42f)) return false;
            if (keepRoadsClear && map.Weight(MapKit.RoadLayer, p.x, p.y) > .3f) return false;
            if (tree && keepRoadsClear && map.Weight(4, p.x, p.y) > .5f) return false;
            foreach (var start in map.Starts)
                if (start.HasValue && (start.Value - p).sqrMagnitude < StartClear * StartClear) return false;
            foreach (var deposit in map.Iron)
                if ((deposit - p).sqrMagnitude < DepositClear * DepositClear) return false;
            return true;
        }

        private void ScatterFlora(Vector2 centre)
        {
            var kit = MapKit.FloraTypes;
            var choices = new List<int>();
            for (int i = 0; i < kit.Length; i++) if (floraEnabled[i]) choices.Add(i);
            if (choices.Count == 0) { status = "Pilih minimal satu jenis flora."; return; }
            float spacing = 0f;
            foreach (int i in choices) spacing += kit[i].spacing;
            spacing /= choices.Count;
            float area = Mathf.PI * radius * radius;
            int attempts = Mathf.Clamp(Mathf.RoundToInt(area / (spacing * spacing) * density * .06f), 1, 40);
            int added = 0;
            for (int n = 0; n < attempts; n++)
            {
                float angle = (float)rng.NextDouble() * Mathf.PI * 2f, distance = radius * Mathf.Sqrt((float)rng.NextDouble());
                var p = centre + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
                int type = choices[rng.Next(choices.Count)];
                var info = kit[type];
                float gap = info.spacing / Mathf.Max(.25f, Mathf.Sqrt(density));
                if (!Allowed(p, info) || Crowded(p, gap)) continue;
                float s = Mathf.Lerp(info.scaleMin, info.scaleMax, (float)rng.NextDouble());
                var rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                if (info.kind == "rock")
                    rotation *= Quaternion.Euler(((float)rng.NextDouble() - .5f) * 24f, 0f, ((float)rng.NextDouble() - .5f) * 24f);
                var item = new FloraInstance
                {
                    Type = type, X = p.x, Z = p.y, Lift = -info.sink * s, Rotation = rotation, Scale = s,
                    ScaleY = s * Mathf.Lerp(.9f, 1.12f, (float)rng.NextDouble()),
                    ScaleZ = info.kind == "rock" ? s * Mathf.Lerp(.7f, 1.3f, (float)rng.NextDouble()) : s,
                };
                map.Flora.Add(item);
                GridAdd(map.Flora.Count - 1);
                added++;
                if (symmetry == Symmetry.None) continue;
                var mirrored = Mirror(p);
                if ((mirrored - p).sqrMagnitude < gap * gap || Crowded(mirrored, gap * .5f)) continue;
                item.X = mirrored.x;
                item.Z = mirrored.y;
                item.Rotation = Mirror(rotation);
                map.Flora.Add(item);
                GridAdd(map.Flora.Count - 1);
            }
            if (added > 0)
            {
                flora.MarkDirty();
                unsaved = true;
            }
        }

        private void EraseFlora(Vector2 centre)
        {
            var mirrored = Mirror(centre);
            bool any = symmetry != Symmetry.None;
            int before = map.Flora.Count;
            map.Flora.RemoveAll(item =>
            {
                if (!floraEnabled[item.Type]) return false;
                var p = new Vector2(item.X, item.Z);
                return (p - centre).sqrMagnitude < radius * radius || (any && (p - mirrored).sqrMagnitude < radius * radius);
            });
            if (map.Flora.Count == before) return;
            RebuildFloraGrid();
            flora.MarkDirty();
            unsaved = true;
        }

        // ---------------------------------------------------------------- starts and deposits

        private void PlaceStart(Vector2 p)
        {
            map.Starts[startSlot] = p;
            if (symmetry != Symmetry.None) map.Starts[startSlot ^ 1] = Mirror(p);
            RemoveFloraNear(p, StartClear);
            if (symmetry != Symmetry.None) RemoveFloraNear(Mirror(p), StartClear);
            RebuildMarkers();
        }

        private void RemoveFloraNear(Vector2 p, float distance)
        {
            if (current != null && current.Flora == null) current.Flora = new List<FloraInstance>(map.Flora);
            int before = map.Flora.Count;
            map.Flora.RemoveAll(item => MapKit.FloraTypes[item.Type].kind == "tree"
                && (new Vector2(item.X, item.Z) - p).sqrMagnitude < distance * distance);
            if (map.Flora.Count == before) return;
            RebuildFloraGrid();
            flora.MarkDirty();
        }

        private void AddDeposit(Vector2 p)
        {
            map.Iron.Add(p);
            RemoveFloraNear(p, DepositClear);
            if (symmetry != Symmetry.None && (Mirror(p) - p).magnitude > 8f)
            {
                map.Iron.Add(Mirror(p));
                RemoveFloraNear(Mirror(p), DepositClear);
            }
            RebuildMarkers();
        }

        private void RemoveDeposit(Vector2 p)
        {
            int nearest = -1;
            float best = 12f * 12f;
            for (int i = 0; i < map.Iron.Count; i++)
            {
                float d = (map.Iron[i] - p).sqrMagnitude;
                if (d < best) (best, nearest) = (d, i);
            }
            if (nearest < 0) return;
            var removed = map.Iron[nearest];
            map.Iron.RemoveAt(nearest);
            if (symmetry != Symmetry.None)
            {
                var twin = Mirror(removed);
                int match = map.Iron.FindIndex(q => (q - twin).sqrMagnitude < 4f);
                if (match >= 0) map.Iron.RemoveAt(match);
            }
            RebuildMarkers();
        }

        private Material MarkerMaterial(Color color)
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            material.SetColor("_BaseColor", color);
            owned.Add(material);
            return material;
        }

        private void RebuildMarkers()
        {
            if (markers != null) Destroy(markers);
            markers = new GameObject("Editor markers");
            markers.transform.SetParent(transform, false);
            for (int i = 0; i < map.Starts.Length; i++)
            {
                if (!map.Starts[i].HasValue) continue;
                var p = map.Starts[i].Value;
                float y = map.HeightAt(p.x, p.y);
                var material = MarkerMaterial(TeamColors[i]);
                Marker(PrimitiveType.Cylinder, new Vector3(p.x, y + .3f, p.y), new Vector3(16f, .3f, 16f), material, $"Start {i + 1}");
                Marker(PrimitiveType.Cylinder, new Vector3(p.x, y + 9f, p.y), new Vector3(1.4f, 9f, 1.4f), material, $"Tiang start {i + 1}");
                Marker(PrimitiveType.Cube, new Vector3(p.x, y + 18f, p.y), new Vector3(5f, 5f, 5f), material, $"Nomor start {i + 1}");
            }
            var ore = MarkerMaterial(new Color(.95f, .55f, .18f));
            foreach (var p in map.Iron)
            {
                float y = map.HeightAt(p.x, p.y);
                Marker(PrimitiveType.Cylinder, new Vector3(p.x, y + .5f, p.y), new Vector3(6f, .5f, 6f), ore, "Deposit");
                Marker(PrimitiveType.Cylinder, new Vector3(p.x, y + 4f, p.y), new Vector3(.6f, 4f, .6f), ore, "Tiang deposit");
            }
        }

        private void Marker(PrimitiveType shape, Vector3 position, Vector3 size, Material material, string name)
        {
            var item = GameObject.CreatePrimitive(shape);
            item.name = name;
            Destroy(item.GetComponent<Collider>());
            item.transform.SetParent(markers.transform, false);
            item.transform.position = position;
            item.transform.localScale = size;
            var renderer = item.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // ---------------------------------------------------------------- validation

        private void Validate()
        {
            issues.Clear();
            validated = true;
            void Add(string text, Vector2 where, bool error) => issues.Add((text, where, error));
            var blockers = new List<(float X, float Z, float R)>(map.Blockers());
            if (!map.Starts[0].HasValue || !map.Starts[1].HasValue) Add("Start 1 dan 2 wajib ada.", Vector2.zero, true);
            for (int i = 2; i < map.Starts.Length; i += 2)
                if (map.Starts[i].HasValue != map.Starts[i + 1].HasValue || (map.Starts[i].HasValue && i > map.StartCount))
                    Add($"Lengkapi pasangan start secara urut sampai {i + 2}.", Vector2.zero, true);
            if (map.Iron.Count == 0) Add("Belum ada deposit besi.", Vector2.zero, true);
            for (int i = 0; i < map.Starts.Length; i++)
            {
                if (!map.Starts[i].HasValue) continue;
                var p = map.Starts[i].Value;
                string name = $"Start {i + 1}";
                float slope = map.MaxSlope(p, 24f);
                if (slope > 10f) Add($"{name}: lereng {slope:0}° dalam 24 m (markas butuh tanah datar).", p, false);
                if (Mathf.Abs(p.x) > map.Width * .5f - 40f || Mathf.Abs(p.y) > map.Depth * .5f - 40f)
                    Add($"{name}: terlalu dekat tepi peta (< 40 m).", p, true);
                int trees = blockers.FindAll(b => (new Vector2(b.X, b.Z) - p).magnitude < StartClear).Count;
                if (trees > 0) Add($"{name}: {trees} pohon dalam {StartClear:0} m.", p, false);
                int near = map.Iron.FindAll(q => (q - p).magnitude < 160f).Count;
                if (near < 3) Add($"{name}: cuma {near} deposit dalam 160 m.", p, false);
                if (symmetry != Symmetry.None && map.Starts[i ^ 1].HasValue && (map.Starts[i ^ 1].Value - Mirror(p)).magnitude > 3f)
                    Add($"{name}: pasangannya (start {(i ^ 1) + 1}) tidak simetris.", p, false);
            }
            if (map.Starts[0].HasValue && map.Starts[1].HasValue && (map.Starts[0].Value - map.Starts[1].Value).magnitude < 250f)
                Add("Start 1 dan 2 berjarak < 250 m.", map.Starts[0].Value, false);
            for (int j = 0; j < map.Iron.Count; j++)
            {
                var p = map.Iron[j];
                string name = $"Deposit {j + 1}";
                float slope = map.MaxSlope(p, 8f);
                if (slope > 8f) Add($"{name}: lereng {slope:0}° (> 8°, ekstraktor bisa gagal dibangun).", p, slope > 14f);
                if (Mathf.Abs(p.x) > map.Width * .5f - 8f || Mathf.Abs(p.y) > map.Depth * .5f - 8f)
                    Add($"{name}: terlalu dekat tepi peta.", p, true);
                foreach (var b in blockers)
                    if ((new Vector2(b.X, b.Z) - p).magnitude < b.R + 5f) { Add($"{name}: tertutup pohon.", p, true); break; }
                for (int k = j + 1; k < map.Iron.Count; k++)
                    if ((map.Iron[k] - p).magnitude < 24f) Add($"{name} dan {k + 1}: berjarak < 24 m.", p, false);
                if (symmetry != Symmetry.None && (Mirror(p) - p).magnitude > 8f
                    && !map.Iron.Exists(q => (q - Mirror(p)).magnitude < 3f))
                    Add($"{name}: tidak punya pasangan simetris.", p, false);
                foreach (var start in map.Starts)
                    if (start.HasValue && (start.Value - p).magnitude < 30f) { Add($"{name}: terlalu dekat start (< 30 m).", p, false); break; }
            }
            int errors = issues.FindAll(x => x.Error).Count;
            status = issues.Count == 0 ? "Cek lulus: tidak ada masalah." : $"Cek: {errors} error, {issues.Count - errors} peringatan.";
        }

        // ---------------------------------------------------------------- Recoil path test

        private void StartPathTest()
        {
            if (test != null && !test.HasExited) return;
            Save();
            if (unsaved) return;
            testLog.Clear();
            testResult = "Berjalan…";
            try
            {
                test = Process.Start(new ProcessStartInfo
                {
                    FileName = "python",
                    Arguments = $"Tools/test_map.py {map.Key}",
                    WorkingDirectory = MapDocument.ProjectPath,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                });
                test.OutputDataReceived += (_, e) => { if (e.Data != null) testOutput.Enqueue(e.Data); };
                test.ErrorDataReceived += (_, e) => { if (e.Data != null) testOutput.Enqueue(e.Data); };
                test.BeginOutputReadLine();
                test.BeginErrorReadLine();
            }
            catch (Exception exception)
            {
                testResult = "Gagal menjalankan python: " + exception.Message;
                test = null;
            }
        }

        private void PumpTest()
        {
            while (testOutput.TryDequeue(out string line))
            {
                testLog.Add(line);
                if (testLog.Count > 200) testLog.RemoveAt(0);
                logScroll.y = float.MaxValue;
            }
            if (test == null || !test.HasExited) return;
            testResult = test.ExitCode == 0 ? "LULUS — semua rute dan deposit terjangkau." : $"GAGAL (kode {test.ExitCode}), lihat log.";
            test.Dispose();
            test = null;
        }

        // ---------------------------------------------------------------- UI

        private void OnGUI()
        {
            uiScale = Mathf.Max(1f, Screen.height / 1080f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(uiScale, uiScale, 1f));
            float width = 330f, height = Screen.height / uiScale;
            panelRect = new Rect(0, 0, width * uiScale, Screen.height);
            swatchStyle ??= new GUIStyle(GUI.skin.button) { alignment = TextAnchor.MiddleLeft, fontSize = 12 };
            GUI.Box(new Rect(0, 0, width, height), GUIContent.none);
            GUI.Box(new Rect(0, 0, width, height), GUIContent.none);
            GUILayout.BeginArea(new Rect(8, 8, width - 16, height - 16));
            panelScroll = GUILayout.BeginScrollView(panelScroll);
            if (map == null)
            {
                GUILayout.Label(status);
                if (GUILayout.Button("Kembali ke menu")) Close(false);
                GUILayout.EndScrollView();
                GUILayout.EndArea();
                return;
            }

            GUILayout.Label($"<b>EDITOR PETA</b>  {map.Width} × {map.Depth} m" + (unsaved ? "  •" : ""),
                new GUIStyle(GUI.skin.label) { richText = true, fontSize = 15 });
            GUILayout.BeginHorizontal();
            GUILayout.Label("Kunci", GUILayout.Width(44));
            keyField = GUILayout.TextField(keyField, 24);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Judul", GUILayout.Width(44));
            titleField = GUILayout.TextField(titleField, 40);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Simpan")) Save();
            if (GUILayout.Button(showOpen ? "Buka ▲" : "Buka ▼")) { showOpen = !showOpen; openable = MapDocument.EditorMaps(); }
            if (GUILayout.Button("Menu")) Close(false);
            GUILayout.EndHorizontal();
            if (showOpen)
            {
                if (openable.Count == 0) GUILayout.Label("(belum ada peta editor)");
                foreach (string key in openable)
                    if (GUILayout.Button("   " + key)) { showOpen = false; LoadMap(key); }
                GUILayout.BeginHorizontal();
                GUILayout.Label("Baru:");
                if (GUILayout.Button("512")) { showOpen = false; NewMap(512, 512); }
                if (GUILayout.Button("768")) { showOpen = false; NewMap(768, 768); }
                if (GUILayout.Button("1024")) { showOpen = false; NewMap(1024, 1024); }
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(6);
            tool = (Tool)GUILayout.Toolbar((int)tool, ToolNames);
            GUILayout.Space(4);
            switch (tool)
            {
                case Tool.Height:
                    heightMode = (HeightMode)GUILayout.SelectionGrid((int)heightMode, HeightNames, 3);
                    Slider("Radius", ref radius, 1f, 120f, "0 m");
                    Slider("Kekuatan", ref strength, .02f, 2f, "0.00");
                    if (heightMode == HeightMode.Set) Slider("Tinggi set", ref setHeight, MapDocument.MinHeight, 120f, "0.0 m");
                    GUILayout.Label("Ratakan = ke tinggi titik awal goresan.");
                    break;
                case Tool.Paint:
                    for (int i = 0; i < MapKit.LayerCount; i += 2)
                    {
                        GUILayout.BeginHorizontal();
                        for (int k = i; k < i + 2; k++)
                        {
                            var content = new GUIContent((k == layer ? "▶ " : "   ") + MapKit.Layers[k].name, swatches[k]);
                            if (GUILayout.Toggle(k == layer, content, swatchStyle, GUILayout.Height(26))) layer = k;
                        }
                        GUILayout.EndHorizontal();
                    }
                    Slider("Radius", ref radius, 1f, 120f, "0 m");
                    Slider("Kekuatan", ref strength, .02f, 2f, "0.00");
                    GUILayout.Label("Lereng > 21° otomatis jadi Batu tebing.");
                    break;
                case Tool.Flora:
                    floraErase = GUILayout.Toolbar(floraErase ? 1 : 0, new[] { "Sebar", "Hapus (Shift)" }) == 1;
                    var kit = MapKit.FloraTypes;
                    for (int i = 0; i < kit.Length; i += 2)
                    {
                        GUILayout.BeginHorizontal();
                        for (int k = i; k < Mathf.Min(i + 2, kit.Length); k++)
                            floraEnabled[k] = GUILayout.Toggle(floraEnabled[k], kit[k].name, GUILayout.Width(140));
                        GUILayout.EndHorizontal();
                    }
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button("Pohon")) for (int i = 0; i < kit.Length; i++) floraEnabled[i] = kit[i].kind == "tree";
                    if (GUILayout.Button("Batu")) for (int i = 0; i < kit.Length; i++) floraEnabled[i] = kit[i].kind == "rock";
                    if (GUILayout.Button("Semua")) for (int i = 0; i < kit.Length; i++) floraEnabled[i] = true;
                    GUILayout.EndHorizontal();
                    Slider("Radius", ref radius, 1f, 120f, "0 m");
                    Slider("Kerapatan", ref density, .05f, 1f, "0.00");
                    keepRoadsClear = GUILayout.Toggle(keepRoadsClear, "Jauhi jalan tanah & pasir");
                    GUILayout.Label($"Pohon menghalangi unit di Recoil. Start ({StartClear:0} m) dan deposit ({DepositClear:0} m) dijaga kosong.");
                    break;
                case Tool.Start:
                    for (int row = 0; row < 2; row++)
                    {
                        GUILayout.BeginHorizontal();
                        for (int i = row * 4; i < row * 4 + 4; i++)
                        {
                            var old = GUI.color;
                            GUI.color = TeamColors[i];
                            if (GUILayout.Toggle(startSlot == i, $"Start {i + 1}", GUI.skin.button)) startSlot = i;
                            GUI.color = old;
                        }
                        GUILayout.EndHorizontal();
                    }
                    GUILayout.Label("Tim 1: start ganjil (1, 3, 5, 7), Tim 2: start genap (2, 4, 6, 8). Simetri menaruh pasangannya (1↔2, 3↔4, ...).");
                    if (GUILayout.Button("Hapus start 5-8 (jadi 2v2)"))
                    {
                        PushUndo(new Step { Starts = (Vector2?[])map.Starts.Clone() });
                        for (int i = 4; i < 8; i++) map.Starts[i] = null;
                        RebuildMarkers();
                    }
                    if (GUILayout.Button("Hapus start 3-8 (jadi 1v1)"))
                    {
                        PushUndo(new Step { Starts = (Vector2?[])map.Starts.Clone() });
                        for (int i = 2; i < 8; i++) map.Starts[i] = null;
                        RebuildMarkers();
                    }
                    break;
                case Tool.Deposit:
                    depositRemove = GUILayout.Toolbar(depositRemove ? 1 : 0, new[] { "Tambah", "Hapus (Shift)" }) == 1;
                    GUILayout.Label($"{map.Iron.Count} deposit. Klik untuk menaruh; simetri menaruh pasangannya.");
                    break;
            }

            GUILayout.Space(6);
            GUILayout.Label("Simetri");
            symmetry = (Symmetry)GUILayout.Toolbar((int)symmetry, SymmetryNames);
            GUILayout.BeginHorizontal();
            slopeOverlay = GUILayout.Toggle(slopeOverlay, $"Lereng > {SlopeLimit:0}°");
            topView = GUILayout.Toggle(topView, "Atas (T)");
            bool hide = GUILayout.Toggle(hideFlora, "Sembunyi flora");
            if (hide != hideFlora) { hideFlora = hide; flora.Visible = !hide; }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button($"Undo ({undo.Count})")) Undo();
            if (GUILayout.Button("Lihat semua (F)")) FrameMap();
            GUILayout.EndHorizontal();

            GUILayout.Space(6);
            if (GUILayout.Button("Cek peta")) Validate();
            if (validated)
            {
                issueScroll = GUILayout.BeginScrollView(issueScroll, GUILayout.Height(Mathf.Min(160, 24 + issues.Count * 22)));
                if (issues.Count == 0) GUILayout.Label("✓ Tidak ada masalah.");
                foreach (var issue in issues)
                {
                    var old = GUI.color;
                    GUI.color = issue.Error ? new Color(1f, .55f, .5f) : new Color(1f, .9f, .55f);
                    if (GUILayout.Button(issue.Text, GUI.skin.label))
                    {
                        target = new Vector3(issue.Where.x, 0, issue.Where.y);
                        scale = Mathf.Min(scale, 60f);
                    }
                    GUI.color = old;
                }
                GUILayout.EndScrollView();
            }
            bool running = test != null;
            GUI.enabled = !running;
            if (GUILayout.Button(running ? "Tes jalur Recoil berjalan…" : "Tes jalur Recoil (simpan dulu)")) StartPathTest();
            GUI.enabled = true;
            if (testResult != null)
            {
                GUILayout.Label(testResult);
                logScroll = GUILayout.BeginScrollView(logScroll, GUILayout.Height(120));
                foreach (string line in testLog) GUILayout.Label(line, new GUIStyle(GUI.skin.label) { fontSize = 10, wordWrap = true });
                GUILayout.EndScrollView();
            }
            if (GUILayout.Button("Simpan & main di peta ini →")) Close(true);

            GUILayout.Space(6);
            GUILayout.Label($"{map.Flora.Count} flora · {map.Iron.Count} deposit · {map.StartCount / 2}v{map.StartCount / 2}");
            GUILayout.Label(status, new GUIStyle(GUI.skin.label) { wordWrap = true });
            GUILayout.Label("WASD geser · klik kanan seret · klik tengah putar · scroll zoom · Ctrl/Alt+scroll radius · " +
                "[ ] radius · 1–5 alat · Ctrl+Z undo · Ctrl+S simpan", new GUIStyle(GUI.skin.label) { fontSize = 10, wordWrap = true });
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        // ---------------------------------------------------------------- automated check (MapEditorCheck)

        internal string Status => status;
        internal MapDocument Document => map;
        internal Camera View => view;
        internal int UndoCount => undo.Count;
        internal IReadOnlyList<(string Text, Vector2 Where, bool Error)> Issues => issues;
        internal void TestNew(int size) => NewMap(size, size);
        internal void TestLoad(string key) => LoadMap(key);
        internal void TestUndo() => Undo();
        internal void TestValidate() => Validate();
        internal void TestSave(string key, string title) { keyField = key; titleField = title; Save(); }
        internal void TestLook(Vector3 focus, float size, float viewPitch, float viewYaw)
        {
            (target, scale, pitch, yaw, topView) = (focus, size, viewPitch, viewYaw, false);
            PlaceCamera();
        }

        // One stroke of `seconds` at 30 fps, as if the left mouse button were held at `at`.
        internal void TestStroke(int toolIndex, int option, Vector2 at, float seconds, float brushRadius,
            float brushStrength = .5f, int mirror = 1)
        {
            tool = (Tool)toolIndex;
            symmetry = (Symmetry)mirror;
            radius = brushRadius;
            strength = brushStrength;
            switch (tool)
            {
                case Tool.Height: heightMode = (HeightMode)option; break;
                case Tool.Paint: layer = option; break;
                case Tool.Flora:
                    floraErase = option < 0;
                    for (int i = 0; i < floraEnabled.Length; i++)
                        floraEnabled[i] = MapKit.FloraTypes[i].kind == (Mathf.Abs(option) == 1 ? "tree" : "rock");
                    break;
                case Tool.Start: startSlot = option; break;
                case Tool.Deposit: depositRemove = option < 0; break;
            }
            cursor = new Vector3(at.x, map.HeightAt(at.x, at.y), at.y);
            hasCursor = true;
            BeginStroke(null);
            for (float t = 0f; t < seconds; t += 1f / 30f) Brush(1f / 30f, null);
            EndStroke();
            UploadTiles();
        }

        private static void Slider(string label, ref float value, float min, float max, string format)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(76));
            value = GUILayout.HorizontalSlider(value, min, max);
            GUILayout.Label(value.ToString(format), GUILayout.Width(56));
            GUILayout.EndHorizontal();
        }
    }
}
