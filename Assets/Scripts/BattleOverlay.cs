using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.UIElements;

namespace Rts.Ui
{
    /// <summary>
    /// Everything that floats over the units: health bars, squad badges, numbers of control groups, what a factory is making,
    /// the name of the unit under the pointer and arrows to a fight out of sight. One element below the HUD panels, drawn every
    /// frame in whole screen pixels from one atlas (Tools/build_badges.py): always sharp, untouched by the camera's effects, one
    /// draw call. Faction2MatchOverlay.cs decides what is shown; the rules are in docs/ui-lapangan.md.
    /// </summary>
    internal sealed class BattleOverlay : VisualElement
    {
        internal struct Mark
        {
            internal int Unit;                   // for clicks
            internal Vector2 At;                 // pixels from the top left: middle of the lower edge
            internal float Size, Alpha;
            internal int Symbol;                 // on a plate; -1 = no plate
            internal Color Team;
            internal bool Friend, Selected, Hover, Thin;
            internal float Health;               // 0..1; negative = no bar
            internal string Roster;              // squad: a digit per soldier, one piece of the bar each
            internal float[] Shown;              // health as shown a moment ago, per piece: the pale rest runs after a loss
            internal float Build;                // below 1: a building going up
            internal float Width;                // of a bar without a plate, in HUD units
            internal int Group;                  // control group, 0 = none
            internal int Rounds, Loaded;         // rockets of the squad's launchers
            internal float Progress;             // thin line under the bar; negative = none
            internal Color32 Line;
            internal int Making, Queued;         // factory: symbol of the unit it is making (-1 = none), how many are ordered
            internal float Made;
        }

        internal struct Call                     // a fight out of sight
        {
            internal Vector2 Way;                // from the middle of the screen
            internal float Age, Alpha;
            internal int Symbol;
            internal Vector3 Place;
        }

        [Serializable] private sealed class Sheet { public int size; public string[] units, signs; public int[] places, signPlaces; }

        private static readonly Color32 Outline = new(6, 8, 10, 205), Track = new(38, 43, 48, 235), Lost = new(236, 232, 216, 230),
            Green = new(104, 218, 112, 255), Amber = new(250, 198, 62, 255), Orange = new(255, 116, 42, 255), Red = new(244, 70, 56, 255),
            Work = new(92, 172, 246, 255), Dark = new(13, 16, 19, 232), White = new(255, 255, 255, 255), Frame = new(240, 255, 226, 255),
            Rocket = new(255, 204, 92, 255);

        private static Sheet sheet;
        private static Texture2D atlas;
        private static readonly Dictionary<string, int> known = new();

        private readonly Action<BattleOverlay> fill;
        private readonly List<Mark> marks = new();
        private readonly List<Call> calls = new();
        private readonly List<(RectInt Area, int Unit, Vector3 Place)> places = new();   // what can be clicked, as drawn last
        private float[] order = new float[64];
        private int[] sorted = new int[64];
        private NativeArray<Vertex> vertices;
        private NativeArray<ushort> indices;
        private int quads;
        private const int Most = 16383;          // quads in one mesh
        private float pixels = 1f, alpha = 1f;   // screen pixels per HUD unit; of the mark being drawn
        private Rect block;

        private readonly VisualElement tag;
        private readonly Label tagName, tagState;
        private Vector2 tagAt;                   // pixels: over the mark of the unit under the pointer
        private bool tagPlaced;

