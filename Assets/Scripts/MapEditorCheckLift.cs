#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Editor check of the Barracks T2 F2, a factory sunk into the ground: the hatch that opens only for a robot that is done, hatch
    /// and lift against the Blender demo, the robot on the lift, the ground that is not drawn over the shaft meanwhile, hits on the
    /// low slab and the collapse. Shared helpers: MapEditorCheckBuildings.cs.
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        // blender-assets/barracks-t2-f2, in place of the Advanced Robot Factory F2. Parts: "model", "lift" (two robots: the first one
        // measured and filmed, the second one photographed), "bantu" (an engineer helps), "tembakbuka" (destroyed while the lift comes
        // up), "tembak" (shut).
        private IEnumerator BarracksT2F2Run(RtsInterface ui)
        {
            const string robotKey = "robot_assault_t2_f2";
            BuildingScene b = null;
            yield return OpenBuilding(ui, "pabrik_t2_robot_f2", "barracks-t2", scene => b = scene);
            if (b == null) yield break;
            var (match, world, home) = (b.Match, b.Stage.World, b.Home);
            if (WantedPart("model"))
                yield return BuildingModel(b, 10.5f, 1.4f, ("dekat", new Vector3(-3f, 6f, 11f), 5f, new Vector3(0f, 1f, 6f)));

            Transform right = b.Part("pintu_kanan"), left = b.Part("pintu_kiri"), lift = b.Part("lift"), lamp = b.Part("lampu"), fan = b.Part("kipas");
            Vector3 Local(Vector3 at) => Quaternion.Inverse(b.Facing) * (at - b.Centre);   // right, up, front
            float Door() => Quaternion.Angle(right.localRotation, Quaternion.identity);
            float Up() => lift.localPosition.y;                                              // -8.00 down, .05 up
            var before = new HashSet<int>(match.TestIds(robotKey));
            int Next() => match.TestIds(robotKey).FirstOrDefault(id => !before.Contains(id));
            // A robot that is not done yet, or a laser of the factory itself, must never be seen. (On the frame a robot comes in it is
            // hidden after this looks, but before the picture is drawn.)
            var known = new HashSet<int>();
            bool Seen() => match.TestIds(robotKey).Any(id => !known.Add(id) && match.TestBuild(id) < .999f && match.TestDrawn(id)) || match.TestLaserEnds(b.Id) is { Length: > 0 };
            if (WantedPart("lift"))
            {
                match.TestSelectIds(b.Id);
                b.Stage.Look(home, 30f, 55f, 180f);
                yield return new WaitForSecondsRealtime(1f);
                yield return ScreenShot(b.Tag + "-menu.png", true);
                // What a click finds: the building on its slab, the ground just beside it.
                int Click(float x, float z) => match.TestHitUnit(b.View.WorldToScreenPoint(b.Centre + b.Facing * new Vector3(x, 0f, z)), true);
                Note($"{b.Tag} clicks: on the hatch {Click(0f, 2f) == b.Id}, 11 m in front {Click(0f, 11f) == b.Id}, 11.5 m behind {Click(0f, -11.5f) == b.Id}, 11 m to the right {Click(11f, 0f) == b.Id}");
                if (Click(0f, 2f) != b.Id || Click(0f, 11f) == b.Id || Click(0f, -11.5f) == b.Id || Click(11f, 0f) == b.Id) Note($"ERROR {b.Tag} click box");
                Note($"{b.Tag} shut: doors {Door():0.00} deg, lift {Up():0.000} m, {world.TestOpenSquares} squares of ground open; three robots queued "
                    + $"{match.TestProduceKey(b.Id, robotKey)} {match.TestProduceKey(b.Id, robotKey)} {match.TestProduceKey(b.Id, robotKey)}");
                if (world.TestOpenSquares != 0) Note($"ERROR {b.Tag} open ground under a shut hatch");

                // ----- The first robot: no pictures, so nothing stops the clock -----
                Film film = null;
                int ordered = SquadLog.Frame, robot = 0, cut = 0, wrong = 0, lost = 0, frames = 0, then = -1, seen = 0;
                float atOpening = -1f;
                var marks = new Dictionary<string, int>();
                void Mark(string name, bool now) { if (now && !marks.ContainsKey(name)) marks[name] = SquadLog.Frame; }
                float off = 0f, reach = float.MinValue, fast = 0f, was = 0f, low = 0f, high = 0f, turned = 0f, turning = 0f, face = fan.localEulerAngles.y;
                for (float end = Time.realtimeSinceStartup + 120f; Time.realtimeSinceStartup < end && !marks.ContainsKey("shut");)
                {
                    yield return null;
                    if (robot == 0) robot = Next();
                    float door = Door(), up = Up(), build = robot == 0 ? 0f : match.TestBuild(robot), swing = Mathf.DeltaAngle(0f, lamp.localEulerAngles.y);
                    (low, high) = (frames == 0 ? swing : Mathf.Min(low, swing), frames == 0 ? swing : Mathf.Max(high, swing));
                    frames++;
                    if (build > .1f && build < .8f) (turned, turning) = (turned + Mathf.DeltaAngle(face, fan.localEulerAngles.y), turning + Time.deltaTime);
                    face = fan.localEulerAngles.y;
                    if (film == null && build > .965f)
                    {
                        Aim(b, new Vector3(4.5f, 9f, 10f), 9.5f, new Vector3(0f, .8f, 2f));
                        film = new Film(this, b.View, b.Tag + "-film");
                    }
                    if (Seen()) seen++;
                    if (door > .1f && atOpening < 0f) atOpening = build;
                    Mark("robot done", build >= .999f);
                    Mark("doors start", door > .5f);
                    Mark("doors open", door > 114.9f);
                    Mark("lift starts", up > -7.97f);
                    Mark("lift up", up > .045f);
                    Mark("robot let go", build >= 1f);
                    if (marks.ContainsKey("robot let go"))
                    {
                        Mark("lift down", up < -7.97f);
                        Mark("shut", door < .5f && up < -7.97f);
                    }
                    if (robot != 0)
                    {
                        var at = Local(match.TestPosition(robot));
                        if (build < 1f) off = Mathf.Max(off, Mathf.Abs(at.y - (up - .05f)));
                        // Over six frames of the game: from one picture to the next its speed is only as even as the pictures are.
                        if (then < 0) (then, was) = (SquadLog.Frame, at.y);
                        else if (SquadLog.Frame >= then + 6)
                        {
                            fast = Mathf.Max(fast, Mathf.Abs(at.y - was) * 30f / (SquadLog.Frame - then));
                            (then, was) = (SquadLog.Frame, at.y);
                        }
                        if (build < 1f && frames % 5 == 0)
                            foreach (var r in match.TestModel(robot).GetComponentsInChildren<MeshRenderer>())
                                for (int i = 0; i < 8; i++)
                                {
                                    // How near its boxes come to the eight walls of the shaft (5.00 m from the middle of the lift).
                                    var way = Quaternion.Euler(0f, 45f * i, 0f) * Vector3.forward;
                                    var (middle, half) = (Local(r.bounds.center) - new Vector3(0f, 0f, .6f), r.bounds.extents);
                                    reach = Mathf.Max(reach, Vector3.Dot(new Vector3(middle.x, 0f, middle.z), way) + Mathf.Abs(way.x) * half.x + Mathf.Abs(way.z) * half.z);
                                }
                    }
                    bool open = world.TestOpenSquares > 0;
                    if (open != door > .5f) wrong++;
                    if (!open || cut++ % 10 != 0) continue;
                    // A click on the open hatch still finds the ground there.
                    var spot = b.Centre + b.Facing * new Vector3(0f, 0f, .6f);
                    if (!world.GroundPoint(b.View.WorldToScreenPoint(spot), out var hit) || (hit - spot).magnitude > .3f) lost++;
                }
                if (film != null) yield return film.Cut();
                int Took(string from, string to) => marks.TryGetValue(from, out int a) && marks.TryGetValue(to, out int z) ? z - a : -1;
                int doors = Took("doors start", "doors open"), rise = Took("lift starts", "lift up"), early = Took("lift up", "robot let go");
                Note($"{b.Tag} frames after the order: " + string.Join(", ", marks.Select(m => $"{m.Key} {m.Value - ordered}")));
                Note($"{b.Tag} doors open in {doors} frames (Blender 60, 3 of them too small to see), lift up in {rise} (80, 4 too small), {early} frames before the robot is let go; shut {Took("robot let go", "shut")} frames after it");
                Note($"{b.Tag} robot {off * 100f:0.0} cm off the lift, fastest climb {fast:0.0} m/s, its boxes {reach:0.00} m from the middle (shaft 5.00 m); "
                    + $"ground open in {cut} frames, {wrong} at the wrong time, {lost} clicks lost; light {low:0} to {high:0} deg, fan {turned / Mathf.Max(.01f, turning):0} deg/s");
                Note($"{b.Tag} the hatch starts to open when the robot is {atOpening * 100f:0.0} % done, {Took("robot done", "doors start")} frames after it was; "
                    + $"an unfinished robot or the lasers inside are drawn in {seen} of {frames} pictures");
                if (atOpening < .999f || seen > 0) Note($"ERROR {b.Tag} the hatch shows a robot that is still being made");
                if (doors < 54 || doors > 62 || rise < 72 || rise > 84 || early < 0 || early > 8 || !marks.ContainsKey("shut")) Note($"ERROR {b.Tag} hatch or lift does not keep time");
                if (off > .03f || reach > 4.9f || fast > 5.6f) Note($"ERROR {b.Tag} robot is not standing on the lift");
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
                        4 => build >= 1f && ahead > 5f,
                        5 => build >= 1f && ahead > 11f,
                        6 => build >= 1f && up < -2f,
                        _ => build >= 1f && up < -7.99f && door < .1f,
                    };
                    if (!due) continue;
                    string name = names[step++];
                    Note($"{b.Tag} {name}: doors {door:0} deg, lift {up:0.00} m, robot built {build:0.00}, {ahead:0.0} m ahead");
                    if (name == "naik") yield return Photo(b, "lift-" + name, new Vector3(2.5f, 12f, 7f), 6.2f, new Vector3(0f, -1.5f, .6f));
                    else yield return Photo(b, "lift-" + name, new Vector3(step % 2 == 0 ? -5f : 5f, 8.5f, 10f), 9f, new Vector3(0f, 1f, name == "jalan" ? 6f : 2f));
                    if (name is not ("rakit" or "naik" or "atas" or "keluar")) continue;
                    match.SetPaused(true);
                    b.Stage.Look(home, 26f, 55f, 200f);   // as a player sees it
                    yield return new WaitForSecondsRealtime(.4f);
                    yield return Capture(b.View, $"{b.Tag}-lift-{name}-rts.png");
                    b.Resume();
                }
                if (step < names.Length) Note($"ERROR {b.Tag} picture {step}");
                before.Add(robot);
            }

            // An engineer helps: its lasers work on the building, and rest while the finished robot comes up.
            if (WantedPart("bantu"))
            {
                var there = match.TestIds("tank_insinyur_f2");
                b.Stage.Spawn("tank_insinyur_f2", 0, home + new Vector3(16f, 0f, 14f));
                yield return new WaitForSecondsRealtime(2f);
                int helper = match.TestIds("tank_insinyur_f2").FirstOrDefault(id => !there.Contains(id));
                if (helper == 0 || Next() == 0 && !match.TestProduceKey(b.Id, robotKey)) Note($"ERROR {b.Tag} no engineer or no robot");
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
                    if (working == 90 && shots++ == 0) yield return Photo(b, "bantu", new Vector3(8f, 7f, 14f), 14f, new Vector3(0f, 1f, 5f));
                }
                Note($"{b.Tag} engineer helps: lasers on the building in {working} pictures from {least:0.0} to {most:0.0} m, driving there {idle}, resting while the hatch is open {resting}, "
                    + $"on a finished robot {stray}");
                if (working < 60 || stray > 0 || resting < 60 || least.y < .4f || most.y > 1.7f || Mathf.Max(Mathf.Max(-least.x, most.x), Mathf.Max(-least.z, most.z)) > 11.1f)
                    Note($"ERROR {b.Tag} lasers of the helping engineer");
                before.Add(robot);
                match.TestStop(helper);
            }

            if (WantedPart("tembakbuka"))
            {
                for (float end = Time.realtimeSinceStartup + 20f; Time.realtimeSinceStartup < end && (Up() > -7.99f || Door() > .1f);) yield return null;
                if (Next() == 0) match.TestProduceKey(b.Id, robotKey);
                for (float end = Time.realtimeSinceStartup + 70f; Time.realtimeSinceStartup < end && Up() < -3f;) yield return null;
                Note($"{b.Tag} destroyed with its doors {Door():0} deg open, lift {Up():0.00} m, {match.TestIds(robotKey).Count(id => match.TestBuild(id) < 1f)} robot on it, drawn {match.TestIds(robotKey).Any(id => match.TestBuild(id) < 1f && match.TestDrawn(id))}");
                Aim(b, new Vector3(5f, 8f, 10f), 13f, new Vector3(0f, 2f, 0f));
                var fall = new Film(this, b.View, b.Tag + "-runtuh-buka");
                yield return new WaitForSecondsRealtime(.5f);
                match.SandboxKill(b.Id);
                yield return new WaitForSecondsRealtime(3f);
                yield return fall.Cut();
                yield return new WaitForSecondsRealtime(2f);
                yield return Photo(b, "runtuh-buka-sisa", new Vector3(5f, 8f, 10f), 15f, new Vector3(0f, 2f, 0f), false);
                int inside = match.TestIds(robotKey).Count(id => match.TestBuild(id) < 1f);
                Note($"{b.Tag} afterwards: {inside} robots left in the shaft, {world.TestOpenSquares} squares of ground open, {match.TestLeaving()} models left");
                if (inside > 0 || world.TestOpenSquares > 0 || match.TestLeaving() > 0) Note($"ERROR {b.Tag} something stays behind");
                b = null;
                if (WantedPart("tembak")) yield return PutBuilding(new Stage(match), match, "pabrik_t2_robot_f2", "barracks-t2", home + new Vector3(0f, 0f, 0f), scene => b = scene);
                if (b == null) yield break;
            }
            if (WantedPart("tembak")) yield return BuildingHits(b, height: 1.6f);
        }
    }
}
#endif
