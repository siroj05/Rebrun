using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Rts.Ui
{
    internal sealed class RtsInterface : MonoBehaviour
    {
        private const string Assets = "RtsUi/";
        private const string Preference = "rts.skirmish.";
        private static readonly List<string> Factions = new() { "Faction I", "Faction II" };
        private static readonly List<string> Levels = new() { "Easy", "Normal", "Hard", "Expert" };
        private static readonly List<string> Colors = new() { "Blue", "Red", "Teal", "Orange", "Gold", "Violet", "Pink", "White" };
        private static readonly Color[] TeamColors =
        {
            new(.23f, .60f, 1f), new(.95f, .26f, .22f), new(.10f, .80f, .72f), new(1f, .56f, .14f),
            new(.98f, .84f, .22f), new(.62f, .40f, .98f), new(1f, .45f, .72f), new(.93f, .94f, .96f)
        };

        [Serializable] private sealed class MapCatalog { public Map[] maps; }
        [Serializable] private sealed class Map
        {
            public string key, title;
            public float aspect;
            public int widthMeters, heightMeters;
            public Vector2[] starts, iron;
            public bool editor;
        }

        private VisualElement root, pause;
        private PanelSettings panel;
        private Map[] maps;
        private int mapIndex;
        private bool inPreview, settingsOpen;
        private GalanganPathTest pathTest;
        private Faction2Match factionMatch;
        private MatchHud matchHud;
        // Bumped on every start/end so a deferred match start from an abandoned loading page is dropped.
        private int matchTicket;
        private bool IsPathTest => CurrentMap.key is "galangan" or "wadi" or "pasir";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Load()
        {
            var host = new GameObject("RTS Interface");
            DontDestroyOnLoad(host);
            var ui = host.AddComponent<RtsInterface>();
            // Opening the LightTankFire scene and pressing Play goes straight into the fire test.
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == FireTestScene)
                ui.startFireTest = true;
        }

        private const string FireTestScene = "LightTankFire";
        private bool startFireTest;

        private void Start()
        {
            if (startFireTest) ShowFactionMatch(false, true);
        }

        private void Awake()
        {
            maps = LoadCatalog();
            mapIndex = Mathf.Clamp(PlayerPrefs.GetInt(Preference + "map", maps.Length - 1), 0, maps.Length - 1);
            panel = ScriptableObject.CreateInstance<PanelSettings>();
            panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>(Assets + "RuntimeTheme");
            panel.referenceResolution = new Vector2Int(1280, 720);
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.screenMatchMode = PanelScreenMatchMode.Shrink;
            var document = gameObject.AddComponent<UIDocument>();
            document.panelSettings = panel;
            root = document.rootVisualElement;
            root.style.flexGrow = 1;
            GameAudio.Ensure();
            AudioListener.volume = PlayerPrefs.GetFloat(Preference + "volume", 1f);
            ApplyDisplayMode(PlayerPrefs.GetInt(Preference + "windowed", 0) == 1);
            ShowMainMenu();
        }

        // ---- Main menu: Skirmish, Settings, Credits, Exit ----
        private void ShowMainMenu()
        {
            EndPathTest();
            EndFactionMatch();
            inPreview = false;
            ClosePause();
            root.Clear();
            var screen = Element(root, "screen menu-screen");
            var card = Element(screen, "main-card framed");
            Text(card, "RTS PC", "heading main-title");
            Text(card, "OFFLINE SKIRMISH", "muted main-subtitle");
            Button(card, "Skirmish", ShowMenu, "pause-button pause-default");
            Button(card, "Settings", ShowMainSettings, "pause-button");
            Button(card, "Credits", ShowCredits, "pause-button");
            Button(card, "Exit", Exit, "pause-button");
        }

        private void ShowMainSettings()
        {
            root.Clear();
            var screen = Element(root, "screen menu-screen");
            var card = Element(screen, "main-card framed");
            Text(card, "SETTINGS", "heading pause-title");
            AddSettings(card, ShowMainSettings);
            Button(card, "Back", ShowMainMenu, "pause-button");
        }

        // Display mode and volume, shared by the main menu and the in-game pause menu. redraw rebuilds the
        // page so the selected display mode is highlighted.
        private void AddSettings(VisualElement card, Action redraw)
        {
            Text(card, "DISPLAY", "heading settings-section");
            var modes = Element(card, "row settings-modes");
            bool windowed = PlayerPrefs.GetInt(Preference + "windowed", 0) == 1;
            Button(modes, "Fullscreen", () => { SetDisplayMode(false); redraw(); },
                "settings-mode" + (windowed ? "" : " pause-default"));
            Button(modes, "Windowed", () => { SetDisplayMode(true); redraw(); },
                "settings-mode" + (windowed ? " pause-default" : ""));
            Text(card, "HEALTH BARS", "heading settings-section");
            var bars = Element(card, "row settings-modes");
            Button(bars, "When needed", () => { BattleOverlay.Always = false; redraw(); },
                "settings-mode" + (BattleOverlay.Always ? "" : " pause-default"));
            Button(bars, "Always", () => { BattleOverlay.Always = true; redraw(); },
                "settings-mode" + (BattleOverlay.Always ? " pause-default" : ""));
            var slider = new Slider("Master Volume", 0, 1) { value = AudioListener.volume };
            slider.AddToClassList("volume");
            slider.RegisterValueChangedCallback(evt =>
            {
                AudioListener.volume = evt.newValue;
                PlayerPrefs.SetFloat(Preference + "volume", evt.newValue);
                PlayerPrefs.Save();
            });
            card.Add(slider);
            Volume(card, "Sound Effects", BattleAudio.EffectsVolume, GameAudio.SetEffects);
            Volume(card, "Ambience", BattleAudio.AmbienceVolume, GameAudio.SetAmbience);
        }

        private static void Volume(VisualElement card, string name, float value, Action<float> set)
        {
            var slider = new Slider(name, 0, 1) { value = value };
            slider.AddToClassList("volume");
            slider.AddToClassList("volume-part");
            slider.RegisterValueChangedCallback(evt => set(evt.newValue));
            card.Add(slider);
        }

        private static void SetDisplayMode(bool windowed)
        {
            PlayerPrefs.SetInt(Preference + "windowed", windowed ? 1 : 0);
            PlayerPrefs.Save();
            ApplyDisplayMode(windowed);
        }

        // Fullscreen = borderless window at the monitor's resolution; windowed = 80% of the monitor.
        private static void ApplyDisplayMode(bool windowed)
        {
            if (Application.isEditor) return;   // the editor Game view has no display mode
            var display = Screen.currentResolution;
            if (windowed)
                Screen.SetResolution(Mathf.RoundToInt(display.width * .8f), Mathf.RoundToInt(display.height * .8f),
                    FullScreenMode.Windowed);
            else
                Screen.SetResolution(display.width, display.height, FullScreenMode.FullScreenWindow);
        }

        private void ShowCredits()
        {
            root.Clear();
            var screen = Element(root, "screen menu-screen");
            var card = Element(screen, "main-card credits-card framed");
            Text(card, "CREDITS", "heading pause-title");
            Credit(card, "GAME", "siroj05");
            // The 155 is used with the artist's permission (2026-12-23) on condition of this credit and a free game.
            // Special Block 01, the Magnum Bockgrunt, the Cubelander Railman, the Block Grunts, the Ballsplitter and the Spheregrinder are
            // drawings by the same artist.
            Credit(card, "UNIT DESIGN", "Faction II Light Artillery, Light Tank, Anti-Swarm Robot, Rail Skirmisher,\nHeavy Robot, Infantry Squad, Anti-Armour Squad and\nMachine Gun Team, based on \"155\", \"Special Block 01\",\n\"Magnum Bockgrunt\", \"Cubelander Railman\", \"Block Armored Catso\",\n\"Block Grunts\", \"Ballsplitter BS1\" and \"Spheregrinder BMG\"\nby Patrick Wagesreither");
            Credit(card, "SIMULATION ENGINE", "Recoil Engine (GPL-2.0-or-later)\ngithub.com/beyond-all-reason/RecoilEngine");
            Credit(card, "MADE WITH", "Unity 6 · Universal Render Pipeline");
            Credit(card, "SOUND EFFECTS", "USC Sound Effects Library · Free Firearm Library by Still North Media\nFSD50K and Freesound (CC0 clips) · National Park Service\nOffice of Naval Research");
            Credit(card, "FONTS", "Barlow and Barlow Condensed by The Barlow Project Authors\nSIL Open Font License 1.1");
            Button(card, "Back", ShowMainMenu, "pause-button credits-back");
        }

        private static void Credit(VisualElement card, string role, string names)
        {
            var block = Element(card, "credit");
            Text(block, role, "muted credit-role");
            Text(block, names, "credit-names");
        }

        private void OnDestroy() => Destroy(panel);

        // In the Unity editor the map editor rewrites Maps.json; read the file so new maps show at once.
        private static Map[] LoadCatalog()
        {
            string text = Resources.Load<TextAsset>(Assets + "Maps").text;
#if UNITY_EDITOR
            string path = System.IO.Path.Combine(Application.dataPath, "Resources", "RtsUi", "Maps.json");
            if (System.IO.File.Exists(path)) text = System.IO.File.ReadAllText(path);
#endif
            return JsonUtility.FromJson<MapCatalog>(text).maps;
        }

        private MapEditor mapEditor;

        private void OpenMapEditor()
        {
            EndPathTest();
            EndFactionMatch();
            ClosePause();
            inPreview = false;
            root.Clear();
            mapEditor = MapEditor.Open(key =>
            {
                mapEditor = null;
                maps = LoadCatalog();
                int found = key == null ? -1 : Array.FindIndex(maps, m => m.key == key);
                mapIndex = found >= 0 ? found : Mathf.Clamp(mapIndex, 0, maps.Length - 1);
                PlayerPrefs.SetInt(Preference + "map", mapIndex);
                ShowMenu();
            });
        }

        private void Update()
        {
            var keyboard = Keyboard.current;
            if (!inPreview || keyboard == null) return;
            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                if (pathTest?.CancelAttackMove() == true || factionMatch?.Cancel() == true) return;
                if (settingsOpen) ShowPause(false);
                else if (pause == null) ShowPause(false);
                else ClosePause();
            }
            else if (pause == null && factionMatch?.Spectator == false)
            {
                // Recoil's default order keys (v3): M move, A attack, F attack move, P patrol, G guard, R repair,
                // S stop, W wait (no reclaim, user 2026-12-19). The camera pans with the arrow keys.
                var keys = new (UnityEngine.InputSystem.Controls.KeyControl Key, int Cmd)[]
                {
                    (keyboard.mKey, Faction2Match.CmdMove), (keyboard.aKey, Faction2Match.CmdAttack),
                    (keyboard.fKey, Faction2Match.CmdFight), (keyboard.pKey, Faction2Match.CmdPatrol),
                    (keyboard.gKey, Faction2Match.CmdGuard), (keyboard.rKey, Faction2Match.CmdRepair),
                    (keyboard.sKey, Faction2Match.CmdStop),
                    (keyboard.wKey, Faction2Match.CmdWait),
                };
                foreach (var (key, cmd) in keys)
                    if (key.wasPressedThisFrame) { factionMatch.Hotkey(cmd); break; }
                // Control groups: Ctrl + 1-9 makes one, Shift adds to it, the number alone selects it and twice goes there.
                // Space looks at the last alarm.
                for (int number = 1; number <= 9; number++)
                {
                    if (!keyboard[Key.Digit1 + (number - 1)].wasPressedThisFrame) continue;
                    if (keyboard.ctrlKey.isPressed) factionMatch.SetGroup(number);
                    else if (keyboard.shiftKey.isPressed) factionMatch.AddToGroup(number);
                    else factionMatch.CallGroup(number);
                }
                if (keyboard.spaceKey.wasPressedThisFrame) factionMatch.GoToAlarm();
            }
            else if (keyboard.fKey.wasPressedThisFrame && pause == null) pathTest?.ArmAttackMove();
        }

        private Map CurrentMap => maps[mapIndex];
        private string SlotKey(int slot, string field) => $"{Preference}{CurrentMap.key}.{slot}.{field}";
        private int Choice(int slot, string field, int fallback, int count) =>
            Mathf.Clamp(PlayerPrefs.GetInt(SlotKey(slot, field), fallback), 0, count - 1);

        private void SaveChoice(int slot, string field, int value)
        {
            PlayerPrefs.SetInt(SlotKey(slot, field), value);
            PlayerPrefs.Save();
        }

        private static VisualElement Element(VisualElement parent, string classes)
        {
            var child = new VisualElement { pickingMode = PickingMode.Ignore };
            Style(child, classes);
            parent.Add(child);
            return child;
        }

        private static void Style(VisualElement element, string classes)
        {
            foreach (string className in classes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                element.AddToClassList(className);
        }

        private static Label Text(VisualElement parent, string text, string classes = "")
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            Style(label, classes);
            parent.Add(label);
            return label;
        }

        private static Button Button(VisualElement parent, string text, Action action, string classes = "")
        {
            var button = new Button(() => { GameAudio.Ui("ui_klik"); action(); }) { text = text };
            Style(button, "control " + classes);
            parent.Add(button);
            return button;
        }

        private static DropdownField Dropdown(VisualElement parent, List<string> choices, int index, string name)
        {
            var field = new DropdownField(choices, index) { name = name, tooltip = name };
            field.AddToClassList("choice");
            var caption = Text(field, field.value, "choice-caption");
            field.RegisterValueChangedCallback(evt => caption.text = evt.newValue);
            Text(field, "▾", "choice-arrow");
            parent.Add(field);
            return field;
        }

        private static void Texture(VisualElement element, string path)
        {
            var image = Resources.Load<Texture2D>(Assets + path);
            if (image != null) element.style.backgroundImage = new StyleBackground(image);
        }

        private void ShowMenu()
        {
            EndPathTest();
            EndFactionMatch();
            inPreview = false;
            ClosePause();
            root.Clear();
            var screen = Element(root, "screen menu-screen");
            var board = Element(screen, "menu-board");
            var header = Element(board, "menu-header row");
            Text(header, "RTS PC", "heading brand");
            Text(header, "OFFLINE SKIRMISH", "menu-subtitle muted");
            Button(header, "Map Editor", OpenMapEditor, "exit");
            Button(header, "← Main Menu", ShowMainMenu, "exit");

            var columns = Element(board, "menu-content row");
            var chart = Element(columns, "chart");
            // The map preview fills whatever room the window leaves next to the setup column.
            chart.RegisterCallback<GeometryChangedEvent>(_ => FitPlot(chart));
            var side = Element(columns, "menu-right");
            // Map and player setup scrolls if the window is too short; the start buttons stay at the bottom.
            var right = new ScrollView(ScrollViewMode.Vertical)
            {
                horizontalScrollerVisibility = ScrollerVisibility.Hidden,
                verticalScrollerVisibility = ScrollerVisibility.Auto,
            };
            right.AddToClassList("menu-setup");
            side.Add(right);
            var actions = Element(side, "menu-actions");
            var names = new List<string>();
            foreach (Map map in maps) names.Add(map.title);
            var picker = Dropdown(right, names, mapIndex, "Map");
            picker.AddToClassList("map-picker");
            picker.RegisterValueChangedCallback(_ =>
            {
                if (picker.index < 0 || picker.index == mapIndex) return;
                mapIndex = picker.index;
                PlayerPrefs.SetInt(Preference + "map", mapIndex);
                PlayerPrefs.Save();
                ShowMenu();
            });

            PaintChart(chart);
            Text(right, CurrentMap.title.ToUpperInvariant(), "heading map-title");
            var mode = Element(right, "mode row");
            Text(mode, IsPathTest ? "PATHFINDING TEST" : "DEATHMATCH", "heading");
            Text(mode, IsPathTest ? "20 vs 20 · Expert AI" : "Destroy every enemy Command Core", "muted");
            int half = CurrentMap.starts.Length / 2;
            Text(mode, $"{half} vs {half}", "muted");
            if (IsPathTest)
            {
                Text(right, CurrentMap.key == "pasir" ? "Open sand flats. No obstacles, gentle dunes only."
                    : CurrentMap.key == "wadi"
                    ? "Open valley. Dune ridges on both flanks."
                    : "Lead 20 Riot Tanks against Expert AI. Replay the convoy to compare routes.", "muted");
            }
            else
            {
                PaintPlayerSlots(right, chart, half);
            }

            if (CurrentMap.key == "puncak" || CurrentMap.editor)
            {
                // Maps made in the map editor play like Puncak Hijau: one pair of start positions per allied slot.
                if (CurrentMap.starts.Length >= 8)
                    Button(actions, "SKIRMISH 4 VS 4   →", () => ShowFactionMatch(false, players: 8), "deploy heading");
                if (CurrentMap.starts.Length == 6)
                    Button(actions, "SKIRMISH 3 VS 3   ?", () => ShowFactionMatch(false, players: 6), "deploy heading");
                if (CurrentMap.starts.Length >= 4)
                    Button(actions, "SKIRMISH 2 VS 2   →", () => ShowFactionMatch(false, players: 4),
                        CurrentMap.starts.Length >= 6 ? "heading galangan-mode" : "deploy heading");
                Button(actions, "SKIRMISH 1 VS 1   →", () => ShowFactionMatch(false),
                    CurrentMap.starts.Length >= 4 ? "heading galangan-mode" : "deploy heading");
                if (CurrentMap.starts.Length >= 8)
                    Button(actions, "WATCH AI 4 VS 4   →", () => ShowFactionMatch(false, spectator: true, players: 8), "heading galangan-mode");
                if (CurrentMap.starts.Length == 6)
                    Button(actions, "WATCH AI 3 VS 3   ?", () => ShowFactionMatch(false, spectator: true, players: 6), "heading galangan-mode");
                if (CurrentMap.starts.Length >= 4)
                    Button(actions, "WATCH AI 2 VS 2   →", () => ShowFactionMatch(false, spectator: true, players: 4), "heading galangan-mode");
                Button(actions, "WATCH AI 1 VS 1   →", () => ShowFactionMatch(false, spectator: true), "heading galangan-mode");
                // Slope test (user 2026-12-09): a 1 vs 1 skirmish plus two Riot Robots F2 and two Artillery Robots F1 walking up and
                // down the biggest climb on the map; the camera starts on them.
                Button(actions, "SLOPE TEST   →", () => ShowFactionMatch(false, slopeTest: true), "heading galangan-mode");
                // Sandbox (user 2026-12-09): spawn any unit or building for either side, free resources, no AI.
                Button(actions, "SANDBOX   →", () => ShowFactionMatch(false, sandbox: true), "heading galangan-mode");
            }
            else
            {
                Button(actions, IsPathTest ? "OPEN PATH TEST   →" : "START MATCH   →", ShowHud, "deploy heading");
                if (CurrentMap.key == "galangan")
                {
                    Button(actions, "SKIRMISH   →", () => ShowFactionMatch(false), "heading galangan-mode");
                    Button(actions, "FACTION II PRODUCTION TEST   →", () => ShowFactionMatch(true), "heading galangan-mode");
                    Button(actions, "LIGHT TANK FIRE TEST   →", () => ShowFactionMatch(false, true), "heading galangan-mode");
                    Button(actions, "WATCH AI VS AI   →", () => ShowFactionMatch(false, spectator: true), "heading galangan-mode");
                }
            }
            var footer = Element(board, "menu-footer row");
            Text(footer, $"{CurrentMap.widthMeters} × {CurrentMap.heightMeters} m", "muted");
        }

        private void PaintPlayerSlots(VisualElement right, VisualElement chart, int half)
        {
            var headings = Element(right, "slot-headings row");
            Text(headings, "", "slot-name");
            Text(headings, "FACTION", "slot-faction center");
            Text(headings, "AI LEVEL", "slot-level center");
            Text(headings, "COLOR", "slot-color center");
            for (int team = 0; team < 2; team++)
            {
                var teamHeader = Element(right, "team-header row");
                Text(teamHeader, $"TEAM {team + 1}", "heading");
                Text(teamHeader, team == 0 ? "Your side" : "Opponents", "muted");
                for (int i = 0; i < half; i++) AddSlot(right, chart, team * half + i, half);
            }

        }

        private void AddSlot(VisualElement parent, VisualElement chart, int slot, int half)
        {
            var row = Element(parent, slot == 0 ? "slot row human" : "slot row");
            var stripe = Element(row, "slot-stripe");
            int color = Choice(slot, "color", slot < half ? (slot * 2) : ((slot - half) * 2 + 1), Colors.Count);
            stripe.style.backgroundColor = TeamColors[color];
            string name = slot == 0 ? "You" : slot < half ? $"AI Ally {slot}" : $"AI {slot - half + 1}";
            Text(row, name, "slot-name");
            var faction = Dropdown(row, Factions, Choice(slot, "faction", slot < half ? 0 : 1, Factions.Count), name + " faction");
            faction.AddToClassList("slot-faction");
            faction.RegisterValueChangedCallback(_ => SaveChoice(slot, "faction", faction.index));
            if (slot == 0) Text(row, "Player", "slot-level muted center");
            else
            {
                var level = Dropdown(row, Levels, Choice(slot, "level", 1, Levels.Count), name + " difficulty");
                level.AddToClassList("slot-level");
                level.RegisterValueChangedCallback(_ => SaveChoice(slot, "level", level.index));
            }
            var colorPicker = Dropdown(row, Colors, color, name + " color");
            colorPicker.AddToClassList("slot-color");
            colorPicker.RegisterValueChangedCallback(_ =>
            {
                SaveChoice(slot, "color", colorPicker.index);
                stripe.style.backgroundColor = TeamColors[colorPicker.index];
                PaintChart(chart);
            });
        }

        private static void Exit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void PaintChart(VisualElement chart)
        {
            chart.Clear();
            Map map = CurrentMap;
            var image = Element(chart, "map-plot");
            image.style.width = Mathf.Min(680f, 460f * map.aspect);
            image.style.height = Mathf.Min(460f, 680f / map.aspect);
            FitPlot(chart);
            Texture(image, "Maps/" + map.key);
            for (int i = 1; i < 8; i++)
            {
                float offset = i * 12.5f;
                Element(image, "grid-line vertical").style.left = Length.Percent(offset);
                Element(image, "grid-line horizontal").style.top = Length.Percent(offset);
            }

            foreach (Vector2 p in map.iron) Point(image, p, "deposit");
            for (int i = 0; i < map.starts.Length; i++)
            {
                int color = Choice(i, "color", i < map.starts.Length / 2 ? i * 2 : (i - map.starts.Length / 2) * 2 + 1, Colors.Count);
                var marker = Point(image, map.starts[i], "hq-marker");
                marker.style.backgroundColor = TeamColors[color];
                var letters = Text(marker, map.key is "wadi" or "pasir" ? (i == 0 ? "I" : "II") : "HQ", "heading hq-letter");
                if (color == 4 || color == 7) letters.style.color = new Color(.08f, .09f, .10f);
            }
            Text(chart, "N ▲", "heading north");
            var legend = Element(chart, "chart-legend row");
            Text(legend, $"{map.widthMeters / 4} m", "scale-label");
            if (map.iron.Length > 0) Text(legend, "◆  Iron", "iron-label");
        }

        // Largest map preview that fits the chart, leaving room for the north label and the scale legend.
        private void FitPlot(VisualElement chart)
        {
            var image = chart.Q(className: "map-plot");
            Rect area = chart.contentRect;
            if (image == null || float.IsNaN(area.width) || area.width <= 0f) return;
            float aspect = CurrentMap.aspect;
            float width = Mathf.Max(50f, Mathf.Min(area.width - 50f, (area.height - 70f) * aspect));
            image.style.width = width;
            image.style.height = width / aspect;
        }

        private static VisualElement Point(VisualElement parent, Vector2 position, string css)
        {
            var point = Element(parent, css);
            point.style.left = Length.Percent(position.x * 100);
            point.style.top = Length.Percent(position.y * 100);
            return point;
        }


        private void ShowHud()
        {
            inPreview = true;
            ClosePause();
            root.Clear();
            EndPathTest();
            EndFactionMatch();
            if (IsPathTest)
            {
                ShowPathTest();
                return;
            }
            var hud = Element(root, "screen hud-screen");
            var backdrop = Element(hud, "preview-map");
            Texture(backdrop, "Maps/" + CurrentMap.key);
            Element(hud, "preview-tint");

            var map = Element(hud, "hud-map framed");
            Text(map, "MAP", "heading muted");
            var tile = Element(map, "minimap");
            Texture(tile, "Maps/" + CurrentMap.key);
            var score = Element(hud, "score framed row");
            ScoreSide(score, 0, "score-left");
            var mode = Element(score, "score-mode");
            Text(mode, "DEATHMATCH", "heading center");
            Text(mode, "00:00", "muted center");
            ScoreSide(score, CurrentMap.starts.Length / 2, "score-right");

            var resources = Element(hud, "resources");
            ResourceRow(resources, "Iron", "◆", "iron", "+4.0", "−2.0", "300", true);
            ResourceRow(resources, "Energy", "ϟ", "energy", "+8.0", "−3.5", "1,200", true);

            var selection = Element(hud, "selection");
            var orders = Element(selection, "orders framed row");
            var status = Text(hud, "", "order-status");
            AddOrderRow(orders, status, ("move","Move","move"), ("attack","Attack","attack"), ("fight","Attack Move","attack"),
                ("patrol","Patrol","move"), ("guard","Guard","move"), ("stop","Stop","attack"), ("wait","Wait","wait"),
                ("fire_state","Fire Stance","stance"), ("move_state","Move Stance","stance"), ("repeat","Repeat","wait"));
            var card = Element(selection, "unit-card framed row");
            var portrait = Element(card, "portrait");
            int faction = Choice(0, "faction", 0, Factions.Count);
            Texture(portrait, faction == 0 ? "Portraits/medium-tank" : "Portraits/medium-tank-f2");
            var unit = Element(card, "unit-info");
            Text(unit, "MEDIUM TANK", "heading");
            Text(unit, "Frontline tank", "muted");
            var health = Element(unit, "health");
            Element(health, "health-fill");
            Text(unit, "1,200 / 1,200", "muted health-text");
            var bottom = Element(hud, "preview-footer row");
            Text(bottom, "HUD PREVIEW", "heading muted");
            Button(bottom, "Menu  Esc", () => ShowPause(false), "preview-menu");
        }

        private void EndPathTest()
        {
            if (pathTest == null) return;
            pathTest.gameObject.SetActive(false);
            Destroy(pathTest.gameObject);
            pathTest = null;
        }

        private void EndFactionMatch()
        {
            matchTicket++;
            if (factionMatch == null) return;
            factionMatch.gameObject.SetActive(false);
            Destroy(factionMatch.gameObject);
            factionMatch = null;
        }

        private void ShowFactionMatch(bool productionTest, bool fireTest = false, bool spectator = false, int players = 2,
            bool slopeTest = false, bool sandbox = false)
        {
            ClosePause();
            EndPathTest();
            EndFactionMatch();
            inPreview = true;
            root.Clear();
            bool forceGalangan = productionTest || fireTest || CurrentMap.key == "galangan";
            string mapKey = forceGalangan ? "galangan" : CurrentMap.key;
            string mapTitle = forceGalangan ? "Galangan Runtuh" : CurrentMap.title;
            string mode = sandbox ? "SANDBOX" : slopeTest ? "SLOPE TEST · RIOT ROBOT" : spectator ? "AI VS AI · SPECTATOR" : fireTest ? "LIGHT TANK FIRE TEST"
                : productionTest ? "PRODUCTION TEST" : "RECOIL DEATHMATCH";
            ShowLoading(mapKey, mapTitle, mode);
            int ticket = ++matchTicket;
            // Building the map blocks the main thread: let the loading screen draw first.
            root.schedule.Execute(() =>
            {
                if (ticket == matchTicket)
                    StartFactionMatch(productionTest, fireTest, spectator, forceGalangan ? 2 : players, mapKey, mapTitle,
                        productionTest || fireTest ? null : SlotFactions(forceGalangan ? 2 : players), slopeTest, sandbox);
            }).ExecuteLater(80);
        }

        // Check hooks: start a match from the menu the way the Start button does.
        internal void TestStartMatch(string key, int players = 2)
        {
            int index = Array.FindIndex(maps, map => map.key == key);
            if (index >= 0) mapIndex = index;
            ShowFactionMatch(false, players: players);
        }
        internal void TestStartSandbox(string key)
        {
            int index = Array.FindIndex(maps, map => map.key == key);
            if (index >= 0) mapIndex = index;
            ShowFactionMatch(false, sandbox: true);
        }
        internal void TestStartSpectator(string key)
        {
            int index = Array.FindIndex(maps, map => map.key == key);
            if (index >= 0) mapIndex = index;
            ShowFactionMatch(false, spectator: true);
        }
        internal void TestStartSlopeMatch(string key)
        {
            int index = Array.FindIndex(maps, map => map.key == key);
            if (index >= 0) mapIndex = index;
            ShowFactionMatch(false, slopeTest: true);
        }
        internal Faction2Match TestMatch => factionMatch;
        internal void TestScrollBuilds(int rows) => matchHud?.TestScroll(rows);
        internal void TestHudCard(int? def) { if (matchHud != null) matchHud.TestCard = def; }
        internal string TestHudLayout() => matchHud?.TestLayout() ?? "no hud";

        // Editor check: a place on the minimap, what a click there means (both 0..1), and where the map card has the player's start.
        internal (Vector2 Drawn, Vector2 Place, Vector2 Meant, Vector2 Card) TestMinimap(Vector3 world)
        {
            var place = new Vector2(world.x / TestMatch.MapWidth + .5f, world.z / TestMatch.MapDepth + .5f);
            var (drawn, meant) = matchHud.TestMapSpot(place);
            return (drawn, place, meant, CurrentMap.starts[0]);
        }
        // Check hook: lay the UI out as a window of width x height would (0 = back to normal) and return the screen
        // rectangle it occupies in the current Game view, top-left origin.
        internal RectInt TestEmulateWindow(int width, int height)
        {
            if (width <= 0)
            {
                panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                root.style.position = StyleKeyword.Null; root.style.width = StyleKeyword.Null; root.style.height = StyleKeyword.Null;
                return new RectInt(0, 0, Screen.width, Screen.height);
            }
            float shrink = Mathf.Min(width / (float)panel.referenceResolution.x, height / (float)panel.referenceResolution.y);
            float logicalW = width / shrink, logicalH = height / shrink;
            float scale = Mathf.Min(Screen.width / logicalW, Screen.height / logicalH);
            panel.scaleMode = PanelScaleMode.ConstantPixelSize;
            panel.scale = scale;
            root.style.position = Position.Absolute;
            root.style.width = logicalW; root.style.height = logicalH;
            return new RectInt(0, 0, Mathf.FloorToInt(logicalW * scale), Mathf.FloorToInt(logicalH * scale));
        }
        internal void TestSelectMap(string key)
        {
            int index = Array.FindIndex(maps, map => map.key == key);
            if (index >= 0) mapIndex = index;
        }
        internal void TestPage(string page)
        {
            if (page == "settings") ShowMainSettings();
            else if (page == "credits") ShowCredits();
            else if (page == "skirmish") ShowMenu();
            else ShowMainMenu();
        }

        private static readonly string[] LoadingHints =
        {
            "Scroll zooms toward the cursor. Hold Shift to zoom faster.",
            "Drag with the middle mouse button to turn and tilt the camera.",
            "Attack Move [F]: units engage every enemy they meet on the way.",
            "Selected units show their weapon range; artillery also shows its minimum range in red.",
            "Areas outside your units' sight stay darker. Enemies there appear only on radar.",
            "Most tanks shoot farther than they see. Keep infantry or a scout in front to spot for them.",
        };

        // Full-screen loading page shown until Recoil is connected and the first units are in the world.
        private void ShowLoading(string mapKey, string mapTitle, string mode)
        {
            var screen = Element(root, "screen loading-screen");
            screen.pickingMode = PickingMode.Position;
            var card = Element(screen, "loading-card");
            Text(card, mode, "loading-mode muted");
            Text(card, mapTitle.ToUpperInvariant(), "heading loading-title");
            Texture(Element(card, "loading-map"), "Maps/" + mapKey);
            var bar = Element(card, "loading-bar");
            var fill = Element(bar, "loading-fill");
            var row = Element(card, "row loading-row");
            var stage = Text(row, "Building the map", "loading-stage");
            var time = Text(row, "", "loading-time muted");
            Text(card, LoadingHints[UnityEngine.Random.Range(0, LoadingHints.Length)], "loading-hint muted");
            var actions = Element(card, "row loading-actions");
            Button(actions, "Back to Menu", ShowMenu);
            float shown = .01f, fade = -1f;
            bool done = false;
            screen.schedule.Execute(() =>
            {
                screen.BringToFront();   // above the match HUD, which is built after this page
                var match = factionMatch;
                if (fade >= 0f)
                {
                    fade += .05f / .35f;
                    screen.style.opacity = 1f - fade;
                    if (fade >= 1f) { done = true; screen.RemoveFromHierarchy(); }
                    return;
                }
                if (match == null) { fill.style.width = Length.Percent(shown * 100f); return; }
                if (match.LoadError != null)
                {
                    stage.text = "Could not start Recoil: " + match.LoadError;
                    stage.AddToClassList("loading-error");
                    time.text = "";
                    return;
                }
                var (text, progress, seconds) = match.Loading;
                shown = Mathf.Max(shown, Mathf.Lerp(shown, progress, .2f));
                stage.text = text;
                time.text = $"{seconds:0} s";
                if (match.Loaded)
                {
                    shown = 1f;
                    stage.text = "Ready";
                    match.HoldCamera(false);
                    actions.style.display = DisplayStyle.None;
                    screen.pickingMode = PickingMode.Ignore;
                    fade = 0f;
                }
                fill.style.width = Length.Percent(shown * 100f);
            }).Every(50).Until(() => done || screen.panel == null);
        }

        // Recoil teams alternate sides (0 and 2 west, 1 and 3 east); the menu lists one side's slots, then the other's.
        // One digit per team: "1" = Faction I, "2" = Faction II.
        private string SlotFactions(int players)
        {
            int half = Mathf.Max(1, CurrentMap.starts.Length / 2);
            var digits = new char[players];
            for (int team = 0; team < players; team++)
            {
                int side = team % 2, slot = side * half + team / 2;
                digits[team] = Choice(slot, "faction", side == 0 ? 0 : 1, Factions.Count) == 0 ? '1' : '2';
            }
            return new string(digits);
        }

        private void StartFactionMatch(bool productionTest, bool fireTest, bool spectator, int players, string mapKey,
            string mapTitle, string factions = null, bool slopeTest = false, bool sandbox = false)
        {
            var match = factionMatch = Faction2Match.Create(productionTest, fireTest: fireTest, spectator: spectator,
                mapKey: mapKey, mapTitle: mapTitle, players: players, factions: factions, slopeTest: slopeTest, sandbox: sandbox);
            match.HoldCamera(true);
            var hud = Element(root, "screen");
            hud.pickingMode = PickingMode.Position;
            match.AttachOverlay(hud);   // first, so that every panel lies over it
            // A clicked button must not keep the keyboard: Space, which looks at the last alarm, would press it again.
            hud.RegisterCallback<FocusInEvent>(evt => (evt.target as Focusable)?.Blur());
            if (!spectator && !productionTest && !fireTest)
            {
                // Skirmish: the final v3 HUD (MatchHud). Restart keeps the same map, players and factions.
                matchHud = new MatchHud(hud, match, Resources.Load<Texture2D>(Assets + "Maps/" + mapKey),
                    () => ShowFactionMatch(false, players: players, slopeTest: slopeTest, sandbox: sandbox), ShowMenu);
                AddWorldInput(hud, match);
                if (sandbox) AddSandboxPanel(hud, match);
                return;
            }
            matchHud = null;
            var map = Element(hud, "hud-map framed");
            map.pickingMode = PickingMode.Position;
            Text(map, mapTitle.ToUpperInvariant(), "heading");
            Texture(Element(map, "minimap"), "Maps/" + mapKey);
            var resources = Text(hud, "", "framed heading");
            resources.style.position = Position.Absolute;
            resources.style.top = 12;
            resources.style.right = 12;
            resources.style.paddingLeft = resources.style.paddingRight = 12;
            resources.style.paddingTop = resources.style.paddingBottom = 8;

            var controls = Element(hud, "path-test-panel framed");
            controls.pickingMode = PickingMode.Position;
            Text(controls, spectator ? "AI VS AI · SPECTATOR" : fireTest ? "FACTION II · LIGHT TANK FIRE TEST" : productionTest ? "FACTION II · PRODUCTION TEST"
                    : "RECOIL DEATHMATCH", "heading");
            if (productionTest) Text(controls, "Starting stock only for iron · No AI orders", "muted");
            if (fireTest) Text(controls, "10 Light Tanks drive and fire at passive targets · No AI orders", "muted");
            var status = Text(controls, "", "path-test-status");
            if (spectator)
            {
                Text(controls, "Expert vs Expert", "muted");
                var speed = Element(controls, "row path-test-controls");
                Button(speed, "1×", () => match.SetSpectatorSpeed(1));
                Button(speed, "4×", () => match.SetSpectatorSpeed(4));
                Button(speed, "8×", () => match.SetSpectatorSpeed(8));
                var navigation = Element(controls, "row path-test-controls");
                Button(navigation, "Overview", match.Overview);
                var action = Button(navigation, "Last Impact", match.FocusAction);
                action.SetEnabled(false);
                Button(navigation, "Restart", () => ShowFactionMatch(false, spectator: true));
                Button(navigation, "Menu", ShowMenu);
                hud.schedule.Execute(() =>
                {
                    status.text = match.Status;
                    resources.text = match.MatchClock;
                    action.SetEnabled(match.HasImpact);
                }).Every(75);
                return;
            }
            var target = Text(controls, "", "muted");
            var orders = Element(controls, "row path-test-controls");
            Button(orders, "Select Army", match.SelectArmy);
            Button(orders, "Attack Move [F]", match.ArmFight);
            Button(orders, "Stop", match.Stop);
            Button(orders, "Toggle Power", match.Toggle);
            var view = Element(controls, "row path-test-controls");
            Button(view, "Overview", match.Overview);
            Button(view, "Restart", () => ShowFactionMatch(productionTest, fireTest));
            Button(view, "Menu", ShowMenu);
            var motionMode = Button(view, match.MotionModeText, match.ToggleMotionMode);
            var production = Element(controls, "row path-test-controls");
            production.style.flexWrap = Wrap.Wrap;
            match.SelectionChanged += () =>
            {
                production.Clear();
                foreach (var def in match.BuildOptions)
                {
                    var button = Button(production, def.Name, () => match.Build(def.Id));
                    button.tooltip = $"{def.Iron} Iron · {def.Energy} Energy";
                }
            };
            hud.schedule.Execute(() =>
            {
                status.text = match.Status;
                target.text = match.SelectionText;
                resources.text = match.ResourcesText;
                motionMode.text = match.MotionModeText;
            }).Every(75);

            AddWorldInput(hud, match);
        }

        // Left drag selects, left click selects or gives the armed order, right click orders (world under the HUD).
        private void AddWorldInput(VisualElement hud, Faction2Match match)
        {
            // Selection box in the style of the Galangan path test, drawn in panel space.
            var selectionBox = SelectionBox(hud);
            Vector2? drag = null, facingStart = null;
            Vector2 ToPanel(Vector2 screen) =>
                RuntimePanelUtils.ScreenToPanel(hud.panel, new Vector2(screen.x, Screen.height - screen.y));
            void EndDrag()
            {
                drag = null;
                selectionBox.style.display = DisplayStyle.None;
            }
            hud.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.target != hud || Mouse.current == null) return;
                if (evt.button == 1)
                {
                    facingStart = Mouse.current.position.ReadValue();
                    return;
                }
                if (evt.button != 0) return;
                drag = Mouse.current.position.ReadValue();
                hud.CapturePointer(evt.pointerId);
            });
            hud.RegisterCallback<PointerLeaveEvent>(_ => match.PointerOverWorld = false);
            hud.RegisterCallback<PointerMoveEvent>(evt =>
            {
                // Panels sit inside the HUD, so their pointer events bubble up here with another target.
                match.PointerOverWorld = evt.target == hud;
                if (drag == null || Mouse.current == null) return;
                Vector2 now = Mouse.current.position.ReadValue();
                if (match.Armed || (now - drag.Value).sqrMagnitude <= 36f)
                {
                    selectionBox.style.display = DisplayStyle.None;
                    return;
                }
                Vector2 a = ToPanel(drag.Value), b = ToPanel(now);
                selectionBox.style.left = Mathf.Min(a.x, b.x);
                selectionBox.style.top = Mathf.Min(a.y, b.y);
                selectionBox.style.width = Mathf.Abs(a.x - b.x);
                selectionBox.style.height = Mathf.Abs(a.y - b.y);
                selectionBox.style.display = DisplayStyle.Flex;
            });
            hud.RegisterCallback<PointerUpEvent>(evt =>
            {
                if (Mouse.current == null) return;
                Vector2 point = Mouse.current.position.ReadValue();
                bool shift = Keyboard.current?.shiftKey.isPressed == true;
                if (evt.button == 0 && drag.HasValue)
                {
                    var from = drag.Value;
                    EndDrag();
                    if (hud.HasPointerCapture(evt.pointerId)) hud.ReleasePointer(evt.pointerId);
                    if ((point-from).sqrMagnitude > 36f) match.SelectRectangle(from, point, shift);
                    else match.Click(point, false, shift);
                }
                else if (evt.button == 1)
                {
                    var origin = facingStart;
                    facingStart = null;
                    if (evt.target != hud) return;
                    if (origin.HasValue && (point - origin.Value).sqrMagnitude > 36f
                        && match.MoveFacing(origin.Value, point)) return;
                    match.Click(point, true, shift);
                }
            });
            hud.RegisterCallback<PointerCaptureOutEvent>(_ => EndDrag());
                }

        // Sandbox panel (left edge): side, count, every unit and building; pick one, then left-click the map to spawn
        // it (repeatedly) until right-click or picking it again. Remove the selection or every enemy unit but the core.
        private static void AddSandboxPanel(VisualElement hud, Faction2Match match)
        {
            var panel = Element(hud, "framed");
            panel.pickingMode = PickingMode.Position;
            panel.style.position = Position.Absolute;
            panel.style.right = 12;
            panel.style.top = 64;
            panel.style.width = 280;
            panel.style.maxHeight = Length.Percent(62);
            panel.style.paddingLeft = panel.style.paddingRight = 10;
            panel.style.paddingTop = panel.style.paddingBottom = 8;
            Text(panel, "SANDBOX", "heading");
            var hint = Text(panel, "Pick a unit, then left-click the map. Right-click stops.", "muted");
            hint.style.whiteSpace = WhiteSpace.Normal;
            int team = 0, count = 1;
            var teamButtons = new List<(Button Button, int Value)>();
            var countButtons = new List<(Button Button, int Value)>();
            var unitButtons = new List<(Button Button, int Id)>();
            void Mark()
            {
                foreach (var (b, v) in teamButtons) b.EnableInClassList("pause-default", v == team);
                foreach (var (b, v) in countButtons) b.EnableInClassList("pause-default", v == count);
                foreach (var (b, id) in unitButtons) b.EnableInClassList("pause-default", id == match.SpawnDef);
            }
            VisualElement Row()
            {
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.marginTop = 4;
                row.style.flexShrink = 0;
                row.style.minHeight = 28;
                panel.Add(row);
                return row;
            }
            Button Small(VisualElement parent, string label, Action action, bool grow = true)
            {
                var b = Button(parent, label, action, "settings-mode");
                b.style.flexGrow = grow ? 1 : 0;
                b.style.flexBasis = grow ? 0 : StyleKeyword.Auto;
                b.style.minWidth = 0;
                b.style.height = 26;
                b.style.marginLeft = b.style.marginRight = 2;
                b.style.marginTop = b.style.marginBottom = 1;
                b.style.paddingLeft = b.style.paddingRight = 6;
                b.style.fontSize = 13;
                return b;
            }
            void Rearm()
            {
                if (match.SpawnDef != 0) match.ArmSpawn(match.SpawnDef, team, count);
                Mark();
            }
            var sides = Row();
            foreach (var (label, value) in new[] { ("Yours", 0), ("Enemy", 1) })
            {
                var b = Small(sides, label, () => { team = value; Rearm(); });
                teamButtons.Add((b, value));
            }
            var counts = Row();
            foreach (int value in new[] { 1, 5, 10 })
            {
                var b = Small(counts, "×" + value, () => { count = value; Rearm(); });
                countButtons.Add((b, value));
            }
            var list = new ScrollView(ScrollViewMode.Vertical);
            list.style.flexShrink = 1;
            list.style.minHeight = 120;
            list.style.marginTop = 6;
            panel.Add(list);
            var actions = Row();
            Small(actions, "Remove Selected", match.SandboxRemoveSelected);
            Small(actions, "Clear Enemy", () => match.SandboxClear(1));
            Mark();
            bool filled = false;
            panel.schedule.Execute(() =>
            {
                if (!filled)
                {
                    var catalog = new List<(int Id, string Key, string Name, bool Mobile)>(match.SandboxCatalog());
                    if (catalog.Count > 0)
                    {
                        filled = true;
                        catalog.Sort((a, b) => a.Mobile != b.Mobile ? (a.Mobile ? -1 : 1) : string.CompareOrdinal(a.Name + a.Key, b.Name + b.Key));
                        bool? section = null;
                        foreach (var (id, key, name, mobile) in catalog)
                        {
                            if (section != mobile)
                            {
                                section = mobile;
                                Text(list, mobile ? "UNITS" : "BUILDINGS", "muted");
                            }
                            string label = name + (key.EndsWith("_f2") ? "  · II" : "");
                            int pick = id;
                            var b = Small(list, label, () =>
                            {
                                match.ArmSpawn(match.SpawnDef == pick ? 0 : pick, team, count);
                                Mark();
                            }, false);
                            b.style.unityTextAlign = TextAnchor.MiddleLeft;
                            unitButtons.Add((b, pick));
                        }
                    }
                }
                Mark();
            }).Every(250).Until(() => panel.panel == null);
        }

        // Green drag-select rectangle shared by the path test and the Faction II match.
        private static VisualElement SelectionBox(VisualElement hud)
        {
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.style.position = Position.Absolute;
            box.style.display = DisplayStyle.None;
            box.style.backgroundColor = new Color(.55f, 1f, .42f, .10f);
            var edge = new Color(.55f, 1f, .42f, .85f);
            box.style.borderTopColor = box.style.borderBottomColor = edge;
            box.style.borderLeftColor = box.style.borderRightColor = edge;
            box.style.borderTopWidth = box.style.borderBottomWidth = 1;
            box.style.borderLeftWidth = box.style.borderRightWidth = 1;
            hud.Add(box);
            return box;
        }

        private void ShowPathTest()
        {
            pathTest = GalanganPathTest.Create(CurrentMap.key, CurrentMap.title);
            var hud = Element(root, "screen");
            hud.pickingMode = PickingMode.Position;
            AddTankHealthBars(hud, pathTest);

            // Selection box drawn in panel space; selection itself works in screen pixels.
            var selectionBox = SelectionBox(hud);
            Vector2? dragStart = null;
            const float dragThreshold = 6f;
            bool Additive() => Keyboard.current != null && Keyboard.current.shiftKey.isPressed;
            Vector2 ToPanel(Vector2 screen) =>
                RuntimePanelUtils.ScreenToPanel(hud.panel, new Vector2(screen.x, Screen.height - screen.y));
            void EndDrag(int pointerId)
            {
                dragStart = null;
                selectionBox.style.display = DisplayStyle.None;
                if (hud.HasPointerCapture(pointerId)) hud.ReleasePointer(pointerId);
            }

            hud.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button != 0 || evt.target != hud || Mouse.current == null || pathTest.AttackMoveArmed) return;
                dragStart = Mouse.current.position.ReadValue();
                hud.CapturePointer(evt.pointerId);
            });
            hud.RegisterCallback<PointerLeaveEvent>(_ => { if (pathTest != null) pathTest.PointerOverWorld = false; });
            hud.RegisterCallback<PointerMoveEvent>(evt =>
            {
                // Panels sit inside the HUD, so their pointer events bubble up here with another target.
                if (pathTest != null) pathTest.PointerOverWorld = evt.target == hud;
                if (dragStart == null || Mouse.current == null) return;
                Vector2 now = Mouse.current.position.ReadValue();
                if ((now - dragStart.Value).magnitude < dragThreshold)
                {
                    selectionBox.style.display = DisplayStyle.None;
                    return;
                }
                Vector2 a = ToPanel(dragStart.Value), b = ToPanel(now);
                selectionBox.style.left = Mathf.Min(a.x, b.x);
                selectionBox.style.top = Mathf.Min(a.y, b.y);
                selectionBox.style.width = Mathf.Abs(a.x - b.x);
                selectionBox.style.height = Mathf.Abs(a.y - b.y);
                selectionBox.style.display = DisplayStyle.Flex;
            });
            hud.RegisterCallback<PointerUpEvent>(evt =>
            {
                if (Mouse.current == null) return;
                Vector2 now = Mouse.current.position.ReadValue();
                if (evt.button == 0 && pathTest.AttackMoveArmed)
                {
                    if (dragStart != null) EndDrag(evt.pointerId);
                    if (evt.target == hud) pathTest.OrderAtScreenPosition(now, attackMove: true);
                }
                else if (evt.button == 0 && dragStart != null)
                {
                    Vector2 start = dragStart.Value;
                    if ((now - start).magnitude < dragThreshold) pathTest.SelectAtScreenPosition(now, Additive());
                    else pathTest.SelectInScreenRect(start, now, Additive());
                    EndDrag(evt.pointerId);
                }
                else if (evt.button == 1 && evt.target == hud)
                {
                    if (!pathTest.CancelAttackMove())
                        pathTest.OrderAtScreenPosition(now, attackMove: false);
                }
            });
            hud.RegisterCallback<PointerCaptureOutEvent>(evt =>
            {
                dragStart = null;
                selectionBox.style.display = DisplayStyle.None;
            });
            var map = Element(hud, "hud-map framed");
            map.pickingMode = PickingMode.Position;
            Text(map, CurrentMap.title.ToUpperInvariant(), "heading");
            var tile = Element(map, "minimap");
            Texture(tile, "Maps/" + CurrentMap.key);

            var panel = Element(hud, "path-test-panel framed");
            panel.pickingMode = PickingMode.Position;
            var title = Text(panel, "RECOIL QTPFS · EXPERT SKIRMISH", "heading");
            var status = Text(panel, pathTest.Status, "path-test-status");
            var battleStatus = Text(panel, pathTest.BattleStatus, "muted");
            var elevationStatus = Text(panel, pathTest.ElevationStatus, "muted");
            elevationStatus.style.display = DisplayStyle.None;
            var convoyStatus = Text(panel, pathTest.ConvoyStatus, "muted");
            var controls = Element(panel, "row path-test-controls");
            if (pathTest.HasConvoyReplay)
            {
                Button(controls, "Open Gate", () => pathTest.SelectGate(false));
                Button(controls, "Block Gate", () => pathTest.SelectGate(true));
            }
            else Button(controls, "Restart Battle", pathTest.RestartBattle);
            var mode = Button(controls, "Replay", pathTest.ToggleMode);
            mode.style.display = pathTest.HasConvoyReplay ? DisplayStyle.Flex : DisplayStyle.None;
            var playback = Button(controls, "Run / Pause", pathTest.TogglePlayback);
            Button(controls, "Menu", () => ShowPause(false));
            var rate = Dropdown(controls, new List<string> { "1x", "2x", "4x", "8x" }, 2, "Playback speed");
            rate.AddToClassList("path-test-speed");
            rate.RegisterValueChangedCallback(_ => pathTest.PlaybackSpeed = 1 << rate.index);
            var cameraControls = Element(panel, "row path-test-controls");
            Button(cameraControls, "Select All", pathTest.SelectAll);
            Button(cameraControls, "Inspect Tank", pathTest.InspectTank);
            Button(cameraControls, "Overview", pathTest.ShowOverview);
            Button(cameraControls, "Raise View", () => pathTest.TiltCamera(12f));
            Button(cameraControls, "Lower View", () => pathTest.TiltCamera(-12f));
            var commandControls = Element(panel, "row path-test-controls");
            var attackMove = Button(commandControls, "Attack Move [F]", pathTest.ArmAttackMove);
            Text(panel, "Left click / drag: select · Right click: move · Wheel: zoom · Middle drag: orbit · WASD / arrows: pan", "muted");
            AddTankStatsCard(hud, pathTest);
            playback.style.display = DisplayStyle.None;
            rate.style.display = DisplayStyle.None;
            status.schedule.Execute(() =>
            {
                if (pathTest == null) return;
                status.text = pathTest.Status;
                battleStatus.text = pathTest.BattleStatus;
                battleStatus.style.display = string.IsNullOrEmpty(battleStatus.text) ? DisplayStyle.None : DisplayStyle.Flex;
                elevationStatus.text = pathTest.ElevationStatus;
                elevationStatus.style.display = string.IsNullOrEmpty(elevationStatus.text) ? DisplayStyle.None : DisplayStyle.Flex;
                convoyStatus.text = pathTest.ConvoyStatus;
                title.text = pathTest.IsLive ? "RECOIL QTPFS · EXPERT SKIRMISH" : "RECOIL QTPFS · CONVOY PLAYBACK";
                mode.text = pathTest.IsLive ? "Replay" : "Live Battle";
                playback.style.display = pathTest.IsLive ? DisplayStyle.None : DisplayStyle.Flex;
                rate.style.display = pathTest.IsLive ? DisplayStyle.None : DisplayStyle.Flex;
                commandControls.style.display = pathTest.IsLive ? DisplayStyle.Flex : DisplayStyle.None;
                attackMove.SetEnabled(pathTest.SelectedCount > 0);
            }).Every(100);
        }

        private static Color HealthColor(float fraction)
        {
            if (fraction <= .30f) return new Color32(242, 109, 98, 255);
            if (fraction <= .60f) return new Color32(239, 187, 99, 255);
            return new Color32(106, 220, 159, 255);
        }

        private static void AddTankHealthBars(VisualElement hud, GalanganPathTest test)
        {
            const int width = 32;
            var layer = Element(hud, "tank-hp-layer");
            int count = test.TankCount;
            var bars = new (VisualElement Frame, VisualElement Fill)[count * 2];
            for (int i = 0; i < bars.Length; i++)
            {
                var frame = Element(layer, i < count ? "tank-hp" : "tank-hp tank-hp-enemy");
                frame.style.width = width;
                frame.style.display = DisplayStyle.None;
                bars[i] = (frame, Element(frame, "tank-hp-fill"));
            }
            layer.schedule.Execute(() =>
            {
                if (test == null) return;
                for (int i = 0; i < bars.Length; i++)
                {
                    var bar = bars[i];
                    bool visible = test.TryGetHealthBar(i % count, i >= count, out Vector2 point, out float health);
                    bar.Frame.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                    if (!visible) continue;
                    Vector2 panelPoint = RuntimePanelUtils.ScreenToPanel(layer.panel, new Vector2(point.x, Screen.height - point.y));
                    bar.Frame.style.left = panelPoint.x - width * .5f;
                    bar.Frame.style.top = panelPoint.y - 8f;
                    bar.Fill.style.width = Length.Percent(health * 100f);
                    bar.Fill.style.backgroundColor = HealthColor(health);
                }
            }).Every(16);
        }

        private static void AddTankStatsCard(VisualElement hud, GalanganPathTest test)
        {
            var card = Element(hud, "tank-stats framed");
            card.pickingMode = PickingMode.Position;
            card.style.display = DisplayStyle.None;
            var top = Element(card, "tank-stats-header row");
            Texture(Element(top, "tank-stats-portrait"), "Portraits/riot-tank-f2");
            var identity = Element(top, "tank-stats-identity");
            Text(identity, "Riot Tank", "heading tank-stats-name");
            Text(identity, "Faction II · Light armor", "muted tank-stats-type");
            var selection = Text(identity, "", "tank-stats-selection");
            var healthRow = Element(card, "tank-stats-health-row row");
            var healthTitle = Text(healthRow, "HEALTH", "muted tank-stat-label");
            var hp = Text(healthRow, "", "tank-stats-hp-number");
            var fill = Element(Element(card, "tank-stats-health"), "tank-hp-fill");

            var weapons = Element(card, "tank-stats-grid row");
            var movement = Element(card, "tank-stats-grid row");
            Label Stat(VisualElement row, string label)
            {
                var cell = Element(row, "tank-stat");
                Text(cell, label, "muted tank-stat-label");
                return Text(cell, "", "tank-stat-value");
            }
            var damage = Stat(weapons, "DAMAGE / SHOT");
            var range = Stat(weapons, "RANGE");
            var reload = Stat(movement, "RELOAD");
            var speed = Stat(movement, "TOP SPEED");

            card.schedule.Execute(() =>
            {
                if (test == null) return;
                bool visible = test.IsLive && test.SelectedCount > 0 && test.TankStats.HasValue;
                card.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                if (!visible) return;
                var health = test.SelectedHealth();
                var stats = test.TankStats.Value;
                selection.text = health.Damaged > 0
                    ? $"{test.SelectedCount} selected · {health.Damaged} damaged" : $"{test.SelectedCount} selected";
                healthTitle.text = test.SelectedCount > 1 ? "TOTAL HEALTH" : "HEALTH";
                hp.text = $"{health.Current:N0} / {health.Max:N0} HP";
                float fraction = health.Max > 0f ? Mathf.Clamp01(health.Current / health.Max) : 0f;
                fill.style.width = Length.Percent(fraction * 100f);
                fill.style.backgroundColor = HealthColor(fraction);
                damage.text = $"{stats.LightDamage:0.##} light · {stats.HeavyDamage:0.##} heavy";
                range.text = $"{stats.Range:0.##} m";
                reload.text = $"{stats.Reload:0.##} s";
                speed.text = $"{stats.Speed:0.##} m/s";
            }).Every(100);
        }

        private void ScoreSide(VisualElement score, int slot, string alignment)
        {
            var side = Element(score, "score-side " + alignment);
            var title = Text(side, slot == 0 ? "TEAM 1" : "TEAM 2", "heading center");
            int color = Choice(slot, "color", slot == 0 ? 0 : 1, Colors.Count);
            title.style.color = TeamColors[color];
            int size = CurrentMap.starts.Length / 2;
            Text(side, $"{size}/{size}", "heading center");
        }

        private static void ResourceRow(VisualElement parent, string name, string symbol, string tint,
            string incoming, string spending, string stock, bool rising)
        {
            var row = Element(parent, "resource row");
            row.tooltip = $"{name}: {incoming} income, {spending} usage, {stock} in stock";
            row.pickingMode = PickingMode.Position;
            Text(row, symbol, "resource-icon center " + tint);
            Text(row, incoming, "resource-income center");
            Text(row, spending, "resource-spending muted center");
            var value = Element(row, "resource-stock row");
            Text(value, stock, "heading");
            Text(value, rising ? "▲" : "▼", rising ? "income-up" : "income-down");
        }

        private static void AddOrderRow(VisualElement target, Label status, params (string icon, string caption, string color)[] items)
        {
            Button previous = null;
            foreach (var item in items)
            {
                var button = new Button { tooltip = item.caption };
                Style(button, "order " + item.color);
                Texture(Element(button, "order-icon"), "Icons/" + item.icon);
                button.clicked += () =>
                {
                    previous?.RemoveFromClassList("order-active");
                    previous = button;
                    previous.AddToClassList("order-active");
                    status.text = item.caption;
                };
                target.Add(button);
            }
        }

        private void ClosePause()
        {
            pause?.RemoveFromHierarchy();
            pause = null;
            settingsOpen = false;
            if (pathTest != null) pathTest.Suspended = false;
            factionMatch?.SetPaused(false);
        }

        private void ShowPause(bool settings)
        {
            ClosePause();
            settingsOpen = settings;
            if (pathTest != null) pathTest.Suspended = true;
            factionMatch?.SetPaused(true);
            pause = Element(root, "screen pause-overlay");
            pause.pickingMode = PickingMode.Position;
            var menu = Element(pause, "pause-card framed");
            Text(menu, settings ? "SETTINGS" : "PAUSED", "heading pause-title");
            if (settings)
            {
                AddSettings(menu, () => ShowPause(true));
                Button(menu, "Back", () => ShowPause(false), "pause-button");
                return;
            }
            Button(menu, "Resume", ClosePause, "pause-button pause-default");
            Button(menu, "Settings", () => ShowPause(true), "pause-button");
            if (factionMatch != null)
            {
                bool productionTest = factionMatch.ProductionTest, fireTest = factionMatch.FireTest, spectator = factionMatch.Spectator;
                Button(menu, productionTest || fireTest || spectator ? "Restart Test" : "Restart Match",
                    () => ShowFactionMatch(productionTest, fireTest, spectator), "pause-button");
            }
            else Button(menu, IsPathTest ? "Restart Test" : "Restart Preview", ShowHud, "pause-button");
            Button(menu, "Back to Skirmish", ShowMenu, "pause-button");
        }
    }
}
