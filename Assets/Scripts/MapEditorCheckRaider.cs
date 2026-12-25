#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Stage "raiderf2": the Raider Car F2 "28" (blender-assets/raider-28): model, wheels on the road, the gun on each side, its card,
    /// its end. The way out of the Barracks: stage "barracksf2" with unit = raider_f2.
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        // map: runs only these parts, e.g. "model" or "roda,tembak" (model, kartu, roda, tembak, lewat, mati).
        private IEnumerator RaiderF2Run(RtsInterface ui)
        {
            const string key = "raider_f2";
            BuildingScene b = null;
            yield return OpenBuilding(ui, key, "raider-f2", scene => b = scene);
            if (b == null) yield break;
            var (match, stage, view, model) = (b.Match, b.Stage, b.View, b.Model);
            int car = b.Id;
            Transform hull = b.Part("badan"), gunLeft = b.Part("mg_kiri"), gunRight = b.Part("mg_kanan");
            Transform endLeft = b.Part("moncong"), endRight = b.Part("moncong_2"), lid = b.Part("tutup_jendela");
            // Movement is watched with the game's own camera, as a player sees it.
            void Live(Vector3 at, float scale) { stage.World.Suspended = false; match.TestFocus(at); stage.World.TestScale(scale); }
            // The car where it is now, from a direction in its own axes (right, up, front); the game stands still meanwhile.
            IEnumerator Shot(string name, Vector3 from, float scale, Vector3 target, bool still = true)
            {
                if (still) match.SetPaused(true);
                var direction = model.rotation * from.normalized;
                view.transform.rotation = Quaternion.LookRotation(-direction, Vector3.up);
                view.transform.position = model.position + model.rotation * target + direction * (scale / Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad));
                if (still) yield return new WaitForSecondsRealtime(.3f);
                yield return Capture(view, $"{b.Tag}-{name}.png");
                if (still) b.Resume();
            }
            float Bearing(Vector3 way) => Mathf.DeltaAngle(model.eulerAngles.y, Quaternion.LookRotation(way).eulerAngles.y);

            // ----- Model, textures, pictures -----
            if (WantedPart("model"))
            {
                var filters = model.GetComponentsInChildren<MeshFilter>();
                var material = model.GetComponentInChildren<MeshRenderer>().sharedMaterial;
                var textures = new[] { "_BaseMap", "_Mask" }.Select(n => (Texture2D)material.GetTexture(n)).ToArray();
                var low = Vector3.one * 99f;
                var high = -low;
                foreach (var f in filters)
                    foreach (var v in f.sharedMesh.vertices)
                    {
                        var at = model.InverseTransformPoint(f.transform.TransformPoint(v));
                        (low, high) = (Vector3.Min(low, at), Vector3.Max(high, at));
                    }
                var size = high - low;
                Note($"RAIDER triangles {filters.Sum(f => f.sharedMesh.triangles.Length / 3)} in {filters.Length} meshes, scale {model.lossyScale.x:0.000}, size {size.x:0.000} x {size.z:0.000} x {size.y:0.000} m, "
                    + $"pbr {material.GetFloat("_Pbr")}, textures " + string.Join(", ", textures.Select(t => $"{t.width} {t.format} mips {t.mipmapCount} streamed {t.streamingMipmaps}")));
                Note($"RAIDER called {match.SandboxCatalog().First(entry => entry.Key == key)}; lid {Quaternion.Angle(lid.localRotation, Quaternion.identity):0.0} deg from its modelled (open) place");
                var middle = new Vector3(0f, 1.35f, 0f);
                foreach (var (name, from, scale) in new[] { ("depan", new Vector3(1.6f, 1f, 2.6f), 2.6f), ("kiri", new Vector3(-3f, .7f, .5f), 2.6f), ("kanan", new Vector3(3f, .7f, .5f), 2.6f), ("belakang", new Vector3(-1.7f, 1.3f, -2.6f), 2.6f) })
                    yield return Shot("model-" + name, from, scale, middle);
                foreach (float scale in new[] { 32f, 60f, 130f })   // from a player's camera, then far enough for its icon
                {
                    Live(model.position, scale);
                    yield return new WaitForSecondsRealtime(.6f);
                    yield return ScreenShot($"{b.Tag}-rts{scale:0}.png", true);
                }
                stage.World.Suspended = true;
            }

            // ----- Card and icon -----
            if (WantedPart("kartu"))
            {
                Live(model.position, 32f);
                match.TestSelectIds(car);
                yield return new WaitForSecondsRealtime(1f);
                yield return ScreenShot(b.Tag + "-kartu.png", true);
                ui.TestHudCard(match.SandboxCatalog().First(entry => entry.Key == key).Id);
                yield return new WaitForSecondsRealtime(.5f);
                yield return ScreenShot(b.Tag + "-rincian.png", true);
                ui.TestHudCard(null);
                stage.World.Suspended = true;
            }

            // ----- Wheels: they roll as far as the car drives, the front pair steers, the hull rocks on them -----
            if (WantedPart("roda"))
            {
                var wheels = new[] { "roda_kiri_01", "roda_kanan_01", "roda_kiri_02", "roda_kanan_02" }.Select(b.Part).ToArray();
                Transform chassis = hull.parent, knuckle = b.Part("kemudi_kiri");
                Note($"RAIDER chassis {chassis.name}, wheels under {wheels[0].parent.name}");
                var start = model.position;
                // Round trip with sharp corners, so that it brakes and steers both ways.
                var road = new[] { new Vector3(0f, 0f, 34f), new Vector3(26f, 0f, 30f), new Vector3(20f, 0f, 2f), new Vector3(-16f, 0f, 14f), new Vector3(-10f, 0f, -14f), Vector3.zero };
                Live(start + new Vector3(4f, 0f, 9f), 44f);
                float slip = 0f, way = 0f, steerLow = 0f, steerHigh = 0f, lift = 0f, tilt = 0f, top = 0f, airLow = 9f, airHigh = -9f;
                int pictures = 0;
                foreach (var corner in road)
                {
                    match.TestMove(start + corner, new[] { car });
                    var was = wheels.Select(w => (w.position, w.up)).ToArray();
                    yield return null;
                    for (float end = Time.realtimeSinceStartup + 14f; Time.realtimeSinceStartup < end;)
                    {
                        float fastest = 0f;
                        for (int i = 0; i < wheels.Length; i++)
                        {
                            Vector3 axle = wheels[i].right, ahead = Vector3.Cross(axle, Vector3.up).normalized;
                            float hub = Vector3.Dot(wheels[i].position - was[i].Item1, ahead);
                            float turned = Vector3.SignedAngle(Vector3.ProjectOnPlane(was[i].Item2, axle), wheels[i].up, axle) * Mathf.Deg2Rad * (4.14f / 8f);
                            slip += Mathf.Abs(turned - hub);
                            way += Mathf.Abs(hub);
                            fastest = Mathf.Max(fastest, Mathf.Abs(hub) / Mathf.Max(.0001f, Time.deltaTime));
                            // Height of the wheel's middle over the ground as drawn: its radius, more or less.
                            float air = wheels[i].position.y - stage.World.SurfaceHeight(wheels[i].position) - 4.14f / 8f;
                            (airLow, airHigh) = (Mathf.Min(airLow, air), Mathf.Max(airHigh, air));
                            was[i] = (wheels[i].position, wheels[i].up);
                        }
                        top = Mathf.Max(top, fastest);
                        float steer = Mathf.DeltaAngle(0f, knuckle.localEulerAngles.y);
                        (steerLow, steerHigh) = (Mathf.Min(steerLow, steer), Mathf.Max(steerHigh, steer));
                        lift = Mathf.Max(lift, chassis.localPosition.y);
                        tilt = Mathf.Max(tilt, Quaternion.Angle(chassis.localRotation, Quaternion.identity));
                        if (pictures < 5 && Mathf.Abs(steer) > 20f && fastest > 3f)
                        {
                            pictures++;
                            stage.World.Suspended = true;
                            yield return Shot($"roda{pictures}", new Vector3(pictures % 2 == 0 ? -2.6f : 2.6f, .8f, 2f), 2.4f, new Vector3(0f, 1.2f, 0f));
                            Live(start + new Vector3(4f, 0f, 9f), 44f);
                            yield return new WaitForSecondsRealtime(.7f);
                            for (int i = 0; i < wheels.Length; i++) was[i] = (wheels[i].position, wheels[i].up);
                        }
                        var left = start + corner - model.position;
                        left.y = 0f;
                        if (left.magnitude < 3f) break;
                        yield return null;
                    }
                }
                Note($"RAIDER wheels: {way / 4f:0} m driven, slip {(way > 0f ? slip / way * 100f : 0f):0.00} % of the way, up to {top:0.0} m/s; front wheels steer {steerLow:0} to {steerHigh:0} deg; "
                    + $"hull tilts up to {tilt:0.0} deg and rises up to {lift * 100f:0.0} cm; wheel over the ground {airLow * 100f:0} to {airHigh * 100f:0} cm");
                if (way < 200f || slip / way > .02f) Note("ERROR RAIDER wheels slip");
                if (steerLow > -15f || steerHigh < 15f) Note("ERROR RAIDER front wheels do not steer both ways");
                yield return new WaitForSecondsRealtime(2f);
                stage.World.Suspended = true;
            }

            // Rounds as Recoil sent them, with the barrel each one was drawn from.
            var rounds = new List<(int Frame, bool Left, float Off, float Angle)>();
            bool started = false;
            void Listen() => match.TestCombatEvent = p =>
            {
                if (p[2] != "v2_muzzle" || int.Parse(p[10]) != car) return;
                started = true;
                var from = new Vector3(EventNumber(p[3]) / 8f - stage.World.HalfWidth, 0f, EventNumber(p[5]) / 8f - stage.World.HalfDepth);
                Vector3 l = endLeft.position, r = endRight.position;
                l.y = r.y = 0f;
                bool left = (from - l).sqrMagnitude < (from - r).sqrMagnitude;
                float angle = Vector3.Angle(new Vector3(EventNumber(p[6]), 0f, EventNumber(p[8])), Vector3.ProjectOnPlane((left ? gunLeft : gunRight).forward, Vector3.up));
                rounds.Add((int.Parse(p[11]), left, Vector3.Distance(from, left ? l : r), angle));
            };
            string Side(bool left)
            {
                var mine = rounds.Where(r => r.Left == left).ToArray();
                return mine.Length == 0 ? "none" : $"{mine.Length} rounds, start {mine.Average(r => r.Off) * 100f:0} cm (max {mine.Max(r => r.Off) * 100f:0}) from the drawn barrel, {mine.Average(r => r.Angle):0.0} deg (max {mine.Max(r => r.Angle):0.0}) off it";
            }
            // The flash must sit on the barrel that fired: read back where it was put, just after the event.
            int flashes = 0, wrong = 0;
            float worst = 0f;
            IEnumerator Flashes(int count, float seconds)
            {
                for (float end = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < end && flashes < count;)
                {
                    int seen = rounds.Count;
                    yield return null;
                    if (rounds.Count == seen || match.TestMuzzle.Shooter != car) continue;
                    var at = match.TestMuzzle.Drawn;
                    float l = Vector3.Distance(at, endLeft.position), r = Vector3.Distance(at, endRight.position);
                    flashes++;
                    worst = Mathf.Max(worst, Mathf.Min(l, r));
                    if (rounds[^1].Left != l < r) wrong++;
                }
            }

            // ----- Standing: an unarmed enemy ahead, both guns -----
            if (WantedPart("tembak"))
            {
                var at = model.position;
                var enemyAt = at + Quaternion.Euler(0f, 60f, 0f) * model.forward * 20f;
                stage.Look((at + enemyAt) * .5f, 34f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                Listen();
                float before = model.eulerAngles.y;
                stage.Spawn("pabrik_kendaraan", 1, enemyAt);
                for (float end = Time.realtimeSinceStartup + 12f; Time.realtimeSinceStartup < end && !started;) yield return null;
                yield return new WaitForSecondsRealtime(1f);
                yield return Flashes(60, 7f);
                Note($"RAIDER turned its nose {Mathf.Abs(Mathf.DeltaAngle(before, model.eulerAngles.y)):0} deg, enemy at {Bearing(enemyAt - model.position):0} deg; left gun {Side(true)}; right gun {Side(false)}");
                Note($"RAIDER flash at most {worst * 100f:0.0} cm from a drawn barrel, on the wrong side {wrong} of {flashes}");
                if (rounds.Count == 0) Note("ERROR RAIDER never fired");
                if (!rounds.Any(r => r.Left) || rounds.All(r => r.Left)) Note("ERROR RAIDER fires with one gun only");
                if (wrong > 0 || worst > .3f) Note("ERROR RAIDER flash is not on the barrel that fired");
                foreach (var (name, from, scale, target) in new[]
                {
                    ("samping", new Vector3(-2.6f, .9f, 1.6f), 2.6f, new Vector3(0f, 1.5f, .8f)), ("depan", new Vector3(1.5f, 1.3f, 2.8f), 2.9f, new Vector3(0f, 1.4f, .8f)),
                    ("atas", new Vector3(.4f, 2.8f, -2f), 5f, new Vector3(0f, 1.2f, 3f)), ("rts", new Vector3(1f, 14f, -10f), 24f, new Vector3(0f, 0f, 6f)),
                })
                {
                    int seen = rounds.Count;
                    for (float end = Time.realtimeSinceStartup + 4f; rounds.Count < seen + 2 && Time.realtimeSinceStartup < end;) yield return null;
                    // Not paused: the flash of a machine gun lives two frames.
                    for (int i = 0; i < 2; i++) yield return Shot($"tembak-{name}{i + 1}", from, scale, target, false);
                }
                stage.Look(model.position, 16f, 52f, 0f);
                StartMix();
                yield return new WaitForSecondsRealtime(5.4f);
                SaveMix("raider-f2");
                Note($"RAIDER sound of its guns {SoundBank.Weapon("rts_raider_f2")?.fire2 ?? "ERROR none"}, of the unit {SoundBank.Unit(key) != null}");

                // Driving past it: only the near side fires.
                if (WantedPart("lewat"))
                    foreach (bool leftSide in new[] { true, false })
                    {
                        var along = Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(enemyAt - at, Vector3.up).normalized);
                        Vector3 near = enemyAt + (at - enemyAt).normalized * 15f, from = near - along * 30f * (leftSide ? 1f : -1f), to = near + along * 30f * (leftSide ? 1f : -1f);
                        match.TestCombatEvent = null;
                        match.TestMove(from, new[] { car });
                        Live((near + enemyAt) * .5f, 40f);
                        for (float end = Time.realtimeSinceStartup + 25f; Time.realtimeSinceStartup < end && Vector3.Distance(model.position, from) > 4f;) yield return null;
                        rounds.Clear();
                        Listen();
                        match.TestMove(to, new[] { car });
                        int taken = 0;
                        for (float end = Time.realtimeSinceStartup + 14f; Time.realtimeSinceStartup < end && Vector3.Distance(model.position, to) > 4f;)
                        {
                            if (taken < 2 && rounds.Count > 8 + 20 * taken && Mathf.Abs(Vector3.Dot(model.position - near, along)) < 14f)
                            {
                                taken++;
                                stage.World.Suspended = true;
                                float side = Bearing(enemyAt - model.position) < 0f ? -1f : 1f;
                                yield return Shot($"lewat-{(leftSide ? "a" : "b")}{taken}", new Vector3(side * 2.4f, 1.5f, 2.6f), 3.4f, new Vector3(side * .6f, 1.4f, .5f), false);
                                Live((near + enemyAt) * .5f, 40f);
                            }
                            yield return null;
                        }
                        Note($"RAIDER drives past an enemy on its {(Bearing(enemyAt - model.position) < 0f ? "left" : "right")}: left gun {Side(true)}; right gun {Side(false)}");
                    }
                match.TestCombatEvent = null;
                stage.World.Suspended = true;
                match.SandboxClear(1);
                yield return new WaitForSecondsRealtime(4f);
                Note($"RAIDER at rest again: left barrel {Mathf.DeltaAngle(model.eulerAngles.y, gunLeft.eulerAngles.y):0.0} deg, right {Mathf.DeltaAngle(model.eulerAngles.y, gunRight.eulerAngles.y):0.0} deg from straight ahead");
                yield return Shot("selesai", new Vector3(1.6f, 1f, 2.6f), 2.6f, new Vector3(0f, 1.35f, 0f));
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
