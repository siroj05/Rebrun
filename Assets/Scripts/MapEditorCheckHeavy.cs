#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Stage "heavyf2": the Heavy Robot F2 (blender-assets/heavy-robot-64) with a machine gun on its right arm, a shotgun on the left one and
    /// two rocket launchers on the roof. What it shares with other robots is in MapEditorCheckWalker.cs. The way out of the Barracks: stage
    /// "barracksf2", unit = robot_penyerbu_f2.
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        // map: runs only these parts, e.g. "model" or "jalan,tembak" (model, pose, kartu, jalan, tembak, sasaran, perang, lawan, mati).
        private IEnumerator HeavyRobotF2Run(RtsInterface ui)
        {
            const string key = "robot_penyerbu_f2", gun = "rts_robot_penyerbu_f2_";
            BuildingScene b = null;
            yield return OpenBuilding(ui, key, "heavy-f2", scene => b = scene);
            if (b == null) yield break;
            var w = MakeWalker(b, "HEAVY", "heavy-robot-demo.json", "robot-penyerbu-f2", 2.5f, 2.4f, 3.4f,
                new[] { "badan", "lengan_kanan", "senjata_kanan", "laras_kanan", "moncong_kanan", "lengan_kiri", "senjata_kiri", "laras_kiri", "moncong_kiri" },
                new[] { "senjata_kanan", "senjata_kiri" });
            Faction2Match.TestMoveHeld = true;
            if (WantedPart("model")) yield return WalkerModel(w);
            if (WantedPart("pose")) yield return WalkerPose(w);
            if (WantedPart("kartu")) yield return WalkerCard(ui, w);
            if (WantedPart("jalan")) yield return WalkerWalk(w);

            var (match, stage, view, model) = (b.Match, b.Stage, b.View, b.Model);
            var combat = match.GetComponentInChildren<CombatEffects>();
            int robot = b.Id;
            Transform torso = b.Part("badan"), right = b.Part("senjata_kanan"), left = b.Part("senjata_kiri");
            var steps = new Footing(w);

            // ----- Every round as Recoil reports it, against the arm as drawn -----
            var rounds = new List<(string Weapon, int Frame, float Beside)>();
            float moved = 0f;      // largest way from Recoil's muzzle to the drawn one
            void Listen()
            {
                rounds.Clear();
                moved = 0f;
                match.TestCombatEvent = p =>
                {
                    if (match.TestMuzzle.Shooter == robot) moved = Mathf.Max(moved, Vector3.Distance(match.TestMuzzle.Drawn, match.TestMuzzle.Native));   // of the shot before
                    if (p[2] != "v2_muzzle" || int.Parse(p[10]) != robot || model == null) return;
                    string weapon = p[14] == "gentel" ? "shotgun" : p[14].StartsWith("roket") ? "rockets" : "machine gun";
                    var way = new Vector3(EventNumber(p[6]), EventNumber(p[7]), EventNumber(p[8]));
                    rounds.Add((weapon, int.Parse(p[11]), weapon == "rockets" ? 0f : Vector3.Angle(way, (weapon == "shotgun" ? left : right).forward)));
                };
            }
            // Rounds that follow each other within `within` frames belong together: a burst, the pellets of one shot, a salvo.
            // At a squad they have gaps: its aim point moves to another trooper every 10 frames (recoil_regu.lua), and rounds that come due
            // while the barrel is still more than 7 degrees off are held (burstControlWhenOutOfArc). There only no round may leave askew.
            string Told(string weapon, int within, int whole, bool squad)
            {
                var own = rounds.Where(r => r.Weapon == weapon).OrderBy(r => r.Frame).ToList();
                if (own.Count == 0) return $"{weapon}: none";
                var groups = new List<List<int>>();
                foreach (var r in own)
                {
                    if (groups.Count == 0 || r.Frame - groups[^1][^1] > within) groups.Add(new());
                    groups[^1].Add(r.Frame);
                }
                // The first and the last may be cut off. Now and then one round is missing: while the arm still turns, or because the engine
                // renews its own attack order every 5.5 s and the rockets have no target for 3 to 6 frames then (1 rocket in 72).
                var inner = groups.Skip(1).Take(groups.Count - 2).ToList();
                int thin = within > 0 ? inner.Count(g => g.Count == whole - 1) : 0, cut = inner.Count(g => g.Count != whole) - thin;
                if (!squad && (cut > 0 || thin * 4 > groups.Count)) Note($"ERROR HEAVY {weapon}: {cut + thin} of {groups.Count} without {whole} rounds");
                if (own.Max(r => r.Beside) > 9.5f) Note($"ERROR HEAVY {weapon}: a round {own.Max(r => r.Beside):0.0} deg beside the arm");
                return $"{weapon}: {groups.Count} x {string.Join("/", groups.Select(g => g.Count).Distinct())}, frames between them {string.Join(" ", groups.Skip(1).Select((g, i) => g[0] - groups[i][0]).Distinct())}"
                    + (weapon == "rockets" ? "" : $", {own.Average(r => r.Beside):0.0} deg beside the arm (at most {own.Max(r => r.Beside):0.0})");
            }
            string Fire(bool squad = false) => $"{Told("machine gun", 7, 10, squad)}; {Told("shotgun", 0, 8, squad)}; {Told("rockets", 9, 6, squad)}; drawn at most {moved * 100f:0} cm from Recoil's muzzle";
            IEnumerator Until(string weapon, float seconds)
            {
                int Count() => rounds.Count(r => r.Weapon == weapon);
                int seen = Count();
                for (float end = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < end && Count() == seen;) yield return null;
            }

            // ----- Standing, an unarmed enemy 130 degrees off, near enough for all three -----
            if (WantedPart("tembak"))
            {
                var at = model.position;
                var enemyAt = at + Quaternion.Euler(0f, 130f, 0f) * model.forward * 17f;
                stage.Look((at + enemyAt) * .5f, 30f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                float heading = model.eulerAngles.y;
                var drawn = combat.TestHeavyRobot;
                Listen();
                stage.Spawn("pabrik_kendaraan", 1, enemyAt);
                yield return Until("shotgun", 12f);
                yield return Until("rockets", 8f);
                WalkerAims(w, .0837f);
                foreach (var (name, from, scale, target) in new[]
                {
                    ("kanan", new Vector3(2.6f, .7f, .9f), 3.9f, new Vector3(.6f, 2.5f, 1.4f)), ("kiri", new Vector3(-2.6f, .7f, .9f), 3.9f, new Vector3(-.6f, 2.5f, 1.4f)),
                    ("rts", new Vector3(1f, 14f, -10f), 24f, new Vector3(0f, 0f, 8f)),
                })
                {
                    w.Aim(from, scale, target, torso);
                    yield return new WaitForSecondsRealtime(.3f);
                    var film = new Film(this, view, $"{b.Tag}-tembak-{name}");
                    yield return new WaitForSecondsRealtime(5.4f);
                    yield return film.Cut();
                }
                Note($"HEAVY fires standing: {Fire()}");
                Note($"HEAVY body turned {Mathf.Abs(Mathf.DeltaAngle(heading, model.eulerAngles.y)):0} deg, torso {Mathf.DeltaAngle(model.eulerAngles.y, torso.eulerAngles.y):0} deg, arms toe in {Mathf.DeltaAngle(torso.eulerAngles.y, right.eulerAngles.y):0.0} and {Mathf.DeltaAngle(torso.eulerAngles.y, left.eulerAngles.y):0.0} deg");
                int shots = rounds.Where(r => r.Weapon == "shotgun").Select(r => r.Frame).Distinct().Count(), rockets = rounds.Count(r => r.Weapon == "rockets");
                var now = combat.TestHeavyRobot;
                Note($"HEAVY effects drawn: {now.Shotgun - drawn.Shotgun} shotgun blasts for {shots} shots, {now.Tubes - drawn.Tubes} launches for {rockets} rockets, {now.Flying} rockets in the air");
                if (now.Shotgun - drawn.Shotgun != shots || now.Tubes - drawn.Tubes != rockets) Note("ERROR HEAVY effects and shots differ");
                foreach (string weapon in new[] { "machine gun", "shotgun", "rockets" })
                    if (rounds.All(r => r.Weapon != weapon)) Note($"ERROR HEAVY {weapon} did not fire standing");
                stage.Look(model.position, 16f, 52f, 0f);
                StartMix();
                yield return new WaitForSecondsRealtime(10.4f);
                SaveMix("heavy-f2");
                Note($"HEAVY sounds: {string.Join(", ", new[] { "mg", "gentel", "roket" }.Select(n => SoundBank.Weapon(gun + n)?.fire is { } s ? $"{s} heard {SoundBank.Find(s).Heard}" : "ERROR none"))}, of the unit {SoundBank.Unit(key) != null}");

                // Firing on the walk, along the target.
                var side = Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(enemyAt - at, Vector3.up).normalized);
                Listen();
                match.TestMove(at + side * 30f, new[] { robot });
                w.Live0(at + side * 10f, 34f);
                yield return new WaitForSecondsRealtime(3f);
                yield return steps.Watch(5f);
                Note($"HEAVY walks and fires: {steps.Pace()}; {Fire()}; {steps.Slide()}");
                // Back the same way for the film: legs only move while the game is live, so the camera is set again after it each frame.
                match.TestMove(at - side * 30f, new[] { robot });
                yield return new WaitForSecondsRealtime(7f);
                var walking = new Film(this, view, $"{b.Tag}-tembak-jalan");
                for (float end = Time.realtimeSinceStartup + 5f; Time.realtimeSinceStartup < end;) { w.Aim(new Vector3(2.4f, .9f, 1.9f), 4.2f, new Vector3(0f, 2.4f, .8f), torso); yield return null; }
                yield return walking.Cut();
                match.TestStop(robot);
                match.SandboxClear(1);
                match.TestCombatEvent = null;
                yield return new WaitForSecondsRealtime(5f);
                stage.World.Suspended = true;
                Note($"HEAVY at rest again: torso {Mathf.DeltaAngle(model.eulerAngles.y, torso.eulerAngles.y):0.0} deg, forearms {Mathf.DeltaAngle(0f, right.localEulerAngles.x):0.0} and {Mathf.DeltaAngle(0f, left.localEulerAngles.x):0.0} deg down");
                yield return WalkerPhoto(w, "selesai", new Vector3(1.5f, .8f, 2.6f), w.Half, new Vector3(0f, w.Height, .1f));
            }

            // ----- What its rounds do to open ground, a tank, a squad -----
            if (WantedPart("sasaran"))
            {
                foreach (var (name, enemy) in new[] { ("tanah", (string)null), ("tank", "medium_tank"), ("regu", "robot_infanteri") })
                {
                    Listen();
                    var target = model.position + Vector3.right * 13f;
                    stage.Look(target, 30f, 52f, 0f);
                    yield return new WaitForSecondsRealtime(.4f);
                    if (enemy == null) match.TestAttackGround(target, new[] { robot });
                    else stage.Spawn(enemy, 1, target);
                    yield return new WaitForSecondsRealtime(.4f);
                    stage.Look(target, 8f, 40f, 20f);
                    yield return Until("shotgun", 8f);
                    var film = new Film(this, view, $"{b.Tag}-kena-{name}");
                    yield return new WaitForSecondsRealtime(4.6f);
                    yield return film.Cut();
                    Note($"HEAVY at {name}: {Fire(name == "regu")}");
                    if (rounds.All(r => r.Weapon != "shotgun")) Note($"ERROR HEAVY no shotgun at {name}");
                    match.TestStop(robot);
                    match.SandboxClear(1);
                    yield return new WaitForSecondsRealtime(1.5f);
                }
                match.TestCombatEvent = null;
            }

            // ----- Two of them against a tank and a rifle squad, as a player sees it: they walk in until the shotgun reaches -----
            if (WantedPart("perang"))
            {
                var at = b.Home;
                match.SandboxClear(0);
                yield return new WaitForSecondsRealtime(1f);
                stage.Look(at, 40f, 50f, 0f);
                yield return new WaitForSecondsRealtime(.5f);
                stage.Spawn(key, 0, at + Vector3.left * 5f);
                stage.Spawn(key, 0, at + Vector3.right * 5f);
                yield return new WaitForSecondsRealtime(1.5f);
                w.Live0(at + Vector3.forward * 14f, 26f);
                yield return new WaitForSecondsRealtime(.8f);
                var fired = new Dictionary<string, int>();
                match.TestCombatEvent = p => { if (p[2] == "v2_muzzle") fired[p[14]] = fired.GetValueOrDefault(p[14]) + 1; };
                var film = new Film(this, view, b.Tag + "-film");
                stage.Spawn("riot_tank", 1, at + Vector3.forward * 34f + Vector3.left * 5f);
                stage.Spawn("robot_infanteri", 1, at + Vector3.forward * 32f + Vector3.right * 7f);
                float begun = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup < begun + 26f && (fired.Count == 0 || match.TestIdsAnyTeam("robot_infanteri") + match.TestIdsAnyTeam("riot_tank") > 0)) yield return null;
                Note($"HEAVY two of them against a riot tank and a rifle squad: {Time.realtimeSinceStartup - begun:0.0} s, shots {string.Join(", ", fired.Select(f => $"{f.Key} {f.Value}"))}, tank left {match.TestIdsAnyTeam("riot_tank")}, squad left {match.TestIdsAnyTeam("robot_infanteri")}, robots left {match.TestIds(key).Length}, "
                    + $"walked {string.Join(" and ", match.TestIds(key).Select(id => $"{match.TestPosition(id).z - at.z:0.0} m"))}");
                var walked = match.TestIds(key).Select(id => match.TestPosition(id).z - at.z).ToList();
                if (walked.Count == 0 || walked.Min() < 8f) Note("ERROR HEAVY does not walk in until its shotgun reaches");
                if (!fired.ContainsKey("gentel")) Note("ERROR HEAVY the shotgun stays silent in the fight");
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
