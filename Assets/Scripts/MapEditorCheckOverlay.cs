#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.UIElements;

namespace Rts.Ui
{
    /// <summary>
    /// Stage "lapangan": health bars, badges, marks on the ground, control groups and alarms (BattleOverlay.cs, GroundMarks.cs,
    /// Faction2MatchOverlay.cs; the rules are in docs/ui-lapangan.md).
    /// map: parts by name, comma separated: klik, adegan, alarm, geser, film, beban.
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        private IEnumerator OverlayRun(RtsInterface ui)
        {
            const string barracks = "pabrik_robot_f2", rifles = "robot_infanteri_f2", rockets = "robot_roket_f2", gun = "robot_mg_f2",
                tank = "medium_tank_f2", mech = "robot_anti_armor_t2_f2", heavy = "robot_penyerbu_f2", foe = "tank_mbt_t2_f1", foeRifles = "robot_infanteri";
            BuildingScene scene = null;
            yield return OpenBuilding(ui, barracks, "lapangan", opened => scene = opened);
            if (scene == null) yield break;
            var (match, stage, view) = (scene.Match, scene.Stage, scene.View);
            var overlay = match.TestOverlay;
            int factory = scene.Id;
            Vector3 home = scene.Home, field = home + new Vector3(36f, 0f, -4f);
            BattleOverlay.Always = false;
            // The spawn list would hide a fifth of every picture.
            var list = overlay.parent.Query<Label>().Where(label => label.text == "SANDBOX").First();
            if (list != null) list.parent.style.display = DisplayStyle.None;

            void Check(string name, bool ok, string detail) => Note($"{(ok ? "PASS" : "ERROR")} {name}: {detail}");
            BattleOverlay.Mark? Of(int id)
            {
                foreach (var mark in overlay.TestMarks) if (mark.Unit == id) return mark;
                return null;
            }
            // On the plate of a badge, from the bottom left like the pointer.
            Vector2 On(int id) => Of(id) is { } mark ? new Vector2(mark.At.x, Screen.height - mark.At.y + 16f * mark.Size) : new Vector2(-1f, -1f);
            Vector2 Body(int id, float up = 1.2f) => view.WorldToScreenPoint(match.TestPosition(id) + Vector3.up * up);
            void Look(Vector3 at, float scale) { match.TestFocus(at); stage.World.TestScale(scale); }
            IEnumerator Until(Func<bool> done, float limit)
            {
                for (float end = Time.realtimeSinceStartup + limit; !done() && Time.realtimeSinceStartup < end;) yield return null;
            }
            // Puts units on the field and waits until all are there; `made` in the order asked for.
            IEnumerator Put(Action<int[]> made, params (string Key, int Team, float X, float Z)[] wanted)
            {
                var had = new HashSet<int>(wanted.SelectMany(w => match.TestIdsOf(w.Team, w.Key)));
                foreach (var (key, team, x, z) in wanted) stage.Spawn(key, team, field + new Vector3(x, 0f, z));
                var found = new int[wanted.Length];
                yield return Until(() =>
                {
                    var free = new HashSet<int>(wanted.SelectMany(w => match.TestIdsOf(w.Team, w.Key)).Where(id => !had.Contains(id)));
                    for (int i = 0; i < wanted.Length; i++)
                    {
                        Vector3 at = field + new Vector3(wanted[i].X, 0f, wanted[i].Z);
                        found[i] = match.TestIdsOf(wanted[i].Team, wanted[i].Key).Where(free.Contains)
                            .OrderBy(id => Vector2.Distance(new Vector2(at.x, at.z), new Vector2(match.TestPosition(id).x, match.TestPosition(id).z))).FirstOrDefault();
                        free.Remove(found[i]);
                    }
                    return found.All(id => id != 0);
                }, 8f);
                if (found.Any(id => id == 0)) Note("ERROR lapangan: not every unit arrived: " + string.Join(" ", found));
                yield return new WaitForSecondsRealtime(.8f);
                made(found);
            }
            IEnumerator Empty()
            {
                // Not the Command Core: without it the match is lost.
                match.SandboxClear(1);
                var mobile = new List<(int Id, Vector3 Position)>();
                match.TestMobile(mobile);
                match.TestSelectIds(mobile.Select(unit => unit.Id).Concat(match.TestIdsOf(0, "menara_pertahanan_f2")).ToArray());
                match.SandboxRemoveSelected();
                yield return new WaitForSecondsRealtime(1.5f);
            }

            if (WantedPart("klik"))
            {
                int[] own = null;
                Look(field, 40f);
                yield return Put(ids => own = ids, (rifles, 0, -16f, 8f), (rifles, 0, 0f, 12f), (tank, 0, -10f, -6f), (tank, 0, 2f, -6f),
                    (mech, 0, 16f, 2f), (gun, 0, 14f, -12f));
                int squad = own[0], other = own[1], car = own[2], second = own[3], walker = own[4];
                match.TestSelectIds();
                match.TestPointer = new Vector2(5f, 5f);
                yield return new WaitForSecondsRealtime(.5f);
                Check("lencana regu", Of(squad) is { Symbol: >= 0, Roster: { Length: 6 } } && Of(own[5]) is { Symbol: >= 0 }, $"badges {overlay.TestMarks.Count}, roster {Of(squad)?.Roster}");
                Check("unit sehat tanpa bar", Of(car) == null && Of(walker) == null && Of(factory) == null, "healthy tank, mech and factory show nothing");
                yield return ScreenShot("lapangan-tenang.png", true);

                match.Click(On(squad), false, false);
                Check("klik lencana", match.Selection.Count == 1 && match.Selection.Contains(squad), $"selected {string.Join(",", match.Selection)}, the squad is {squad}");
                match.Click(On(squad), false, false);
                Check("klik dua kali", match.Selection.Count == 2 && match.Selection.Contains(other), $"selected {string.Join(",", match.Selection)}, the squads are {squad},{other}");
                yield return null;
                yield return null;
                Check("tanda di tanah", match.TestGroundMarks == 12, $"{match.TestGroundMarks} rings for two squads of six");

                match.TestSelectIds(car, second);
                match.SetGroup(1);
                match.TestSelectIds(walker);
                match.SetGroup(2);
                match.TestSelectIds(squad);
                match.AddToGroup(2);
                match.CallGroup(1);
                Check("grup 1", match.Selection.Count == 2 && match.Selection.Contains(car) && match.Selection.Contains(second), $"selected {string.Join(",", match.Selection)}");
                yield return null;
                match.CallGroup(2);
                Check("grup 2", match.Selection.Count == 2 && match.Selection.Contains(walker) && match.Selection.Contains(squad), $"selected {string.Join(",", match.Selection)}");
                stage.World.PanTo(field + new Vector3(60f, 0f, 30f));
                yield return null;
                match.CallGroup(2);
                float off = Vector3.Distance(match.TestCameraFocus, match.TestPosition(walker)), offSquad = Vector3.Distance(match.TestCameraFocus, match.TestPosition(squad));
                Check("grup dua kali", Mathf.Min(off, offSquad) < 3f, $"the camera looks {Mathf.Min(off, offSquad):0.0} m from a member");
                Look(field, 40f);
                match.TestSelectIds();
                yield return null;
                yield return null;
                Check("nomor grup", Of(car) is { Group: 1, Health: < 0f }, $"number {Of(car)?.Group} over a tank that is not selected");

                match.TestPointer = Body(car);
                yield return new WaitForSecondsRealtime(.6f);
                Check("sorot", match.TestHovered == car && Of(car) is { Hover: true, Symbol: >= 0 }, $"under the pointer {match.TestHovered}, name \"{overlay.TestTag}\"");
                yield return ScreenShot("lapangan-nama.png", true);
                match.TestPointer = On(squad);
                yield return new WaitForSecondsRealtime(.5f);
                Check("sorot lencana", match.TestHovered == squad && overlay.TestTag.Contains("6 of 6"), $"under the pointer {match.TestHovered}, name \"{overlay.TestTag}\"");
                match.TestPointer = new Vector2(5f, 5f);

                for (int i = 0; i < 3; i++) match.TestProduceKey(factory, rifles);
                yield return Until(() => Of(factory) is { Making: >= 0, Queued: 3 }, 8f);
                var tile = Of(factory);
                yield return new WaitForSecondsRealtime(2f);
                Check("pabrik", tile is { } t && t.Making == BattleOverlay.SymbolOf(rifles) && t.Queued == 3 && Of(factory)?.Made > t.Made,
                    $"makes {tile?.Making}, {tile?.Queued} ordered, {tile?.Made:0.00} then {Of(factory)?.Made:0.00}");

                int[] helper = null;
                yield return Put(ids => helper = ids, ("tank_insinyur_f2", 0, -24f, -20f));
                match.TestBuildAt(helper[0], "menara_pertahanan_f2", field + new Vector3(-12f, 0f, -24f));
                int site = 0;
                yield return Until(() => (site = match.TestIdsOf(0, "menara_pertahanan_f2").FirstOrDefault(id => match.TestBuild(id) is > .15f and < .9f)) != 0, 25f);
                yield return null;
                yield return null;
                Check("sedang dibangun", site != 0 && Of(site) is { Build: > .1f and < 1f, Symbol: < 0 }, $"site {site} at {match.TestBuild(site):0.00}");
                match.TestSelectIds(helper[0], own[5]);
                yield return ScreenShot("lapangan-bangun.png", true);

                // An order on an enemy: by clicking its badge, then its body.
                int[] enemy = null;
                yield return Put(ids => enemy = ids, (foeRifles, 1, 34f, 18f), (foe, 1, 52f, -4f));
                match.TestSelectIds(car);
                yield return null;
                yield return null;
                match.Click(On(enemy[0]), true, false);
                yield return Until(() => match.TestTargets(car).Contains(enemy[0]), 3f);
                Check("serang lewat lencana", match.TestTargets(car).Contains(enemy[0]), $"ordered against {string.Join(",", match.TestTargets(car))}, the squad is {enemy[0]}");
                yield return null;
                Check("tanda sasaran", match.TestGroundMarks == 2, $"{match.TestGroundMarks} marks: the tank and its target");
                match.TestSelectIds(walker);
                match.TestClick(match.TestPosition(enemy[1]) + Vector3.up * 1.2f, right: true);
                yield return Until(() => match.TestTargets(walker).Contains(enemy[1]), 3f);
                yield return Until(() => Of(walker) is { Progress: >= 0f }, 20f);
                Check("isi ulang", Of(walker) is { Progress: >= 0f and < 1f }, $"reload line of the mech at {Of(walker)?.Progress:0.00}, target {string.Join(",", match.TestTargets(walker))}");
                yield return ScreenShot("lapangan-sasaran.png", true);
                yield return Empty();
            }

            if (WantedPart("adegan") || WantedPart("alarm") || WantedPart("geser"))
            {
                int[] own = null, enemy = null;
                Look(field + new Vector3(4f, 0f, 2f), 47f);
                yield return Put(ids => own = ids, (rifles, 0, -14f, 12f), (rockets, 0, -20f, -2f), (gun, 0, -6f, -16f), (tank, 0, -2f, 6f), (tank, 0, -6f, -5f),
                    (heavy, 0, 4f, -9f), (mech, 0, -16f, -20f));
                match.TestSelectIds(own[3], own[4]);
                match.SetGroup(1);
                match.TestSelectIds(own[0], own[1]);
                match.SetGroup(2);
                for (int i = 0; i < 4; i++) match.TestProduceKey(factory, rifles);
                yield return Put(ids => enemy = ids, (foeRifles, 1, 14f, 26f), (foeRifles, 1, 24f, 10f), ("medium_tank", 1, 30f, 0f), ("heavy_tank", 1, 34f, -12f), ("robot_mg_t2_f1", 1, 28f, 22f));
                yield return new WaitForSecondsRealtime(WantedPart("adegan") ? 3.5f : 1f);
                match.TestSelectIds(own[0], own[3], own[5]);
                if (enemy != null && enemy[3] != 0) match.TestClick(match.TestPosition(enemy[3]) + Vector3.up * 1.2f, right: true);
                yield return new WaitForSecondsRealtime(1f);

                if (WantedPart("adegan"))
                {
                    match.SetPaused(true);
                    int seen = new[] { enemy[3], enemy[4], enemy[2], enemy[1], enemy[0] }.FirstOrDefault(id => match.TestHealth(id).Hp > 0f);
                    var middle = field + new Vector3(6f, 0f, 2f);
                    foreach (float scale in new[] { 18f, 28f, 47f, 60f, 90f, 130f })
                    {
                        Look(middle, scale);
                        match.TestPointer = Body(seen);
                        yield return new WaitForSecondsRealtime(.6f);
                        Note($"MARKS at {scale:0}: {overlay.TestMarks.Count} shown, {overlay.Drawn} quads, {match.TestGroundMarks} on the ground, name \"{overlay.TestTag}\"");
                        yield return ScreenShot($"lapangan-{scale:0}.png", true);
                    }
                    Look(middle, 47f);
                    Faction2Match.TestShowAll = true;
                    match.TestSelectIds();
                    match.TestPointer = new Vector2(5f, 5f);
                    yield return new WaitForSecondsRealtime(.5f);
                    yield return ScreenShot("lapangan-semua.png", true);
                    Faction2Match.TestShowAll = false;
                    scene.Resume();
                }

                if (WantedPart("geser"))
                {
                    // Bars and units belong to the same frame: the gap between them does not change while the camera runs.
                    match.SetPaused(true);
                    Look(field, 47f);
                    match.TestSelectIds(own[3]);
                    yield return new WaitForSecondsRealtime(.4f);
                    var eye = view.transform;
                    var end = new WaitForEndOfFrame();
                    Vector2 low = Vector2.one * 1e9f, high = -low;
                    float moved = 0f;
                    Vector3 from = eye.position;
                    for (int i = 0; i < 90; i++)
                    {
                        yield return null;
                        eye.position = from + new Vector3(18f * Mathf.Sin(i * .12f), 0f, 9f * Mathf.Sin(i * .19f));
                        yield return end;
                        if (Of(own[3]) is not { } mark) continue;
                        Vector2 body = Body(own[3], 0f), gap = new(mark.At.x - body.x, Screen.height - mark.At.y - body.y);
                        (low, high) = (Vector2.Min(low, gap), Vector2.Max(high, gap));
                        moved = Mathf.Max(moved, Mathf.Abs(body.x - Screen.width * .5f));
                    }
                    Check("menempel waktu digeser", (high - low).magnitude < 12f && moved > 100f, $"the bar keeps its place over the tank within {high.x - low.x:0.0} x {high.y - low.y:0.0} pixels, it ran {moved:0} pixels off the middle");
                    scene.Resume();
                }

                if (WantedPart("alarm"))
                {
                    // Look away while the enemy still shoots. The alarms rest while the camera is held (SoundScan).
                    stage.World.Suspended = false;
                    if (match.TestIdsOf(1, foeRifles).Length == 0) yield return Put(_ => { }, (foe, 1, 26f, 4f));
                    match.TestSelectIds();
                    match.TestPointer = new Vector2(5f, 5f);
                    var away = field + new Vector3(150f, 0f, 120f);
                    Look(away, 47f);
                    yield return Until(() => match.TestAlarms > 0 && overlay.TestCallSpots().Length > 0, 12f);
                    yield return new WaitForSecondsRealtime(.35f);
                    var spots = overlay.TestCallSpots();
                    yield return ScreenShot("lapangan-alarm.png", true);
                    Check("alarm", match.TestAlarms > 0 && spots.Length > 0, $"{match.TestAlarms} alarms, plate at {(spots.Length > 0 ? spots[0].ToString() : "-")}");
                    spots = overlay.TestCallSpots();
                    if (spots.Length > 0) match.Click(spots[0], false, false);
                    Check("klik alarm", Vector3.Distance(match.TestCameraFocus, field) < 70f, $"the camera looks {Vector3.Distance(match.TestCameraFocus, field):0} m from the fight");
                    Look(away, 47f);
                    match.GoToAlarm();
                    Check("spasi", Vector3.Distance(match.TestCameraFocus, field) < 70f, $"the camera looks {Vector3.Distance(match.TestCameraFocus, field):0} m from the fight");
                }
                yield return Empty();
            }

            if (WantedPart("film"))
            {
                stage.World.Suspended = false;
                int[] own = null;
                Look(field, 40f);
                yield return Put(ids => own = ids, (rifles, 0, -24f, 10f), (rockets, 0, -28f, -4f), (gun, 0, -18f, -16f), (tank, 0, -20f, 3f), (tank, 0, -26f, -12f), (heavy, 0, -14f, -5f));
                // The enemy waits in the fog: its units are known only once they are seen.
                foreach (var (key, x, z) in new[] { (foeRifles, 34f, 16f), (foeRifles, 38f, -2f), ("medium_tank", 42f, 8f), ("riot_tank", 40f, -14f) })
                    stage.Spawn(key, 1, field + new Vector3(x, 0f, z));
                match.TestSelectIds();
                match.TestPointer = new Vector2(5f, 5f);
                yield return new WaitForSecondsRealtime(.5f);
                var film = new Film(this, view, "lapangan-film", screen: true);
                yield return new WaitForSecondsRealtime(1f);
                match.TestPointer = Body(own[3]);
                yield return new WaitForSecondsRealtime(1.2f);
                match.TestPointer = new Vector2(5f, 5f);
                match.TestSelectIds(own);
                match.SetGroup(1);
                yield return new WaitForSecondsRealtime(1f);
                match.TestAiMove(field + new Vector3(22f, 0f, 2f), own);
                yield return new WaitForSecondsRealtime(3f);
                yield return Until(() => match.TestIdsOf(1, "medium_tank").Length > 0, 5f);
                int prey = match.TestIdsOf(1, "medium_tank").FirstOrDefault();
                Check("musuh terlihat", prey != 0, $"medium tank {prey}, {match.TestIdsOf(1, foeRifles).Length} squads");
                match.TestSelectIds(own[3], own[4]);
                if (prey != 0) match.TestClick(match.TestPosition(prey) + Vector3.up * 1.2f, right: true);
                for (float end = film.Now + 7f; film.Now < end;)
                {
                    match.TestPointer = match.TestHealth(prey).Hp > 0f ? Body(prey) : new Vector2(5f, 5f);
                    yield return null;
                }
                match.TestPointer = new Vector2(5f, 5f);
                match.TestSelectIds();
                yield return new WaitForSecondsRealtime(2f);
                // The player looks elsewhere, is told that his units are hit, and goes back with Space.
                foreach (var (key, x, z) in new[] { (foeRifles, 44f, 10f), (foeRifles, 46f, -8f) }) stage.Spawn(key, 1, field + new Vector3(x, 0f, z));
                Look(field + new Vector3(150f, 0f, 120f), 47f);
                yield return Until(() => match.TestAlarms > 0, 8f);
                yield return new WaitForSecondsRealtime(1.6f);
                match.GoToAlarm();
                yield return new WaitForSecondsRealtime(2.5f);
                yield return film.Cut();
                yield return Empty();
            }

            if (WantedPart("beban"))
            {
                // Two armies out of each other's reach, every bar shown: more than any battle needs.
                Vector3 crowd = home + new Vector3(0f, 0f, -20f);
                Look(crowd, 150f);
                yield return new WaitForSecondsRealtime(.5f);
                int Spawned(string key, Vector3 at, int count)
                {
                    at.y = stage.World.SurfaceHeight(at);
                    Vector3 screen = view.WorldToScreenPoint(at);
                    match.ArmSpawn(match.SandboxCatalog().First(entry => entry.Key == key).Id, 0, count);
                    match.Click(screen, false, false);
                    match.Cancel();
                    return count;
                }
                int units = 0;
                foreach (var (key, x, z) in new[] { (rifles, -50f, -60f), (rifles, 0f, -70f), (tank, 50f, -60f), (tank, 60f, 0f), (heavy, -70f, 0f), (heavy, 0f, 50f), ("medium_tank", -50f, 50f), ("raider_f2", 60f, 45f) })
                {
                    units += Spawned(key, crowd + new Vector3(x, 0f, z), 20);
                    yield return new WaitForSecondsRealtime(1.5f);
                }
                yield return new WaitForSecondsRealtime(4f);
                foreach (float scale in new[] { 47f, 72f, 150f })
                {
                    Look(crowd, scale);
                    foreach (string state in new[] { "tanpa", "biasa", "semua" })
                    {
                        overlay.style.display = state == "tanpa" ? DisplayStyle.None : DisplayStyle.Flex;
                        Faction2Match.TestShowAll = state == "semua";
                        if (state == "semua") match.TestSelectAll(); else match.TestSelectIds();
                        yield return OverlayCost($"{units} units, view {scale:0}, {state}", overlay, match);
                    }
                    yield return ScreenShot($"lapangan-ramai-{scale:0}.png", true);
                }
                Faction2Match.TestShowAll = false;
                match.TestSelectIds();
            }
            match.TestPointer = null;
            GalanganPathTest.TestLockCamera = false;
            stage.World.Suspended = false;
        }

