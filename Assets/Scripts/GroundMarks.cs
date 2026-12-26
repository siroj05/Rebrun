using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rts.Ui
{
    /// <summary>
    /// Thin lines on the ground under the units: a ring under every soldier and robot, a frame around a vehicle with its nose
    /// marked, corners around a building, a turning mark under the enemy that is to be attacked, and dashed lines to where the
    /// selected units were sent. One mesh for all of them, rebuilt only while something is marked. The lines follow the ground
    /// and keep their width in screen pixels. Faction2MatchOverlay.cs decides what is marked.
    /// </summary>
    internal sealed class GroundMarks : MonoBehaviour
    {
        private struct Corner
        {
            internal Vector3 At;
            internal ushort R, G, B, A;           // half floats: the lines are brighter than white
            internal Vector3 Strip;               // across the line -1..1, beyond its ends -1..1, dashes (0 = none)
        }

        // A shape that is worked out once and then put under many units. Lengths in Out and Side count in half line widths.
        private struct Point { internal Vector2 At, Out, Side; internal float End; }
        private sealed class Stamp
        {
            internal Point[] Points;
            internal (int First, int Count, bool Closed)[] Lines;
        }

        private const float Core = .38f;      // share of the strip that is the line itself, the rest is its dark rim (GroundMark.shader)
        private const float Lift = .16f;      // metres above the ground
        private const float Flat = 4.6f;      // up to this size the ground under a mark counts as a tilted plane
        private const MeshUpdateFlags Quiet = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds
            | MeshUpdateFlags.DontResetBoneBounds | MeshUpdateFlags.DontNotifyMeshUsers;

        private static readonly VertexAttributeDescriptor[] Layout =
        {
            new(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new(VertexAttribute.Color, VertexAttributeFormat.Float16, 4),
            new(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 3),
        };

        private GalanganPathTest terrain;
        private Mesh mesh;
        private Material material;
        private MeshRenderer view;
        private Corner[] corners = new Corner[1024];
        private int[] indices = new int[3072];
        private int cornerCount, indexCount, cornerRoom, indexRoom;
        private readonly List<Vector2> path = new();
        private readonly List<Point> traced = new();
        private readonly List<(int, int, bool)> tracedLines = new();
        private readonly Dictionary<(int, int, int), Stamp> stamps = new();
        private Stamp target;
        private float pixel;                  // metres per screen pixel where the mark lies
        private ushort red, green, blue, alpha;

        internal int Count { get; private set; }
        internal int Lines { get; private set; }      // order lines among them

        internal static GroundMarks Attach(GalanganPathTest terrain)
        {
            var host = new GameObject("Ground marks");
            host.transform.SetParent(terrain.transform, false);
            var marks = host.AddComponent<GroundMarks>();
            marks.terrain = terrain;
            marks.mesh = new Mesh { name = "Ground marks", indexFormat = IndexFormat.UInt32 };
            marks.mesh.MarkDynamic();
            marks.material = new Material(Resources.Load<Shader>("Faction2/GroundMark")) { name = "Ground marks" };
            host.AddComponent<MeshFilter>().sharedMesh = marks.mesh;
            marks.view = host.AddComponent<MeshRenderer>();
            marks.view.sharedMaterial = marks.material;
            marks.view.shadowCastingMode = ShadowCastingMode.Off;
            marks.view.receiveShadows = false;
            marks.view.enabled = false;
            return marks;
        }

        internal void Begin() => cornerCount = indexCount = Count = Lines = 0;

        internal void End()
        {
            view.enabled = indexCount > 0;
            if (indexCount == 0) return;
            if (cornerRoom < corners.Length) mesh.SetVertexBufferParams(cornerRoom = corners.Length, Layout);
            if (indexRoom < indices.Length) mesh.SetIndexBufferParams(indexRoom = indices.Length, IndexFormat.UInt32);
            mesh.SetVertexBufferData(corners, 0, 0, cornerCount, 0, Quiet);
            mesh.SetIndexBufferData(indices, 0, 0, indexCount, Quiet);
            mesh.subMeshCount = 1;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, indexCount), Quiet);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 16384f);
        }

        // ---------------------------------------------------------------- marks

        internal void Ring(Vector3 centre, float radius, float width, Color tint)
        {
            At(centre, tint);
            Count++;
            int steps = 2 * Mathf.Clamp(Mathf.CeilToInt(Mathf.PI * radius / (5f * pixel)), 5, 24);
            if (!stamps.TryGetValue((0, steps, 0), out var stamp))
            {
                Clear();
                Arc(1f, 0f, 2f * Mathf.PI, steps, true);
                Trace(true);
                stamps[(0, steps, 0)] = stamp = Keep();
            }
            Put(stamp, centre, Vector2.right, Vector2.up, radius, radius, width);
        }

        /// <summary>A rounded frame, turned with the vehicle; the short chevron before it is its nose.</summary>
        internal void Frame(Vector3 centre, Quaternion turn, Vector2 half, float grow, float width, Color tint)
        {
            At(centre, tint);
            Count++;
            var key = (1, Mathf.RoundToInt(half.x * 100f), Mathf.RoundToInt(half.y * 100f));
            if (!stamps.TryGetValue(key, out var stamp))
            {
                Clear();
                float round = Mathf.Min(1.2f, .45f * Mathf.Min(half.x, half.y));
                for (int corner = 0; corner < 4; corner++)      // front right, front left, back left, back right
                {
                    Vector2 inner = new((corner is 0 or 3 ? 1f : -1f) * (half.x - round), (corner < 2 ? 1f : -1f) * (half.y - round));
                    for (int k = 0; k <= 4; k++)
                    {
                        float angle = (corner + k * .25f) * .5f * Mathf.PI;
                        Along(inner + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * round);
                    }
                }
                Along(path[0]);
                path.RemoveAt(path.Count - 1);
                Trace(true);
                float nose = Mathf.Clamp(half.x * .22f, .35f, .7f), tip = half.y + .25f + nose;
                path.Add(new Vector2(-nose, tip - nose * .8f));
                path.Add(new Vector2(0f, tip));
                path.Add(new Vector2(nose, tip - nose * .8f));
                Trace(false);
                stamps[key] = stamp = Keep();
            }
            var (right, ahead) = Axes(turn);
            Put(stamp, centre, right, ahead, grow, Mathf.Max(half.x, half.y), width);
        }

        internal void Corners(Vector3 centre, Quaternion turn, Vector2 half, float grow, float width, Color tint)
        {
            At(centre, tint);
            Count++;
            var key = (2, Mathf.RoundToInt(half.x * 100f), Mathf.RoundToInt(half.y * 100f));
            if (!stamps.TryGetValue(key, out var stamp))
            {
                Clear();
                float arm = Mathf.Clamp(.36f * Mathf.Min(half.x, half.y), .8f, 4f);
                for (int corner = 0; corner < 4; corner++)
                {
                    float x = corner is 0 or 3 ? 1f : -1f, z = corner < 2 ? 1f : -1f;
                    Vector2 point = new(x * half.x, z * half.y);
                    path.Add(point - new Vector2(x * arm, 0f));
                    Along(point);
                    Along(point - new Vector2(0f, z * arm));
                    Trace(false);
                }
                stamps[key] = stamp = Keep();
            }
            var (right, ahead) = Axes(turn);
            Put(stamp, centre, right, ahead, grow, Mathf.Max(half.x, half.y), width);
        }

        /// <summary>Four turning arcs with a tick pointing inwards at each gap.</summary>
        internal void Target(Vector3 centre, float radius, float turn, float width, Color tint)
        {
            At(centre, tint);
            Count++;
            if (target == null)
            {
                Clear();
                for (int quarter = 0; quarter < 4; quarter++)
                {
                    float from = quarter * .5f * Mathf.PI;
                    Arc(1f, from + .26f, from + 1.31f, 10, false);
                    Trace(false);
                    Vector2 way = new(Mathf.Cos(from), Mathf.Sin(from));
                    path.Add(way * 1.12f);
                    path.Add(way * .84f);
                    Trace(false);
                }
                target = Keep();
            }
            Vector2 right = new(Mathf.Cos(turn), Mathf.Sin(turn));
            Put(target, centre, right, new Vector2(-right.y, right.x), radius, radius, width);
        }

        /// <summary>A dashed line over the ground that runs from one place to another, with a point at its end.
        /// step: metres between two samples of the ground.</summary>
        internal void Way(Vector3 from, Vector3 to, float step, float time, float width, Color tint)
        {
            Vector2 a = new(from.x, from.z), b = new(to.x, to.z);
            float length = Vector2.Distance(a, b);
            At((from + to) * .5f, tint);
            Lines++;
            if (length > 14f * pixel)
            {
                Vector2 way = (b - a) / length;
                float period = 20f * pixel, half = Half(width), stop = length - 7f * pixel;
                Vector2 side = new Vector2(way.y, -way.x) * half;
                int pieces = Mathf.Clamp(Mathf.CeilToInt(stop / step), 1, 400), first = cornerCount;
                Room(pieces + 1);
                float phase = 1000f - Mathf.Repeat(time * 1.1f, 1f);
                for (int k = 0; k <= pieces; k++)
                {
                    float along = stop * k / pieces;
                    Vector2 at = a + way * along;
                    float height = terrain.SurfaceHeight(new Vector3(at.x, 0f, at.y)) + Lift;
                    Pair(new Vector3(at.x, height, at.y), side, 0f, phase + along / period);
                }
                Join(first, pieces + 1, false);
            }
            Dot(to, width * 2.6f);
        }

        private void Dot(Vector3 at, float width)
        {
            Room(2);
            int first = cornerCount;
            float half = Half(width);
            at.y = terrain.SurfaceHeight(at) + Lift;
            Pair(at - new Vector3(0f, 0f, half), new Vector2(half, 0f), -1f, 0f);
            Pair(at + new Vector3(0f, 0f, half), new Vector2(half, 0f), 1f, 0f);
            Join(first, 2, false);
        }

        // ---------------------------------------------------------------- shapes, in their own axes

        private void Clear()
        {
            path.Clear();
            traced.Clear();
            tracedLines.Clear();
        }

        private Stamp Keep() => new() { Points = traced.ToArray(), Lines = tracedLines.ToArray() };

        private void Arc(float radius, float from, float to, int steps, bool closed)
        {
            for (int k = 0; k < (closed ? steps : steps + 1); k++)
            {
                float angle = Mathf.Lerp(from, to, k / (float)steps);
                path.Add(new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
            }
        }

        // The next point of the path, with others between where the way is long: the line has to follow the ground.
        private void Along(Vector2 to)
        {
            if (path.Count > 0)
            {
                Vector2 from = path[^1];
                int steps = Mathf.CeilToInt(Vector2.Distance(from, to) / 1.6f);
                for (int k = 1; k < steps; k++) path.Add(Vector2.Lerp(from, to, k / (float)steps));
            }
            path.Add(to);
        }

        // Turns the path into the middle and the sides of a strip, and starts a new path.
        private void Trace(bool closed)
        {
            int n = path.Count, first = traced.Count;
            if (!closed)
            {
                Vector2 way = (path[1] - path[0]).normalized;
                traced.Add(new Point { At = path[0], Out = -way, Side = Side(way), End = -1f });
            }
            for (int i = 0; i < n; i++)
            {
                Vector2 here = path[i];
                Vector2 into = here - path[closed ? (i + n - 1) % n : Mathf.Max(i - 1, 0)], onward = path[closed ? (i + 1) % n : Mathf.Min(i + 1, n - 1)] - here;
                if (into.sqrMagnitude < 1e-8f) into = onward;
                if (onward.sqrMagnitude < 1e-8f) onward = into;
                Vector2 side = Side(into.normalized + onward.normalized);
                // Wider at a bend, so that the line keeps its width around it.
                traced.Add(new Point { At = here, Side = side / Mathf.Max(.5f, Vector2.Dot(side, Side(into))) });
            }
            if (!closed)
            {
                Vector2 way = (path[n - 1] - path[n - 2]).normalized;
                traced.Add(new Point { At = path[n - 1], Out = way, Side = Side(way), End = 1f });
            }
            tracedLines.Add((first, traced.Count - first, closed));
            path.Clear();
        }

        private static Vector2 Side(Vector2 way)
        {
            way.Normalize();
            return new Vector2(way.y, -way.x);
        }

        // ---------------------------------------------------------------- into the mesh

        private void At(Vector3 centre, Color tint)
        {
            var camera = terrain.View;
            var eye = camera.transform;
            float depth = Mathf.Max(1f, Vector3.Dot(centre - eye.position, eye.forward));
            pixel = 2f * Mathf.Tan(camera.fieldOfView * .5f * Mathf.Deg2Rad) * depth / Mathf.Max(1, camera.pixelHeight);
            (red, green, blue, alpha) = (Mathf.FloatToHalf(tint.r), Mathf.FloatToHalf(tint.g), Mathf.FloatToHalf(tint.b), Mathf.FloatToHalf(tint.a));
        }

        // Half the strip of a line this many pixels wide.
        private float Half(float width) => Mathf.Max(width * pixel, .07f) * .5f / Core;

        private static (Vector2 Right, Vector2 Ahead) Axes(Quaternion turn)
        {
            Vector3 forward = turn * Vector3.forward;
            Vector2 ahead = new Vector2(forward.x, forward.z).normalized;
            return (new Vector2(ahead.y, -ahead.x), ahead);
        }

        private void Put(Stamp stamp, Vector3 centre, Vector2 right, Vector2 ahead, float scale, float reach, float width)
        {
            float half = Half(width);
            Room(stamp.Points.Length);
            bool plane = reach <= Flat;
            float level = 0f, slopeX = 0f, slopeZ = 0f;
            if (plane)
            {
                float r = Mathf.Max(.5f, reach * .8f), east = terrain.SurfaceHeight(centre + new Vector3(r, 0f, 0f)), west = terrain.SurfaceHeight(centre - new Vector3(r, 0f, 0f)),
                    north = terrain.SurfaceHeight(centre + new Vector3(0f, 0f, r)), south = terrain.SurfaceHeight(centre - new Vector3(0f, 0f, r));
                (level, slopeX, slopeZ) = ((east + west + north + south) * .25f + Lift, (east - west) / (2f * r), (north - south) / (2f * r));
            }
            foreach (var (first, count, closed) in stamp.Lines)
            {
                int start = cornerCount;
                for (int i = first; i < first + count; i++)
                {
                    ref readonly var point = ref stamp.Points[i];
                    float x = point.At.x * scale + point.Out.x * half, z = point.At.y * scale + point.Out.y * half;
                    float dx = right.x * x + ahead.x * z, dz = right.y * x + ahead.y * z;
                    var at = new Vector3(centre.x + dx, 0f, centre.z + dz);
                    at.y = plane ? level + slopeX * dx + slopeZ * dz : terrain.SurfaceHeight(at) + Lift;
                    Vector2 side = new Vector2(right.x * point.Side.x + ahead.x * point.Side.y, right.y * point.Side.x + ahead.y * point.Side.y) * half;
                    Pair(at, side, point.End, 0f, slopeX * side.x + slopeZ * side.y);
                }
                Join(start, count, closed);
            }
        }

        private void Room(int pairs)
        {
            if (cornerCount + 2 * pairs > corners.Length) Array.Resize(ref corners, Mathf.Max(corners.Length * 2, cornerCount + 2 * pairs));
            if (indexCount + 6 * pairs > indices.Length) Array.Resize(ref indices, Mathf.Max(indices.Length * 2, indexCount + 6 * pairs));
        }

        // rise: how much higher the ground lies on the right side of the strip.
        private void Pair(Vector3 at, Vector2 side, float end, float dash, float rise = 0f)
        {
            ref var left = ref corners[cornerCount++];
            ref var right = ref corners[cornerCount++];
            left.At = new Vector3(at.x - side.x, at.y - rise, at.z - side.y);
            right.At = new Vector3(at.x + side.x, at.y + rise, at.z + side.y);
            (left.R, left.G, left.B, left.A) = (right.R, right.G, right.B, right.A) = (red, green, blue, alpha);
            left.Strip = new Vector3(-1f, end, dash);
            right.Strip = new Vector3(1f, end, dash);
        }

        private void Join(int first, int pairs, bool closed)
        {
            for (int i = 0; i < (closed ? pairs : pairs - 1); i++)
            {
                int a = first + 2 * i, b = first + 2 * (i + 1 == pairs ? 0 : i + 1);
                indices[indexCount++] = a; indices[indexCount++] = a + 1; indices[indexCount++] = b;
                indices[indexCount++] = b; indices[indexCount++] = a + 1; indices[indexCount++] = b + 1;
            }
        }

        private void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
            if (material != null) Destroy(material);
        }
    }
}