        /// <summary>Health bars over every unit, not only where they matter (settings page).</summary>
        internal static bool Always
        {
            get => always ??= PlayerPrefs.GetInt("rts.ui.bars", 0) == 1;
            set
            {
                always = value;
                PlayerPrefs.SetInt("rts.ui.bars", value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }
        private static bool? always;

        internal float PanelWidth => resolvedStyle.width;
        internal int Drawn { get; private set; }         // quads of the last frame
        internal IReadOnlyList<Mark> TestMarks => marks;
        internal IReadOnlyList<Call> TestCalls => calls;
        // Middles of the alarm plates, from the bottom left like the pointer.
        internal Vector2[] TestCallSpots()
        {
            var spots = new List<Vector2>();
            foreach (var place in places) if (place.Unit == 0) spots.Add(new Vector2(place.Area.center.x, Screen.height - place.Area.center.y));
            return spots.ToArray();
        }
        internal string TestTag => tag.style.display == DisplayStyle.None ? "" : $"{tagName.text} | {tagState.text}";

        private static readonly Unity.Profiling.ProfilerMarker MarkDraw = new("RTS.BattleOverlay");

        internal BattleOverlay(VisualElement parent, Action<BattleOverlay> fill)
        {
            this.fill = fill;
            name = "battle-overlay";
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.left = style.top = style.right = style.bottom = 0;
            style.overflow = Overflow.Hidden;
            generateVisualContent += Draw;
            RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                if (vertices.IsCreated) vertices.Dispose();
                if (indices.IsCreated) indices.Dispose();
            });
            tag = new VisualElement { pickingMode = PickingMode.Ignore };
            tag.style.position = Position.Absolute;
            tag.style.left = tag.style.top = 0;
            tag.style.display = DisplayStyle.None;
            tag.style.backgroundColor = new Color(.05f, .06f, .07f, .88f);
            tag.style.borderLeftWidth = 2;
            tag.style.paddingLeft = 6;
            tag.style.paddingRight = 7;
            tag.style.paddingTop = 2;
            tag.style.paddingBottom = 3;
            tagName = Words("BarlowCondensed-Bold", 13f, new Color(.93f, .94f, .96f));
            tagState = Words("Barlow-Medium", 9.5f, new Color(.62f, .68f, .73f));
            Add(tag);
            parent.Add(this);
        }

        private Label Words(string face, float size, Color color)
        {
            var label = new Label { pickingMode = PickingMode.Ignore };
            var font = Resources.Load<Font>("RtsUi/Hud/Fonts/" + face);
            if (font != null) label.style.unityFontDefinition = FontDefinition.FromFont(font);
            label.style.unityFontStyleAndWeight = FontStyle.Normal;
            label.style.fontSize = size;
            label.style.color = color;
            label.style.whiteSpace = WhiteSpace.NoWrap;
            label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0;
            label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0;
            tag.Add(label);
            return label;
        }

        // ---------------------------------------------------------------- the atlas

        private static void Load()
        {
            if (sheet != null) return;
            var text = Resources.Load<TextAsset>("Faction2/Badges");
            atlas = Resources.Load<Texture2D>("Faction2/Badges");
            sheet = text != null ? JsonUtility.FromJson<Sheet>(text.text) : new Sheet { size = 1, units = Array.Empty<string>(), signs = Array.Empty<string>() };
            for (int i = 0; i < sheet.units.Length; i++) known[sheet.units[i]] = i;
        }

        /// <summary>Symbol of a unit or building; -1 = not in the atlas (Tools/build_badges.py has to run again).</summary>
        internal static int SymbolOf(string key)
        {
            Load();
            return known.TryGetValue(key, out int index) ? index : -1;
        }

        private static (int W, int H, Rect Uv) Place(int[] places, int index)
        {
            int x = places[4 * index], y = places[4 * index + 1], w = places[4 * index + 2], h = places[4 * index + 3];
            float s = 1f / sheet.size;
            return (w, h, new Rect(x * s, 1f - (y + h) * s, w * s, h * s));
        }

        private static (int W, int H, Rect Uv) Sign(string name) => Place(sheet.signPlaces, Array.IndexOf(sheet.signs, name));

        private static readonly (int W, int H, Rect Uv)[] digits = new (int, int, Rect)[12];   // 0-9, x, %

        // ---------------------------------------------------------------- one frame

        /// <summary>Every frame, before the panel draws.</summary>
        internal void Tick()
        {
            if (tag.style.display != DisplayStyle.None && tagPlaced && tag.layout.width > 0f)
            {
                var size = tag.layout.size;
                var at = tagAt / Mathf.Max(.01f, pixels);
                tag.style.translate = new Translate(Mathf.Round(Mathf.Clamp(at.x - size.x * .5f, 2f, layout.width - size.x - 2f)),
                    Mathf.Round(Mathf.Max(2f, at.y - size.y)));
                tag.style.opacity = 1f;
            }
            MarkDirtyRepaint();
        }

        /// <summary>Name over the unit under the pointer; null = none.</summary>
        internal void Name(string title, string state, Color team)
        {
            bool show = title != null;
            if (show != (tag.style.display != DisplayStyle.None))
            {
                tag.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                tag.style.opacity = 0f;          // until it knows its place
                tagPlaced = false;
            }
            if (!show) return;
            tagName.text = title;
            tagState.text = state;
            tag.style.borderLeftColor = team;
        }

        internal void Add(in Mark mark) => marks.Add(mark);
        internal void Add(in Call call) => calls.Add(call);

