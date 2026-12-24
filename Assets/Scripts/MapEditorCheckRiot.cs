#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>Editor check of the Riot Robot F2 "370": walk and aiming pose against its Blender demo, machine gun, way out of the factory.</summary>
    internal sealed partial class MapEditorCheck
    {
        // Poses read straight from the Blender demo (blender-assets/riot-robot-370/cek/benar.py), 9 numbers per sample: position,
        // forward and up in Unity model space. Not made by the exporter of the walk clip, so a mistake there shows up here.
        [Serializable] private sealed class DemoPiece
        {
            public string name;
            public float[] v;
            private Vector3 Read(int i) => new(v[i], v[i + 1], v[i + 2]);
            internal Vector3 At(int sample) => Read(9 * sample);
            internal Quaternion Turn(int sample) => Quaternion.LookRotation(Read(9 * sample + 3), Read(9 * sample + 6));
        }
        [Serializable] private sealed class DemoPoses { public float stride; public int count; public DemoPiece[] walk, still, aim; }

        private static float EventNumber(string value) => float.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

        // map: runs only these parts, e.g. "model" or "jalan,tembak" (model, jalan, tembak, perang, pabrik, mati; only by name: banding).
        private IEnumerator RiotRobotF2Run(RtsInterface ui)
        {
            const string key = "robot_riot_f2", tag = "riot-f2";
            if (!ui.isActiveAndEnabled) throw new InvalidOperationException("Riot Robot F2 test needs the menu: name its stage in Start().");
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 300 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded) throw new InvalidOperationException("Riot Robot F2 test could not load: " + match?.LoadError);
            var stage = new Stage(match);
            yield return new WaitForSecondsRealtime(2f);   // the match start sets Suspended itself
            GalanganPathTest.TestLockCamera = true;
            stage.World.Suspended = true;
            var view = stage.World.View;
            bool Wanted(string name) => string.IsNullOrEmpty(request.map) || request.map.Split(',').Contains(name);
            // The flattest ground near the start that no tower or building reaches.
            var all = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
            match.TestUnits(all);
            Note("RIOF2 map: " + string.Join(", ", all.Select(u => $"{u.Key} {u.Team} ({u.Position.x:0}, {u.Position.z:0})")));
            var home = Vector3.zero;
            float flattest = float.MaxValue;
            for (float x = -430f; x < -150f; x += 6f)
                for (float z = -330f; z < 60f; z += 6f)
                {
                    var at = new Vector3(x, 0f, z);
                    float near = all.Min(u => Vector2.Distance(new Vector2(u.Position.x, u.Position.z), new Vector2(x, z)));
                    if (near < 75f || near > 130f) continue;
                    float low = float.MaxValue, high = float.MinValue;
                    for (int i = 0; i < 16; i++)
                    {
                        float h = stage.World.SurfaceHeight(at + Quaternion.Euler(0f, 45f * i, 0f) * Vector3.forward * (i < 8 ? 26f : 12f));
                        (low, high) = (Mathf.Min(low, h), Mathf.Max(high, h));
                    }
                    if (high - low < flattest) (flattest, home) = (high - low, at);
                }
            Note($"RIOF2 field ({home.x:0}, {home.z:0}), {flattest:0.00} m between its lowest and highest point");
            stage.Look(home, 60f, 60f, 0f);
            yield return new WaitForSecondsRealtime(1f);
            yield return Capture(view, tag + "-lapangan.png");
            stage.Look(home, 40f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            stage.Spawn(key, 0, home);
            for (float end = Time.realtimeSinceStartup + 5f; Time.realtimeSinceStartup < end && match.TestIds(key).Length == 0;) yield return null;
            yield return new WaitForSecondsRealtime(1.2f);
            var ids = match.TestIds(key);
            if (ids.Length != 1) { Note($"ERROR RIOF2 spawned {ids.Length}"); yield break; }
            int robot = ids[0];
            var model = match.TestModel(robot);
            Transform Part(string name) => model.GetComponentsInChildren<Transform>(true).First(t => t.name == name);
            Transform torso = Part("badan"), arm = Part("lengan_kanan"), barrel = Part("laras"), muzzle = Part("moncong"), shieldArm = Part("lengan_kiri"), shield = Part("perisai");
            var truth = JsonUtility.FromJson<DemoPoses>(File.ReadAllText(Path.Combine(Folder, "riot-370-demo.json")));

            void Resume() { match.SetPaused(false); stage.World.Suspended = true; }   // otherwise the match moves the camera again
            // Legs stand still while the camera is held (Suspended): whatever walks is watched with the game's own camera.
            void Live(Vector3 at, float scale) { stage.World.Suspended = false; match.TestFocus(at); stage.World.TestScale(scale); }
            // A picture of the robot alone at its present place; the game stands still meanwhile.
            IEnumerator Photo(string name, float distance, float pitch, float yaw, float up = 1.7f, float ahead = 0f)
            {
                match.SetPaused(true);
                Pose(view, stage.World.SurfaceHeight, model.position + model.forward * ahead, distance, pitch, yaw);
                view.transform.position += Vector3.up * up;
                yield return new WaitForSecondsRealtime(.25f);
                yield return Capture(view, $"{tag}-{name}.png");
                Resume();
            }
            string Worst(DemoPiece[] poses, int sample, Transform on, Func<string, Transform> part, out float metres, out float degrees)
            {
                string at = "", turn = "";
                metres = degrees = 0f;
                foreach (var piece in poses)
                {
                    var t = part(piece.name);
                    float off = Vector3.Distance(on.InverseTransformPoint(t.position), piece.At(sample));
                    float bent = Quaternion.Angle(Quaternion.Inverse(on.rotation) * t.rotation, piece.Turn(sample));
                    if (off > metres) (metres, at) = (off, piece.name);
                    if (bent > degrees) (degrees, turn) = (bent, piece.name);
                }
                return $"{metres * 1000f:0.0} mm ({at}), {degrees:0.00} deg ({turn})";
            }

            // ----- Model, textures, resting pose, walk on flat ground -----
            if (Wanted("model"))
            {
                int Triangles(bool all) => model.GetComponentsInChildren<MeshFilter>(all).Sum(f => f.sharedMesh == null ? 0 : f.sharedMesh.triangles.Length / 3);
                var material = model.GetComponentInChildren<MeshRenderer>().sharedMaterial;
                var textures = new[] { "_BaseMap", "_Mask" }.Select(n => (Texture2D)material.GetTexture(n)).ToArray();
                Note($"RIOF2 triangles shown {Triangles(false)} (file {Triangles(true)}), scale {model.lossyScale.x:0.000}, pbr {material.GetFloat("_Pbr")}, textures "
                    + string.Join(", ", textures.Select(t => $"{t.width} {t.format} mips {t.mipmapCount} streamed {t.streamingMipmaps}")));
                Note($"RIOF2 standing on the slope against the demo: {Worst(truth.still, 0, model, Part, out _, out _)}; {match.TestGaitInfo()}");
                float yaw0 = model.eulerAngles.y;
                foreach (var (name, distance, pitch, yaw) in new[] { ("depan", 2.6f, 14f, 205f), ("senapan", 2.6f, 8f, 270f), ("perisai", 2.6f, 8f, 90f), ("belakang", 2.6f, 24f, 335f), ("rts", 32f, 55f, 180f) })
                    yield return Photo("model-" + name, distance, pitch, yaw0 + yaw);

                Note($"RIOF2 called {match.SandboxCatalog().First(entry => entry.Key == key)}");
                foreach (float scale in new[] { 60f, 130f })   // far enough for its icon
                {
                    match.TestFocus(home);
                    stage.World.TestScale(scale);
                    yield return new WaitForSecondsRealtime(.6f);
                    yield return ScreenShot($"{tag}-ikon{scale:0}.png", true);
                }
                // The same model on a flat floor high above the map, moved by hand in the demo's steps: every piece, every sample.
                var bench = Instantiate(model.gameObject);
                DestroyImmediate(bench.GetComponent<RobotGait>());
                var root = bench.transform;
                float floor = model.position.y + 60f;
                root.SetPositionAndRotation(new Vector3(home.x, floor, home.z), Quaternion.Euler(0f, 30f, 0f));
                var parts = truth.still.ToDictionary(p => p.name, p => bench.GetComponentsInChildren<Transform>(true).First(t => t.name == p.name));
                foreach (var piece in truth.still) parts[piece.name].SetLocalPositionAndRotation(piece.At(0), Quaternion.identity);
                var live = new HashSet<string>();
                var gait = bench.AddComponent<RobotGait>();
                bool fits = gait.Configure(parts, 3f, _ => floor, t => live.Contains(t.name), true)
                    && gait.UseClip(Resources.Load<TextAsset>("Faction2/Gaits/robot-riot-f2").text);
                Note($"RIOF2 bench: clip fits {fits}");
                void Step(int samples)
                {
                    root.position += root.forward * (truth.stride / truth.count * samples);
                    gait.Present(1f / 60f);
                }
                if (fits)
                {
                    Step(0);
                    Note($"RIOF2 bench standing: {Worst(truth.still, 0, root, n => parts[n], out _, out _)}");
                    int Nearest()
                    {
                        int best = 0;
                        float least = float.MaxValue;
                        for (int i = 0; i < truth.count; i++)
                        {
                            Worst(truth.walk, i, root, n => parts[n], out float metres, out float degrees);
                            if (metres + degrees * .01f < least) (least, best) = (metres + degrees * .01f, i);
                        }
                        return best;
                    }
                    for (int i = 0; i < 2 * truth.count; i++) Step(1);
                    int phase = Nearest(), misses = 0;
                    float far = 0f, bent = 0f;
                    string worst = "";
                    for (int i = 0; i < truth.count; i++)
                    {
                        string here = Worst(truth.walk, (phase + i) % truth.count, root, n => parts[n], out float metres, out float degrees);
                        if (metres > far || degrees > bent) worst = $"sample {(phase + i) % truth.count}: {here}";
                        far = Mathf.Max(far, metres);
                        bent = Mathf.Max(bent, degrees);
                        if (Nearest() != (phase + i) % truth.count) misses++;
                        Step(1);
                    }
                    Note($"RIOF2 bench walk against the demo, {truth.count} samples of {truth.walk.Length} pieces: at most {far * 1000f:0.0} mm and {bent:0.00} deg ({worst}), order wrong {misses}");
                    if (far > .004f || bent > .5f || misses > 0) Note("ERROR RIOF2 the walk differs from the demo");
                    // Aiming while it walks: Recoil gives torso, arms and barrel a direction; the barrel must keep it.
                    foreach (var piece in truth.aim)
                        if (piece.name is "badan" or "lengan_kanan" or "laras" or "moncong" or "lengan_kiri" or "perisai") live.Add(piece.name);
                    void Aim() { foreach (var piece in truth.aim) if (live.Contains(piece.name)) parts[piece.name].SetLocalPositionAndRotation(piece.At(0), piece.Turn(0)); }
                    var want = truth.aim.First(p => p.name == "laras").Turn(0) * Vector3.forward;
                    float swing = 0f, reach = 0f, nod = 0f;
                    var seat = truth.aim.First(p => p.name == "laras").At(0);
                    for (int i = 0; i < truth.count; i++)
                    {
                        Aim();
                        Step(1);
                        swing = Mathf.Max(swing, Vector3.Angle(want, parts["laras"].localRotation * Vector3.forward));
                        nod = Mathf.Max(nod, Quaternion.Angle(truth.aim.First(p => p.name == "badan").Turn(0), parts["badan"].localRotation));
                        reach = Mathf.Max(reach, Vector3.Distance(seat, parts["laras"].localPosition));
                    }
                    Note($"RIOF2 bench walking and aiming: barrel turns {swing:0.00} deg away, torso sways {nod:0.0} deg, barrel moves {reach * 100f:0.0} cm with the body");
                    if (swing > .3f) Note("ERROR RIOF2 the barrel sways while aiming");
                    for (int i = 0; i < 60; i++) { Aim(); Step(0); }
                    Note($"RIOF2 bench standing and aiming against the demo: {Worst(truth.aim, 0, root, n => parts[n], out _, out _)}");
                }
                Destroy(bench);
            }

            // ----- Live walk -----
            // Speed and heading of the drawn model per frame, feet that slide while they carry the robot.
            float mean = 0f, slip = 0f, slipTime = 0f;
            var pace = new List<float>();
            string Pace()
            {
                var sorted = pace.OrderBy(v => v).ToList();
                return $"{mean:0.00} m/s ({pace.Count} frames, 5% below {sorted[sorted.Count / 20]:0.00}, 5% above {sorted[sorted.Count * 19 / 20]:0.00}, {pace.Count(v => v < .3f * mean)} nearly still)";
            }
            IEnumerator Watch(Transform model, float seconds)
            {
                (slip, slipTime) = (0f, 0f);
                pace.Clear();
                var feet = model.GetComponentsInChildren<Transform>(true).Where(t => t.name is "telapak_kanan" or "telapak_kiri").ToArray();
                var was = feet.Select(t => t.position).ToArray();
                var before = model.position;
                Vector3 first = before;
                float began = Time.time;
                yield return null;
                while (Time.time < began + seconds)
                {
                    var moved = model.position - before;
                    moved.y = 0f;
                    before = model.position;
                    pace.Add(moved.magnitude / Time.deltaTime);
                    for (int i = 0; i < feet.Length; i++)
                    {
                        var at = feet[i].position;
                        bool carries = Mathf.Max(at.y - stage.World.SurfaceHeight(at), was[i].y - stage.World.SurfaceHeight(was[i])) < .3015f * model.lossyScale.y;
                        var slid = at - was[i];
                        slid.y = 0f;
                        if (carries) { slip += slid.magnitude; slipTime += Time.deltaTime; }
                        was[i] = at;
                    }
                    yield return null;
                }
                var way = model.position - first;
                way.y = 0f;
                mean = way.magnitude / (Time.time - began);
            }
            if (Wanted("jalan"))
            {
                var start = model.position;
                match.TestMove(start - model.forward * 30f, new[] { robot });   // about turn first
                Live(start - model.forward * 15f, 30f);   // a robot out of view does not walk either
                yield return new WaitForSecondsRealtime(4f);
                yield return Watch(model, 2.5f);
                Note($"RIOF2 walks {Pace()}; planted foot slides {(slipTime > 0f ? slip / slipTime * 100f : 0f):0.0} cm/s; {match.TestGaitInfo()}");
                if (Mathf.Abs(mean - 3f) > .15f) Note("ERROR RIOF2 walking speed");
                for (int i = 0; i < 4; i++)
                {
                    yield return Photo($"jalan{i + 1}", 2.6f, 8f, model.eulerAngles.y + (i < 2 ? 270f : 215f));
                    stage.World.Suspended = false;
                    yield return new WaitForSecondsRealtime(.2f);
                }
                yield return new WaitForSecondsRealtime(4f);
            }
            if (request.map.Split(',').Contains("banding"))
            {
                // The same measurement on a robot that was in the game before.
                const string known = "robot_penyerbu_f2";
                var beside = home + new Vector3(0f, 0f, -14f);
                stage.Look(beside, 40f, 50f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                stage.Spawn(known, 0, beside);
                yield return new WaitForSecondsRealtime(2f);
                var others = match.TestIds(known);
                if (others.Length > 0)
                {
                    var other = match.TestModel(others[0]);
                    match.TestMove(other.position + other.forward * 30f, others);
                    yield return new WaitForSecondsRealtime(3f);
                    yield return Watch(other, 2.5f);
                    Note($"RIOF2 for comparison {known} walks {Pace()}");
                }
            }

            // ----- Machine gun: an unarmed factory 22 m away and 130 degrees off the body -----
            if (Wanted("tembak"))
            {
                var at = model.position;
                var enemyAt = at + Quaternion.Euler(0f, 130f, 0f) * model.forward * 22f;
                stage.Look((at + enemyAt) * .5f, 40f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                float heading = model.eulerAngles.y, rest = Vector3.Distance(barrel.position, arm.position);
                var frames = new List<int>();
                float flash = 0f, off = 0f, offSum = 0f, kick = 0f;
                match.TestCombatEvent = p =>
                {
                    if (p[2] != "v2_muzzle" || int.Parse(p[10]) != robot) return;
                    frames.Add(int.Parse(p[11]));
                    var from = new Vector3(EventNumber(p[3]) / 8f - stage.World.HalfWidth, muzzle.position.y, EventNumber(p[5]) / 8f - stage.World.HalfDepth);
                    flash = Mathf.Max(flash, Vector3.Distance(from, muzzle.position));
                    float miss = Vector3.Angle(new Vector3(EventNumber(p[6]), EventNumber(p[7]), EventNumber(p[8])), barrel.rotation * Vector3.forward);
                    off = Mathf.Max(off, miss);
                    offSum += miss;
                };
                stage.Spawn("pabrik_kendaraan", 1, enemyAt);
                float begun = Time.realtimeSinceStartup;
                int photos = 0, waitFor = 5;
                float shieldUp = 0f, plateUp = 0f;
                for (float end = begun + 14f; Time.realtimeSinceStartup < end && model != null;)
                {
                    kick = Mathf.Max(kick, Mathf.Abs(rest - Vector3.Distance(barrel.position, arm.position)));
                    shieldUp = Mathf.Max(shieldUp, Quaternion.Angle(torso.rotation, shieldArm.rotation));
                    plateUp = Mathf.Max(plateUp, Quaternion.Angle(shieldArm.rotation, shield.rotation));
                    if (photos < 4 && frames.Count >= waitFor)
                    {
                        float gunYaw = barrel.eulerAngles.y;
                        photos++;
                        // Not paused: the flash of a machine gun lives two frames.
                        var (name, distance, pitch, yaw) = photos switch { 1 => ("samping", 3.4f, 14f, gunYaw + 262f), 2 => ("depan", 3.4f, 16f, gunYaw + 215f), 3 => ("rts", 32f, 55f, 0f), _ => ("dekat-rts", 11f, 52f, 0f) };
                        Pose(view, stage.World.SurfaceHeight, model.position, distance, pitch, yaw);
                        view.transform.position += Vector3.up * 1.6f;
                        int seen = frames.Count;
                        while (frames.Count < seen + 3 && Time.realtimeSinceStartup < end) yield return null;
                        for (int i = 0; i < 2; i++) yield return Capture(view, $"{tag}-tembak-{name}{i + 1}.png");
                        waitFor = frames.Count + 9;
                    }
                    yield return null;
                }
                stage.Look(model.position, 16f, 52f, 0f);
                StartMix();
                yield return new WaitForSecondsRealtime(5.4f);
                SaveMix("riot-f2");
                Note($"RIOF2 sound of its gun {SoundBank.Weapon("rts_robot_riot_f2")?.fire ?? "ERROR none"}, of the unit {SoundBank.Unit(key) != null}");
                int bursts = 1;
                for (int i = 1; i < frames.Count; i++) if (frames[i] - frames[i - 1] > 10) bursts++;
                Note($"RIOF2 body turned {Mathf.Abs(Mathf.DeltaAngle(heading, model.eulerAngles.y)):0} deg, torso {Mathf.DeltaAngle(model.eulerAngles.y, torso.eulerAngles.y):0} deg; "
                    + $"{frames.Count} rounds in {bursts} bursts over {(frames.Count > 1 ? (frames[^1] - frames[0]) / 30f : 0f):0.0} s; rounds leave {(frames.Count > 0 ? offSum / frames.Count : 0f):0.0} deg (max {off:0.0}) from the drawn barrel, "
                    + $"start at most {flash * 100f:0} cm from its muzzle; kick {kick * 100f:0.0} cm, shield arm {shieldUp:0.0} deg, shield {plateUp:0.0} deg");
                if (frames.Count == 0) Note("ERROR RIOF2 never fired");
                Note($"RIOF2 upper body against the demo's aiming pose: shield arm at {Quaternion.Inverse(torso.rotation) * (shieldArm.position - torso.position):F3} m, "
                    + $"shield at {Quaternion.Inverse(torso.rotation) * (shield.position - torso.position):F3} m; demo {Held(truth, "lengan_kiri"):F3}, {Held(truth, "perisai"):F3}");
                // Firing on the move: along the target, so the torso has to follow it.
                (flash, off, offSum) = (0f, 0f, 0f);
                frames.Clear();
                var side = Vector3.Cross(Vector3.up, (enemyAt - at).normalized);
                match.TestMove(at + side * 16f, new[] { robot });
                Live(at + side * 8f, 26f);
                yield return new WaitForSecondsRealtime(2.2f);
                yield return Watch(model, 2.5f);
                Note($"RIOF2 walks and fires: {Pace()}; {frames.Count} rounds, {(frames.Count > 0 ? offSum / frames.Count : 0f):0.0} deg (max {off:0.0}) from the drawn barrel, "
                    + $"start at most {flash * 100f:0} cm from its muzzle; planted foot slides {(slipTime > 0f ? slip / slipTime * 100f : 0f):0.0} cm/s");
                for (int i = 0; i < 3; i++)
                {
                    int seen = frames.Count;
                    for (float end = Time.realtimeSinceStartup + 3f; frames.Count < seen + 3 && Time.realtimeSinceStartup < end;) yield return null;
                    match.SetPaused(true);
                    Pose(view, stage.World.SurfaceHeight, model.position, 3.2f, 14f, i == 2 ? model.eulerAngles.y + 205f : barrel.eulerAngles.y + 262f);
                    view.transform.position += Vector3.up * 1.6f;
                    yield return Capture(view, $"{tag}-tembak-jalan{i + 1}.png");
                    match.SetPaused(false);
                    yield return new WaitForSecondsRealtime(.25f);
                }
                stage.World.Suspended = true;
                match.TestCombatEvent = null;
                match.SandboxClear(1);
                yield return new WaitForSecondsRealtime(4f);
                yield return Photo("selesai", 2.6f, 12f, model.eulerAngles.y + 205f);
                Note($"RIOF2 at rest again: torso {Mathf.DeltaAngle(model.eulerAngles.y, torso.eulerAngles.y):0.0} deg, shield arm {Quaternion.Angle(torso.rotation, shieldArm.rotation):0.0} deg");
            }

            // ----- Against infantry, and the other team's colour -----
            if (Wanted("perang"))
            {
                var at = model.position;
                Live(at + Vector3.forward * 11f, 24f);
                yield return new WaitForSecondsRealtime(.5f);
                stage.Spawn("robot_infanteri", 1, at + Vector3.forward * 24f + Vector3.right * 4f);
                float begun = Time.realtimeSinceStartup, first = 0f;
                int photos = 0, rounds = 0, wait = 3;
                match.TestCombatEvent = p =>
                {
                    if (p[2] != "v2_muzzle" || int.Parse(p[10]) != robot) return;
                    if (rounds++ == 0) first = Time.realtimeSinceStartup - begun;
                };
                while (Time.realtimeSinceStartup < begun + 32f && model != null)
                {
                    if (photos < 6 && rounds >= wait) { yield return Capture(view, $"{tag}-perang{++photos}.png"); wait = rounds + 20; }
                    if (rounds > 0 && match.TestIdsAnyTeam("robot_infanteri") == 0) break;
                    yield return null;
                }
                match.TestCombatEvent = null;
                Note($"RIOF2 against one rifle squad: first round after {first:0.0} s, {rounds} rounds; squad gone {match.TestIdsAnyTeam("robot_infanteri") == 0} after {Time.realtimeSinceStartup - begun:0.0} s, robot alive {match.TestIds(key).Contains(robot)}");
                match.SandboxClear(0);
                match.SandboxClear(1);
                yield return new WaitForSecondsRealtime(1f);
                stage.Look(home, 40f, 50f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                stage.Spawn("robot_insinyur", 0, home + Vector3.back * 24f);   // sees it for us
                yield return new WaitForSecondsRealtime(1f);
                stage.Spawn(key, 1, home);
                yield return new WaitForSecondsRealtime(.7f);
                var list = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
                match.TestUnits(list);
                var other = list.FirstOrDefault(u => u.Key == key && u.Team == 1);
                if (other.Key == null) Note("ERROR RIOF2 no robot of the other team");
                else
                    foreach (var (name, distance, pitch, yaw) in new[] { ("dekat", 2.6f, 20f, 25f), ("rts", 32f, 55f, 0f) })
                    {
                        match.SetPaused(true);
                        Pose(view, stage.World.SurfaceHeight, other.Position, distance, pitch, yaw);
                        view.transform.position += Vector3.up * 1.7f;
                        yield return new WaitForSecondsRealtime(.25f);
                        yield return Capture(view, $"{tag}-lawan-{name}.png");
                        Resume();
                    }
                match.SandboxClear(1);
                yield return new WaitForSecondsRealtime(1f);
            }

            // ----- Its end, step by step -----
            if (Wanted("mati"))
            {
                match.SandboxClear(0);
                yield return new WaitForSecondsRealtime(1f);
                stage.World.Suspended = true;
                yield return Fall(stage, tag, home, 9f, new[] { (key, 0f) });
                match.TestCombatEvent = null;
            }

            // ----- Out of the factory -----
            if (!Wanted("pabrik")) yield break;
            stage.World.Suspended = true;
            var plantAt = home;
            match.SandboxClear(0);
            yield return new WaitForSecondsRealtime(1f);
            stage.Look(plantAt, 40f, 55f, 0f);
            yield return new WaitForSecondsRealtime(.5f);
            stage.Spawn("pabrik_robot_f2", 0, plantAt);
            yield return new WaitForSecondsRealtime(1.5f);
            var plants = match.TestIds("pabrik_robot_f2");
            if (plants.Length == 0) { Note("ERROR RIOF2 no factory"); yield break; }
            var plant = match.TestModel(plants[^1]);
            match.TestSelectIds(plants[^1]);
            Pose(view, stage.World.SurfaceHeight, plant.position, 24f, 50f, plant.eulerAngles.y + 200f);
            yield return new WaitForSecondsRealtime(1f);
            ui.TestScrollBuilds(9);   // its button is in the last row
            yield return new WaitForSecondsRealtime(.3f);
            yield return ScreenShot(tag + "-menu.png", true);
            var old = new HashSet<int>(match.TestIds(key));
            Note($"RIOF2 factory queued {match.TestProduceKey(plants[^1], key)}");
            int step = 0;
            float aside = 0f, ahead = 0f;
            for (float end = Time.realtimeSinceStartup + 60f; Time.realtimeSinceStartup < end && step < 4;)
            {
                yield return null;
                int made = match.TestIds(key).FirstOrDefault(id => !old.Contains(id));
                if (made == 0) continue;
                var way = match.TestPosition(made) - plant.position;
                ahead = Vector3.Dot(way, plant.forward);
                if (ahead < 11f) aside = Mathf.Max(aside, Mathf.Abs(Vector3.Dot(way, plant.right)));
                if (step == 0 ? match.TestBuild(made) < .7f : ahead < new[] { 0f, 4f, 7f, 12f }[step]) continue;
                Note($"RIOF2 factory: built {match.TestBuild(made):0.00}, robot {ahead:0.0} m ahead, at most {aside:0.00} m aside");
                match.SetPaused(true);
                Pose(view, stage.World.SurfaceHeight, plant.position + plant.forward * 6f, 6f, 12f, plant.eulerAngles.y + (step == 2 ? 180f : 222f));
                view.transform.position += Vector3.up * 2f;
                yield return new WaitForSecondsRealtime(.2f);
                yield return Capture(view, $"{tag}-pabrik{++step}.png");
                Resume();
            }
            if (step < 4) Note($"ERROR RIOF2 factory stage {step}, {ahead:0.0} m ahead");
            if (aside > .3f) Note($"ERROR RIOF2 leaves the factory {aside:0.00} m aside");
        }

        // Where the demo's aiming pose holds a piece, seen from the torso.
        private static Vector3 Held(DemoPoses truth, string name)
        {
            var torso = truth.aim.First(p => p.name == "badan");
            return Quaternion.Inverse(torso.Turn(0)) * (truth.aim.First(p => p.name == name).At(0) - torso.At(0));
        }
    }
}
#endif
