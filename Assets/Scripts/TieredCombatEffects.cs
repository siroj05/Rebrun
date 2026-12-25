using System;
using System.Collections.Generic;
using UnityEngine;
using Random = System.Random;

namespace Rts.Ui
{
    /// <summary>
    /// Every shot, hit and death with the recorded simulations of SmokeCards (2026-12-24, shown first in Blender:
    /// blender-assets/efek/efek-tempur-3/Demo-Efek-Sinematik; sizes and places are the ones of that demo). The user asked for
    /// the look of Company of Heroes 2: a white-hot flash, contrasting fire, dark smoke that thins out, orange light in the air.
    /// Ground explosions come in five sizes with three variations each; the size follows the weapon: blastOf in
    /// Tools/recoil_unity_faction2_fx.lua. Vehicles blow up in three sizes, buildings come down in their own dust.
    /// </summary>
    internal sealed partial class CombatEffects
    {
        private sealed class BlastLight
        {
            internal Light Source;
            internal SmokeCards.Clip Clip;
            internal Vector3 Anchor;
            internal float Born, Rate, Scale, Yaw, Mirror, Peak;
        }

        private struct Launcher
        {
            internal Vector3 Point;
            internal float Last;
            internal int Rounds;
        }

        private const int MaxBlastLights = 6;
        private const float FirstPuff = 1.2f;    // metres a rocket flies before it leaves the first piece of its smoke
        private const float RapidFlash = 1.9f;   // autocannon: a large machine-gun flash per round
        private static readonly Vector4 FlameHalo = new(1f, .30f, .055f), RedHalo = new(1f, .10f, .04f), TealHalo = new(.10f, 1.25f, 1.55f),
            RedFlame = new(1f, .2f, .1f, 1f);
        private static readonly Color TealLight = new(.25f, .92f, 1f);
        // Cannon by class (T1 light .. T4 Tech 2): size, 1 = the recorded gun (3 m of flame, 2.2 m above the ground), and its light.
        private static readonly (float Size, float Peak, float Range, float Life, Color Colour)[] Cannons =
        {
            (.80f, 20f, 7f, .11f, new Color(1f, .70f, .24f)), (.88f, 34f, 10f, .14f, new Color(1f, .60f, .16f)),
            (1.0f, 50f, 13.5f, .18f, new Color(1f, .54f, .12f)), (1.25f, 70f, 18f, .23f, new Color(1f, .48f, .10f)),
        };
        // Rockets by projectile style (3 to 10): size of the launch, of the smoke tail, and the launch light.
        private static readonly (float Launch, float Tail, float Peak)[] Rockets =
        {
            (.50f, .80f, 36f), (.35f, .50f, 24f), (.92f, 1.10f, 60f), (.40f, .70f, 44f), (.50f, .75f, 32f), (.60f, .80f, 42f), (.90f, 1.05f, 60f),
            (.72f, .70f, 44f),
        };
        // Hits by explosion size (1 to 5).
        private static readonly float[] HullHits = { .6f, .6f, .8f, 1f, 1.2f, 1.5f }, WallHits = { .55f, .55f, .75f, .95f, 1.15f, 1.4f };

        private SmokeCards cards;
        private SmokeCards.Clip[] groundClips, bulletClips, rifleClips, sparkClips, hullClips, wallClips, deathClips, collapseClips, tailClips, hazeClips;
        private SmokeCards.Clip cannonClip, highCannonClip, rocketClip, fireClip;
        private readonly List<BlastLight> blastLights = new();
        private readonly Launcher[] launchers = new Launcher[8];
        private readonly float[] hazes = new float[8];      // when each drifting haze is gone
        private int lastVariation, blastSerial;

        /// <summary>Editor check: every ground hit, with the blast code Recoil sent (tier * 10 + variation).</summary>
        internal Action<Vector3, int> TestGroundHit;

