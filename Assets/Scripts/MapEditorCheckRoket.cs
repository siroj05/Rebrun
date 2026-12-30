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
    /// Stage "roketf2": the Rocket Artillery F2 "257" (blender-assets/rocket-artillery-257): wheels on the road, the box that rises, turns and
    /// opens as in its Blender demo, twelve rockets out of their own tubes with the fire at the rear, folding up on the way. The angles of the
    /// demo come from Logs/RtsUiCheck/roket-f2-demo.json (cek/benar.py over there). The way out of the factory: stage "vehiclet2:lift:KEY".
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        // Local angles of the joints per simulation frame, `awal` of them before the first rocket; the target is 95 m away, 72 degrees right.
        [Serializable] private sealed class RackPoses { public int fps, awal, roket, jeda; public float[] meja, lengan, pod, atas, bawah; }

        // map: runs only these parts, e.g. "model" or "roda,tembak" (model, kartu, roda, tembak, perang, lawan, mati).
        private IEnumerator RocketTruckF2Run(RtsInterface ui)
        {
            const string key = "artileri_roket_t2_f2", weapon = "rts_artileri_roket_t2_f2";
            const float radius = .74175f, inside = .86f;        // of a wheel; how far a cap sits in its empty tube
            const int reload = 600;                             // frames from salvo to salvo
            BuildingScene b = null;
            yield return OpenBuilding(ui, key, "roket-f2", scene => b = scene);
            if (b == null) yield break;
            var (match, stage, view, model) = (b.Match, b.Stage, b.View, b.Model);
            var w = new Walker { Scene = b, Label = "ROKET", Speed = 3f, Height = 2.3f, Half = 4.2f };
            var combat = match.GetComponentInChildren<CombatEffects>();
            var demo = JsonUtility.FromJson<RackPoses>(File.ReadAllText(Path.Combine(Folder, "roket-f2-demo.json")));
            int truck = b.Id, salvo = demo.roket;
            Transform hull = b.Part("badan"), plate = b.Part("meja"), arms = b.Part("lengan"), box = b.Part("pod"), rear = b.Part("buang");
            // The match hangs every moving part right on the hull, so a joint is read against the part that carries it.
            var joints = new (Transform Part, Transform On)[] { (plate, hull), (arms, plate), (box, arms), (b.Part("pintu_atas"), box), (b.Part("pintu_bawah"), box) };
            var angles = new[] { demo.meja, demo.lengan, demo.pod, demo.atas, demo.bawah };
            Quaternion[] Bends() => joints.Select(j => Quaternion.Inverse(j.On.rotation) * j.Part.rotation).ToArray();
            var tubes = Enumerable.Range(1, salvo).Select(i => b.Part("moncong_roket_" + i)).ToArray();
            var caps = Enumerable.Range(1, salvo).Select(i => b.Part("tutup_" + i)).ToArray();
            var capRest = caps.Select(c => box.InverseTransformPoint(c.position).z).ToArray();
            int Empty() => caps.Where((c, i) => capRest[i] - box.InverseTransformPoint(c.position).z > inside - .02f).Count();
            // Where the box may be seen from: directions in the axes of the turntable.
            void Watch(Vector3 from, float scale, Vector3 target) => w.Aim(from, scale, target, plate);

            // ----- Model, textures, pictures -----
            if (WantedPart("model"))
            {
                var filters = model.GetComponentsInChildren<MeshFilter>().Where(f => f.sharedMesh != null).ToArray();
                var material = hull.GetComponent<MeshRenderer>().sharedMaterial;
                var textures = new[] { "_BaseMap", "_Mask" }.Select(n => (Texture2D)material.GetTexture(n)).ToArray();
                int shown = filters.Sum(f => f.sharedMesh.triangles.Length / 3);
                var body = new Bounds(model.position, Vector3.zero);
                foreach (var f in filters)
                    foreach (var v in f.sharedMesh.vertices) body.Encapsulate(model.position + Quaternion.Inverse(model.rotation) * (f.transform.TransformPoint(v) - model.position));
                Note($"ROKET triangles {shown} in {filters.Length} meshes, scale {model.lossyScale.x:0.000}, {body.size.x:0.00} x {body.size.z:0.00} x {body.max.y - model.position.y:0.00} m, pbr {material.GetFloat("_Pbr")}, textures "
                    + string.Join(", ", textures.Select(t => $"{t.width} {t.format} mips {t.mipmapCount} streamed {t.streamingMipmaps}")));
                if (shown > 17000 || textures.Any(t => t.format != TextureFormat.RGBA32 && t.format != TextureFormat.RGB24)) Note("ERROR ROKET too many triangles, or a compressed texture");
                Note($"ROKET called {match.SandboxCatalog().First(entry => entry.Key == key)}");
                foreach (var (name, from) in new[] { ("depan", new Vector3(1.6f, 1f, 2.5f)), ("kiri", new Vector3(-3f, .7f, .6f)), ("belakang", new Vector3(1.5f, 1.3f, -2.6f)) })
                    yield return WalkerPhoto(w, "model-" + name, from, w.Half, new Vector3(0f, w.Height, 0f));
                foreach (float scale in new[] { 32f, 60f, 130f })   // from a player's camera, then far enough for its icon
                {
                    w.Live0(model.position, scale);
                    yield return new WaitForSecondsRealtime(.6f);
                    yield return ScreenShot($"{b.Tag}-rts{scale:0}.png", true);
                }
                stage.World.Suspended = true;
            }

            if (WantedPart("kartu")) yield return WalkerCard(ui, w);

            // ----- Wheels: they roll as far as the truck drives, the front pair steers, the closed box rocks along with the hull -----
            var wheels = new[] { "roda_kiri_01", "roda_kanan_01", "roda_kiri_02", "roda_kanan_02" }.Select(b.Part).ToArray();
            float airLow = 9f, airHigh = -9f;
            void Air()      // height of the wheels over the ground as drawn
            {
                foreach (var wheel in wheels)
                {
                    float air = wheel.position.y - stage.World.SurfaceHeight(wheel.position) - radius;
                    (airLow, airHigh) = (Mathf.Min(airLow, air), Mathf.Max(airHigh, air));
                }
            }
            if (WantedPart("roda"))
            {
                Transform knuckle = b.Part("kemudi_kiri");
                var start = model.position;
                var road = new[] { new Vector3(2f, 0f, 20f), new Vector3(20f, 0f, 15f), new Vector3(12f, 0f, -4f), new Vector3(-8f, 0f, 5f) };
                w.Live0(start + new Vector3(4f, 0f, 6f), 34f);
                float slip = 0f, way = 0f, steerLow = 0f, steerHigh = 0f, tilt = 0f, top = 0f;
                var film = new Film(this, view, $"{b.Tag}-jalan");
                for (int leg = 0; leg < road.Length; leg++)
                {
                    match.TestMove(start + road[leg], new[] { truck });
                    var was = wheels.Select(t => (t.position, t.up)).ToArray();
                    yield return null;
                    for (float end = Time.realtimeSinceStartup + 14f; Time.realtimeSinceStartup < end;)
                    {
                        if (film != null) w.Aim(new Vector3(2.6f, .8f, 1.7f), 4.3f, new Vector3(0f, 2.2f, 0f));
                        for (int i = 0; i < wheels.Length; i++)
                        {
                            Vector3 axle = wheels[i].right, ahead = Vector3.Cross(axle, Vector3.up).normalized;
                            float hub = Vector3.Dot(wheels[i].position - was[i].Item1, ahead);
                            slip += Mathf.Abs(Vector3.SignedAngle(Vector3.ProjectOnPlane(was[i].Item2, axle), wheels[i].up, axle) * Mathf.Deg2Rad * radius - hub);
                            way += Mathf.Abs(hub);
                            top = Mathf.Max(top, Mathf.Abs(hub) / Mathf.Max(.0001f, Time.deltaTime));
                            was[i] = (wheels[i].position, wheels[i].up);
                        }
                        Air();
                        float steer = Mathf.DeltaAngle(0f, knuckle.localEulerAngles.y);
                        (steerLow, steerHigh) = (Mathf.Min(steerLow, steer), Mathf.Max(steerHigh, steer));
                        tilt = Mathf.Max(tilt, Quaternion.Angle(hull.parent.localRotation, Quaternion.identity));
                        var left = start + road[leg] - model.position;
                        left.y = 0f;
                        if (left.magnitude < 3.5f) break;
                        yield return null;
                    }
                    if (leg != 1 || film == null) continue;
                    yield return film.Cut();
                    film = null;
                }
                Note($"ROKET wheels: {way / 4f:0} m driven, slip {(way > 0f ? slip / way * 100f : 0f):0.00} % of the way, up to {top:0.0} m/s; front wheels steer {steerLow:0} to {steerHigh:0} deg; "
                    + $"hull tilts up to {tilt:0.0} deg; wheels {airLow * 100f:0} to {airHigh * 100f:0} cm over the ground; box moved {Quaternion.Angle(box.localRotation, Quaternion.identity):0.0} deg on the way");
                if (way / 4f < 45f || slip / way > .02f) Note("ERROR ROKET wheels slip, or it did not drive");
                if (steerLow > -10f && steerHigh < 10f) Note("ERROR ROKET front wheels do not steer");
                match.TestStop(truck);
                yield return new WaitForSecondsRealtime(1.5f);
                stage.World.Suspended = true;
            }

            // ----- Every rocket as Recoil reports it, against the box as drawn -----
            var rockets = new List<(int Frame, float Time, float Beside)>();
            float moved = 0f;      // largest way from Recoil's tube to the drawn one
            void Listen()
            {
                rockets.Clear();
                moved = 0f;
                match.TestCombatEvent = p =>
                {
                    if (match.TestMuzzle.Shooter == truck) moved = Mathf.Max(moved, Vector3.Distance(match.TestMuzzle.Drawn, match.TestMuzzle.Native));   // of the rocket before
                    if (p[2] != "v2_muzzle" || int.Parse(p[10]) != truck || model == null) return;
                    if (p[14] != "roket_t2") Note($"ERROR ROKET its rockets come as {p[14]}");
                    rockets.Add((int.Parse(p[11]), Time.realtimeSinceStartup, Vector3.Angle(new Vector3(EventNumber(p[6]), EventNumber(p[7]), EventNumber(p[8])), box.forward)));
                };
            }
            string Told()
            {
                if (rockets.Count == 0) { Note("ERROR ROKET no rocket left"); return "none"; }
                var groups = new List<List<int>>();
                foreach (int f in rockets.Select(r => r.Frame).OrderBy(f => f))
                {
                    if (groups.Count == 0 || f - groups[^1][^1] > 60) groups.Add(new());
                    groups[^1].Add(f);
                }
                var gaps = groups.SelectMany(g => g.Skip(1).Select((f, i) => f - g[i])).Distinct().OrderBy(v => v).ToArray();
                var cadence = groups.Skip(1).Select((g, i) => g[0] - groups[i][0]).ToArray();
                if (groups.Take(groups.Count - 1).Any(g => g.Count != salvo) || gaps.Any(g => g != demo.jeda)) Note($"ERROR ROKET salvos of {string.Join("/", groups.Select(g => g.Count))} with {string.Join("/", gaps)} frames between");
                if (cadence.Any(c => Mathf.Abs(c - reload) > 20)) Note($"ERROR ROKET {string.Join("/", cadence)} frames from salvo to salvo");
                return $"{groups.Count} salvos of {string.Join("/", groups.Select(g => g.Count))}, frames between rockets {string.Join("/", gaps)}, between salvos {string.Join(" ", cadence)}, "
                    + $"they leave {rockets.Average(r => r.Beside):0.0} deg beside the tube (at most {rockets.Max(r => r.Beside):0.0}), drawn at most {moved * 100f:0} cm from Recoil's tube";
            }
            IEnumerator NextRocket(float seconds)
            {
                int seen = rockets.Count;
                for (float end = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < end && rockets.Count == seen;) yield return null;
                if (rockets.Count == seen) Note("ERROR ROKET does not fire");
            }

            if (WantedPart("tembak"))
            {
                // The order of the demo: open ground, 72 degrees to the right, 95 m away.
                var at = model.position;
                float heading = model.eulerAngles.y;
                var target = at + Quaternion.Euler(0f, heading + 72f, 0f) * Vector3.forward * 95f;
                int launched = combat.TestBlock.Launched;
                stage.Look(at, 34f, 52f, 0f);
                stage.World.Suspended = true;      // or the match takes its camera back every frame
                yield return new WaitForSecondsRealtime(.5f);
                Listen();
                w.Aim(new Vector3(1.9f, .75f, 2.2f), 5.4f, new Vector3(.4f, 3.1f, 0f));
                var film = new Film(this, view, $"{b.Tag}-tembak-samping");
                yield return new WaitForSecondsRealtime(.4f);
                var seen = new List<(float Time, Quaternion[] Turn)>();
                float ordered = Time.realtimeSinceStartup;
                match.TestAttackGround(target, new[] { truck });
                bool pictured = false;
                for (float end = ordered + 12f; Time.realtimeSinceStartup < end && (rockets.Count < salvo || Time.realtimeSinceStartup < rockets[^1].Time + 1.8f);)
                {
                    seen.Add((Time.realtimeSinceStartup, Bends()));
                    if (!pictured && rockets.Count == 5) { pictured = true; yield return Capture(view, $"{b.Tag}-salvo-depan.png"); continue; }
                    yield return null;
                }
                yield return film.Cut();
                if (rockets.Count > 0)
                {
                    // Unity draws a little behind Recoil: the same delay for the whole sequence, whatever fits best.
                    float best = float.MaxValue, delay = 0f, mean = 0f;
                    string worst = "";
                    for (float shift = -.1f; shift <= .25f; shift += .005f)
                    {
                        float most = 0f, sum = 0f;
                        int count = 0;
                        string where = "";
                        foreach (var (time, turn) in seen)
                        {
                            float f = (time - shift - rockets[0].Time) * demo.fps + demo.awal;
                            int i = Mathf.FloorToInt(f);
                            if (i < 0 || i + 1 >= demo.meja.Length) continue;
                            for (int j = 0; j < joints.Length; j++)
                            {
                                float want = Mathf.Lerp(angles[j][i], angles[j][i + 1], f - i);
                                float off = Quaternion.Angle(turn[j], j == 0 ? Quaternion.Euler(0f, want, 0f) : Quaternion.Euler(want, 0f, 0f));
                                (sum, count) = (sum + off, count + 1);
                                if (off > most) (most, where) = (off, $"{joints[j].Part.name} {i - demo.awal} frames from the first rocket");
                            }
                        }
                        if (count > 0 && most < best) (best, delay, mean, worst) = (most, shift, sum / count, where);
                    }
                    Note($"ROKET first rocket {rockets[0].Time - ordered:0.0} s after the order; box against the demo in {seen.Count} frames: at most {best:0.0} deg ({worst}), {mean:0.00} on average, drawn {delay * 1000f:0} ms behind");
                    if (best > 6f || mean > .8f) Note("ERROR ROKET the box does not move as in the demo");
                }
                Note($"ROKET after the salvo {Empty()} of {salvo} tubes empty, hull turned {Mathf.Abs(Mathf.DeltaAngle(heading, model.eulerAngles.y)):0.0} deg, tubes {Mathf.Asin(box.forward.y) * Mathf.Rad2Deg:0.0} deg up, "
                    + $"rear {Vector3.Distance(rear.position, box.position - box.forward * CombatEffects.RocketBox * .5f):0.0} m from half a box behind its middle");
                if (Empty() != salvo) Note("ERROR ROKET the caps of the empty tubes still show");

                // The second salvo from behind, where the fire comes out; its caps came back before.
                Watch(new Vector3(1.9f, .75f, -2.2f), 6.2f, new Vector3(0f, 3f, -1.2f));
                float left = 22f - (Time.realtimeSinceStartup - rockets[0].Time);
                yield return new WaitForSecondsRealtime(Mathf.Max(0f, left - 3f));
                int empty = salvo, before = rockets.Count;
                film = new Film(this, view, $"{b.Tag}-tembak-belakang");
                for (float end = Time.realtimeSinceStartup + 8f; Time.realtimeSinceStartup < end && rockets.Count == before; empty = Empty()) yield return null;
                if (rockets.Count == before) Note("ERROR ROKET no second salvo");
                if (empty > 1) Note($"ERROR ROKET {empty} tubes still empty when the second salvo starts");     // one: the rocket that has just left
                // One rocket in still pictures: the frame it leaves, and a tenth of a second later.
                yield return NextRocket(1f);
                yield return NextRocket(1f);
                float shot = Time.realtimeSinceStartup;
                foreach (float after in new[] { 0f, .1f })
                {
                    while (Time.realtimeSinceStartup < shot + after) yield return null;
                    yield return Capture(view, $"{b.Tag}-semburan{after * 1000f:0}.png");
                }
                yield return new WaitForSecondsRealtime(3.2f);
                yield return film.Cut();
                Note($"ROKET fires standing: {Told()}");
                if (combat.TestBlock.Launched - launched != rockets.Count) Note($"ERROR ROKET {combat.TestBlock.Launched - launched} launches drawn for {rockets.Count} rockets");
                Note($"ROKET sounds: {(SoundBank.Weapon(weapon)?.fire is { } s ? $"{s} heard {SoundBank.Find(s).Heard}" : "ERROR none")}, of the unit {SoundBank.Unit(key) != null}, missing {string.Join(" ", BattleAudio.Missing)}");

                // Told to go with the box still up: it folds on the way.
                (airLow, airHigh) = (9f, -9f);
                w.Live0(at, 34f);
                w.Aim(new Vector3(2.2f, .8f, 2f), 5.2f, new Vector3(0f, 2.9f, 0f));
                film = new Film(this, view, $"{b.Tag}-lipat");
                yield return new WaitForSecondsRealtime(.4f);
                match.TestMove(at + model.forward * 22f, new[] { truck });
                float asked = Time.realtimeSinceStartup, flat = 0f;
                for (; Time.realtimeSinceStartup < asked + 7f; Air())
                {
                    w.Aim(new Vector3(2.2f, .8f, 2f), 5.2f, new Vector3(0f, 2.9f, 0f));
                    if (Bends().Any(turn => Quaternion.Angle(turn, Quaternion.identity) > .3f)) flat = Time.realtimeSinceStartup;
                    yield return null;
                }
                yield return film.Cut();
                Note($"ROKET folds on the way: closed {flat - asked:0.0} s after the order, {Vector3.Distance(at, model.position):0.0} m further, wheels {airLow * 100f:0} to {airHigh * 100f:0} cm over the ground");
                if (flat - asked > 5.5f || Vector3.Distance(at, model.position) < 6f) Note("ERROR ROKET does not fold up and drive");
                match.TestCombatEvent = null;
                match.TestStop(truck);
                yield return new WaitForSecondsRealtime(1f);
                stage.World.Suspended = true;
            }

            // ----- Two of them behind a squad that sees for them, as a player sees it -----
            if (WantedPart("perang"))
            {
                var at = b.Home;
                match.SandboxClear(0);
                yield return new WaitForSecondsRealtime(1f);
                stage.Look(at, 44f, 50f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                stage.Spawn(key, 0, at + Vector3.left * 7f + Vector3.back * 14f);
                stage.Spawn(key, 0, at + Vector3.right * 7f + Vector3.back * 14f);
                stage.Spawn("robot_infanteri_f2", 0, at + Vector3.forward * 24f);
                yield return new WaitForSecondsRealtime(1.2f);
                var foe = at + Vector3.forward * 54f;
                stage.Look(foe, 40f, 50f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                int fired = 0;
                match.TestCombatEvent = p => { if (p[2] == "v2_muzzle" && p[14] == "roket_t2") fired++; };
                stage.Spawn("medium_tank", 1, foe + Vector3.left * 6f);
                stage.Spawn("medium_tank", 1, foe + Vector3.right * 6f);
                stage.Spawn("robot_infanteri", 1, foe + Vector3.back * 1f);
                w.Live0(at + Vector3.back * 6f, 34f);
                var film = new Film(this, view, b.Tag + "-film", screen: true);
                float begun = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup < begun + 12f && fired < salvo) yield return null;
                yield return new WaitForSecondsRealtime(1.2f);
                w.Live0(foe, 34f);
                yield return new WaitForSecondsRealtime(5.5f);
                yield return film.Cut();
                Note($"ROKET two of them against two tanks and a squad 68 m away: {fired} rockets, enemies left {match.TestIdsAnyTeam("medium_tank")} tanks, {match.TestIdsAnyTeam("robot_infanteri")} squads, own left {match.TestIds(key).Length}");
                if (fired < salvo) Note("ERROR ROKET no salvo in the fight");
                match.TestCombatEvent = null;
                match.SandboxClear(1);
                stage.World.Suspended = true;
            }

            if (WantedPart("lawan")) yield return WalkerEnemy(w);
            if (WantedPart("mati")) yield return WalkerEnd(w);
        }
    }
}
#endif
