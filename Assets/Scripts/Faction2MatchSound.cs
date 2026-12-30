using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// What the match tells BattleAudio: who fired which weapon, what was hit and on what, who moves, who works.
    /// The sound of each weapon and unit is looked up in the bank by its Recoil name; one that is not listed falls back
    /// on its size, so nothing new is ever silent.
    /// </summary>
    internal sealed partial class Faction2Match
    {
        private sealed class WeaponSound
        {
            internal string Name;
            internal SoundBank.Sound Fire, Fire2;               // faction 1, faction 2
            internal SoundBank.Sound Ground, Steel, Stone;      // hits: open ground, vehicle or trooper, building
            internal int Salvo = 1;                             // rounds in one burst
            internal float SalvoDelay;
        }

        internal sealed class UnitSound
        {
            internal SoundBank.Sound Idle, Move, Work, Death;
            internal string Select;
            internal float Size;
        }

        private struct Round
        {
            internal WeaponSound Weapon;
            internal bool Whistled;
        }

        private const float ElmoFrame = 30f / 8f;               // Recoil velocity (elmos per frame) to metres per second
        private BattleAudio sound;
        private readonly Dictionary<int, WeaponSound> weaponSounds = new();   // by Recoil weapon def id
        private readonly Dictionary<string, WeaponSound> styleSounds = new(); // captures without WEAPON lines
        private readonly Dictionary<int, Round> rounds = new();               // projectile -> the weapon that fired it
        private SoundBank.Sound siteSound, buildingSound, unitSound, weldSound, whistleSound, rocketFallSound,
            trooperSound, trooperBlastSound, laserSound, chargeSound, heavyChargeSound;
        private WeaponSound laserWeapon;
        private float soundScanned, nextSoundScan, nextAlarm;
        private int saidWinner = -1;

        private void AttachSound(string mapKey)
        {
            sound = BattleAudio.Attach(terrain, mapKey);
            siteSound = SoundBank.Find("bangun_mulai");
            buildingSound = SoundBank.Find("bangun_selesai");
            unitSound = SoundBank.Find("unit_keluar");
            weldSound = SoundBank.Find("las_bangun");
            whistleSound = SoundBank.Find("siul_peluru");
            rocketFallSound = SoundBank.Find("siul_roket");
            trooperSound = SoundBank.Find("mati_prajurit");
            trooperBlastSound = SoundBank.Find("kena_granat_tanah");   // a trooper that explodes: one small, dry blast
            laserSound = SoundBank.Find("laser_penembak");
            (chargeSound, heavyChargeSound) = (SoundBank.Find("railgun_isi"), SoundBank.Find("railgun_berat_isi"));
            laserWeapon = Weapon("laser", new SoundBank.WeaponRow { fire = "laser_penembak", hit = "laser" });
        }

        // ---------------------------------------------------------------- weapons

        // WEAPON|def id|name|reload s|salvo|salvo delay s|damage|style (Tools/recoil_unity_faction2.lua).
        private void SoundWeapon(string[] p)
        {
            if (p[2] == "noweapon") return;     // Recoil's own placeholder
            var row = SoundBank.Weapon(p[2]);
            if (row == null)
            {
                BattleAudio.Missing.Add("weapon " + p[2]);
                row = Guess(p[7], F(p[6]), Mathf.Max(.01f, F(p[3])) / Mathf.Max(1f, F(p[4])));
            }
            var w = weaponSounds[int.Parse(p[1])] = Weapon(p[2], row);
            (w.Salvo, w.SalvoDelay) = (int.Parse(p[4]), F(p[5]));
        }

        // A squad serving one gun fires whole bursts: its last round is known, and the loop must not run past it.
        private readonly Dictionary<int, (int Count, float At)> bursts = new();

        private bool LastOfBurst(int unit, WeaponSound w)
        {
            bursts.TryGetValue(unit, out var burst);
            int count = Time.time - burst.At > w.SalvoDelay * 2.5f ? 1 : burst.Count + 1;
            bursts[unit] = (count, Time.time);
            return count >= w.Salvo;
        }

        private static WeaponSound Weapon(string name, SoundBank.WeaponRow row)
        {
            var w = new WeaponSound
            {
                Name = name, Fire = SoundBank.Find(row.fire), Fire2 = SoundBank.Find(row.fire2),
                Ground = SoundBank.Find("kena_" + row.hit + "_tanah"), Steel = SoundBank.Find("kena_" + row.hit + "_baja"),
                Stone = SoundBank.Find("kena_" + row.hit + "_bangunan")
            };
            w.Fire2 ??= w.Fire;
            w.Ground ??= w.Steel;
            w.Steel ??= w.Ground;
            w.Stone ??= w.Steel;
            return w;
        }

        // A weapon the bank does not know: by its effect style, damage and seconds per shot.
        private static SoundBank.WeaponRow Guess(string style, float damage, float perShot)
        {
            (string fire, string hit) = style switch
            {
                "artileri" => ("artileri_sedang", "artileri"),
                "roket" or "bazooka" => ("bazooka", "roket"),
                "roket_kecil" or "roket_pod" => ("roket_kecil", "roket_kecil"),
                "roket_t2" => ("roket_berat", "roket_berat"),
                "granat" => ("granat", "granat"),
                "laser" => ("laser_penembak", "laser"),
                "rel" => ("railgun", "ringan"),
                "meriam" => perShot < .35f ? ("meriam_otomatis", "ringan") : damage >= 190f ? ("meriam_super", "super")
                    : damage >= 125f ? ("meriam_berat", "berat") : damage >= 60f ? ("meriam_sedang", "sedang") : ("meriam_ringan", "ringan"),
                _ => damage >= 90f ? ("senapan_runduk", "peluru") : perShot < .2f ? ("mg_f1", "peluru") : ("senapan", "peluru")
            };
            return new SoundBank.WeaponRow { fire = fire, hit = hit };
        }

        private bool Hears(Vector3 point) => Spectator || fog == null || fog.InSightAt(point);

        private void SoundShot(string[] p, Unit shooter, int trooper, Vector3 muzzle)
        {
            if (sound == null) return;
            int weapon = int.Parse(p[12]), projectile = int.Parse(p[13]);
            if (!weaponSounds.TryGetValue(weapon, out var w) && !styleSounds.TryGetValue(p[14], out w))
                w = styleSounds[p[14]] = Weapon(p[14], Guess(p[14], p[14] == "kecil" ? 8f : 100f, 1f));
            if (rounds.Count > 5000) rounds.Clear();
            rounds[projectile] = new Round { Weapon = w };
            var fire = shooter?.Definition != null && shooter.Definition.Key.EndsWith("_f2") ? w.Fire2 : w.Fire;
            if (fire == null) { BattleAudio.Missing.Add("fire " + w.Name); return; }
            bool seen = Spectator || shooter != null && shooter.Visible || Hears(muzzle);
            if (!fire.loop) sound.Play(fire, muzzle, 1f, seen);
            else if (seen)
            {
                long key = (long)int.Parse(p[10]) << 20 | (uint)(weapon & 0xfffff);
                sound.Automatic(key, fire, muzzle);
                bool burst = shooter?.Definition != null && (shooter.Definition.CrewGun.Length > 0 || TubeRocketUnits.Contains(shooter.Definition.Key));
                if (burst && LastOfBurst(int.Parse(p[10]), w)) sound.EndAutomatic(key);
            }
        }

        private void SoundLaser(Vector3 from, Vector3 to)
        {
            if (sound == null) return;
            sound.Play(laserSound, from, 1f, Hears(from));
            ClassifyImpactTarget(to, out _, out bool building, out _);
            bool ground = !building && to.y - terrain.SurfaceHeight(to) < .3f;
            sound.Play(ground ? laserWeapon.Ground : building ? laserWeapon.Stone : laserWeapon.Steel, to, 1f, Hears(to));
        }

        // A railgun reaches its target at once: the shot and its hit come together. met: 0 nothing, 1 something solid, 2 open ground.
        private void SoundRail(int weapon, Unit shooter, Vector3 from, Vector3 to, int met, bool stone)
        {
            if (sound == null) return;
            if (!weaponSounds.TryGetValue(weapon, out var w) && !styleSounds.TryGetValue("rel", out w))
                w = styleSounds["rel"] = Weapon("rel", Guess("rel", 160f, 5f));
            if (w.Fire == null) BattleAudio.Missing.Add("fire " + w.Name);
            sound.Play(w.Fire, from, 1f, Spectator || shooter != null && shooter.Visible || Hears(from));
            if (met > 0) sound.Play(met == 2 ? w.Ground : stone ? w.Stone : w.Steel, to, 1f, Hears(to));
        }

        // A slug that goes through a body and flies on.
        private void SoundPierce(int weapon, Vector3 point, bool soldier)
        {
            if (weaponSounds.TryGetValue(weapon, out var w)) sound?.Play(w.Steel, point, soldier ? .5f : 1f, Hears(point));
        }

        // The hum of its capacitors, from the moment the unit script starts to charge them.
        private void SoundCharge(Unit unit)
        {
            if (!unit.Poses.TryGetValue(unit.Rail.Charge, out var charge) || !unit.Poses.TryGetValue(unit.Rail.Gun, out var gun)) return;
            float load = RailGunParts.ChargeOf(charge.Current.Rotation, gun.Current.Rotation);
            if (load > .015f && unit.Rail.Heard <= .015f && unit.Visible)
                sound?.Play(unit.Rail.Heavy ? heavyChargeSound : chargeSound, unit.Rail.Breech.position);
            unit.Rail.Heard = load;
        }

        // One sound per round: Recoil can report the same hit twice (ground effect and unit effect).
        private void SoundHit(int projectile, Vector3 point, bool ground, bool building, bool small)
        {
            if (sound == null) return;
            WeaponSound w;
            if (projectile >= 0)
            {
                if (!rounds.Remove(projectile, out var round)) return;
                w = round.Weapon;
            }
            else
            {
                string style = small ? "kecil" : "meriam";
                if (!styleSounds.TryGetValue(style, out w)) w = styleSounds[style] = Weapon(style, Guess(style, small ? 8f : 60f, 1f));
            }
            sound.Play(ground ? w.Ground : building ? w.Stone : w.Steel, point, 1f, Hears(point));
        }

        // A shell or heavy rocket coming down: heard about a second before it lands.
        private void SoundFlight(int id, string type, Vector3 point, Vector3 velocity)
        {
            if (sound == null || velocity.y >= 0f || !(type is "artileri" or "roket_t2")) return;
            if (!rounds.TryGetValue(id, out var round) || round.Whistled) return;
            float fall = -velocity.y * ElmoFrame;
            float height = point.y - terrain.SurfaceHeight(point);
            if (height > fall * 1.25f) return;
            round.Whistled = true;
            rounds[id] = round;
            Vector3 lands = point + velocity * (ElmoFrame * Mathf.Min(1.2f, height / fall));
            if (Hears(lands)) sound.Play(type == "artileri" ? whistleSound : rocketFallSound, lands);
        }

        private void SoundTrooperDeath(Vector3 point) => sound?.Play(trooperSound, point, 1f, Hears(point));
        private void SoundTrooperBlast(Vector3 point) => sound?.Play(trooperBlastSound, point, .8f, Hears(point));

        private void SoundDeath(Unit unit, Vector3 point, float size, bool building)
        {
            if (sound == null) return;
            var death = unit?.Definition != null ? SoundOf(unit.Definition).Death : null;
            death ??= SoundBank.Find(building ? "mati_bangunan" : size > 1.6f ? "mati_super" : size > 1.1f ? "mati_berat" : "mati_ringan");
            sound.Play(death, point, 1f, Spectator || unit != null && unit.Visible || Hears(point));
        }

        // ---------------------------------------------------------------- units

        private static UnitSound SoundOf(Definition def)
        {
            if (def.Sound != null) return def.Sound;
            var row = SoundBank.Unit(def.Key);
            if (row == null)
            {
                BattleAudio.Missing.Add("unit " + def.Key);
                row = def.Speed <= 0f ? new SoundBank.UnitRow { death = "mati_bangunan", select = "pilih_bangunan" }
                    : def.Squad > 0 || def.InfantryModel.Length > 0
                        ? new SoundBank.UnitRow { death = "mati_prajurit", select = "pilih_regu" }
                        : new SoundBank.UnitRow { idle = "mesin_sedang_diam", move = "mesin_sedang_jalan", death = "mati_sedang", select = "pilih_kendaraan" };
            }
            return def.Sound = new UnitSound
            {
                Idle = SoundBank.Find(row.idle), Move = SoundBank.Find(row.move),
                Work = SoundBank.Find(row.work), Death = SoundBank.Find(row.death), Select = row.select, Size = row.size
            };
        }

        // Ten times a second: engines, machines at work, and whatever was just finished.
        private void SoundScan()
        {
            if (sound == null) return;
            if (units.Count > 0) sound.Begin();
            float now = Time.unscaledTime;
            if (now < nextSoundScan || terrain.Suspended) return;
            float span = Mathf.Clamp(now - soundScanned, .05f, .5f);
            (soundScanned, nextSoundScan) = (now, now + .1f);
            sound.BeginLoops();
            Unit hurt = null;
            foreach (var unit in units.Values)
            {
                var def = unit.Definition;
                var s = def.Sound ?? SoundOf(def);
                bool mobile = def.Speed > 0f;
                Vector3 position = unit.Position;
                float before = unit.SoundBuild;
                unit.SoundBuild = unit.Build;
                if (before < 0f)
                {
                    unit.SoundAt = position;
                    unit.SoundHp = unit.Hp;
                    if (unit.Build < .5f && !mobile && unit.Visible) sound.Play(siteSound, position);
                }
                else if (before < 1f && unit.Build >= 1f && unit.Visible)
                    sound.Play(mobile ? unitSound : buildingSound, position, .7f + .3f * s.Size);
                float speed = Vector2.Distance(Planar(position), Planar(unit.SoundAt)) / span;
                unit.SoundAt = position;
                unit.SoundSpeed = Mathf.Lerp(unit.SoundSpeed, Mathf.Min(speed, 30f), .45f);
                if (!Spectator && unit.Team == 0 && unit.Build >= 1f && unit.Hp < unit.SoundHp - .5f)
                {
                    hurt = unit;
                    Struck(unit);
                }
                unit.SoundHp = unit.Hp;
                if (!unit.Visible || unit.Build < 1f) continue;
                if (!mobile)
                {
                    bool busy = def.Options.Length > 0 && def.Key.StartsWith("pabrik") ? frame - unit.SoundWorked < 10
                        : unit.BuildingCycle == null || unit.BuildingCycle.Active;
                    if (busy) sound.Want(BattleAudio.Loops.Works, unit.Id, s.Work, position, s.Size);
                    continue;
                }
                float pace = Mathf.Clamp01(unit.SoundSpeed / Mathf.Max(.5f, def.Speed / 8f));
                if (s.Move == null) continue;      // squads walk in silence (user 2026-12-22)
                bool rolling = pace > .07f;
                sound.Want(BattleAudio.Loops.Engines, unit.Id, rolling ? s.Move ?? s.Idle : s.Idle ?? s.Move, position,
                    rolling ? .6f + .4f * pace : .7f, rolling ? .9f + .16f * pace : 1f);
            }
            foreach (var (builderId, _, targetId) in pendingBeams)
            {
                if (!units.TryGetValue(builderId, out var worker) || !worker.Visible) continue;
                bool known = units.TryGetValue(targetId, out var target);
                if (known && target.Host != null && !target.Veiled) continue;     // done: it only waits for the lift
                if (worker.Definition.Speed <= 0f) { worker.SoundWorked = frame; continue; }
                Vector3 at = known ? target.Position : worker.Position;
                sound.Want(BattleAudio.Loops.Beams, builderId, weldSound, at, 1f);
            }
            sound.EndLoops();
            if (hurt != null && now > nextAlarm && !SquadTroopers.InView(hurt.Position))
            {
                nextAlarm = now + 28f;
                GameAudio.Ui("ui_diserang");
            }
            if (Hud != null && Hud.Winner != saidWinner)
            {
                if (saidWinner == -1 && Hud.Winner != -1) GameAudio.Ui(Spectator || Hud.Winner == 0 ? "ui_menang" : "ui_kalah");
                saidWinner = Hud.Winner;
            }
        }

        // The player picked something: the kind that makes up most of the selection answers.
        private void SoundSelect()
        {
            if (sound == null || selection.Count == 0) return;
            string answer = null;
            float size = -1f;
            foreach (int id in selection)
            {
                if (!units.TryGetValue(id, out var unit)) continue;
                var s = SoundOf(unit.Definition);
                if (s.Size > size && !string.IsNullOrEmpty(s.Select)) (answer, size) = (s.Select, s.Size);
            }
            if (answer != null) GameAudio.Ui(answer);
        }

        // Check hooks (stage "suara"): a factory makes its cheapest unit, engineers put up their cheapest building.
        internal int[] TestSoundIds(string key, int team) => units.Values.Where(u => u.Team == team && u.Definition.Key == key).Select(u => u.Id).ToArray();
        internal string TestProduce(int factory)
        {
            int option = units.TryGetValue(factory, out var unit)
                ? unit.Definition.Options.Where(definitions.ContainsKey).OrderBy(o => definitions[o].Iron).FirstOrDefault() : 0;
            if (option == 0) return null;
            live.Send($"QUEUE {factory} {option} 1");
            return definitions[option].Key;
        }
        internal string TestRaise(int[] engineers, Vector3 site)
        {
            int option = engineers.Length > 0 && units.TryGetValue(engineers[0], out var unit)
                ? unit.Definition.Options.Where(o => definitions.TryGetValue(o, out var d) && d.Speed == 0f && !d.Key.Contains("ekstraktor"))
                    .OrderBy(o => definitions[o].Iron).FirstOrDefault() : 0;
            if (option == 0) return null;
            foreach (int id in engineers)
                live.Send(FormattableString.Invariant($"BUILD {id} {option} {(site.x + terrain.HalfWidth) * 8f:0.000} {(site.z + terrain.HalfDepth) * 8f:0.000}"));
            return definitions[option].Key;
        }

        // Check hook: totals of this match's sound.
        internal string TestSound() => sound == null ? "no sound"
            : $"played {sound.Played}, refused {sound.Refused}, busiest {sound.Busiest} voices, now {sound.ActiveVoices}, missing [{string.Join(", ", BattleAudio.Missing)}]";
        internal IEnumerable<string> TestWeaponNames() { foreach (var w in weaponSounds.Values) yield return w.Name; }
    }
}
