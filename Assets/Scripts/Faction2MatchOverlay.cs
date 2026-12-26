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
    /// What the player sees over the battlefield, and the shortcuts that go with it: which unit gets a health bar or a badge
    /// (drawn by BattleOverlay), what is marked on the ground (GroundMarks), the unit under the pointer, control groups, and
    /// the alarm for a fight out of sight. The rules are in docs/ui-lapangan.md.
    /// </summary>
    internal sealed partial class Faction2Match
    {
        /// <summary>Outline of a model as it stands, without barrels and aerials.</summary>
        internal sealed class Shape
        {
            internal Vector2 Middle, Half = Vector2.one;    // metres on the ground, in the model's own axes
            private readonly float[] tops = new float[2 * Ways];

            private const int Ways = 16;
            // The camera looks down 55 degrees, and leans to 33 close in (GalanganPathTest.ViewPitch).
            private static readonly float[] Down = { 55f * Mathf.Deg2Rad, 33f * Mathf.Deg2Rad };

            internal Shape() => Array.Fill(tops, 1.5f);

            /// <summary>How far up the screen the picture of the model reaches from its position, in metres. up: the camera's up in
            /// the model's own axes. Thin things on top are left out: two per cent of the surface may stand out.</summary>
            internal float Top(Vector3 up)
            {
                float way = Mathf.Repeat(Mathf.Atan2(up.x, up.z) / (2f * Mathf.PI), 1f) * Ways, close = Mathf.InverseLerp(Mathf.Cos(Down[0]), Mathf.Cos(Down[1]), up.y);
                int a = (int)way % Ways, b = (a + 1) % Ways;
                way -= Mathf.Floor(way);
                return Mathf.Lerp(Mathf.Lerp(tops[a], tops[b], way), Mathf.Lerp(tops[Ways + a], tops[Ways + b], way), close);
            }

            // corners: three per triangle, each with a third of its weight.
            internal void Measure(List<Vector3> corners, List<float> weights)
            {
                const int bins = 96;
                var share = new float[bins];
                for (int k = 0; k < tops.Length; k++)
                {
                    float angle = k % Ways * 2f * Mathf.PI / Ways, down = Down[k / Ways], low = float.MaxValue, high = float.MinValue, total = 0f;
                    Vector3 up = new(Mathf.Sin(angle) * Mathf.Sin(down), Mathf.Cos(down), Mathf.Cos(angle) * Mathf.Sin(down));
                    foreach (var corner in corners)
                    {
                        float at = Vector3.Dot(corner, up);
                        (low, high) = (Mathf.Min(low, at), Mathf.Max(high, at));
                    }
                    Array.Clear(share, 0, bins);
                    float fit = (bins - 1) / Mathf.Max(1e-3f, high - low);
                    for (int i = 0; i + 2 < corners.Count; i += 3)      // a triangle counts where it ends: the far edge of a roof
                    {
                        float at = Mathf.Max(Vector3.Dot(corners[i], up), Mathf.Max(Vector3.Dot(corners[i + 1], up), Vector3.Dot(corners[i + 2], up)));
                        share[(int)((at - low) * fit)] += weights[i / 3];
                        total += weights[i / 3];
                    }
                    int bin = bins - 1;
                    for (float seen = share[bin]; bin > 0 && seen < .02f * total; seen += share[bin]) bin--;
                    tops[k] = low + (bin + 1) / fit;
                }
            }
        }

        // From the pieces of a model that was just read.
        private static Shape ShapeOf(Transform[] parts)
        {
            Vector2 low = Vector2.one * 1e9f, high = -low;
            var corners = new List<Vector3>();
            var weights = new List<float>();
            foreach (var part in parts)
            {
                if (!part.TryGetComponent(out MeshFilter filter) || part.name.Contains("laras") || part.name.Contains("antena") || part.name.Contains("smg"))
                    continue;
                Vector3 at = part.localPosition;
                var vertices = filter.sharedMesh.vertices;
                var triangles = filter.sharedMesh.triangles;
                foreach (var vertex in vertices)
                {
                    if (at.y + vertex.y < -.2f) continue;      // the shaft of a factory in the ground
                    low = Vector2.Min(low, new Vector2(at.x + vertex.x, at.z + vertex.z));
                    high = Vector2.Max(high, new Vector2(at.x + vertex.x, at.z + vertex.z));
                }
                int skip = 3 * Mathf.Max(1, triangles.Length / 1500);      // some hundred triangles of each piece are enough for its height
                for (int i = 0; i + 2 < triangles.Length; i += skip)
                {
                    Vector3 a = at + vertices[triangles[i]], b = at + vertices[triangles[i + 1]], c = at + vertices[triangles[i + 2]];
                    if (Mathf.Min(a.y, Mathf.Min(b.y, c.y)) < -.2f) continue;
                    corners.Add(a);
                    corners.Add(b);
                    corners.Add(c);
                    weights.Add(Vector3.Cross(b - a, c - a).magnitude * skip);
                }
            }
            if (weights.Count == 0) return new Shape();
            var shape = new Shape { Middle = (low + high) * .5f, Half = (high - low) * .5f };
            shape.Measure(corners, weights);
            return shape;
        }

        private sealed class Alarm
        {
            internal Vector3 At;
            internal float Since, Last;
            internal int Symbol;
        }

        // On the ground, a little brighter than white can be: they catch the bloom and stay clear under the haze.
        private static readonly Color MarkPicked = new Color(.62f, 1.45f, .42f).linear, MarkOwn = new Color(.95f, 1f, .92f).linear,
            MarkEnemy = new Color(1.5f, .26f, .18f).linear, MarkHelp = new Color(.35f, 1.1f, 1.25f).linear;
        private static readonly Color32 LineLoad = new(196, 220, 255, 255), LineSetup = new(255, 204, 92, 255);

        private BattleOverlay overlay;
        private GroundMarks marks;
        private readonly Dictionary<string, Shape> shapes = new();
        private readonly List<Vector3> standing = new();
        private readonly List<Alarm> alarms = new();
        private readonly HashSet<int> aimedAt = new();
        // What our factories are making (PROD line): factory -> definition, progress, units ordered.
        private readonly Dictionary<int, (int Def, float Progress, int Ordered)> production = new();
        private int hovered, groupCalled;
        private bool armedSelection;
        private float hoveredSince, nextHover, filledAt, groupCalledAt = -10f, clickedAt = -10f;
        private Definition clickedKind;
        private Vector3? lastAlarm;

        internal static bool TestShowAll;       // editor check: as if Alt were held
        internal BattleOverlay TestOverlay => overlay;
        internal int TestHovered => hovered;
        internal int TestGroundMarks => marks != null ? marks.Count : 0;
        internal int TestAlarms => alarms.Count;
        internal int[] TestIdsOf(int team, string key) => units.Values.Where(u => u.Team == team && u.Definition.Key == key).Select(u => u.Id).OrderBy(i => i).ToArray();
        internal (float Hp, float Max) TestHealth(int id) => units.TryGetValue(id, out var unit) ? (unit.Hp, unit.MaxHp) : default;
        internal int[] TestTargets(int id) => paths.Where(p => p.Unit == id && p.Target != 0).Select(p => p.Target).ToArray();
        internal Vector3 TestCameraFocus => terrain.CameraFocus;
        internal int TestGroup(int id) => units.TryGetValue(id, out var unit) ? unit.Group : 0;

        internal void AttachOverlay(VisualElement hud) => overlay = new BattleOverlay(hud, FillOverlay);

        // ---------------------------------------------------------------- selection, groups, pointer

        private void MarkSelection()
        {
            float now = Time.unscaledTime;
            armedSelection = false;
            foreach (var unit in units.Values)
            {
                bool picked = selection.Contains(unit.Id);
                if (picked && !unit.Picked) unit.PickedAt = now;
                unit.Picked = picked;
                armedSelection |= picked && unit.Definition.Range > 0f;
            }
        }

        /// <summary>Ctrl + number: the selection becomes this control group. A unit is in one group at most.</summary>
        internal void SetGroup(int number)
        {
            if (selection.Count == 0) return;
            foreach (var unit in units.Values) if (unit.Group == number) unit.Group = 0;
            AddToGroup(number);
        }

        /// <summary>Shift + number.</summary>
        internal void AddToGroup(int number)
        {
            foreach (int id in selection)
                if (units.TryGetValue(id, out var unit) && unit.Team == 0) unit.Group = number;
        }

        /// <summary>The number alone selects the group; twice in a row also goes there.</summary>
        internal void CallGroup(int number)
        {
            float now = Time.unscaledTime;
            bool again = number == groupCalled && now - groupCalledAt < .45f;
            (groupCalled, groupCalledAt) = (number, now);
            Vector3 middle = Vector3.zero;
            var members = new List<Unit>();
            foreach (var unit in units.Values)
                if (unit.Group == number && unit.Team == 0) { members.Add(unit); middle += unit.Model.position; }
            if (members.Count == 0) return;
            if (again)
            {
                // To the member in the middle: a scattered group has nobody at its mean.
                middle /= members.Count;
                Vector3 nearest = members[0].Model.position;
                foreach (var unit in members)
                    if ((unit.Model.position - middle).sqrMagnitude < (nearest - middle).sqrMagnitude) nearest = unit.Model.position;
                terrain.PanTo(nearest);
                return;
            }
            Cancel();
            selection.Clear();
            foreach (var unit in members) selection.Add(unit.Id);
            RefreshSelection();
            SoundSelect();
        }

        // Two clicks on the same kind of unit: all of them on the screen.
        private bool ClickedTwice(Unit unit)
        {
            bool twice = unit != null && unit.Definition == clickedKind && Time.unscaledTime - clickedAt < .35f;
            (clickedKind, clickedAt) = (twice ? null : unit?.Definition, Time.unscaledTime);
            return twice;
        }

        private void SelectKind(Definition kind)
        {
            var view = terrain.View;
            foreach (var unit in units.Values)
            {
                if (unit.Team != 0 || unit.Definition != kind || unit.Build < 1f) continue;
                Vector3 at = view.WorldToViewportPoint(unit.Model.position);
                if (at.z > 0f && at.x is >= 0f and <= 1f && at.y is >= 0f and <= 1f) selection.Add(unit.Id);
            }
        }

        // The unit under the pointer, twenty times a second: it shows its bar and its name, and the pointer shows what a right
        // click would do to it.
        private void UpdateHover()
        {
            float now = Time.unscaledTime;
            if (now < nextHover) return;
            nextHover = now + .05f;
            int found = 0;
            if (TestPointer is Vector2 || PointerOverWorld && Mouse.current != null)
            {
                Vector2 screen = TestPointer ?? Mouse.current.position.ReadValue();
                found = overlay?.Hit(screen) ?? 0;
                if (!units.ContainsKey(found)) found = UnitAt(screen)?.Id ?? 0;
            }
            if (found == hovered) return;
            (hovered, hoveredSince) = (found, now);
        }

        // Any unit under a screen point. Like HitUnit, but it asks no physics: it runs all the time.
        private Unit UnitAt(Vector2 screen)
        {
            var ray = terrain.View.ScreenPointToRay(screen);
            Unit best = null;
            float nearest = float.MaxValue;
            bool body = false;
            foreach (var unit in units.Values)
            {
                if (!unit.Visible || unit.Veiled) continue;
                var model = unit.Model;
                Vector3 to = model.position - ray.origin;
                float along = Vector3.Dot(to, ray.direction);
                if (along <= 0f || (to - ray.direction * along).sqrMagnitude > unit.Reach * unit.Reach) continue;
                float at = 0f;
                bool touched = unit.Squad != null && unit.Squad.Raycast(ray, out at);
                if (!touched)
                {
                    if (new Bounds(unit.Hit.center, unit.Hit.size).IntersectRay(new Ray(model.InverseTransformPoint(ray.origin),
                        model.InverseTransformDirection(ray.direction)), out float box)) at = box;
                    else if (unit.Hatch == null || !unit.Hatch.Raycast(ray, out at)) continue;
                    touched = unit.Squad == null;
                }
                if (body && !touched || body == touched && at >= nearest) continue;
                (best, nearest, body) = (unit, at, touched);
            }
            if (best == null && icons.Hit(screen) is int index and >= 0) units.TryGetValue(iconIds[index], out best);
            return best;
        }

        // ---------------------------------------------------------------- alarm

        // One of ours loses health where the player is not looking (SoundScan).
        private void Struck(Unit unit)
        {
            if (SquadTroopers.InView(unit.Position)) return;
            float now = Time.unscaledTime;
            lastAlarm = unit.Position;
            foreach (var alarm in alarms)
                if ((Planar(alarm.At) - Planar(unit.Position)).sqrMagnitude < 2500f)      // one fight, one arrow
                {
                    (alarm.At, alarm.Last, alarm.Symbol) = (unit.Position, now, unit.Definition.Symbol);
                    return;
                }
            if (alarms.Count < 5) alarms.Add(new Alarm { At = unit.Position, Since = now, Last = now, Symbol = unit.Definition.Symbol });
        }

        /// <summary>Space: look at the last alarm.</summary>
        internal void GoToAlarm()
        {
            if (lastAlarm is Vector3 at) terrain.PanTo(at);
        }

        /// <summary>Alarms for the minimap: place on it (0..1) and age in seconds.</summary>
        internal void MinimapAlarms(List<(Vector2 Point, float Age)> into)
        {
            into.Clear();
            foreach (var alarm in alarms)
                into.Add((new Vector2((alarm.At.x + terrain.HalfWidth) / MapWidth, (alarm.At.z + terrain.HalfDepth) / MapDepth), Time.unscaledTime - alarm.Since));
        }

        // ---------------------------------------------------------------- lines from Recoil

        // PROD|factory~definition~progress~ordered;...
        private void ReceiveProduction(string[] p)
        {
            production.Clear();
            if (p.Length < 2 || p[1].Length == 0) return;
            foreach (string entry in p[1].Split(';'))
            {
                var f = entry.Split('~');
                production[int.Parse(f[0])] = (int.Parse(f[1]), F(f[2]), int.Parse(f[3]));
            }
        }

        // LOAD|unit|frame it can fire again|frames it takes
        private void ReceiveLoad(string[] p)
        {
            if (units.TryGetValue(int.Parse(p[1]), out var unit)) (unit.ReadyAt, unit.LoadFrames) = (int.Parse(p[2]), Mathf.Max(1, int.Parse(p[3])));
        }

        // ---------------------------------------------------------------- on the ground

        private void UpdateGroundMarks()
        {
            float now = Time.unscaledTime;
            marks.Begin();
            MarkWays(now);
            foreach (int id in selection)
                if (units.TryGetValue(id, out var unit)) MarkBelow(unit, MarkPicked, 2.4f, now - unit.PickedAt);
            if (units.TryGetValue(hovered, out var under) && !under.Picked)
                MarkBelow(under, under.Team % 2 == 1 ? MarkEnemy : MarkOwn, 1.7f, now - hoveredSince);
            // What the selected units were ordered to shoot at, guard or repair.
            aimedAt.Clear();
            foreach (var (from, cmd, _, target) in paths)
            {
                if (target == 0 || cmd is not (CmdAttack or CmdGuard or CmdRepair) || !selection.Contains(from) || !aimedAt.Add(target)
                    || !units.TryGetValue(target, out var goal) || !goal.Visible || !SquadTroopers.InView(goal.Model.position)) continue;
                var shape = goal.Definition.Shape;
                float radius = goal.Squad != null ? 4.2f : Mathf.Max(shape.Half.x, shape.Half.y) + .9f;
                marks.Target(goal.Model.position, radius * (1f + .03f * Mathf.Sin(now * 5f)), now * .5f, 2.4f, cmd == CmdAttack ? MarkEnemy : MarkHelp);
            }
            marks.End();
        }

        // Where the selected units were sent: a dashed line per order, from the unit or from its order before.
        private void MarkWays(float now)
        {
            float length = 0f;
            int count = 0, last = 0;
            Vector3 from = default;
            for (int round = 0; round < 2; round++, last = 0)
            {
                // Long ways of a whole army are sampled more coarsely, and its lines are fainter.
                float step = Mathf.Max(2.5f, length / 1500f), alpha = Mathf.Lerp(.9f, .4f, Mathf.InverseLerp(8f, 60f, count));
                foreach (var (id, cmd, point, target) in paths)
                {
                    if (!units.TryGetValue(id, out var unit) || !unit.Picked) continue;
                    if (id != last) (last, from) = (id, unit.Model.position);
                    Vector3 to = target != 0 && units.TryGetValue(target, out var goal) ? goal.Model.position : point;
                    if (round == 0) (length, count) = (length + Vector3.Distance(from, to), count + 1);
                    else
                    {
                        var tint = PathColor(cmd).linear;
                        tint.a = alpha;
                        marks.Way(from, to, step, now, 1.7f, tint);
                    }
                    from = to;
                }
            }
        }

        private void MarkBelow(Unit unit, Color tint, float width, float age)
        {
            var model = unit.Model;
            // Far out the units themselves are hidden behind their icons.
            if (!unit.Visible || unit.Veiled || icons.Shown >= 1f && unit.Definition.Speed > 0f || !SquadTroopers.InView(model.position)) return;
            // A short snap from the outside in when it is picked.
            float ease = 1f - Mathf.Clamp01(age / .16f), wide = 1f + .35f * ease * ease * ease;
            tint.a = Mathf.Clamp01(.3f + age / .1f);
            var def = unit.Definition;
            if (unit.Squad != null)
            {
                unit.Squad.Standing(standing);
                foreach (var at in standing) marks.Ring(at, .68f * unit.Squad.BodySize * wide, width, tint);
                return;
            }
            var shape = def.Shape;
            var turn = model.rotation;
            Vector3 centre = model.position + turn * new Vector3(shape.Middle.x, 0f, shape.Middle.y);
            if (def.Speed <= 0f) marks.Corners(centre, turn, shape.Half + Vector2.one * .7f, wide, width * 1.15f, tint);
            else if (unit.TrackedMotion != null) marks.Frame(centre, turn, shape.Half + Vector2.one * .45f, wide, width, tint);
            else marks.Ring(model.position, Mathf.Clamp(shape.Half.x + .5f, 1.3f, 3.6f) * wide, width, tint);
        }

        // ---------------------------------------------------------------- over the units

        // Called while the panel draws, after all units and the camera have moved.
        private void FillOverlay(BattleOverlay into)
        {
            var view = terrain.View;
            float now = Time.unscaledTime, step = Mathf.Clamp(now - filledAt, 0f, .1f);
            filledAt = now;
            if (view == null || live == null) return;
            Matrix4x4 clip = view.projectionMatrix * view.worldToCameraMatrix;
            float wide = view.pixelWidth, high = view.pixelHeight, half = view.orthographicSize;
            Vector3 up = view.transform.up, right = view.transform.right, back = new Vector3(up.x, 0f, up.z);
            float rise = up.y, lean = back.magnitude;         // how a metre of height and a metre of ground show up the screen
            back = lean > .01f ? back / lean : Vector3.forward;
            // Near: over the model. Far: under the strategic icon. They fade into each other like the icons do.
            bool far = icons.Shown > .5f;
            float fade = Mathf.Abs(icons.Shown - .5f) * 2f, size = Mathf.Lerp(1f, .8f, Mathf.InverseLerp(45f, 90f, half));
            bool plates = half < 60f;                         // further out the badges of single units would cover their neighbours
            bool all = BattleOverlay.Always || TestShowAll || Keyboard.current?.altKey.isPressed == true;
            float keep = Mathf.Exp(-3f * step), settle = 1f - Mathf.Exp(-7f * step);

            bool Project(Vector3 at, out Vector2 screen)
            {
                float w = clip.m30 * at.x + clip.m31 * at.y + clip.m32 * at.z + clip.m33;
                screen = default;
                if (w <= .01f) return false;
                screen = new Vector2(((clip.m00 * at.x + clip.m01 * at.y + clip.m02 * at.z + clip.m03) / w * .5f + .5f) * wide,
                    (.5f - (clip.m10 * at.x + clip.m11 * at.y + clip.m12 * at.z + clip.m13) / w * .5f) * high);
                return true;
            }

            foreach (var unit in units.Values)
            {
                if (!unit.Visible || unit.Veiled) continue;
                var def = unit.Definition;
                bool building = def.Speed <= 0f, rising = unit.Build < 1f;
                if (rising && !building) continue;            // its factory shows how far it is
                Vector3 at = unit.Model.position;
                if (unit.Host != null) at.y -= unit.Sunk;
                if (!Project(at, out var spot) || spot.x < -150f || spot.y < -150f || spot.x > wide + 150f || spot.y > high + 250f) continue;

                bool own = unit.Team == 0, friend = unit.Team % 2 == 0, picked = unit.Picked, over = unit.Id == hovered, squad = unit.Squad != null;
                float health = Mathf.Clamp01(unit.Hp / Mathf.Max(1f, unit.MaxHp));
                Remember(unit, health, now, keep);
                (int Def, float Progress, int Ordered) work = default;
                bool making = own && building && !rising && production.TryGetValue(unit.Id, out work) && definitions.ContainsKey(work.Def);
                bool bar = picked || over || all || rising || health < .995f;
                bool plate = !far && (squad || (picked || over) && !building && plates);
                if (!bar && !plate && (far || !making && unit.Group == 0)) continue;

                var mark = new BattleOverlay.Mark
                {
                    Unit = unit.Id, Size = size, Alpha = fade, Symbol = plate ? def.Symbol : -1, Team = TeamColors[unit.Team % TeamColors.Length],
                    Friend = friend, Selected = picked, Hover = over, Health = bar || plate ? health : -1f, Build = unit.Build, Progress = -1f,
                    Roster = squad ? unit.Roster : null, Shown = unit.Shown, Group = own && !far ? unit.Group : 0, Making = -1,
                };
                if (far)
                {
                    if (!Project(at + Vector3.up * 2f, out spot)) continue;
                    float symbol = icons.HalfPixels(def.Icon);
                    mark.Thin = true;
                    mark.Size = 1f;
                    mark.Roster = null;
                    mark.Width = Mathf.Max(8f, symbol * 1.7f * into.PanelWidth / wide);
                    mark.At = new Vector2(spot.x, spot.y + symbol + 6f);
                    into.Add(mark);
                    continue;
                }

                // Just above the picture of the unit: as far up the screen as its roof or its far end reaches.
                float across = 0f, top;
                if (squad)
                {
                    unit.Squad.Standing(standing);
                    if (standing.Count == 0) continue;
                    float tall = 1.95f * unit.Squad.BodySize * rise;
                    top = float.MinValue;
                    foreach (var man in standing)
                    {
                        Vector3 from = man - at;
                        across += Vector3.Dot(from, right) / standing.Count;
                        top = Mathf.Max(top, Vector3.Dot(from, back) * lean + from.y * rise + tall);
                    }
                    // Men wander and fall: the badge follows softly.
                    unit.Badge = unit.Badge == default ? new Vector2(across, top) : Vector2.Lerp(unit.Badge, new Vector2(across, top), settle);
                    (across, top) = (unit.Badge.x, unit.Badge.y);
                }
                else
                {
                    var shape = def.Shape;
                    var turn = unit.Model.rotation;
                    across = Vector3.Dot(turn * new Vector3(shape.Middle.x, 0f, shape.Middle.y), right);
                    top = shape.Top(Quaternion.Inverse(turn) * up);
                    mark.Width = building ? Mathf.Clamp(14f + 2f * shape.Half.x, 22f, 40f) : Mathf.Clamp(11f + 3.2f * Mathf.Max(shape.Half.x, shape.Half.y), 16f, 30f);
                }
                if (!Project(at + right * across + up * top, out spot)) continue;
                mark.At = new Vector2(spot.x, spot.y - 4f * wide / into.PanelWidth);

                if (making) (mark.Making, mark.Made, mark.Queued) = (definitions[work.Def].Symbol, work.Progress, work.Ordered);
                if (own && (picked || over || all))
                {
                    if (unit.ReadyAt > frame) (mark.Progress, mark.Line) = (1f - (unit.ReadyAt - presentedFrame) / unit.LoadFrames, LineLoad);
                    if (unit.Magazines != null) (mark.Loaded, mark.Rounds) = Rockets(unit);
                }
                if (own && unit.Crew != null && Setup(unit.Crew) is > .02f and < .985f and var set) (mark.Progress, mark.Line) = (set, LineSetup);
                into.Add(mark);
            }

            for (int i = alarms.Count - 1; i >= 0; i--)
            {
                var alarm = alarms[i];
                float quiet = now - alarm.Last;
                if (quiet > 4f || SquadTroopers.InView(alarm.At)) { alarms.RemoveAt(i); continue; }
                Vector3 seen = view.transform.InverseTransformPoint(alarm.At);
                // Behind the camera the picture is upside down: go by the ground instead.
                Vector2 way = seen.z > 1f ? new Vector2(seen.x / seen.z, -seen.y / seen.z) : new Vector2(seen.x, Mathf.Abs(seen.y));
                into.Add(new BattleOverlay.Call { Way = way, Age = now - alarm.Since, Alpha = Mathf.Clamp01((4f - quiet) / .5f), Symbol = alarm.Symbol, Place = alarm.At });
            }
        }

        // The health a bar still shows: it runs after a loss, so that the player sees how much a hit took.
        private static void Remember(Unit unit, float health, float now, float keep)
        {
            string roster = unit.Squad != null ? unit.Roster : null;
            int parts = Mathf.Max(1, roster?.Length ?? 1);
            bool fresh = unit.Shown == null || unit.Shown.Length != parts || now - unit.ShownAt > .5f;
            if (unit.Shown == null || unit.Shown.Length != parts) unit.Shown = new float[parts];
            unit.ShownAt = now;
            for (int i = 0; i < parts; i++)
            {
                float real = roster != null ? (roster[i] - '0') / 9f : health;
                unit.Shown[i] = fresh || real >= unit.Shown[i] ? real : real + (unit.Shown[i] - real) * keep;
            }
        }

        // Rockets left in the launchers of the men still standing, and room for how many.
        private static (int Left, int Room) Rockets(Unit unit)
        {
            string text = unit.Magazines;
            int left = 0, room = 0, man = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if ((i == 0 || text[i - 1] == ',') && char.IsDigit(text[i]) && (unit.Roster == null || man < unit.Roster.Length && unit.Roster[man] != '0'))
                {
                    left += text[i] - '0';
                    room += unit.Squad?.Tubes(man) ?? 0;
                }
                if (text[i] == ',') man++;
            }
            return (Mathf.Min(left, room), room);
        }

        // How far a crew has set up its gun, 0..1 (REGUAWAK: x,z,yaw,seconds,yaw,pitch,roles,...; Tools/recoil_awak.lua).
        private static float Setup(string crew)
        {
            int at = 0;
            ReadOnlySpan<char> seconds = default, roles = default;
            for (int field = 0; field < 7 && at <= crew.Length; field++)
            {
                int end = crew.IndexOf(',', at);
                if (end < 0) end = crew.Length;
                if (field == 3) seconds = crew.AsSpan(at, end - at);
                else if (field == 6) roles = crew.AsSpan(at, end - at);
                at = end + 1;
            }
            if (!float.TryParse(seconds, NumberStyles.Float, CultureInfo.InvariantCulture, out float done)) return 1f;
            int men = 0;
            foreach (char role in roles) if (role != '-') men++;
            return Mathf.Clamp01(done / (men > 1 ? 2.8f : 1.6f));
        }

        private (int Unit, float Hp, float Build, string Roster) named;

        // Every frame: the name over the unit under the pointer, then the overlay draws again.
        private void UpdateOverlay()
        {
            if (overlay == null) return;
            if (units.TryGetValue(hovered, out var unit) && unit.Visible && Time.unscaledTime - hoveredSince > .25f)
            {
                var now = (unit.Id, unit.Hp, unit.Build, unit.Roster);
                if (now == named) { overlay.Tick(); return; }
                named = now;
                string state = unit.Build < 1f ? $"{Mathf.FloorToInt(unit.Build * 100f)}% built" : FormattableString.Invariant($"{unit.Hp:#,0} / {unit.MaxHp:#,0} HP");
                if (unit.Squad != null && unit.Roster != null)
                {
                    int men = 0;
                    foreach (char digit in unit.Roster) if (digit != '0') men++;
                    state = $"{men} of {unit.Roster.Length} · {state}";
                }
                overlay.Name(unit.Definition.Name, state, TeamColors[unit.Team % TeamColors.Length]);
            }
            else if (named.Unit != 0)
            {
                named = default;
                overlay.Name(null, null, default);
            }
            overlay.Tick();
        }
    }
}
