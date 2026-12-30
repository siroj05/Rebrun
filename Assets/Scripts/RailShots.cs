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
        internal readonly bool Heavy;       // the Heavy Tank F2: coils that light up one after the other
        internal float Load;                // 0 empty .. 1 charged
        internal float Fired = -100f;       // effect clock at the last shot
        internal float Heard;               // Faction2MatchSound: the charge at the last look
        // Where smoke comes out: the muzzle, then the breech, or the two slots in the housing of the heavy gun. And where those were:
        // smoke stays behind when the unit moves on.
        private readonly (Transform Part, Vector3 At)[] outlets;
        private readonly Vector3[][] was;
        private int newest, notes;
        private float noted;

        private RailGunParts(Transform gun, Transform barrel, Transform muzzle, Transform breech, Transform charge, bool heavy)
        {
            (Gun, Barrel, Muzzle, Breech, Charge, Heavy) = (gun, barrel, muzzle, breech, charge, heavy);
            outlets = heavy ? new[] { (muzzle, Vector3.zero), (gun, new Vector3(.1125f, .4375f, 2.575f)), (gun, new Vector3(.1125f, .4125f, 1.325f)) }
                : new[] { (muzzle, Vector3.zero), (breech, Vector3.zero) };
            was = Array.ConvertAll(outlets, _ => new Vector3[Kept]);
        }

        internal static RailGunParts Of(Dictionary<string, Transform> parts, string unit) =>
            parts.TryGetValue("daya", out var charge) && parts.TryGetValue("senapan", out var gun) && parts.TryGetValue("laras", out var barrel)
            && parts.TryGetValue("moncong", out var muzzle) && parts.TryGetValue("buang", out var breech)
                ? new RailGunParts(gun, barrel, muzzle, breech, charge, unit == "heavy_tank_f2") : null;

        internal Vector3 Outlet(int i) => outlets[i].Part.TransformPoint(outlets[i].At);

        /// <summary>The unit script (recoil_robot_skirmisher_f2.lua, recoil_heavy_tank_f2.lua) turns the empty piece `daya` 90 degrees
        /// while the gun charges.</summary>
        internal static float ChargeOf(Quaternion charge, Quaternion gun) => Mathf.Clamp01(Quaternion.Angle(charge, gun) / 90f);

        internal void Note(float clock)
        {
            if (clock - noted > 5f * Step) notes = 0;
            if (notes > 0 && clock - noted < Step) return;
            newest = (newest + 1) % Kept;
            for (int i = 0; i < outlets.Length; i++) was[i][newest] = Outlet(i);
            (noted, notes) = (clock, Mathf.Min(notes + 1, Kept));
        }

        internal Vector3 Was(int outlet, float ago, float clock)
        {
            var track = was[outlet];
            Vector3 now = Outlet(outlet);
            float since = clock - noted;
            if (notes == 0 || ago <= 0f) return now;
            if (ago <= since) return Vector3.Lerp(now, track[newest], ago / Mathf.Max(since, 1e-4f));
            float back = (ago - since) / Step;
            int i = Mathf.Min((int)back, notes - 1), j = Mathf.Min(i + 1, notes - 1);
            return Vector3.Lerp(track[(newest - i + Kept) % Kept], track[(newest - j + Kept) % Kept], back - i);
        }
    }

    /// <summary>
    /// The railguns, after their Blender demos: blender-assets/skirmisher-railgun-f2/Demo-Railgun-Skirmisher.mp4 (2026-12-25) and
    /// blender-assets/heavy-tank-400/Demo-Heavy-Tank-400.mp4 (2026-12-27), whose sizes and times these are. While it charges, the slots
    /// of the Skirmisher's barrel housing heat up, and in the Heavy Tank light runs along the coils to the muzzle. The slug arrives at
    /// once and leaves a straight bright line for a quarter of a second, then a thin streak of vapour that widens and drifts away;
    /// smoke curls out of the gun while it cools.
    /// </summary>
    internal sealed partial class CombatEffects
    {
        private struct RailRound
        {
            internal Vector3 From, To;
            internal float Born;
            internal int Seed;
            internal bool Open;         // it met nothing
            internal RailLook Look;
        }

        private sealed class RailLook
        {
            // The hot line, one value per thirtieth of a second: brightness and half width (m). Its middle, and the glow around it in
            // the first three values and after them.
            internal float[] Power, Half;
            internal Vector4 Core, Hot, Cool;
            // At the muzzle: size of the two recordings, how far the second one stands in front of the first (m), the firelight in the
            // air around each.
            internal float Flash, Echo, EchoAhead;
            internal Vector2 Haze;
            // Glow in the air: metres in front of the muzzle, radius, seconds, colour. The last one hangs at the breech or slot.
            internal (float Ahead, float Radius, float Life, Vector4 Colour)[] Halos;
            internal (float Radius, float Life, Vector4 Colour) Vent;
            // Light on everything around: metres in front of the muzzle, strength, reach.
            internal (float Ahead, float Power, float Reach, Color Colour) Lamp, VentLamp;
            // The vapour along the way: seconds, where it starts and up to where it is thin (m), where it ends, how dense, how far it
            // rises; its half width and how far it wanders from the line (at birth, growth); metres between two bends, 0 = straight pieces.
            internal float VapourLife, VapourFrom, VapourThin, VapourEnd, Vapour, VapourRise, VapourBend;
            internal Vector2 VapourHalf, VapourWander;
            // The smoke that curls out afterwards: from which outlet, size, phase, strength. Two waves to the side and one along the
            // barrel (turns per metre, turns per second, width), metres per second, height, half width (at the outlet, per metre).
            internal (int Outlet, float Size, float Phase, float Strength)[] Wisps;
            internal Vector3 Sway, Ripple, Swing;
            internal float Lean, WispRise, WispTop;
            internal Vector2 WispHalf;
            internal int WispPieces;
        }

        [Serializable] private sealed class GlowMesh { public float[] vertices, glow; public int[] triangles; }
        [Serializable] private sealed class CoilMeshes { public GlowMesh laras, senapan; }

        private const int MaxRailGuns = 24, MaxRailRounds = 48;
        private const float WispLife = 2.6f, RailGain = .47f;
        private static readonly Vector4 RailCyan = new(.16f, .66f, .90f);
        // Not static: FlameHalo stands in another file, and the order of static values between files is not fixed.
        private readonly RailLook lightRail = new()
        {
            Power = new[] { 30f, 17f, 8.5f, 4.2f, 2f, .9f, .4f, 0f }, Half = new[] { .16f, .13f, .10f, .085f, .07f, .06f, .05f, .05f },
            Core = new(1f, .90f, .72f), Hot = new(1f, .42f, .10f), Cool = new(.9f, .24f, .05f),
            Flash = .60f, Echo = .34f, EchoAhead = .3f, Haze = new(1.1f, .8f),
            Halos = new[] { (.6f, 3.4f, .2f, FlameHalo * 1.5f) }, Vent = (1.5f, .2f, FlameHalo * .55f),
            Lamp = (.7f, 46f, 12f, new Color(1f, .58f, .18f)), VentLamp = (0f, 8f, 3.5f, new Color(1f, .55f, .16f)),
            VapourLife = 1.5f, VapourFrom = .6f, VapourEnd = 60f, Vapour = .55f, VapourRise = .35f,
            VapourHalf = new(.055f, .21f), VapourWander = new(.012f, .16f),
            Wisps = new[] { (0, 1f, 0f, 1f), (1, .8f, 1.7f, 1f), (1, .62f, 3.1f, .8f) },
            Sway = new(2.6f, 1.5f, .13f), Ripple = new(5.3f, 2.2f, .05f), Swing = new(2.1f, 1.2f, .10f), Lean = .10f,
            WispRise = 1.25f, WispTop = 2.9f, WispHalf = new(.035f, .085f), WispPieces = 9
        };
        private readonly RailLook heavyRail = new()
        {
            Power = new[] { 34f, 20f, 10f, 5f, 2.4f, 1.1f, .5f, 0f }, Half = new[] { .27f, .22f, .17f, .14f, .115f, .10f, .09f, .09f },
            Core = new(.80f, .97f, 1f), Hot = new(.19f, .79f, 1.08f), Cool = new(.084f, .48f, .744f),
            // With the haze and the lamps of a cannon the front of the hull turned white and the glow hid the gun; the demo has neither.
            Flash = 1.02f, Echo = .62f, EchoAhead = .5f, Haze = new(.14f, .08f),
            Halos = new[] { (1f, 4.6f, .2f, FlameHalo * .6f), (.3f, 3.6f, .23f, RailCyan * 1.5f) }, Vent = (2.6f, .23f, RailCyan * .7f),
            Lamp = (1f, 20f, 16f, new Color(1f, .72f, .46f)), VentLamp = (0f, 4f, 6f, new Color(.35f, .85f, 1f)),
            VapourLife = 1.8f, VapourFrom = 1f, VapourThin = 3.5f, VapourEnd = 56f, Vapour = .60f, VapourRise = .45f, VapourBend = 3.7f,
            VapourHalf = new(.09f, .31f), VapourWander = new(.018f, .22f),
            Wisps = new[] { (0, 1.45f, 0f, 1f), (0, 1.15f, 2.3f, .8f), (1, 1f, 1.2f, .85f), (2, .85f, 3.1f, .7f) },
            Sway = new(1.9f, 1.4f, .17f), Ripple = new(4.1f, 2f, .06f), Swing = new(1.6f, 1.1f, .13f), Lean = .12f,
            WispRise = 1.35f, WispTop = 3.4f, WispHalf = new(.06f, .115f), WispPieces = 14
        };
        private static readonly int HeatId = Shader.PropertyToID("_Heat"), HazeId = Shader.PropertyToID("_Haze"), ChargeId = Shader.PropertyToID("_Charge");
        private readonly List<RailGunParts> railGuns = new();
        private readonly List<RailRound> railRounds = new();
        private readonly List<MaterialPropertyBlock> railHeat = new();
        private Mesh slotMesh, coilMesh, busMesh;       // of the heavy gun: on its barrel, and on the housing around it
        private Material slotMaterial, coilMaterial;

        /// <summary>Editor check: railguns drawn with a glowing barrel in the last frame, their hottest one, lines in the air.</summary>
        internal (int Glowing, float Hottest, int Lines) TestRails;
        /// <summary>Editor check: every shot, muzzle and end as they are drawn.</summary>
        internal Action<Vector3, Vector3, bool> TestRailShot;

        private void LoadRails()
        {
            Mesh Glowing(string name, GlowMesh data)
            {
                var at = new Vector3[data.vertices.Length / 3];
                for (int i = 0; i < at.Length; i++) at[i] = new Vector3(data.vertices[3 * i], data.vertices[3 * i + 1], data.vertices[3 * i + 2]);
                var mesh = new Mesh { name = name, vertices = at, triangles = data.triangles };
                if (data.glow?.Length == 2 * at.Length)
                {
                    var glow = new Vector2[at.Length];
                    for (int i = 0; i < at.Length; i++) glow[i] = new Vector2(data.glow[2 * i], data.glow[2 * i + 1]);
                    mesh.uv = glow;
                }
                mesh.RecalculateBounds();
                assets.Add(mesh);
                return mesh;
            }
            Material Lit(string name, string shader)
            {
                var material = new Material(Resources.Load<Shader>("CombatFx/" + shader)) { name = name };
                assets.Add(material);
                return material;
            }
            if (Resources.Load<TextAsset>("CombatFx/railgun-slots") is { } slots)
                (slotMesh, slotMaterial) = (Glowing("Railgun slots", JsonUtility.FromJson<GlowMesh>(slots.text)), Lit("Railgun slots", "HotSlots"));
            if (Resources.Load<TextAsset>("CombatFx/heavy-railgun-coils") is not { } coils) return;
            var data = JsonUtility.FromJson<CoilMeshes>(coils.text);
            (coilMesh, busMesh, coilMaterial) = (Glowing("Railgun coils", data.laras), Glowing("Railgun conductor", data.senapan), Lit("Railgun coils", "CoilGlow"));
        }

        /// <summary>Every rendered frame, for each railgun that is drawn.</summary>
        internal void RailGun(RailGunParts gun)
        {
            gun.Load = RailGunParts.ChargeOf(gun.Charge.localRotation, gun.Gun.localRotation);
            railGuns.Add(gun);
        }

        /// <summary>One shot. gun: null when the shooter is not drawn. open: it met nothing, `to` is the end of its range.</summary>
        internal void RailShot(RailGunParts gun, Vector3 from, Vector3 to, bool open, int seed, bool heavy = false)
        {
            TestRailShot?.Invoke(from, to, open);
            var look = heavy ? heavyRail : lightRail;
            var r = new Random(seed);
            Vector3 way = to - from, aim = way.sqrMagnitude > .01f ? way.normalized : Vector3.forward;
            float born = ImpactStart;
            if (railRounds.Count == MaxRailRounds) railRounds.RemoveAt(0);
            railRounds.Add(new RailRound { From = from, To = to, Born = born, Seed = seed, Open = open, Look = look });
            if (gun != null) gun.Fired = born;
            float height = AboveGround(from);
            if (cards != null)
            {
                cards.Fire(highCannonClip, from, aim, height, look.Flash * Range(r, .95f, 1.06f), 1f, born,
                    new SmokeCards.Manner(look.Haze.x) { Smoke = .85f, Pull = .5f }, terrain.View);
                cards.Fire(highCannonClip, from + aim * look.EchoAhead, aim, height, look.Echo, 1f, born,
                    new SmokeCards.Manner(look.Haze.y) { Smoke = .8f, Pull = .7f }, terrain.View);
                foreach (var (ahead, radius, life, colour) in look.Halos) cards.Shine(from + aim * ahead, radius, colour, born, life);
                if (gun != null) cards.Shine(gun.Outlet(1), look.Vent.Radius, look.Vent.Colour, born, look.Vent.Life);
            }
            IlluminateBazooka(from + aim * look.Lamp.Ahead, look.Lamp.Power, look.Lamp.Reach, .16f, look.Lamp.Colour);
            if (gun != null) IlluminateBazooka(gun.Outlet(1), look.VentLamp.Power, look.VentLamp.Reach, .14f, look.VentLamp.Colour, ground: false);
        }

        /// <summary>Glowing splinters of the armour or the wall that a slug went into: back along its way and to the sides. With the way
        /// turned round: of the far side that it came out of.</summary>
        internal void RailSplinters(Vector3 point, Vector3 way, int seed, int count = 22)
        {
            var r = new Random(unchecked(seed * 31 + 7));
            way = way.sqrMagnitude > 1e-4f ? way.normalized : Vector3.forward;
            for (int i = 0; i < count; i++)
                AddSpark(r, point - way * .15f, (Direction(r, -.1f) - way * Range(r, .2f, 1.5f)).normalized * Range(r, 5f, 17f), Range(r, .8f, 1.5f));
        }

        private float RailHeat(RailGunParts gun)
        {
            float since = Mathf.Max(0f, clock - gun.Fired);
            return Mathf.Max(Mathf.Pow(gun.Load, 1.6f), .80f * Mathf.Exp(-2f * since));
        }

        // What is left in the coils after a shot: they flare up and die away within two seconds.
        private float CoilHeat(RailGunParts gun)
        {
            float since = Mathf.Max(0f, clock - gun.Fired);
            return 1.5f * Mathf.Exp(-9f * since) + .55f * Mathf.Exp(-1.7f * since);
        }

        private void DrawGlow(RailGunParts gun, int i, float heat)
        {
            while (railHeat.Count <= i) railHeat.Add(new MaterialPropertyBlock());
            var block = railHeat[i];
            block.SetFloat(HeatId, heat);
            block.SetVector(ChargeId, new Vector4(gun.Load, heat, 0f, 0f));
            block.SetFloat(HazeId, RenderSettings.fog ? 1f : 0f);
            void Draw(Mesh mesh, Material material, Transform part) => Graphics.RenderMesh(new RenderParams(material)
            {
                matProps = block, camera = terrain.View, shadowCastingMode = ShadowCastingMode.Off,
                worldBounds = new Bounds(part.position, Vector3.one * (gun.Heavy ? 12f : 8f))
            }, mesh, 0, part.localToWorldMatrix);
            if (!gun.Heavy) { Draw(slotMesh, slotMaterial, gun.Barrel); return; }
            Draw(coilMesh, coilMaterial, gun.Barrel);
            Draw(busMesh, coilMaterial, gun.Gun);
        }

        private void DrawRails()
        {
            TestRails = (0, 0f, railRounds.Count);
            float pixels = Screen.height / Mathf.Max(1f, 2f * terrain.View.orthographicSize);     // per metre
            for (int i = 0; i < railGuns.Count && i < MaxRailGuns; i++)
            {
                var gun = railGuns[i];
                float since = clock - gun.Fired, left = gun.Heavy ? CoilHeat(gun) : RailHeat(gun), heat = gun.Heavy ? Mathf.Max(gun.Load, left) : left;
                if (heat > .012f && (gun.Heavy ? coilMesh : slotMesh) != null)
                {
                    DrawGlow(gun, i, left);
                    TestRails = (TestRails.Glowing + 1, Mathf.Max(TestRails.Hottest, heat), TestRails.Lines);
                    if (gun.Heavy)
                    {
                        // The light of the coils on the housing: a glow in the air at both slots.
                        var glow = RailCyan * (.34f * Mathf.Max(Mathf.Pow(gun.Load, 2.2f), Mathf.Min(1.6f, left)));
                        for (int k = 1; k <= 2; k++) cards?.Shine(gun.Outlet(k), 1.5f, glow);
                    }
                    else
                    {
                        float shine = heat * heat;
                        cards?.Shine(gun.Muzzle.position, .5f + .7f * heat, FlameHalo * (.8f * shine));
                        cards?.Shine(Vector3.Lerp(gun.Barrel.position, gun.Muzzle.position, .6f), 1.5f, FlameHalo * (.4f * shine));
                    }
                }
                if (since >= WispLife || since < 0f) continue;
                gun.Note(clock);
                if (pixels > 5f) DrawWisps(gun, since);
            }
            railGuns.Clear();
            for (int i = railRounds.Count - 1; i >= 0; i--)
            {
                float age = clock - railRounds[i].Born;
                if (age >= railRounds[i].Look.VapourLife) { railRounds.RemoveAt(i); continue; }
                if (age >= 0f) DrawRailRound(railRounds[i], age, pixels);
            }
        }

        private void DrawRailRound(in RailRound round, float age, float pixels)
        {
            Vector3 way = round.To - round.From;
            float length = way.magnitude;
            if (length < .5f) return;
            way /= length;
            var look = round.Look;
            float step = age * 30f;
            int at = (int)step;
            if (at < look.Power.Length - 1)
            {
                float power = Mathf.Lerp(look.Power[at], look.Power[at + 1], step - at) * RailGain;
                beams.Line(round.From + way * Mathf.Min(.2f, .3f * length), round.To, Mathf.Lerp(look.Half[at], look.Half[at + 1], step - at),
                    power, look.Core, at < 3 ? look.Hot : look.Cool, round.Open);
            }
            float u = age / look.VapourLife, wander = look.VapourWander.x + look.VapourWander.y * Mathf.Pow(u, 1.2f),
                half = look.VapourHalf.x + look.VapourHalf.y * Mathf.Pow(u, .8f), opacity = look.Vapour * Mathf.Pow(1f - u, 1.5f);
            if (half * pixels < .25f) return;
            Vector3 side = Vector3.Cross(way, Vector3.up).normalized;
            bool bends = look.VapourBend > 0f;
            int pieces = bends ? Mathf.Clamp((int)(length / 1.25f), 3, 48) : Mathf.Clamp((int)(length / 2.4f), 3, 24);
            Vector3 last = default;
            float before = 0f, strong = 0f;
            for (int i = 0; i <= pieces; i++)
            {
                float s = Mathf.Lerp(Mathf.Min(look.VapourFrom, .4f * length), length, (float)i / pieces);
                Vector2 off = bends ? new Vector2(Bent(round.Seed, s / look.VapourBend, 0), Bent(round.Seed, s / look.VapourBend, 1))
                    : new Vector2(Wander(round.Seed, i, 0), Wander(round.Seed, i, 1));
                Vector3 point = round.From + way * s + side * (off.x * wander) + Vector3.up * (off.y * wander + look.VapourRise * u * u);
                float here = opacity * Mathf.Clamp01((1.05f - s / look.VapourEnd) * 1.6f);
                if (look.VapourThin > 0f) here *= Mathf.Clamp((s - look.VapourFrom) / look.VapourThin, .12f, 1f);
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

        // The same as a smooth curve through those places; at counts them.
        private static float Bent(int seed, float at, int axis)
        {
            int i = (int)at;
            float t = at - i, a = Wander(seed, i, axis), b = Wander(seed, i + 1, axis), c = Wander(seed, i + 2, axis), d = Wander(seed, i + 3, axis);
            return b + .5f * t * (c - a + t * (2f * a - 5f * b + 4f * c - d + t * (3f * (b - c) + d - a)));
        }

        private void DrawWisps(RailGunParts gun, float age)
        {
            var look = gun.Heavy ? heavyRail : lightRail;
            age -= .16f;
            if (age <= 0f) return;
            float u = age / WispLife, fade = .62f * Mathf.Pow(1f - u, 1.2f);
            foreach (var (outlet, size, phase, strength) in look.Wisps)
            {
                float top = Mathf.Min(age * look.WispRise, look.WispTop) * size;
                Vector3 last = default;
                float lastHalf = 0f, lastOpacity = 0f, before = 0f;
                for (int i = 0; i <= look.WispPieces; i++)
                {
                    float h = top * i / look.WispPieces;
                    Vector3 point = gun.Was(outlet, h / (size * look.WispRise), clock) + new Vector3(
                        Mathf.Sin(h * look.Sway.x - age * look.Sway.y + phase) * look.Sway.z * Mathf.Pow(h, .9f)
                            + Mathf.Sin(h * look.Ripple.x + phase * 2f - age * look.Ripple.y) * look.Ripple.z * h + look.Lean * h,
                        h + .02f, Mathf.Cos(h * look.Swing.x - age * look.Swing.y + phase) * look.Swing.z * h);
                    float half = (look.WispHalf.x + look.WispHalf.y * h) * size;
                    float opacity = fade * strength * Mathf.Min(1f, (h + .05f) * 7f) * Mathf.Pow(Mathf.Max(0f, 1f - h / (Mathf.Max(top, .05f) * 1.02f)), .8f);
                    if (i > 0) beams.Wisp(last, point, lastHalf, half, lastOpacity, opacity, WakeColour, phase + age * .35f, before);
                    before += (point - last).magnitude * (i > 0 ? 1f : 0f);
                    (last, lastHalf, lastOpacity) = (point, half, opacity);
                }
            }
        }
    }
}
