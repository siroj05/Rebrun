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
    /// Editor check of the ground under buildings: how far the terrain rises into a building or leaves a gap below it, on the
    /// most uneven places where Recoil still lets it stand.
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        // map: runs only these parts, e.g. "lereng" or "lereng,rapat" (lereng, rapat, besi, bangun, tembak). unit: another map than
        // Green Peak.
        private IEnumerator BuildingGroundRun(RtsInterface ui)
        {
            if (!ui.isActiveAndEnabled) throw new InvalidOperationException("Building ground test needs the menu: name its stage in Start().");
            string mapKey = string.IsNullOrEmpty(request.unit) ? "puncakedit" : request.unit;
            string tag = mapKey == "puncakedit" ? "tanah" : "tanah-" + mapKey;
            ui.TestStartSandbox(mapKey);
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 300 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded) throw new InvalidOperationException("Building ground test could not load: " + match?.LoadError);
            var stage = new Stage(match);
            yield return new WaitForSecondsRealtime(2f);   // the match start sets Suspended itself
            GalanganPathTest.TestLockCamera = true;
            stage.World.Suspended = true;
            var view = stage.World.View;
            bool Wanted(string name) => string.IsNullOrEmpty(request.map) || request.map.Split(',').Contains(name);
            var all = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
            match.TestUnits(all);
            var taken = all.Select(u => u.Position).ToList();
            var home = all.First(u => u.Team == 0 && u.Key.StartsWith("inti_komando")).Position;
            float limit = 40f * Mathf.Tan(8f * Mathf.Deg2Rad) / 8f;   // Recoil's maxSlope of every building, in metres

            // The most uneven place for a footprint of this many metres; the direction uphill in y (degrees).
            (Vector3 At, float Span, float Uphill) Site(int metres, float most = 10f)
            {
                int half = metres / 2;
                var best = (At: Vector3.zero, Span: -1f, Uphill: 0f);
                for (int x = -(int)stage.World.HalfWidth + 40; x < stage.World.HalfWidth - 40; x += 4)
                    for (int z = -(int)stage.World.HalfDepth + 40; z < stage.World.HalfDepth - 40; z += 4)
                    {
                        var at = new Vector3(x + half % 2, 0f, z + half % 2);   // edges on Recoil's 2 m build grid
                        if (Planar(at, home) > 330f || taken.Any(t => Planar(at, t) < 45f)) continue;
                        float low = float.MaxValue, high = float.MinValue, sum = 0f;
                        int edge = 0;
                        for (int i = -half; i <= half; i += 2)
                            for (int j = -half; j <= half; j += 2)
                            {
                                float h = stage.World.SurfaceHeight(at + new Vector3(i, 0f, j));
                                (low, high) = (Mathf.Min(low, h), Mathf.Max(high, h));
                                if (Mathf.Abs(i) == half || Mathf.Abs(j) == half) { sum += h; edge++; }
                            }
                        if (high - sum / edge > limit - .02f || sum / edge - low > limit - .02f || high - low <= best.Span || high - low > most) continue;
                        float Side(Vector3 way) => stage.World.SurfaceHeight(at + way * half) - stage.World.SurfaceHeight(at - way * half);
                        best = (at, high - low, Mathf.Atan2(Side(Vector3.right), Side(Vector3.forward)) * Mathf.Rad2Deg);
                    }
                taken.Add(best.At);
                return best;
            }
            static float Planar(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));

            int spawned = 0;
            IEnumerator Put(string key, Vector3 at)
            {
                var before = new HashSet<int>(match.TestIds(key));
                stage.Look(at, 30f, 60f, 0f);
                yield return null;
                stage.Spawn(key, 0, at);
                spawned = 0;
                for (float end = Time.realtimeSinceStartup + 6f; Time.realtimeSinceStartup < end && spawned == 0;)
                {
                    spawned = match.TestIds(key).FirstOrDefault(id => !before.Contains(id));
                    yield return null;
                }
                if (spawned == 0) Note("ERROR TANAH not spawned: " + key);
                yield return new WaitForSecondsRealtime(.3f);
            }
            // Terrain against the floor of the model, over the footprint: highest above it, deepest below it.
            string Fit(int id, int metres)
            {
                var model = match.TestModel(id);
                var body = new Bounds(model.position, Vector3.zero);
                foreach (var r in model.GetComponentsInChildren<MeshRenderer>()) body.Encapsulate(r.bounds);
                float sunk = float.MinValue, gap = float.MinValue, middle = 0f;
                int n = 0;
                for (float i = -metres * .5f; i <= metres * .5f; i += .5f)
                    for (float j = -metres * .5f; j <= metres * .5f; j += .5f)
                    {
                        var p = model.position + new Vector3(i, 0f, j);
                        if (!body.Contains(new Vector3(p.x, body.center.y, p.z))) continue;   // only where the model stands
                        float h = stage.World.SurfaceHeight(p) - model.position.y;
                        (sunk, gap, middle, n) = (Mathf.Max(sunk, h), Mathf.Max(gap, -h), middle + h, n + 1);
                    }
                return $"model {body.size.x:0.0} x {body.size.z:0.0} m on {metres} m, sunk {sunk:0.00} m, gap {gap:0.00} m, mean {middle / n:0.00} m";
            }
            // Steepest triangle of the drawn ground and of the map as made, up to 8 m around the footprint; how far the clickable
            // ground lies from the drawn one there.
            string Around(int id, int metres)
            {
                var at = match.TestPosition(id);
                float drawn = 0f, made = 0f, click = 0f;
                int half = metres / 2 + 8, points = 0;
                float Slope(Func<Vector3, float> height, Vector3 p) =>
                    Mathf.Atan(new Vector2(height(p + Vector3.right * .2f) - height(p), height(p + Vector3.forward * .2f) - height(p)).magnitude / .2f) * Mathf.Rad2Deg;
                for (int i = -half; i < half; i += 2)
                    for (int j = -half; j < half; j += 2)
                        foreach (var corner in new[] { new Vector3(1.2f, 0f, .3f), new Vector3(.3f, 0f, 1.2f) })   // both triangles of a square
                        {
                            var p = at + new Vector3(i, 0f, j) + corner;
                            (drawn, made) = (Mathf.Max(drawn, Slope(stage.World.SurfaceHeight, p)), Mathf.Max(made, Slope(stage.World.NaturalHeight, p)));
                        }
                stage.Look(at, metres * .5f + 8f, 80f, 0f);
                for (int i = 1; i < 20; i++)
                    for (int j = 1; j < 12; j++)
                        if (stage.World.GroundPoint(new Vector2(view.pixelWidth * i / 20f, view.pixelHeight * j / 12f), out var hit))
                        {
                            click = Mathf.Max(click, Mathf.Abs(hit.y - stage.World.SurfaceHeight(hit)));
                            points++;
                        }
                return $"steepest near it {drawn:0} deg (map {made:0}), clicks {click * 100f:0.0} cm off in {points} points";
            }
            int Metres(string key) => key.StartsWith("inti_komando") ? 18 : key == "pabrik_t2_kendaraan_f2" ? 26 : key == "pabrik_t2_robot_f2" ? 20 : key.StartsWith("pabrik") ? 16
                : key.StartsWith("konverter") ? 6 : 8;

            // ----- One building at a time on the worst slope it may stand on -----
            if (Wanted("lereng"))
                foreach (string key in !string.IsNullOrEmpty(request.unit) ? request.unit.Split(',')
                    : new[] { "pabrik_kendaraan", "pabrik_robot_f2", "inti_komando_f2", "pabrik_t2_robot_f2", "pabrik_t2_kendaraan_f2", "menara_pertahanan_f2", "radar", "konverter_besi" })
                {
                    int metres = Metres(key);
                    var (at, span, uphill) = Site(metres);
                    if (span < 0f) { Note("ERROR TANAH no place for " + key); continue; }
                    yield return Put(key, at);
                    if (spawned == 0) continue;
                    yield return new WaitForSecondsRealtime(1.5f);
                    Note($"TANAH {key} at ({at.x:0}, {at.z:0}), ground differs {span:0.00} m: {Fit(spawned, metres)}; {Around(spawned, metres)}");
                    stage.Look(at, metres * .8f, 24f, uphill + 90f);
                    yield return new WaitForSecondsRealtime(.4f);
                    yield return Capture(view, $"{tag}-{key}-samping.png");
                    stage.Look(at, metres * 1.2f, 50f, uphill + 180f);
                    yield return new WaitForSecondsRealtime(.4f);
                    yield return Capture(view, $"{tag}-{key}-rts.png");
                }

            // ----- Buildings wall to wall up a slope -----
            if (Wanted("rapat"))
            {
                var (at, span, uphill) = Site(16);
                Note($"TANAH rapat at ({at.x:0}, {at.z:0}), ground differs {span:0.00} m over 16 m");
                var keys = new[] { "konverter_besi", "konverter_besi", "konverter_besi_f2", "konverter_besi", "konverter_besi", "konverter_besi_f2" };
                for (int i = 0; i < keys.Length; i++)
                {
                    var place = at + new Vector3(-7f + 6f * (i % 3) + 1f, 0f, i < 3 ? -3f : 3f);
                    yield return Put(keys[i], place + new Vector3(Mathf.Repeat(place.x + 1f, 2f) > .1f ? 1f : 0f, 0f, Mathf.Repeat(place.z + 1f, 2f) > .1f ? 1f : 0f));
                    if (spawned != 0) Note($"TANAH rapat {i} at {match.TestPosition(spawned)}: {Fit(spawned, 6)}");
                }
                yield return new WaitForSecondsRealtime(1.5f);
                stage.Look(at, 12f, 28f, uphill + 90f);
                yield return new WaitForSecondsRealtime(.4f);
                yield return Capture(view, tag + "-rapat-samping.png");
                stage.Look(at, 16f, 50f, uphill + 180f);
                yield return new WaitForSecondsRealtime(.4f);
                yield return Capture(view, tag + "-rapat-rts.png");
            }

            // ----- Extractor on the most uneven iron deposit -----
            if (Wanted("besi"))
            {
                float Rough(Vector2 d)
                {
                    float low = float.MaxValue, high = float.MinValue;
                    for (int i = -4; i <= 4; i += 2)
                        for (int j = -4; j <= 4; j += 2)
                        {
                            float h = stage.World.SurfaceHeight(new Vector3(d.x + i, 0f, d.y + j));
                            (low, high) = (Mathf.Min(low, h), Mathf.Max(high, h));
                        }
                    return high - low;
                }
                var deposit = match.TestDeposits.OrderByDescending(Rough).First();
                var at = new Vector3(deposit.x, 0f, deposit.y);
                Note($"TANAH besi at ({at.x:0}, {at.z:0}), ground differs {Rough(deposit):0.00} m");
                stage.Look(at, 7f, 30f, 0f);
                yield return new WaitForSecondsRealtime(.6f);
                yield return Capture(view, tag + "-besi-kosong.png");
                yield return Put("ekstraktor_besi", at);
                if (spawned != 0)
                {
                    yield return new WaitForSecondsRealtime(1.5f);
                    Note($"TANAH ekstraktor_besi: {Fit(spawned, 8)}");
                    stage.Look(at, 7f, 30f, 0f);
                    yield return new WaitForSecondsRealtime(.4f);
                    yield return Capture(view, tag + "-besi.png");
                    stage.Look(at, 16f, 50f, 0f);
                    yield return new WaitForSecondsRealtime(.4f);
                    yield return Capture(view, tag + "-besi-rts.png");
                }
            }

            // ----- An engineer builds on a slope in view: the ground glides level -----
            var plant = (At: Vector3.zero, Id: 0, Uphill: 0f);
            if (Wanted("bangun"))
            {
                var (at, span, uphill) = (Vector3.zero, 0f, 0f);
                var before = new HashSet<int>(match.TestIds("pabrik_kendaraan"));
                using var cost = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Scripts, "RTS.Ground", 600);
                // Recoil refuses a place right at the limit: then the next one.
                for (int place = 0; place < 4 && plant.Id == 0; place++)
                {
                    (at, span, uphill) = Site(16);
                    yield return Put("robot_insinyur", at + Quaternion.Euler(0f, uphill + 90f, 0f) * Vector3.forward * 15f);
                    int engineer = spawned;
                    stage.Look(at, 14f, 26f, uphill + 90f);
                    yield return new WaitForSecondsRealtime(.8f);
                    yield return Capture(view, tag + "-bangun-0.png");
                    Note($"TANAH bangun {match.TestBuildAt(engineer, "pabrik_kendaraan", at)} at ({at.x:0}, {at.z:0}), ground differs {span:0.00} m");
                    for (float end = Time.realtimeSinceStartup + 8f; Time.realtimeSinceStartup < end && plant.Id == 0;)
                    {
                        yield return null;
                        plant.Id = match.TestIds("pabrik_kendaraan").FirstOrDefault(id => !before.Contains(id));
                    }
                }
                if (plant.Id == 0) Note("ERROR TANAH the engineer did not start");
                else
                {
                    plant = (match.TestPosition(plant.Id), plant.Id, uphill);
                    float began = Time.realtimeSinceStartup, worst = 0f;
                    var log = new List<string>();
                    var shots = new Queue<float>(new[] { .06f, .2f, .45f, 1.5f });
                    int number = 1, frames = 0;
                    while (Time.realtimeSinceStartup - began < 2.2f)
                    {
                        float now = Time.realtimeSinceStartup - began, high = 0f;
                        for (int i = -8; i <= 8; i += 2)
                            for (int j = -8; j <= 8; j += 2)
                                high = Mathf.Max(high, stage.World.SurfaceHeight(plant.At + new Vector3(i, 0f, j)) - match.TestPosition(plant.Id).y);
                        if (frames++ % 6 == 0) log.Add($"{now:0.00}s {high * 100f:0}cm");
                        if (frames > 3) worst = Mathf.Max(worst, Time.unscaledDeltaTime);
                        if (shots.Count > 0 && now >= shots.Peek()) { shots.Dequeue(); yield return Capture(view, $"{tag}-bangun-{number++}.png"); }
                        yield return null;
                    }
                    long most = 0, sum = 0;
                    int busy = 0;
                    for (int i = 0; i < cost.Count; i++)
                    {
                        long ns = cost.GetSample(i).Value;
                        most = Math.Max(most, ns);
                        if (ns > 20000) { sum += ns; busy++; }
                    }
                    Note($"TANAH bangun ground above the floor: {string.Join(", ", log.Take(16))}");
                    Note($"TANAH bangun cost of RTS.Ground: at most {most / 1e6f:0.00} ms, {(busy > 0 ? sum / busy / 1e6f : 0f):0.00} ms on {busy} busy frames; longest frame {worst * 1000f:0} ms (with pictures); {Around(plant.Id, 16)}");
                    stage.Look(at, 14f, 26f, uphill + 90f);
                    for (float end = Time.realtimeSinceStartup + 60f; Time.realtimeSinceStartup < end && match.TestBuild(plant.Id) < 1f;) yield return null;
                    yield return new WaitForSecondsRealtime(1f);
                    Note($"TANAH bangun finished: {Fit(plant.Id, 16)}");
                    yield return Capture(view, tag + "-bangun-9.png");
                }
            }

            // ----- Vehicles on the bank beside it fire: the flash belongs at the drawn barrel -----
            if (Wanted("tembak") && plant.Id != 0)
            {
                float Shift(Vector3 p) => stage.World.SurfaceHeight(p) - stage.World.NaturalHeight(p);
                var used = new List<Vector3>();
                foreach (var (key, away) in new[] { ("medium_tank", 3.2f), ("pengintai", 2.2f) })
                    foreach (float sign in new[] { 1f, -1f })
                    {
                        // Along the walls, where the drawn ground lies farthest above (below) the map.
                        var (stand, way) = new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back }
                            .SelectMany(w => Enumerable.Range(-6, 13).Select(s => (At: plant.At + w * (8f + away) + new Vector3(w.z, 0f, w.x) * s, Way: w)))
                            .Where(p => used.All(u => Planar(u, p.At) > 8f)).OrderByDescending(p => Shift(p.At) * sign).First();
                        used.Add(stand);
                        yield return Put(key, stand);
                        if (spawned == 0) continue;
                        int id = spawned;
                        var model = match.TestModel(id);
                        match.TestAttackGround(stand + way * Mathf.Min(22f, match.TestRange(id) * .7f), new[] { id });
                        stage.Look(stand, 6f, 18f, Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg + 90f);
                        match.TestMuzzle = default;
                        for (float end = Time.realtimeSinceStartup + 12f; Time.realtimeSinceStartup < end && match.TestMuzzle.Shooter != id;) yield return null;
                        if (match.TestMuzzle.Shooter != id) { Note($"ERROR TANAH {key} did not fire"); continue; }
                        var (_, drawn, native) = match.TestMuzzle;
                        float Nearest(Vector3 to)   // before the picture: later the barrel has recoiled
                        {
                            float best = float.MaxValue;
                            foreach (var filter in model.GetComponentsInChildren<MeshFilter>())
                                foreach (var v in filter.sharedMesh.vertices) best = Mathf.Min(best, Vector3.Distance(filter.transform.TransformPoint(v), to));
                            return best;
                        }
                        Note($"TANAH tembak {key}: drawn {Shift(model.position):+0.00;-0.00} m above the map, flash {Nearest(drawn) * 100f:0} cm from the drawn "
                            + $"model, Recoil's muzzle {Nearest(native) * 100f:0} cm");
                        yield return Capture(view, $"{tag}-tembak-{key}-{(sign > 0f ? "atas" : "bawah")}.png");
                    }
            }
        }

        // A whole AI battle, eight players (map: another map than Sundering Pass): every building on level ground, how the old
        // way would have sunk it, and what the changes cost per frame. EXPERIMENTAL_AI_MINUTES: real minutes at 8x, else 2.
        private IEnumerator BuildingGroundBattle()
        {
            string key = string.IsNullOrEmpty(request.map) ? "sunderingpass" : request.map;
            var match = Faction2Match.Create(false, spectator: true, mapKey: key, mapTitle: "Sundering Pass", players: 8, factions: "11221122");
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 600 && !match.Loaded && match.LoadError == null) yield return null;
            Note($"TANAH laga {key} loaded={match.Loaded} error={match.LoadError} after {watch.Elapsed.TotalSeconds:0} s");
            if (!match.Loaded) yield break;
            var world = match.GetComponent<GalanganPathTest>();
            yield return new WaitForSecondsRealtime(2f);
            match.Overview();
            match.SetSpectatorSpeed(8);
            if (!int.TryParse(Environment.GetEnvironmentVariable("EXPERIMENTAL_AI_MINUTES"), out int minutes)) minutes = 2;
            for (int part = 1; part <= minutes * 2; part++)
            {
                using var cost = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Scripts, "RTS.Ground", 20000);
                yield return new WaitForSecondsRealtime(30f);
                double most = 0, sum = 0;
                for (int i = 0; i < cost.Count; i++)
                {
                    double ms = cost.GetSample(i).Value / 1e6;
                    (most, sum) = (Math.Max(most, ms), sum + ms);
                }
                int buildings = 0, bare = 0, uneven = 0, sunkBefore = 0, plants = 0;
                float worst = 0f, worstBefore = 0f;
                string worstOne = "";
                foreach (var (building, footprint, floor, build) in match.TestFloors())
                {
                    buildings++;
                    if (float.IsNaN(floor)) { bare++; continue; }
                    plants += world.TestPlants(footprint);
                    float off = 0f, high = float.MinValue;
                    for (float x = footprint.xMin; x <= footprint.xMax; x += 1f)
                        for (float z = footprint.yMin; z <= footprint.yMax; z += 1f)
                        {
                            off = Mathf.Max(off, Mathf.Abs(world.SurfaceHeight(new Vector3(x, 0f, z)) - floor));
                            high = Mathf.Max(high, world.NaturalHeight(new Vector3(x, 0f, z)));
                        }
                    if (build >= .1f && off > .05f) uneven++;
                    if (build >= .1f && off > worst) (worst, worstOne) = (off, $"{building} at ({footprint.center.x:0}, {footprint.center.y:0})");
                    // Before: at the lowest of the centre and the four corners.
                    float low = world.NaturalHeight(new Vector3(footprint.center.x, 0f, footprint.center.y));
                    foreach (var (i, j) in new[] { (-1f, -1f), (-1f, 1f), (1f, -1f), (1f, 1f) })
                        low = Mathf.Min(low, world.NaturalHeight(new Vector3(footprint.center.x + i * footprint.width * .4f, 0f, footprint.center.y + j * footprint.height * .4f)));
                    worstBefore = Mathf.Max(worstBefore, high - low);
                    if (high - low > .3f) sunkBefore++;
                }
                Note($"TANAH laga {part * 30} s, game {SquadLog.Frame / 1800f:0.0} min: {buildings} buildings, {bare} without a floor, {uneven} off by over 5 cm "
                    + $"(worst {worst:0.00} m {worstOne}), {plants} plants in them; before: {sunkBefore} sunk over 0.3 m (worst {worstBefore:0.00} m); "
                    + $"RTS.Ground mean {sum / Math.Max(1, cost.Count):0.000} ms, most {most:0.00} ms in {cost.Count} frames; units [{string.Join(",", match.TestUnitsPerTeam(8))}]");
            }
            match.SetSpectatorSpeed(1);
            GalanganPathTest.TestLockCamera = true;
            // The base with the most buildings, from the RTS camera.
            var floors = match.TestFloors().Where(f => !float.IsNaN(f.Floor)).ToList();
            var centre = floors.OrderByDescending(f => floors.Count(o => Vector2.Distance(o.Footprint.center, f.Footprint.center) < 45f)).First().Footprint.center;
            match.TestFocus(new Vector3(centre.x, 0f, centre.y));
            world.TestScale(38f);
            yield return new WaitForSecondsRealtime(1.5f);
            yield return ScreenShot("tanah-laga.png");
            GalanganPathTest.TestLockCamera = false;
        }
    }
}
#endif