        /// <summary>Unit whose badge lies under a screen point (from the bottom left), 0 = none.</summary>
        internal int Hit(Vector2 screen)
        {
            var at = new Vector2Int((int)screen.x, Screen.height - 1 - (int)screen.y);
            for (int i = places.Count - 1; i >= 0; i--)
                if (places[i].Unit != 0 && places[i].Area.Contains(at)) return places[i].Unit;
            return 0;
        }

        /// <summary>Place of the alarm at the edge of the screen under a screen point.</summary>
        internal Vector3? CallAt(Vector2 screen)
        {
            var at = new Vector2Int((int)screen.x, Screen.height - 1 - (int)screen.y);
            for (int i = places.Count - 1; i >= 0; i--)
                if (places[i].Unit == 0 && places[i].Area.Contains(at)) return places[i].Place;
            return null;
        }

        // The panel asks for this after every Update and LateUpdate: camera and units stand where this frame shows them.
        private void Draw(MeshGenerationContext context)
        {
            float wide = resolvedStyle.width;
            Load();
            if (atlas == null || float.IsNaN(wide) || wide <= 0f) return;
            using var watched = MarkDraw.Auto();
            pixels = Screen.width / wide;
            if (digits[0].W == 0)
                for (int i = 0; i < 12; i++) digits[i] = Sign(i < 10 ? ((char)('0' + i)).ToString() : i == 10 ? "×" : "%");
            var middle = Sign("block").Uv;
            block = new Rect(middle.center, Vector2.zero);
            marks.Clear();
            calls.Clear();
            places.Clear();
            fill(this);
            Drawn = quads = 0;
            tagPlaced = false;
            if (order.Length < marks.Count) (order, sorted) = (new float[marks.Count * 2], new int[marks.Count * 2]);
            for (int i = 0; i < marks.Count; i++)
                (order[i], sorted[i]) = (marks[i].At.y + (marks[i].Hover ? 1e6f : marks[i].Selected ? 40f : 0f), i);   // the nearer ones on top
            Array.Sort(order, sorted, 0, marks.Count);
            for (int i = 0; i < marks.Count; i++)
            {
                if (quads > Most - 128) Flush(context);
                Paint(marks[sorted[i]]);
            }
            foreach (var call in calls) Paint(call);
            Flush(context);
        }

        private void Flush(MeshGenerationContext context)
        {
            if (quads == 0) return;
            context.AllocateTempMesh(quads * 4, quads * 6, out var corners, out var triangles);
            corners.CopyFrom(vertices.Slice(0, quads * 4));
            triangles.CopyFrom(indices.Slice(0, quads * 6));
            context.DrawMesh(corners, triangles, atlas);
            Drawn += quads;
            quads = 0;
        }

        // ---------------------------------------------------------------- pieces, in pixels from the top left

        private void Room()
        {
            if (vertices.IsCreated && quads * 4 + 4 <= vertices.Length) return;
            int room = vertices.IsCreated ? Mathf.Min(vertices.Length / 4 * 2, Most) : 512;
            var (more, moreIndices) = (new NativeArray<Vertex>(room * 4, Allocator.Persistent), new NativeArray<ushort>(room * 6, Allocator.Persistent));
            if (vertices.IsCreated)
            {
                NativeArray<Vertex>.Copy(vertices, more, vertices.Length);
                vertices.Dispose();
                indices.Dispose();
            }
            for (int q = 0; q < room; q++)      // the same two triangles for every quad
            {
                int v = q * 4, i = q * 6;
                moreIndices[i] = moreIndices[i + 3] = (ushort)v;
                moreIndices[i + 1] = (ushort)(v + 1);
                moreIndices[i + 2] = moreIndices[i + 4] = (ushort)(v + 2);
                moreIndices[i + 5] = (ushort)(v + 3);
            }
            (vertices, indices) = (more, moreIndices);
        }

        private void Corner(int index, float x, float y, float u, float v, Color32 tint) =>
            vertices[quads * 4 + index] = new Vertex { position = new Vector3(x / pixels, y / pixels, Vertex.nearZ), uv = new Vector2(u, v), tint = tint };

        private void Quad(float x, float y, float w, float h, Color32 upper, Color32 lower, Rect uv)
        {
            Room();
            upper.a = (byte)(upper.a * alpha);
            lower.a = (byte)(lower.a * alpha);
            Corner(0, x, y, uv.xMin, uv.yMax, upper);
            Corner(1, x + w, y, uv.xMax, uv.yMax, upper);
            Corner(2, x + w, y + h, uv.xMax, uv.yMin, lower);
            Corner(3, x, y + h, uv.xMin, uv.yMin, lower);
            quads++;
        }

