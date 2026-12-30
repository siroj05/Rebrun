#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Stage "tankberatf2": the Heavy Tank F2 (blender-assets/heavy-tank-400): a railgun without a turret, so the hull turns to the target;
    /// light runs along its coils for a second and a half, then one slug that flies on through what it hits. The way out of the Vehicle
    /// Factory T2: stage "vehiclet2", part "lift", unit = heavy_tank_f2. The numbers of the piercing shot: Tools/ceklis/uji_tembus.lua.
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        // map: runs only these parts, e.g. "model" or "jalan,tembak" (model, kartu, jalan, tembak, sasaran, tembus, perang, lawan, mati).
        private IEnumerator HeavyTankF2Run(RtsInterface ui)
        {
            const string key = "heavy_tank_f2", weapon = "rts_heavy_tank_f2_rel";
            const int reload = 150;
            const float kickWay = .175f, chargeTime = 1.5f, speed = 4f;
            BuildingScene b = null;
            yield return OpenBuilding(ui, key, "tank-berat-f2", scene => b = scene);
            if (b == null) yield break;
            var (match, stage, view, model) = (b.Match, b.Stage, b.View, b.Model);
            var w = new Walker { Scene = b, Label = "BERAT", Speed = speed, Height = 2.6f, Half = 4.6f };
            var combat = match.GetComponentInChildren<CombatEffects>();
            int tank = b.Id;
            Transform hull = b.Part("badan"), gun = b.Part("senapan"), barrel = b.Part("laras"), muzzle = b.Part("moncong"), charge = b.Part("daya");
            string[][] tracks = new[] { "kiri", "kanan" }.Select(side => new[] { "", "_1", "_2", "_3" }.Select(n => $"track_{side}{n}").ToArray()).ToArray();
            float Load() => RailGunParts.ChargeOf(charge.localRotation, gun.localRotation);
            // How far the lowest point of its running gear is from the ground right under it (m): 0 on flat ground.
            (float Low, float High) Ground()
            {
                float low = float.MaxValue, high = float.MinValue;
                foreach (var side in tracks)
                {
                    var filter = side.Select(b.Part).First(t => t.gameObject.activeInHierarchy).GetComponent<MeshFilter>();
                    var points = filter.sharedMesh.vertices;
                    foreach (float z in new[] { -1.7f, 0f, 1.7f })
                    {
                        // the lowest vertex of the belt near this place along the tank
                        float least = points.Where(v => Mathf.Abs(v.z - z) < .35f).Min(v => v.y);
                        var at = filter.transform.TransformPoint(new Vector3(filter.sharedMesh.bounds.center.x, least, z));
                        float gap = at.y - stage.World.SurfaceHeight(at);
                        (low, high) = (Mathf.Min(low, gap), Mathf.Max(high, gap));
                    }
                }
                return (low, high);
            }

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
                Note($"BERAT triangles {shown} in {filters.Length} meshes, scale {model.lossyScale.x:0.000}, {body.size.x:0.00} x {body.size.z:0.00} x {body.max.y - model.position.y:0.00} m, pbr {material.GetFloat("_Pbr")}, textures "
                    + string.Join(", ", textures.Select(t => $"{t.width} {t.format} mips {t.mipmapCount} streamed {t.streamingMipmaps}")));
                if (shown > 17000 || textures.Any(t => t.format != TextureFormat.RGBA32 && t.format != TextureFormat.RGB24)) Note("ERROR BERAT too many triangles, or a compressed texture");
                Note($"BERAT called {match.SandboxCatalog().First(entry => entry.Key == key)}");
                foreach (string name in new[] { "senapan", "moncong", "daya", "buang" }) Note($"BERAT {name} at {model.InverseTransformPoint(b.Part(name).position):F3}");
                var (low, high) = Ground();
                Note($"BERAT belts stand {low * 100f:0.0} .. {high * 100f:0.0} cm above the ground of its place");
                foreach (var (name, from) in new[] { ("depan", new Vector3(1.7f, .9f, 2.5f)), ("kanan", new Vector3(3f, .5f, .35f)), ("kiri", new Vector3(-2.6f, .8f, 1.6f)), ("belakang", new Vector3(1.5f, 1.2f, -2.6f)) })
                    yield return WalkerPhoto(w, "model-" + name, from, w.Half, new Vector3(0f, w.Height, name == "belakang" ? .3f : 1f));
                yield return WalkerPhoto(w, "model-dekat", new Vector3(1.4f, .7f, 1.7f), 1.9f, new Vector3(0f, 3.5f, 1.2f));
                foreach (float scale in new[] { 32f, 60f, 130f })   // from a player's camera, then far enough for its icon
                {
                    w.Live0(model.position, scale);
                    yield return new WaitForSecondsRealtime(.6f);
                    yield return ScreenShot($"{b.Tag}-rts{scale:0}.png", true);
                }
                stage.World.Suspended = true;
            }

            if (WantedPart("kartu")) yield return WalkerCard(ui, w);

            // ----- Drive: about turn, straight on, and a bend -----
            var phases = tracks.Select(side => side.Select(b.Part).ToArray()).ToArray();
            IEnumerator Drive(float seconds, Action<string> told)
            {
                var visible = new[] { 0, 0 };
                int[] swaps = new int[2], forward = new int[2];
                int Seen(int side) => Array.FindIndex(phases[side], t => t.gameObject.activeInHierarchy);
                (visible[0], visible[1]) = (Seen(0), Seen(1));
                bool wrong = false;
                float rock = 0f, belts = 0f;
                var pace = new List<float>();
                Vector3 before = model.position, first = before;
                float began = Time.time;
                yield return null;
                while (Time.time < began + seconds)
                {
                    var moved = model.position - before;
                    moved.y = 0f;
                    before = model.position;
                    pace.Add(moved.magnitude / Time.deltaTime);
                    rock = Mathf.Max(rock, Quaternion.Angle(Quaternion.identity, hull.parent.localRotation));
                    for (int side = 0; side < 2; side++)
                    {
                        wrong |= phases[side].Count(t => t.gameObject.activeInHierarchy) != 1;
                        int now = Seen(side);
                        belts = Mathf.Max(belts, Quaternion.Angle(model.rotation, phases[side][now].rotation));   // the belts do not lean with the hull
                        if (now == visible[side]) continue;
                        swaps[side]++;
                        if (now == (visible[side] + 1) % 4) forward[side]++;
                        visible[side] = now;
                    }
                    yield return null;
                }
                var way = model.position - first;
                way.y = 0f;
                float mean = way.magnitude / (Time.time - began);
                var sorted = pace.OrderBy(v => v).ToList();
                told($"{mean:0.00} m/s over the ground ({pace.Count} frames, 5% below {sorted[sorted.Count / 20]:0.00}, 5% above {sorted[sorted.Count * 19 / 20]:0.00}), belt pictures left {swaps[0]} ({forward[0]} forward) right {swaps[1]} ({forward[1]} forward), "
                    + $"always one shown {!wrong}, hull rocks up to {rock:0.0} deg, belts {belts:0.0} deg");
                if (wrong || belts > .1f) Note("ERROR BERAT belts");
            }
            if (WantedPart("jalan"))
            {
                var start = model.position;
                match.TestMove(start - model.forward * 44f, new[] { tank });
                w.Live0(start - model.forward * 14f, 34f);
                yield return new WaitForSecondsRealtime(4.6f);
                string said = null;
                yield return Drive(3f, s => said = s);
                Note("BERAT drives " + said);
                var film = new Film(this, view, $"{b.Tag}-jalan");
                for (float end = Time.realtimeSinceStartup + 3.4f; Time.realtimeSinceStartup < end;) { w.Aim(new Vector3(2.7f, .75f, 1.5f), 4.2f, new Vector3(0f, 2.4f, .8f)); yield return null; }
                match.TestStop(tank);
                for (float end = Time.realtimeSinceStartup + 1.2f; Time.realtimeSinceStartup < end;) { w.Aim(new Vector3(2.7f, .75f, 1.5f), 4.2f, new Vector3(0f, 2.4f, .8f)); yield return null; }
                yield return film.Cut();
                var (low, high) = Ground();
                Note($"BERAT stands again: belts {low * 100f:0.0} .. {high * 100f:0.0} cm above the ground, hull level within {Quaternion.Angle(Quaternion.identity, hull.parent.localRotation):0.00} deg");
                yield return new WaitForSecondsRealtime(.5f);
                stage.World.Suspended = true;
            }

            // ----- Every slug as Recoil reports it, against the gun as drawn -----
            var shots = new List<(int Frame, int Met)>();
            var holes = new List<(int Frame, int Unit, int Man)>();
            float aside = 0f, apart = 0f, kick = 0f;
            void Listen()
            {
                shots.Clear();
                holes.Clear();
                (aside, apart, kick) = (0f, 0f, 0f);
                match.TestCombatEvent = p =>
                {
                    if (p[2] == "rel" && int.Parse(p[3]) == tank)
                    {
                        shots.Add((int.Parse(p[11]), int.Parse(p[12])));
                        if (p.Length < 15 || p[14] != "berat") Note("ERROR BERAT its shot does not come as the heavy one");
                    }
                    if (p[2] == "tembus" && int.Parse(p[3]) == tank) holes.Add((int.Parse(p[14]), int.Parse(p[12]), int.Parse(p[13])));
                };
                combat.TestRailShot = (from, to, open) =>
                {
                    if (model == null || Vector3.Distance(from, muzzle.position) > 9f) return;
                    aside = Mathf.Max(aside, Vector3.Angle(to - from, gun.forward));
                    apart = Mathf.Max(apart, Vector3.Distance(from, muzzle.position));
                };
            }
            string Fire()
            {
                if (shots.Count == 0) return "no shots";
                var gaps = shots.Skip(1).Select((s, i) => s.Frame - shots[i].Frame).ToArray();
                return $"{shots.Count} shots, frames between them {string.Join(" ", gaps)}, hit {shots.Count(s => s.Met == 1)} solid {shots.Count(s => s.Met == 2)} ground {shots.Count(s => s.Met == 0)} nothing, "
                    + $"went through {holes.Count(h => h.Man < 0)} vehicles and {holes.Count(h => h.Man >= 0)} men; line starts {apart * 100f:0.0} cm from the drawn muzzle, at most {aside:0.0} deg beside the gun";
            }
            IEnumerator NextShot(float seconds)
            {
                int seen = shots.Count;
                for (float end = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < end && shots.Count == seen;)
                {
                    if (barrel != null) kick = Mathf.Max(kick, Vector3.Distance(barrel.position, gun.position));
                    yield return null;
                }
            }
            IEnumerator Glow(float load, float seconds)
            {
                for (float end = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < end && Load() > .02f;) yield return null;
                for (float end = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < end && Load() < load;) yield return null;
            }

            // ----- Standing, an unarmed enemy 130 degrees off -----
            if (WantedPart("tembak"))
            {
                var at = model.position;
                var enemyAt = at + Quaternion.Euler(0f, 130f, 0f) * model.forward * 32f;   // a tank sees 35 m
                stage.Look((at + enemyAt) * .5f, 40f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                float heading = model.eulerAngles.y, ordered = Time.time;
                Listen();
                stage.Spawn("pabrik_kendaraan", 1, enemyAt);
                yield return NextShot(14f);
                Note($"BERAT first shot {Time.time - ordered:0.0} s after the enemy came, hull turned {Mathf.Abs(Mathf.DeltaAngle(heading, model.eulerAngles.y)):0} deg");
                // One charge as it is drawn: how long the light runs, how bright, how far the barrel kicks.
                var near = new Vector3(2.3f, .55f, 1.15f);
                w.Aim(near, 4.0f, new Vector3(0f, 3.2f, 1.9f));
                yield return Glow(.01f, 6f);
                float glow = Time.time, hottest = 0f;
                int seen = shots.Count;
                var film = new Film(this, view, $"{b.Tag}-tembak-samping");
                while (shots.Count == seen && Time.time < glow + 4f) { hottest = Mathf.Max(hottest, combat.TestRails.Hottest); yield return null; }
                float took = Time.time - glow;
                kick = 0f;
                for (float end = Time.realtimeSinceStartup + 2.6f; Time.realtimeSinceStartup < end;) { kick = Mathf.Max(kick, Vector3.Distance(barrel.position, gun.position)); yield return null; }
                yield return film.Cut();
                Note($"BERAT charges {took:0.00} s before the shot, brightest {hottest:0.00}, barrel kicks {kick * 100f:0.0} cm, coils {combat.TestRails.Hottest:0.00} after 2.6 s");
                if (Mathf.Abs(took - chargeTime) > .2f || Mathf.Abs(kick - kickWay) > .02f) Note("ERROR BERAT charge or kick is not as in the demo");
                foreach (var (name, from, scale, target) in new[]
                {
                    ("depan", new Vector3(1.5f, .8f, 2.5f), 4.6f, new Vector3(0f, 3f, 2f)), ("rts", new Vector3(1f, 14f, -10f), 30f, new Vector3(0f, 0f, 15f)),
                })
                {
                    yield return NextShot(7f);
                    yield return new WaitForSecondsRealtime(3.1f);
                    w.Aim(from, scale, target);
                    var next = new Film(this, view, $"{b.Tag}-tembak-{name}");
                    yield return NextShot(4f);
                    yield return new WaitForSecondsRealtime(2.2f);
                    yield return next.Cut();
                }
                // Just before the shot, right after it, and a tenth of a second later.
                yield return Glow(.93f, 7f);
                yield return WalkerPhoto(w, "daya", near, 4.0f, new Vector3(0f, 3.2f, 1.9f));
                w.Aim(near, 4.0f, new Vector3(0f, 3.2f, 1.9f));
                yield return NextShot(4f);
                yield return null;
                yield return Capture(view, $"{b.Tag}-kilat.png");
                yield return new WaitForSecondsRealtime(.1f);
                yield return Capture(view, $"{b.Tag}-kilat2.png");
                Note($"BERAT fires standing: {Fire()}");
                var off = shots.Skip(1).Select((s, i) => s.Frame - shots[i].Frame).Where(g => Mathf.Abs(g - reload) > 2).ToArray();
                if (shots.Count < 5 || off.Length > 0 || aside > 1.5f || apart > .3f) Note($"ERROR BERAT cadence or line ({string.Join(" ", off)})");
                stage.Look(model.position, 18f, 52f, 0f);
                StartMix();
                yield return new WaitForSecondsRealtime(10.4f);
                SaveMix("tank-berat-f2");
                Note($"BERAT sounds: {SoundBank.Weapon(weapon)?.fire ?? "ERROR none"}, of the unit {SoundBank.Unit(key) != null}, heard: shot {SoundBank.Find("railgun_berat").Heard}, charge {SoundBank.Find("railgun_berat_isi").Heard}, missing {string.Join(" ", BattleAudio.Missing)}");

                // On the way past its target: the hull may not turn away from the road, so it stops firing or drives on; it must arrive.
                Listen();
                var side = Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(enemyAt - at, Vector3.up).normalized);
                var goal = at + side * 26f;
                match.TestMove(goal, new[] { tank });
                w.Live0(at + side * 10f, 34f);
                for (float end = Time.realtimeSinceStartup + 16f; Time.realtimeSinceStartup < end && Vector2.Distance(new Vector2(model.position.x, model.position.z), new Vector2(goal.x, goal.z)) > 5f;) yield return null;
                float left = Vector2.Distance(new Vector2(model.position.x, model.position.z), new Vector2(goal.x, goal.z));
                Note($"BERAT drives past its target: {left:0.0} m left to go, {Fire()}");
                if (left > 6f) Note("ERROR BERAT does not arrive while it has a target");
                match.TestStop(tank);
                match.SandboxClear(1);
                (match.TestCombatEvent, combat.TestRailShot) = (null, null);
                yield return new WaitForSecondsRealtime(6f);
                stage.World.Suspended = true;
                Note($"BERAT at rest again: gun {Mathf.DeltaAngle(0f, gun.localEulerAngles.x):0.0} deg, load {Load():0.00}, coils {combat.TestRails}");
                yield return WalkerPhoto(w, "selesai", new Vector3(1.7f, .9f, 2.5f), w.Half, new Vector3(0f, w.Height, 1f));
            }

            // ----- What its slug does to open ground, a tank, a squad, a building; and right in front of it -----
            if (WantedPart("sasaran"))
            {
                foreach (var (name, enemy, far) in new[] { ("tanah", (string)null, 32f), ("tank", "medium_tank", 32f), ("regu", "robot_infanteri", 32f), ("bangunan", "pabrik_kendaraan", 32f), ("menempel", "medium_tank", 7.5f) })
                {
                    Listen();
                    var target = model.position + Vector3.right * far;
                    stage.Look(target, 30f, 52f, 0f);
                    yield return new WaitForSecondsRealtime(.4f);
                    if (enemy == null) match.TestAttackGround(target, new[] { tank });
                    else stage.Spawn(enemy, 1, target);
                    yield return new WaitForSecondsRealtime(.6f);
                    if (far < 10f) stage.Look(target + Vector3.left * 3f, 7.5f, 28f, 10f); else stage.Look(target, 9f, 40f, 20f);
                    yield return Glow(.5f, 12f);
                    var film = new Film(this, view, $"{b.Tag}-kena-{name}");
                    yield return NextShot(9f);
                    yield return new WaitForSecondsRealtime(2.4f);
                    yield return film.Cut();
                    Note($"BERAT at {name}: {Fire()}");
                    if (shots.Count == 0) Note($"ERROR BERAT did not fire at {name}");
                    match.TestStop(tank);
                    match.SandboxClear(1);
                    yield return new WaitForSecondsRealtime(1.5f);
                }
                (match.TestCombatEvent, combat.TestRailShot) = (null, null);
            }

            // ----- Through three tanks in a row -----
            if (WantedPart("tembus"))
            {
                Listen();
                var ahead = Vector3.ProjectOnPlane(model.forward, Vector3.up).normalized;
                var at = model.position;
                stage.Look(at + ahead * 24f, 34f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                foreach (float far in new[] { 18f, 26f, 34f }) { stage.Spawn("medium_tank", 1, at + ahead * far); yield return new WaitForSecondsRealtime(.3f); }
                w.Aim(new Vector3(3f, 1.1f, .25f), 14f, new Vector3(0f, 1f, 20f));
                var film = new Film(this, view, $"{b.Tag}-tembus");
                yield return NextShot(9f);
                yield return new WaitForSecondsRealtime(1.5f);
                yield return NextShot(6f);
                yield return new WaitForSecondsRealtime(1.5f);
                yield return film.Cut();
                int most = holes.GroupBy(h => h.Frame).Select(g => g.Count()).DefaultIfEmpty(0).Max();
                Note($"BERAT three tanks in a row: {Fire()}; one slug went through up to {most}");
                if (most < 2) Note("ERROR BERAT its slug does not go through the row");
                match.TestStop(tank);
                match.SandboxClear(1);
                (match.TestCombatEvent, combat.TestRailShot) = (null, null);
                yield return new WaitForSecondsRealtime(1.5f);
            }

            // ----- Two of them against tanks and a squad, as a player sees it -----
            if (WantedPart("perang"))
            {
                var at = b.Home;
                match.SandboxClear(0);
                yield return new WaitForSecondsRealtime(1f);
                stage.Look(at, 40f, 50f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                stage.Spawn(key, 0, at + Vector3.left * 6f);
                stage.Spawn(key, 0, at + Vector3.right * 6f);
                stage.Spawn("robot_infanteri_f2", 0, at + Vector3.forward * 12f);   // sees for them: the gun reaches 45 m, a tank sees 35 m
                yield return new WaitForSecondsRealtime(1.5f);
                w.Live0(at + Vector3.forward * 18f, 30f);
                yield return new WaitForSecondsRealtime(.8f);
                int fired = 0, pierced = 0;
                match.TestCombatEvent = p => { if (p[2] == "rel") fired++; if (p[2] == "tembus") pierced++; };
                var film = new Film(this, view, b.Tag + "-film", screen: true);
                stage.Spawn("medium_tank", 1, at + Vector3.forward * 42f + Vector3.left * 9f);
                stage.Spawn("medium_tank", 1, at + Vector3.forward * 44f + Vector3.right * 8f);
                stage.Spawn("robot_infanteri", 1, at + Vector3.forward * 38f);
                float begun = Time.realtimeSinceStartup;
                int Foes() => match.TestIdsAnyTeam("medium_tank") + match.TestIdsAnyTeam("robot_infanteri");
                while (Time.realtimeSinceStartup < begun + 26f && (fired == 0 || Foes() > 0)) yield return null;
                Note($"BERAT two of them against two medium tanks and a squad: {fired} shots, {pierced} went on through a body, {Time.realtimeSinceStartup - begun:0.0} s, enemies left {Foes()}, own left {match.TestIds(key).Length}");
                yield return new WaitForSecondsRealtime(1.2f);
                yield return film.Cut();
                match.TestCombatEvent = null;
                stage.World.Suspended = true;
            }

            if (WantedPart("lawan")) yield return WalkerEnemy(w);
            if (WantedPart("mati")) yield return WalkerEnd(w);
        }
    }
}
#endif
