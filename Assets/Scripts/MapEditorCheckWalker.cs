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
    /// The parts that every robot on two legs needs in its test stage: model, pose for pose against its Blender demo, walk, card, the other
    /// team's colour, its end. A new robot describes itself in a Walker and brings only its own weapon parts (example: MapEditorCheckHeavy.cs).
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        // Read straight from the Blender objects (the asset's cek/benar.py), see DemoPiece. still: standing at ease, legs straight; its torso and
        // arms are also what the unit script holds while walking. aimscript: the aiming pose the way the script gives it; aim: the same
        // moment in the demo (bent knees).
        [Serializable] private sealed class WalkerPoses { public float stride; public int count; public DemoPiece[] rest, walk, still, aim, aimscript; }

        private sealed class Walker
        {
            internal string Label, Truth, Clip;     // name in the report, file with the demo poses, gait clip in Resources/Faction2/Gaits
            internal float Speed, Height, Half;     // m/s; height that the pictures aim at and half of what they show
            internal string[] Live, Steady;         // pieces that Recoil turns; those that must keep pointing at the target while it walks
            internal BuildingScene Scene;
            internal WalkerPoses Poses;

            // From a direction in its own axes (right, up, front), at a point in the same axes.
            internal void Aim(Vector3 from, float scale, Vector3 target, Transform axes = null)
            {
                var (view, model) = (Scene.View, Scene.Model);
                var turn = Quaternion.Euler(0f, (axes == null ? model : axes).eulerAngles.y, 0f);
                var direction = turn * from.normalized;
                view.transform.rotation = Quaternion.LookRotation(-direction, Vector3.up);
                view.transform.position = model.position + turn * target + direction * (scale / Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad));
            }

            internal void Live0(Vector3 at, float scale)
            {
                Scene.Stage.World.Suspended = false;
                Scene.Match.TestFocus(at);
                Scene.Stage.World.TestScale(scale);
            }
        }

        private Walker MakeWalker(BuildingScene scene, string label, string truth, string clip, float speed, float height, float half, string[] live, string[] steady) =>
            new() { Scene = scene, Label = label, Truth = truth, Clip = clip, Speed = speed, Height = height, Half = half, Live = live, Steady = steady,
                Poses = JsonUtility.FromJson<WalkerPoses>(File.ReadAllText(Path.Combine(Folder, truth))) };

        // Standing and aiming in the match itself: the hips go down by the clip's `crouch`, and the knees bend the way they do in the demo.
        // Needs Faction2Match.TestMoveHeld, or the legs stand still while the camera is held.
        private void WalkerAims(Walker w, float crouch)
        {
            var legs = w.Poses.aim.Where(p => new[] { "pinggul", "paha", "betis", "telapak", "selang" }.Any(p.name.StartsWith)).ToArray();
            string worst = Worst(legs, 0, w.Scene.Model, w.Scene.Part, out float far, out float bent);
            float low = w.Scene.Match.TestStoop(w.Scene.Id);
            Note($"{w.Label} aims in the match, legs against the demo: {worst}, hips {low * 100f:0.0} cm lower");
            if (far > .12f || bent > 10f || low < .8f * crouch) Note($"ERROR {w.Label} its legs while it aims are not as in the demo");
        }

        // A picture while the game stands still.
        private IEnumerator WalkerPhoto(Walker w, string name, Vector3 from, float scale, Vector3 target)
        {
            w.Scene.Match.SetPaused(true);
            w.Aim(from, scale, target);
            yield return new WaitForSecondsRealtime(.3f);
            yield return Capture(w.Scene.View, $"{w.Scene.Tag}-{name}.png");
            w.Scene.Resume();
        }

        // The piece that is farthest from its place in the demo and the one that is turned most, seen from `on`.
        private static string Worst(DemoPiece[] poses, int sample, Transform on, Func<string, Transform> part, out float metres, out float degrees)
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

        private IEnumerator WalkerModel(Walker w)
        {
            var (b, model) = (w.Scene, w.Scene.Model);
            var filters = model.GetComponentsInChildren<MeshFilter>().Where(f => f.sharedMesh != null).ToArray();
            var material = model.GetComponentInChildren<MeshRenderer>().sharedMaterial;
            var textures = new[] { "_BaseMap", "_Mask" }.Select(n => (Texture2D)material.GetTexture(n)).ToArray();
            Note($"{w.Label} triangles {filters.Sum(f => f.sharedMesh.triangles.Length / 3)} in {filters.Length} meshes, scale {model.lossyScale.x:0.000}, pbr {material.GetFloat("_Pbr")}, textures "
                + string.Join(", ", textures.Select(t => $"{t.width} {t.format} mips {t.mipmapCount} streamed {t.streamingMipmaps}")));
            Note($"{w.Label} called {b.Match.SandboxCatalog().First(entry => entry.Key == b.Key)}");
            Note($"{w.Label} at ease on the slope against the demo: {Worst(w.Poses.still, 0, model, b.Part, out _, out _)}; {b.Match.TestGaitInfo()}");
            var middle = new Vector3(0f, w.Height, .1f);
            foreach (var (name, from) in new[] { ("depan", new Vector3(1.5f, .8f, 2.6f)), ("kanan", new Vector3(3f, .5f, .3f)), ("kiri", new Vector3(-2.6f, .7f, 1.5f)), ("belakang", new Vector3(1.3f, 1.2f, -2.6f)) })
                yield return WalkerPhoto(w, "model-" + name, from, w.Half, middle);
            foreach (float scale in new[] { 32f, 60f, 130f })   // from a player's camera, then far enough for its icon
            {
                w.Live0(model.position, scale);
                yield return new WaitForSecondsRealtime(.6f);
                yield return ScreenShot($"{b.Tag}-rts{scale:0}.png", true);
            }
            b.Stage.World.Suspended = true;
        }

        // Every piece, every sample of the walk, on a flat floor high above the map, moved by hand in the demo's steps.
        private IEnumerator WalkerPose(Walker w)
        {
            var (b, truth) = (w.Scene, w.Poses);
            var bench = Instantiate(b.Model.gameObject);
            DestroyImmediate(bench.GetComponent<RobotGait>());
            var root = bench.transform;
            float floor = b.Model.position.y + 60f;
            root.SetPositionAndRotation(new Vector3(b.Home.x, floor, b.Home.z), Quaternion.Euler(0f, 30f, 0f));
            var parts = truth.rest.ToDictionary(p => p.name, p => bench.GetComponentsInChildren<Transform>(true).First(t => t.name == p.name));
            foreach (var piece in truth.rest) parts[piece.name].SetLocalPositionAndRotation(piece.At(0), Quaternion.identity);
            // What Recoil owns: torso, arms, guns, and the sign that tells the player of the clip that the robot aims.
            var live = new HashSet<string>(w.Live) { "tanda" };
            void Recoil(DemoPiece[] pose, bool aims)
            {
                foreach (var piece in pose) if (live.Contains(piece.name)) parts[piece.name].SetLocalPositionAndRotation(piece.At(0), piece.Turn(0));
                parts["tanda"].SetLocalPositionAndRotation(truth.rest.First(p => p.name == "tanda").At(0), pose.First(p => p.name == "badan").Turn(0) * Quaternion.Euler(aims ? 30f : 0f, 0f, 0f));
            }
            var gait = bench.AddComponent<RobotGait>();
            bool fits = gait.Configure(parts, w.Speed, _ => floor, t => live.Contains(t.name), true)
                && gait.UseClip(Resources.Load<TextAsset>("Faction2/Gaits/" + w.Clip).text);
            Note($"{w.Label} bench: clip fits {fits}");
            if (!fits) Note($"ERROR {w.Label} the clip does not fit the model");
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
                Note($"{w.Label} bench at ease against the demo: {standing}");
                if (off > .004f || bent > .5f) Note($"ERROR {w.Label} at ease it differs from the demo");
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
                for (int i = 0; i < 2 * truth.count; i++) Step(1, truth.still, false);
                int phase = Nearest(), misses = 0;
                float far = 0f, most = 0f;
                string worst = "";
                for (int i = 0; i < truth.count; i++)
                {
                    string here = Worst(truth.walk, (phase + i) % truth.count, root, n => parts[n], out float metres, out float degrees);
                    if (metres > far || degrees > most) worst = $"sample {(phase + i) % truth.count}: {here}";
                    (far, most) = (Mathf.Max(far, metres), Mathf.Max(most, degrees));
                    if (Nearest() != (phase + i) % truth.count) misses++;
                    Step(1, truth.still, false);
                }
                Note($"{w.Label} bench walk against the demo, {truth.count} samples of {truth.walk.Length} pieces: at most {far * 1000f:0.0} mm and {most:0.00} deg ({worst}), order wrong {misses}");
                if (far > .004f || most > .5f || misses > 0) Note($"ERROR {w.Label} the walk differs from the demo");
                // Aiming while it walks: the guns keep the direction Recoil gives them, whatever the body does under them.
                Quaternion Want(string name) => truth.aimscript.First(p => p.name == name).Turn(0);
                float swing = 0f, nod = 0f, free = 0f;
                for (int i = 0; i < truth.count; i++)
                {
                    Step(1, truth.aimscript, false);
                    free = Mathf.Max(free, Quaternion.Angle(Want("badan"), parts["badan"].localRotation));
                }
                for (int i = 0; i < truth.count; i++)
                {
                    Step(1, truth.aimscript, true);
                    foreach (string gun in w.Steady) swing = Mathf.Max(swing, Quaternion.Angle(Want(gun), parts[gun].localRotation));
                    nod = Mathf.Max(nod, Quaternion.Angle(Want("badan"), parts["badan"].localRotation));
                }
                Note($"{w.Label} bench walking and aiming: guns turn {swing:0.00} deg away, torso sways {nod:0.0} deg ({free:0.0} without the calm)");
                if (swing > .3f) Note($"ERROR {w.Label} a gun sways while aiming");
                for (int i = 0; i < 60; i++) Step(0, truth.aimscript, true);
                string aiming = Worst(truth.aim, 0, root, n => parts[n], out off, out bent);
                Note($"{w.Label} bench standing and aiming against the demo: {aiming}");
                if (off > .03f || bent > 2f) Note($"ERROR {w.Label} aiming it differs from the demo");
            }
            Destroy(bench);
            yield return null;
        }

        private IEnumerator WalkerCard(RtsInterface ui, Walker w)
        {
            var b = w.Scene;
            w.Live0(b.Model.position, 32f);
            b.Match.TestSelectIds(b.Id);
            yield return new WaitForSecondsRealtime(1f);
            yield return ScreenShot(b.Tag + "-kartu.png", true);
            ui.TestHudCard(b.Match.SandboxCatalog().First(entry => entry.Key == b.Key).Id);
            yield return new WaitForSecondsRealtime(.5f);
            yield return ScreenShot(b.Tag + "-rincian.png", true);
            ui.TestHudCard(null);
            b.Stage.World.Suspended = true;
        }

        /// <summary>Speed of the drawn model per frame, and how far the soles slide while they stand on the ground.</summary>
        private sealed class Footing
        {
            private readonly Walker walker;
            private readonly List<float> pace = new();
            private float slip, slipTime, sink;
            internal float Mean;
            internal Footing(Walker walker) => this.walker = walker;

            internal IEnumerator Watch(float seconds)
            {
                (slip, slipTime, sink) = (0f, 0f, 0f);
                pace.Clear();
                var (b, model) = (walker.Scene, walker.Scene.Model);
                var feet = new[] { b.Part("telapak_kanan"), b.Part("telapak_kiri") };
                float low = -walker.Poses.rest.First(p => p.name == "telapak_kanan").At(0).y;     // the sole under the ankle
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
                        float now = at.y - b.Stage.World.SurfaceHeight(at), then = was[i].y - b.Stage.World.SurfaceHeight(was[i]);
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
                Mean = way.magnitude / (Time.time - began);
            }

            internal string Pace()
            {
                var sorted = pace.OrderBy(v => v).ToList();
                return $"{Mean:0.00} m/s ({pace.Count} frames, 5% below {sorted[sorted.Count / 20]:0.00}, 5% above {sorted[sorted.Count * 19 / 20]:0.00}, {pace.Count(v => v < .3f * Mean)} nearly still)";
            }

            internal string Slide() => $"sole on the ground slides {(slipTime > 0f ? slip / slipTime * 100f : 0f):0.0} cm/s over {slipTime:0.0} s, lowest {sink * 100f:0.0} cm";
        }

        private IEnumerator WalkerWalk(Walker w)
        {
            var (b, model, steps) = (w.Scene, w.Scene.Model, new Footing(w));
            var start = model.position;
            b.Match.TestMove(start - model.forward * 34f, new[] { b.Id });   // about turn first
            w.Live0(start - model.forward * 14f, 34f);
            yield return new WaitForSecondsRealtime(4f);
            yield return steps.Watch(2.5f);
            Note($"{w.Label} walks {steps.Pace()}; {steps.Slide()}; {b.Match.TestGaitInfo()}");
            if (Mathf.Abs(steps.Mean - w.Speed) > .05f * w.Speed) Note($"ERROR {w.Label} walking speed");
            for (int i = 0; i < 4; i++)
            {
                b.Stage.World.Suspended = true;
                yield return WalkerPhoto(w, $"jalan{i + 1}", i < 2 ? new Vector3(3f, .35f, .4f) : new Vector3(-1.6f, .6f, 2.6f), w.Half, new Vector3(0f, w.Height, .1f));
                b.Stage.World.Suspended = false;
                yield return new WaitForSecondsRealtime(.22f);
            }
            // It must stand before the next part places an enemy around it: still walking, it leaves its own sight.
            b.Match.TestStop(b.Id);
            yield return new WaitForSecondsRealtime(2f);
            b.Stage.World.Suspended = true;
        }

        private IEnumerator WalkerEnemy(Walker w)
        {
            var (b, match, stage) = (w.Scene, w.Scene.Match, w.Scene.Stage);
            match.SandboxClear(0);
            match.SandboxClear(1);
            yield return new WaitForSecondsRealtime(1f);
            stage.Look(b.Home, 40f, 50f, 0f);
            yield return new WaitForSecondsRealtime(.5f);
            stage.Spawn("robot_insinyur", 0, b.Home + Vector3.back * 24f);   // sees it for us
            yield return new WaitForSecondsRealtime(1f);
            stage.Spawn(b.Key, 1, b.Home);
            yield return new WaitForSecondsRealtime(.7f);
            var list = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
            match.TestUnits(list);
            var other = list.FirstOrDefault(u => u.Key == b.Key && u.Team == 1);
            if (other.Key == null) Note($"ERROR {w.Label} no robot of the other team");
            else
                foreach (var (name, distance, pitch, yaw) in new[] { ("dekat", w.Half, 20f, 25f), ("rts", 32f, 55f, 0f) })
                {
                    match.SetPaused(true);
                    Pose(b.View, stage.World.SurfaceHeight, other.Position, distance, pitch, yaw);
                    b.View.transform.position += Vector3.up * (w.Height - .3f);
                    yield return new WaitForSecondsRealtime(.25f);
                    yield return Capture(b.View, $"{b.Tag}-lawan-{name}.png");
                    b.Resume();
                }
            match.SandboxClear(1);
            yield return new WaitForSecondsRealtime(1f);
        }

        // Its end, step by step.
        private IEnumerator WalkerEnd(Walker w)
        {
            var b = w.Scene;
            b.Match.SandboxClear(0);
            yield return new WaitForSecondsRealtime(1f);
            b.Stage.World.Suspended = true;
            yield return Fall(b.Stage, b.Tag, b.Home, 9f, new[] { (b.Key, 0f) });
        }
    }
}
#endif
