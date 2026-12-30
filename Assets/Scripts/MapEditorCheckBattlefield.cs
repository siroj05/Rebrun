#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Pictures of Cinder Reach for the stages "district" and "ai3v3". "district::live" keeps the map open and obeys the lines of
    /// Logs/RtsUiCheck/medan.txt, so shaders, colours and light can be tuned without starting Unity again:
    ///   refresh | rebuild | shot name x z zoom pitch yaw [w h] | light Field v [v v] | tone/shape/kit/paint i v v v [v] | num _Name v |
    ///   bench name x z zoom pitch yaw (frame times with and without the scenery) | map (the picture for the menu and the minimap) | quit
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        private static readonly string[] Views =
        {
            "market -22 286 60 52 -22", "church 16 345 34 40 20", "stone -34 -286 62 40 38", "rail 34 -286 40 34 -48", "ford -434 -182 52 42 48",
            "works -96 -462 75 46 -22", "road -120 150 20 50 10", "wood -330 60 60 48 -22", "play 60 120 55 60 0",
        };

        private IEnumerator BattlefieldShots(GalanganPathTest world, bool live)
        {
            world.Suspended = true;
            foreach (string view in Views) yield return BattlefieldShot(world, view.Split(' '));
            Note("MEDAN " + world.Battlefield.TestSummary());
            if (live) yield return BattlefieldLive(world);
        }

        // "editor::cinderreach": the map editor with this map. A hill lifts what stands on it, paint shows, undo brings everything back.
        private IEnumerator BattlefieldEditor()
        {
            var editor = MapEditor.Open(_ => { });
            yield return null;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            editor.TestLoad(MapKit.CinderReachKey);
            Note($"MEDAN editor load {watch.ElapsedMilliseconds} ms: {editor.Status}");
            editor.TestLook(new Vector3(-150f, 0f, 120f), 46f, 50f, 0f);
            float Height() => editor.Document.HeightAt(-150f, 110f);
            float before = Height();
            yield return new WaitForSecondsRealtime(1f);
            while (ShaderUtil.anythingCompiling) yield return null;             // until then Unity draws the ground light blue
            yield return new WaitForSecondsRealtime(.5f);
            yield return Shot("cinder-editor-1.png");
            editor.TestStroke(0, 0, new Vector2(-150f, 110f), 2f, 28f, 1f);
            editor.TestStroke(1, 3, new Vector2(-175f, 95f), 1f, 10f, 1f);
            yield return new WaitForSecondsRealtime(.5f);
            yield return Shot("cinder-editor-2.png");
            Note($"MEDAN editor hill {Height() - before:0.00} m");
            editor.TestUndo();
            editor.TestUndo();
            yield return new WaitForSecondsRealtime(.5f);
            yield return Shot("cinder-editor-3.png");
            Note($"MEDAN editor after undo {Height() - before:0.00} m");
            Destroy(editor.gameObject);
            yield return null;
        }

        private static float Number(string word) => float.Parse(word, CultureInfo.InvariantCulture);

        private IEnumerator BattlefieldShot(GalanganPathTest world, string[] words)
        {
            float N(int i, float other) => i < words.Length ? Number(words[i]) : other;
            Pose(world.View, world.SurfaceHeight, new Vector3(N(1, 0), 20f, N(2, 0)), N(3, 60), N(4, 50), N(5, 0));
            yield return new WaitForSecondsRealtime(.25f);
            yield return Capture(world.View, "cinder-" + words[0] + ".png", (int)N(6, 1920), (int)N(7, 1080));
        }

        private IEnumerator BattlefieldLive(GalanganPathTest world)
        {
            string orders = Path.Combine(Folder, "medan.txt"), answer = Path.Combine(Folder, "medan-ok.txt");
            File.Delete(orders);
            File.WriteAllText(answer, "0");
            ShaderUtil.allowAsyncCompilation = false;
            Note("LIVE");
            for (bool on = true; on;)
            {
                yield return new WaitForSecondsRealtime(.2f);
                if (!File.Exists(orders)) continue;
                string[] lines;
                try { lines = File.ReadAllLines(orders); File.Delete(orders); } catch (IOException) { continue; }
                var said = new List<string>();
                foreach (string line in lines.Skip(1))
                {
                    var words = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (words.Length == 0) continue;
                    if (words[0] == "quit") on = false;
                    else if (words[0] == "shot") yield return BattlefieldShot(world, words.Skip(1).ToArray());
                    else if (words[0] == "bench") yield return BattlefieldBench(world, words.Skip(1).ToArray(), said);
                    else if (words[0] == "map") yield return BattlefieldMap(world);
                    else
                    {
                        try { BattlefieldOrder(world, words, said); }
                        catch (Exception problem) { said.Add($"{line}: {problem.Message}"); }
                        yield return null;
                    }
                }
                foreach (string name in new[] { "Ground", "Scenery", "Plants", "Water", "Smoke", "Wire" })
                {
                    var shader = Resources.Load<Shader>("Battlefield/" + name);
                    if (shader != null) said.AddRange(ShaderUtil.GetShaderMessages(shader).Where(m => m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                        .Select(m => $"{name}:{m.line} {m.message}").Distinct());
                }
                var compute = Resources.Load<ComputeShader>("Battlefield/Scenery");
                said.AddRange(ShaderUtil.GetComputeShaderMessages(compute).Where(m => m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                    .Select(m => $"compute:{m.line} {m.message}").Distinct());
                Note($"LIVE {lines[0]} {said.Count}");
                File.WriteAllText(answer, lines[0] + "\n" + string.Join("\n", said));
            }
        }

        // Six AIs fight over the map at eightfold speed. Then the busiest front at normal speed: frame cost with and without the scenery, pictures.
        // How far a place is from the outside of the nearest house (m), 0 inside.
        private static float ToHouse(GalanganPathTest world, Vector3 at)
        {
            float best = float.MaxValue;
            foreach (var house in world.Battlefield.Houses)
            {
                float x = at.x - house.At.x, z = at.z - house.At.y, cos = Mathf.Cos(house.Yaw), sin = Mathf.Sin(house.Yaw);
                var out2 = new Vector2(Mathf.Max(0f, Mathf.Abs(x * cos - z * sin) - house.Half.x), Mathf.Max(0f, Mathf.Abs(x * sin + z * cos) - house.Half.y));
                best = Mathf.Min(best, out2.magnitude);
            }
            return best;
        }

        // Stage "rumah": houses stop shots and sight (Tools/recoil_penghalang.lua). A tank of ours and one of theirs on the two sides of a
        // house: theirs may not be there until ours has driven round the corner. Then what a wall looks like when it is hit, and the fog's cost.
        // "rumah::live": stays open after the first picture, to tune the look of the fog. "rumah:puncakedit": pictures of the fog on that map.
        private IEnumerator HouseRun(RtsInterface ui)
        {
            const string ours = "medium_tank", theirs = "tank_mbt_t2_f1";
            ui.TestStartSandbox(string.IsNullOrEmpty(request.map) ? MapKit.CinderReachKey : request.map);
            float opened = Time.realtimeSinceStartup;
            Faction2Match match = null;
            while (Time.realtimeSinceStartup < opened + 300f && (match == null || !match.Loaded && match.LoadError == null)) { match = ui.TestMatch; yield return null; }
            if (match == null || !match.Loaded) throw new InvalidOperationException("House test could not load: " + match?.LoadError);
            yield return new WaitForSecondsRealtime(2f);   // the match start sets Suspended itself
            var stage = new Stage(match);
            var world = stage.World;
            GalanganPathTest.TestLockCamera = true;
            world.Suspended = true;

            var all = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
            match.TestUnits(all);
            float FromOurs(Vector3 at) => all.Where(u => u.Team == 0).Min(u => Vector3.Distance(u.Position, at));
            if (world.Battlefield == null)
            {
                foreach (float scale in new[] { 60f, 130f, 300f })
                {
                    stage.Look(all.First(u => u.Team == 0).Position, scale, 55f, 0f);
                    yield return new WaitForSecondsRealtime(1f);
                    yield return ScreenShot($"rumah-{request.map}-{scale:0}.png", true);
                }
                yield break;
            }
            (Vector3 Middle, Vector3 Across, Vector3 Along, float Thick, float Wide) site = default;
            float nearest = float.MaxValue;
            foreach (var house in world.Battlefield.Houses)
                for (int turn = 0; turn < 2; turn++)
                {
                    var turned = Quaternion.Euler(0f, house.Yaw * Mathf.Rad2Deg, 0f);
                    var middle = new Vector3(house.At.x, 0f, house.At.y);
                    var (across, along) = turn == 0 ? (turned * Vector3.right, turned * Vector3.forward) : (turned * Vector3.forward, turned * Vector3.right);
                    var (thick, wide) = turn == 0 ? (house.Half.x, house.Half.y) : (house.Half.y, house.Half.x);
                    float far = FromOurs(middle);
                    if (far < 90f || far > nearest || thick < 3.5f || wide < 5.5f || wide > 9f) continue;
                    // room for both tanks and for the way round, and no other house that hides them
                    bool room = true;
                    foreach (var (a, b) in new[] { (thick + 9f, 0f), (-thick - 9f, 0f), (thick + 7f, wide + 9f), (0f, wide + 10f), (-thick - 5f, wide + 5f) })
                        room &= ToHouse(world, middle + across * a + along * b) > 4.5f;
                    if (room) (nearest, site) = (far, (middle, across, along, thick, wide));
                }
            if (nearest == float.MaxValue) throw new InvalidOperationException("House test found no house with room around it.");
            Vector3 At(float across, float along) => site.Middle + site.Across * across + site.Along * along;
            Note($"RUMAH at ({site.Middle.x:0}, {site.Middle.z:0}), {2f * site.Thick:0.0} m thick, {2f * site.Wide:0.0} m wide, {nearest:0} m from our nearest unit; {match.TestReport()}");

            stage.Look(site.Middle, 46f, 55f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            stage.Spawn(ours, 0, At(site.Thick + 9f, 0f));
            stage.Spawn(theirs, 1, At(-site.Thick - 9f, 0f));
            for (float end = Time.realtimeSinceStartup + 6f; Time.realtimeSinceStartup < end && match.TestIds(ours).All(id => Vector3.Distance(match.TestPosition(id), site.Middle) > 40f);) yield return null;
            int tank = match.TestIds(ours).OrderBy(id => Vector3.Distance(match.TestPosition(id), site.Middle)).First();
            yield return new WaitForSecondsRealtime(3f);
            Vector3? Enemy()
            {
                match.TestUnits(all);
                foreach (var u in all) if (u.Team == 1 && u.Visible && Vector3.Distance(u.Position, site.Middle) < 45f) return u.Position;
                return null;
            }
            Note($"RUMAH both stand for 3 s, enemy drawn: {(Enemy() is { } early ? $"yes, at {early}" : "no")}");
            if (Enemy() != null) Note("ERROR RUMAH the enemy behind the house is shown");
            yield return ScreenShot("rumah-1-tersembunyi.png", true);
            if (request.unit == "live") { yield return BattlefieldLive(world); yield break; }   // to tune how the fog looks

            // Round the corner: where does it stand when the enemy appears, and is there really no house between the two then?
            var film = new Film(this, world.View, "rumah", true);
            match.TestMove(At(-1f, site.Wide + 10f), new[] { tank });
            float began = Time.realtimeSinceStartup;
            bool appeared = false;
            while (Time.realtimeSinceStartup < began + 14f)
            {
                if (!appeared && Enemy() is { } seen)
                {
                    appeared = true;
                    var own = match.TestPosition(tank);
                    float inside = Enumerable.Range(1, 60).Select(i => Vector3.Lerp(own, seen, i / 61f)).Count(p => ToHouse(world, p) <= 0f) / 60f * Vector3.Distance(own, seen);
                    Note($"RUMAH enemy appears after {Time.realtimeSinceStartup - began:0.0} s, {Vector3.Distance(own, seen):0.0} m away, {inside:0.0} m of the line between the two lies in a house");
                    yield return ScreenShot("rumah-2-muncul.png", true);
                }
                yield return null;
            }
            yield return film.Cut();
            if (!appeared) Note("ERROR RUMAH the enemy never appeared");
            yield return ScreenShot("rumah-3-tembak.png", true);

            // What a wall looks like when it is hit: small arms, a cannon, a rocket.
            stage.Look(At(site.Thick, 0f), 20f, 40f, Mathf.Atan2(-site.Across.x, -site.Across.z) * Mathf.Rad2Deg);
            yield return new WaitForSecondsRealtime(.6f);
            var kinds = new[] { (CombatEffects.ImpactClass.Senapan, .3f, 1), (CombatEffects.ImpactClass.Meriam, 1f, 3), (CombatEffects.ImpactClass.Roket, 1f, 3) };
            for (int i = 0; i < kinds.Length; i++)
            {
                var (kind, scale, blast) = kinds[i];
                for (int k = 0; k < (i == 0 ? 6 : 1); k++)
                {
                    var wall = At(site.Thick, (i - 1) * site.Wide * .55f + k * .35f);
                    stage.Combat.WallHit(-1, new Vector3(wall.x, world.SurfaceHeight(wall) + 1.6f + .2f * (k % 3), wall.z), -site.Across, scale, 71 + i * 7 + k, kind, blast);
                }
            }
            yield return new WaitForSecondsRealtime(.12f);
            yield return ScreenShot("rumah-4-dinding.png", true);
            yield return new WaitForSecondsRealtime(.35f);
            yield return ScreenShot("rumah-5-dinding.png", true);

            stage.Look(site.Middle, 60f, 55f, 0f);
            yield return FrameCost("fog, near");
            match.Overview();
            yield return new WaitForSecondsRealtime(1f);
            yield return ScreenShot("rumah-6-peta.png", true);
            GalanganPathTest.TestLockCamera = false;
            world.Suspended = false;
        }

        // Stage "kabut": enemies on the edge of our sight that come and go within a quarter of a second. Nothing may stay behind where they
        // stood (user 2026-12-30: "model musuh tertinggal"), nobody may stand there twice, and one that dies right then must be gone too.
        private IEnumerator FogEdgeRun(RtsInterface ui)
        {
            ui.TestStartSandbox(string.IsNullOrEmpty(request.map) ? "puncakedit" : request.map);
            float opened = Time.realtimeSinceStartup;
            Faction2Match match = null;
            while (Time.realtimeSinceStartup < opened + 300f && (match == null || !match.Loaded && match.LoadError == null)) { match = ui.TestMatch; yield return null; }
            if (match == null || !match.Loaded) throw new InvalidOperationException("Fog test could not load: " + match?.LoadError);
            yield return new WaitForSecondsRealtime(2f);   // the match start sets Suspended itself
            var stage = new Stage(match);
            GalanganPathTest.TestLockCamera = true;
            stage.World.Suspended = true;
            var centre = LevelGround(stage, out _);   // out of reach of our towers, or they shoot the enemies before the end
            stage.Look(centre, 27f, 55f, 0f);
            yield return new WaitForSecondsRealtime(.7f);
            // Ours only looks (no gun), theirs have none either; the squad stands out of its own range.
            stage.Spawn("robot_insinyur", 0, centre + new Vector3(0f, 0f, -14f));
            var cast = new[] { ("tank_insinyur_f2", new Vector3(-13f, 0f, 2f)), ("robot_insinyur", new Vector3(-4f, 0f, 3f)), ("pompa_minyak", new Vector3(6f, 0f, 3f)), ("robot_infanteri", new Vector3(16f, 0f, 9f)) };
            foreach (var (key, at) in cast) stage.Spawn(key, 1, centre + at);
            int[] Theirs() => match.TestNear(1, centre, 40f);
            for (float end = Time.realtimeSinceStartup + 8f; Time.realtimeSinceStartup < end && Theirs().Length < cast.Length;) yield return null;
            yield return new WaitForSecondsRealtime(2f);
            var ids = Theirs();
            Note($"KABUT {ids.Length} of {cast.Length} enemies stand in sight, drawn {string.Join("/", ids.Select(match.TestCopies))} times");
            if (ids.Length < cast.Length) Note("ERROR KABUT an enemy is missing");
            yield return ScreenShot("kabut-1-terlihat.png", true);

            // Out of sight and back again, as on the edge of the fog.
            var afterFrame = new WaitForEndOfFrame();
            int most = 0, turns = 0;
            for (float began = Time.realtimeSinceStartup, at = 0f; at < 2.1f; at = Time.realtimeSinceStartup - began)
            {
                bool hidden = (int)(at / .07f) % 2 == 0;
                if (hidden != (match.TestHide != null)) { match.TestHide = hidden ? new HashSet<int>(ids) : null; turns++; }
                yield return afterFrame;
                most = Mathf.Max(most, ids.Max(match.TestCopies));
            }
            match.TestHide = new HashSet<int>(ids);
            yield return new WaitForSecondsRealtime(2.5f);
            string stray = match.TestStray();
            Note($"KABUT {turns} times in and out in 2 s: at most {most} of one enemy at the same time; all gone since 2,5 s, still standing there: {(stray.Length == 0 ? "nothing" : stray)}");
            if (stray.Length > 0) Note("ERROR KABUT models of enemies that are not there");
            if (most > 1) Note("ERROR KABUT an enemy stands there more than once");
            yield return ScreenShot("kabut-2-pergi.png", true);

            match.TestHide = null;
            yield return new WaitForSecondsRealtime(1f);
            Note($"KABUT back in sight: {Theirs().Length} enemies, drawn {string.Join("/", ids.Select(match.TestCopies))} times");
            if (ids.Any(id => match.TestCopies(id) != 1)) Note("ERROR KABUT not every enemy is back exactly once");

            // One that is destroyed right after it came back.
            match.TestHide = new HashSet<int>(ids);
            yield return new WaitForSecondsRealtime(.07f);
            match.TestHide = null;
            yield return new WaitForSecondsRealtime(.07f);
            match.SandboxKill(ids);
            yield return new WaitForSecondsRealtime(5f);
            stray = match.TestStray();
            Note($"KABUT destroyed: {Theirs().Length} enemies left, {match.TestLeaving()} models falling, still standing there: {(stray.Length == 0 ? "nothing" : stray)}");
            if (stray.Length > 0 || Theirs().Length > 0 || match.TestLeaving() > 0) Note("ERROR KABUT something stays behind after a death");
            yield return ScreenShot("kabut-3-hancur.png", true);
            GalanganPathTest.TestLockCamera = false;
            stage.World.Suspended = false;
        }

        private IEnumerator BattlefieldWar(Faction2Match match, GalanganPathTest world)
        {
            if (!int.TryParse(Environment.GetEnvironmentVariable("EXPERIMENTAL_AI_MINUTES"), out int minutes)) minutes = 2;
            var combat = match.GetComponent<CombatEffects>();
            var hits = new List<(float Time, Vector3 At)>();
            combat.TestGroundHit = (at, _) => hits.Add((Time.unscaledTime, at));
            var walls = new List<(float Time, Vector3 At, int Blast, float House)>();
            CombatEffects.TestWallHit = (at, _, blast) => walls.Add((Time.unscaledTime, at, blast, ToHouse(world, at)));
            Vector3 Front()
            {
                hits.RemoveAll(h => Time.unscaledTime - h.Time > 8f);
                return hits.Count == 0 ? match.TestCrowd().at : hits.OrderByDescending(h => hits.Count(o => (o.At - h.At).sqrMagnitude < 900f)).First().At;
            }
            GalanganPathTest.TestLockCamera = true;
            match.SetSpectatorSpeed(8);
            match.Overview();
            for (int minute = 1; minute <= minutes; minute++)
            {
                yield return new WaitForSecondsRealtime(60f);
                Note($"3v3 minute {minute}: game {SquadLog.Frame / 1800f:0.0} min, units per team [{string.Join(",", match.TestUnitsPerTeam(6))}], ground hits {hits.Count}, wall hits {walls.Count}");
            }
            match.SetSpectatorSpeed(1);
            SquadLog.Enabled = false;
            yield return new WaitForSecondsRealtime(4f);
            foreach (bool on in new[] { true, false })
            {
                world.Battlefield.Visible = on;
                string label = on ? "with scenery" : "without scenery";
                match.Overview();
                yield return FrameCost("far " + label);
                match.TestFocus(Front());
                world.TestScale(45f);
                yield return FrameCost("near " + label);
            }
            world.Battlefield.Visible = true;
            for (int i = 0; i < 8; i++)
            {
                match.TestFocus(Front());
                world.TestScale(i % 2 == 0 ? 45f : 26f);
                yield return new WaitForSecondsRealtime(1.3f);
                yield return ScreenShot($"cinder-perang-{i}.png");
            }
            // The next shots that end at a wall, seen from close by.
            for (int shot = 0; shot < 3; shot++)
            {
                int known = walls.Count;
                for (float end = Time.unscaledTime + 20f; Time.unscaledTime < end && !walls.Skip(known).Any(w => w.Blast > 0);) yield return null;
                if (!walls.Skip(known).Any(w => w.Blast > 0)) break;
                match.TestFocus(walls.Skip(known).First(w => w.Blast > 0).At);
                world.TestScale(24f);
                yield return null;
                yield return ScreenShot($"cinder-dinding-{shot}.png");
                yield return new WaitForSecondsRealtime(1f);
            }
            var far = walls.Select(w => w.House).OrderBy(d => d).ToList();
            Note($"3v3 shots that ended at a wall: {walls.Count}, by size [{string.Join(", ", walls.GroupBy(w => w.Blast).OrderBy(g => g.Key).Select(g => $"{g.Key}: {g.Count()}"))}], "
                + $"{far.Count(d => d < 1f)} at a house, the others at ruins and wrecks");
            combat.TestGroundHit = null;
            CombatEffects.TestWallHit = null;
            GalanganPathTest.TestLockCamera = false;
        }

        private IEnumerator BattlefieldBench(GalanganPathTest world, string[] words, List<string> said)
        {
            Pose(world.View, world.SurfaceHeight, new Vector3(Number(words[1]), 20f, Number(words[2])), Number(words[3]), Number(words[4]), Number(words[5]));
            int sync = QualitySettings.vSyncCount, rate = Application.targetFrameRate;
            (QualitySettings.vSyncCount, Application.targetFrameRate) = (0, -1);
            var timing = new FrameTiming[1];
            foreach (bool on in new[] { true, false })
            {
                world.Battlefield.Visible = on;
                for (int i = 0; i < 30; i++) yield return null;
                double main = 0, render = 0, gpu = 0;
                int n = 0;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 120; i++)
                {
                    FrameTimingManager.CaptureFrameTimings();
                    yield return null;
                    if (FrameTimingManager.GetLatestTimings(1, timing) == 0) continue;
                    (main, render, gpu, n) = (main + timing[0].cpuMainThreadFrameTime, render + timing[0].cpuRenderThreadFrameTime, gpu + timing[0].gpuFrameTime, n + 1);
                }
                said.Add($"{words[0]} {(on ? "with" : "without")} scenery: {watch.Elapsed.TotalMilliseconds / 120:0.00} ms a frame, main {main / n:0.00}, render {render / n:0.00}, gpu {gpu / n:0.00}");
            }
            world.Battlefield.Visible = true;
            (QualitySettings.vSyncCount, Application.targetFrameRate) = (sync, rate);
        }

        // The whole map from straight above, without haze: Tools/cinder_picture.py makes the menu picture and the minimap of it.
        private IEnumerator BattlefieldMap(GalanganPathTest world)
        {
            var view = world.View;
            bool fog = RenderSettings.fog;
            float field = view.fieldOfView;
            view.orthographic = true;
            view.orthographicSize = 640f;
            view.transform.SetPositionAndRotation(new Vector3(0, 1000f, 0), Quaternion.Euler(90f, 0f, 0f));
            view.farClipPlane = 2000f;
            for (int i = 0; i < 5; i++)
            {
                RenderSettings.fog = false;
                yield return null;
            }
            yield return Capture(view, "cinder-map.png", 3072, 2560);
            view.orthographic = false;
            view.fieldOfView = field;
            RenderSettings.fog = fog;
        }

        private static void BattlefieldOrder(GalanganPathTest world, string[] words, List<string> said)
        {
            float[] v = words.Skip(2).Where(w => float.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out _)).Select(Number).ToArray();
            switch (words[0])
            {
                case "refresh":
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                    world.Battlefield.TestRebuild();
                    break;
                case "rebuild":
                    world.Battlefield.TestRebuild();
                    break;
                case "light":
                    object look = RtsGraphics.Look;
                    var field = typeof(Daylight).GetField(words[1]);
                    field.SetValue(look, field.FieldType == typeof(Color) ? new Color(v[0], v[1], v[2]) : v[0]);
                    world.View.GetComponent<RtsGraphics>().Apply((Daylight)look);
                    break;
                case "num":
                    Shader.SetGlobalFloat(words[1], v[0]);
                    break;
                case "drawn":
                    said.Add(world.Battlefield.TestDrawn());
                    break;
                default:
                    Battlefield.TestTune(words[0], int.Parse(words[1]), v);
                    break;
            }
        }
    }
}
#endif
