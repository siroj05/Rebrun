#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Editor checks of the new F2 buildings, one at a time in the sandbox: model and textures, doors against the Blender demo, the
    /// way out for what they make, team colours, hits on the walls and the collapse. Slopes: stage "tanah", part "lereng".
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        /// <summary>The building under test, owned by the player, on flat ground.</summary>
        private sealed class BuildingScene
        {
            internal Stage Stage;
            internal Faction2Match Match;
            internal Camera View;
            internal string Key, Tag;
            internal int Id;
            internal Vector3 Home, Centre;      // Centre and Facing stay when the model is gone after a collapse
            internal Quaternion Facing;
            internal Transform Model;
            internal Transform Part(string name) => Model.GetComponentsInChildren<Transform>(true).First(t => t.name == name);
            internal void Resume() { Match.SetPaused(false); Stage.World.Suspended = true; }   // otherwise the match moves the camera again
        }

        // request.map: runs only these parts of a stage, e.g. "model" or "pintu,tembak".
        private bool WantedPart(string name) => string.IsNullOrEmpty(request.map) || request.map.Split(',').Contains(name);

        private IEnumerator OpenBuilding(RtsInterface ui, string key, string tag, Action<BuildingScene> ready)
        {
            if (!ui.isActiveAndEnabled) throw new InvalidOperationException("Building test needs the menu: name its stage in Start().");
            Faction2Match.TestMoveHeld = false;
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 300 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded) throw new InvalidOperationException("Building test could not load: " + match?.LoadError);
            var stage = new Stage(match);
            yield return new WaitForSecondsRealtime(2f);   // the match start sets Suspended itself
            GalanganPathTest.TestLockCamera = true;
            stage.World.Suspended = true;

            var home = LevelGround(stage, out float flattest);
            Note($"{tag} field ({home.x:0}, {home.z:0}), {flattest:0.00} m between its lowest and highest point");
            yield return PutBuilding(stage, match, key, tag, home, ready);
        }

        // The flattest ground near the start that no tower or building reaches.
        private static Vector3 LevelGround(Stage stage, out float flattest)
        {
            var all = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
            stage.Match.TestUnits(all);
            var home = Vector3.zero;
            flattest = float.MaxValue;
            for (float x = -430f; x < -150f; x += 6f)
                for (float z = -330f; z < 60f; z += 6f)
                {
                    var at = new Vector3(x, 0f, z);
                    float near = all.Min(u => Vector2.Distance(new Vector2(u.Position.x, u.Position.z), new Vector2(x, z)));
                    if (near < 80f || near > 150f) continue;
                    float low = float.MaxValue, high = float.MinValue;
                    for (int i = 0; i < 16; i++)
                    {
                        float h = stage.World.SurfaceHeight(at + Quaternion.Euler(0f, 45f * i, 0f) * Vector3.forward * (i < 8 ? 30f : 14f));
                        (low, high) = (Mathf.Min(low, h), Mathf.Max(high, h));
                    }
                    if (high - low < flattest) (flattest, home) = (high - low, at);
                }
            return home;
        }

        private IEnumerator PutBuilding(Stage stage, Faction2Match match, string key, string tag, Vector3 home, Action<BuildingScene> ready)
        {
            stage.Look(home, 40f, 55f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            stage.Spawn(key, 0, home);
            for (float end = Time.realtimeSinceStartup + 6f; Time.realtimeSinceStartup < end && !Near(home);) yield return null;
            bool Near(Vector3 at) => match.TestIds(key).Any(id => Vector3.Distance(match.TestPosition(id), at) < 12f);
            if (!Near(home)) { Note($"ERROR {tag} not spawned"); yield break; }
            int building = match.TestIds(key).First(id => Vector3.Distance(match.TestPosition(id), home) < 12f);
            yield return new WaitForSecondsRealtime(1.5f);
            var model = match.TestModel(building);
            ready(new BuildingScene { Stage = stage, Match = match, View = stage.World.View, Key = key, Tag = tag, Id = building, Home = home,
                Model = model, Centre = model.position, Facing = model.rotation });
        }

        // A picture from a direction in the model's own axes (right, up, front), like the review cameras in Blender.
        private IEnumerator Photo(BuildingScene b, string name, Vector3 from, float scale, Vector3 target, bool still = true)
        {
            if (still) b.Match.SetPaused(true);
            Aim(b, from, scale, target);
            yield return new WaitForSecondsRealtime(.35f);
            yield return Capture(b.View, $"{b.Tag}-{name}.png");
            if (still) b.Resume();
        }

        private static void Aim(BuildingScene b, Vector3 from, float scale, Vector3 target)
        {
            var direction = b.Facing * from.normalized;
            b.View.transform.rotation = Quaternion.LookRotation(-direction, Vector3.up);
            b.View.transform.position = b.Centre + b.Facing * target + direction * (scale / Mathf.Tan(b.View.fieldOfView * .5f * Mathf.Deg2Rad));
        }

        // Numbers and pictures of the model; height: what the pictures aim at.
        private IEnumerator BuildingModel(BuildingScene b, float size, float height, (string, Vector3, float, Vector3) close)
        {
            var (match, stage, model) = (b.Match, b.Stage, b.Model);
            var filters = model.GetComponentsInChildren<MeshFilter>();
            var material = model.GetComponentInChildren<MeshRenderer>().sharedMaterial;
            var textures = new[] { "_BaseMap", "_Mask" }.Select(n => (Texture2D)material.GetTexture(n)).ToArray();
            var body = new Bounds(model.position, Vector3.zero);
            foreach (var r in model.GetComponentsInChildren<MeshRenderer>()) body.Encapsulate(r.bounds);
            Note($"{b.Tag} triangles {filters.Sum(f => f.sharedMesh.triangles.Length / 3)} in {filters.Length} meshes, scale {model.lossyScale.x:0.000}, "
                + $"size {body.size.x:0.00} x {body.size.z:0.00} x {body.size.y:0.00} m, pbr {material.GetFloat("_Pbr")}, textures "
                + string.Join(", ", textures.Select(t => $"{t.width} {t.format} mips {t.mipmapCount} streamed {t.streamingMipmaps}")));
            Note($"{b.Tag} called {match.SandboxCatalog().First(entry => entry.Key == b.Key)}, footprints "
                + string.Join(", ", match.TestFloors().Where(f => f.Key == b.Key).Select(f => $"{f.Footprint.width:0} x {f.Footprint.height:0}")));
            foreach (var (name, from, scale, target) in new[]
            {
                ("depan", new Vector3(8.6f, 6.2f, 11.4f), size, new Vector3(0f, height, 0f)),
                ("depan-kiri", new Vector3(-9.4f, 6f, 10.2f), size, new Vector3(0f, height, 0f)),
                ("belakang", new Vector3(8.4f, 6.6f, -11f), size, new Vector3(0f, height, 0f)),
                ("rts", new Vector3(3.5f, 13f, 9.5f), size * 1.2f, new Vector3(0f, height * .76f, 0f)),
                close,
            })
                yield return Photo(b, "model-" + name, from, scale, target);
            // Beside it the opponent's, from the camera of a player. 26 m: a building sees 30 m, and what it does not see is not drawn.
            var beside = b.Home + Vector3.right * 26f;
            stage.Look(b.Home + Vector3.right * 13f, 34f, 55f, 0f);
            yield return new WaitForSecondsRealtime(.5f);
            stage.Spawn(b.Key, 1, beside);
            yield return new WaitForSecondsRealtime(1.5f);
            foreach (var (name, scale, yaw) in new[] { ("tim-dekat", 26f, 0f), ("tim-jauh", 60f, 0f), ("tim-putar", 26f, 150f) })
            {
                stage.Look(b.Home + Vector3.right * 13f, scale, 55f, yaw);
                yield return new WaitForSecondsRealtime(.6f);
                yield return Capture(b.View, $"{b.Tag}-{name}.png");
            }
            match.SandboxClear(1);
        }

        // Two tanks fire at the gate side and at the right wall; then the building is destroyed.
        private IEnumerator BuildingHits(BuildingScene b, string shot = "tembak", float height = 5f)
        {
            var (match, stage) = (b.Match, b.Stage);
            stage.Look(b.Home, 40f, 55f, 180f);
            yield return new WaitForSecondsRealtime(.4f);
            stage.Spawn("medium_tank_f2", 1, b.Home + b.Model.forward * 34f);
            yield return new WaitForSecondsRealtime(.4f);
            stage.Spawn("heavy_tank", 1, b.Home + b.Model.right * 34f);
            yield return new WaitForSecondsRealtime(2.5f);
            for (int i = 0; i < 4; i++)
            {
                yield return Photo(b, $"{shot}{i + 1}", new Vector3(9f, 6f, 10f), 15f, new Vector3(1f, height, 1f), false);
                yield return new WaitForSecondsRealtime(.45f);
            }
            match.SandboxClear(1);
            yield return new WaitForSecondsRealtime(1.2f);
            // By script. What it was making stays and decays; shells that destroy it take that along.
            match.SandboxKill(b.Id);
            float start = Time.time;
            foreach (float at in new[] { .25f, .8f, 1.6f, 3f, 6f })
            {
                while (Time.time < start + at) yield return null;
                yield return Photo(b, $"runtuh-{at * 1000f:0}", new Vector3(9f, 8f, 10f), 20f, new Vector3(0f, height * .8f, 0f), false);
            }
        }

        // HQ F2 (blender-assets/hq-f2-baru): parts "model", "gerbang" (gate, engineer and dish), "tembak".
        private IEnumerator HqF2Run(RtsInterface ui)
        {
            BuildingScene b = null;
            yield return OpenBuilding(ui, "inti_komando_f2", "hq-f2", scene => b = scene);
            if (b == null) yield break;
            if (WantedPart("model"))
                yield return BuildingModel(b, 11.5f, 6.6f, ("dekat", new Vector3(3f, 3f, 14f), 5.5f, new Vector3(1.5f, 7f, 8f)));
            if (WantedPart("gerbang"))
            {
                const string engineerKey = "tank_insinyur_f2";
                var (match, model, hq) = (b.Match, b.Model, b.Id);
                Transform upper = b.Part("pintu_atas"), lower = b.Part("pintu_bawah"), dish = b.Part("radar");
                match.TestSelectIds(hq);
                b.Stage.Look(b.Home, 30f, 55f, 180f);
                yield return new WaitForSecondsRealtime(1f);
                yield return ScreenShot(b.Tag + "-menu.png", true);
                var old = new HashSet<int>(match.TestIds(engineerKey));
                float shutUpper = upper.localPosition.y, shutLower = lower.localPosition.y;
                Note($"hq-f2 gate shut at {shutUpper:0.000} / {shutLower:0.000}, queued {match.TestProduceKey(hq, engineerKey)} {match.TestProduceKey(hq, engineerKey)}");
                float ordered = Time.time, moved = -1f, opened = -1f, turn = 0f, turnTime = 0f, last = dish.localEulerAngles.y, aside = 0f, tallest = 0f;
                int step = 0, count = 0;
                var seen = new HashSet<int>();
                for (float end = Time.realtimeSinceStartup + 60f; Time.realtimeSinceStartup < end && step < 6;)
                {
                    yield return null;
                    float now = dish.localEulerAngles.y;
                    (turn, turnTime, last) = (turn + Mathf.DeltaAngle(last, now), turnTime + Time.deltaTime, now);
                    float lift = upper.localPosition.y - shutUpper;
                    if (moved < 0f && lift > .01f) moved = Time.time;
                    if (opened < 0f && lift > 3.355f)
                    {
                        opened = Time.time;
                        Note($"hq-f2 gate open {opened - moved:0.00} s after it began, {moved - ordered:0.00} s after the order: {upper.localPosition.y:0.000} / {lower.localPosition.y:0.000}");
                    }
                    int made = match.TestIds(engineerKey).FirstOrDefault(id => !old.Contains(id));
                    if (made == 0) { if (step > 0) continue; }
                    foreach (int id in match.TestIds(engineerKey)) if (!old.Contains(id) && seen.Add(id)) count++;
                    var way = made == 0 ? Vector3.zero : match.TestPosition(made) - model.position;
                    float ahead = Vector3.Dot(way, model.forward);
                    bool built = made != 0 && match.TestBuild(made) >= 1f;
                    if (built && ahead < 10f)
                    {
                        aside = Mathf.Max(aside, Mathf.Abs(Vector3.Dot(way, model.right)));
                        foreach (var r in match.TestModel(made).GetComponentsInChildren<MeshRenderer>()) tallest = Mathf.Max(tallest, r.bounds.max.y - model.position.y);
                    }
                    bool due = step switch
                    {
                        0 => lift > 1.5f,
                        1 => made != 0 && match.TestBuild(made) > .55f,
                        2 => built && ahead > 5f,
                        3 => built && ahead > 9f,
                        4 => built && ahead > 14f,
                        _ => count > 1 && match.TestIds(engineerKey).Where(id => !old.Contains(id) && id != made).Any(id => match.TestBuild(id) > .4f),
                    };
                    if (!due) continue;
                    string[] names = { "buka", "bangun", "gerbang", "keluar", "luar", "kedua" };
                    Note($"hq-f2 {names[step]}: gate {lift:0.00} m up, engineer built {(made == 0 ? 0f : match.TestBuild(made)):0.00}, {ahead:0.0} m ahead");
                    yield return Photo(b, "gerbang-" + names[step], new Vector3(step % 2 == 0 ? 4f : -4f, 4.5f, 12f), 8f, new Vector3(0f, 3.4f, step < 3 ? 6f : 10f));
                    step++;
                }
                if (step < 6) Note($"ERROR hq-f2 gate stage {step}");
                Note($"hq-f2 engineer at most {aside:0.00} m aside in the gate, top {tallest:0.00} m (gate 6.67 m); dish {turn / Mathf.Max(.01f, turnTime):0.0} deg/s seen from above (+ = clockwise, Blender demo -36)");
                // Shut again once the last engineer has left: seven idle seconds, then two for the gate.
                float shut = -1f;
                for (float end = Time.realtimeSinceStartup + 40f; Time.realtimeSinceStartup < end && shut < 0f;)
                {
                    yield return null;
                    if (Mathf.Abs(upper.localPosition.y - shutUpper) < .002f && match.TestIds(engineerKey).Where(id => !old.Contains(id)).All(id => match.TestBuild(id) >= 1f)) shut = Time.time;
                }
                Note(shut < 0f ? "ERROR hq-f2 gate stays open" : $"hq-f2 gate shut again: {upper.localPosition.y:0.000} / {lower.localPosition.y:0.000}");
                yield return Photo(b, "gerbang-tutup", new Vector3(4f, 4.5f, 12f), 8f, new Vector3(0f, 3.4f, 6f));
            }

            if (WantedPart("tembak")) yield return BuildingHits(b);
        }

        // Barracks F2 (blender-assets/barracks-f2), in place of the Robot Factory F2: parts "model", "pintu" (doors, searchlight, a
        // squad and the biggest robot on their way out), "tembak".
        private IEnumerator BarracksF2Run(RtsInterface ui)
        {
            BuildingScene b = null;
            yield return OpenBuilding(ui, "pabrik_robot_f2", "barracks-f2", scene => b = scene);
            if (b == null) yield break;
            if (WantedPart("model"))
                yield return BuildingModel(b, 9.5f, 4.6f, ("dekat", new Vector3(3f, 3f, 14f), 4.6f, new Vector3(1f, 4.4f, 5f)));
            if (WantedPart("pintu"))
            {
                var (match, model) = (b.Match, b.Model);
                Transform right = b.Part("pintu_kanan"), left = b.Part("pintu_kiri"), lamp = b.Part("lampu");
                float shutRight = right.localPosition.x, shutLeft = left.localPosition.x;
                match.TestSelectIds(b.Id);
                b.Stage.Look(b.Home, 30f, 55f, 180f);
                yield return new WaitForSecondsRealtime(1f);
                yield return ScreenShot(b.Tag + "-menu.png", true);
                // request.unit: another product, e.g. raider_f2.
                string[] products = string.IsNullOrEmpty(request.unit) ? new[] { "robot_infanteri_f2", "robot_penyerbu_f2" } : request.unit.Split(',');
                var old = new HashSet<int>(products.SelectMany(key => match.TestIds(key)));
                Note($"{b.Tag} doors shut at {shutRight:0.000} / {shutLeft:0.000}, queued " + string.Join(" ", products.Select(key => match.TestProduceKey(b.Id, key))));
                float ordered = Time.time, moved = -1f, opened = -1f, low = 0f, high = 0f;
                Vector3 Local(Vector3 world) => Quaternion.Inverse(b.Facing) * (world - b.Centre);   // right, up, front
                foreach (string key in products)
                {
                    int step = 0;
                    float aside = 0f, tallest = 0f;
                    for (float end = Time.realtimeSinceStartup + 75f; Time.realtimeSinceStartup < end && step < 4;)
                    {
                        yield return null;
                        float slide = right.localPosition.x - shutRight, swing = Mathf.DeltaAngle(0f, lamp.localEulerAngles.y);
                        (low, high) = (Mathf.Min(low, swing), Mathf.Max(high, swing));
                        if (moved < 0f && Mathf.Abs(slide) > .01f) moved = Time.time;
                        if (opened < 0f && Mathf.Abs(slide) > 2.715f)
                        {
                            opened = Time.time;
                            Note($"{b.Tag} doors open {opened - moved:0.00} s after they began, {moved - ordered:0.00} s after the order: {right.localPosition.x:0.000} / {left.localPosition.x:0.000}");
                        }
                        int made = match.TestIds(key).FirstOrDefault(id => !old.Contains(id));
                        bool built = made != 0 && match.TestBuild(made) >= 1f;
                        float ahead = made == 0 ? 0f : Local(match.TestPosition(made)).z;
                        if (built)
                        {
                            // The door frame is 5.30 m wide and 5.15 m high, from 3.7 to 5.4 m ahead of the centre.
                            foreach (var at in match.TestTroopers(made).Select(Local))
                                if (at.z > 3.4f && at.z < 5.7f) aside = Mathf.Max(aside, Mathf.Abs(at.x));
                            if (match.TestTroopers(made).Length == 0)
                                foreach (var r in match.TestModel(made).GetComponentsInChildren<MeshRenderer>())
                                {
                                    var (at, half) = (Local(r.bounds.center), Quaternion.Inverse(b.Facing) * r.bounds.extents);
                                    if (at.z + Mathf.Abs(half.z) < 3.7f || at.z - Mathf.Abs(half.z) > 5.4f) continue;
                                    (aside, tallest) = (Mathf.Max(aside, Mathf.Abs(at.x) + Mathf.Abs(half.x)), Mathf.Max(tallest, at.y + half.y));
                                }
                        }
                        bool due = step switch
                        {
                            0 => Mathf.Abs(slide) > 1.3f,
                            1 => made != 0 && match.TestBuild(made) > .55f,
                            2 => built && ahead > 4.4f,
                            _ => built && ahead > 9f,
                        };
                        if (!due) continue;
                        string name = new[] { "buka", "bangun", "gerbang", "keluar" }[step++];
                        if (name == "buka" && key != products[0]) continue;
                        Note($"{b.Tag} {key} {name}: doors {slide:0.00} m aside, light {swing:0} deg, built {(made == 0 ? 0f : match.TestBuild(made)):0.00}, {ahead:0.0} m ahead");
                        string shot = (key == "robot_infanteri_f2" ? "regu-" : key == "robot_penyerbu_f2" ? "robot-" : key + "-") + name;
                        if (name == "bangun") yield return Photo(b, shot, new Vector3(1.2f, 2f, 12f), 4.2f, new Vector3(0f, 2.4f, 1f));
                        else yield return Photo(b, shot, new Vector3(step % 2 == 0 ? -4f : 4f, 4.5f, 12f), 7f, new Vector3(0f, 3f, name == "keluar" ? 9f : 5f));
                        if (name != "keluar") continue;
                        match.SetPaused(true);
                        b.Stage.Look(b.Home, 26f, 55f, 200f);   // as a player sees it
                        yield return new WaitForSecondsRealtime(.4f);
                        yield return Capture(b.View, $"{b.Tag}-{shot}-rts.png");
                        b.Resume();
                    }
                    if (step < 4) Note($"ERROR {b.Tag} {key} stage {step}");
                    Note($"{b.Tag} {key} in the gate: at most {aside:0.00} m from the middle (frame 2.65 m), top {tallest:0.00} m (frame 5.15 m)");
                    if (aside > 2.6f || tallest > 5.1f) Note($"ERROR {b.Tag} {key} touches the door frame");
                }
                // Shut again once the last one has left: seven idle seconds, then two for the doors.
                float shut = -1f;
                for (float end = Time.realtimeSinceStartup + 40f; Time.realtimeSinceStartup < end && shut < 0f;)
                {
                    yield return null;
                    if (Mathf.Abs(right.localPosition.x - shutRight) < .002f && Mathf.Abs(Mathf.DeltaAngle(0f, lamp.localEulerAngles.y)) < .1f) shut = Time.time;
                }
                Note(shut < 0f ? $"ERROR {b.Tag} doors stay open or the light does not come back" : $"{b.Tag} shut again: {right.localPosition.x:0.000} / {left.localPosition.x:0.000}; "
                    + $"the light swept from {low:0} to {high:0} deg (Blender demo +-50)");
                yield return Photo(b, "tutup", new Vector3(4f, 4.5f, 12f), 7f, new Vector3(0f, 3f, 5f));
            }
            if (WantedPart("tembak")) yield return BuildingHits(b);
        }

        // Metres from a point to the nearest triangle of a model.
        private static float SurfaceDistance(Transform model, Vector3 point)
        {
            float best = float.MaxValue;
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>())
            {
                if (!filter.TryGetComponent(out MeshRenderer renderer) || !renderer.enabled || renderer.bounds.SqrDistance(point) > best) continue;
                var p = filter.transform.InverseTransformPoint(point);
                Vector3[] vertices = filter.sharedMesh.vertices;
                int[] corners = filter.sharedMesh.triangles;
                for (int i = 0; i < corners.Length; i += 3)
                {
                    Vector3 a = vertices[corners[i]], b = vertices[corners[i + 1]], c = vertices[corners[i + 2]];
                    var normal = Vector3.Cross(b - a, c - a);
                    if (normal.sqrMagnitude < 1e-12f) continue;
                    // Straight above or below the triangle, else the nearest of its three edges.
                    bool inside = Vector3.Dot(Vector3.Cross(b - a, p - a), normal) >= 0f && Vector3.Dot(Vector3.Cross(c - b, p - b), normal) >= 0f
                        && Vector3.Dot(Vector3.Cross(a - c, p - c), normal) >= 0f;
                    float Edge(Vector3 from, Vector3 to) =>
                        (from + (to - from) * Mathf.Clamp01(Vector3.Dot(p - from, to - from) / Mathf.Max(1e-9f, (to - from).sqrMagnitude)) - p).sqrMagnitude;
                    best = Mathf.Min(best, inside ? Mathf.Pow(Vector3.Dot(p - a, normal.normalized), 2f) : Mathf.Min(Edge(a, b), Mathf.Min(Edge(b, c), Edge(c, a))));
                }
            }
            return Mathf.Sqrt(best);
        }

        // Vehicle Factory F2 (blender-assets/pabrik-kendaraan-f2-baru): parts "model", "blok" (the halves, the lasers and their fans,
        // the smallest and the biggest vehicle on their way out), "laser" (where the fans end on vehicles of different shapes),
        // "tembak" (closed block), "tembakbuka" (hits while it works).
        private IEnumerator VehicleFactoryF2Run(RtsInterface ui)
        {
            BuildingScene b = null;
            yield return OpenBuilding(ui, "pabrik_kendaraan_f2", "vehicle-f2", scene => b = scene);
            if (b == null) yield break;
            if (WantedPart("model"))
                yield return BuildingModel(b, 10.5f, 4.2f, ("dekat", new Vector3(-3f, 3f, 14f), 4.8f, new Vector3(-.6f, 5.4f, 6.6f)));
            if (WantedPart("blok"))
            {
                var (match, model) = (b.Match, b.Model);
                Transform right = b.Part("belah_kanan"), left = b.Part("belah_kiri");
                Transform[] lasers = { b.Part("nano"), b.Part("nano2") };
                Vector3 Local(Vector3 world) => Quaternion.Inverse(b.Facing) * (world - b.Centre);   // right, up, front
                float shutRight = right.localPosition.x, shutLeft = left.localPosition.x;
                match.TestSelectIds(b.Id);
                b.Stage.Look(b.Home, 30f, 55f, 180f);
                yield return new WaitForSecondsRealtime(1f);
                yield return ScreenShot(b.Tag + "-menu.png", true);
                string[] products = { "pengintai_f2", "medium_artileri_f2" };
                var old = new HashSet<int>(products.SelectMany(key => match.TestIds(key)));
                Note($"{b.Tag} halves shut at {shutRight:0.000} / {shutLeft:0.000}, queued " + string.Join(" ", products.Select(key => match.TestProduceKey(b.Id, key))));
                float ordered = Time.time, moved = -1f, opened = -1f;
                foreach (string key in products)
                {
                    int step = 0, fans = 0, measured = 0;
                    float aside = 0f, back = 0f, low = 0f, high = 0f, apart = 0f, off = 0f, farthest = 0f;
                    for (float end = Time.realtimeSinceStartup + 75f; Time.realtimeSinceStartup < end && step < 4;)
                    {
                        yield return null;
                        float slide = right.localPosition.x - shutRight;
                        if (moved < 0f && Mathf.Abs(slide) > .01f) moved = Time.time;
                        if (opened < 0f && Mathf.Abs(slide) > 3.745f)
                        {
                            opened = Time.time;
                            Note($"{b.Tag} open {opened - moved:0.00} s after the halves began, {moved - ordered:0.00} s after the order: {right.localPosition.x:0.000} / {left.localPosition.x:0.000}");
                        }
                        int made = match.TestIds(key).FirstOrDefault(id => !old.Contains(id));
                        float build = made == 0 ? 0f : match.TestBuild(made), ahead = made == 0 ? 0f : Local(match.TestPosition(made)).z;
                        bool built = build >= 1f;
                        if (made != 0 && ahead < 7.5f)
                            foreach (var r in match.TestModel(made).GetComponentsInChildren<MeshRenderer>())
                            {
                                var (at, half) = (Local(r.bounds.center), Quaternion.Inverse(b.Facing) * r.bounds.extents);
                                if (at.z - Mathf.Abs(half.z) > 6.6f) continue;
                                (aside, back) = (Mathf.Max(aside, Mathf.Abs(at.x) + Mathf.Abs(half.x)), Mathf.Min(back, at.z - Mathf.Abs(half.z)));
                            }
                        if (made != 0 && !built)
                        {
                            Vector3 one = Local(lasers[0].position), two = Local(lasers[1].position);
                            (low, high, apart) = (Mathf.Min(low, one.z - .4f), Mathf.Max(high, one.z - .4f), Mathf.Max(apart, Mathf.Abs(one.z + two.z - .8f)));
                            var ends = match.TestLaserEnds(b.Id);
                            // Each fan ends on the vehicle: how far from its nearest triangle, twenty frames apart.
                            if (ends is { Length: 2 } && build > .05f && fans++ % 20 == 0)
                                foreach (var tip in ends)
                                {
                                    float away = SurfaceDistance(match.TestModel(made), tip);
                                    (off, farthest, measured) = (off + away, Mathf.Max(farthest, away), measured + 1);
                                }
                        }
                        bool due = step switch
                        {
                            0 => Mathf.Abs(slide) > 1.9f,
                            1 => build > .55f,
                            2 => built && ahead > 5f,
                            _ => built && ahead > 13f,
                        };
                        if (!due) continue;
                        string name = new[] { "buka", "rakit", "gerbang", "keluar" }[step++];
                        if (name == "buka" && key != products[0]) continue;
                        Note($"{b.Tag} {key} {name}: halves {slide:0.00} m aside, built {build:0.00}, {ahead:0.0} m ahead");
                        string shot = (key == products[0] ? "kecil-" : "besar-") + name;
                        if (name == "rakit") yield return Photo(b, shot, new Vector3(-3.5f, 7f, 11f), 7.5f, new Vector3(0f, 3f, 1.5f));
                        else yield return Photo(b, shot, new Vector3(step % 2 == 0 ? -4f : 4f, 5.5f, 12f), 9f, new Vector3(0f, 3.4f, name == "keluar" ? 9f : 4f));
                        if (name is not ("rakit" or "keluar")) continue;
                        match.SetPaused(true);
                        b.Stage.Look(b.Home, 26f, 55f, 200f);   // as a player sees it
                        yield return new WaitForSecondsRealtime(.4f);
                        yield return Capture(b.View, $"{b.Tag}-{shot}-rts.png");
                        b.Resume();
                    }
                    if (step < 4) Note($"ERROR {b.Tag} {key} stage {step}");
                    Note($"{b.Tag} {key} between the halves: at most {aside:0.00} m from the middle (gap 3.21 m), rear {back:0.00} m (engine block -5.80 m); "
                        + $"right laser {low:0.00} to {high:0.00} m along its rail, left one mirrored within {apart:0.000} m; {fans} frames with two fans, their ends {off / Mathf.Max(1, measured):0.00} m from the surface, at most {farthest:0.00} m");
                    if (aside > 3.2f || back < -5.8f || fans == 0 || off > measured * .2f || high - low < 1.5f) Note($"ERROR {b.Tag} {key} touches the block or the lasers miss it");
                }
                // Shut again once the last one has left: seven idle seconds, then two for the halves.
                float shut = -1f;
                for (float end = Time.realtimeSinceStartup + 40f; Time.realtimeSinceStartup < end && shut < 0f;)
                {
                    yield return null;
                    if (Mathf.Abs(right.localPosition.x - shutRight) < .002f && Mathf.Abs(Local(lasers[0].position).z - .4f) < .01f) shut = Time.time;
                }
                Note(shut < 0f ? $"ERROR {b.Tag} the halves stay apart or the lasers do not come back" : $"{b.Tag} shut again: {right.localPosition.x:0.000} / {left.localPosition.x:0.000}");
                yield return Photo(b, "tutup", new Vector3(4f, 5.5f, 12f), 9f, new Vector3(0f, 3.4f, 3f));
            }
            if (WantedPart("laser"))
            {
                string[] shapes = { "medium_artileri_f2", "medium_tank_destroyer_f2", "tank_insinyur_f2" };
                var old = new HashSet<int>(shapes.SelectMany(key => b.Match.TestIds(key)));
                foreach (string key in shapes) b.Match.TestProduceKey(b.Id, key);
                foreach (string key in shapes)
                {
                    float[] steps = { .12f, .3f, .5f, .7f, .92f };
                    int taken = 0;
                    for (float end = Time.realtimeSinceStartup + 60f; Time.realtimeSinceStartup < end && taken < steps.Length;)
                    {
                        yield return null;
                        int made = b.Match.TestIds(key).FirstOrDefault(id => !old.Contains(id));
                        if (made == 0 || b.Match.TestBuild(made) < steps[taken]) continue;
                        // From above the front, so both lasers are in sight between the halves.
                        yield return Photo(b, $"laser-{key.Replace('_', '-')}-{++taken}", new Vector3(0f, 9f, 8f), 4.6f, new Vector3(0f, 2.6f, .6f));
                    }
                    if (taken < steps.Length) Note($"ERROR {b.Tag} {key} {taken} pictures of the lasers");
                }
            }
            if (WantedPart("tembakbuka"))
            {
                Note($"{b.Tag} works while it is hit: {b.Match.TestProduceKey(b.Id, "medium_artileri_f2")}");
                yield return new WaitForSecondsRealtime(4f);
            }
            if (WantedPart("tembak") || WantedPart("tembakbuka")) yield return BuildingHits(b, WantedPart("tembakbuka") ? "tembakbuka" : "tembak");
        }
    }
}
#endif