        /// <summary>The time all effects run on; it stands still while the game is paused.</summary>
        internal float Clock => clock;
        /// <summary>False: the recordings are missing and the older atlases are used.</summary>
        internal bool Recorded => cards != null;

        private void LoadCards()
        {
            cards = SmokeCards.Load();
            string missing = cards == null ? "CombatFx/efek3" : null;
            SmokeCards.Clip One(string name)
            {
                SmokeCards.Clip clip = cards?.Find(name);
                if (clip == null) missing ??= name;
                return clip;
            }
            SmokeCards.Clip[] Set(string name, int count)
            {
                var set = new SmokeCards.Clip[count];
                for (int i = 0; i < count; i++) set[i] = One(name + (i + 1));
                return set;
            }
            SmokeCards.Clip[] Join(params SmokeCards.Clip[][] sets)
            {
                var all = new List<SmokeCards.Clip>();
                foreach (var set in sets) all.AddRange(set);
                return all.ToArray();
            }
            groundClips = Join(Set("tanah1-", 3), Set("tanah2-", 3), Set("tanah3-", 3), Set("tanah4-", 3), Set("tanah5-", 3));
            deathClips = Join(Set("hancur-kecil-", 2), Set("hancur-", 2), Set("hancur-besar-", 2));
            (bulletClips, rifleClips, sparkClips) = (Set("peluru", 3), Set("senapan", 3), Set("percik", 3));
            (hullClips, wallClips, collapseClips) = (Set("tembus", 2), Set("tembok", 2), Set("runtuh", 2));
            (tailClips, hazeClips) = (Set("ekor", 2), Set("kabut", 2));
            (cannonClip, highCannonClip, rocketClip, fireClip) = (One("meriam"), One("meriam2"), One("roket"), One("asap1"));
            if (missing == null) return;
            Debug.LogWarning($"Missing {missing} (recorded shots, hits and explosions): the older atlases are used.");
            cards?.Dispose();
            cards = null;
        }

        private float AboveGround(Vector3 point) => Mathf.Max(0f, point.y - terrain.SurfaceHeight(point));

        // ---------------------------------------------------------------- shots

        /// <summary>Everything at the barrel when a round leaves it. smoke: 1 = full gun smoke, less for guns that fire in turn.</summary>
        private void Discharge(int type, string style, Vector3 point, Vector3 direction, float scale, int seed, float smoke,
            int cannonTier, bool rapid, float light, Vector3? vent)
        {
            var r = new Random(seed);
            Vector3 aim = direction.sqrMagnitude > 1e-4f ? direction.normalized : Vector3.forward;
            Vector3 flat = new(aim.x, 0f, aim.z);
            flat = flat.sqrMagnitude > 1e-4f ? flat.normalized : Vector3.forward;
            float height = AboveGround(point);
            if (type >= 3) { LaunchRocket(type, point, flat, height, scale, r, vent); return; }
            int tier = cannonTier is >= 1 and <= 4 ? cannonTier - 1 : type == 2 ? 2 : scale < .78f ? 0 : scale > 1.25f ? 2 : 1;
            if (type == 1 || rapid)
            {
                bool red = style == "smg_merah";
                float rifle = red || style == "smg_biru" ? .95f : Mathf.Clamp(Mathf.Max(.42f, scale) / .42f * 1.15f, 1.05f, 1.65f);
                float flash = rapid ? RapidFlash : .92f * rifle;
                var manner = new SmokeCards.Manner(.7f) { Smoke = Mathf.Clamp(.35f + .5f * smoke, .35f, .85f), Pull = .5f, Far = true };
                if (red) (manner.Tint, manner.Glow) = (RedFlame, RedHalo);
                cards.Fire(rifleClips[r.Next(3)], point, aim, height, flash * Range(r, .9f, 1.12f), 1f, ImpactStart, manner, terrain.View);
                IlluminateRifle(point + aim * (.25f * flash), flash, red ? RifleRedLight : new Color(1f, .60f, .16f), light);
                if (rapid) { testCannonShots[tier]++; return; }
                SpawnCasing(point, aim, rifle, r);
                testRifleShots++;
                return;
            }
            var cannon = Cannons[tier];
            // Guns high above the ground (towers, walkers) and raised barrels sweep no dust off it.
            bool high = height > 2.225f * cannon.Size + .9f || aim.y > .3f;
            cards.Fire(high ? highCannonClip : cannonClip, point, aim, height, cannon.Size * Range(r, .95f, 1.06f), Range(r, .95f, 1.06f),
                ImpactStart, new SmokeCards.Manner(1.3f) { Smoke = Mathf.Lerp(.5f, 1f, smoke), Pull = .8f }, terrain.View);
            IlluminateBazooka(point + flat * (.65f + .35f * tier), cannon.Peak, cannon.Range, cannon.Life, cannon.Colour);
            testCannonShots[tier]++;
        }

