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
    /// Infantry Squad F2 of 2026-12-25 (blender-assets/regu-infanteri-f2), stage "prajuritf2": the drawn troopers against their Blender rig
    /// in every clip, sparks where rounds strike them, the explosion of a trooper, the way back to life at the Command Core, and two films.
    /// map: parts by name, comma separated: model, pose, tembak, kena, mati, kabut, pulih, film; barak (out of the Barracks) and beban (frame cost) only when named.
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        // Box (min, max) of every piece in every frame, read from the rig in Prajurit-F2.blend (cek/benar_game.py), not from the clip file.
        [Serializable] private sealed class RigClip { public string name; public int frames; public float fps; public float[] box; }
        [Serializable] private sealed class RigBoxes { public string[] pieces; public RigClip[] clips; }

        private IEnumerator SquadF2Run(RtsInterface ui)
        {
            const string key = "robot_infanteri_f2", tag = "regu-f2", rifles = "robot_infanteri";
            BuildingScene scene = null;
            yield return OpenBuilding(ui, key, tag, opened => scene = opened);
            if (scene == null) yield break;
            var (match, stage, view) = (scene.Match, scene.Stage, scene.View);
            int id = scene.Id;
            var squad = match.TestSquad(id);
            Vector3 home = scene.Home;
            bool moved = !string.IsNullOrEmpty(request.unit);   // "x,z": another place than the flattest field
            if (moved) home = new Vector3(EventNumber(request.unit.Split(',')[0]), 0f, EventNumber(request.unit.Split(',')[1]));

            Vector3 Middle(SquadTroopers of)
            {
                var alive = of.TestPositions().Where(p => !float.IsNaN(p.x)).ToArray();
                return alive.Length == 0 ? home : alive.Aggregate(Vector3.zero, (a, b) => a + b) / alive.Length;
            }
            // Camera on a point, up metres above the ground under it.
            void Aim(Vector3 at, float scale, float pitch, float yaw, float up = 1.1f)
            {
                Pose(view, stage.World.SurfaceHeight, at, scale, pitch, yaw);
                view.transform.position += Vector3.up * up;
            }
            IEnumerator Shot(string name, Vector3 at, float scale, float pitch, float yaw, float up = 1.1f, bool still = true)
            {
                if (still) match.SetPaused(true);
                Aim(at, scale, pitch, yaw, up);
                yield return new WaitForSecondsRealtime(.3f);
                yield return Capture(view, $"{tag}-{name}.png");
                if (still) scene.Resume();
            }
            // The camera glides from one view to the next around a moving point.
            IEnumerator Glide(float seconds, Func<Vector3> at, (float Scale, float Pitch, float Yaw) from, (float Scale, float Pitch, float Yaw) to, float up = 1.1f)
            {
                Vector3 centre = at();
                for (float t = 0f; t < seconds; t += Time.deltaTime)
                {
                    centre = Vector3.Lerp(centre, at(), 1f - Mathf.Exp(-5f * Time.deltaTime));
                    float s = Mathf.SmoothStep(0f, 1f, t / seconds);
                    Aim(centre, from.Scale * Mathf.Pow(to.Scale / from.Scale, s), Mathf.Lerp(from.Pitch, to.Pitch, s), Mathf.Lerp(from.Yaw, to.Yaw, s), up);
                    yield return null;
                }
            }
            IEnumerator Until(Func<bool> done, float limit)
            {
                for (float end = Time.realtimeSinceStartup + limit; !done() && Time.realtimeSinceStartup < end;) yield return null;
            }
            // A new squad in place of the present one.
            IEnumerator Fresh(Vector3 at)
            {
                match.SandboxClear(1);
                match.TestSelectIds(match.TestIds(key));
                match.SandboxRemoveSelected();
                yield return Until(() => match.TestIds(key).Length == 0, 5f);
                stage.Look(at, 30f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.4f);
                stage.Spawn(key, 0, at);
                yield return Until(() => match.TestIds(key).Length > 0, 6f);
                yield return new WaitForSecondsRealtime(1.2f);
                id = match.TestIds(key)[0];
                squad = match.TestSquad(id);
            }
            int Alive() => squad.TestPositions().Count(p => !float.IsNaN(p.x));
            if (moved) yield return Fresh(home);

            // ----- Model, textures, name -----
            if (WantedPart("model"))
            {
                var skin = squad.GetComponentsInChildren<SkinnedMeshRenderer>();
                var material = skin[0].sharedMaterial;
                var textures = new[] { "_BaseMap", "_Mask" }.Select(n => (Texture2D)material.GetTexture(n)).ToArray();
                Note($"{tag} {squad.TestCount} troopers, {skin.Length} skins of {skin[0].sharedMesh.triangles.Length / 3} triangles, {skin[0].sharedMaterials.Length} material, "
                    + $"{squad.GetComponentsInChildren<Renderer>().Count(r => r.enabled)} renderers on, height {skin[0].sharedMesh.bounds.size.y:0.00} m, pbr {material.GetFloat("_Pbr")}, textures "
                    + string.Join(", ", textures.Select(t => $"{t.width} {t.format} mips {t.mipmapCount} streamed {t.streamingMipmaps}")));
                Note($"{tag} called {match.SandboxCatalog().First(entry => entry.Key == key)}; {match.TestSquadInfo()}");
                float yaw = squad.TestTrooper(0).Root.eulerAngles.y;
                yield return Shot("model-regu", Middle(squad), 4.2f, 24f, yaw + 200f, .9f);
                yield return Shot("model-dekat", squad.TestPositions()[0], 1.5f, 10f, yaw + 205f, 1.15f);
                yield return Shot("model-belakang", squad.TestPositions()[0], 1.5f, 16f, yaw + 335f, 1.15f);
                yield return Shot("model-rts", Middle(squad), 14f, 55f, 0f);
                stage.Look(home, 34f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.4f);
                stage.Spawn(key, 1, home + Vector3.right * 17f);
                yield return new WaitForSecondsRealtime(.6f);
                yield return Shot("tim", home + Vector3.right * 8.5f, 13f, 50f, 0f);
                match.SandboxClear(1);
                match.TestSelectIds(id);
                match.TestFocus(home);
                foreach (float scale in new[] { 26f, 60f, 130f })
                {
                    stage.World.TestScale(scale);
                    yield return new WaitForSecondsRealtime(.7f);
                    yield return ScreenShot($"{tag}-hud{scale:0}.png", true);
                }
                match.TestSelectIds();
                stage.World.Suspended = true;
                yield return Fresh(home);
            }

            // ----- Drawn pieces against the rig: every clip that plays while they stand, walk, aim, fire, and fire on the move -----
            if (WantedPart("pose"))
            {
                var rig = JsonUtility.FromJson<RigBoxes>(File.ReadAllText(Path.Combine(Folder, "prajurit-f2-demo.json")));
                var shape = squad.TestTrooper(0).Parts.Where(p => p != null && p.GetComponent<MeshFilter>() != null)
                    .ToDictionary(p => p.name, p => p.GetComponent<MeshFilter>().sharedMesh.vertices);
                Note($"{tag} pieces {shape.Count} of {rig.pieces.Length}, vertices {shape.Values.Sum(v => v.Length)}");
                var worst = new Dictionary<string, (int Samples, float Far, string Where)>();
                int turn = 0;
                float feet = 0f, feetTime = 0f;
                var foot = new Dictionary<Transform, Matrix4x4>();
                IEnumerator Compare(float seconds)
                {
                    foot.Clear();
                    for (float end = Time.time + seconds; Time.time < end;)
                    {
                        Aim(Middle(squad), 7f, 40f, 0f);
                        yield return null;
                        turn = (turn + 1) % squad.TestCount;
                        var t = squad.TestTrooper(turn);
                        var clip = rig.clips.First(c => c.name == t.Clip);
                        bool loops = t.Clip != "aim";
                        float length = (clip.frames - 1) / clip.fps, frame = (loops ? Mathf.Repeat(t.Time, length) : Mathf.Min(t.Time, length)) * clip.fps;
                        // A turning piece's box does not grow in a straight line between two frames (up to 12 mm off halfway): only next to a frame.
                        if (t.Alive && !t.Mixed && Mathf.Abs(frame - Mathf.Round(frame)) < .07f)
                        {
                            int a = Mathf.Clamp((int)frame, 0, clip.frames - 1), b = Mathf.Min(a + 1, clip.frames - 1);
                            worst.TryGetValue(t.Clip, out var so);
                            so.Samples++;
                            for (int p = 0; p < rig.pieces.Length; p++)
                            {
                                var part = t.Parts.First(q => q != null && q.name == rig.pieces[p]);
                                var to = Matrix4x4.TRS(part.localPosition, part.localRotation, part.localScale);
                                Vector3 low = Vector3.one * 99f, high = -low;
                                foreach (var v in shape[part.name]) { var w = to.MultiplyPoint3x4(v); low = Vector3.Min(low, w); high = Vector3.Max(high, w); }
                                for (int k = 0; k < 6; k++)
                                {
                                    float want = Mathf.Lerp(clip.box[(a * rig.pieces.Length + p) * 6 + k], clip.box[(b * rig.pieces.Length + p) * 6 + k], frame - a);
                                    float off = Mathf.Abs((k < 3 ? low[k] : high[k - 3]) - want);
                                    if (off > so.Far) (so.Far, so.Where) = (off, $"{part.name} at {t.Time:0.00} s");
                                }
                            }
                            worst[t.Clip] = so;
                        }
                        // The foot that carries must not slide on the ground.
                        for (int i = 0; i < squad.TestCount; i++)
                        {
                            var q = squad.TestTrooper(i);
                            if (!q.Alive || q.Mixed || q.Clip is not ("walk" or "run" or "walk_fire")) continue;
                            foreach (var part in q.Parts)
                            {
                                if (part == null || part.name is not ("kaki_kanan" or "kaki_kiri")) continue;
                                // Lowest point of the boot, with the piece as it stands now.
                                Vector3 sole = Vector3.up * 99f, touch = Vector3.zero;
                                foreach (var v in shape[part.name]) { var w = part.TransformPoint(v); if (w.y < sole.y) (sole, touch) = (w, v); }
                                bool down = sole.y - q.Root.position.y < .006f;
                                if (down && foot.TryGetValue(part, out var was))   // the same point of the boot a frame ago: a foot may roll over its toe
                                {
                                    var slid = sole - was.MultiplyPoint3x4(touch);
                                    feet += new Vector2(slid.x, slid.z).magnitude;
                                    feetTime += Time.deltaTime;
                                }
                                if (down) foot[part] = part.localToWorldMatrix; else foot.Remove(part);
                            }
                        }
                    }
                }
                yield return Compare(9f);
                yield return Shot("pose-siaga", Middle(squad), 3.6f, 14f, squad.TestTrooper(0).Root.eulerAngles.y + 150f, .9f);
                match.TestMove(home + new Vector3(0f, 0f, 26f), new[] { id });
                yield return Compare(3.2f);
                for (int i = 0; i < 3; i++)
                {
                    yield return Shot($"pose-lari{i + 1}", Middle(squad), 3.8f, 12f, squad.TestTrooper(0).Root.eulerAngles.y + 90f, .9f);
                    yield return new WaitForSecondsRealtime(.35f);
                }
                yield return Compare(5f);
                Note($"{tag} the foot that carries slides {(feetTime > 0f ? feet / feetTime * 100f : 0f):0.0} cm/s over {feetTime:0.0} s");
                yield return Fresh(home);
                stage.Look(home, 40f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.4f);
                stage.Spawn("pabrik_kendaraan", 1, home + new Vector3(18f, 0f, 0f));
                yield return Compare(9f);
                match.TestMove(Middle(squad) + new Vector3(0f, 0f, 10f), new[] { id });
                yield return Compare(4f);
                match.TestMove(home, new[] { id });
                yield return Compare(4.5f);
                match.SandboxClear(1);   // no more target: they keep aiming for a moment
                yield return Compare(2.5f);
                foreach (var pair in worst.OrderBy(p => p.Key))
                    Note($"{tag} {pair.Key}: {pair.Value.Samples} poses, at most {pair.Value.Far * 1000f:0.0} mm from the rig ({pair.Value.Where})");
                if (worst.Values.Any(w => w.Far > .004f) || worst.Count < 7) Note($"ERROR {tag} poses differ from Blender or clips missing: {string.Join(" ", worst.Keys)}");
                yield return Fresh(home);
            }

            // ----- Aim and fire, close up -----
            if (WantedPart("tembak"))
            {
                stage.Look(home, 40f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.4f);
                stage.Spawn("pabrik_kendaraan", 1, home + new Vector3(18f, 0f, 0f));
                yield return Until(() => squad.TestTrooper(0).Clip is "fire" or "aim", 12f);
                yield return new WaitForSecondsRealtime(1f);
                var film = new Film(this, view, tag + "-tembak");
                yield return Glide(5f, () => Middle(squad), (4.4f, 14f, 310f), (3.2f, 12f, 250f), .9f);
                yield return Glide(4f, () => squad.TestPositions().First(p => !float.IsNaN(p.x)), (1.7f, 10f, 320f), (1.7f, 10f, 5f), 1.2f);
                match.TestMove(Middle(squad) + new Vector3(0f, 0f, 16f), new[] { id });
                yield return Glide(4.5f, () => Middle(squad), (4.4f, 14f, 300f), (4.4f, 14f, 240f), .9f);
                yield return film.Cut();
                match.SandboxClear(1);
                yield return Fresh(home);
            }

            // ----- Hit by rifles: sparks where the rounds strike -----
            if (WantedPart("kena"))
            {
                int struck = 0, onBody = 0;
                stage.Look(home, 40f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.4f);
                stage.Spawn(rifles, 1, home + new Vector3(24f, 0f, 3f));
                var film = new Film(this, view, tag + "-kena");
                match.TestCombatEvent = p =>
                {
                    if (p[2] != "v2_impact") return;
                    struck++;
                    var at = new Vector3(EventNumber(p[3]) / 8f - stage.World.HalfWidth, 0f, EventNumber(p[5]) / 8f - stage.World.HalfDepth);
                    if (squad != null && squad.BodyAt(at) != null) onBody++;
                };
                int before = Alive();
                yield return Glide(4f, () => Middle(squad), (5.5f, 20f, 340f), (3.4f, 12f, 300f), .9f);
                for (int i = 0; i < 3 && Alive() > 0; i++)
                {
                    int slot = Array.FindIndex(squad.TestPositions(), p => !float.IsNaN(p.x));
                    yield return Glide(3.2f, () => squad.TestPositions()[slot] is { } p && !float.IsNaN(p.x) ? p : Middle(squad), (2.1f, 12f, 330f - 30f * i), (1.8f, 10f, 310f - 30f * i), 1.1f);
                }
                yield return Glide(4f, () => Middle(squad), (5.5f, 24f, 240f), (9f, 45f, 270f), .9f);
                match.TestCombatEvent = null;
                yield return film.Cut();
                Note($"{tag} under fire: {before} -> {Alive()} troopers, {struck} impacts, {onBody} within reach of a trooper, exploded {stage.Combat.TestTrooperBlasts}; {match.TestSquadInfo()}");
                yield return Fresh(home);
            }

            // ----- A trooper explodes; then three at once; the pieces come to rest and go -----
            if (WantedPart("mati"))
            {
                var film = new Film(this, view, tag + "-mati");
                int had = stage.Combat.TestTrooperBlasts;
                for (int slot = 5; slot >= 4; slot--)
                {
                    var at = squad.TestPositions()[slot];
                    float yaw = 40f + 60f * slot;
                    Aim(at, 3.4f, 14f, yaw);
                    yield return new WaitForSecondsRealtime(1f);
                    match.TestKillTrooper(id, slot);
                    yield return Glide(3.4f, () => at, (3.4f, 14f, yaw), (3.4f, 18f, yaw + 12f));
                }
                var middle = Middle(squad);
                Aim(middle, 7f, 38f, 0f);
                yield return new WaitForSecondsRealtime(.6f);
                for (int slot = 3; slot >= 1; slot--) match.TestKillTrooper(id, slot);
                yield return Glide(4f, () => middle, (7f, 38f, 0f), (4f, 24f, 20f), .5f);
                yield return Shot("mati-sisa", middle, 3f, 24f, 20f, .4f, false);
                Note($"{tag} exploded {stage.Combat.TestTrooperBlasts - had}, scars {match.TestScarCount()}; {match.TestSquadInfo()}");
                yield return Glide(9f, () => middle, (4f, 24f, 20f), (6f, 32f, 40f), .5f);
                yield return Shot("mati-bersih", middle, 7f, 38f, 0f, .4f, false);
                yield return film.Cut();
                yield return Fresh(home);
                var last = squad;
                Aim(home, 8f, 40f, 0f, .5f);
                yield return new WaitForSecondsRealtime(1f);
                film = new Film(this, view, tag + "-habis");
                yield return new WaitForSecondsRealtime(.5f);
                match.SandboxKill(id);   // the whole unit at once: six explosions in a row, no blast of a vehicle on top
                yield return new WaitForSecondsRealtime(3f);
                yield return film.Cut();
                Note($"{tag} whole squad: squads left {match.TestIds(key).Length}, its pieces still there {last != null}");
                yield return new WaitForSecondsRealtime(14f);
                Note($"{tag} 15 s later: its object is gone {last == null}");
                yield return Fresh(home);
            }

            // ----- Out of sight is not dead: enemies that the fog swallows, a squad taken off the field, and one that is killed -----
            if (WantedPart("kabut"))
            {
                string State(SquadTroopers of) => of == null ? "gone" : string.Join(" ", Enumerable.Range(0, of.TestCount).Select(n => of.TestTrooper(n))
                    .Select(t => t.Blown ? "blown" : !t.Root.gameObject.activeSelf ? "off" : t.Alive ? t.Clip : "falls:" + t.Clip));
                IEnumerator Watch(string what, SquadTroopers[] whom, float seconds, int blasts)
                {
                    float began = Time.realtimeSinceStartup;
                    string before = "";
                    while (Time.realtimeSinceStartup < began + seconds)
                    {
                        string now = string.Join(" | ", whom.Select(State));
                        if (now != before) Note($"{tag} {what} {Time.realtimeSinceStartup - began:0.00} s: {now}; explosions {stage.Combat.TestTrooperBlasts - blasts}");
                        before = now;
                        yield return null;
                    }
                }
                stage.Look(home + Vector3.forward * 14f, 40f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.4f);
                stage.Spawn(key, 1, home + new Vector3(-6f, 0f, 31f));
                stage.Spawn(rifles, 1, home + new Vector3(6f, 0f, 31f));
                yield return Until(() => match.TestEnemySquads().Length == 2, 6f);
                var enemies = match.TestEnemySquads();
                match.TestMove(home + new Vector3(0f, 0f, -80f), new[] { id });
                int had = stage.Combat.TestTrooperBlasts;
                float left = Time.realtimeSinceStartup;
                yield return Until(() => match.TestEnemySquads().Length < 2, 30f);
                Note($"{tag} fog: {enemies.Length} enemy squads, first one out of sight after {Time.realtimeSinceStartup - left:0.0} s; {match.TestReport()}");
                yield return Watch("fog", enemies, 4f, had);
                yield return Fresh(home);
                var taken = new[] { squad };
                had = stage.Combat.TestTrooperBlasts;
                match.TestSelectIds(id);
                match.SandboxRemoveSelected();
                yield return Watch("removed", taken, 1.5f, had);
                stage.Spawn(key, 0, home);
                yield return Until(() => match.TestIds(key).Length > 0, 6f);
                yield return new WaitForSecondsRealtime(1.2f);
                var killed = new[] { match.TestSquad(match.TestIds(key)[0]) };
                had = stage.Combat.TestTrooperBlasts;
                match.SandboxKill(match.TestIds(key));
                yield return Watch("killed", killed, 1.5f, had);
                yield return Fresh(home);
            }

            // ----- Back to life beside the Command Core -----
            if (WantedPart("pulih"))
            {
                var all = new List<(string Key, int Team, Vector3 Position, bool Visible)>();
                match.TestUnits(all);
                var core = all.Where(u => u.Key.StartsWith("inti_komando") && u.Team == 0).Select(u => u.Position).FirstOrDefault();
                var near = core + (home - core).normalized * 24f;
                yield return Fresh(near);
                match.TestKillTrooper(id, 4);
                match.TestKillTrooper(id, 5);
                yield return new WaitForSecondsRealtime(2.5f);
                Note($"{tag} by the core with two fewer: {match.TestSquadInfo()}");
                float began = Time.realtimeSinceStartup;
                yield return Until(() => Alive() == 6, 70f);
                yield return new WaitForSecondsRealtime(1f);
                Note($"{tag} complete again after {Time.realtimeSinceStartup - began:0} s: {match.TestSquadInfo()}");
                yield return Shot("pulih", Middle(squad), 4.4f, 26f, 200f, .9f);
                var whole = squad.TestTrooper(5);
                Note($"{tag} pieces back at full size {whole.Parts.All(p => p == null || p.localScale == Vector3.one && p.gameObject.activeSelf)}, blown {whole.Blown}");
                yield return Fresh(home);
            }

            // ----- Out of the Barracks -----
            if (request.map.Split(',').Contains("barak"))
            {
                foreach (int old in match.TestIds(key)) match.SandboxKill(old);
                yield return new WaitForSecondsRealtime(.6f);
                stage.Look(home, 40f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.4f);
                stage.Spawn("pabrik_robot_f2", 0, home);
                yield return Until(() => match.TestIds("pabrik_robot_f2").Length > 0, 8f);
                yield return new WaitForSecondsRealtime(1.5f);
                int barracks = match.TestIds("pabrik_robot_f2")[0];
                var front = match.TestModel(barracks);
                Note($"{tag} queued {match.TestProduceKey(barracks, key)}");
                yield return Until(() => match.TestIds(key).Any(n => match.TestBuild(n) > .97f), 60f);
                id = match.TestIds(key).First(n => match.TestBuild(n) > .97f);
                squad = match.TestSquad(id);
                var film = new Film(this, view, tag + "-barak");
                var gate = front.position + front.forward * 8f;
                float seen = Time.realtimeSinceStartup, next = 0f;
                Aim(gate, 6.5f, 24f, front.eulerAngles.y + 200f, .6f);
                while (Time.realtimeSinceStartup < seen + 9f)
                {
                    if (Time.realtimeSinceStartup - seen >= next && match.TestBuild(id) >= 1f)
                    {
                        next = Time.realtimeSinceStartup - seen + .5f;
                        var at = squad.TestPositions().Where(p => !float.IsNaN(p.x)).ToArray();
                        float close = at.SelectMany((p, i) => at.Skip(i + 1).Select(q => Vector2.Distance(new Vector2(p.x, p.z), new Vector2(q.x, q.z)))).Min();
                        Note($"{tag} {next - .5f:0.0} s: " + string.Join(" ", at.Select(p => { var l = front.InverseTransformPoint(p); return $"({l.x:0.0},{l.z:0.0})"; })) + $" nearest {close:0.00} m; {squad.Describe()}");
                    }
                    yield return null;
                }
                yield return film.Cut();
            }

            // ----- What a dozen squads cost to draw: the Faction I rifles beside the new squad -----
            if (request.map.Split(',').Contains("beban"))
            {
                match.TestSelectIds(match.TestIds(key));
                match.SandboxRemoveSelected();
                stage.Look(home, 40f, 55f, 0f);
                yield return FrameCost($"{tag} no squads");
                foreach (string kind in new[] { rifles, key, rifles, key })
                {
                    for (int n = 0; n < 12; n++)
                    {
                        stage.Spawn(kind, 0, home + new Vector3(-24f + 16f * (n % 4), 0f, -12f + 12f * (n / 4)));
                        yield return new WaitForSecondsRealtime(.1f);
                    }
                    yield return Until(() => match.TestIds(kind).Length >= 12, 10f);
                    var ids = match.TestIds(kind);
                    int men = ids.Sum(n => match.TestSquad(n).TestCount);
                    int points = ids.Sum(n => match.TestSquad(n).GetComponentsInChildren<SkinnedMeshRenderer>().Sum(r => r.sharedMesh.vertexCount));
                    yield return new WaitForSecondsRealtime(2f);
                    yield return Capture(view, $"{tag}-beban-{kind}.png");
                    yield return FrameCost($"{tag} {ids.Length} x {kind}, {men} men, {points} vertices, standing");
                    foreach (int n in ids) match.TestMove(home + new Vector3(0f, 0f, 60f), new[] { n });
                    yield return FrameCost($"{tag} {ids.Length} x {kind} walking");
                    match.TestSelectIds(match.TestIds(kind));
                    match.SandboxRemoveSelected();
                    yield return Until(() => match.TestIds(kind).Length == 0, 5f);
                }
                yield return Fresh(home);
            }

            // ----- The film: poses first, then a fight seen close and from the player's height -----
            if (WantedPart("film"))
            {
                float yaw = squad.TestTrooper(0).Root.eulerAngles.y;
                var film = new Film(this, view, tag + "-film-1");
                yield return Glide(7f, () => Middle(squad), (4.6f, 22f, yaw + 165f), (2.7f, 10f, yaw + 215f), .95f);
                yield return Glide(4f, () => squad.TestPositions()[0], (1.7f, 8f, yaw + 215f), (1.5f, 8f, yaw + 180f), 1.2f);
                match.TestMove(home + new Vector3(8f, 0f, 30f), new[] { id });
                yield return Glide(4f, () => Middle(squad), (4.6f, 14f, yaw + 100f), (4.2f, 12f, 100f), .95f);
                yield return Glide(4.5f, () => Middle(squad), (4.2f, 12f, 100f), (6.5f, 30f, 200f), .95f);
                yield return film.Cut();
                yield return Fresh(home);
                yaw = 90f;
                stage.Look(home, 40f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.4f);
                stage.Spawn(key, 0, home + new Vector3(-5f, 0f, 12f));
                stage.Spawn(key, 0, home + new Vector3(-5f, 0f, -12f));
                yield return new WaitForSecondsRealtime(.8f);
                stage.Spawn(rifles, 1, home + new Vector3(18f, 0f, 1f));
                film = new Film(this, view, tag + "-film-2");
                yield return Glide(4.5f, () => squad != null ? Middle(squad) : home, (5.5f, 18f, 310f), (4.2f, 14f, 265f), .95f);
                stage.Look(home, 40f, 55f, 0f);   // the second wave appears between two shots: a squad and a tank
                stage.Spawn(rifles, 1, home + new Vector3(20f, 0f, -9f));
                stage.Spawn("medium_tank", 1, home + new Vector3(24f, 0f, 7f));
                yield return Glide(5f, () => squad != null ? Middle(squad) : home, (5.6f, 20f, 50f), (4.8f, 16f, 105f), .95f);
                yield return Glide(14f, () => home + new Vector3(7f, 0f, 0f), (14f, 50f, 0f), (18f, 55f, 0f), 0f);
                yield return film.Cut();
            }
        }
    }
}
#endif
