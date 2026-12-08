#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Rts.Ui
{
    // Editor-only replay of the real bridge traffic recorded by test_light_tank_motion.py.
    internal sealed class LightTankMotionCapture : MonoBehaviour
    {
        [Serializable]
        private sealed class Request
        {
            public string before, after;
            public int move, turn, brake, fire;
            public string lateral;
            public int lateralFrame, lateralUnit;
            public string roster;
        }

        private const int Width = 960, Height = 540;
        private readonly Dictionary<string, (Vector3 Position, Quaternion Heading, Quaternion Aim, Vector3 Muzzle)> reference = new();
        private string folder;
        private Request request;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Schedule()
        {
            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/RtsUiCheck"));
            string path = Path.Combine(folder, "light-motion-request.json");
            if (!File.Exists(path)) return;
            var run = new GameObject("Light Tank motion capture").AddComponent<LightTankMotionCapture>();
            run.folder = folder;
            run.request = JsonUtility.FromJson<Request>(File.ReadAllText(path));
            File.Delete(path);
        }

        private IEnumerator Start()
        {
            yield return null;
            var report = new List<string>();
            try
            {
                if (!string.IsNullOrEmpty(request.before))
                {
                    Replay(request.before, false, report);
                    Replay(request.after, true, report);
                }
                if (!string.IsNullOrEmpty(request.lateral)) ReplayLateralShot(report);
                if (!string.IsNullOrEmpty(request.roster)) ReplayRoster(report);
                report.Add("PASS");
            }
            catch (Exception exception)
            {
                report.Add(exception.ToString());
                Debug.LogException(exception);
            }
            File.WriteAllLines(Path.Combine(folder, "light-motion-render-test.txt"), report);
            Destroy(gameObject);
        }

        private void Replay(string path, bool local, List<string> report)
        {
            string mode = local ? "unity" : "recoil";
            var match = Faction2Match.Create(productionTest: false, connect: false);
            try
            {
                if (!local) match.Receive("POSEMODE|RECOIL");
                var selectedFrames = new Dictionary<int, string>
                {
                    [request.move] = "jalan", [request.turn] = "belok",
                    [request.brake] = "rem", [request.fire] = "tembak",
                };
                var sceneView = match.GetComponent<GalanganPathTest>().View;
                var subjectId = "";
                Transform subject = null;
                int frame = 0, count = 0;
                foreach (string line in File.ReadLines(path))
                {
                    if (line.StartsWith("SUBJECT|", StringComparison.Ordinal))
                        subjectId = line.Substring(8);
                    if (line.StartsWith("FRAME|", StringComparison.Ordinal))
                        frame = int.Parse(line.Substring(6));
                    match.Receive(line);
                    if (line != "END") continue;
                    match.Present(1f, 1f / TrackedVehicleMotion.SampleRate);
                    if (subject == null && subjectId.Length != 0)
                        subject = match.transform.Find("Light Tank " + subjectId);
                    if (subject == null) continue;
                    CheckTracks(subject);
                    if (!selectedFrames.TryGetValue(frame, out var still)) continue;
                    var aim = subject.Find("laras").rotation;
                    var muzzle = subject.Find("moncong").position;
                    if (local)
                    {
                        var expected = reference[still];
                        Require(Vector3.Distance(subject.position, expected.Position) < .001f, "Root position changed");
                        Require(Quaternion.Angle(subject.rotation, expected.Heading) < .1f, "Root heading changed");
                        Require(Quaternion.Angle(aim, expected.Aim) < .1f, "Barrel aim changed");
                        Require(Vector3.Distance(muzzle, expected.Muzzle) < .001f, "Native muzzle socket moved");
                    }
                    else reference.Add(still, (subject.position, subject.rotation, aim, muzzle));

                    Capture(sceneView, reference[still].Position, Path.Combine(folder, $"light-motion-{mode}-{still}.png"));
                    var chassis = subject.Find("Visual chassis");
                    float tilt = Quaternion.Angle(chassis.localRotation, Quaternion.identity);
                    report.Add($"{mode} {still} frame={frame} tilt={tilt:F3}°");
                    count++;
                    if (count == selectedFrames.Count) break;
                }
                Require(count == 4, $"Expected four complete snapshots for {mode}, found {count}.");
                if (local) ProbeDirections(subject, report);
            }
            finally
            {
                match.gameObject.SetActive(false);
                DestroyImmediate(match.gameObject);
            }
        }

        private static void CheckTracks(Transform subject)
        {
            var chassis = subject.Find("Visual chassis");
            foreach (string side in new[] { "kiri", "kanan" })
                Require(chassis.Cast<Transform>().Count(x => x.name.StartsWith("track_" + side) && x.gameObject.activeSelf) == 1,
                    "Expected one visible track phase per side");
        }

        private void ReplayRoster(List<string> report)
        {
            var match = Faction2Match.Create(productionTest: false, connect: false);
            try
            {
                var camera = match.GetComponent<GalanganPathTest>().View;
                var subjects = new Dictionary<string, string>();
                var previous = new Dictionary<Transform, Quaternion>();
                var moving = new HashSet<string>();
                var frames = new HashSet<int>();
                int frame = 0;
                foreach (string line in File.ReadLines(request.roster))
                {
                    if (line.StartsWith("AUDIT|", StringComparison.Ordinal))
                        foreach (string entry in line[6..].Split(','))
                        {
                            var unit = entry.Split(':');
                            subjects.Add(unit[0], unit[1]);
                        }
                    if (line.StartsWith("FRAME|", StringComparison.Ordinal))
                        frame = int.Parse(line[6..]);
                    match.Receive(line);
                    if (line != "END") continue;
                    match.Present(1f, 1f / TrackedVehicleMotion.SampleRate);
                    if (frame < 43 || frame > 312 || subjects.Count == 0) continue;
                    frames.Add(frame);
                    foreach (Transform subject in match.transform)
                    {
                        if (!subjects.TryGetValue(subject.name[(subject.name.LastIndexOf(' ') + 1)..], out string key))
                            continue;
                        var walker = subject.GetComponent<WalkerMotion>();
                        var vehicle = subject.GetComponent<TrackedVehicleMotion>();
                        Require((walker != null) != (vehicle != null), $"{key} has no local locomotion");
                        IEnumerable<Transform> parts = walker != null ? walker.DriveParts : vehicle.DriveParts;
                        var trackPhases = parts.Where(part => part.name.StartsWith("track_", StringComparison.Ordinal)).ToArray();
                        if (trackPhases.Length > 0)
                            Require(trackPhases.Count(part => part.gameObject.activeSelf) == 2, $"{key} rendered an invalid track phase count");
                        foreach (var part in parts)
                        {
                            if (previous.TryGetValue(part, out var old) && Quaternion.Angle(old, part.localRotation) > 1f)
                                moving.Add(key);
                            previous[part] = part.localRotation;
                        }
                        if (frame == 105 && (key == "robot_anti_swarm_f2" || key == "riot_tank_f2"))
                            Capture(camera, subject.position, Path.Combine(folder, $"faction2-motion-{key}.png"));
                    }
                }
                Require(moving.Count == 12, $"Only {moving.Count} of 12 unit types animated");
                int turning = 0, recoiling = 0;
                foreach (Transform subject in match.transform)
                {
                    if (!subjects.ContainsKey(subject.name[(subject.name.LastIndexOf(' ') + 1)..])) continue;
                    var vehicle = subject.GetComponent<TrackedVehicleMotion>();
                    if (vehicle == null) continue;
                    var wheels = vehicle.DriveParts.Where(part => part.name.StartsWith("roda_", StringComparison.Ordinal))
                        .ToDictionary(part => part, part => part.localPosition.x + part.GetComponent<MeshFilter>().sharedMesh.bounds.center.x);
                    vehicle.SetMode(true);
                    var before = wheels.Keys.ToDictionary(part => part, part => part.localRotation);
                    subject.rotation *= Quaternion.Euler(0, 4f, 0);
                    vehicle.Present(1f / 30f, frame);
                    foreach (var wheel in wheels)
                    {
                        float angle = Signed(before[wheel.Key], wheel.Key.localRotation);
                        Require(angle * wheel.Value < 0, $"{subject.name} wheel on the wrong side of the turn: {wheel.Key.name}");
                    }
                    if (vehicle.RecoilPart != null)
                    {
                        var barrel = vehicle.RecoilPart;
                        var muzzle = subject.Find("moncong");
                        Vector3 rest = barrel.localPosition, anchor = muzzle.localPosition;
                        vehicle.Fire(frame);
                        vehicle.Present(1f / 30f, frame + 1.7f);
                        float kick = Vector3.Dot(rest - barrel.localPosition, barrel.localRotation * Vector3.forward);
                        Require(kick > .06f && muzzle.localPosition == anchor, $"{subject.name} recoil did not stay on the barrel");
                        recoiling++;
                    }
                    turning++;
                }
                Require(turning == 9, $"Expected to check all nine vehicles, found {turning}");
                Require(recoiling == 8, $"Expected to check eight armed vehicles, found {recoiling}");
                report.Add($"Local Unity locomotion verified for {moving.Count} units across {frames.Count} moving frames.");
                report.Add($"Opposite wheel directions in a right pivot verified for {turning} vehicles.");
                report.Add($"Barrel kick and stable native muzzle verified for {recoiling} armed vehicles.");
            }
            finally
            {
                match.gameObject.SetActive(false);
                DestroyImmediate(match.gameObject);
            }
        }

        private void ReplayLateralShot(List<string> report)
        {
            var match = Faction2Match.Create(productionTest: false, connect: false);
            try
            {
                var terrain = match.GetComponent<GalanganPathTest>();
                var camera = terrain.View;
                Transform shooter = null;
                Vector3 nativeMuzzle = default, drawnMuzzle = default;
                bool gotPose = false, gotFire = false;
                int frame = 0;
                foreach (string line in File.ReadLines(request.lateral))
                {
                    if (line.StartsWith("FRAME|", StringComparison.Ordinal))
                        frame = int.Parse(line.Substring(6));
                    if (line.StartsWith("FIRE|", StringComparison.Ordinal))
                    {
                        var fields = line.Split('|');
                        if (int.Parse(fields[2]) == request.lateralFrame && int.Parse(fields[3]) == request.lateralUnit)
                        {
                            float Read(int i) => float.Parse(fields[i], System.Globalization.CultureInfo.InvariantCulture) / 8f;
                            nativeMuzzle = new Vector3(Read(4) - terrain.HalfWidth, Read(5), Read(6) - terrain.HalfDepth);
                            gotFire = true;
                        }
                    }
                    match.Receive(line);
                    if (line != "END") continue;
                    match.Present(1f, 1f / TrackedVehicleMotion.SampleRate);
                    shooter ??= match.transform.Find($"Light Tank {request.lateralUnit}");
                    if (shooter != null && frame == request.lateralFrame)
                    {
                        drawnMuzzle = shooter.Find("moncong").position;
                        gotPose = true;
                    }
                    if (frame < request.lateralFrame + 3) continue;
                    Require(gotPose && gotFire, "Side shot capture missed the Recoil event or its pose");
                    float deviation = Vector3.Distance(drawnMuzzle, nativeMuzzle);
                    Require(deviation < .5f, $"Side shot muzzle offset: {deviation:F3} m");
                    Vector3 focus = Vector3.Lerp(shooter.position, shooter.Find("moncong").position, .5f);
                    Capture(camera, focus, Path.Combine(folder, "light-motion-unity-tembak-samping.png"));
                    report.Add($"Side shot frame {request.lateralFrame}, muzzle offset {deviation:F3} m.");
                    return;
                }
                throw new InvalidOperationException("Lateral shot capture ended early.");
            }
            finally
            {
                match.gameObject.SetActive(false);
                DestroyImmediate(match.gameObject);
            }
        }

        private static void ProbeDirections(Transform subject, List<string> report)
        {
            var motion = subject.GetComponent<TrackedVehicleMotion>();
            var chassis = subject.Find("Visual chassis");
            var left = chassis.Find("roda_1_kanan");
            var right = chassis.Find("roda_1_kiri");
            motion.SetMode(true);
            var initialLeft = left.localRotation;
            var initialRight = right.localRotation;
            subject.rotation *= Quaternion.Euler(0, 8, 0);
            motion.Present(1f / 30f, 1000);
            float leftTurn = Signed(initialLeft, left.localRotation);
            float rightTurn = Signed(initialRight, right.localRotation);
            Require(leftTurn > 1 && rightTurn < -1, "A right pivot must roll the outside track forward and the inside track backward");
            initialLeft = left.localRotation;
            initialRight = right.localRotation;
            subject.position -= subject.forward * .13f;
            motion.Present(1f / 30f, 1001);
            Require(Signed(initialLeft, left.localRotation) < -1 && Signed(initialRight, right.localRotation) < -1,
                "Backing up must reverse both wheels");
            CheckTracks(subject);
            report.Add($"Turn in place {leftTurn:F2}° / {rightTurn:F2}°. Reverse confirmed on both sides.");
        }

        private static float Signed(Quaternion from, Quaternion to) =>
            Vector3.SignedAngle(from * Vector3.forward, to * Vector3.forward, Vector3.right);

        private static void Require(bool condition, string error)
        {
            if (!condition) throw new InvalidOperationException(error);
        }

        private static void Capture(Camera camera, Vector3 root, string path)
        {
            var lookAt = root + Vector3.up * .8f;
            var origin = lookAt + new Vector3(9.6f, 10.2f, -8.6f);
            camera.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(lookAt - origin));
            camera.orthographicSize = 5.8f;
            camera.aspect = Width / (float)Height;
            var target = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            var image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            try
            {
                RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = target });
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                DestroyImmediate(image);
            }
        }
    }
}
#endif