        // vent: a launcher with a nozzle at its rear (Bazooka F2). The fire comes out there and only a small flash at the muzzle
        // (blender-assets/regu-bazooka-f2/semburan.py); the other launchers blow out both ends from the muzzle.
        private void LaunchRocket(int type, Vector3 point, Vector3 flat, float height, float scale, Random r, Vector3? vent)
        {
            var (size, _, peak) = Rockets[type - 3];
            if (vent != null)
            {
                cards.Fire(highCannonClip, point, flat, height, .30f, 1f, ImpactStart, new SmokeCards.Manner(.8f) { Smoke = .7f, Pull = .4f }, terrain.View);
                IlluminateBazooka(point + flat * .35f, 16f, 4.5f, .12f, new Color(1f, .58f, .14f));
                (point, height) = (vent.Value, AboveGround(vent.Value));
            }
            if (type == 7) size *= Mathf.Clamp(scale, .75f, 1.25f);
            // Rockets of one salvo leave through the smoke of those before them: the later ones add less.
            int slot = 0;
            for (int i = 0; i < launchers.Length; i++)
            {
                if (clock - launchers[i].Last < .8f && (launchers[i].Point - point).sqrMagnitude < 30f) { slot = i; break; }
                if (launchers[i].Last < launchers[slot].Last) slot = i;
            }
            ref Launcher launcher = ref launchers[slot];
            bool salvo = clock - launcher.Last < .8f && (launcher.Point - point).sqrMagnitude < 30f;
            launcher = new Launcher { Point = point, Last = clock, Rounds = salvo ? launcher.Rounds + 1 : 0 };
            float smoke = Mathf.Lerp(1f, .5f, launcher.Rounds / 8f) * (launcher.Rounds % 2 == 0 ? 1f : .75f);
            float glow = Mathf.Lerp(1.2f, .45f, launcher.Rounds / 3f);     // or the glows of a fast salvo add up to one orange disc
            cards.Fire(rocketClip, point, flat, height, size * Range(r, .95f, 1.05f), Range(r, .95f, 1.06f), ImpactStart,
                new SmokeCards.Manner(glow) { Smoke = smoke, Pull = vent != null ? 0f : 1f }, terrain.View);
            Vector3 back = point - flat * ((vent != null ? 1f : 2.6f) * size);
            back.y = Mathf.Max(terrain.SurfaceHeight(back) + .8f, point.y - 1.2f * size);
            IlluminateBazooka(back, peak, 5f + 9f * size, .22f, new Color(1f, .50f, .10f));
            if (type is 6 or 10) testBazookaShots++;
            else if (type == 7) testPodRocketShots++;
            else if (type == 8) testArtF2Shots++;
        }

