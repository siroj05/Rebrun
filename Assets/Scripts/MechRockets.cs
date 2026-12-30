using System.Collections.Generic;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>What a robot shows while it holds its target before a salvo (Anti-Armour Mech F2; Faction2Match makes one per unit).
    /// Tools/recoil_robot_anti_armor_f2.lua carries the empty piece `kunci`, which rests on the red lamp beside the lens, to the target
    /// and turns it 0 to 90 degrees while the lock builds up.</summary>
    internal sealed class LockParts
    {
        // From the lamp to the middle of the lens, on the chest: x right, y up, z forward (demo_140.py: LENSA and TITIK).
        private static readonly Vector3 LensFromLamp = new(-.246f, .2124f, .2616f);

        internal readonly Transform Torso, Spot;
        internal readonly Vector3 Lamp, Lens;       // on the torso
        internal float Load;                        // 0 .. 1: locked, the rockets leave
        internal Vector3 Target;                    // where the line ended in the last frame that drew it

        private LockParts(Transform torso, Transform spot)
        {
            (Torso, Spot) = (torso, spot);
            Lamp = torso.InverseTransformPoint(spot.position);
            Lens = Lamp + LensFromLamp;
        }

        /// <summary>From a new model, before any pose is put on it.</summary>
        internal static LockParts Of(Dictionary<string, Transform> parts) =>
            parts.TryGetValue("kunci", out var spot) && parts.TryGetValue("badan", out var torso) ? new LockParts(torso, spot) : null;
    }

    /// <summary>
    /// The Anti-Armour Mech F2 after its Blender demo (blender-assets/anti-armor-140/demo_140.py, whose sizes these are): the lens in its
    /// chest starts to glow and a thin red line runs from the lamp beside it to the target; then eight rockets leave their tubes, each
    /// with a small flash at the mouth and its fire out of the nozzle at the rear of the pod (LaunchRocket with a vent).
    /// </summary>
    internal sealed partial class CombatEffects
    {
        internal const float MechPod = 3.2f;        // m from the mouth of a tube to the nozzle behind it
        internal const float RocketBox = 5.96f;     // the same for the Rocket Artillery F2: through its box to the doors at the rear
        private static readonly Vector4 LockCore = new(1f, .10f, .06f), LockGlow = new(1f, .03f, .015f), LensHalo = new(1f, .12f, .03f);

        /// <summary>Editor check: robots with a lock in the last frame that drew one, and the strongest of them.</summary>
        internal (int Frame, int Shown, float Strongest) TestLocks;

        /// <summary>Every rendered frame, for each such robot that is drawn. spot, turn: the piece `kunci` as Recoil has it, in the axes
        /// of the model; the walk sways the drawn piece with the hips, but the target does not move with them.</summary>
        internal void Lock(LockParts robot, Vector3 spot, Quaternion turn)
        {
            float load = robot.Load = Mathf.Clamp01(Quaternion.Angle(Quaternion.identity, turn) / 90f);
            if (load <= .002f || beams == null) return;
            if (TestLocks.Frame != Time.frameCount) TestLocks = (Time.frameCount, 0, 0f);
            TestLocks = (Time.frameCount, TestLocks.Shown + 1, Mathf.Max(TestLocks.Strongest, load));
            float full = Mathf.SmoothStep(0f, 1f, load), start = Mathf.SmoothStep(0f, 1f, load * 8f);
            Vector3 lamp = robot.Torso.TransformPoint(robot.Lamp), target = robot.Target = robot.Torso.parent.TransformPoint(spot);
            float flicker = .8f + .2f * Mathf.Sin(clock * 37f);
            beams.Line(lamp, target, .012f, 1.1f * start * flicker * (.35f + .65f * full), LockCore, LockGlow, false);
            cards?.Shine(robot.Torso.TransformPoint(robot.Lens), .62f, LensHalo * (1.5f * Mathf.Pow(full, 1.5f)));
        }

        // Its rocket: 1.52 m, a khaki nose like the caps in the tubes, ochre body, dark bands, four fins and four small ones behind the nose.
        private RocketBody MechRocket() => PaintedRocket("Mech rocket", .40f,
            new[]
            {
                (0f, .004f), (0f, .085f), (-.045f, .140f), (-.15f, .172f), (-.24f, .172f), (-.30f, .172f), (-1.06f, .172f), (-1.12f, .172f),
                (-1.34f, .172f), (-1.46f, .128f), (-1.52f, .128f)
            },
            new[] { 0, 0, 0, 1, 3, 2, 1, 2, 1, 1 },         // nose, olive, ochre, dark
            new[]
            {
                new[] { (.165f, -1.06f), (.345f, -1.26f), (.345f, -1.44f), (.165f, -1.38f) },
                new[] { (.165f, -.36f), (.225f, -.44f), (.225f, -.52f), (.165f, -.54f) }
            }, 1,
            RocketPaint(new Color(.40f, .385f, .165f), .08f, .38f), RocketPaint(new Color(.155f, .185f, .085f), .12f, .40f),
            RocketPaint(new Color(.62f, .40f, .045f), .05f, .40f), RocketPaint(new Color(.030f, .032f, .030f), .3f, .55f));

        // Rocket Artillery F2: the loose rocket of the drawing (blender-assets/rocket-artillery-257/acuan/257.png), with the four fins of its
        // tail unfolded. 2.9 m, blunt green nose, pale body with a dark seam and a yellow band, green tail, dark nozzle.
        private RocketBody BlockRocket() => PaintedRocket("Block rocket", .44f,
            new[]
            {
                (0f, .004f), (0f, .105f), (-.05f, .160f), (-.34f, .195f), (-.38f, .210f), (-.43f, .210f), (-1.10f, .205f), (-1.14f, .205f),
                (-1.56f, .205f), (-1.65f, .205f), (-2.00f, .205f), (-2.02f, .215f), (-2.70f, .215f), (-2.80f, .150f), (-2.90f, .170f)
            },
            new[] { 0, 0, 0, 0, 3, 1, 3, 1, 2, 1, 0, 0, 3, 3 },         // green, pale, yellow, dark
            new[] { new[] { (.20f, -2.12f), (.44f, -2.44f), (.44f, -2.70f), (.20f, -2.68f) } }, 0,
            RocketPaint(new Color(.25f, .35f, .12f), .08f, .38f), RocketPaint(new Color(.57f, .56f, .42f), .05f, .42f),
            RocketPaint(new Color(.55f, .43f, .07f), .05f, .40f), RocketPaint(new Color(.030f, .032f, .030f), .3f, .55f));

        // Turned from its profile (m along +Z, radius), nose at the origin; one of four paints per band and one for the fins, four of each
        // shape (radius, z).
        private RocketBody PaintedRocket(string name, float zoom, (float Z, float Radius)[] profile, int[] paint,
            (float Radius, float Z)[][] fins, int finPaint, params Material[] paints)
        {
            const int sides = 12;
            var vertices = new List<Vector3>();
            var faces = new List<int>[] { new(), new(), new(), new() };
            for (int band = 0; band < paint.Length; band++)
            {
                // Every band has its own edges, so that the colours meet in a sharp line.
                int first = vertices.Count;
                for (int ring = band; ring <= band + 1; ring++)
                    for (int i = 0; i < sides; i++)
                    {
                        float a = i * (Mathf.PI * 2f / sides);
                        vertices.Add(new Vector3(Mathf.Cos(a) * profile[ring].Radius, Mathf.Sin(a) * profile[ring].Radius, profile[ring].Z));
                    }
                for (int i = 0; i < sides; i++)
                {
                    int a = first + i, b = first + (i + 1) % sides;
                    faces[paint[band]].AddRange(new[] { a, a + sides, b + sides, a, b + sides, b });
                }
            }
            int back = vertices.Count;
            for (int i = 0; i < sides; i++) vertices.Add(vertices[back - sides + i]);
            for (int i = 1; i < sides - 1; i++) faces[paint[^1]].AddRange(new[] { back, back + i + 1, back + i });
            for (int fin = 0; fin < 4; fin++)
            {
                float a = (fin * 90f + 45f) * Mathf.Deg2Rad;
                Vector3 outward = new(Mathf.Cos(a), Mathf.Sin(a), 0f);
                foreach (var shape in fins)
                    for (int side = 0; side < 2; side++)        // both sides with their own corners: lit from both
                    {
                        int first = vertices.Count;
                        foreach (var (radius, z) in shape) vertices.Add(outward * radius + Vector3.forward * z);
                        faces[finPaint].AddRange(side == 0 ? new[] { first, first + 1, first + 2, first, first + 2, first + 3 }
                            : new[] { first, first + 2, first + 1, first, first + 3, first + 2 });
                    }
            }
            var mesh = Own(new Mesh { name = name, subMeshCount = 4 });
            mesh.SetVertices(vertices);
            for (int i = 0; i < 4; i++) mesh.SetTriangles(faces[i], i);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return new RocketBody { Mesh = mesh, Length = -profile[^1].Z, Zoom = zoom, Nozzle = .98f, Materials = paints };
        }
    }
}