        private void Fill(int x, int y, int w, int h, Color32 color)
        {
            if (w > 0 && h > 0) Quad(x, y, w, h, color, color, block);
        }

        private void Border(int x, int y, int w, int h, int line, Color32 color)
        {
            Fill(x, y, w, line, color);
            Fill(x, y + h - line, w, line, color);
            Fill(x, y + line, line, h - 2 * line, color);
            Fill(x + w - line, y + line, line, h - 2 * line, color);
        }

        // Unit symbol, as large as the box allows, with a little shadow.
        private void Symbol(int symbol, int x, int y, int w, int h, int hair, Color32 color)
        {
            var (across, high, uv) = Place(sheet.places, symbol);
            float fit = Mathf.Min(w / (float)across, h / (float)high), sw = across * fit, sh = high * fit;
            float left = Mathf.Round(x + (w - sw) * .5f), top = Mathf.Round(y + (h - sh) * .5f);
            Color32 shadow = new(0, 0, 0, 120);
            Quad(left, top + hair, sw, sh, shadow, shadow, uv);
            Quad(left, top, sw, sh, color, color, uv);
        }

        // A number, its middle at x; digit 10 is the "x" before a count, 11 the per cent sign behind.
        private int Number(int value, float x, int y, int height, Color32 color, int before = -1, int behind = -1, bool measure = false)
        {
            float scale = height / (float)digits[0].H, width = 0f;
            Span<int> found = stackalloc int[8];
            int n = 0;
            if (behind >= 0) found[n++] = behind;
            do { found[n++] = value % 10; value /= 10; } while (value > 0 && n < 7);
            if (before >= 0) found[n++] = before;
            for (int i = 0; i < n; i++) width += digits[found[i]].W * scale;
            if (measure) return Mathf.CeilToInt(width);
            float left = Mathf.Round(x - width * .5f);
            for (int i = n - 1; i >= 0; i--)
            {
                var (across, high, uv) = digits[found[i]];
                Quad(left, y, across * scale, high * scale, color, color, uv);
                left += across * scale;
            }
            return Mathf.CeilToInt(width);
        }

        private static int Whole(float units, float unit) => Mathf.Max(1, Mathf.RoundToInt(units * unit));
        private static int Share(int width, float part) => part <= 0f ? 0 : Mathf.Clamp(Mathf.RoundToInt(width * part), 1, width);
        private static Color32 Lighter(Color32 c, float k) => Color32.Lerp(c, White, k);

        // ---------------------------------------------------------------- marks

        private void Paint(in Mark m)
        {
            float unit = pixels * m.Size;
            int hair = Whole(.6f, pixels);
            alpha = m.Alpha;
            bool plate = m.Symbol >= 0, bar = m.Health >= 0f || m.Build < 1f;
            int high = Whole(m.Thin ? 2f : 3f, unit), width = Whole(plate ? 32f : m.Width, unit), height = plate ? Whole(17f, unit) : 0;
            int left = Mathf.RoundToInt(m.At.x - width * .5f), bottom = Mathf.RoundToInt(m.At.y);
            int top = bottom;                    // of what has been drawn so far, without its outline
            if (bar)
            {
                top = bottom - high;
                Fill(left - hair, top - hair, width + 2 * hair, high + 2 * hair, Outline);
                Bar(m, left, top, width, high, hair);
            }
            if (m.Progress >= 0f)
            {
                int line = Whole(1.3f, unit), at = bottom + hair;
                Fill(left - hair, at, width + 2 * hair, line + hair, Outline);
                Fill(left, at, Share(width, m.Progress), line, m.Line);
            }
            else if (m.Rounds > 0) Rockets(m, left, bottom + hair + Whole(1f, unit), width, unit);
            if (plate)
            {
                int y = top - hair - height;
                Fill(left - hair, y - hair, width + 2 * hair, height + hair, Outline);
                Plate(m.Team, left, y, width, height, hair, m.Hover ? 1.25f : 1f);
                Symbol(m.Symbol, left + Whole(2f, unit), y + Whole(1.5f, unit), width - 2 * Whole(2f, unit), height - 2 * Whole(1.5f, unit), hair, White);
                top = y;
            }
            if (m.Selected && plate)
                Border(left - 2 * hair, top - 2 * hair, width + 4 * hair, bottom - top + 4 * hair, hair, Frame);
            if (m.Group > 0)
            {
                int side = Whole(8f, unit), tall = Whole(9.5f, unit), figure = Whole(6.6f, unit);
                int x = plate || bar ? left - 3 * hair - side : left + (width - side) / 2, y = plate ? top : bottom - Mathf.Max(tall, high);
                Fill(x - hair, y - hair, side + 2 * hair, tall + 2 * hair, Outline);
                Fill(x, y, side, tall, Dark);
                Number(m.Group, x + side * .5f, y + (tall - figure) / 2, figure, White);
                if (!plate && !bar) top = y;
            }
            if (m.Build < 1f)
            {
                int figure = Whole(6.4f, unit), y = top - 3 * hair - figure;
                Color32 shadow = new(0, 0, 0, 190);
                Number(Mathf.FloorToInt(m.Build * 100f), m.At.x + hair, y + hair, figure, shadow, behind: 11);
                Number(Mathf.FloorToInt(m.Build * 100f), m.At.x, y, figure, White, behind: 11);
                top = y;
            }
            if (m.Making >= 0) top = Tile(m, bar || plate ? top - Whole(3.5f, unit) : bottom, unit, hair);
            if (m.Hover)
            {
                tagAt = new Vector2(m.At.x, top - 5 * hair);
                tagPlaced = true;
            }
            if (plate || m.Making >= 0)
            {
                int half = Mathf.Max(width, m.Making >= 0 ? Whole(30f, unit) : 0) / 2 + 2 * hair, x = Mathf.RoundToInt(m.At.x) - half;
                places.Add((new RectInt(x, top - 2 * hair, 2 * half, bottom - top + 4 * hair), m.Unit, default));
            }
        }