        // The recorded smoke behind a rocket: one piece every two metres, left where the nozzle was when it passed.
        private void SmokeTrail(ref Flight state, Vector3 point, float length, float now)
        {
            Vector3 way = (point - state.Previous) / length;
            float own = state.Style == 7 && state.Scale > .1f ? state.Scale : 1f, size = Rockets[state.Style - 3].Tail * own;
            float behind = (bodies[state.Style]?.Length ?? 0f) * own * .92f, flown = state.Flown + length;
            while (state.Smoked + behind < flown)
            {
                float moment = Mathf.Clamp01((state.Smoked + behind - state.Flown) / length);
                Vector3 at = point - way * (flown - state.Smoked)
                    + new Vector3(Range(dustRandom, -.05f, .05f), Range(dustRandom, -.05f, .05f), Range(dustRandom, -.05f, .05f)) * size;
                cards.Trail(tailClips[state.Puffs++ & 1], at, way, AboveGround(at), size * Range(dustRandom, .95f, 1.25f),
                    Mathf.Lerp(state.Passed, now, moment), new SmokeCards.Manner(0f) { Smoke = .92f }, terrain.View);
                state.Smoked += 2.1f * size;
            }
        }

        // ---------------------------------------------------------------- hits

        /// <summary>Shell, rocket or bullet on open ground. blast = tier * 10 + variation (0 = any), 0 = bullet.
        /// False: the recorded cards are missing.</summary>
        internal bool GroundHit(Vector3 point, int blast, int seed)
        {
            if (cards == null) return false;
            TestGroundHit?.Invoke(point, blast);
            GroundBurst(point, blast, new Random(unchecked(seed * 7919 + blastSerial++)), 0f);
            return true;
        }

        private void GroundBurst(Vector3 point, int blast, Random r, float pull)
        {
            point.y = terrain.SurfaceHeight(point);
            int tier = Mathf.Clamp(blast / 10, 0, 5), variation = blast % 10 - 1;
            if (variation is < 0 or > 2) variation = lastVariation = (lastVariation + 1 + r.Next(2)) % 3;
            if (tier == 0)
            {
                cards.Explode(bulletClips[variation], point, 0f, Range(r, 1f, 1.5f), Range(r, .94f, 1.06f), ImpactStart, Range(r, -5f, 5f),
                    new SmokeCards.Manner(0f) { Far = true, Pull = pull }, terrain.View);
                return;
            }
            Burst(groundClips[(tier - 1) * 3 + variation], point, 0f, Range(r, .94f, 1.07f), 4f, r,
                new SmokeCards.Manner(1.3f) { Far = tier == 1, Pull = pull }, Vector3.zero);
            if (tier >= 3 && r.NextDouble() < .35) Haze(point, 4f, r);
        }

        /// <summary>A round that strikes something. vehicle: its visible parts, null for a building or a soldier. An armoured
        /// trooper gives its parts too (trooper): bullets strike the same sparks off it, a shell bursts at its feet.</summary>
        private void Struck(ImpactClass kind, Vector3 point, Vector3 normal, Vector3 incoming, int blast, bool building,
            Dictionary<string, Transform> vehicle, bool trooper, Random r)
        {
            int tier = Mathf.Clamp(blast / 10, 0, 5);
            if (tier == 0) tier = kind switch { ImpactClass.Artileri => 4, ImpactClass.Meriam => 3, ImpactClass.Roket => 2, _ => 0 };
            bool bullet = kind == ImpactClass.Senapan;
            if (trooper && !bullet) vehicle = null;
            if (vehicle != null && !building) ScoutHit(vehicle, ref point, incoming, ref normal, bullet ? .62f : .7f + .15f * tier, r, trooper);
            float height = AboveGround(point);
            if (bullet && building)
                cards.Explode(bulletClips[r.Next(3)], point, height, Range(r, 1.1f, 1.6f), 1f, ImpactStart, Range(r, -12f, 12f),
                    new SmokeCards.Manner(0f) { Far = true, Pull = 1.5f }, terrain.View);
            else if (bullet)
                cards.Explode(sparkClips[r.Next(3)], point, height, vehicle != null ? Range(r, 1.5f, 2.1f) : Range(r, .9f, 1.3f), 1f, ImpactStart,
                    Range(r, -25f, 25f), new SmokeCards.Manner(.8f) { Far = true, Pull = 1.2f }, terrain.View);
            else if (building)
            {
                float size = WallHits[tier] * Range(r, .93f, 1.07f);
                Burst(wallClips[r.Next(2)], point, height, size, 8f, r, new SmokeCards.Manner(1.3f) { Pull = 3.5f }, normal);
                // ahead: the pieces are already on their way, up to that many metres, or they show as one black dot on the flash.
                Spray(debris, r, point + normal * .3f, 8 + 6 * tier, 3f, 7f + 1.6f * tier, .05f, .11f + .05f * tier, .6f, 1.5f,
                    ConcreteDebris, (normal + Vector3.up).normalized, -.1f, .9f, ahead: .5f + .3f * tier);
            }
            else if (vehicle == null && height < 2.2f) GroundBurst(point, Mathf.Max(tier, 1) * 10, r, 1f);     // at a soldier's feet
            else
            {
                float size = HullHits[tier] * (kind == ImpactClass.Roket ? 1.1f : 1f) * Range(r, .93f, 1.07f);
                Burst(hullClips[r.Next(2)], point, height, size, 12f, r, new SmokeCards.Manner(1.3f) { Pull = 2.4f }, normal * .7f);
                // A heavy shell from above also throws up the ground around the hull.
                if (kind == ImpactClass.Artileri) GroundBurst(point, tier * 10 + 1, r, 2.5f);
            }
        }

