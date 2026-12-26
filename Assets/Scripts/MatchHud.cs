using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Rts.Ui
{
    /// <summary>
    /// In-match HUD, a copy of the final v3 HUD (rts-pc-v3 game/RTSPC.sdd/LuaUI/hud.lua, commit fe1018d): same
    /// panels, sizes, colours, fonts, icons, hover help and one-second info card. Coordinates are v3's: 1280 × 720
    /// units with the origin at the bottom left; the UI panel uses the same scale (reference 1280 × 720, Shrink).
    /// Recoil sends the data (HUD and CARD lines), this class only draws and turns clicks into orders.
    /// </summary>
    internal sealed class MatchHud
    {
        // v3 palette (hud.lua `warna`), linear values as given to gl.Color, i.e. sRGB on screen.
        private static readonly Color Bingkai = new(.20f, .23f, .26f), Garis = new(.24f, .28f, .32f),
            PanelFill = new(.05f, .06f, .07f, .88f), Lapis = new(.10f, .12f, .14f), Sorot = new(.12f, .31f, .48f),
            Cekung = new(.16f, .19f, .22f), Tinta = new(.90f, .90f, .93f), Redup = new(.55f, .61f, .66f),
            Aksen = new(.24f, .56f, .84f), Sehat = new(.30f, .78f, .48f), Merah = new(.92f, .30f, .26f),
            IkonBesi = new(.78f, .50f, .26f), IkonBesiAtas = new(.95f, .72f, .45f), IkonEnergi = new(.50f, .76f, .98f);
        private static readonly Color Gerak = new(.03f, .44f, .31f), Serang = new(.56f, .07f, .08f),
            Sikap = new(.13f, .40f, .66f), Antre = new(.55f, .39f, .20f);
        private static readonly Color BlokIkon = new(.05f, .06f, .07f, .92f), BlokMasuk = new(.12f, .31f, .48f, .92f),
            BlokKeluar = new(.16f, .19f, .22f, .92f), BlokStok = new(.09f, .11f, .13f, .92f);

        private const float Kolom = 176f;
        private const int KolomPerintah = 5;
        private const float RadPerintah = 15f, LangkahPerintah = 32f;

        private static readonly Dictionary<int, (string Name, string Help, string[] States)> Orders = new()
        {
            [Faction2Match.CmdMove] = ("Move", "Click a destination.", null),
            [Faction2Match.CmdAttack] = ("Attack", "Choose a target. Shortcut A.", null),
            [Faction2Match.CmdFight] = ("Attack Move", "Move while engaging enemies.", null),
            [Faction2Match.CmdPatrol] = ("Patrol", "Choose a patrol point.", null),
            [Faction2Match.CmdGuard] = ("Guard", "Choose a unit to guard.", null),
            [Faction2Match.CmdRepair] = ("Repair", "Choose a damaged unit.", null),
            [Faction2Match.CmdReclaim] = ("Reclaim", "Choose an object to reclaim.", null),
            [Faction2Match.CmdStop] = ("Stop", "Clear current orders.", null),
            [Faction2Match.CmdWait] = ("Wait", "Pause or resume orders.", null),
            [Faction2Match.CmdOnOff] = ("Power", "Turn the building on or off.", new[] { "Off", "On" }),
            [Faction2Match.CmdFireState] = ("Fire Stance", "Set when the unit fires.", new[] { "Hold Fire", "Return Fire", "Fire at Will" }),
            [Faction2Match.CmdMoveState] = ("Move Stance", "Set how freely the unit moves.", new[] { "Hold", "Maneuver", "Roam" }),
            [Faction2Match.CmdRepeat] = ("Repeat", "Repeat queued orders.", new[] { "Off", "On" }),
        };
        private static readonly Dictionary<int, string> Icons = new()
        {
            [Faction2Match.CmdMove] = "move", [Faction2Match.CmdAttack] = "attack", [Faction2Match.CmdFight] = "fight",
            [Faction2Match.CmdPatrol] = "patrol", [Faction2Match.CmdGuard] = "guard", [Faction2Match.CmdRepair] = "repair",
            [Faction2Match.CmdReclaim] = "reclaim", [Faction2Match.CmdStop] = "stop", [Faction2Match.CmdWait] = "wait",
            [Faction2Match.CmdOnOff] = "onoff", [Faction2Match.CmdFireState] = "fire_state",
            [Faction2Match.CmdMoveState] = "move_state", [Faction2Match.CmdRepeat] = "repeat",
        };
        private static Color Category(int cmd) => cmd switch
        {
            Faction2Match.CmdMove or Faction2Match.CmdFight or Faction2Match.CmdPatrol or Faction2Match.CmdGuard => Gerak,
            Faction2Match.CmdAttack => Serang,
            Faction2Match.CmdFireState or Faction2Match.CmdMoveState or Faction2Match.CmdOnOff => Sikap,
            _ => Antre,
        };

        private sealed class Hit
        {
            internal Rect Area;
            internal Action<int> Act;
            internal string Help;
            internal int Def = -1;
        }

        private readonly Faction2Match match;
        private readonly VisualElement layer;
        private readonly VisualElement minimap;
        private readonly Texture2D mapTexture;
        private readonly Action restart, back;
        private readonly Font body, heading;
        private readonly Dictionary<string, Texture2D> textures = new();
        private readonly List<Hit> hits = new();
        private readonly List<(Vector2 Point, int Team, bool Selected)> dots = new();
        private readonly List<(Vector2 Point, float Age)> alarms = new();
        private readonly Vector2[] footprint = new Vector2[4];
        private float w, h;
        private Rect? grid, leftActive, commandPanel, result;
        private Rect mapPanel, mapArea, resources, score;
        private int scroll, scrollMax;
        private int? hoverDef;
        private float hoverSince;
        private string message, lastNotice;
        private float messageUntil;
        private bool panning;

        internal VisualElement Root => layer;

        internal MatchHud(VisualElement parent, Faction2Match match, Texture2D mapTexture, Action restart, Action back)
        {
            this.match = match;
            this.mapTexture = mapTexture;
            this.restart = restart;
            this.back = back;
            body = Resources.Load<Font>("RtsUi/Hud/Fonts/Barlow-Medium");
            heading = Resources.Load<Font>("RtsUi/Hud/Fonts/BarlowCondensed-Bold");
            layer = new VisualElement { name = "v3-hud", pickingMode = PickingMode.Ignore };
            layer.style.position = Position.Absolute;
            layer.style.left = layer.style.top = layer.style.right = layer.style.bottom = 0;
            parent.Add(layer);
            minimap = new VisualElement { pickingMode = PickingMode.Position };
            minimap.style.position = Position.Absolute;
            minimap.generateVisualContent += DrawMinimapOverlay;
            layer.RegisterCallback<PointerDownEvent>(OnPointerDown);
            layer.RegisterCallback<PointerMoveEvent>(OnPointerMove);
            layer.RegisterCallback<PointerUpEvent>(_ => panning = false);
            layer.RegisterCallback<WheelEvent>(OnWheel);
            layer.schedule.Execute(Rebuild).Every(33);
        }

        // ---------------------------------------------------------------- drawing helpers (v3 coordinates)

        private float Scale => layer.resolvedStyle.width > 0 ? Screen.width / layer.resolvedStyle.width : 1f;

        private Vector2 MouseV3()
        {
            var mouse = Mouse.current;
            if (mouse == null) return new Vector2(-999, -999);
            var p = mouse.position.ReadValue();
            return p / Scale;
        }

        private static bool Inside(Rect r, Vector2 p) => p.x >= r.x && p.x <= r.xMax && p.y >= r.y && p.y <= r.yMax;

        private VisualElement Box(float x, float y, float bw, float bh, Color c, VisualElement parent = null)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.style.position = Position.Absolute;
            e.style.left = Mathf.Round(x);
            e.style.top = Mathf.Round(h - y - bh);
            e.style.width = Mathf.Max(1f, Mathf.Round(x + bw) - Mathf.Round(x));
            e.style.height = Mathf.Max(1f, Mathf.Round(y + bh) - Mathf.Round(y));
            e.style.backgroundColor = c;
            (parent ?? layer).Add(e);
            return e;
        }

        // Blocks the world below a panel (clicks, selection box) like v3 hud.IsAbove.
        private void Solid(Rect r)
        {
            var e = Box(r.x, r.y, r.width, r.height, Color.clear);
            e.pickingMode = PickingMode.Position;
        }

        private void Panel(Rect r)
        {
            Box(r.x, r.y - 2, r.width, r.height, new Color(0, 0, 0, .20f));
            Box(r.x, r.y, r.width, r.height, Bingkai);
            Box(r.x + 1, r.y + 1, r.width - 2, r.height - 2, PanelFill);
            Box(r.x + 1, r.y + r.height - 3, r.width - 2, 2, Aksen);
            Solid(r);
        }

        // v3 teks(): y is the text baseline, align "" (left), "c" or "r"; too long → shrink to 85 %, then "…".
        private Label Text(string s, float x, float y, float size, Color c, string align = "", float max = 0f, bool title = false)
        {
            var label = new Label(s) { pickingMode = PickingMode.Ignore };
            var font = title ? heading : body;
            if (font != null) label.style.unityFontDefinition = FontDefinition.FromFont(font);
            label.style.position = Position.Absolute;
            label.style.fontSize = size;
            label.style.color = c;
            label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0;
            label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0;
            label.style.whiteSpace = WhiteSpace.NoWrap;
            label.style.unityFontStyleAndWeight = FontStyle.Normal;
            float width = max > 0 ? max : 400f;
            if (max > 0)
            {
                label.style.overflow = Overflow.Hidden;
                label.style.textOverflow = TextOverflow.Ellipsis;
            }
            label.style.width = width;
            label.style.unityTextAlign = align == "c" ? TextAnchor.UpperCenter : align == "r" ? TextAnchor.UpperRight : TextAnchor.UpperLeft;
            float left = align == "c" ? x - width / 2 : align == "r" ? x - width : x;
            label.style.left = Mathf.Round(left);
            // Barlow cap height ≈ 0.70 em and the label box starts ≈ 0.22 em above the cap line.
            label.style.top = Mathf.Round(h - y - size * .92f);
            layer.Add(label);
            return label;
        }

        private void Title(string s, float x, float y, float size, Color c, string align = "", float max = 0f) =>
            Text(s, x, y, max > 0f && s.Length > 10 ? Mathf.Clamp(max / TitleWidth(s), size * .85f, size) : size, c, align, max, true);

        // Width of a title at size 1.
        private float TitleWidth(string s)
        {
            if (heading == null) return .001f;
            if (titleWidths.TryGetValue(s, out float width)) return width;
            const int pixels = 64;
            heading.RequestCharactersInTexture(s, pixels);
            foreach (char letter in s) if (heading.GetCharacterInfo(letter, out var info, pixels)) width += info.advance;
            return titleWidths[s] = (width + 2f) / pixels;
        }
        private readonly Dictionary<string, float> titleWidths = new();

        private void Bar(float x, float y, float bw, float bh, float value, Color c)
        {
            Box(x, y, bw, bh, Cekung);
            float n = Mathf.Clamp01(value);
            if (n > 0) Box(x, y, bw * n, bh, c);
        }

        private Texture2D Tex(string path)
        {
            if (!textures.TryGetValue(path, out var texture)) textures[path] = texture = Resources.Load<Texture2D>(path);
            return texture;
        }

        private void Image(string path, float x, float y, float side, Color tint)
        {
            var texture = Tex(path);
            if (texture == null) return;
            var e = Box(x, y, side, side, Color.clear);
            e.style.backgroundImage = texture;
            e.style.unityBackgroundImageTintColor = tint;
        }

        private void Portrait(int def, float x, float y, float side) =>
            Image("RtsUi/Portraits/" + match.DefinitionKey(def).Replace('_', '-'), x, y, side, Color.white);

        private void Circle(float cx, float cy, float r, Color c)
        {
            var e = Box(cx - r, cy - r, 2 * r, 2 * r, c);
            e.style.borderTopLeftRadius = e.style.borderTopRightRadius = r;
            e.style.borderBottomLeftRadius = e.style.borderBottomRightRadius = r;
        }

        private static Color Lighter(Color c, float k) => new(c.r + (1 - c.r) * k, c.g + (1 - c.g) * k, c.b + (1 - c.b) * k, 1);

        private void RoundButton(float cx, float cy, float r, string icon, Color basis, bool hover, Color? ring, bool off)
        {
            if (ring is Color ringColor) Circle(cx, cy, r + 2, ringColor);
            Circle(cx, cy, r, off ? Cekung : hover ? Lighter(basis, .25f) : basis);
            float s = r * 1.15f;
            Image("RtsUi/Hud/Commands/" + icon, cx - s / 2, cy - s / 2, s, off ? Redup : Color.white);
        }

        private void Action(float x, float y, float aw, float ah, Action<int> act, string help, int def = -1) =>
            hits.Add(new Hit { Area = new Rect(x, y, aw, ah), Act = act, Help = help, Def = def });

        private static string Number(float value) =>
            Mathf.RoundToInt(value).ToString("#,0", CultureInfo.InvariantCulture);

        // ---------------------------------------------------------------- frame

        private void Rebuild()
        {
            w = layer.resolvedStyle.width;
            h = layer.resolvedStyle.height;
            if (float.IsNaN(w) || w <= 0) return;
            var hud = match.Hud;
            layer.Clear();
            hits.Clear();
            grid = leftActive = commandPanel = result = null;
            var mouse = MouseV3();
            float petaW = 156f * Mathf.Min(1f, match.MapWidth / Mathf.Max(1f, match.MapDepth));
            float petaH = 156f * Mathf.Min(1f, match.MapDepth / Mathf.Max(1f, match.MapWidth));
            resources = new Rect(w - 204, h - 76, 204, 76);
            mapPanel = new Rect(0, h - 188, 176, 188);
            score = new Rect((w - 300) / 2, h - 42, 300, 42);
            mapArea = new Rect(10 + (156 - petaW) / 2, h - 178 + (156 - petaH) / 2, petaW, petaH);

            if (hud != null && match.Selection.Count > 0)
            {
                float bottom = 0;
                var commands = hud.Commands.Where(c => Orders.ContainsKey(c.Id)).ToList();
                if (!hud.Factory && commands.Count > 0)
                {
                    commandPanel = new Rect(0, 0, Kolom, Mathf.Ceil(commands.Count / (float)KolomPerintah) * LangkahPerintah + 14);
                    bottom = commandPanel.Value.height;
                }
                leftActive = new Rect(0, bottom, Kolom, hud.Builds.Count > 0 ? 150 : 100);
                if (hud.Builds.Count > 0) DrawBuildList(hud, leftActive.Value, mouse);
                else DrawSelection(hud, leftActive.Value, mouse);
                if (commandPanel is Rect cp) DrawCommands(commands, cp, mouse);
            }
            DrawMap(mapPanel);
            if (hud != null)
            {
                DrawResources(hud, resources);
                DrawScore(hud, score);
                DrawResult(hud);
            }
            DrawMessage();
            DrawHover(mouse);
        }

        // ---------------------------------------------------------------- panels

        private void DrawSelection(Faction2Match.HudState hud, Rect r, Vector2 mouse)
        {
            Panel(r);
            float x = r.x + 10, y = r.y;
            var types = match.SelectionTypes(out float hp, out float maxHp);
            int count = types.Sum(t => t.Count);
            if (count == 1)
            {
                int def = types[0].Def;
                var card = match.CardFor(def);
                Box(x, y + 10, 58, 58, Bingkai);
                Box(x + 1, y + 11, 56, 56, Lapis);
                Portrait(def, x + 2, y + 12, 54);
                float tx = x + 66, width = r.width - 86;
                Title(match.DefinitionName(def), tx, y + r.height - 24, 15, Tinta, "", width);
                Text(card?.Role ?? "", tx, y + r.height - 38, 10.5f, Redup, "", width);
                if (hud.ActivityDef >= 0 && hud.ActivityOwn)
                {
                    Text($"Building {Mathf.FloorToInt(hud.ActivityProgress * 100)}%", tx, y + 30, 10.5f, Tinta, "", width);
                    Bar(tx, y + 22, width, 4, hud.ActivityProgress, Aksen);
                }
                else
                {
                    Text($"{Number(hp)} / {Number(maxHp)} HP", tx, y + 30, 10.5f, Tinta, "", width);
                    Bar(tx, y + 22, width, 4, hp / Mathf.Max(1, maxHp), hp < maxHp * .35f ? Merah : Sehat);
                }
                if (!string.IsNullOrEmpty(card?.Range)) Text(card.Range, tx, y + 8, 10, Aksen, "", width);
                return;
            }
            Title($"{count} units", x, y + r.height - 24, 15, Tinta);
            Text($"{Number(hp)} / {Number(maxHp)} HP", x, y + r.height - 38, 10.5f, Redup);
            Bar(x, y + r.height - 46, r.width - 20, 3, hp / Mathf.Max(1, maxHp), Sehat);
            float step = Mathf.Min(31, (r.width - 20) / Mathf.Max(1, types.Length));
            for (int i = 0; i < types.Length; i++)
            {
                var (def, n) = types[i];
                float bx = x + i * step;
                var item = new Rect(bx, y + 8, step - 3, 36);
                Box(bx, item.y, item.width, item.height, Inside(item, mouse) ? Sorot : Lapis);
                Portrait(def, bx + 1, item.y + 8, item.width - 2);
                Text(n.ToString(CultureInfo.InvariantCulture), bx + item.width - 3, item.y + 2, 9.5f, Tinta, "r");
                var card = match.CardFor(def);
                string detail = match.DefinitionName(def) + (string.IsNullOrEmpty(card?.Range) ? "" : " · " + card.Range);
                int pick = def;
                Action(item.x, item.y, item.width, item.height, _ => match.SelectType(pick), detail);
            }
        }

        private void DrawBuildList(Faction2Match.HudState hud, Rect r, Vector2 mouse)
        {
            Panel(r);
            const int kolom = 3;
            const float celah = 4, lebarGulir = 6;
            float x = r.x + 10, bw = r.width - 20;
            float sisi = Mathf.Floor((bw - lebarGulir - (kolom - 1) * celah) / kolom);
            var types = match.SelectionTypes(out _, out _);
            int count = types.Sum(t => t.Count);
            string name = count == 1 ? match.DefinitionName(types[0].Def) : $"{count} units";
            float top = r.y + r.height;
            float rightButtons = x + bw;
            if (hud.Factory)
            {
                foreach (int id in new[] { Faction2Match.CmdRepeat, Faction2Match.CmdWait })
                {
                    var item = hud.Commands.FirstOrDefault(c => c.Id == id);
                    if (item == null) continue;
                    const float rad = 9;
                    float cx = rightButtons - rad, cy = top - 17;
                    var area = new Rect(cx - rad, cy - rad, 2 * rad, 2 * rad);
                    rightButtons = area.x - 5;
                    bool on = id == Faction2Match.CmdRepeat && item.State == 2;
                    RoundButton(cx, cy, rad, Icons[id], Antre, Inside(area, mouse), on ? Aksen : null, false);
                    string help = id == Faction2Match.CmdRepeat ? $"Repeat {(on ? "on" : "off")}: loop the production queue"
                        : "Wait: pause or resume production";
                    int cmd = id;
                    Action(area.x, area.y, area.width, area.height, button => match.Command(cmd, button == 3), help);
                }
            }
            Title(name, x, top - 22, 15, Tinta, "", rightButtons - x - 4);
            int total = hud.Queue.Values.Sum();
            string shortage = Shortage(hud);
            string status = shortage
                ?? (hud.ActivityDef >= 0 && !hud.ActivityOwn
                    ? $"{match.DefinitionName(hud.ActivityDef)} {(hud.ActivityProgress >= .999f ? 100 : Mathf.FloorToInt(hud.ActivityProgress * 100))}%"
                    : hud.Factory ? "Idle" : "Build");
            if (total > 0) status += " · Queue " + total;
            Text(status, x, top - 36, 10, shortage != null ? Merah : Redup, "", bw);
            var area2 = new Rect(x, r.y + 8, bw, r.height - 50);
            int shown = Mathf.Max(1, Mathf.FloorToInt((area2.height + celah) / (sisi + celah)));
            scrollMax = Mathf.Max(0, Mathf.CeilToInt(hud.Builds.Count / (float)kolom) - shown);
            scroll = Mathf.Clamp(scroll, 0, scrollMax);
            grid = area2;
            int armed = match.ArmedCommand;
            for (int i = 0; i < hud.Builds.Count; i++)
            {
                int row = i / kolom - scroll;
                if (row < 0 || row >= shown) continue;
                var (def, disabled) = hud.Builds[i];
                float bx = x + i % kolom * (sisi + celah);
                float by = area2.y + area2.height - sisi - row * (sisi + celah);
                var button = new Rect(bx, by, sisi, sisi);
                bool hover = Inside(button, mouse), chosen = armed == -def;
                Box(bx, by, sisi, sisi, hover || chosen ? Aksen : Bingkai);
                Box(bx + 1, by + 1, sisi - 2, sisi - 2, disabled ? Cekung : Lapis);
                Portrait(def, bx + 2, by + 2, sisi - 4);
                if (disabled) Box(bx + 1, by + 1, sisi - 2, sisi - 2, new Color(0, 0, 0, .55f));
                if (hover || chosen) Box(bx + 1, by + 1, sisi - 2, 2, Aksen);
                if (hud.ActivityDef == def && !hud.ActivityOwn)
                    Bar(bx + 3, by + 3, sisi - 6, 3, hud.ActivityProgress, shortage != null ? Merah : Aksen);
                if (hud.Queue.TryGetValue(def, out int queued) && queued > 0)
                {
                    string label = queued.ToString(CultureInfo.InvariantCulture);
                    float countW = Mathf.Max(15, label.Length * 6 + 6);
                    Box(bx + sisi - countW - 2, by + sisi - 16, countW, 14, Aksen);
                    Title(label, bx + sisi - countW * .5f - 2, by + sisi - 13, 10.5f, Color.white, "c", countW);
                }
                var card = match.CardFor(def);
                var (iron, energy) = match.DefinitionCost(def);
                string help = (card?.Short ?? match.DefinitionName(def)) + $" · {Number(iron)} iron · {Number(energy)} energy";
                int option = def;
                Action(bx, by, sisi, sisi, mouseButton =>
                {
                    var keyboard = Keyboard.current;
                    int n = keyboard?.ctrlKey.isPressed == true ? 20 : keyboard?.shiftKey.isPressed == true ? 5 : 1;
                    match.BuildOption(option, mouseButton == 3, n);
                }, help, def);
            }
            if (scrollMax > 0)
            {
                float tinggi = area2.height * shown / (shown + scrollMax);
                Box(x + bw - 3, area2.y, 3, area2.height, Cekung);
                Box(x + bw - 3, area2.y + area2.height - tinggi - (area2.height - tinggi) * scroll / scrollMax, 3, tinggi, Aksen);
            }
        }

        // v3 bacaAktivitas: production stalls when a resource is being pulled faster than it comes in and stock is low.
        private string Shortage(Faction2Match.HudState hud)
        {
            if (hud.ActivityDef < 0 || hud.ActivityOwn) return null;
            var (iron, energy) = match.DefinitionCost(hud.ActivityDef);
            bool lowIron = iron > 0 && hud.IronNeed > .05f && hud.IronStock < Mathf.Max(1, hud.IronNeed * .5f);
            bool lowEnergy = energy > 0 && hud.EnergyNeed > .05f && hud.EnergyStock < Mathf.Max(1, hud.EnergyNeed * .5f);
            if (!lowIron && !lowEnergy) return null;
            return "Waiting for " + (lowIron ? (lowEnergy ? "iron and energy" : "iron") : "energy");
        }

        private void DrawCommands(List<Faction2Match.HudCommand> commands, Rect r, Vector2 mouse)
        {
            Panel(r);
            int armed = match.ArmedCommand;
            for (int i = 0; i < commands.Count; i++)
            {
                var item = commands[i];
                int c = i % KolomPerintah, b = i / KolomPerintah;
                float cx = r.x + 9 + RadPerintah + c * LangkahPerintah;
                float cy = r.y + r.height - 9 - RadPerintah - b * LangkahPerintah;
                var area = new Rect(cx - RadPerintah, cy - RadPerintah, 2 * RadPerintah, 2 * RadPerintah);
                var (name, help, states) = Orders[item.Id];
                string state = states != null && item.State >= 1 && item.State <= states.Length ? states[item.State - 1] : null;
                bool on = state == "On";
                Color? ring = armed == item.Id ? Tinta : on ? Aksen : null;
                RoundButton(cx, cy, RadPerintah, Icons[item.Id], Category(item.Id), Inside(area, mouse), ring, item.Disabled);
                if (states != null && item.States > 2)
                    for (int k = 1; k <= item.States; k++)
                        Circle(cx - (item.States - 1) * 3 + (k - 1) * 6, cy - RadPerintah + 4, 1.7f,
                            k <= item.State ? Color.white : new Color(1, 1, 1, .3f));
                string text = name + (state != null ? ": " + state : "") + "  ·  " + help;
                int cmd = item.Id;
                bool disabled = item.Disabled;
                Action(area.x, area.y, area.width, area.height, button => { if (!disabled) match.Command(cmd, button == 3); }, text);
            }
        }

        private void Triangle(Vector2 a, Vector2 b, Vector2 c, Color color)
        {
            float minX = Mathf.Min(a.x, Mathf.Min(b.x, c.x)), minY = Mathf.Min(a.y, Mathf.Min(b.y, c.y));
            float maxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x)), maxY = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
            var e = Box(minX, minY, maxX - minX, maxY - minY, Color.clear);
            float bh = maxY - minY;
            Vector2 Local(Vector2 p) => new(p.x - minX, bh - (p.y - minY));
            e.generateVisualContent += context =>
            {
                var painter = context.painter2D;
                painter.fillColor = color;
                painter.BeginPath();
                painter.MoveTo(Local(a));
                painter.LineTo(Local(b));
                painter.LineTo(Local(c));
                painter.ClosePath();
                painter.Fill();
            };
        }

        // 14 × 14 icons: iron ingot (trapezoid) and energy bolt.
        private void IconIron(float x, float y)
        {
            Triangle(new(x, y + 2), new(x + 14, y + 2), new(x + 11, y + 10), IkonBesi);
            Triangle(new(x, y + 2), new(x + 11, y + 10), new(x + 3, y + 10), IkonBesi);
            Box(x + 3, y + 10, 8, 2, IkonBesiAtas);
        }

        private void IconEnergy(float x, float y)
        {
            Triangle(new(x + 9, y + 14), new(x + 2, y + 6), new(x + 7, y + 6), IkonEnergi);
            Triangle(new(x + 7, y + 8), new(x + 12, y + 8), new(x + 4, y), IkonEnergi);
        }

        private void Stock(string name, float stock, float income, float usage, bool iron, float x, float y)
        {
            const float t = 24;
            Box(x, y, 24, t, BlokIkon);
            if (iron) IconIron(x + 5, y + 5); else IconEnergy(x + 5, y + 5);
            Box(x + 24, y, 46, t, BlokMasuk);
            Text($"+{income.ToString("0.0", CultureInfo.InvariantCulture)}", x + 47, y + 7, 11, Tinta, "c", 42);
            Box(x + 70, y, 46, t, BlokKeluar);
            Text($"-{usage.ToString("0.0", CultureInfo.InvariantCulture)}", x + 93, y + 7, 11, Redup, "c", 42);
            Box(x + 116, y, 88, t, BlokStok);
            Title(Number(stock), x + 124, y + 5, 15, Tinta, "", 58);
            float net = income - usage, cx = x + 193, cy = y + t / 2;
            if (net >= 0) Triangle(new(cx - 5, cy - 3), new(cx + 5, cy - 3), new(cx, cy + 4), Sehat);
            else Triangle(new(cx - 5, cy + 3), new(cx, cy - 4), new(cx + 5, cy + 3), Merah);
            Action(x, y, 204, t, _ => { }, string.Format(CultureInfo.InvariantCulture,
                "{0}: +{1:0.0} income · -{2:0.0} usage · net {3:+0.0;-0.0}/s · {4} in stock", name, income, usage, net, Number(stock)));
        }

        // Unit cap (user 2026-12-22): a squad of 6 takes 6 seats. Red when the cap is reached.
        private void Seats(Faction2Match.HudState hud, float x, float y)
        {
            const float t = 24;
            Box(x, y, 116, t, BlokKeluar);
            Text("Units", x + 10, y + 7, 11, Redup, "", 100);
            Box(x + 116, y, 88, t, BlokStok);
            Title($"{Number(hud.Seats)} / {Number(hud.SeatCap)}", x + 124, y + 5, 15, hud.Seats >= hud.SeatCap ? Merah : Tinta, "", 76);
            Action(x, y, 204, t, _ => { }, $"Units: {Number(hud.Seats)} of {Number(hud.SeatCap)} · every trooper in a squad counts as one");
        }

        private void DrawResources(Faction2Match.HudState hud, Rect r)
        {
            Stock("Iron", hud.IronStock, hud.IronIn, hud.IronOut, true, r.x, r.y + 52);
            Stock("Energy", hud.EnergyStock, hud.EnergyIn, hud.EnergyOut, false, r.x, r.y + 26);
            Seats(hud, r.x, r.y);
            for (int i = 0; i < 2; i++) Box(r.x, r.y + 24 + 26 * i, r.width, 2, new Color(.03f, .04f, .05f, .92f));
            Solid(r);
        }

        private void DrawMap(Rect r)
        {
            Panel(r);
            Title("MAP", r.x + 10, r.y + r.height - 17, 11, Redup);
            var m = mapArea;
            Box(m.x - 1, m.y - 1, m.width + 2, m.height + 2, Bingkai);
            Box(m.x, m.y, m.width, m.height, Cekung);
            minimap.style.left = Mathf.Round(m.x);
            minimap.style.top = Mathf.Round(h - m.y - m.height);
            minimap.style.width = Mathf.Round(m.width);
            minimap.style.height = Mathf.Round(m.height);
            minimap.style.backgroundImage = mapTexture;
            layer.Add(minimap);
            minimap.MarkDirtyRepaint();
        }

        // Unit dots, alarms and the camera's ground footprint over the map picture.
        private void DrawMinimapOverlay(MeshGenerationContext context)
        {
            var rect = minimap.contentRect;
            if (rect.width <= 0) return;
            var painter = context.painter2D;
            match.MinimapUnits(dots);
            Vector2 ToLocal(Vector2 p) => OnPicture(p) * new Vector2(rect.width, rect.height);
            foreach (var dot in dots)
            {
                var c = match.TeamColor(dot.Team);
                painter.fillColor = dot.Selected ? Color.white : c;
                var q = ToLocal(dot.Point);
                painter.BeginPath();
                painter.Arc(q, dot.Selected ? 1.8f : 1.4f, 0, 360);
                painter.Fill();
            }
            // Under attack: three waves run inwards, then the place keeps blinking.
            match.MinimapAlarms(alarms);
            foreach (var (point, age) in alarms)
            {
                float wave = age % .6f / .6f;
                painter.strokeColor = new Color(1f, .36f, .26f, age < 1.8f ? .35f + .65f * wave : .55f + .4f * Mathf.Cos(age * 7f));
                painter.lineWidth = 1.4f;
                painter.BeginPath();
                painter.Arc(ToLocal(point), age < 1.8f ? Mathf.Lerp(15f, 4f, wave) : 4f, 0, 360);
                painter.Stroke();
            }
            if (match.CameraFootprint(footprint))
            {
                painter.strokeColor = new Color(1, 1, 1, .85f);
                painter.lineWidth = 1f;
                painter.BeginPath();
                painter.MoveTo(Clamp(ToLocal(footprint[0]), rect));
                for (int i = 1; i < 4; i++) painter.LineTo(Clamp(ToLocal(footprint[i]), rect));
                painter.ClosePath();
                painter.Stroke();
            }
        }

        private static Vector2 Clamp(Vector2 p, Rect r) => new(Mathf.Clamp(p.x, 0, r.width), Mathf.Clamp(p.y, 0, r.height));

        private void DrawScore(Faction2Match.HudState hud, Rect r)
        {
            Panel(r);
            float x = r.x, y = r.y, mid = x + r.width * .5f;
            int seconds = Mathf.FloorToInt(match.Seconds);
            Title("DEATHMATCH", mid, y + 23, 12, Tinta, "c", 120);
            Text($"{seconds / 60:00}:{seconds % 60:00}", mid, y + 9, 11, Redup, "c", 120);
            for (int team = 0; team < 2; team++)
            {
                var c = match.TeamColor(team);
                int left = hud.Left[team], start = Mathf.Max(1, hud.Start[team]);
                float kiri = team == 0 ? x + 10 : x + r.width - 100;
                Box(team == 0 ? x + 1 : x + r.width - 5, y + 1, 4, r.height - 2, c);
                Text(team == 0 ? "TEAM 1" : "TEAM 2", kiri + 45, y + 26, 10, Redup, "c", 90);
                Title($"{left} / {start}", kiri + 45, y + 9, 16, Tinta, "c", 90);
                Bar(kiri, y + 5, 90, 2, Mathf.Min(1f, left / (float)start), c);
            }
            Action(x, y, r.width, r.height, _ => { }, "Destroy every enemy Command Core");
        }

        private void DrawResult(Faction2Match.HudState hud)
        {
            if (hud.Winner == -1) return;
            float x = w * .5f - 180, y = h * .54f - 71;
            var r = new Rect(x, y, 360, 146);
            result = r;
            Panel(r);
            string caption = hud.Winner == -2 ? "Match drawn" : hud.Winner == 0 ? "Team 1 wins" : "Team 2 wins";
            if (hud.Winner is 0 or 1) Box(x + 1, y + r.height - 5, r.width - 2, 4, match.TeamColor(hud.Winner));
            Title(caption, x + 180, y + 103, 30, Tinta, "c", 340);
            Text($"Command Cores left  Team 1 {hud.Left[0]}  /  {hud.Left[1]} Team 2", x + 180, y + 77, 15, Redup, "c", 340);
            if (restart != null)
            {
                float bx = back != null ? x + 23 : x + 111;
                Box(bx, y + 22, 138, 34, Sorot);
                Text("Play Again", bx + 69, y + 33, 15, Tinta, "c", 130);
                Action(bx, y + 22, 138, 34, button => { if (button == 1) restart(); }, null);
            }
            if (back != null)
            {
                Box(x + 173, y + 22, 164, 34, Lapis);
                Text("Back to Skirmish", x + 255, y + 33, 15, Tinta, "c", 160);
                Action(x + 173, y + 22, 164, 34, button => { if (button == 1) back(); }, null);
            }
        }

        // v3 hud.Pesan: one line at the bottom centre for 4 seconds.
        internal void Message(string text)
        {
            message = text;
            messageUntil = Time.unscaledTime + 4f;
        }

        private void DrawMessage()
        {
            string notice = match.Notice;
            if (!string.IsNullOrEmpty(notice) && notice != lastNotice) Message(notice);
            lastNotice = notice;
            if (message == null) return;
            if (Time.unscaledTime >= messageUntil)
            {
                message = null;
                return;
            }
            float mw = Mathf.Min(w - 2 * Kolom, message.Length * 6.6f + 24);
            float x = (w - mw) / 2;
            Panel(new Rect(x, 10, mw, 28));
            Text(message, x + 12, 19, 13, Tinta, "", mw - 24);
        }

        private bool InColumn(Rect hit)
        {
            var p = new Vector2(hit.x + 1, hit.y + 1);
            return (leftActive is Rect l && Inside(l, p)) || (commandPanel is Rect c && Inside(c, p));
        }

        private void DrawHover(Vector2 mouse)
        {
            bool cardShown = false;
            if (TestCard is int shown) { InfoCard(shown, new Rect(w * .4f, h * .4f, 1f, 1f)); return; }
            Hit hovered = null;
            foreach (var hit in hits)
            {
                if (hit.Def < 0 || !Inside(hit.Area, mouse)) continue;
                hovered = hit;
                if (hoverDef != hit.Def) { hoverDef = hit.Def; hoverSince = Time.unscaledTime; }
                if (Time.unscaledTime - hoverSince >= 1f)
                {
                    InfoCard(hit.Def, hit.Area);
                    cardShown = true;
                }
                break;
            }
            if (hovered == null) hoverDef = null;
            if (cardShown || message != null) return;
            foreach (var hit in hits)
            {
                if (string.IsNullOrEmpty(hit.Help) || !Inside(hit.Area, mouse)) continue;
                float tipW = Mathf.Min(375, hit.Help.Length * 6.1f + 22);
                float x, ty;
                if (InColumn(hit.Area))
                {
                    x = Kolom + 6;
                    ty = Mathf.Max(4, Mathf.Min(hit.Area.y + hit.Area.height / 2 - 13, h - 30));
                }
                else
                {
                    x = Mathf.Max(4, Mathf.Min(hit.Area.x, w - tipW - 4));
                    ty = hit.Area.y - 32 >= 4 ? hit.Area.y - 32 : hit.Area.yMax + 6;
                }
                PanelNoBlock(new Rect(x, ty, tipW, 26));
                Text(hit.Help, x + 10, ty + 9, 12, Tinta, "", tipW - 20);
                break;
            }
        }

        private void PanelNoBlock(Rect r)
        {
            Box(r.x, r.y - 2, r.width, r.height, new Color(0, 0, 0, .20f));
            Box(r.x, r.y, r.width, r.height, Bingkai);
            Box(r.x + 1, r.y + 1, r.width - 2, r.height - 2, PanelFill);
            Box(r.x + 1, r.y + r.height - 3, r.width - 2, 2, Aksen);
        }

        // v3 infoKartu: name, type line, then HP, armor, speed, damage, reload, range, cost, build time.
        private void InfoCard(int def, Rect hit)
        {
            var card = match.CardFor(def);
            if (card == null) return;
            float cw = 236, ch = 52 + card.Rows.Length * 15;
            float x = InColumn(hit) ? Kolom + 6 : Mathf.Max(8, Mathf.Min(hit.x + hit.width / 2 - cw / 2, w - cw - 8));
            float y = Mathf.Max(4, Mathf.Min(hit.y + hit.height - ch, h - ch - 4));
            PanelNoBlock(new Rect(x, y, cw, ch));
            Box(x + 1, y + ch - 3, cw - 2, 2, Aksen);
            float shift = string.IsNullOrEmpty(card.TypeIcon) ? 0 : 22;
            if (shift > 0) Image("RtsUi/Hud/Types/" + card.TypeIcon, x + 10, y + ch - 25, 18, Aksen);
            Title(card.Title, x + 12 + shift, y + ch - 22, 15, Tinta, "", cw - 24 - shift);
            Text(card.Subtitle, x + 12, y + ch - 38, 10.5f, Redup, "", cw - 24);
            Box(x + 12, y + ch - 45, cw - 24, 1, Garis);
            for (int i = 0; i < card.Rows.Length; i++)
            {
                float by = y + ch - 47 - (i + 1) * 15;
                Text(card.Rows[i].Label, x + 12, by, 10.5f, Redup);
                Text(card.Rows[i].Value, x + cw - 12, by, 10.5f, Tinta, "r", cw - 90);
            }
        }

        // ---------------------------------------------------------------- input

        private void OnPointerDown(PointerDownEvent evt)
        {
            var mouse = MouseV3();
            int button = evt.button == 1 ? 3 : evt.button == 0 ? 1 : 2;
            if (Inside(mapArea, mouse) && result == null)
            {
                var point = MapPoint(mouse);
                if (button == 1) { match.MinimapFocus(point); panning = true; }
                else if (button == 3) match.MinimapOrder(point);
                evt.StopPropagation();
                return;
            }
            foreach (var hit in hits)
            {
                if (!Inside(hit.Area, mouse)) continue;
                if (hit.Act != null) GameAudio.Ui("ui_klik");
                hit.Act?.Invoke(button);
                break;
            }
            evt.StopPropagation();
            layer.schedule.Execute(Rebuild);
        }

        private void OnPointerMove(PointerMoveEvent evt)
        {
            if (!panning) return;
            if (Mouse.current == null || !Mouse.current.leftButton.isPressed) { panning = false; return; }
            var mouse = MouseV3();
            match.MinimapFocus(MapPoint(new Vector2(Mathf.Clamp(mouse.x, mapArea.x, mapArea.xMax),
                Mathf.Clamp(mouse.y, mapArea.y, mapArea.yMax))));
        }

        // Map space: x from west to east, z from south to north, 0..1. The pictures of the maps have north at the top, and so has the
        // view when a match begins. Until 2026-12-26 dots, camera frame and clicks were upside down on them: in Recoil z = 0 is at the top.
        private static Vector2 OnPicture(Vector2 place) => new(place.x, 1f - place.y);      // from the top left corner

        // What a click on the minimap means (the HUD counts y from the bottom).
        private Vector2 MapPoint(Vector2 mouse) =>
            new((mouse.x - mapArea.x) / mapArea.width, (mouse.y - mapArea.y) / mapArea.height);

        /// <summary>Editor check: where a place is drawn on the map picture, and which place a click there means.</summary>
        internal (Vector2 Drawn, Vector2 Meant) TestMapSpot(Vector2 place)
        {
            var spot = OnPicture(place);
            return (spot, MapPoint(new Vector2(mapArea.x + spot.x * mapArea.width, mapArea.yMax - spot.y * mapArea.height)));
        }

        private void OnWheel(WheelEvent evt)
        {
            if (grid is not Rect g || !Inside(g, MouseV3())) return;
            scroll = Mathf.Clamp(scroll + (evt.delta.y < 0 ? -1 : 1), 0, scrollMax);
            evt.StopPropagation();
        }

        internal int? TestCard;   // check hook: this unit's card stays open

        // Check hook: turns the wheel over the build buttons.
        internal void TestScroll(int rows) => scroll = Mathf.Clamp(scroll + rows, 0, scrollMax);

        // Check hook: v3-coordinate rectangles of the panels currently drawn.
        internal string TestLayout() => FormattableString.Invariant(
            $"w {w:0} h {h:0} map {mapPanel} res {resources} score {score} left {leftActive} cmds {commandPanel} grid {grid} hits {hits.Count}");
    }
}