        // The colour of the player, darkened where it is bright: the symbol on it is white.
        private void Plate(Color team, int x, int y, int w, int h, int hair, float glow)
        {
            float bright = .3f * team.r + .59f * team.g + .11f * team.b, k = Mathf.Min(.62f, .32f / Mathf.Max(.05f, bright)) * glow;
            Color32 upper = new Color(team.r * k, team.g * k, team.b * k, .95f), lower = new Color(team.r * k * .56f, team.g * k * .56f, team.b * k * .56f, .95f);
            Quad(x, y, w, h, upper, lower, block);
            Fill(x, y, w, hair, Color.Lerp(team, Color.white, .2f));
        }

        private void Bar(in Mark m, int x, int y, int w, int h, int hair)
        {
            if (m.Build < 1f)
            {
                Fill(x, y, w, h, Track);
                int done = Share(w, m.Build);
                Fill(x, y, done, h, Work);
                Fill(x, y, done, hair, Lighter(Work, .35f));
                return;
            }
            Color32 tone = !m.Friend ? Red : m.Health > .55f ? Green : m.Health > .28f ? Amber : Orange, edge = Lighter(tone, .35f);
            int parts = Mathf.Max(1, m.Roster?.Length ?? 1);
            for (int i = 0; i < parts; i++)
            {
                int a = x + Mathf.RoundToInt(i * (w + hair) / (float)parts), size = x + Mathf.RoundToInt((i + 1) * (w + hair) / (float)parts) - hair - a;
                int full = Share(size, m.Roster != null ? (m.Roster[i] - '0') / 9f : m.Health);
                int was = m.Shown != null && i < m.Shown.Length ? Share(size, m.Shown[i]) : 0;
                Fill(a, y, size, h, Track);
                if (was > full) Fill(a + full, y, was - full, h, Lost);
                Fill(a, y, full, h, tone);
                if (h > 2 * hair) Fill(a, y, full, hair, edge);
            }
        }

        private void Rockets(in Mark m, int left, int y, int width, float unit)
        {
            int size = Whole(1.7f, unit), gap = Whole(1f, unit), tall = Whole(2.2f, unit);
            int x = left + (width - m.Rounds * (size + gap) + gap) / 2;
            Fill(x - 1, y - 1, m.Rounds * (size + gap) - gap + 2, tall + 2, Outline);
            for (int i = 0; i < m.Rounds; i++) Fill(x + i * (size + gap), y, size, tall, i < m.Loaded ? Rocket : Track);
        }

