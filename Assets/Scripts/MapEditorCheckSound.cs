#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Rts.Ui
{
    /// <summary>
    /// Sound check (stage "suara"): both factions fight in the sandbox, then the map alone, movement, a base and a pause
    /// ("suara1"); then close combat, a siege, every kind of death, a finished building, both factories and the end ("suara2").
    /// Records the final mix to Logs/RtsUiCheck/suara-*.wav and lists every sound of the bank that never came up.
    /// </summary>
    internal sealed partial class MapEditorCheck
    {
        private readonly List<float> mix = new();
        private int mixChannels = 2;

        private void Tap(float[] data, int channels)
        {
            lock (mix) { mixChannels = channels; if (mix.Count < 48000 * 2 * 60) mix.AddRange(data); }
        }

        private void StartMix()
        {
            lock (mix) mix.Clear();
            (MixLimiter.Lowest, MixLimiter.Peak) = (1f, 0f);
            MixLimiter.Tap = Tap;
        }

        private void SaveMix(string name)
        {
            MixLimiter.Tap = null;
            float[] data;
            lock (mix) data = mix.ToArray();
            int rate = AudioSettings.outputSampleRate;
            double sum = 0;
            float top = 0f;
            foreach (float v in data) { sum += v * v; top = Mathf.Max(top, Mathf.Abs(v)); }
            using (var file = new BinaryWriter(File.Create(Path.Combine(Folder, name + ".wav"))))
            {
                file.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); file.Write(36 + data.Length * 2);
                file.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); file.Write(16); file.Write((short)1); file.Write((short)mixChannels);
                file.Write(rate); file.Write(rate * mixChannels * 2); file.Write((short)(mixChannels * 2)); file.Write((short)16);
                file.Write(System.Text.Encoding.ASCII.GetBytes("data")); file.Write(data.Length * 2);
                foreach (float v in data) file.Write((short)Mathf.Clamp(Mathf.RoundToInt(v * 32767f), -32768, 32767));
            }
            Note($"SOUND {name}: {data.Length / (float)Mathf.Max(1, rate * mixChannels):0.0} s, rms {Db((float)Math.Sqrt(sum / Mathf.Max(1, data.Length))):0.0} dB, " +
                 $"peak {Db(top):0.0} dB, limiter down to {Db(MixLimiter.Lowest):0.0} dB");
        }

        private static float Db(float v) => 20f * Mathf.Log10(Mathf.Max(v, 1e-6f));

        private void NoteUnheard(string when)
        {
            var silent = SoundBank.All.Where(s => s.Heard == 0 && s.Group != SoundBank.Bus.Ui && !s.key.EndsWith("_ekor")).Select(s => s.key).ToArray();
            var ui = SoundBank.All.Where(s => s.Heard == 0 && s.Group == SoundBank.Bus.Ui).Select(s => s.key).ToArray();
            Note($"SOUND unheard after {when}: {silent.Length} [{string.Join(", ", silent)}] ui [{string.Join(", ", ui)}]");
        }

        private IEnumerator SoundRun(RtsInterface ui)
        {
            bool first = request.stage != "suara2", second = request.stage != "suara1";
            ui.TestStartSandbox(string.IsNullOrEmpty(request.map) ? "puncakedit" : request.map);
            var watch = Stopwatch.StartNew();
            Faction2Match match = null;
            while (watch.Elapsed.TotalSeconds < 120 && (match == null || !match.Loaded))
            {
                match = ui.TestMatch;
                if (match?.LoadError != null) break;
                yield return null;
            }
            if (match == null || !match.Loaded) throw new InvalidOperationException("Sound test could not load: " + match?.LoadError);
            var world = match.GetComponent<GalanganPathTest>();
            var audio = match.GetComponent<BattleAudio>();
            Note($"SOUND bank {SoundBank.All.Count()} sounds, {SoundBank.All.Sum(s => s.Near.Length + s.Far.Length)} clips, output {AudioSettings.outputSampleRate} Hz, " +
                 $"real voices {AudioSettings.GetConfiguration().numRealVoices}, listeners {FindObjectsByType<AudioListener>(FindObjectsInactive.Include).Length}, listener volume {AudioListener.volume:0.00}");
            var weapons = match.TestWeaponNames().ToArray();
            Note($"SOUND weapons {weapons.Length}, not in the bank [{string.Join(", ", weapons.Where(w => SoundBank.Weapon(w) == null))}], units not in the bank " +
                 $"[{string.Join(", ", match.SandboxCatalog().Select(d => d.Key).Where(k => SoundBank.Unit(k) == null))}]");
            GalanganPathTest.TestLockCamera = true;
            float volume = AudioListener.volume;
            AudioListener.volume = 1f;

            var centre = new Vector3(-362f, 0f, -129.5f);
            Vector2 ScreenOf(Vector3 point) { point.y = world.SurfaceHeight(point); var s = world.View.WorldToScreenPoint(point); return new Vector2(s.x, s.y); }
            void Look(Vector3 at, float scale) { match.TestFocus(at); world.TestScale(scale); }
            void Spawn(string key, int team, Vector3 point)
            {
                var entry = match.SandboxCatalog().FirstOrDefault(d => d.Key == key);
                if (entry.Key == null) { Note("SOUND no unit " + key); return; }
                match.ArmSpawn(entry.Id, team, 1);
                match.Click(ScreenOf(point), false, false);
                match.Click(ScreenOf(point), true, false);
            }

            if (first)
            {
                // 1. Every armed unit of both factions: short ranges in front, artillery behind.
                Look(centre, 62f);
                yield return new WaitForSecondsRealtime(1f);
                int Row(string k) => k.Contains("artileri") ? 3 : k.Contains("infanteri") || k.Contains("raider") || k.Contains("anti_swarm") || k.Contains("roket") || k.Contains("elite") ? 0
                    : k.Contains("robot") || k.Contains("riot") || k.Contains("ringan") || k.Contains("pengintai") ? 1 : 2;
                var fighters = match.SandboxCatalog().Where(d => d.Mobile && !d.Key.Contains("insinyur")).Select(d => d.Key).OrderBy(k => k).ToArray();
                for (int side = 0; side < 2; side++)
                    foreach (var row in fighters.Where(k => k.EndsWith("_f2") == (side == 1)).GroupBy(Row))
                    {
                        var keys = row.ToArray();
                        for (int i = 0; i < keys.Length; i++)
                            Spawn(keys[i], side, centre + new Vector3((side == 0 ? -1f : 1f) * new[] { 9f, 17f, 27f, 44f }[row.Key], 0f, (i - (keys.Length - 1) * .5f) * 9f));
                        yield return null;
                    }
                for (int side = 0; side < 2; side++) Spawn(side == 0 ? "menara_pertahanan" : "menara_pertahanan_f2", side, centre + new Vector3(side == 0 ? -20f : 20f, 0f, 42f));
                Look(centre, 40f);
                StartMix();
                for (int i = 0; i < 6; i++) { yield return new WaitForSecondsRealtime(4f); if (i == 1) yield return ScreenShot("suara-laga.png"); }
                SaveMix("suara-pertempuran");
                Note("SOUND battle " + match.TestSound());
                // The same battle from high up, then from a corner of the map.
                Look(centre, 210f); StartMix(); yield return new WaitForSecondsRealtime(7f); SaveMix("suara-dari-jauh");
                Look(new Vector3(300f, 0f, 300f), 47f); StartMix(); yield return new WaitForSecondsRealtime(7f); SaveMix("suara-seberang-peta");
                Look(centre, 47f);
                yield return new WaitForSecondsRealtime(9f);
                NoteUnheard("the battle");
                Note("SOUND battle end " + match.TestSound());

                // 2. The map alone: near the ground, then high up.
                match.SandboxClear(0); match.SandboxClear(1);
                yield return new WaitForSecondsRealtime(9f);
                Look(centre, 30f); StartMix(); yield return new WaitForSecondsRealtime(12f); SaveMix("suara-suasana");
                Look(centre, 300f); yield return new WaitForSecondsRealtime(2.5f); StartMix(); yield return new WaitForSecondsRealtime(5f); SaveMix("suara-suasana-tinggi");

                // 3. Movement: a tank column, robots, squads.
                Look(centre, 40f);
                var movers = new[] { "medium_tank", "heavy_tank", "tank_mbt_t2_f1", "tank_ringan_f2", "pengintai", "robot_penyerbu", "robot_assault_t2_f2", "robot_raider", "robot_anti_swarm_f2", "robot_infanteri", "robot_roket_f2", "robot_insinyur", "tank_insinyur_f2" };
                for (int i = 0; i < movers.Length; i++) Spawn(movers[i], 0, centre + new Vector3(-24f - 9f * (i / 5), 0f, (i % 5 - 2) * 9f));
                yield return new WaitForSecondsRealtime(2f);
                StartMix(); yield return new WaitForSecondsRealtime(3f); SaveMix("suara-diam");
                match.TestSelectAll();
                var ids = movers.SelectMany(k => match.TestIds(k)).ToArray();
                match.TestMove(centre + new Vector3(30f, 0f, 0f), ids);
                Look(centre, 28f);
                yield return new WaitForSecondsRealtime(1.5f);
                StartMix(); yield return new WaitForSecondsRealtime(9f); SaveMix("suara-gerak");
                Note("SOUND movement " + match.TestSound());

                // 4. A base: every building, then an engineer at work.
                match.SandboxClear(0);
                yield return new WaitForSecondsRealtime(4f);
                Look(centre, 62f);
                var base_ = match.SandboxCatalog().Where(d => !d.Mobile && !d.Key.StartsWith("menara") && !d.Key.EndsWith("_f2")).Select(d => d.Key).ToArray();
                for (int i = 0; i < base_.Length; i++) Spawn(base_[i], 0, centre + new Vector3((i % 4 - 1.5f) * 34f, 0f, (i / 4 - 1f) * 32f));
                yield return new WaitForSecondsRealtime(2.5f);
                StartMix();
                for (int i = 0; i < base_.Length; i++) { Look(centre + new Vector3((i % 4 - 1.5f) * 34f, 0f, (i / 4 - 1f) * 32f), 22f); yield return new WaitForSecondsRealtime(1.3f); }
                SaveMix("suara-pangkalan");
                Look(centre, 62f);
                var yard = centre + new Vector3(0f, 0f, -64f);
                Spawn("robot_insinyur", 0, yard);
                yield return new WaitForSecondsRealtime(1.5f);
                var (built, site) = match.TestBuild();
                Look(built != null ? site : yard, 26f);
                yield return new WaitForSecondsRealtime(4f);
                StartMix(); yield return new WaitForSecondsRealtime(6f); SaveMix("suara-membangun");
                Note($"SOUND building {built}: {match.TestConstruction()}; {match.TestSound()}");

                // 5. Pause: the battle falls silent, the interface does not.
                match.SetPaused(true);
                yield return new WaitForSecondsRealtime(.6f);
                StartMix(); yield return new WaitForSecondsRealtime(1.5f); SaveMix("suara-jeda");
                foreach (var s in SoundBank.All.Where(s => s.Group == SoundBank.Bus.Ui).ToArray()) { GameAudio.Ui(s.key); }
                StartMix();
                foreach (var s in SoundBank.All.Where(s => s.Group == SoundBank.Bus.Ui).OrderBy(s => s.key).ToArray()) { s.NextAt = 0f; GameAudio.Ui(s.key); yield return new WaitForSecondsRealtime(s.key is "ui_menang" or "ui_kalah" ? 2f : .7f); }
                SaveMix("suara-tombol");
                match.SetPaused(false);
            }
            if (second)
            {
                WaitForSecondsRealtime Wait(float seconds) => new(seconds);
                string DeathOf(string key) => SoundBank.Unit(key)?.death ?? "";
                var all = match.SandboxCatalog().OrderBy(d => d.Key).ToArray();
                match.SandboxClear(0); match.SandboxClear(1);
                yield return Wait(2f);

                // 6. Close combat: everything with a machine gun or a fast cannon.
                Look(centre, 62f);
                var left = new[] { "medium_tank", "riot_tank", "heavy_tank", "pengintai", "tank_ringan", "robot_infanteri" };
                var right = new[] { "medium_tank_f2", "robot_riot_f2", "heavy_tank_f2", "pengintai_f2", "robot_penyerbu_f2", "robot_infanteri_f2" };
                for (int i = 0; i < left.Length; i++) { Spawn(left[i], 0, centre + new Vector3(-8f, 0f, (i - 2.5f) * 9f)); Spawn(right[i], 1, centre + new Vector3(8f, 0f, (i - 2.5f) * 9f)); }
                Look(centre, 34f);
                StartMix(); yield return Wait(12f); SaveMix("suara-jarak-dekat");
                match.SandboxClear(0); match.SandboxClear(1);
                yield return Wait(3f);

                // 7. A siege: every weapon on buildings.
                Look(centre, 62f);
                var towers = all.Where(d => !d.Mobile && d.Key.EndsWith("_f2") && !d.Key.StartsWith("menara") && !d.Key.StartsWith("inti")).Select(d => d.Key).Take(5).ToArray();
                for (int i = 0; i < towers.Length; i++) Spawn(towers[i], 1, centre + new Vector3(16f, 0f, (i - 2f) * 22f));
                var infantry = new[] { "robot_roket", "elite_anti_tank_f1", "robot_sniper_t2_f1" };
                for (int i = 0; i < infantry.Length; i++) Spawn(infantry[i], 0, centre + new Vector3(-2f, 0f, (i - 1f) * 22f));
                var guns = all.Where(d => d.Mobile && !d.Key.EndsWith("_f2") && !d.Key.Contains("insinyur") && !infantry.Contains(d.Key)).Select(d => d.Key).ToArray();
                for (int i = 0; i < guns.Length; i++) Spawn(guns[i], 0, centre + new Vector3(-8f - 11f * (i % 3), 0f, (i / 3 - guns.Length / 6f) * 11f));
                Look(centre, 42f);
                StartMix();
                yield return Wait(2f);
                foreach (string key in infantry) match.TestAttack(key, towers[2]);
                yield return Wait(12f);
                SaveMix("suara-kepung");
                Note("SOUND siege " + match.TestSound());
                match.SandboxClear(0); match.SandboxClear(1);
                yield return Wait(3f);

                // 8. One of every kind of death, one after the other.
                Look(centre, 62f);
                var victims = all.Where(d => DeathOf(d.Key) is not ("" or "mati_inti")).GroupBy(d => DeathOf(d.Key)).Select(g => g.First().Key).ToArray();
                Vector3 Plot(int i) => centre + new Vector3((i % 4 - 1.5f) * 34f, 0f, (i / 4 - 1f) * 32f);
                for (int i = 0; i < victims.Length; i++) Spawn(victims[i], 0, Plot(i));
                yield return Wait(2.5f);
                StartMix();
                for (int i = 0; i < victims.Length; i++)
                {
                    Look(Plot(i), 34f);
                    yield return Wait(.6f);
                    match.SandboxKill(match.TestSoundIds(victims[i], 0));
                    yield return Wait(2.4f);
                }
                SaveMix("suara-hancur");
                Note("SOUND deaths [" + string.Join(", ", victims.Select(v => v + " " + DeathOf(v))) + "]");

                // 9. Engineers: a building from the first plate to the last.
                Look(centre, 62f);
                for (int i = 0; i < 4; i++) Spawn("robot_insinyur", 0, centre + new Vector3(-6f + 4f * i, 0f, -6f));
                yield return Wait(1.5f);
                var crew = match.TestSoundIds("robot_insinyur", 0);
                Look(centre, 40f);
                string raised = match.TestRaise(crew, centre + new Vector3(0f, 0f, 14f));
                var done = SoundBank.Find("bangun_selesai");
                int before = done.Heard;
                StartMix();
                for (float t = 0f; t < 45f && done.Heard == before; t += .5f) yield return Wait(.5f);
                yield return Wait(2f);
                SaveMix("suara-bangunan-jadi");
                Note($"SOUND raised {raised}: finished {done.Heard > before}");

                // 10. Both kinds of factory at work until a unit rolls out.
                match.SandboxClear(0);
                yield return Wait(2f);
                Look(centre, 62f);
                var plants = all.Where(d => d.Key.StartsWith("pabrik")).GroupBy(d => SoundBank.Unit(d.Key)?.work).Select(g => g.First().Key).ToArray();
                for (int i = 0; i < plants.Length; i++) Spawn(plants[i], 0, centre + new Vector3((i - .5f) * 44f, 0f, 0f));
                yield return Wait(2f);
                var made = plants.Select(p => p + " -> " + match.TestSoundIds(p, 0).Select(match.TestProduce).FirstOrDefault()).ToArray();
                Look(centre, 40f);
                var rolled = SoundBank.Find("unit_keluar");
                before = rolled.Heard;
                yield return Wait(2f);
                StartMix(); yield return Wait(8f); SaveMix("suara-pabrik");
                for (float t = 0f; t < 40f && rolled.Heard == before; t += .5f) yield return Wait(.5f);
                Note($"SOUND factories [{string.Join(", ", made)}]: unit out {rolled.Heard > before}");

                // 11. The sliders of the settings page: without effects only the air is left, without both nothing.
                var (effects, ambience) = (BattleAudio.EffectsVolume, BattleAudio.AmbienceVolume);
                BattleAudio.EffectsVolume = 0f;
                yield return Wait(.5f); StartMix(); yield return Wait(2f); SaveMix("suara-efek-nol");
                BattleAudio.AmbienceVolume = 0f;
                yield return Wait(.5f); StartMix(); yield return Wait(1.5f); SaveMix("suara-semua-nol");
                (BattleAudio.EffectsVolume, BattleAudio.AmbienceVolume) = (effects, ambience);

                // 12. The player's core falls: its death, then the verdict.
                var core = match.TestSoundIds("inti_komando", 0).Concat(match.TestSoundIds("inti_komando_f2", 0)).ToArray();
                if (core.Length > 0) Look(match.TestPosition(core[0]), 40f);
                yield return Wait(1f);
                match.SandboxClear(0);
                StartMix(); match.SandboxKill(core); yield return Wait(9f); SaveMix("suara-inti-jatuh");
                Note($"SOUND core {core.Length}, winner {match.Hud?.Winner}");
            }
            NoteUnheard("the whole run");
            Note("SOUND end " + match.TestSound());
            AudioListener.volume = volume;
            GalanganPathTest.TestLockCamera = false;
        }
    }
}
#endif
