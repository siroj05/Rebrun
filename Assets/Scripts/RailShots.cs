using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Random = System.Random;

namespace Rts.Ui
{
    /// <summary>The drawn parts of a unit with a railgun (Faction2Match creates one per unit) and what its barrel is doing.</summary>
    internal sealed class RailGunParts
    {
        private const int Kept = 32;
        private const float Step = .1f;

        internal readonly Transform Gun, Barrel, Muzzle, Breech, Charge;
        internal float Load;                // 0 empty .. 1 charged
        internal float Fired = -100f;       // effect clock at the last shot
        internal float Heard;               // Faction2MatchSound: the charge at the last look
        // Where the muzzle and the breech were: smoke stays behind when the robot walks on.
        private readonly Vector3[] muzzleWas = new Vector3[Kept], breechWas = new Vector3[Kept];
        private int newest, notes;
        private float noted;

        private RailGunParts(Transform gun, Transform barrel, Transform muzzle, Transform breech, Transform charge) =>
            (Gun, Barrel, Muzzle, Breech, Charge) = (gun, barrel, muzzle, breech, charge);

        internal static RailGunParts Of(Dictionary<string, Transform> parts) =>
            parts.TryGetValue("daya", out var charge) && parts.TryGetValue("senapan", out var gun) && parts.TryGetValue("laras", out var barrel)
            && parts.TryGetValue("moncong", out var muzzle) && parts.TryGetValue("buang", out var breech)
                ? new RailGunParts(gun, barrel, muzzle, breech, charge) : null;

        /// <summary>The unit script (recoil_robot_skirmisher_f2.lua) turns the empty piece `daya` 90 degrees while the gun charges.</summary>
        internal static float ChargeOf(Quaternion charge, Quaternion gun) => Mathf.Clamp01(Quaternion.Angle(charge, gun) / 90f);

        internal void Note(float clock)
        {
            if (clock - noted > 5f * Step) notes = 0;
            if (notes > 0 && clock - noted < Step) return;
            newest = (newest + 1) % Kept;
            (muzzleWas[newest], breechWas[newest], noted) = (Muzzle.position, Breech.position, clock);
            notes = Mathf.Min(notes + 1, Kept);
        }

        internal Vector3 Was(bool breech, float ago, float clock)
        {
            var track = breech ? breechWas : muzzleWas;
            Vector3 now = breech ? Breech.position : Muzzle.position;
            float since = clock - noted;
            if (notes == 0 || ago <= 0f) return now;
            if (ago <= since) return Vector3.Lerp(now, track[newest], ago / Mathf.Max(since, 1e-4f));
            float back = (ago - since) / Step;
            int i = Mathf.Min((int)back, notes - 1), j = Mathf.Min(i + 1, notes - 1);
            return Vector3.Lerp(track[(newest - i + Kept) % Kept], track[(newest - j + Kept) % Kept], back - i);
        }
    }

    /// <summary>
    /// The railgun (Railgun Skirmisher F2, 2026-12-25), after its Blender demo: blender-assets/skirmisher-railgun-f2/
    /// Demo-Railgun-Skirmisher.mp4, whose sizes and times these are. The slots of the barrel housing heat up while it charges. The slug
    /// arrives at once and leaves a straight white-hot line for a quarter of a second, then a thin streak of vapour that widens and
    /// drifts away; smoke curls from muzzle and breech while the barrel cools.
    /// </summary>
    internal sealed partial class CombatEffects
    {
        private struct RailRound
        {
            internal Vector3 From, To;
            internal float Born;
            internal int Seed;
            internal bool Open;         // it met nothing
        }

        [Serializable] private sealed class SlotMesh { public float[] vertices; public int[] triangles; }

        private const int MaxRailGuns = 24, MaxRailRounds = 48;
        private const float VapourLife = 1.5f, WispLife = 2.6f, WispRise = 1.25f, WispTop = 2.9f, RailGain = .47f;
        // The hot line, one value per thirtieth of a second: brightness and half width (m).
        private static readonly float[] RailPower = { 30f, 17f, 8.5f, 4.2f, 2f, .9f, .4f, 0f };
        private static readonly float[] RailHalf = { .16f, .13f, .10f, .085f, .07f, .06f, .05f, .05f };
        private static readonly Vector4 RailCore = new(1f, .90f, .72f), RailHot = new(1f, .42f, .10f), RailCool = new(.9f, .24f, .05f);
        private static readonly int HeatId = Shader.PropertyToID("_Heat"), HazeId = Shader.PropertyToID("_Haze");
        private readonly List<RailGunParts> railGuns = new();
        private readonly List<RailRound> railRounds = new();
        private readonly List<MaterialPropertyBlock> railHeat = new();
        private Mesh slotMesh;
        private Material slotMaterial;

        /// <summary>Editor check: railguns drawn with a glowing barrel in the last frame, their hottest one, lines in the air.</summary>
        internal (int Glowing, float Hottest, int Lines) TestRails;
        /// <summary>Editor check: every shot, muzzle and end as they are drawn.</summary>
        internal Action<Vector3, Vector3, bool> TestRailShot;