        // Mean main-thread cost per frame: the whole frame, this interface's own markers, and all of UI Toolkit.
        private IEnumerator OverlayCost(string label, BattleOverlay overlay, Faction2Match match)
        {
            yield return new WaitForSecondsRealtime(.8f);
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            var recorders = new List<(string Name, ProfilerRecorder Recorder)>();
            string[] starts = { "RTS.", "UIElements", "UIR", "UIE", "PreLateUpdate.UIElements", "PostLateUpdate.UIElements", "Panel" };
            foreach (var handle in handles)
            {
                var about = ProfilerRecorderHandle.GetDescription(handle);
                if (about.UnitType == ProfilerMarkerDataUnit.TimeNanoseconds && starts.Any(about.Name.StartsWith))
                    recorders.Add((about.Name, new ProfilerRecorder(handle, 90, ProfilerRecorderOptions.Default | ProfilerRecorderOptions.CollectOnlyOnCurrentThread)));
            }
            foreach (var (_, recorder) in recorders) recorder.Start();
            var timing = new FrameTiming[1];
            var busy = new List<double>();
            for (int i = 0; i < 90; i++)
            {
                yield return null;
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, timing) > 0) busy.Add(timing[0].cpuMainThreadFrameTime - timing[0].cpuMainThreadPresentWaitTime);
            }
            busy.Sort();
            double Mean(ProfilerRecorder recorder)
            {
                double sum = 0;
                for (int i = 0; i < recorder.Count; i++) sum += recorder.GetSample(i).Value;
                return recorder.Count == 0 ? 0 : sum / recorder.Count / 1e6;
            }
            Note($"BEBAN {label}: main thread {(busy.Count > 0 ? busy[busy.Count / 2] : 0):0.00} ms median; {overlay.TestMarks.Count} marks, {overlay.Drawn} quads, {match.TestGroundMarks} on the ground; "
                + string.Join(", ", recorders.Select(r => (r.Name, Ms: Mean(r.Recorder))).Where(r => r.Ms >= .04).OrderByDescending(r => r.Ms).Take(16).Select(r => $"{r.Name} {r.Ms:0.00}")));
            foreach (var (_, recorder) in recorders) recorder.Dispose();
        }
    }
}
#endif