        // One recorded explosion or hit with the light of its fire. lamp: from the contact point to the middle of the light.
        private void Burst(SmokeCards.Clip clip, Vector3 point, float height, float scale, float lean, Random r, in SmokeCards.Manner manner, Vector3 lamp)
        {
            float rate = Range(r, .95f, 1.06f);
            cards.Explode(clip, point, height, scale, rate, ImpactStart, Range(r, -lean, lean), manner, terrain.View);
            Lamp(clip, point + lamp, scale, rate);
        }

        // Faint dust that keeps drifting where heavy rounds fall and vehicles burn.
        private void Haze(Vector3 point, float spread, Random r)
        {
            int slot = Array.FindIndex(hazes, end => clock >= end);
            if (slot < 0) return;
            hazes[slot] = clock + hazeClips[0].End;
            point += new Vector3(Range(r, -spread, spread), 0f, Range(r, -spread, spread));
            point.y = terrain.SurfaceHeight(point);
            cards.Explode(hazeClips[r.Next(2)], point, 0f, Range(r, 1.9f, 2.4f), 1f, ImpactStart + .3f, 0f,
                new SmokeCards.Manner(0f) { Smoke = .34f }, terrain.View);
        }

        // ---------------------------------------------------------------- deaths

        /// <summary>Explosion of a vehicle or robot: class (0 small, 1 medium, 2 big), size of the recording, radius of the scorch (m).
        /// bulk: footprint sent by Recoil (squares / 3); size: width of the model, scout = 1.</summary>
        internal static (int Class, float Scale, float Scorch) DeathOf(float bulk, float size)
        {
            int kind = bulk <= .75f ? 0 : bulk <= 1.2f ? 1 : 2;
            float scale = kind switch
            {
                0 => Mathf.Clamp(Mathf.Sqrt(size), .62f, 1.08f),
                1 => Mathf.Clamp(.8f + .12f * size, .9f, 1.1f),
                _ => Mathf.Clamp(.72f + .12f * size, .85f, 1.05f),
            };
            return (kind, scale, scale * (kind == 0 ? 2.3f : kind == 1 ? 3.4f : 5.2f));
        }

