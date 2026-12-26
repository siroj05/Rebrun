using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rts.Ui
{
    /// <summary>
    /// Track marks behind tracked vehicles: two ribbons per vehicle (one per belt) laid every 0.4 m along the
    /// ground, darkening it with tread bars (RTS/Track Mark). Marks fade out over <see cref="Life"/> seconds.
    /// The mesh is rebuilt at most 10 times a second; fading runs in the shader.
    /// </summary>
    internal sealed class TrackMarks : MonoBehaviour
    {
        internal const float Life = 45f;
        private const float Spacing = .4f, Break = 4f, Lift = .04f;
        private const int MaxPointsPerStrip = 260, MaxStrips = 400, MaxStamps = 3000;
        private static readonly Color Tint = new(.62f, .56f, .48f, .62f);   // pressed soil, multiplied
        private static readonly int NowId = Shader.PropertyToID("_TrackNow");
        private static readonly int LifeId = Shader.PropertyToID("_TrackLife");

        private struct Point
        {
            internal Vector3 Position, Left, Right;   // centre, and the two finished vertices on the ground
            internal float Born, Distance;
        }

        // List<Point> with its array open for block copies.
        private sealed class PointList
        {
            internal Point[] Items = new Point[4];
            internal int Count;
            internal ref Point this[int index] => ref Items[index];
            internal void Add(in Point point)
            {
                if (Count == Items.Length) System.Array.Resize(ref Items, Count * 2);
                Items[Count++] = point;
            }
            internal void RemoveFirst(int n)
            {
                Count -= n;
                System.Array.Copy(Items, n, Items, 0, Count);
            }
        }

        private sealed class Strip
        {
            internal readonly PointList Points = new();
            internal float Width;
            internal bool Open = true, Stamp;
        }

        private sealed class Vehicle
        {
            internal Strip Left, Right;
            internal Vector3 Last;
            internal float HalfGauge, Width;
            internal int Seen;
            internal bool LeftFoot;
        }

        private GalanganPathTest terrain;
        private Mesh mesh;
        private Material material;
        private MeshRenderer view;
        private readonly List<Strip> strips = new(), stamps = new();
        private readonly Dictionary<int, Vehicle> vehicles = new();
        private NativeArray<Point> points;
        private NativeList<Ribbon> ribbons;
        private NativeArray<Vector3> vertices;
        private NativeArray<Vector2> uvs, born;
        private NativeArray<Color> colors;
        private NativeArray<int> triangles;
        private readonly List<int> stale = new();
        private bool dirty;
        private float rebuiltAt;
        private int frame;

        internal static TrackMarks Attach(GalanganPathTest terrain)
        {
            var host = new GameObject("Track marks");
            host.transform.SetParent(terrain.transform, false);
            var marks = host.AddComponent<TrackMarks>();
            marks.terrain = terrain;
            var shader = Resources.Load<Shader>("Faction2/TrackMark");
            if (shader == null || !shader.isSupported) return marks;
            marks.material = new Material(shader) { name = "Track marks" };
            marks.mesh = new Mesh { name = "Track marks", indexFormat = IndexFormat.UInt32 };
            marks.mesh.MarkDynamic();
            marks.ribbons = new NativeList<Ribbon>(1024, Allocator.Persistent);
            host.AddComponent<MeshFilter>().sharedMesh = marks.mesh;
            marks.view = host.AddComponent<MeshRenderer>();
            marks.view.sharedMaterial = marks.material;
            marks.view.shadowCastingMode = ShadowCastingMode.Off;
            marks.view.receiveShadows = false;
            marks.view.enabled = false;
            Shader.SetGlobalFloat(LifeId, Life);
            return marks;
        }

        // Call every frame for each visible tracked vehicle. belt = one track belt part (its mesh width is the
        // mark width); halfGauge = metres from the hull centre to each belt.
        internal void Drive(int id, Transform model, float halfGauge, Transform belt)
        {
            if (mesh == null) return;
            if (!vehicles.TryGetValue(id, out var vehicle))
            {
                float width = .7f;
                var filter = belt != null ? belt.GetComponent<MeshFilter>() : null;
                if (filter != null && filter.sharedMesh != null)
                    width = Mathf.Clamp(filter.sharedMesh.bounds.size.x * Mathf.Abs(belt.lossyScale.x), .3f, 1.4f);
                vehicle = vehicles[id] = new Vehicle { HalfGauge = Mathf.Abs(halfGauge), Width = width, Last = model.position };
            }
            vehicle.Seen = frame;
            Vector3 position = model.position;
            float moved = Vector3.Distance(new Vector3(position.x, 0, position.z), new Vector3(vehicle.Last.x, 0, vehicle.Last.z));
            if (moved < Spacing) return;
            // A jump (respawn, snapshot gap, out of sight) starts new ribbons instead of a long straight bridge.
            if (moved > Break) { Close(vehicle); vehicle.Last = position; return; }
            vehicle.Last = position;
            Vector3 right = model.right;
            right.y = 0f;
            right.Normalize();
            vehicle.Left ??= NewStrip(vehicle.Width);
            vehicle.Right ??= NewStrip(vehicle.Width);
            Lay(vehicle.Left, position - right * vehicle.HalfGauge, right);
            Lay(vehicle.Right, position + right * vehicle.HalfGauge, right);
            dirty = true;
        }

        // Call every frame for each visible walking unit: alternating left/right footprints, sized from the
        // unit's width (metres), one per stride.
        internal void Step(int id, Transform model, float width)
        {
            if (mesh == null) return;
            if (!vehicles.TryGetValue(id, out var walker))
                walker = vehicles[id] = new Vehicle
                {
                    HalfGauge = Mathf.Clamp(width * .2f, .12f, 1.1f),
                    Width = Mathf.Clamp(width * .16f, .14f, .55f),
                    Last = model.position
                };
            walker.Seen = frame;
            Vector3 position = model.position;
            float stride = Mathf.Clamp(width * .5f, .45f, 2.2f);
            float moved = Vector3.Distance(new Vector3(position.x, 0, position.z), new Vector3(walker.Last.x, 0, walker.Last.z));
            if (moved < stride) return;
            walker.Last = position;
            if (moved > Break + stride) return;
            Vector3 forward = model.forward, right = model.right;
            forward.y = right.y = 0f;
            forward.Normalize();
            right.Normalize();
            walker.LeftFoot = !walker.LeftFoot;
            Vector3 centre = position + right * (walker.LeftFoot ? -walker.HalfGauge : walker.HalfGauge);
            float half = walker.Width * .85f;
            var foot = new Strip { Width = walker.Width, Open = false, Stamp = true };
            Lay(foot, centre - forward * half, right);
            Lay(foot, centre, right);
            Lay(foot, centre + forward * half, right);
            stamps.Add(foot);
            if (stamps.Count > MaxStamps) stamps.RemoveAt(0);
            dirty = true;
        }

        // One footprint where a foot landed (world position, yaw in degrees, foot size in metres).
        internal void Stamp(Vector3 at, float yaw, float width, float length)
        {
            if (mesh == null) return;
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            Vector3 forward = rotation * Vector3.forward, right = rotation * Vector3.right;
            float half = Mathf.Clamp(length, .2f, 1.4f) * .5f;
            var foot = new Strip { Width = Mathf.Clamp(width, .14f, .9f), Open = false, Stamp = true };
            Lay(foot, at - forward * half, right);
            Lay(foot, at, right);
            Lay(foot, at + forward * half, right);
            stamps.Add(foot);
            if (stamps.Count > MaxStamps) stamps.RemoveAt(0);
            dirty = true;
        }

        private Strip NewStrip(float width)
        {
            var strip = new Strip { Width = width };
            strips.Add(strip);
            if (strips.Count > MaxStrips) strips.RemoveAt(0);
            return strip;
        }

        private static void Close(Vehicle vehicle)
        {
            if (vehicle.Left != null) vehicle.Left.Open = false;
            if (vehicle.Right != null) vehicle.Right.Open = false;
            vehicle.Left = vehicle.Right = null;
        }

        private void Lay(Strip strip, Vector3 at, Vector3 side)
        {
            var points = strip.Points;
            float distance = 0f;
            if (points.Count > 0)
            {
                ref var last = ref points[points.Count - 1];
                distance = last.Distance + Vector3.Distance(last.Position, at);
            }
            Vector3 left = at + side * (-strip.Width * .5f), right = at + side * (strip.Width * .5f);
            left.y = terrain.SurfaceHeight(left) + Lift;
            right.y = terrain.SurfaceHeight(right) + Lift;
            points.Add(new Point { Position = at, Left = left, Right = right, Born = Time.time, Distance = distance });
            if (points.Count > MaxPointsPerStrip) points.RemoveFirst(1);
        }

        // The ground inside this rectangle (x, z in metres) moved: the marks on it lie on it again.
        internal void Reseat(Rect area)
        {
            void Lower(List<Strip> from)
            {
                foreach (var strip in from)
                    for (int i = 0; i < strip.Points.Count; i++)
                    {
                        ref var point = ref strip.Points[i];
                        if (!area.Contains(new Vector2(point.Position.x, point.Position.z))) continue;
                        point.Left.y = terrain.SurfaceHeight(point.Left) + Lift;
                        point.Right.y = terrain.SurfaceHeight(point.Right) + Lift;
                        dirty = true;
                    }
            }
            Lower(strips);
            Lower(stamps);
        }

        private static readonly Unity.Profiling.ProfilerMarker Mark = new("RTS.MarkMesh");

        private void LateUpdate()
        {
            if (mesh == null) return;
            using var marker = Mark.Auto();
            Shader.SetGlobalFloat(NowId, Time.time);
            // Vehicles not reported this frame (destroyed or hidden) end their ribbons; the marks stay and fade.
            stale.Clear();
            foreach (var entry in vehicles) if (entry.Value.Seen < frame - 1) stale.Add(entry.Key);
            foreach (int id in stale) { Close(vehicles[id]); vehicles.Remove(id); }
            frame++;
            // Drop points older than their life from the start of every ribbon.
            float oldest = Time.time - Life;
            for (int i = strips.Count - 1; i >= 0; i--)
            {
                var points = strips[i].Points;
                int expired = 0;
                while (expired < points.Count && points[expired].Born < oldest) expired++;
                if (expired > 0) { points.RemoveFirst(expired); dirty = true; }
                if (points.Count == 0 && !strips[i].Open) strips.RemoveAt(i);
            }
            int old = 0;
            while (old < stamps.Count && stamps[old].Points[0].Born < oldest) old++;
            if (old > 0) { stamps.RemoveRange(0, old); dirty = true; }
            if (dirty && Time.time - rebuiltAt > .1f) Rebuild();
        }

        private void Rebuild()
        {
            dirty = false;
            rebuiltAt = Time.time;
            int count = 0;
            ribbons.Clear();
            Gather(strips, ref count);
            Gather(stamps, ref count);
            if (count == 0) { mesh.Clear(); view.enabled = false; return; }
            int indices = (count - ribbons.Length) * 6;
            Ensure(ref vertices, count * 2);
            Ensure(ref uvs, count * 2);
            Ensure(ref born, count * 2);
            Ensure(ref colors, count * 2);
            Ensure(ref triangles, indices);
            new BuildMarks
            {
                Points = points, Ribbons = ribbons.AsArray(), Tint = Tint,
                Vertices = vertices, Uvs = uvs, Born = born, Colors = colors, Triangles = triangles
            }.Run();
            mesh.Clear();
            mesh.SetVertices(vertices, 0, count * 2);
            mesh.SetUVs(0, uvs, 0, count * 2);
            mesh.SetUVs(1, born, 0, count * 2);
            mesh.SetColors(colors, 0, count * 2);
            mesh.SetIndices(triangles, 0, indices, MeshTopology.Triangles, 0, false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 16384f);
            view.enabled = count > 0;
        }

        private void Gather(List<Strip> from, ref int count)
        {
            foreach (var strip in from)
            {
                int n = strip.Points.Count;
                if (n < 2) continue;
                if (points.Length < count + n)
                {
                    var larger = new NativeArray<Point>(Mathf.Max(4096, (count + n) * 2), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                    if (count > 0) NativeArray<Point>.Copy(points, larger, count);
                    if (points.IsCreated) points.Dispose();
                    points = larger;
                }
                NativeArray<Point>.Copy(strip.Points.Items, 0, points, count, n);
                ribbons.Add(new Ribbon { Start = count, Count = n, Stamp = strip.Stamp ? 1 : 0 });
                count += n;
            }
        }

        private static void Ensure<T>(ref NativeArray<T> array, int length) where T : struct
        {
            if (array.IsCreated && array.Length >= length) return;
            if (array.IsCreated) array.Dispose();
            array = new NativeArray<T>(Mathf.Max(8192, length * 2), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        private struct Ribbon { internal int Start, Count, Stamp; }

        [BurstCompile]
        private struct BuildMarks : IJob
        {
            [ReadOnly] public NativeArray<Point> Points;
            [ReadOnly] public NativeArray<Ribbon> Ribbons;
            public Color Tint;
            [WriteOnly] public NativeArray<Vector3> Vertices;
            [WriteOnly] public NativeArray<Vector2> Uvs, Born;
            [WriteOnly] public NativeArray<Color> Colors;
            [WriteOnly] public NativeArray<int> Triangles;

            public void Execute()
            {
                int t = 0;
                for (int r = 0; r < Ribbons.Length; r++)
                {
                    var ribbon = Ribbons[r];
                    int start = ribbon.Start * 2;
                    for (int i = 0; i < ribbon.Count; i++)
                    {
                        var p = Points[ribbon.Start + i];
                        // Ribbon ends taper in so a mark does not start or stop with a hard edge.
                        float ends = ribbon.Stamp == 1 ? (i == 1 ? 1f : .55f)
                            : Mathf.Min(1f, Mathf.Min(i, ribbon.Count - 1 - i) / 3f + .25f);
                        var color = Tint;
                        color.a *= ends;
                        int v = start + i * 2;
                        Vertices[v] = p.Left; Vertices[v + 1] = p.Right;
                        Uvs[v] = new Vector2(p.Distance, 0f); Uvs[v + 1] = new Vector2(p.Distance, 1f);
                        Born[v] = Born[v + 1] = new Vector2(p.Born, 0f);
                        Colors[v] = Colors[v + 1] = color;
                        if (i == 0) continue;
                        int k = v - 2;
                        Triangles[t++] = k; Triangles[t++] = k + 1; Triangles[t++] = k + 3;
                        Triangles[t++] = k; Triangles[t++] = k + 3; Triangles[t++] = k + 2;
                    }
                }
            }
        }

        internal int PointCount
        {
            get
            {
                int count = 0;
                foreach (var strip in strips) count += strip.Points.Count;
                foreach (var strip in stamps) count += strip.Points.Count;
                return count;
            }
        }

        // Check hook: how many points lie where a test says.
        internal int TestCount(System.Func<Vector3, bool> there)
        {
            int count = 0;
            foreach (var kind in new[] { strips, stamps })
                foreach (var strip in kind)
                    for (int i = 0; i < strip.Points.Count; i++)
                        if (there(strip.Points[i].Position)) count++;
            return count;
        }

        private void OnDestroy()
        {
            if (points.IsCreated) points.Dispose();
            if (ribbons.IsCreated) ribbons.Dispose();
            if (vertices.IsCreated) vertices.Dispose();
            if (uvs.IsCreated) uvs.Dispose();
            if (born.IsCreated) born.Dispose();
            if (colors.IsCreated) colors.Dispose();
            if (triangles.IsCreated) triangles.Dispose();
            if (mesh != null) Destroy(mesh);
            if (material != null) Destroy(material);
        }
    }
}
