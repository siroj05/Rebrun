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
    /// Stage "swarmf2": the Anti-Swarm Robot F2 "228" (blender-assets/anti-swarm-228): model, pose for pose against its Blender demo, its
    /// run, the machine gun that never pauses, its card, its end. The way out of the Barracks: stage "barracksf2", unit = robot_anti_swarm_f2.
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        // Read straight from the Blender objects (anti-swarm-228/cek/benar.py), see DemoPiece. carry: gun and torso as they are held while
        // running, legs still. aimscript: the aiming pose the way the unit script gives it; aim: the same moment in the demo (bent knees).
        [Serializable] private sealed class SwarmPoses { public float stride; public int count; public DemoPiece[] rest, walk, still, carry, aim, aimscript; }

        // map: runs only these parts, e.g. "model" or "lari,tembak" (model, pose, kartu, lari, tembak, perang, lawan, film, mati).
        private IEnumerator SwarmRobotF2Run(RtsInterface ui)
        {
            const string key = "robot_anti_swarm_f2";
            BuildingScene b = null;
            yield return OpenBuilding(ui, key, "swarm-f2", scene => b = scene);
            if (b == null) yield break;
            var (match, stage, view, model) = (b.Match, b.Stage, b.View, b.Model);
            int robot = b.Id;
            Transform torso = b.Part("badan"), gun = b.Part("senapan"), barrel = b.Part("laras"), muzzle = b.Part("moncong");
            var truth = JsonUtility.FromJson<SwarmPoses>(File.ReadAllText(Path.Combine(Folder, "anti-swarm-228-demo.json")));
            void Live(Vector3 at, float scale) { stage.World.Suspended = false; match.TestFocus(at); stage.World.TestScale(scale); }
            // The robot where it is now, from a direction in its own axes (right, up, front); the game stands still meanwhile.
            IEnumerator Shot(string name, Vector3 from, float scale, Vector3 target, bool still = true, Transform axes = null)
            {
                if (still) match.SetPaused(true);
                var turn = Quaternion.Euler(0f, (axes == null ? model : axes).eulerAngles.y, 0f);
                var direction = turn * from.normalized;
                view.transform.rotation = Quaternion.LookRotation(-direction, Vector3.up);
                view.transform.position = model.position + turn * target + direction * (scale / Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad));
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
                    float bent = piece.name is "laras" or "moncong" ? Vector3.Angle(Quaternion.Inverse(on.rotation) * t.forward, piece.Turn(sample) * Vector3.forward)
                        : Quaternion.Angle(Quaternion.Inverse(on.rotation) * t.rotation, piece.Turn(sample));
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
                Note($"SWARM triangles {filters.Sum(f => f.sharedMesh.triangles.Length / 3)} in {filters.Length} meshes, scale {model.lossyScale.x:0.000}, pbr {material.GetFloat("_Pbr")}, textures "
                    + string.Join(", ", textures.Select(t => $"{t.width} {t.format} mips {t.mipmapCount} streamed {t.streamingMipmaps}")));
                Note($"SWARM called {match.SandboxCatalog().First(entry => entry.Key == key)}");
                Note($"SWARM at ease on the slope against the demo: {Worst(truth.still, 0, model, b.Part, out _, out _)}; {match.TestGaitInfo()}");
                var middle = new Vector3(0f, 1.9f, .6f);
                foreach (var (name, from, scale) in new[] { ("depan", new Vector3(1.5f, .8f, 2.6f), 2.9f), ("kanan", new Vector3(3f, .5f, .3f), 2.9f), ("kiri", new Vector3(-3f, .5f, .3f), 2.9f), ("belakang", new Vector3(1.3f, 1.2f, -2.8f), 2.9f) })
                    yield return Shot("model-" + name, from, scale, middle);
                foreach (float scale in new[] { 32f, 60f, 130f })   // from a player's camera, then far enough for its icon
                {
                    Live(model.position, scale);
                    yield return new WaitForSecondsRealtime(.6f);
                    yield return ScreenShot($"{b.Tag}-rts{scale:0}.png", true);
                }
                stage.World.Suspended = true;
            }

            // ----- Every piece, every sample of the run, on a flat floor high above the map, moved by hand in the demo's steps -----
            if (WantedPart("pose"))
            {
                var bench = Instantiate(model.gameObject);
                DestroyImmediate(bench.GetComponent<RobotGait>());
                var root = bench.transform;
                float floor = model.position.y + 60f;
                root.SetPositionAndRotation(new Vector3(b.Home.x, floor, b.Home.z), Quaternion.Euler(0f, 30f, 0f));
                var parts = truth.rest.ToDictionary(p => p.name, p => bench.GetComponentsInChildren<Transform>(true).First(t => t.name == p.name));
                foreach (var piece in truth.rest) parts[piece.name].SetLocalPositionAndRotation(piece.At(0), Quaternion.identity);
                // What Recoil owns: torso, gun and the sign that tells the player of the clip that the robot aims.
                var live = new HashSet<string> { "badan", "senapan", "laras", "moncong", "tanda" };
                void Recoil(DemoPiece[] pose, bool aims)
                {
                    foreach (var piece in pose) if (live.Contains(piece.name)) parts[piece.name].SetLocalPositionAndRotation(piece.At(0), piece.Turn(0));
                    parts["tanda"].SetLocalPositionAndRotation(truth.rest.First(p => p.name == "tanda").At(0), pose.First(p => p.name == "badan").Turn(0) * Quaternion.Euler(aims ? 30f : 0f, 0f, 0f));
                }
                var gait = bench.AddComponent<RobotGait>();
                bool fits = gait.Configure(parts, 5.2f, _ => floor, t => live.Contains(t.name), true)
                    && gait.UseClip(Resources.Load<TextAsset>("Faction2/Gaits/robot-anti-swarm-f2").text);
                Note($"SWARM bench: clip fits {fits}");
                if (!fits) Note("ERROR SWARM the clip does not fit the model");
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
                    Note($"SWARM bench at ease against the demo: {standing}");
                    if (off > .004f || bent > .5f) Note("ERROR SWARM at ease it differs from the demo");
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
                    Note($"SWARM bench run against the demo, {truth.count} samples of {truth.walk.Length} pieces: at most {far * 1000f:0.0} mm and {most:0.00} deg ({worst}), order wrong {misses}");
                    if (far > .004f || most > .5f || misses > 0) Note("ERROR SWARM the run differs from the demo");
                    // Aiming while it runs: the barrel keeps the direction Recoil gives it, whatever the body does under it.
                    Quaternion want = truth.aimscript.First(p => p.name == "senapan").Turn(0);
                    float swing = 0f, nod = 0f;
                    for (int i = 0; i < truth.count; i++)
                    {
                        Step(1, truth.aimscript, true);
                        swing = Mathf.Max(swing, Quaternion.Angle(want, parts["senapan"].localRotation));
                        nod = Mathf.Max(nod, Quaternion.Angle(truth.aimscript.First(p => p.name == "badan").Turn(0), parts["badan"].localRotation));
                    }
                    Note($"SWARM bench running and aiming: gun turns {swing:0.00} deg away, torso sways {nod:0.0} deg");
                    if (swing > .3f) Note("ERROR SWARM the gun sways while aiming");
                    for (int i = 0; i < 60; i++) Step(0, truth.aimscript, true);
                    string aiming = Worst(truth.aim, 0, root, n => parts[n], out off, out bent);
                    Note($"SWARM bench standing and aiming against the demo: {aiming}");
                    if (off > .02f || bent > 2f) Note("ERROR SWARM aiming it differs from the demo");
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

            // ----- Run -----
            // Speed of the drawn model per frame; how far the tip of a foot slides while it stands on the ground.
            float mean = 0f, slip = 0f, slipTime = 0f, sink = 0f;
            var pace = new List<float>();
            IEnumerator Watch(float seconds)
            {
                (slip, slipTime, sink) = (0f, 0f, 0f);
                pace.Clear();
                var feet = new[] { b.Part("telapak_kanan"), b.Part("telapak_kiri") };
                Vector3 Tip(Transform foot) => foot.TransformPoint(new Vector3(0f, -.288f, .576f));
                var was = feet.Select(Tip).ToArray();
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
                        var at = Tip(feet[i]);
                        float now = at.y - stage.World.SurfaceHeight(at), then = was[i].y - stage.World.SurfaceHeight(was[i]);
                        sink = Mathf.Min(sink, now);
                        var slid = at - was[i];
                        slid.y = 0f;
                        if (Mathf.Max(now, then) < .004f)   // the demo itself slides 10 cm/s by this measure: the last moment before the toe lifts
                        { slip += slid.magnitude; slipTime += Time.deltaTime; }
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
            if (WantedPart("lari"))
            {
                var start = model.position;
                match.TestMove(start - model.forward * 40f, new[] { robot });   // about turn first
                Live(start - model.forward * 20f, 34f);
                yield return new WaitForSecondsRealtime(3f);
                yield return Watch(2f);
                Note($"SWARM runs {Pace()}; foot on the ground slides {(slipTime > 0f ? slip / slipTime * 100f : 0f):0.0} cm/s over {slipTime:0.0} s, lowest {sink * 100f:0.0} cm; {match.TestGaitInfo()}");
                if (Mathf.Abs(mean - 5.2f) > .25f) Note("ERROR SWARM running speed");
                for (int i = 0; i < 4; i++)
                {
                    stage.World.Suspended = true;
                    yield return Shot($"lari{i + 1}", i < 2 ? new Vector3(3f, .35f, .4f) : new Vector3(-1.6f, .6f, 2.6f), 2.9f, new Vector3(0f, 1.8f, .6f));
                    stage.World.Suspended = false;
                    yield return new WaitForSecondsRealtime(.12f);
                }
                yield return new WaitForSecondsRealtime(3f);
                stage.World.Suspended = true;
            }

            // Rounds as Recoil sent them against the barrel as drawn.
            var rounds = new List<int>();
            float off1 = 0f, offMost = 0f, flash = 0f;
            void Listen() => match.TestCombatEvent = p =>
            {
                if (p[2] != "v2_muzzle" || int.Parse(p[10]) != robot) return;
                rounds.Add(int.Parse(p[11]));
                float miss = Vector3.Angle(new Vector3(EventNumber(p[6]), EventNumber(p[7]), EventNumber(p[8])), gun.forward);
                off1 += miss;
                offMost = Mathf.Max(offMost, miss);
            };
            string Fire()
            {
                int longest = 0, breaks = 0;
                for (int i = 1; i < rounds.Count; i++) { longest = Mathf.Max(longest, rounds[i] - rounds[i - 1]); if (rounds[i] - rounds[i - 1] > 3) breaks++; }
                return rounds.Count == 0 ? "no rounds" : $"{rounds.Count} rounds over {(rounds[^1] - rounds[0]) / 30f:0.0} s, longest gap {longest} frames, {breaks} breaks; {off1 / rounds.Count:0.0} deg (max {offMost:0.0}) from the drawn gun";
            }
            IEnumerator Flashes(int count, float seconds)
            {
                int seen = rounds.Count, got = 0;
                for (float end = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < end && got < count;)
                {
                    yield return null;
                    if (rounds.Count == seen || match.TestMuzzle.Shooter != robot) continue;
                    seen = rounds.Count;
                    got++;
                    flash = Mathf.Max(flash, Vector3.Distance(match.TestMuzzle.Drawn, muzzle.position));
                }
            }

            // ----- Standing, an unarmed enemy 130 degrees off -----
            if (WantedPart("tembak"))
            {
                var at = model.position;
                var enemyAt = at + Quaternion.Euler(0f, 130f, 0f) * model.forward * 20f;
                stage.Look((at + enemyAt) * .5f, 36f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                float heading = model.eulerAngles.y;
                Listen();
                stage.Spawn("pabrik_kendaraan", 1, enemyAt);
                for (float end = Time.realtimeSinceStartup + 12f; Time.realtimeSinceStartup < end && rounds.Count < 5;) yield return null;
                yield return Flashes(60, 8f);
                Note($"SWARM fires standing: {Fire()}; flash at most {flash * 100f:0.0} cm from the drawn muzzle; body turned {Mathf.Abs(Mathf.DeltaAngle(heading, model.eulerAngles.y)):0} deg, torso {Mathf.DeltaAngle(model.eulerAngles.y, torso.eulerAngles.y):0} deg, hips {b.Part("pinggul").localPosition.y - truth.rest.First(p => p.name == "pinggul").At(0).y:0.000} m");
                if (rounds.Count == 0) Note("ERROR SWARM never fired");
                if (flash > .3f) Note("ERROR SWARM flash is not on the muzzle");
                foreach (var (name, from, scale, target) in new[]
                {
                    ("samping", new Vector3(2.8f, .5f, .9f), 3f, new Vector3(0f, 1.7f, 1.4f)), ("depan", new Vector3(1.5f, .9f, 2.8f), 3.2f, new Vector3(0f, 1.7f, 1f)),
                    ("belakang", new Vector3(-1.2f, 1.1f, -2.6f), 4f, new Vector3(0f, 1.7f, 2f)), ("rts", new Vector3(1f, 14f, -10f), 26f, new Vector3(0f, 0f, 7f)),
                })
                {
                    int seen = rounds.Count;
                    for (float end = Time.realtimeSinceStartup + 4f; rounds.Count < seen + 2 && Time.realtimeSinceStartup < end;) yield return null;
                    for (int i = 0; i < 2; i++) yield return Shot($"tembak-{name}{i + 1}", from, scale, target, false, torso);   // not paused: a flash lives two frames
                }
                stage.Look(model.position, 16f, 52f, 0f);
                StartMix();
                yield return new WaitForSecondsRealtime(5.4f);
                SaveMix("swarm-f2");
                Note($"SWARM sound of its gun {SoundBank.Weapon("rts_robot_anti_swarm_f2")?.fire ?? "ERROR none"}, of the unit {SoundBank.Unit(key) != null}");

                // Firing on the run, along the target.
                var side = Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(enemyAt - at, Vector3.up).normalized);
                match.TestMove(at - side * 24f, new[] { robot });
                Live(at, 40f);
                yield return new WaitForSecondsRealtime(7f);
                (off1, offMost, flash) = (0f, 0f, 0f);
                rounds.Clear();
                match.TestMove(at + side * 24f, new[] { robot });
                yield return new WaitForSecondsRealtime(3f);
                yield return Watch(3f);
                Note($"SWARM runs and fires: {Pace()}; {Fire()}; foot slides {(slipTime > 0f ? slip / slipTime * 100f : 0f):0.0} cm/s");
                for (int i = 0; i < 3; i++)
                {
                    stage.World.Suspended = true;
                    yield return Shot($"tembak-lari{i + 1}", i == 1 ? new Vector3(-2f, .6f, 2.4f) : new Vector3(2.8f, .5f, .9f), 3.2f, new Vector3(0f, 1.7f, 1f), false, torso);
                    stage.World.Suspended = false;
                    yield return new WaitForSecondsRealtime(.3f);
                }
                stage.World.Suspended = true;
                match.TestCombatEvent = null;
                match.SandboxClear(1);
                yield return new WaitForSecondsRealtime(4.5f);
                Note($"SWARM at rest again: torso {Mathf.DeltaAngle(model.eulerAngles.y, torso.eulerAngles.y):0.0} deg (box straight ahead = -10), gun {Mathf.DeltaAngle(0f, gun.eulerAngles.x):0.0} deg");
                yield return Shot("selesai", new Vector3(1.5f, .8f, 2.6f), 2.9f, new Vector3(0f, 1.9f, .6f));
            }

            // ----- Two of them against one rifle squad, as a player sees it -----
            if (WantedPart("perang") || request.map.Split(',').Contains("film"))
            {
                var at = b.Home;
                match.SandboxClear(0);
                yield return new WaitForSecondsRealtime(1f);
                stage.Look(at, 40f, 50f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                stage.Spawn(key, 0, at + Vector3.left * 4f);
                stage.Spawn(key, 0, at + Vector3.right * 4f);
                yield return new WaitForSecondsRealtime(1.5f);
                Live(at + Vector3.forward * 10f, 24f);
                yield return new WaitForSecondsRealtime(.8f);
                int fired = 0;
                match.TestCombatEvent = p => { if (p[2] == "v2_muzzle" && match.TestIds(key).Contains(int.Parse(p[10]))) fired++; };
                var film = new Film(this, view, b.Tag + "-film");
                // Inside the reach of both sides (24 m and 25 m), so nobody has to be sent forward.
                stage.Spawn("robot_infanteri", 1, at + Vector3.forward * 19f);
                float begun = Time.realtimeSinceStartup;
                var (gun34, end34) = (SoundBank.Find("mg34"), SoundBank.Find("mg34_ekor"));
                var (loops, ends, other) = (0, end34.Heard, SoundBank.Find("gatling").Heard);
                while (Time.realtimeSinceStartup < begun + 26f && (fired == 0 || match.TestIdsAnyTeam("robot_infanteri") > 0))
                {
                    loops = Mathf.Max(loops, gun34.Playing);
                    yield return null;
                }
                Note($"SWARM two of them against one rifle squad: {fired} rounds; squad gone {match.TestIdsAnyTeam("robot_infanteri") == 0} after {Time.realtimeSinceStartup - begun:0.0} s, robots left {match.TestIds(key).Length}");
                yield return new WaitForSecondsRealtime(2f);
                Note($"SWARM sound: {loops} MG34 loops at once, closed by its ring-out {end34.Heard - ends} times, still sounding {gun34.Playing}; old gatling sound heard {SoundBank.Find("gatling").Heard - other} times");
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
                if (other.Key == null) Note("ERROR SWARM no robot of the other team");
                else
                    foreach (var (name, distance, pitch, yaw) in new[] { ("dekat", 3f, 20f, 25f), ("rts", 32f, 55f, 0f) })
                    {
                        match.SetPaused(true);
                        Pose(view, stage.World.SurfaceHeight, other.Position, distance, pitch, yaw);
                        view.transform.position += Vector3.up * 1.7f;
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
