#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>Editor check of the recorded combat effects (TieredCombatEffects) in a real match on Green Peak.</summary>
    internal sealed partial class MapEditorCheck
    {
        private readonly struct Stage
        {
            internal readonly Faction2Match Match;
            internal readonly GalanganPathTest World;
            internal readonly CombatEffects Combat;
            internal Stage(Faction2Match match)
            {
                Match = match;
                World = match.GetComponent<GalanganPathTest>();
                Combat = match.GetComponent<CombatEffects>();
            }

            internal void Spawn(string key, int team, Vector3 point)
            {
                point.y = World.SurfaceHeight(point);
                Vector3 screen = World.View.WorldToScreenPoint(point);
                Match.ArmSpawn(Match.SandboxCatalog().First(entry => entry.Key == key).Id, team, 1);
                Match.Click(new Vector2(screen.x, screen.y), false, false);
                Match.Click(new Vector2(screen.x, screen.y), true, false);
            }

            internal void Look(Vector3 target, float scale, float pitch, float yaw) => Pose(World.View, World.SurfaceHeight, target, scale, pitch, yaw);
        }

        // Deaths of the three vehicle sizes and of buildings step by step, every kind of rocket, then two groups that fight.
        // map: "mati", "bangunan", "roket" or "perang" runs only that part.
        private IEnumerator CinematicFxRun(RtsInterface ui)
        {
            ui.TestStartSandbox("puncakedit");
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 120 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded) throw new InvalidOperationException("Effect test could not load: " + match?.LoadError);
            var stage = new Stage(match);
            if (!stage.Combat.Recorded) throw new InvalidOperationException("Recorded cards are missing.");
            yield return new WaitForSecondsRealtime(2f);   // the match start sets Suspended itself
            GalanganPathTest.TestLockCamera = true;
            stage.World.Suspended = true;
            bool Part(string name) => string.IsNullOrEmpty(request.map) || request.map == name;
            if (Part("mati"))
            {
                yield return Fall(stage, "mati", new Vector3(-348f, 0f, -136f), 19f,
                    new[] { ("pengintai_f2", -19f), ("medium_tank", -6f), ("tank_mbt_t2_f1", 13f) });
                yield return Fall(stage, "mati-dekat", new Vector3(-348f, 0f, -136f), 9f, new[] { ("heavy_tank_f2", 0f) });
            }
            if (Part("bangunan"))
                yield return Fall(stage, "bangunan", new Vector3(-348f, 0f, -136f), 25f,
                    new[] { ("menara_pertahanan", -30f), ("ekstraktor_besi", -14f), ("pabrik_kendaraan", 12f) });
            if (Part("roket")) yield return Rockets(stage);
            if (Part("perang")) yield return Skirmish(stage);
            GalanganPathTest.TestLockCamera = false;
            stage.World.Suspended = false;
        }

        // Kills real units with the effect clock held, then moves the clock on by hand: every picture shows a known moment.
        private IEnumerator Fall(Stage stage, string name, Vector3 centre, float scale, (string Key, float X)[] line)
        {
            stage.Look(centre, scale, 55f, 0f);
            yield return new WaitForSecondsRealtime(.5f);
            foreach (var (key, x) in line) stage.Spawn(key, 0, centre + Vector3.right * x);
            var watch = Stopwatch.StartNew();
            int[] ids = Array.Empty<int>();
            while (watch.Elapsed.TotalSeconds < 8 && ids.Length < line.Length)
            {
                ids = line.SelectMany(entry => stage.Match.TestIds(entry.Key)).ToArray();
                yield return null;
            }
            if (ids.Length < line.Length) { errors.Add($"{name}: only {ids.Length} units"); yield break; }
            yield return new WaitForSecondsRealtime(1.5f);
            int deaths = 0;
            stage.Match.TestCombatEvent = p => { if (p[2] == "v2_death") { deaths++; Note($"SINEMA {name} death bulk {p[6]} building {p[9]} width {(p.Length > 10 ? p[10] : "-")}"); } };
            stage.Combat.TestAdvance(0f);
            stage.Match.SandboxKill(ids);
            watch.Restart();
            while (deaths < line.Length && watch.Elapsed.TotalSeconds < 6) yield return null;
            if (deaths < line.Length) errors.Add($"{name}: {deaths} deaths");
            // Real time goes on: the snapshot that drops the units arrives now, their models must still stand.
            yield return new WaitForSecondsRealtime(.4f);
            float at = 0f;
            foreach (float moment in new[] { .035f, .1f, .2f, .45f, .9f, 1.8f, 4f, 7f })
            {
                while (at < moment - 1e-4f)     // thrown parts need short steps, as in play
                {
                    float step = Mathf.Min(.05f, moment - at);
                    stage.Combat.TestAdvance(step);
                    at += step;
                    yield return null;
                }
                yield return Capture(stage.World.View, $"sinema-{name}-{moment:0.00}.png");
            }
            Note($"SINEMA {name}: cards {stage.Combat.TestCards()}, models left {stage.Match.TestLeaving()}");
            stage.Combat.TestAdvance(16f);
            stage.Combat.Pause(false);
            stage.Match.TestCombatEvent = null;
            stage.Match.SandboxClear(0);
            yield return new WaitForSecondsRealtime(1.2f);
        }

        private IEnumerator Rockets(Stage stage)
        {
            // Launcher, distance to the shelled ground, half height of the picture.
            (string Key, float Range, float Scale)[] launchers =
            {
                ("artileri_roket_t2_f1", 52f, 19f), ("artileri_roket_t2_f2", 52f, 19f), ("robot_artileri_f2", 40f, 15f),
                ("tank_mbt_t2_f2", 26f, 12f),
            };
            Vector3 centre = new(-356f, 0f, -140f);
            foreach (var (key, range, scale) in launchers)
            {
                if (stage.Match.SandboxCatalog().All(entry => entry.Key != key)) { Note("SINEMA no " + key); continue; }
                stage.Look(centre + Vector3.right * 6f, 20f, 55f, 0f);
                yield return new WaitForSecondsRealtime(.4f);
                stage.Spawn(key, 0, centre);
                yield return new WaitForSecondsRealtime(1.3f);
                stage.Look(centre + Vector3.right * scale * 1.1f, scale, 50f, 0f);
                bool fired = false;
                stage.Match.TestCombatEvent = p => fired |= p[2] == "v2_muzzle" && p[14].StartsWith("roket");
                stage.Match.TestAttackGround(centre + Vector3.right * range, stage.Match.TestIds(key));
                var watch = Stopwatch.StartNew();
                while (!fired && watch.Elapsed.TotalSeconds < 14) yield return null;
                if (!fired) errors.Add(key + " did not launch");
                foreach (float moment in new[] { .03f, .35f, 1.2f, 2.4f, 3.6f })
                {
                    if (!fired) break;
                    while (watch.Elapsed.TotalSeconds < 14 && Moment(stage) < moment) yield return null;
                    yield return Capture(stage.World.View, $"sinema-roket-{key}-{moment:0.00}.png");
                }
                Note($"SINEMA {key}: launched {fired}, cards {stage.Combat.TestCards()}, launches {stage.Combat.TestLaunches()}");
                stage.Match.TestCombatEvent = null;
                started = -1f;
                stage.Match.SandboxClear(0);
                yield return new WaitForSecondsRealtime(1.5f);
            }
        }

        private float started = -1f;
        private float Moment(Stage stage)
        {
            if (started < 0f) started = stage.Combat.Clock;
            return stage.Combat.Clock - started;
        }

        private IEnumerator Skirmish(Stage stage)
        {
            Vector3 centre = new(-348f, 0f, -134f);
            stage.Look(centre, 34f, 55f, 0f);
            yield return new WaitForSecondsRealtime(.5f);
            string[] blue = { "medium_tank_f2", "tank_ringan_f2", "robot_infanteri_f2", "robot_roket_f2", "medium_tank_destroyer_f2" };
            string[] red = { "medium_tank", "heavy_tank", "robot_infanteri", "riot_tank", "robot_roket" };
            for (int i = 0; i < 5; i++)
            {
                stage.Spawn(blue[i], 0, centre + new Vector3(-15f + (i % 2) * -4f, 0f, (i - 2) * 9f));
                stage.Spawn(red[i], 1, centre + new Vector3(15f + (i % 2) * 4f, 0f, (i - 2) * 9f));
            }
            var kinds = new SortedDictionary<string, int>();
            stage.Match.TestCombatEvent = p =>
            {
                string kind = p[2] switch
                {
                    "v2_impact" => $"impact open={(p.Length > 10 ? p[10] : "-")} blast={(p.Length > 11 ? p[11] : "-")}",
                    "rts_benturan" => $"benturan {p[3]} open={(p.Length > 12 ? p[12] : "-")} blast={(p.Length > 13 ? p[13] : "-")}",
                    "v2_hit_unit" => $"hit_unit blast={(p.Length > 13 ? p[13] : "-")}",
                    _ => p[2],
                };
                kinds[kind] = kinds.TryGetValue(kind, out int n) ? n + 1 : 1;
            };
            var watch = Stopwatch.StartNew();
            (float Scale, float Pitch, float Yaw)[] views = { (24f, 55f, 0f), (12f, 48f, 0f), (30f, 55f, 0f), (9f, 42f, 0f) };
            int shot = 0;
            while (watch.Elapsed.TotalSeconds < 13)
            {
                if (shot < 16 && watch.Elapsed.TotalSeconds > 1.6 + shot / 4 * 2.8 + shot % 4 * .16)
                {
                    var (scale, pitch, yaw) = views[shot / 4];
                    stage.Look(centre + Vector3.right * (shot / 4 % 2 == 1 ? 9f : 0f), scale, pitch, yaw);
                    yield return Capture(stage.World.View, $"sinema-perang-{shot++:00}.png");
                }
                else yield return null;
            }
            Note($"SINEMA perang: cards {stage.Combat.TestCards()}, impacts {stage.Combat.TestImpactFx()}");
            foreach (var pair in kinds) Note($"SINEMA {pair.Key} x{pair.Value}");
            stage.Match.TestCombatEvent = null;
            stage.Match.SandboxClear(0);
            stage.Match.SandboxClear(1);
        }
    }
}
#endif
