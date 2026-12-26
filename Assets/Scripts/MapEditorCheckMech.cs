#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Stage "mechf2": the Anti-Armour Mech F2 (blender-assets/anti-armor-140): the lens that locks on, eight rockets out of two pods, the caps
    /// that vanish and come back. What it shares with other robots is in MapEditorCheckWalker.cs. The way out of the Barracks T2: stage
    /// "barrackst2", unit = robot_anti_armor_t2_f2.
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        // map: runs only these parts, e.g. "model" or "jalan,tembak" (model, pose, kartu, jalan, tembak, sasaran, perang, lawan, mati).
        private IEnumerator MechF2Run(RtsInterface ui)
        {
            const string key = "robot_anti_armor_t2_f2", gun = "rts_robot_anti_armor_t2_f2";
            const int salvo = 8, apart = 5, reload = 360;       // rockets, frames between two of them, frames between two salvos
            BuildingScene b = null;
            yield return OpenBuilding(ui, key, "mech-f2", scene => b = scene);
            if (b == null) yield break;
            var w = MakeWalker(b, "MECH", "anti-armor-demo.json", "robot-anti-armor-t2-f2", 2.8f, 2.7f, 3.8f,
                new[] { "badan", "peluncur_kanan", "peluncur_kiri" }.Concat(Enumerable.Range(1, salvo).Select(i => "tutup_" + i)).ToArray(),
                new[] { "peluncur_kanan", "peluncur_kiri" });
            Faction2Match.TestMoveHeld = true;
            if (WantedPart("model")) yield return WalkerModel(w);
            if (WantedPart("pose")) yield return WalkerPose(w);
            if (WantedPart("kartu")) yield return WalkerCard(ui, w);
            if (WantedPart("jalan")) yield return WalkerWalk(w);

            var (match, stage, view, model) = (b.Match, b.Stage, b.View, b.Model);
            var combat = match.GetComponentInChildren<CombatEffects>();
            int robot = b.Id;
            Transform torso = b.Part("badan"), right = b.Part("peluncur_kanan"), left = b.Part("peluncur_kiri");
            var caps = Enumerable.Range(1, salvo).Select(i => b.Part("tutup_" + i)).ToArray();
            var capRest = caps.Select((c, i) => (i < 4 ? right : left).InverseTransformPoint(c.position)).ToArray();
            // Caps that stand 24 cm inside their pod, and caps that are in the mouth of their tube; the others are on their way.
            (int Inside, int Out) Caps()
            {
                var back = caps.Select((c, i) => capRest[i].z - (i < 4 ? right : left).InverseTransformPoint(c.position).z).ToArray();
                return (back.Count(v => Mathf.Abs(v - .24f) < .01f), back.Count(v => Mathf.Abs(v) < .01f));
            }
            var steps = new Footing(w);

            // ----- Every rocket as Recoil reports it, against the pod as drawn -----
            var rockets = new List<(int Frame, float Beside)>();
            float moved = 0f;      // largest way from Recoil's tube to the drawn one
            void Listen()
            {
                rockets.Clear();
                moved = 0f;
                match.TestCombatEvent = p =>
                {
                    if (match.TestMuzzle.Shooter == robot) moved = Mathf.Max(moved, Vector3.Distance(match.TestMuzzle.Drawn, match.TestMuzzle.Native));   // of the rocket before
                    if (p[2] != "v2_muzzle" || int.Parse(p[10]) != robot || model == null) return;
                    if (p[14] != "roket_mech") Note($"ERROR MECH its rockets come as {p[14]}");
                    var way = new Vector3(EventNumber(p[6]), EventNumber(p[7]), EventNumber(p[8]));
                    rockets.Add((int.Parse(p[11]), Mathf.Min(Vector3.Angle(way, right.forward), Vector3.Angle(way, left.forward))));
                };
            }
            // The engine counts a reload from the start of a salvo, and its first rocket may wait a few frames for the torso.
            // At a squad a salvo may have gaps: its aim point moves to another trooper every 10 frames (recoil_regu.lua). There only no
            // rocket may leave askew.
            string Told(bool squad = false)
            {
                if (rockets.Count == 0) { Note("ERROR MECH no rocket left"); return "none"; }
                var groups = new List<List<int>>();
                foreach (var r in rockets.OrderBy(r => r.Frame))
                {
                    if (groups.Count == 0 || r.Frame - groups[^1][^1] > 40) groups.Add(new());
                    groups[^1].Add(r.Frame);
                }
                var gaps = groups.SelectMany(g => g.Skip(1).Select((f, i) => f - g[i])).Distinct().OrderBy(v => v).ToArray();
                var cadence = groups.Skip(1).Select((g, i) => g[0] - groups[i][0]).Distinct().ToArray();
                if (!squad && (groups.Take(groups.Count - 1).Any(g => g.Count != salvo) || gaps.Any(g => g != apart))) Note($"ERROR MECH salvos of {string.Join("/", groups.Select(g => g.Count))} with {string.Join("/", gaps)} frames between the rockets");
                if (!squad && cadence.Any(c => c < reload - 15 || c > reload + 25)) Note($"ERROR MECH {string.Join("/", cadence)} frames from salvo to salvo");
                if (rockets.Max(r => r.Beside) > 4f) Note($"ERROR MECH a rocket leaves {rockets.Max(r => r.Beside):0.0} deg beside its pod");
                return $"{groups.Count} salvos of {string.Join("/", groups.Select(g => g.Count).Distinct())}, frames between rockets {string.Join("/", gaps)}, between salvos {string.Join(" ", cadence)}, "
                    + $"{rockets.Average(r => r.Beside):0.0} deg beside the pod (at most {rockets.Max(r => r.Beside):0.0}), drawn at most {moved * 100f:0} cm from Recoil's tube";
            }
            // Until the lens starts to glow: `load` is what it has to reach.
            IEnumerator Locks(float load, float seconds)
            {
                for (float end = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < end && match.TestLock(robot).Load > .02f;) yield return null;
                for (float end = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < end && match.TestLock(robot).Load < load;) yield return null;
                if (match.TestLock(robot).Load < load) Note("ERROR MECH the lens does not lock on");
            }

            // ----- Standing, an unarmed enemy 130 degrees off -----
            if (WantedPart("tembak"))
            {
                var at = model.position;
                var enemyAt = at + Quaternion.Euler(0f, 130f, 0f) * model.forward * 30f;
                stage.Look((at + enemyAt) * .5f, 34f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                float heading = model.eulerAngles.y;
                int launched = combat.TestMech.Launched;
                Listen();
                stage.Spawn("pabrik_kendaraan", 1, enemyAt);
                yield return Locks(.05f, 12f);
                // From the first glow to the first rocket, and where the red line ends.
                float glow = Time.time, beside = 0f, before = 0f, back = 0f;
                int seen = rockets.Count, bright = 0;
                w.Aim(new Vector3(1.5f, .55f, 2.4f), 4.2f, new Vector3(0f, 3.1f, .8f), torso);
                var first = new Film(this, view, $"{b.Tag}-kunci");
                while (Time.time < glow + 4f && rockets.Count == seen)
                {
                    var sight = match.TestLock(robot);
                    back = Mathf.Max(back, before - sight.Load);
                    before = sight.Load;
                    beside = Mathf.Max(beside, Vector2.Distance(new Vector2(sight.Target.x, sight.Target.z), new Vector2(enemyAt.x, enemyAt.z)));
                    if (combat.TestLocks.Frame >= Time.frameCount - 1) bright = Mathf.Max(bright, combat.TestLocks.Shown);
                    yield return null;
                }
                float took = Time.time - glow;
                Note($"MECH locks on: {took:0.00} s from the first glow to the first rocket, load {before:0.00} then, the line ends at most {beside:0.0} m from the middle of its target, {bright} drawn");
                if (took < 1.1f || took > 1.9f || before < .9f || back > .02f || bright != 1 || beside > 4f) Note("ERROR MECH the lock is not as in the demo");
                yield return new WaitForSecondsRealtime(1.35f);
                var gone = Caps();
                Note($"MECH after the salvo {gone.Inside} of {salvo} tubes empty, load {match.TestLock(robot).Load:0.00}");
                if (gone.Inside != salvo) Note("ERROR MECH the caps of the empty tubes still show");
                // Its knees are behind the hips: bent for aiming they once swung to the front.
                WalkerAims(w, .024f);
                yield return new WaitForSecondsRealtime(1.2f);
                yield return first.Cut();
                foreach (var (name, from, scale, target) in new[]
                {
                    ("belakang", new Vector3(1.9f, .9f, -2.2f), 5.2f, new Vector3(0f, 3.2f, 0f)), ("rts", new Vector3(1f, 14f, -10f), 24f, new Vector3(0f, 0f, 13f)),
                })
                {
                    w.Aim(from, scale, target, torso);
                    // The caps come out again before the next salvo.
                    for (float end = Time.realtimeSinceStartup + 12f; Time.realtimeSinceStartup < end && Caps().Out < salvo;) yield return null;
                    if (Caps().Out < salvo) Note("ERROR MECH the tubes stay empty");
                    var film = new Film(this, view, $"{b.Tag}-tembak-{name}");
                    yield return new WaitForSecondsRealtime(4.4f);
                    yield return film.Cut();
                }
                Note($"MECH fires standing: {Told()}");
                Note($"MECH body turned {Mathf.Abs(Mathf.DeltaAngle(heading, model.eulerAngles.y)):0} deg, torso {Mathf.DeltaAngle(model.eulerAngles.y, torso.eulerAngles.y):0} deg, pods up {-Mathf.DeltaAngle(0f, right.localEulerAngles.x):0} deg");
                int drawn = combat.TestMech.Launched - launched;
                if (drawn != rockets.Count) Note($"ERROR MECH {drawn} launches drawn for {rockets.Count} rockets");
                stage.Look(model.position, 20f, 52f, 0f);
                StartMix();
                yield return new WaitForSecondsRealtime(12.4f);
                SaveMix("mech-f2");
                Note($"MECH sounds: {(SoundBank.Weapon(gun)?.fire is { } s ? $"{s} heard {SoundBank.Find(s).Heard}" : "ERROR none")}, of the unit {SoundBank.Unit(key) != null}, missing {string.Join(" ", BattleAudio.Missing)}");

                // Firing on the walk, along the target.
                var side = Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(enemyAt - at, Vector3.up).normalized);
                Listen();
                match.TestMove(at + side * 34f, new[] { robot });
                w.Live0(at + side * 12f, 34f);
                yield return new WaitForSecondsRealtime(3f);
                yield return steps.Watch(6f);
                yield return Locks(.05f, 9f);
                var walking = new Film(this, view, $"{b.Tag}-tembak-jalan");
                for (float end = Time.realtimeSinceStartup + 4.4f; Time.realtimeSinceStartup < end;) { w.Aim(new Vector3(2.4f, .8f, 1.7f), 4.6f, new Vector3(0f, 2.9f, .8f), torso); yield return null; }
                yield return walking.Cut();
                Note($"MECH walks and fires: {steps.Pace()}; {Told()}; {steps.Slide()}");
                match.TestStop(robot);
                match.SandboxClear(1);
                match.TestCombatEvent = null;
                yield return new WaitForSecondsRealtime(6f);
                stage.World.Suspended = true;
                Note($"MECH at rest again: torso {Mathf.DeltaAngle(model.eulerAngles.y, torso.eulerAngles.y):0.0} deg, pods {Mathf.DeltaAngle(0f, right.localEulerAngles.x):0.0} deg, load {match.TestLock(robot).Load:0.00}, {Caps().Out} caps in their tubes");
                yield return WalkerPhoto(w, "selesai", new Vector3(1.5f, .8f, 2.6f), w.Half, new Vector3(0f, w.Height, .1f));
            }

            // ----- What its rockets do to open ground, a heavy tank, a squad -----
            if (WantedPart("sasaran"))
            {
                foreach (var (name, enemy) in new[] { ("tanah", (string)null), ("tank", "heavy_tank"), ("regu", "robot_infanteri") })
                {
                    Listen();
                    var target = model.position + Vector3.right * 24f;
                    stage.Look(target, 30f, 52f, 0f);
                    yield return new WaitForSecondsRealtime(.4f);
                    if (enemy == null) match.TestAttackGround(target, new[] { robot });
                    else stage.Spawn(enemy, 1, target);
                    yield return Locks(.05f, 16f);
                    stage.Look(target + Vector3.left * 3f, 11f, 38f, 20f);
                    var film = new Film(this, view, $"{b.Tag}-kena-{name}");
                    yield return new WaitForSecondsRealtime(4.6f);
                    yield return film.Cut();
                    Note($"MECH at {name}: {Told(name == "regu")}");
                    match.TestStop(robot);
                    match.SandboxClear(1);
                    yield return new WaitForSecondsRealtime(1.5f);
                }
                match.TestCombatEvent = null;
            }

            // ----- Two of them behind a Medium Tank against heavy tanks, as a player sees it -----
            if (WantedPart("perang"))
            {
                var at = b.Home;
                match.SandboxClear(0);
                yield return new WaitForSecondsRealtime(1f);
                stage.Look(at, 40f, 50f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                stage.Spawn(key, 0, at + Vector3.left * 6f);
                stage.Spawn(key, 0, at + Vector3.right * 6f);
                stage.Spawn("medium_tank_f2", 0, at + Vector3.forward * 12f);
                yield return new WaitForSecondsRealtime(1.5f);
                w.Live0(at + Vector3.forward * 20f, 30f);
                yield return new WaitForSecondsRealtime(.8f);
                int fired = 0;
                match.TestCombatEvent = p => { if (p[2] == "v2_muzzle" && p[14] == "roket_mech") fired++; };
                var film = new Film(this, view, b.Tag + "-film");
                stage.Spawn("heavy_tank", 1, at + Vector3.forward * 44f + Vector3.left * 7f);
                stage.Spawn("medium_tank", 1, at + Vector3.forward * 42f + Vector3.right * 7f);
                float begun = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup < begun + 24f && (fired == 0 || match.TestIdsAnyTeam("heavy_tank") + match.TestIdsAnyTeam("medium_tank") > 0)) yield return null;
                Note($"MECH two of them and a Medium Tank against a heavy and a medium tank: {Time.realtimeSinceStartup - begun:0.0} s, {fired} rockets, enemies left {match.TestIdsAnyTeam("heavy_tank") + match.TestIdsAnyTeam("medium_tank")}, own left {match.TestIds(key).Length} mechs");
                if (fired < salvo) Note("ERROR MECH no salvo in the fight");
                yield return new WaitForSecondsRealtime(1.2f);
                yield return film.Cut();
                match.TestCombatEvent = null;
                stage.World.Suspended = true;
            }

            if (WantedPart("lawan")) yield return WalkerEnemy(w);
            if (WantedPart("mati")) yield return WalkerEnd(w);
            Faction2Match.TestMoveHeld = false;
        }
    }
}
#endif
