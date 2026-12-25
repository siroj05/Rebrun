#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Stage "railf2": the Railgun Skirmisher F2 (blender-assets/skirmisher-railgun-f2): model, pose for pose against its Blender demo, its
    /// walk, the charge that lights up the barrel, the shot and what it hits, its card, its end. The way out of the Barracks: stage
    /// "barracksf2", unit = robot_skirmisher_f2.
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        // Read straight from the Blender objects (skirmisher-railgun-f2/cek/benar.py), see DemoPiece. carry: gun, arms and torso as they are held
        // while walking, legs still. aimscript: the aiming pose the way the unit script gives it; aim: the same moment in the demo (bent knees).
        [Serializable] private sealed class RailPoses { public float stride; public int count; public DemoPiece[] rest, walk, still, carry, aim, aimscript, kick; }

        // map: runs only these parts, e.g. "model" or "jalan,tembak" (model, pose, kartu, jalan, tembak, sasaran, perang, lawan, mati).
        private IEnumerator RailSkirmisherF2Run(RtsInterface ui)
        {
            const string key = "robot_skirmisher_f2";
            BuildingScene b = null;
            yield return OpenBuilding(ui, key, "rail-f2", scene => b = scene);
            if (b == null) yield break;
            var (match, stage, view, model) = (b.Match, b.Stage, b.View, b.Model);
            var combat = match.GetComponentInChildren<CombatEffects>();
            int robot = b.Id;
            Transform torso = b.Part("badan"), gun = b.Part("senapan"), muzzle = b.Part("moncong");
            var truth = JsonUtility.FromJson<RailPoses>(File.ReadAllText(Path.Combine(Folder, "skirmisher-railgun-demo.json")));
            void Live(Vector3 at, float scale) { stage.World.Suspended = false; match.TestFocus(at); stage.World.TestScale(scale); }
            // The robot where it is now, from a direction in its own axes (right, up, front); the game stands still meanwhile.
            void Aim(Vector3 from, float scale, Vector3 target, Transform axes)
            {
                var turn = Quaternion.Euler(0f, axes.eulerAngles.y, 0f);
                var direction = turn * from.normalized;
                view.transform.rotation = Quaternion.LookRotation(-direction, Vector3.up);
                view.transform.position = model.position + turn * target + direction * (scale / Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad));
            }
            IEnumerator Shot(string name, Vector3 from, float scale, Vector3 target, bool still = true, Transform axes = null)
            {
                if (still) match.SetPaused(true);
                Aim(from, scale, target, axes == null ? model : axes);
                if (still) yield return new WaitForSecondsRealtime(.3f);
                yield return Capture(view, $"{b.Tag}-{name}.png");
                if (still) b.Resume();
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

            // ----- Model, textures, pictures -----
            if (WantedPart("model"))
            {
                var filters = model.GetComponentsInChildren<MeshFilter>().Where(f => f.sharedMesh != null).ToArray();
                var material = model.GetComponentInChildren<MeshRenderer>().sharedMaterial;
                var textures = new[] { "_BaseMap", "_Mask" }.Select(n => (Texture2D)material.GetTexture(n)).ToArray();
                Note($"RAIL triangles {filters.Sum(f => f.sharedMesh.triangles.Length / 3)} in {filters.Length} meshes, scale {model.lossyScale.x:0.000}, pbr {material.GetFloat("_Pbr")}, textures "
                    + string.Join(", ", textures.Select(t => $"{t.width} {t.format} mips {t.mipmapCount} streamed {t.streamingMipmaps}")));
                Note($"RAIL called {match.SandboxCatalog().First(entry => entry.Key == key)}");
                Note($"RAIL at ease on the slope against the demo: {Worst(truth.still, 0, model, b.Part, out _, out _)}; {match.TestGaitInfo()}");
                var middle = new Vector3(0f, 2.2f, .1f);
                foreach (var (name, from, scale) in new[] { ("depan", new Vector3(1.5f, .8f, 2.6f), 3.1f), ("kanan", new Vector3(3f, .5f, .3f), 3.1f), ("kiri", new Vector3(-2.6f, .7f, 1.5f), 3.1f), ("belakang", new Vector3(1.3f, 1.2f, -2.6f), 3.1f) })
                    yield return Shot("model-" + name, from, scale, middle);
                foreach (float scale in new[] { 32f, 60f, 130f })   // from a player's camera, then far enough for its icon
                {
                    Live(model.position, scale);
                    yield return new WaitForSecondsRealtime(.6f);
                    yield return ScreenShot($"{b.Tag}-rts{scale:0}.png", true);
                }
                stage.World.Suspended = true;
            }

            // ----- Every piece, every sample of the walk, on a flat floor high above the map, moved by hand in the demo's steps -----
            if (WantedPart("pose"))
            {
                var bench = Instantiate(model.gameObject);
                DestroyImmediate(bench.GetComponent<RobotGait>());
                var root = bench.transform;
                float floor = model.position.y + 60f;
                root.SetPositionAndRotation(new Vector3(b.Home.x, floor, b.Home.z), Quaternion.Euler(0f, 30f, 0f));
                var parts = truth.rest.ToDictionary(p => p.name, p => bench.GetComponentsInChildren<Transform>(true).First(t => t.name == p.name));
                foreach (var piece in truth.rest) parts[piece.name].SetLocalPositionAndRotation(piece.At(0), Quaternion.identity);
                // What Recoil owns: torso, gun, arms and the sign that tells the player of the clip that the robot aims.
                var live = new HashSet<string> { "badan", "senapan", "laras", "moncong", "lengan_kanan", "lengan_kiri", "tanda" };
                void Recoil(DemoPiece[] pose, bool aims)
                {
                    foreach (var piece in pose) if (live.Contains(piece.name)) parts[piece.name].SetLocalPositionAndRotation(piece.At(0), piece.Turn(0));
                    parts["tanda"].SetLocalPositionAndRotation(truth.rest.First(p => p.name == "tanda").At(0), pose.First(p => p.name == "badan").Turn(0) * Quaternion.Euler(aims ? 30f : 0f, 0f, 0f));
                }
                var gait = bench.AddComponent<RobotGait>();
                bool fits = gait.Configure(parts, 3f, _ => floor, t => live.Contains(t.name), true)
                    && gait.UseClip(Resources.Load<TextAsset>("Faction2/Gaits/robot-skirmisher-f2").text);
                Note($"RAIL bench: clip fits {fits}");
                if (!fits) Note("ERROR RAIL the clip does not fit the model");
                else
                {
                    void Step(int samples, DemoPiece[] pose, bool aims)
                    {
                        Recoil(pose, aims);
                        root.position += root.forward * (truth.stride / truth.count * samples);
                        gait.Present(1f / 60f);
                    }
                    Step(0, truth.still, false);
                    string standing = Worst(truth.still, 0, root, n => parts[n], out float off, out float bent);
                    Note($"RAIL bench at ease against the demo: {standing}");
                    if (off > .004f || bent > .5f) Note("ERROR RAIL at ease it differs from the demo");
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
                    for (int i = 0; i < 2 * truth.count; i++) Step(1, truth.carry, false);
                    int phase = Nearest(), misses = 0;
                    float far = 0f, most = 0f;
                    string worst = "";
                    for (int i = 0; i < truth.count; i++)
                    {
                        string here = Worst(truth.walk, (phase + i) % truth.count, root, n => parts[n], out float metres, out float degrees);
                        if (metres > far || degrees > most) worst = $"sample {(phase + i) % truth.count}: {here}";
                        (far, most) = (Mathf.Max(far, metres), Mathf.Max(most, degrees));
                        if (Nearest() != (phase + i) % truth.count) misses++;
                        Step(1, truth.carry, false);
                    }
                    Note($"RAIL bench walk against the demo, {truth.count} samples of {truth.walk.Length} pieces: at most {far * 1000f:0.0} mm and {most:0.00} deg ({worst}), order wrong {misses}");
                    if (far > .004f || most > .5f || misses > 0) Note("ERROR RAIL the walk differs from the demo");
                    // Aiming while it walks: the barrel keeps the direction Recoil gives it, whatever the body does under it.
                    Quaternion want = truth.aimscript.First(p => p.name == "senapan").Turn(0);
                    float swing = 0f, nod = 0f, free = 0f;
                    for (int i = 0; i < truth.count; i++)
                    {
                        Step(1, truth.aimscript, false);
                        free = Mathf.Max(free, Quaternion.Angle(truth.aimscript.First(p => p.name == "badan").Turn(0), parts["badan"].localRotation));
                    }
                    for (int i = 0; i < truth.count; i++)
                    {
                        Step(1, truth.aimscript, true);
                        swing = Mathf.Max(swing, Quaternion.Angle(want, parts["senapan"].localRotation));
                        nod = Mathf.Max(nod, Quaternion.Angle(truth.aimscript.First(p => p.name == "badan").Turn(0), parts["badan"].localRotation));
                    }
                    Note($"RAIL bench walking and aiming: gun turns {swing:0.00} deg away, torso sways {nod:0.0} deg ({free:0.0} without the calm)");
                    if (swing > .3f) Note("ERROR RAIL the gun sways while aiming");
                    for (int i = 0; i < 60; i++) Step(0, truth.aimscript, true);
                    string aiming = Worst(truth.aim, 0, root, n => parts[n], out off, out bent);
                    Note($"RAIL bench standing and aiming against the demo: {aiming}");
                    if (off > .03f || bent > 2f) Note("ERROR RAIL aiming it differs from the demo");
                }
                Destroy(bench);
            }

            // ----- Card -----
            if (WantedPart("kartu"))
            {
                Live(model.position, 32f);
                match.TestSelectIds(robot);
                yield return new WaitForSecondsRealtime(1f);
                yield return ScreenShot(b.Tag + "-kartu.png", true);
                ui.TestHudCard(match.SandboxCatalog().First(entry => entry.Key == key).Id);
                yield return new WaitForSecondsRealtime(.5f);
                yield return ScreenShot(b.Tag + "-rincian.png", true);
                ui.TestHudCard(null);
                stage.World.Suspended = true;
            }

            // ----- Walk -----
            // Speed of the drawn model per frame; how far the sole slides while it stands on the ground.
            float mean = 0f, slip = 0f, slipTime = 0f, sink = 0f;
            var pace = new List<float>();
            IEnumerator Watch(float seconds)
            {
                (slip, slipTime, sink) = (0f, 0f, 0f);
                pace.Clear();
                var feet = new[] { b.Part("telapak_kanan"), b.Part("telapak_kiri") };
                float low = -truth.rest.First(p => p.name == "telapak_kanan").At(0).y;     // the sole under the ankle
                Vector3 Sole(Transform foot) => foot.TransformPoint(new Vector3(0f, low, .1f));
                var was = feet.Select(Sole).ToArray();
                Vector3 before = model.position, first = before;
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
                        var at = Sole(feet[i]);
                        float now = at.y - stage.World.SurfaceHeight(at), then = was[i].y - stage.World.SurfaceHeight(was[i]);
                        sink = Mathf.Min(sink, now);
                        var slid = at - was[i];
                        slid.y = 0f;
                        if (Mathf.Max(now, then) < .004f) { slip += slid.magnitude; slipTime += Time.deltaTime; }
                        was[i] = at;
                    }
                    yield return null;
                }
                var way = model.position - first;
                way.y = 0f;
                mean = way.magnitude / (Time.time - began);
            }
            string Pace()
            {
                var sorted = pace.OrderBy(v => v).ToList();
                return $"{mean:0.00} m/s ({pace.Count} frames, 5% below {sorted[sorted.Count / 20]:0.00}, 5% above {sorted[sorted.Count * 19 / 20]:0.00}, {pace.Count(v => v < .3f * mean)} nearly still)";
            }
            string Slide() => $"sole on the ground slides {(slipTime > 0f ? slip / slipTime * 100f : 0f):0.0} cm/s over {slipTime:0.0} s, lowest {sink * 100f:0.0} cm";
            if (WantedPart("jalan"))
            {
                var start = model.position;
                match.TestMove(start - model.forward * 34f, new[] { robot });   // about turn first
                Live(start - model.forward * 14f, 34f);
                yield return new WaitForSecondsRealtime(4f);
                yield return Watch(2.5f);
                Note($"RAIL walks {Pace()}; {Slide()}; {match.TestGaitInfo()}");
                if (Mathf.Abs(mean - 3f) > .15f) Note("ERROR RAIL walking speed");
                for (int i = 0; i < 4; i++)
                {
                    stage.World.Suspended = true;
                    yield return Shot($"jalan{i + 1}", i < 2 ? new Vector3(3f, .35f, .4f) : new Vector3(-1.6f, .6f, 2.6f), 3.1f, new Vector3(0f, 2.2f, .1f));
                    stage.World.Suspended = false;
                    yield return new WaitForSecondsRealtime(.22f);
                }
                // It must stand before the next part places an enemy around it: still walking, it leaves its own 48 m of sight.
                match.TestStop(robot);
                yield return new WaitForSecondsRealtime(2f);
                stage.World.Suspended = true;
            }

            // Shots as Recoil reports them against the gun as drawn.
            var shots = new List<(int Frame, int Met)>();
            float aside = 0f, start0 = 0f;
            void Listen()
            {
                match.TestCombatEvent = p => { if (p[2] == "rel" && int.Parse(p[3]) == robot) shots.Add((int.Parse(p[11]), int.Parse(p[12]))); };
                combat.TestRailShot = (from, to, open) =>
                {
                    if (model == null || Vector3.Distance(from, muzzle.position) > 3f) return;
                    aside = Mathf.Max(aside, Vector3.Angle(to - from, muzzle.position - gun.position));
                    start0 = Mathf.Max(start0, Vector3.Distance(from, muzzle.position));
                };
            }
            string Fire()
            {
                var gaps = shots.Skip(1).Select((s, i) => s.Frame - shots[i].Frame).ToArray();
                return shots.Count == 0 ? "no shots" : $"{shots.Count} shots, frames between them {string.Join(" ", gaps)}, hit {shots.Count(s => s.Met == 1)} solid {shots.Count(s => s.Met == 2)} ground {shots.Count(s => s.Met == 0)} nothing; "
                    + $"line starts {start0 * 100f:0.0} cm from the drawn muzzle, at most {aside:0.0} deg beside the gun";
            }
            IEnumerator NextShot(float seconds)
            {
                int seen = shots.Count;
                for (float end = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < end && shots.Count == seen;) yield return null;
            }

            // ----- Standing, an unarmed enemy 130 degrees off -----
            if (WantedPart("tembak"))
            {
                var at = model.position;
                var enemyAt = at + Quaternion.Euler(0f, 130f, 0f) * model.forward * 40f;
                stage.Look((at + enemyAt) * .5f, 40f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                float heading = model.eulerAngles.y;
                Listen();
                stage.Spawn("pabrik_kendaraan", 1, enemyAt);
                yield return NextShot(12f);
                var glow = new List<(float Since, float Heat)>();
                float fired = Time.time;
                int before = shots.Count;
                Aim(new Vector3(2.8f, .5f, .9f), 3.4f, new Vector3(0f, 2.6f, 1.0f), torso);
                while (shots.Count == before && Time.time < fired + 7f) { glow.Add((Time.time - fired, combat.TestRails.Hottest)); yield return null; }
                float HeatAt(float since) => glow.OrderBy(g => Mathf.Abs(g.Since - since)).First().Heat;
                Note($"RAIL barrel glows {HeatAt(.1f):0.00} just after a shot, {HeatAt(1f):0.00} after 1 s, {HeatAt(3f):0.00} after 3 s, {HeatAt(4.5f):0.00} and {HeatAt(4.9f):0.00} before the next");
                foreach (var (name, from, scale, target) in new[]
                {
                    ("samping", new Vector3(2.8f, .5f, .9f), 3.4f, new Vector3(0f, 2.6f, 1.0f)), ("rts", new Vector3(1f, 14f, -10f), 30f, new Vector3(0f, 0f, 14f)),
                })
                {
                    yield return NextShot(7f);
                    yield return new WaitForSecondsRealtime(3.6f);
                    var film = new Film(this, view, $"{b.Tag}-tembak-{name}");
                    Aim(from, scale, target, torso);
                    yield return NextShot(4f);
                    yield return new WaitForSecondsRealtime(3f);
                    yield return film.Cut();
                }
                Note($"RAIL fires standing: {Fire()}; body turned {Mathf.Abs(Mathf.DeltaAngle(heading, model.eulerAngles.y)):0} deg, torso {Mathf.DeltaAngle(model.eulerAngles.y, torso.eulerAngles.y):0} deg");
                if (shots.Count < 5) Note($"ERROR RAIL fired only {shots.Count} times standing, {Vector3.Distance(model.position, enemyAt):0} m from its target");
                stage.Look(model.position, 16f, 52f, 0f);
                StartMix();
                yield return new WaitForSecondsRealtime(10.4f);
                SaveMix("rail-f2");
                Note($"RAIL sound of its gun {SoundBank.Weapon("rts_robot_skirmisher_f2")?.fire ?? "ERROR none"}, of the unit {SoundBank.Unit(key) != null}, heard: shot {SoundBank.Find("railgun").Heard}, charge {SoundBank.Find("railgun_isi").Heard}");

                // Firing on the walk, along the target.
                var side = Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(enemyAt - at, Vector3.up).normalized);
                (aside, start0) = (0f, 0f);
                shots.Clear();
                match.TestMove(at + side * 40f, new[] { robot });
                Live(at + side * 14f, 40f);
                yield return new WaitForSecondsRealtime(3f);
                yield return Watch(8f);
                Note($"RAIL walks and fires: {Pace()}; {Fire()}; {Slide()}");
                // Back the same way for the film: legs only move while the game is live, so the camera is set again after it each frame.
                match.TestMove(at - side * 34f, new[] { robot });
                yield return new WaitForSecondsRealtime(2f);
                yield return NextShot(6f);
                yield return new WaitForSecondsRealtime(3.9f);
                var walking = new Film(this, view, $"{b.Tag}-tembak-jalan");
                for (float end = Time.realtimeSinceStartup + 3f; Time.realtimeSinceStartup < end;) { Aim(new Vector3(2.4f, .8f, 1.9f), 3.8f, new Vector3(0f, 2.4f, .6f), torso); yield return null; }
                yield return walking.Cut();
                match.TestStop(robot);
                match.SandboxClear(1);
                (match.TestCombatEvent, combat.TestRailShot) = (null, null);
                yield return new WaitForSecondsRealtime(5f);
                stage.World.Suspended = true;
                Note($"RAIL at rest again: torso {Mathf.DeltaAngle(model.eulerAngles.y, torso.eulerAngles.y):0.0} deg, gun {Mathf.DeltaAngle(0f, gun.localEulerAngles.x):0.0} deg, glow {combat.TestRails}");
                yield return Shot("selesai", new Vector3(1.5f, .8f, 2.6f), 3.1f, new Vector3(0f, 2.2f, .1f));
            }

            // ----- What it can hit: open ground, a tank, a squad, a building -----
            if (WantedPart("sasaran"))
            {
                Listen();
                foreach (var (name, enemy) in new[] { ("tanah", (string)null), ("tank", "medium_tank"), ("regu", "robot_infanteri"), ("bangunan", "pabrik_kendaraan") })
                {
                    shots.Clear();
                    var target = model.position + Vector3.right * 34f;
                    stage.Look(target, 30f, 52f, 0f);
                    yield return new WaitForSecondsRealtime(.4f);
                    if (enemy == null) match.TestAttackGround(target, new[] { robot });
                    else stage.Spawn(enemy, 1, target);
                    yield return new WaitForSecondsRealtime(.4f);
                    stage.Look(target, 9f, 40f, 20f);
                    var film = new Film(this, view, $"{b.Tag}-kena-{name}");
                    yield return NextShot(9f);
                    yield return new WaitForSecondsRealtime(2.2f);
                    yield return film.Cut();
                    Note($"RAIL at {name}: {Fire()}");
                    if (shots.Count == 0) Note($"ERROR RAIL did not fire at {name}");
                    match.TestStop(robot);
                    match.SandboxClear(1);
                    yield return new WaitForSecondsRealtime(1.5f);
                }
                (match.TestCombatEvent, combat.TestRailShot) = (null, null);
            }

            // ----- Two of them against a light tank and a rifle squad, as a player sees it -----
            if (WantedPart("perang"))
            {
                var at = b.Home;
                match.SandboxClear(0);
                yield return new WaitForSecondsRealtime(1f);
                stage.Look(at, 40f, 50f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                stage.Spawn(key, 0, at + Vector3.left * 5f);
                stage.Spawn(key, 0, at + Vector3.right * 5f);
                yield return new WaitForSecondsRealtime(1.5f);
                Live(at + Vector3.forward * 16f, 30f);
                yield return new WaitForSecondsRealtime(.8f);
                int fired = 0;
                match.TestCombatEvent = p => { if (p[2] == "rel") fired++; };
                var film = new Film(this, view, b.Tag + "-film");
                stage.Spawn("tank_ringan", 1, at + Vector3.forward * 44f + Vector3.left * 5f);
                stage.Spawn("robot_infanteri", 1, at + Vector3.forward * 40f + Vector3.right * 7f);
                float begun = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup < begun + 24f && (fired == 0 || match.TestIdsAnyTeam("robot_infanteri") + match.TestIdsAnyTeam("tank_ringan") > 0)) yield return null;
                Note($"RAIL two of them against a light tank and a rifle squad: {fired} shots in {Time.realtimeSinceStartup - begun:0.0} s, tank left {match.TestIdsAnyTeam("tank_ringan")}, squad left {match.TestIdsAnyTeam("robot_infanteri")}, robots left {match.TestIds(key).Length}");
                yield return new WaitForSecondsRealtime(1.5f);
                yield return film.Cut();
                match.TestCombatEvent = null;
                stage.World.Suspended = true;
            }

            // ----- The other team's colour -----
            if (WantedPart("lawan"))
            {
                match.SandboxClear(0);
                match.SandboxClear(1);
                yield return new WaitForSecondsRealtime(1f);
                stage.Look(b.Home, 40f, 50f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                stage.Spawn("robot_insinyur", 0, b.Home + Vector3.back * 24f);   // sees it for us
                yield return new WaitForSecondsRealtime(1f);
                stage.Spawn(key, 1, b.Home);
                yield return new WaitForSecondsRealtime(.7f);
                var list = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
                match.TestUnits(list);
                var other = list.FirstOrDefault(u => u.Key == key && u.Team == 1);
                if (other.Key == null) Note("ERROR RAIL no robot of the other team");
                else
                    foreach (var (name, distance, pitch, yaw) in new[] { ("dekat", 3.2f, 20f, 25f), ("rts", 32f, 55f, 0f) })
                    {
                        match.SetPaused(true);
                        Pose(view, stage.World.SurfaceHeight, other.Position, distance, pitch, yaw);
                        view.transform.position += Vector3.up * 1.9f;
                        yield return new WaitForSecondsRealtime(.25f);
                        yield return Capture(view, $"{b.Tag}-lawan-{name}.png");
                        b.Resume();
                    }
                match.SandboxClear(1);
                yield return new WaitForSecondsRealtime(1f);
            }

            // ----- Its end, step by step -----
            if (WantedPart("mati"))
            {
                match.SandboxClear(0);
                yield return new WaitForSecondsRealtime(1f);
                stage.World.Suspended = true;
                yield return Fall(stage, b.Tag, b.Home, 9f, new[] { (key, 0f) });
            }
        }
    }
}
#endif
