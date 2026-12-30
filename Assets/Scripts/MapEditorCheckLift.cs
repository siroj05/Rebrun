#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Editor check of the factories sunk into the ground (Barracks T2 F2, Vehicle Factory T2 F2): the hatch that opens only for a
    /// unit that is done, hatch and lift against the Blender demo, the unit on the lift, the ground that is not drawn over the shaft
    /// meanwhile, hits on the low slab and the collapse. Shared helpers: MapEditorCheckBuildings.cs.
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        // What differs between the two. Metres in the building's own axes: right, up, front.
        private sealed class LiftFactory
        {
            internal string Key, Tag;
            internal string[] Products;       // unless request.unit names others: the first one is measured and filmed, the second one photographed, the last one made with an engineer
            internal float Down;              // the lift with the hatch shut
            internal Vector3 Hole;            // its middle
            internal float[] Walls;           // from there to the walls of the shaft in eight directions, clockwise from the front
            internal Vector2 Slab;            // half its width and depth
            internal Vector3 Top;             // on the roof of what stands on it: a click there passes over the slab
            internal float Bare;              // to the right: nothing stands here at the back
            internal float Size;              // of the pictures
            internal float Ahead, Far;        // the unit in the pictures of it driving off
            internal (string, Vector3, float, Vector3) Close;
        }

        // blender-assets/barracks-t2-f2, in place of the Advanced Robot Factory F2.
        private static readonly LiftFactory BarracksT2F2 = new()
        {
            Key = "pabrik_t2_robot_f2", Tag = "barracks-t2", Products = new[] { "robot_assault_t2_f2" }, Down = -8f, Hole = new Vector3(0f, 0f, .6f),
            Walls = new[] { 5f, 5f, 5f, 5f, 5f, 5f, 5f, 5f }, Slab = new Vector2(9.95f, 9.95f), Top = new Vector3(-6.6f, 4f, -8.6f), Bare = 5f, Size = 1f,
            Ahead = 5f, Far = 11f, Close = ("dekat", new Vector3(-3f, 6f, 11f), 5f, new Vector3(0f, 1f, 6f)),
        };

        // blender-assets/pabrik-t2-kendaraan-f2-baru, in place of the Advanced Vehicle Factory F2. The biggest vehicle comes first.
        private static readonly LiftFactory VehicleFactoryT2F2 = new()
        {
            Key = "pabrik_t2_kendaraan_f2", Tag = "vehicle-t2", Products = new[] { "tank_mbt_t2_f2", "heavy_tank_f2", "artileri_roket_t2_f2" }, Down = -8.5f,
            Hole = new Vector3(0f, 0f, -.2f), Walls = new[] { 8.2f, 9.33f, 5f, 9.33f, 8.2f, 9.33f, 5f, 9.33f }, Slab = new Vector2(10.95f, 12.95f),
            Top = new Vector3(7.3f, 7f, -11.4f), Bare = -8f, Size = 1.3f, Ahead = 6f, Far = 15f,
            Close = ("dekat", new Vector3(-5f, 6f, 9f), 6f, new Vector3(2.5f, 2.6f, -9f)),
        };

        // Parts: "model", "klik", "lift" (two units), "bantu" (an engineer helps), "tembakbuka" (destroyed while the lift comes up),
        // "tembak" (shut).
        private IEnumerator LiftFactoryRun(RtsInterface ui, LiftFactory c)
        {
            BuildingScene b = null;
            yield return OpenBuilding(ui, c.Key, c.Tag, scene => b = scene);
            if (b == null) yield break;
            var (match, world, home) = (b.Match, b.Stage.World, b.Home);
            // request.unit: another product, e.g. robot_anti_armor_t2_f2.
            string[] products = string.IsNullOrEmpty(request.unit) ? c.Products : request.unit.Split(',');
            if (WantedPart("model"))
                yield return BuildingModel(b, 10.5f * c.Size, 1.4f, c.Close);

            Transform Maybe(string name) => b.Model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);
            Transform right = b.Part("pintu_kanan"), lift = b.Part("lift"), lamp = Maybe("lampu"), fan = Maybe("kipas");   // the last two: Barracks T2 only
            Vector3 Local(Vector3 at) => Quaternion.Inverse(b.Facing) * (at - b.Centre);   // right, up, front
            float Door() => Quaternion.Angle(right.localRotation, Quaternion.identity);
            float Up() => lift.localPosition.y;                                              // c.Down, .05 up
            bool Down(float up, float within) => up < c.Down + within;
            List<int> Made() => products.SelectMany(key => match.TestIds(key)).ToList();
            var before = new HashSet<int>(Made());
            int Next() => Made().FirstOrDefault(id => !before.Contains(id));
            // A unit that is not done yet, or a laser of the factory itself, must never be seen. (On the frame a unit comes in it is
            // hidden after this looks, but before the picture is drawn.)
            var known = new HashSet<int>();
            bool Seen() => Made().Any(id => !known.Add(id) && match.TestBuild(id) < .999f && match.TestDrawn(id)) || match.TestLaserEnds(b.Id) is { Length: > 0 };
            // A squad stands where its troopers do; before they are drawn they have no place yet.
            Transform[] Men(int id)
            {
                var squad = match.TestSquad(id);
                return squad == null ? null : Enumerable.Range(0, squad.TestCount).Select(squad.TestTrooper).Where(t => t.Alive && t.Root.gameObject.activeInHierarchy).Select(t => t.Root).ToArray();
            }
            // Its height: of a squad, that of the man who is furthest from the lift.
            float Height(int id, float floor) => Men(id) is { Length: > 0 } men ? men.Select(m => Local(m.position).y).OrderByDescending(y => Mathf.Abs(y - floor)).First() : Local(match.TestPosition(id)).y;
            // How much room is left between the boxes of a unit on the lift and the nearest wall of the shaft.
            float Room(int id)
            {
                float room = float.MaxValue;
                var men = Men(id);
                var boxes = men == null ? match.TestModel(id).GetComponentsInChildren<MeshRenderer>().Select(r => r.bounds)
                    : men.SelectMany(m => m.GetComponentsInChildren<MeshFilter>(true)).Select(f =>
                    {
                        var (shape, to) = (f.sharedMesh.bounds, f.transform.localToWorldMatrix);
                        var box = new Bounds(to.MultiplyPoint3x4(shape.center), Vector3.zero);
                        for (int n = 0; n < 8; n++) box.Encapsulate(to.MultiplyPoint3x4(shape.center + Vector3.Scale(shape.extents, new Vector3((n & 1) * 2 - 1, (n & 2) - 1, (n & 4) / 2 - 1))));
                        return box;
                    });
                foreach (var box in boxes)
                    for (int i = 0; i < 8; i++)
                    {
                        var way = Quaternion.Euler(0f, 45f * i, 0f) * Vector3.forward;
                        var (middle, half) = (Local(box.center) - c.Hole, box.extents);
                        room = Mathf.Min(room, c.Walls[i] - Vector3.Dot(new Vector3(middle.x, 0f, middle.z), way) - Mathf.Abs(way.x) * half.x - Mathf.Abs(way.z) * half.z);
                    }
                return room;
            }
            if (WantedPart("klik"))
            {
                match.TestSelectIds(b.Id);
                b.Stage.Look(home, 30f, 55f, 180f);
                yield return new WaitForSecondsRealtime(1f);
                yield return ScreenShot(b.Tag + "-menu.png", true);
                // What a click finds: the building on its slab and on what stands there, the ground just beside it.
                bool Click(float x, float y, float z) => match.TestHitUnit(b.View.WorldToScreenPoint(b.Centre + b.Facing * new Vector3(x, y, z)), true) == b.Id;
                bool hatch = Click(0f, 0f, 2f), top = Click(c.Top.x, c.Top.y, c.Top.z);
                // The rim of the slab hides the first metre and a half behind it from this camera.
                bool front = Click(0f, 0f, c.Slab.y + 1f), back = Click(c.Bare, 0f, -c.Slab.y - 2.5f), side = Click(c.Slab.x + 1f, 0f, 0f);
                Note($"{b.Tag} clicks: on the hatch {hatch}, on the roof at the back {top}; a metre in front {front}, 2.5 m behind {back}, a metre to the right {side}");
                if (!hatch || !top || front || back || side) Note($"ERROR {b.Tag} click box");
            }
            if (WantedPart("lift"))
            {
                Note($"{b.Tag} shut: doors {Door():0.00} deg, lift {Up():0.000} m, {world.TestOpenSquares} squares of ground open; three units queued "
                    + string.Join(" ", Enumerable.Range(0, 3).Select(i => match.TestProduceKey(b.Id, products[i % products.Length]))));
                if (world.TestOpenSquares != 0) Note($"ERROR {b.Tag} open ground under a shut hatch");

                // ----- The first unit: no pictures, so nothing stops the clock -----
                Film film = null;
                int ordered = SquadLog.Frame, robot = 0, cut = 0, wrong = 0, lost = 0, frames = 0, then = -1, seen = 0, over = 0;
                float atOpening = -1f;
                var marks = new Dictionary<string, int>();
                void Mark(string name, bool now) { if (now && !marks.ContainsKey(name)) marks[name] = SquadLog.Frame; }
                float Face(Transform part) => part == null ? 0f : part.localEulerAngles.y;
                float off = 0f, room = float.MaxValue, fast = 0f, was = 0f, low = 0f, high = 0f, turned = 0f, turning = 0f, face = Face(fan);
                Vector3[] stood = null;           // of a squad: where its men were in the last picture
                (float Way, float Time, string When) hop = default;   // and the longest way one of them came in a single picture, beyond a run
                for (float end = Time.realtimeSinceStartup + 120f; Time.realtimeSinceStartup < end && !marks.ContainsKey("shut");)
                {
                    yield return null;
                    if (robot == 0) robot = Next();
                    float door = Door(), up = Up(), build = robot == 0 ? 0f : match.TestBuild(robot), swing = Mathf.DeltaAngle(0f, Face(lamp));
                    (low, high) = (frames == 0 ? swing : Mathf.Min(low, swing), frames == 0 ? swing : Mathf.Max(high, swing));
                    frames++;
                    if (build > .1f && build < .8f) (turned, turning) = (turned + Mathf.DeltaAngle(face, Face(fan)), turning + Time.deltaTime);
                    face = Face(fan);
                    over = Mathf.Max(over, match.TestTracksOverShafts());
                    if (film == null && build > .965f)
                    {
                        Aim(b, new Vector3(4.5f, 9f, 10f), 9.5f * c.Size, new Vector3(0f, .8f, 2f));
                        film = new Film(this, b.View, b.Tag + "-film");
                    }
                    if (Seen()) seen++;
                    if (door > .1f && atOpening < 0f) atOpening = build;
                    Mark("unit done", build >= .999f);
                    Mark("doors start", door > .5f);
                    Mark("doors open", door > 114.9f);
                    Mark("lift starts", !Down(up, .03f));
                    Mark("lift up", up > .045f);
                    Mark("unit let go", build >= 1f);
                    if (marks.ContainsKey("unit let go"))
                    {
                        Mark("lift down", Down(up, .03f));
                        Mark("shut", door < .5f && Down(up, .03f));
                    }
                    if (robot != 0 && Men(robot) is { Length: > 0 } men)
                    {
                        var now = men.Select(m => Local(m.position)).ToArray();
                        for (int i = 0; stood != null && i < now.Length && i < stood.Length; i++)
                        {
                            float way = new Vector2(now[i].x - stood[i].x, now[i].z - stood[i].z).magnitude;
                            if (way - 5f * Time.deltaTime > hop.Way - 5f * hop.Time) hop = (way, Time.deltaTime, $"man {i + 1}, unit {build * 100f:0.0} % done, {SquadLog.Frame - ordered} frames after the order");
                        }
                        stood = now;
                    }
                    if (robot != 0 && (match.TestSquad(robot) == null || Men(robot).Length > 0))
                    {
                        var at = Local(match.TestPosition(robot));
                        at.y = Height(robot, up - .05f);
                        if (build < 1f) off = Mathf.Max(off, Mathf.Abs(at.y - (up - .05f)));
                        // Over six frames of the game: from one picture to the next its speed is only as even as the pictures are.
                        if (then < 0) (then, was) = (SquadLog.Frame, at.y);
                        else if (SquadLog.Frame >= then + 6)
                        {
                            fast = Mathf.Max(fast, Mathf.Abs(at.y - was) * 30f / (SquadLog.Frame - then));
                            (then, was) = (SquadLog.Frame, at.y);
                        }
                        if (build < 1f && frames % 5 == 0) room = Mathf.Min(room, Room(robot));
                    }
                    bool open = world.TestOpenSquares > 0;
                    if (open != door > .5f) wrong++;
                    if (!open || cut++ % 10 != 0) continue;
                    // A click on the open hatch still finds the ground there.
                    var spot = b.Centre + b.Facing * c.Hole;
                    if (!world.GroundPoint(b.View.WorldToScreenPoint(spot), out var hit) || (hit - spot).magnitude > .3f) lost++;
                }
                if (film != null) yield return film.Cut();
                int Took(string from, string to) => marks.TryGetValue(from, out int a) && marks.TryGetValue(to, out int z) ? z - a : -1;
                int doors = Took("doors start", "doors open"), rise = Took("lift starts", "lift up"), early = Took("lift up", "unit let go");
                Note($"{b.Tag} frames after the order: " + string.Join(", ", marks.Select(m => $"{m.Key} {m.Value - ordered}")));
                Note($"{b.Tag} doors open in {doors} frames (Blender 60, 3 of them too small to see), lift up in {rise} (80, 4 too small), {early} frames before the unit is let go; shut {Took("unit let go", "shut")} frames after it");
                Note($"{b.Tag} {products[0]} {off * 100f:0.0} cm off the lift, fastest climb {fast:0.0} m/s, its boxes {room:0.00} m from the nearest wall of the shaft; "
                    + $"ground open in {cut} frames, {wrong} at the wrong time, {lost} clicks lost"
                    + (fan == null ? "" : $"; light {low:0} to {high:0} deg, fan {turned / Mathf.Max(.01f, turning):0} deg/s"));
                Note($"{b.Tag} the hatch starts to open when the unit is {atOpening * 100f:0.0} % done, {Took("unit done", "doors start")} frames after it was; "
                    + $"an unfinished unit or the lasers inside are drawn in {seen} of {frames} pictures");
                Note($"{b.Tag} marks in the ground: at most {over} points over the shaft, {match.TestTrackPoints()} anywhere");
                if (over > 0) Note($"ERROR {b.Tag} marks hang over the shaft");
                if (stood != null)
                {
                    Note($"{b.Tag} {products[0]}: the longest way of a man in one picture {hop.Way * 100f:0} cm in {hop.Time * 1000f:0} ms ({hop.When})");
                    if (hop.Way > 5f * hop.Time + .15f) Note($"ERROR {b.Tag} the men jump");
                }
                if (atOpening < .999f || seen > 0) Note($"ERROR {b.Tag} the hatch shows a unit that is still being made");
                if (doors < 54 || doors > 62 || rise < 72 || rise > 84 || early < 0 || early > 8 || !marks.ContainsKey("shut")) Note($"ERROR {b.Tag} hatch or lift does not keep time");
                if (off > .03f || room < .1f || fast > -.7f * c.Down) Note($"ERROR {b.Tag} {products[0]} is not standing on the lift");
                if (wrong > 1 || lost > 0 || cut == 0) Note($"ERROR {b.Tag} ground over the shaft");
                before.Add(robot);

                // ----- The second one: pictures -----
                robot = 0;
                int step = 0;
                string[] names = { "rakit", "buka", "naik", "atas", "keluar", "jalan", "turun", "tutup" };
                for (float end = Time.realtimeSinceStartup + 90f; Time.realtimeSinceStartup < end && step < names.Length;)
                {
                    yield return null;
                    if (robot == 0) robot = Next();
                    float door = Door(), up = Up(), build = robot == 0 ? 0f : match.TestBuild(robot), ahead = robot == 0 ? 0f : Local(match.TestPosition(robot)).z;
                    bool due = step switch
                    {
                        0 => build > .4f,
                        1 => door > 45f,
                        2 => up > -4.5f,
                        3 => up > .04f,
                        4 => build >= 1f && ahead > c.Ahead,
                        5 => build >= 1f && ahead > c.Far,
                        6 => build >= 1f && up < -2f,
                        _ => build >= 1f && Down(up, .01f) && door < .1f,
                    };
                    if (!due) continue;
                    string name = names[step++];
                    Note($"{b.Tag} {name}: doors {door:0} deg, lift {up:0.00} m, unit built {build:0.00}, {ahead:0.0} m ahead" + (name == "naik" ? $", {Room(robot):0.00} m from the wall" : ""));
                    if (name == "naik" && Room(robot) < .1f) Note($"ERROR {b.Tag} the second unit touches the shaft");
                    if (name == "naik") yield return Photo(b, "lift-" + name, new Vector3(2.5f, 12f, 7f), 6.2f * c.Size, c.Hole + Vector3.down * 1.5f);
                    else yield return Photo(b, "lift-" + name, new Vector3(step % 2 == 0 ? -5f : 5f, 8.5f, 10f), 9f * c.Size, new Vector3(0f, 1f, name == "jalan" ? 6f : 2f));
                    if (name is not ("rakit" or "naik" or "atas" or "keluar")) continue;
                    match.SetPaused(true);
                    b.Stage.Look(home, 26f * c.Size, 55f, 200f);   // as a player sees it
                    yield return new WaitForSecondsRealtime(.4f);
                    yield return Capture(b.View, $"{b.Tag}-lift-{name}-rts.png");
                    b.Resume();
                }
                if (step < names.Length) Note($"ERROR {b.Tag} picture {step}");
                before.Add(robot);
            }

            // An engineer helps: its lasers work on the building, and rest while the finished unit comes up.
            if (WantedPart("bantu"))
            {
                var there = match.TestIds("tank_insinyur_f2");
                b.Stage.Spawn("tank_insinyur_f2", 0, home + new Vector3(c.Slab.x + 6f, 0f, c.Slab.y + 4f));
                yield return new WaitForSecondsRealtime(2f);
                int helper = match.TestIds("tank_insinyur_f2").FirstOrDefault(id => !there.Contains(id));
                if (helper == 0 || Next() == 0 && !match.TestProduceKey(b.Id, products[^1])) Note($"ERROR {b.Tag} no engineer or no unit");
                match.TestHelp(helper, b.Id);
                int working = 0, resting = 0, idle = 0, stray = 0, robot = 0, shots = 0;
                var least = new Vector3(99f, 99f, 99f);
                var most = -least;
                for (float end = Time.realtimeSinceStartup + 80f; Time.realtimeSinceStartup < end && (robot == 0 || match.TestBuild(robot) < 1f);)
                {
                    yield return null;
                    if (robot == 0) robot = Next();
                    if (robot == 0) continue;
                    float build = match.TestBuild(robot);
                    var ends = match.TestLaserEnds(helper);
                    if (ends is not { Length: > 0 }) { if (build < .999f) idle++; else resting++; continue; }
                    if (build >= .999f) stray++;
                    working++;
                    foreach (var at in ends) (least, most) = (Vector3.Min(least, Local(at)), Vector3.Max(most, Local(at)));
                    if (working == 90 && shots++ == 0) yield return Photo(b, "bantu", new Vector3(8f, 7f, 14f), 14f * c.Size, new Vector3(0f, 1f, 5f));
                }
                Note($"{b.Tag} engineer helps: lasers on the building in {working} pictures from {least:0.0} to {most:0.0} m, driving there {idle}, resting while the hatch is open {resting}, "
                    + $"on a finished unit {stray}; the unit stands {(robot == 0 ? 0f : Room(robot)):0.00} m from the wall of the shaft");
                if (working < 60 || stray > 0 || resting < 60 || least.y < .4f || most.y > 1.7f || Mathf.Max(-least.x, most.x) > c.Slab.x + 1.15f || Mathf.Max(-least.z, most.z) > c.Slab.y + 1.15f)
                    Note($"ERROR {b.Tag} lasers of the helping engineer");
                before.Add(robot);
                match.TestStop(helper);
            }

            if (WantedPart("tembakbuka"))
            {
                for (float end = Time.realtimeSinceStartup + 20f; Time.realtimeSinceStartup < end && (!Down(Up(), .01f) || Door() > .1f);) yield return null;
                if (Next() == 0) match.TestProduceKey(b.Id, products[^1]);
                for (float end = Time.realtimeSinceStartup + 70f; Time.realtimeSinceStartup < end && Up() < -3f;) yield return null;
                Note($"{b.Tag} destroyed with its doors {Door():0} deg open, lift {Up():0.00} m, {Made().Count(id => match.TestBuild(id) < 1f)} unit on it, drawn {Made().Any(id => match.TestBuild(id) < 1f && match.TestDrawn(id))}");
                Aim(b, new Vector3(5f, 8f, 10f), 13f * c.Size, new Vector3(0f, 2f, 0f));
                var fall = new Film(this, b.View, b.Tag + "-runtuh-buka");
                yield return new WaitForSecondsRealtime(.5f);
                match.SandboxKill(b.Id);
                yield return new WaitForSecondsRealtime(3f);
                yield return fall.Cut();
                yield return new WaitForSecondsRealtime(2f);
                yield return Photo(b, "runtuh-buka-sisa", new Vector3(5f, 8f, 10f), 15f * c.Size, new Vector3(0f, 2f, 0f), false);
                int inside = Made().Count(id => match.TestBuild(id) < 1f);
                Note($"{b.Tag} afterwards: {inside} units left in the shaft, {world.TestOpenSquares} squares of ground open, {match.TestLeaving()} models left");
                if (inside > 0 || world.TestOpenSquares > 0 || match.TestLeaving() > 0) Note($"ERROR {b.Tag} something stays behind");
                b = null;
                if (WantedPart("tembak")) yield return PutBuilding(new Stage(match), match, c.Key, c.Tag, home, scene => b = scene);
                if (b == null) yield break;
            }
            if (WantedPart("tembak")) yield return BuildingHits(b, height: 1.6f);
        }
    }
}
#endif