        private void UnitBlast(Vector3 point, float bulk, float size, bool energy, Random r)
        {
            var (kind, scale, _) = DeathOf(bulk, size);
            Burst(deathClips[kind * 2 + r.Next(2)], point, 0f, scale, 3f, r,
                new SmokeCards.Manner(1.3f) { Pull = kind == 0 ? 1.4f : kind == 1 ? 2f : 3.3f }, Vector3.zero);
            if (kind > 0)
            {
                Burn(point, scale * (kind == 1 ? 1.25f : 1.7f), .4f, Range(r, 7f, 9.5f) + kind, 1f, r);
                Haze(point, 3f, r);
            }
            if (!energy) return;
            // Faction 1 Tech 2 machines carry the secret energy core: its teal flash outshines the fuel for a moment.
            float core = Mathf.Clamp(size, .8f, 2.2f);
            cards.Shine(point + Vector3.up * (1.3f * core), 5.5f * core, TealHalo, ImpactStart, .6f);
            IlluminateBazooka(point + Vector3.up * (1.6f * core), 80f, 9f * core, .55f, TealLight, ground: false);
        }

        /// <summary>Size and speed of a building's fall, shared with the model that sinks into the dust (Faction2Match).</summary>
        internal static (float Scale, float Rate) CollapseOf(float footprint)
        {
            float scale = Mathf.Clamp(footprint / 16f, .38f, 1.5f);
            return (scale, Mathf.Clamp(1f / Mathf.Sqrt(scale), 1f, 1.5f));
        }

        private void Collapse(Vector3 point, float footprint, int seed)
        {
            var r = new Random(seed);
            var (scale, rate) = CollapseOf(footprint);
            SmokeCards.Clip clip = collapseClips[r.Next(2)];
            cards.Explode(clip, point, 0f, scale, rate, ImpactStart, 0f, new SmokeCards.Manner(1.3f) { Pull = 4f * scale }, terrain.View);
            Lamp(clip, point, scale, rate);
            Chunks(point + Vector3.up * (1.6f * scale), scale, r, Mathf.RoundToInt(110f * Mathf.Clamp(scale, .4f, 1.2f)), .28f * footprint, .95f);
            float turn = Range(r, 0f, 360f);
            for (int i = 0; i < 3; i++)
            {
                Vector3 at = point + Quaternion.Euler(0f, turn + i * 120f + Range(r, -25f, 25f), 0f) * Vector3.forward * (footprint * Range(r, .14f, .24f));
                Burn(at, new[] { 1.45f, 1.1f, .8f }[i] * Mathf.Clamp(scale, .5f, 1.2f), (1.33f + .3f * i) / rate, Range(r, 8f, 12f), 1.6f, r);
            }
            Haze(point, footprint * .2f, r);
        }

        /// <summary>A small burst inside the suit of one armoured trooper. Pulled in front of the pieces that fly out of it.</summary>
        private void SuitBlast(Vector3 chest, Random r) =>
            Burst(hullClips[r.Next(2)], chest, AboveGround(chest), Range(r, .40f, .50f), 15f, r,
                new SmokeCards.Manner(1.1f) { Pull = 2.2f, Smoke = .55f }, Vector3.zero);

        /// <summary>An armoured trooper that blows up when it dies (Infantry Squad F2, user 2026-12-25: "kalau mati meledak"): the
        /// explosion of a small vehicle at a trooper's size. Its pieces are thrown by SquadTroopers.</summary>
        internal void TrooperBlast(Vector3 point, int seed)
        {
            if (cards == null) { TrooperDeath(point, seed); return; }
            var r = new Random(seed);
            point.y = terrain.SurfaceHeight(point);
            Burst(deathClips[r.Next(2)], point, 0f, Range(r, .47f, .55f), 6f, r, new SmokeCards.Manner(1.2f) { Pull = 1f, Smoke = .85f }, Vector3.zero);
            Vector3 chest = point + Vector3.up * 1.3f;
            for (int i = 0; i < 16; i++)
            {
                Vector3 d = Direction(r, -.15f);
                AddSpark(r, chest + d * .3f, d * Range(r, 6f, 17f), .85f);
            }
            Spray(debris, r, chest, 16, 3f, 9f, .03f, .10f, .6f, 1.4f, Steel, Vector3.up, -.1f, .4f, ahead: .6f);
#if UNITY_EDITOR
            TestTrooperBlasts++;
#endif
        }
#if UNITY_EDITOR
        internal int TestTrooperBlasts;
#endif