        private void LoadRails()
        {
            var shader = Resources.Load<Shader>("CombatFx/HotSlots");
            var source = Resources.Load<TextAsset>("CombatFx/railgun-slots");
            if (shader == null || source == null) return;
            var data = JsonUtility.FromJson<SlotMesh>(source.text);
            var at = new Vector3[data.vertices.Length / 3];
            for (int i = 0; i < at.Length; i++) at[i] = new Vector3(data.vertices[3 * i], data.vertices[3 * i + 1], data.vertices[3 * i + 2]);
            slotMesh = new Mesh { name = "Railgun slots", vertices = at, triangles = data.triangles };
            slotMesh.RecalculateBounds();
            slotMaterial = new Material(shader) { name = "Railgun slots" };
            assets.Add(slotMesh);
            assets.Add(slotMaterial);
        }

        /// <summary>Every rendered frame, for each railgun that is drawn.</summary>
        internal void RailGun(RailGunParts gun)
        {
            gun.Load = RailGunParts.ChargeOf(gun.Charge.localRotation, gun.Gun.localRotation);
            railGuns.Add(gun);
        }

        /// <summary>One shot. gun: null when the shooter is not drawn. open: it met nothing, `to` is the end of its range.</summary>
        internal void RailShot(RailGunParts gun, Vector3 from, Vector3 to, bool open, int seed)
        {
            TestRailShot?.Invoke(from, to, open);
            var r = new Random(seed);
            Vector3 way = to - from, aim = way.sqrMagnitude > .01f ? way.normalized : Vector3.forward;
            float born = ImpactStart;
            if (railRounds.Count == MaxRailRounds) railRounds.RemoveAt(0);
            railRounds.Add(new RailRound { From = from, To = to, Born = born, Seed = seed, Open = open });
            if (gun != null) gun.Fired = born;
            float height = AboveGround(from);
            if (cards != null)
            {
                cards.Fire(highCannonClip, from, aim, height, .60f * Range(r, .95f, 1.06f), 1f, born,
                    new SmokeCards.Manner(1.1f) { Smoke = .85f, Pull = .5f }, terrain.View);
                cards.Fire(highCannonClip, from + aim * .3f, aim, height, .34f, 1f, born, new SmokeCards.Manner(.8f) { Smoke = .8f, Pull = .7f }, terrain.View);
                cards.Shine(from + aim * .6f, 3.4f, FlameHalo * 1.5f, born, .2f);
                if (gun != null) cards.Shine(gun.Breech.position, 1.5f, FlameHalo * .55f, born, .2f);
            }
            IlluminateBazooka(from + aim * .7f, 46f, 12f, .16f, new Color(1f, .58f, .18f));
            if (gun != null) IlluminateBazooka(gun.Breech.position, 8f, 3.5f, .14f, new Color(1f, .55f, .16f), ground: false);
        }

        /// <summary>Glowing splinters of the armour or the wall that a slug went into: back along its way and to the sides.</summary>
        internal void RailSplinters(Vector3 point, Vector3 way, int seed)
        {
            var r = new Random(unchecked(seed * 31 + 7));
            way = way.sqrMagnitude > 1e-4f ? way.normalized : Vector3.forward;
            for (int i = 0; i < 22; i++)
                AddSpark(r, point - way * .15f, (Direction(r, -.1f) - way * Range(r, .2f, 1.5f)).normalized * Range(r, 5f, 17f), Range(r, .8f, 1.5f));
        }

        private float RailHeat(RailGunParts gun)
        {
            float since = Mathf.Max(0f, clock - gun.Fired);
            return Mathf.Max(Mathf.Pow(gun.Load, 1.6f), .80f * Mathf.Exp(-2f * since));
        }

        private void DrawRails()
        {
            TestRails = (0, 0f, railRounds.Count);
            float pixels = Screen.height / Mathf.Max(1f, 2f * terrain.View.orthographicSize);     // per metre
            for (int i = 0; i < railGuns.Count && i < MaxRailGuns; i++)
            {
                var gun = railGuns[i];
                float heat = RailHeat(gun), since = clock - gun.Fired;
                if (heat > .012f && slotMesh != null)
                {
                    while (railHeat.Count <= i) railHeat.Add(new MaterialPropertyBlock());
                    railHeat[i].SetFloat(HeatId, heat);
                    railHeat[i].SetFloat(HazeId, RenderSettings.fog ? 1f : 0f);
                    Graphics.RenderMesh(new RenderParams(slotMaterial)
                    {
                        matProps = railHeat[i], camera = terrain.View, shadowCastingMode = ShadowCastingMode.Off,
                        worldBounds = new Bounds(gun.Barrel.position, Vector3.one * 8f)
                    }, slotMesh, 0, gun.Barrel.localToWorldMatrix);
                    TestRails = (TestRails.Glowing + 1, Mathf.Max(TestRails.Hottest, heat), TestRails.Lines);
                    float shine = heat * heat;
                    cards?.Shine(gun.Muzzle.position, .5f + .7f * heat, FlameHalo * (.8f * shine));
                    cards?.Shine(Vector3.Lerp(gun.Barrel.position, gun.Muzzle.position, .6f), 1.5f, FlameHalo * (.4f * shine));
                }
                if (since >= WispLife || since < 0f) continue;
                gun.Note(clock);
                if (pixels > 5f) DrawWisps(gun, since);
            }
            railGuns.Clear();
            for (int i = railRounds.Count - 1; i >= 0; i--)
            {
                float age = clock - railRounds[i].Born;
                if (age >= VapourLife) { railRounds.RemoveAt(i); continue; }
                if (age >= 0f) DrawRailRound(railRounds[i], age, pixels);
            }
        }

