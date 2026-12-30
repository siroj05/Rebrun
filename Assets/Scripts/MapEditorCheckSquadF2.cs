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
    /// Stage "bazookaf2": the same for the Anti-Armour Squad F2 (blender-assets/regu-bazooka-f2), and its four-tube launcher.
    /// Stage "elitf2": the same for the Elite Squad F2 (blender-assets/regu-elit-f2), whose troopers are 2.6 m tall (grown: cameras further off).
    /// map: parts by name, comma separated: model, pose, tembak, roket (launcher), kena, mati, kabut, pulih, film; barak (out of the Barracks) and beban (frame cost) only when named.
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        // Box (min, max) of every piece in every frame, read from the rig in the soldier's .blend (cek/benar_game.py), not from the clip file.
        [Serializable] private sealed class RigClip { public string name; public int frames; public float fps; public float[] box; }
        [Serializable] private sealed class RigBoxes { public string[] pieces; public RigClip[] clips; }

        private IEnumerator SquadF2Run(RtsInterface ui, string key, string tag, string rigFile, float grown = 1f)
        {
            const string rifles = "robot_infanteri";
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
                Pose(view, stage.World.SurfaceHeight, at, scale * grown, pitch, yaw);
                view.transform.position += Vector3.up * (up * grown);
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
            // The trooper the squad is about: the first one with a launcher, or simply the first.
            int star = Mathf.Max(0, Enumerable.Range(0, squad.TestCount).FirstOrDefault(n => squad.TestMagazine(n).Loaded >= 0));
            bool launcher = squad.TestMagazine(star).Loaded >= 0;
            int last = squad.TestCount - 1;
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
                if (launcher)
                {
                    var own = squad.TestTrooper(star).Root.GetComponentInChildren<SkinnedMeshRenderer>();
                    Note($"{tag} launcher trooper {star}: {own.sharedMesh.triangles.Length / 3} triangles, {own.bones.Length} bones, {own.sharedMesh.bounds.size.x:0.00} x {own.sharedMesh.bounds.size.y:0.00} x {own.sharedMesh.bounds.size.z:0.00} m, pbr {own.sharedMaterial.GetFloat("_Pbr")}, textures "
                        + string.Join(", ", new[] { "_BaseMap", "_Mask" }.Select(n => (Texture2D)own.sharedMaterial.GetTexture(n)).Select(t => $"{t.name} {t.width} {t.format} streamed {t.streamingMipmaps}")));
                }
                Note($"{tag} called {match.SandboxCatalog().First(entry => entry.Key == key)}; {match.TestSquadInfo()}");
                float yaw = squad.TestTrooper(0).Root.eulerAngles.y;
                yield return Shot("model-regu", Middle(squad), 4.2f, 24f, yaw + 200f, .9f);
                float close = launcher ? 2f : 1.5f;
                yield return Shot("model-dekat", squad.TestPositions()[star], close, 10f, yaw + 205f, 1.15f);
                yield return Shot("model-belakang", squad.TestPositions()[star], close, 16f, yaw + 335f, 1.15f);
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
                ui.TestHudCard(match.SandboxCatalog().First(entry => entry.Key == key).Id);
                yield return new WaitForSecondsRealtime(.5f);
                yield return ScreenShot($"{tag}-kartu.png", true);
                ui.TestHudCard(null);
                match.TestSelectIds();
                stage.World.Suspended = true;
                yield return Fresh(home);
            }

            // ----- Drawn pieces against the rig: every clip that plays while they stand, walk, aim, fire, and fire on the move -----
            if (WantedPart("pose"))
            {
                var rig = JsonUtility.FromJson<RigBoxes>(File.ReadAllText(Path.Combine(Folder, rigFile)));
                var shape = squad.TestTrooper(star).Parts.Where(p => p != null && p.GetComponent<MeshFilter>() != null)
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
                        do turn = (turn + 1) % squad.TestCount; while (squad.TestMagazine(turn).Loaded >= 0 != launcher);
                        var t = squad.TestTrooper(turn);
                        var box = squad.TestMagazine(turn);
                        var clip = rig.clips.First(c => c.name == t.Clip);
                        bool loops = t.Clip is not ("aim" or "reload") && !(launcher && t.Clip == "fire");
                        float length = (clip.frames - 1) / clip.fps, frame = (loops ? Mathf.Repeat(t.Time, length) : Mathf.Min(t.Time, length)) * clip.fps;
                        // A turning piece's box does not grow in a straight line between two frames (up to 12 mm off halfway): only next to a frame.
                        // At 0 a shot has just started the clip again, after this picture's pose was set.
                        if (t.Alive && !t.Mixed && t.Time > 0f && Mathf.Abs(frame - Mathf.Round(frame)) < .07f)
                        {
                            int a = Mathf.Clamp((int)frame, 0, clip.frames - 1), b = Mathf.Min(a + 1, clip.frames - 1);
                            worst.TryGetValue(t.Clip, out var so);
                            so.Samples++;
                            for (int p = 0; p < rig.pieces.Length; p++)
                            {
                                var part = t.Parts.First(q => q != null && q.name == rig.pieces[p]);
                                // Rockets already fired are in the housing, which only the reload clip shows; fresh ones only stand in the tubes.
                                bool rocket = part.name.StartsWith("roket_"), fired = rocket && part.name[6] - '0' <= 4 - box.Loaded;
                                if (launcher && (rocket && fired != (t.Clip == "reload") || part.name == "magasin" && t.Clip != "reload" && box.Reload > 0f)) continue;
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
                            if (!q.Alive || q.Mixed || q.Clip is not ("walk" or "run" or "walk_fire") || squad.TestMagazine(i).Loaded >= 0 != launcher) continue;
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
                yield return Compare(launcher ? 17f : 9f);
                match.TestMove(Middle(squad) + new Vector3(0f, 0f, 10f), new[] { id });
                yield return Compare(4f);
                match.TestMove(home, new[] { id });
                yield return Compare(6.5f);   // back in place and firing again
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
                yield return Until(() => squad.TestTrooper(star).Clip is "fire" or "aim", 12f);
                yield return new WaitForSecondsRealtime(1f);
                var film = new Film(this, view, tag + "-tembak");
                yield return Glide(5f, () => Middle(squad), (4.4f, 14f, 310f), (3.2f, 12f, 250f), .9f);
                yield return Glide(4f, () => squad.TestPositions()[star], (launcher ? 2.4f : 1.7f, 10f, 320f), (launcher ? 2.4f : 1.7f, 10f, 5f), 1.2f);
                match.TestMove(Middle(squad) + new Vector3(0f, 0f, 16f), new[] { id });
                yield return Glide(4.5f, () => Middle(squad), (4.4f, 14f, 300f), (4.4f, 14f, 240f), .9f);
                yield return film.Cut();
                match.SandboxClear(1);
                yield return Fresh(home);
            }

            // ----- Four rockets two seconds apart, five seconds to load the next four (launchers only) -----
            if (launcher && WantedPart("roket")) yield return Rockets();
            IEnumerator Rockets()
            {
                var rockets = new List<(int Slot, int Tube, int Frame)>();
                var fresh = new Queue<(int Slot, int Tube, int At)>();
                float muzzleOff = 0f, ventOff = 0f, wrong = 0f;
                int checks = 0, muzzles = 0;
                bool rocketLast = false;   // TestMuzzle holds the last round of the frame, and that can be a rifle's
                var turns = new Dictionary<int, List<string>>();
                match.TestCombatEvent = p =>
                {
                    if (p[2] != "v2_muzzle") return;
                    rocketLast = p.Length >= 17 && p[16].Length == 2 && p[16][0] == 'T' && int.Parse(p[10]) == id;
                    if (!rocketLast) return;
                    rockets.Add((int.Parse(p[15]), p[16][1] - '0', int.Parse(p[11])));
                    fresh.Enqueue((int.Parse(p[15]), p[16][1] - '0', Time.frameCount));
                };
                // Runs after the shot was drawn and before the next pose: the muzzle must be the mouth of that very tube, and the tubes show what is left.
                void Watch()
                {
                    while (fresh.Count > 0)
                    {
                        var (slot, tube, at) = fresh.Dequeue();
                        var box = squad.TestMagazine(slot);
                        if (fresh.Count == 0 && rocketLast && at == Time.frameCount)   // a frame later the launcher has kicked back
                        {
                            muzzleOff = Mathf.Max(muzzleOff, Vector3.Distance(match.TestMuzzle.Drawn, box.Tubes[tube - 1].position));
                            muzzles++;
                        }
                        if (squad.Vent != null) ventOff = Mathf.Max(ventOff, Vector3.Distance(squad.Vent.position, box.Vent.position));
                    }
                    for (int slot = 0; slot < squad.TestCount; slot++)
                    {
                        var box = squad.TestMagazine(slot);
                        var t = squad.TestTrooper(slot);
                        if (box.Loaded < 0 || !t.Alive) continue;
                        if (!turns.TryGetValue(slot, out var list)) turns[slot] = list = new List<string>();
                        string now = t.Clip + (box.Reload > 0f ? "*" : "");
                        if (list.Count == 0 || !list[^1].StartsWith(now + "@")) list.Add($"{now}@{box.Clock:0.0}");
                        if (box.Reload > 0f) continue;
                        int seen = 0;
                        for (int n = 0; n < box.Tubes.Length; n++)
                            if (Vector3.Distance(t.Parts.First(q => q.name == "roket_" + (n + 1)).position, box.Tubes[n].position) < .5f) seen++;
                        checks++;
                        // The count changes at the shot, the tubes with the pose at the end of that frame.
                        if (seen != box.Loaded) wrong += Time.deltaTime;
                    }
                }
                IEnumerator Follow(float seconds, Func<Vector3> at, (float Scale, float Pitch, float Yaw) from, (float Scale, float Pitch, float Yaw) to, float up)
                {
                    var glide = Glide(seconds, at, from, to, up);
                    while (glide.MoveNext()) { Watch(); yield return glide.Current; }
                }
                IEnumerator Fired(int slot, int tube)
                {
                    int had = rockets.Count;
                    for (float end = Time.realtimeSinceStartup + 14f; Time.realtimeSinceStartup < end && !rockets.Skip(had).Any(r => r.Slot == slot && (tube == 0 || r.Tube == tube));) { Watch(); yield return null; }
                }
                stage.Look(home, 40f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.4f);
                Vector3 mark = home + new Vector3(24f, 0f, 0f);   // far enough for a camera between them
                stage.Spawn("pabrik_kendaraan", 1, mark);
                yield return Fired(star, 1);
                float heading = squad.TestTrooper(star).Root.eulerAngles.y;
                Vector3 Star() => squad.TestPositions()[star];
                // One moment per rocket, from another side each time.
                yield return new WaitForSecondsRealtime(.05f);
                yield return Shot("roket-samping", Star(), 3f, 8f, heading + 90f, 1.4f);
                yield return Shot("roket-serong", Star(), 3f, 16f, heading + 215f, 1.4f);
                yield return Fired(star, 2);
                yield return new WaitForSecondsRealtime(.12f);
                yield return Shot("roket-belakang", Star(), 3.2f, 14f, heading + 35f, 1.4f);
                yield return Shot("roket-rts", Middle(squad), 16f, 55f, 0f, 0f);
                yield return Fired(star, 4);
                yield return new WaitForSecondsRealtime(.7f);
                yield return Shot("roket-kosong", Star(), 1.6f, 6f, heading + 200f, 1.7f);
                for (float end = Time.realtimeSinceStartup + 4f; Time.realtimeSinceStartup < end && squad.TestMagazine(star).Reload < 2.1f;) { Watch(); yield return null; }
                yield return Shot("roket-isi", Star(), 2f, 12f, heading + 230f, 1.5f);
                var film = new Film(this, view, tag + "-roket");
                yield return Follow(11.5f, Star, (3.1f, 9f, heading + 240f), (2.6f, 9f, heading + 205f), 1.35f);
                yield return Follow(11.5f, Star, (4f, 14f, heading + 60f), (3.6f, 16f, heading + 25f), 1.35f);
                yield return Follow(9f, () => home + new Vector3(11f, 0f, 0f), (17f, 52f, 0f), (19f, 55f, 0f), 0f);
                yield return film.Cut();
                foreach (var group in rockets.GroupBy(r => r.Slot).OrderBy(g => g.Key))
                    Note($"{tag} trooper {group.Key} fired " + string.Join(" ", group.Select(r => $"{(r.Frame - rockets[0].Frame) / 30f:0.0}({r.Tube})")));
                foreach (var pair in turns) Note($"{tag} trooper {pair.Key} clips " + string.Join(" ", pair.Value.Take(40)));
                Note($"{tag} rockets {rockets.Count}, muzzle at most {muzzleOff * 1000f:0.0} mm from the mouth of its tube ({muzzles} checked), fire {ventOff * 1000f:0.0} mm from the rear nozzle, tubes show the wrong number for {wrong:0.00} s in {checks} checks; {string.Join(" ", new[] { stage.Combat.TestBazookaFx() })}");
                if (rockets.Count < 8 || muzzles < 4 || muzzleOff > .02f || ventOff > .02f || wrong > .5f) Note($"ERROR {tag} launcher does not follow Recoil");

                // Away in the middle of a reload: the tubes fill while they run, and the hands finish the work where they stop.
                match.SandboxClear(1);   // a whole target again: the first one does not last this long
                yield return new WaitForSecondsRealtime(.6f);
                stage.Look(home, 40f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.4f);
                stage.Spawn("pabrik_kendaraan", 1, mark);
                yield return Fired(star, 4);
                yield return new WaitForSecondsRealtime(1.2f);
                match.TestMove(home + new Vector3(-12f, 0f, 6f), new[] { id });
                turns.Clear();
                yield return Follow(1.4f, Star, (3.4f, 12f, 200f), (3.4f, 12f, 200f), 1.4f);
                var box2 = squad.TestMagazine(star);
                Note($"{tag} running {box2.Reload:0.0} s into the reload, clip {squad.TestTrooper(star).Clip}");
                yield return Shot("roket-lari", Star(), 2.2f, 14f, squad.TestTrooper(star).Root.eulerAngles.y + 215f, 1.4f);
                yield return Follow(7f, Star, (3.4f, 12f, 200f), (3.4f, 12f, 240f), 1.4f);
                Note($"{tag} after the run: {string.Join(" ", turns.TryGetValue(star, out var after) ? after : new List<string>())}; loaded {squad.TestMagazine(star).Loaded}");

                // Two rockets, then no target left: the launcher is filled up again.
                yield return Fresh(home);
                stage.Look(home, 40f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.4f);
                stage.Spawn("pabrik_kendaraan", 1, mark);
                yield return Fired(star, 2);
                match.SandboxClear(1);
                turns.Clear();
                yield return Follow(5.2f, Star, (3f, 12f, heading + 230f), (3f, 12f, heading + 230f), 1.4f);
                yield return Shot("roket-tambah", Star(), 2f, 12f, heading + 230f, 1.5f);
                yield return Follow(6f, Star, (3f, 12f, heading + 230f), (3f, 12f, heading + 230f), 1.4f);
                Note($"{tag} topped up: {string.Join(" ", turns.TryGetValue(star, out var filled) ? filled : new List<string>())}; loaded {squad.TestMagazine(star).Loaded}");
                if (squad.TestMagazine(star).Loaded != 4) Note($"ERROR {tag} launcher not filled up");
                match.TestCombatEvent = null;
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
                for (int slot = last; slot >= last - 1; slot--)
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
                for (int slot = last - 2; slot >= 1; slot--) match.TestKillTrooper(id, slot);
                yield return Glide(4f, () => middle, (7f, 38f, 0f), (4f, 24f, 20f), .5f);
                yield return Shot("mati-sisa", middle, 3f, 24f, 20f, .4f, false);
                Note($"{tag} exploded {stage.Combat.TestTrooperBlasts - had}, scars {match.TestScarCount()}; {match.TestSquadInfo()}");
                yield return Glide(9f, () => middle, (4f, 24f, 20f), (6f, 32f, 40f), .5f);
                yield return Shot("mati-bersih", middle, 7f, 38f, 0f, .4f, false);
                yield return film.Cut();
                yield return Fresh(home);
                var doomed = squad;
                Aim(home, 8f, 40f, 0f, .5f);
                yield return new WaitForSecondsRealtime(1f);
                film = new Film(this, view, tag + "-habis");
                yield return new WaitForSecondsRealtime(.5f);
                match.SandboxKill(id);   // the whole unit at once: six explosions in a row, no blast of a vehicle on top
                yield return new WaitForSecondsRealtime(3f);
                yield return film.Cut();
                Note($"{tag} whole squad: squads left {match.TestIds(key).Length}, its pieces still there {doomed != null}");
                yield return new WaitForSecondsRealtime(14f);
                Note($"{tag} 15 s later: its object is gone {doomed == null}");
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
                match.TestKillTrooper(id, last - 1);
                match.TestKillTrooper(id, last);
                yield return new WaitForSecondsRealtime(2.5f);
                Note($"{tag} by the core with two fewer: {match.TestSquadInfo()}");
                float began = Time.realtimeSinceStartup;
                yield return Until(() => Alive() == squad.TestCount, 70f);
                yield return new WaitForSecondsRealtime(1f);
                Note($"{tag} complete again after {Time.realtimeSinceStartup - began:0} s: {match.TestSquadInfo()}");
                yield return Shot("pulih", Middle(squad), 4.4f, 26f, 200f, .9f);
                var whole = squad.TestTrooper(last);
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
                yield return Glide(4f, () => squad.TestPositions()[star], (launcher ? 2.3f : 1.7f, 8f, yaw + 215f), (launcher ? 2.1f : 1.5f, 8f, yaw + 180f), 1.2f);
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