        // What is left burning after an explosion: the recorded fire repeats for life seconds.
        private void Burn(Vector3 point, float size, float delay, float life, float fadeIn, Random r)
        {
            point.y = terrain.SurfaceHeight(point);
            cards.Explode(fireClip, point, 0f, size * Range(r, .93f, 1.07f), Range(r, .94f, 1.06f), ImpactStart + delay, 0f,
                new SmokeCards.Manner(.12f) { Life = life, FadeIn = fadeIn, FadeOut = 1.4f }, terrain.View);
        }

        // ---------------------------------------------------------------- light

        // Light of the fire inside a recording: strength and place follow the simulation.
        private void Lamp(SmokeCards.Clip clip, Vector3 point, float scale, float rate)
        {
            float width = clip.Width * scale, peak = 1.6f * Mathf.Pow(width, 1.5f);
            BlastLight blast = null;
            foreach (var other in blastLights)
                if (!other.Source.enabled) { blast = other; break; }
            if (blast == null && blastLights.Count < MaxBlastLights)
            {
                var lamp = new GameObject("Explosion light").AddComponent<Light>();
                lamp.transform.SetParent(transform, false);
                lamp.type = LightType.Point;
                lamp.shadows = LightShadows.None;
                blastLights.Add(blast = new BlastLight { Source = lamp });
            }
            if (blast == null)
            {
                blast = blastLights[0];
                foreach (var other in blastLights)
                    if (other.Source.intensity < blast.Source.intensity) blast = other;
                if (blast.Source.intensity > peak) return;
            }
            (blast.Clip, blast.Anchor, blast.Scale, blast.Rate, blast.Born, blast.Peak) = (clip, point, scale, rate, ImpactStart, peak);
            (blast.Yaw, blast.Mirror) = (terrain.View.transform.eulerAngles.y, SmokeCards.Mirror(terrain.View));
            blast.Source.range = .92f * width + .3f;
            blast.Source.intensity = peak;
            blast.Source.transform.position = point + Vector3.up;
            blast.Source.enabled = true;
        }

        private void UpdateBlastLights(ref int flashCount)
        {
            foreach (var blast in blastLights)
            {
                if (!blast.Source.enabled) continue;
                float t = (clock - blast.Born) * blast.Rate;
                if (t >= blast.Clip.Dark) { blast.Source.enabled = false; continue; }
                float power = SmokeCards.Ease(SmokeCards.Heat(blast.Clip, Mathf.Max(0f, t), blast.Yaw, blast.Mirror, blast.Scale, out Vector3 at), .75f, .004f);
                at.y = Mathf.Max(at.y, 0f) + .06f * blast.Clip.Width * blast.Scale + .2f;
                blast.Source.transform.position = blast.Anchor + at;
                blast.Source.intensity = blast.Peak * power;
                blast.Source.color = Color.Lerp(new Color(1f, .44f, .12f), new Color(1f, .74f, .40f), power);
                LightGround(blast.Source, ref flashCount);
            }
        }

        // ---------------------------------------------------------------- editor checks

        /// <summary>Editor check: hold the effect clock and move it on by hand.</summary>
        internal void TestAdvance(float seconds)
        {
            Pause(true);
            clock += seconds;
            foreach (var particles in new[] { cloud, trailSmoke, fire, sparks, debris })
                if (seconds > 0f) particles.Simulate(seconds, true, false);
        }

        /// <summary>Editor check: cards alive, cards and shadows of the last draw, and the clock they run on.</summary>
        internal (int Alive, int Drawn, int Shaded, float Clock) TestCards() =>
            cards == null ? (-1, 0, 0, clock) : (cards.Alive, cards.Drawn, cards.Shaded, clock);
    }
}