        private void DrawRailRound(in RailRound round, float age, float pixels)
        {
            Vector3 way = round.To - round.From;
            float length = way.magnitude;
            if (length < .5f) return;
            way /= length;
            float step = age * 30f;
            int at = (int)step;
            if (at < RailPower.Length - 1)
            {
                float power = Mathf.Lerp(RailPower[at], RailPower[at + 1], step - at) * RailGain;
                beams.Line(round.From + way * Mathf.Min(.2f, .3f * length), round.To, Mathf.Lerp(RailHalf[at], RailHalf[at + 1], step - at),
                    power, RailCore, at < 3 ? RailHot : RailCool, round.Open);
            }
            float u = age / VapourLife, wander = .012f + .16f * Mathf.Pow(u, 1.2f), half = .055f + .21f * Mathf.Pow(u, .8f),
                opacity = .55f * Mathf.Pow(1f - u, 1.5f);
            if (half * pixels < .25f) return;
            Vector3 side = Vector3.Cross(way, Vector3.up).normalized;
            int pieces = Mathf.Clamp((int)(length / 2.4f), 3, 24);
            Vector3 last = default;
            float before = 0f, strong = 0f;
            for (int i = 0; i <= pieces; i++)
            {
                float s = Mathf.Lerp(Mathf.Min(.6f, .4f * length), length, (float)i / pieces);
                Vector3 point = round.From + way * s + side * (Wander(round.Seed, i, 0) * wander)
                    + Vector3.up * (Wander(round.Seed, i, 1) * wander + .35f * u * u);
                float here = opacity * Mathf.Clamp01((1.05f - s / 60f) * 1.6f);
                if (i > 0) beams.Wisp(last, point, half, half, strong, here, WakeColour, round.Seed % 89 * .37f, before);
                (last, before, strong) = (point, s, here);
            }
        }

        // The same place for the same piece of vapour in every frame: about -1.5 .. 1.5.
        private static float Wander(int seed, int piece, int axis)
        {
            uint h = unchecked((uint)(seed * 73856093 ^ piece * 19349663 ^ axis * 83492791));
            h = unchecked((h ^ h >> 13) * 1274126177u);
            return ((h ^ h >> 16) & 0xffff) / 65535f * 3f - 1.5f;
        }

        private static readonly (bool Breech, float Size, float Phase, float Strength)[] Wisps = { (false, 1f, 0f, 1f), (true, .8f, 1.7f, 1f), (true, .62f, 3.1f, .8f) };

        private void DrawWisps(RailGunParts gun, float age)
        {
            const int Pieces = 9;
            age -= .16f;
            if (age <= 0f) return;
            float u = age / WispLife, fade = .62f * Mathf.Pow(1f - u, 1.2f);
            foreach (var (breech, size, phase, strength) in Wisps)
            {
                float top = Mathf.Min(age * WispRise, WispTop) * size;
                Vector3 last = default;
                float lastHalf = 0f, lastOpacity = 0f, before = 0f;
                for (int i = 0; i <= Pieces; i++)
                {
                    float h = top * i / Pieces;
                    Vector3 point = gun.Was(breech, h / (size * WispRise), clock) + new Vector3(
                        Mathf.Sin(h * 2.6f - age * 1.5f + phase) * .13f * Mathf.Pow(h, .9f) + Mathf.Sin(h * 5.3f + phase * 2f - age * 2.2f) * .05f * h + .10f * h,
                        h + .02f, Mathf.Cos(h * 2.1f - age * 1.2f + phase) * .10f * h);
                    float half = (.035f + .085f * h) * size;
                    float opacity = fade * strength * Mathf.Min(1f, (h + .05f) * 7f) * Mathf.Pow(Mathf.Max(0f, 1f - h / (Mathf.Max(top, .05f) * 1.02f)), .8f);
                    if (i > 0) beams.Wisp(last, point, lastHalf, half, lastOpacity, opacity, WakeColour, phase + age * .35f, before);
                    before += (point - last).magnitude * (i > 0 ? 1f : 0f);
                    (last, lastHalf, lastOpacity) = (point, half, opacity);
                }
            }
        }
    }
}
