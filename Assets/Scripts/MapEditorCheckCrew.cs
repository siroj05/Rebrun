#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Stage "mgf2": the Machine Gun Team F2 (blender-assets/regu-senapan-mesin-f2, WeaponCrew.cs): three men with one gun.
    /// map: parts by name, comma separated: model, pose (against the rig of the Blender demo), belok, tembak, putar, gugur, tanjakan, film.
    /// The parts every squad has (kena, kabut, pulih, barak, beban) run with stage "mgregu" (MapEditorCheckSquadF2.cs).
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        // Boxes of every piece in the Blender demo, in the squad's frame (cek/benar_game.py of the asset): one row a frame of `at`.
        [Serializable] private sealed class CrewRigClip { public string name; public float[] at, box; }
        [Serializable] private sealed class CrewRig { public string[] pieces; public CrewRigClip[] clips; }

        private IEnumerator CrewF2Run(RtsInterface ui)
        {
            const string key = "robot_mg_f2", tag = "mg-f2", rifles = "robot_infanteri", wall = "pabrik_kendaraan";
            BuildingScene scene = null;
            yield return OpenBuilding(ui, key, tag, opened => scene = opened);
            if (scene == null) yield break;
            var (match, stage, view) = (scene.Match, scene.Stage, scene.View);
            int id = scene.Id;
            var squad = match.TestSquad(id);
            Vector3 home = scene.Home;

            Vector3 Gun() => squad != null && squad.TestCrew().Known ? squad.TestCrew().Ground : home;
            Vector3 Middle() => Gun() - (squad != null ? squad.TestCrew().Turn * new Vector3(-.5f, 0f, 1.1f) : Vector3.zero);
            float Heading() => squad.TestCrew().Turn.eulerAngles.y;
            void Aim(Vector3 at, float scale, float pitch, float yaw, float up = 1.1f)
            {
                Pose(view, stage.World.SurfaceHeight, at, scale, pitch, yaw);
                view.transform.position += Vector3.up * up;
            }
            // In Shot yaw counts from the squad's heading (180 = seen from the front), in Follow from north.
            IEnumerator Shot(string name, float scale, float pitch, float yaw, float up = 1.1f, bool still = true, Vector3? at = null)
            {
                if (still) match.SetPaused(true);
                Aim(at ?? Middle(), scale, pitch, Heading() + yaw, up);
                yield return new WaitForSecondsRealtime(.25f);
                yield return Capture(view, $"{tag}-{name}.png");
                if (still) scene.Resume();
            }
            IEnumerator Until(Func<bool> done, float limit)
            {
                for (float end = Time.realtimeSinceStartup + limit; !done() && Time.realtimeSinceStartup < end;) yield return null;
            }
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
                id = match.TestIds(key)[0];
                squad = match.TestSquad(id);
                yield return Until(() => squad.TestCrew().Known, 3f);
                for (int frame = 0; frame < 3; frame++) yield return null;   // drawn once
            }
            IEnumerator Enemy(string kind, Vector3 at)
            {
                stage.Look(home, 44f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.4f);
                stage.Spawn(kind, 1, at);
                yield return new WaitForSecondsRealtime(.3f);
            }
            float Raised() => squad.TestCrew().Raised;
            int Alive() => squad.TestPositions().Count(p => !float.IsNaN(p.x));

            // What every frame is checked for while something happens: feet that stand must not slide, palms stay on their grips, and no
            // piece may jump from one frame to the next.
            var soles = new Dictionary<Transform, (Vector3[] Points, Matrix4x4 Was)>();
            var speeds = new Dictionary<Transform, (Vector3 At, Vector3 Speed, Quaternion Turn)>();
            float slide = 0f, slideTime = 0f, worstStep = 0f, hands = 0f, off = 0f, jerk = 0f, drawnAt = 0f, posed = 0f;
            string jerkAt = "", stepAt = "", doing = "";
            // Every frame of it goes into a table as well (mg-f2-gerak.csv).
            using var table = new StreamWriter(Path.Combine(Folder, tag + "-gerak.csv"), false);
            void Reset(string what = "")
            {
                doing = what;
                soles.Clear(); speeds.Clear();
                (slide, slideTime, worstStep, hands, off, jerk, drawnAt, jerkAt, stepAt) = (0f, 0f, 0f, 0f, 0f, 0f, 0f, "", "");
                squad.TestReach();
            }
            void Watch()
            {
                float dt = squad.TestClock - posed;   // between the last two poses
                posed = squad.TestClock;
                if (dt <= 0f) return;
                var (palm, foot) = squad.TestReach();
                (hands, off) = (Mathf.Max(hands, palm), Mathf.Max(off, foot));
                var row = new System.Text.StringBuilder(FormattableString.Invariant($"{doing},{Time.time:0.000},{dt * 1000f:0.0},{palm * 1000f:0},{squad.TestLine()}"));
                string At(int man, Transform part) => $"man {man} {part.name} at {squad.TestCrewClip().Clip} {squad.TestCrewClip().Frame:0}, {doing} {Time.time:0.00} s, frame of {dt * 1000f:0} ms";
                for (int i = 0; i < squad.TestCount; i++)
                {
                    var t = squad.TestTrooper(i);
                    if (!t.Alive || !t.Root.gameObject.activeSelf) continue;
                    foreach (int p in new[] { 14, 17 })
                    {
                        var part = t.Parts[p];
                        if (!soles.TryGetValue(part, out var s))
                        {
                            var all = part.GetComponent<MeshFilter>().sharedMesh.vertices;   // the packed pose stands on flat boots
                            float low = all.Min(v => v.y);
                            s = (all.Where(v => v.y < low + .012f).ToArray(), default);
                        }
                        Vector3 sole = Vector3.up * 999f, touch = Vector3.zero;
                        foreach (var v in s.Points) { var w = part.TransformPoint(v); if (w.y < sole.y) (sole, touch) = (w, v); }
                        bool down = sole.y - (SquadTroopers.TestLevel ?? stage.World.SurfaceHeight(sole)) < .006f;
                        float far = 0f;
                        if (down && s.Was != default && dt < .05f)
                        {
                            var slid = sole - s.Was.MultiplyPoint3x4(touch);
                            far = new Vector2(slid.x, slid.z).magnitude;
                            slide += far;
                            slideTime += dt;
                            if (far > worstStep) (worstStep, stepAt) = (far, At(i, part));
                        }
                        row.Append(down ? $",{far * 1000f:0}" : ",");
                        soles[part] = (s.Points, down ? part.localToWorldMatrix : default);
                    }
                    // Hips, chest, head and hands: a sudden change of speed is a jump. In metres, against where even motion would put them.
                    if (dt is < .004f or > .05f) { speeds.Clear(); continue; }
                    foreach (int p in new[] { 0, 1, 2, 6, 11 })
                    {
                        var part = t.Parts[p];
                        Vector3 at = part.position;
                        if (speeds.TryGetValue(part, out var was))
                        {
                            Vector3 speed = (at - was.At) / dt;
                            float jump = was.Speed.x < 1e8f ? ((speed - was.Speed) * dt).magnitude : 0f;
                            if (jump > jerk) (jerk, jerkAt) = (jump, At(i, part));
                            speeds[part] = (at, speed, part.rotation);
                        }
                        else speeds[part] = (at, Vector3.one * 1e9f, part.rotation);
                    }
                }
                table.WriteLine(row);
                drawnAt += dt;
            }
            void Tell(string what) =>
                Note($"{tag} {what}: standing feet slide {(slideTime > 0f ? slide / slideTime * 100f : 0f):0.0} cm/s, at most {worstStep * 1000f:0} mm in a frame ({stepAt}); palms {hands * 1000f:0} mm "
                    + $"from the grips; feet {off * 1000f:0} mm from the clip; largest jump {jerk * 1000f:0} mm ({jerkAt})");
            IEnumerator Follow(float seconds, (float Scale, float Pitch, float Yaw) from, (float Scale, float Pitch, float Yaw) to, float up = 1.1f, Func<bool> done = null)
            {
                Vector3 centre = Middle();
                for (float t = 0f; t < seconds && !(done?.Invoke() ?? false); t += Time.deltaTime)
                {
                    centre = Vector3.Lerp(centre, Middle(), 1f - Mathf.Exp(-5f * Time.deltaTime));
                    float s = Mathf.SmoothStep(0f, 1f, t / seconds);
                    Aim(centre, from.Scale * Mathf.Pow(to.Scale / from.Scale, s), Mathf.Lerp(from.Pitch, to.Pitch, s), Mathf.Lerp(from.Yaw, to.Yaw, s), up);
                    yield return null;
                    if (squad != null && squad.TestCrew().Known && Alive() > 0) Watch();
                }
            }

            // ----- Model, textures, name, size on the screen -----
            if (WantedPart("model"))
            {
                yield return Until(() => Raised() >= 2.8f, 8f);
                yield return new WaitForSecondsRealtime(.6f);
                var skins = squad.GetComponentsInChildren<SkinnedMeshRenderer>();
                foreach (var skin in skins)
                    Note($"{tag} skin {skin.transform.parent.name}/{skin.name}: {skin.sharedMesh.triangles.Length / 3} triangles, {skin.bones.Length} bones, textures "
                        + string.Join(", ", new[] { "_BaseMap", "_Mask" }.Select(n => (Texture2D)skin.sharedMaterial.GetTexture(n)).Select(t => $"{t.name} {t.width} {t.format} streamed {t.streamingMipmaps}")));
                var entry = match.SandboxCatalog().First(e => e.Key == key);
                Note($"{tag} called {entry}; range {match.TestRange(id)}; {match.TestSquadInfo()}");
                yield return Shot("model-depan", 3.6f, 20f, 215f, .9f);
                yield return Shot("model-samping", 3.4f, 8f, 270f, .9f);
                yield return Shot("model-belakang", 3.4f, 24f, 30f, .9f);
                yield return Shot("model-rts", 14f, 55f, 0f);
                match.TestSelectIds(id);
                match.TestFocus(home);
                foreach (float scale in new[] { 26f, 60f, 130f })
                {
                    stage.World.TestScale(scale);
                    yield return new WaitForSecondsRealtime(.7f);
                    yield return ScreenShot($"{tag}-hud{scale:0}.png", true);
                }
                ui.TestHudCard(entry.Id);
                yield return new WaitForSecondsRealtime(.5f);
                yield return ScreenShot($"{tag}-kartu.png", true);
                ui.TestHudCard(null);
                match.TestSelectIds();
                stage.World.Suspended = true;
            }

            // ----- Drawn pieces against the rig in the .blend: standing, walking, setting up, ready -----
            if (WantedPart("pose"))
            {
                yield return Fresh(home);
                SquadTroopers.TestLevel = stage.World.SurfaceHeight(home);
                var rig = JsonUtility.FromJson<CrewRig>(File.ReadAllText(Path.Combine(Folder, "mg-f2-demo.json")));
                var shapes = new Dictionary<Mesh, Vector3[]>();
                var worst = new Dictionary<string, (int Samples, float Far, string Where)>();
                string[] men = squad.TestTrooper(0).Parts.Select(p => p != null ? p.name : "").ToArray();
                Transform Find(string piece)
                {
                    if (piece[0] is >= '0' and <= '2')
                    {
                        int man = piece[0] - '0';
                        string role = squad.TestCrew().Roles;   // slots of front man, gunner, third man
                        int part = Array.IndexOf(men, piece[2..]);
                        return part < 0 || role[man] == '-' ? null : squad.TestTrooper(role[man] - '0').Parts[part];
                    }
                    string name = piece[2..].Replace("laras_cadangan", "mg_cadangan").Replace("sabuk_", "mg_mata_");
                    return squad.TestCrew().Gun.FirstOrDefault(p => p.name == name);
                }
                var hidden = new HashSet<string>();
                void Compare()
                {
                    var (clip, frame, mixed) = squad.TestCrewClip();
                    if (mixed) return;
                    var want = rig.clips.First(c => c.name == clip);
                    int f = 0;
                    for (int i = 1; i < want.at.Length; i++) if (Mathf.Abs(want.at[i] - frame) < Mathf.Abs(want.at[f] - frame)) f = i;
                    if (Mathf.Abs(want.at[f] - frame) > .08f) return;
                    // While feet still stand where they stood before a stop or a turn, hips and legs give way to them; and the third man
                    // closes up in turns. Neither is in the demo.
                    float strayed = squad.TestReach().Feet;
                    if (strayed > (clip == "jalan" ? .05f : .004f) || squad.TestCrew().Tuck > 0f) return;
                    var crew = squad.TestCrew();
                    var back = Matrix4x4.TRS(crew.Ground, crew.Turn, Vector3.one).inverse;
                    worst.TryGetValue(clip, out var so);
                    so.Samples++;
                    for (int p = 0; p < rig.pieces.Length; p++)
                    {
                        string piece = rig.pieces[p];
                        var part = Find(piece);
                        if (part == null) { hidden.Add(piece + "?"); continue; }
                        if (part.localScale == Vector3.zero) continue;         // rifles of the carriers, links not out yet
                        if (strayed > .004f && (piece.Contains("paha") || piece.Contains("betis") || piece.Contains("kaki"))) continue;
                        var mesh = part.GetComponent<MeshFilter>().sharedMesh;
                        if (!shapes.TryGetValue(mesh, out var shape)) shapes[mesh] = shape = mesh.vertices;
                        var to = back * part.localToWorldMatrix;
                        Vector3 low = Vector3.one * 99f, high = -low;
                        foreach (var v in shape) { var w = to.MultiplyPoint3x4(v); low = Vector3.Min(low, w); high = Vector3.Max(high, w); }
                        for (int k = 0; k < 6; k++)
                        {
                            float gap = Mathf.Abs((k < 3 ? low[k] : high[k - 3]) - want.box[(f * rig.pieces.Length + p) * 6 + k]);
                            if (gap > so.Far) (so.Far, so.Where) = (gap, $"{piece} frame {f}");
                            string own = clip + (piece[0] == 's' ? piece.StartsWith("s.sabuk") ? " belt" : " gun" : " man " + piece[0]);
                            worst.TryGetValue(own, out var part2);
                            if (gap > part2.Far) worst[own] = (part2.Samples + 1, gap, $"{piece} frame {f}");
                        }
                    }
                    worst[clip] = so;
                }
                IEnumerator Run(float seconds, Func<bool> done = null)
                {
                    for (float end = Time.time + seconds; Time.time < end && !(done?.Invoke() ?? false);)
                    {
                        Aim(Middle(), 7f, 40f, 0f);
                        yield return null;
                        Watch();
                        Compare();
                    }
                }
                Reset("pasang awal");
                yield return Run(8f, () => squad.TestCrewClip().Clip == "siap" && !squad.TestCrewClip().Mixed);
                yield return Run(3.6f);
                Tell("set up where it was made");
                for (int round = 0; round < 3; round++)
                {
                    Reset("jalan " + round);
                    match.TestMove(home + new Vector3(0f, 0f, round % 2 == 0 ? 24f : 0f), new[] { id });
                    yield return Run(18f, () => squad.TestCrewClip().Clip == "siap" && drawnAt > 6f);
                    Tell($"packed up, walked 24 m, set up again ({round + 1})");
                }
                foreach (var pair in worst.OrderBy(p => p.Key))
                    Note($"{tag} {pair.Key}: {(pair.Key.Contains(' ') ? "" : pair.Value.Samples + " poses, ")}at most {pair.Value.Far * 1000f:0.0} mm from the rig ({pair.Value.Where})");
                if (hidden.Count > 0) Note($"{tag} pieces of the rig not found: {string.Join(" ", hidden)}");
                SquadTroopers.TestLevel = null;
            }

            // ----- Corners and an about-turn with the gun on their shoulders -----
            if (WantedPart("belok"))
            {
                yield return Fresh(home);
                yield return Until(() => Raised() >= 2.8f, 8f);
                match.TestMove(home + new Vector3(0f, 0f, 20f), new[] { id });
                yield return Until(() => Raised() <= 0f, 5f);
                yield return new WaitForSecondsRealtime(1f);
                var film = new Film(this, view, tag + "-belok");
                foreach (var (name, seconds, to) in new[] { ("lurus", 1.2f, new Vector3(0f, 0f, 20f)), ("siku kanan", 3.2f, new Vector3(16f, 0f, 9f)),
                    ("siku kiri", 3.2f, new Vector3(12f, 0f, 26f)), ("balik arah", 5.5f, new Vector3(12f, 0f, 2f)) })
                {
                    match.TestMove(home + to, new[] { id });
                    Reset(name);
                    yield return Follow(seconds, (4.6f, 30f, 60f), (4.6f, 30f, 60f), .9f);
                    Tell(name);
                }
                yield return film.Cut();
            }

            // ----- On the real ground: pack up, walk, set up, fire -----
            if (WantedPart("tembak"))
            {
                yield return Fresh(home);
                yield return Until(() => Raised() >= 2.8f, 8f);
                match.TestMove(home + new Vector3(0f, 0f, 14f), new[] { id });
                Reset("gotong");
                var film = new Film(this, view, tag + "-gotong");
                yield return Follow(4.5f, (4.2f, 14f, 60f), (4.2f, 14f, 115f), 1.2f);
                yield return Shot("jalan", 3.4f, 10f, 100f, 1.2f);
                yield return Follow(8f, (4.2f, 14f, 115f), (4f, 14f, 215f), 1.1f, () => Raised() >= 2.8f);
                yield return Follow(1.2f, (4f, 14f, 215f), (4f, 14f, 215f), 1.1f);
                yield return film.Cut();
                Tell("on the map: packed up, walked, set up");
                yield return Fresh(home);
                float muzzle = 0f, native = 0f;
                int rounds = 0, checkedAt = 0;
                var times = new List<float>();
                match.TestCombatEvent = p =>
                {
                    if (p[2] != "v2_muzzle" || int.Parse(p[10]) != id) return;
                    rounds++;
                    times.Add(Time.time);
                    checkedAt = Time.frameCount;
                };
                yield return Enemy(wall, home + new Vector3(2f, 0f, 27f));
                yield return Until(() => Raised() >= 2.8f && rounds > 0, 14f);
                Reset("tembak");
                film = new Film(this, view, tag + "-tembak");
                IEnumerator Fire(float seconds, (float, float, float) from, (float, float, float) to, float up)
                {
                    var glide = Follow(seconds, from, to, up);
                    while (glide.MoveNext())
                    {
                        if (checkedAt == Time.frameCount && match.TestMuzzle.Shooter == id)
                        {
                            var gun = squad.TestCrew();
                            muzzle = Mathf.Max(muzzle, Vector3.Distance(match.TestMuzzle.Drawn, gun.Muzzle));
                            native = Mathf.Max(native, Vector3.Distance(match.TestMuzzle.Native, gun.Muzzle));
                        }
                        yield return glide.Current;
                    }
                }
                float yaw = Heading();
                yield return Fire(6f, (3.8f, 12f, yaw + 235f), (3f, 10f, yaw + 285f), 1f);
                yield return Fire(5f, (2.2f, 14f, yaw + 40f), (2f, 18f, yaw + 75f), 1.4f);
                yield return Fire(5f, (6f, 30f, yaw + 20f), (16f, 55f, 0f), .6f);
                yield return film.Cut();
                Tell("firing");
                yield return Until(() => times.Count > 0 && Time.time - times[^1] < .05f, 4f);
                yield return Shot("tembak-samping", 3.2f, 8f, 272f, 1f);
                yield return Until(() => times.Count > 0 && Time.time - times[^1] < .05f, 4f);
                yield return Shot("tembak-depan", 3f, 12f, 200f, 1f);
                yield return Until(() => times.Count > 0 && Time.time - times[^1] < .05f, 4f);
                yield return Shot("tembak-dekat", 1.5f, 24f, 60f, 1.5f, true, Gun() - squad.TestCrew().Turn * new Vector3(-.3f, 0f, 1f));
                yield return Until(() => times.Count > 0 && Time.time - times[^1] < .05f, 4f);
                yield return Shot("tembak-rts", 16f, 55f, 0f);
                var gaps = times.Zip(times.Skip(1), (a, b) => b - a).ToArray();
                Note($"{tag} {rounds} rounds, bursts {string.Join(" ", Bursts(times))}; between rounds {gaps.Where(g => g < .3f).DefaultIfEmpty().Average() * 1000f:0} ms, pauses {gaps.Where(g => g > .3f).DefaultIfEmpty().Average():0.00} s; "
                    + $"flash {muzzle * 1000f:0} mm from the drawn muzzle, Recoil's muzzle {native * 1000f:0} mm; {match.TestReport()}");
                if (muzzle > .06f || rounds < 14) Note($"ERROR {tag} flash is not at the muzzle, or it did not fire");
                match.TestCombatEvent = null;
            }
            static IEnumerable<int> Bursts(List<float> times)
            {
                int n = 0;
                for (int i = 0; i < times.Count; i++)
                {
                    if (i > 0 && times[i] - times[i - 1] > .3f) { yield return n; n = 0; }
                    n++;
                }
                yield return n;
            }

            // ----- Targets beside and behind the squad: the men walk round the gun -----
            if (WantedPart("putar"))
            {
                yield return Fresh(home);
                yield return Until(() => Raised() >= 2.8f, 8f);
                float yaw = Heading();
                var side = Quaternion.Euler(0f, yaw + 100f, 0f) * Vector3.forward;
                yield return Enemy(wall, home + side * 25f);
                Reset("putar");
                var film = new Film(this, view, tag + "-putar");
                yield return Follow(7f, (5f, 34f, yaw + 200f), (4.4f, 24f, yaw + 230f), .9f);
                Tell("turned to a target beside it");
                match.SandboxClear(1);
                yield return film.Cut();
                Note($"{tag} heading {yaw:0} -> {Heading():0}");
                yield return Shot("putar", 3.6f, 18f, 215f, .9f);
            }

            // ----- Men fall one by one, then the gun goes up -----
            if (WantedPart("gugur"))
            {
                yield return Fresh(home);
                yield return Enemy(wall, home + new Vector3(0f, 0f, 27f));
                yield return Until(() => Raised() >= 2.8f, 9f);
                yield return new WaitForSecondsRealtime(2f);
                float yaw = Heading();
                string Roles() => squad.TestCrew().Roles;
                var film = new Film(this, view, tag + "-gugur");
                yield return Follow(1.2f, (4.2f, 16f, yaw + 225f), (4.2f, 16f, yaw + 230f), 1f);
                Reset("gugur depan");
                Note($"{tag} roles {Roles()}");
                match.TestKillTrooper(id, Roles()[0] - '0');
                yield return Follow(4.5f, (4.2f, 16f, yaw + 230f), (4f, 16f, yaw + 245f), 1f);
                Tell("front man fell");
                Note($"{tag} roles {Roles()}, alive {Alive()}");
                yield return Shot("gugur-1", 3.2f, 12f, 235f, 1f);
                Reset("gugur penembak");
                match.TestKillTrooper(id, Roles()[1] - '0');
                yield return Follow(5f, (4f, 16f, yaw + 245f), (3.6f, 14f, yaw + 270f), 1f);
                Tell("gunner fell, the last man alone");
                Note($"{tag} roles {Roles()}, alive {Alive()}, raised {Raised():0.00}");
                yield return Shot("gugur-2", 2.8f, 10f, 250f, .9f);
                match.SandboxClear(1);
                match.TestMove(home + new Vector3(10f, 0f, -6f), new[] { id });
                Reset("sendiri");
                yield return Follow(6f, (3.8f, 14f, yaw + 60f), (3.6f, 12f, yaw + 100f), 1f);
                Tell("the last man walks");
                yield return Shot("sendiri-jalan", 2.8f, 8f, 100f, 1f);
                yield return Follow(6f, (3.6f, 12f, yaw + 200f), (3.6f, 12f, yaw + 240f), 1f, () => Raised() >= 1.6f);
                yield return Shot("sendiri-siap", 2.8f, 10f, 235f, .9f);
                int had = stage.Combat.TestTrooperBlasts;
                match.TestKillTrooper(id, Roles()[1] - '0');
                Vector3 there = Gun();
                for (float t = 0f; t < 4f; t += Time.deltaTime) { Aim(there, 4f, 18f, yaw + 230f, .8f); yield return null; }
                Note($"{tag} last man fell: explosions {stage.Combat.TestTrooperBlasts - had}, squads left {match.TestIds(key).Length}");
                yield return film.Cut();

                // Carried, then hit: who drops what.
                yield return Fresh(home);
                yield return Until(() => Raised() >= 2.8f, 8f);
                match.TestMove(home + new Vector3(0f, 0f, 60f), new[] { id });
                yield return new WaitForSecondsRealtime(5f);
                film = new Film(this, view, tag + "-gugur-jalan");
                yield return Follow(.8f, (4.2f, 14f, 100f), (4.2f, 14f, 100f), 1.2f);
                Reset("gugur jalan 1");
                match.TestKillTrooper(id, Roles()[1] - '0');
                yield return Follow(4f, (4.2f, 14f, 100f), (4.2f, 14f, 110f), 1.2f);
                Tell("gunner fell while they walked");
                match.TestKillTrooper(id, Roles()[0] - '0');
                Reset("gugur jalan 2");
                yield return Follow(5f, (4.2f, 14f, 110f), (3.8f, 14f, 120f), 1.1f);
                Tell("then the front man");
                yield return film.Cut();
            }

            // ----- On a hillside -----
            if (WantedPart("tanjakan"))
            {
                Vector3 hill = home;
                float best = 99f;
                for (float x = -60f; x <= 60f; x += 4f)
                    for (float z = -60f; z <= 60f; z += 4f)
                    {
                        Vector3 at = home + new Vector3(x, 0f, z);
                        float H(float dx, float dz) => stage.World.SurfaceHeight(at + new Vector3(dx, 0f, dz));
                        float rise = Mathf.Atan2(H(0f, 4f) - H(0f, -4f), 8f) * Mathf.Rad2Deg, across = Mathf.Atan2(H(4f, 0f) - H(-4f, 0f), 8f) * Mathf.Rad2Deg;
                        float bump = Mathf.Abs(H(0f, 4f) + H(0f, -4f) - 2f * H(0f, 0f));
                        float score = Mathf.Abs(rise - 12f) + Mathf.Abs(across) * .5f + bump * 10f;
                        if (score < best) (best, hill) = (score, at);
                    }
                Note($"{tag} hillside ({hill.x:0}, {hill.z:0}), {Vector3.Distance(hill, home):0} m from the field");
                yield return Fresh(hill - new Vector3(0f, 0f, 8f));
                yield return Until(() => Raised() >= 2.8f, 8f);
                match.TestMove(hill + new Vector3(0f, 0f, 3f), new[] { id });
                Reset("tanjakan");
                yield return new WaitForSecondsRealtime(4.6f);
                yield return Shot("tanjakan-jalan", 3.6f, 6f, 90f, 1.1f);
                yield return Follow(9f, (4f, 10f, 90f), (4f, 10f, 90f), 1f, () => Raised() >= 2.8f);
                yield return new WaitForSecondsRealtime(.5f);
                Tell("up the hill");
                yield return Shot("tanjakan-siap", 3.4f, 6f, 270f, .9f);
                yield return Shot("tanjakan-siap2", 3.4f, 10f, 200f, .9f);
            }

            // ----- The film: they come, set up, hold a lane against a squad, seen close and from the player's height -----
            if (WantedPart("film"))
            {
                yield return Fresh(home + new Vector3(-14f, 0f, 0f));
                yield return Until(() => Raised() >= 2.8f, 8f);
                match.TestMove(home, new[] { id });
                yield return new WaitForSecondsRealtime(2.2f);
                var film = new Film(this, view, tag + "-film");
                yield return Follow(3.6f, (4.4f, 14f, 30f), (4f, 12f, 330f), 1.2f);
                yield return Follow(6f, (4f, 12f, 330f), (3.8f, 14f, 300f), 1f, () => Raised() >= 2.7f);
                yield return Enemy(rifles, home + new Vector3(33f, 0f, 2f));
                yield return Follow(5f, (3.6f, 12f, 300f), (3f, 10f, 330f), 1f);
                yield return Enemy(rifles, home + new Vector3(34f, 0f, -5f));
                yield return Follow(4f, (3f, 12f, 130f), (4.4f, 18f, 110f), 1.1f);
                for (float t = 0f; t < 9f; t += Time.deltaTime)
                {
                    Aim(home + new Vector3(11f, 0f, 0f), 18f, 55f, 0f, 0f);
                    yield return null;
                }
                yield return film.Cut();
                Note($"{tag} after the film: {match.TestSquadInfo()}");
            }
        }
    }
}
#endif