        // Over a factory: the unit it is making, how far it is, how many are ordered.
        private int Tile(in Mark m, int bottom, float unit, int hair)
        {
            int width = Whole(30f, unit), height = Whole(15f, unit), line = Whole(2.4f, unit);
            int left = Mathf.RoundToInt(m.At.x - width * .5f), y = bottom - line - hair - height;
            Fill(left - hair, y - hair, width + 2 * hair, bottom - y + 2 * hair, Outline);
            Fill(left, y, width, height, Dark);
            Symbol(m.Making, left + Whole(2f, unit), y + Whole(1.5f, unit), width - 2 * Whole(2f, unit), height - 2 * Whole(1.5f, unit), hair, White);
            Fill(left, bottom - line, width, line, Track);
            Fill(left, bottom - line, Share(width, m.Made), line, Work);
            if (m.Queued > 1)
            {
                int figure = Whole(6.2f, unit), tall = Whole(9f, unit);
                int wide = Number(m.Queued, 0f, 0, figure, White, before: 10, measure: true) + 2 * Whole(1.6f, unit), x = left + width + 2 * hair;
                Fill(x - hair, y - hair, wide + 2 * hair, tall + 2 * hair, Outline);
                Fill(x, y, wide, tall, Dark);
                Number(m.Queued, x + wide * .5f, y + (tall - figure) / 2, figure, White, before: 10);
            }
            return y;
        }

        // At the edge of the screen: what is under attack out there, and an arrow to it.
        private void Paint(in Call c)
        {
            float beat = .5f + .5f * Mathf.Cos(c.Age * 7f);
            int hair = Whole(.6f, pixels), width = Whole(30f, pixels), height = Whole(19f, pixels);
            alpha = c.Alpha;
            // Inside a frame that the HUD leaves free: its panels stand on the left and in the upper corners.
            float xMin = 176f * pixels + 34f * pixels, xMax = Screen.width - 34f * pixels, yMin = 78f * pixels, yMax = Screen.height - 34f * pixels;
            Vector2 middle = new(Screen.width * .5f, Screen.height * .5f), way = c.Way.normalized;
            float reach = Mathf.Min(Mathf.Abs(way.x) < 1e-4f ? 1e9f : ((way.x > 0f ? xMax : xMin) - middle.x) / way.x,
                Mathf.Abs(way.y) < 1e-4f ? 1e9f : ((way.y > 0f ? yMax : yMin) - middle.y) / way.y);
            Vector2 at = middle + way * reach;
            int left = Mathf.RoundToInt(at.x - width * .5f), top = Mathf.RoundToInt(at.y - height * .5f);
            Fill(left - hair, top - hair, width + 2 * hair, height + 2 * hair, Outline);
            Quad(left, top, width, height, Color.Lerp(new Color(.46f, .08f, .06f, .96f), new Color(.78f, .15f, .10f, .96f), beat),
                Color.Lerp(new Color(.26f, .04f, .03f, .96f), new Color(.46f, .08f, .05f, .96f), beat), block);
            Border(left - 2 * hair, top - 2 * hair, width + 4 * hair, height + 4 * hair, hair, new Color(1f, .42f, .32f, .55f + .45f * beat));
            if (c.Symbol >= 0) Symbol(c.Symbol, left + Whole(2f, pixels), top + Whole(2f, pixels), width - 2 * Whole(2f, pixels), height - 2 * Whole(2f, pixels), hair, White);
            // The arrow stands outside the plate, on the side of the fight.
            float past = Mathf.Min(Mathf.Abs(way.x) < 1e-4f ? 1e9f : (width * .5f) / Mathf.Abs(way.x), Mathf.Abs(way.y) < 1e-4f ? 1e9f : (height * .5f) / Mathf.Abs(way.y));
            Vector2 tip = at + way * (past + (9f + 2f * beat) * pixels);
            Turned(tip, 6.5f * pixels, way, Sign("arrow").Uv, new Color32(255, 118, 92, 255));
            places.Add((new RectInt(left - 4 * hair, top - 4 * hair, width + 8 * hair, height + 8 * hair), 0, c.Place));
        }

        private void Turned(Vector2 at, float half, Vector2 way, Rect uv, Color32 tint)
        {
            Room();
            tint.a = (byte)(tint.a * alpha);
            Vector2 up = way * half, right = new Vector2(-way.y, way.x) * half;
            Vector2 a = at + up - right, b = at + up + right, c = at - up + right, d = at - up - right;
            Corner(0, a.x, a.y, uv.xMin, uv.yMax, tint);
            Corner(1, b.x, b.y, uv.xMax, uv.yMax, tint);
            Corner(2, c.x, c.y, uv.xMax, uv.yMin, tint);
            Corner(3, d.x, d.y, uv.xMin, uv.yMin, tint);
            quads++;
        }
    }
}
