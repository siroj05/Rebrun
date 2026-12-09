using System.Linq;
using System.Collections.Generic;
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
            internal Vector3 Position, Side;
            internal float Born, Distance;
        }

        private sealed class Strip
        {
            internal readonly List<Point> Points = new();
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
        private readonly List<Vector3> vertices = new();
        private readonly List<Vector2> uvs = new(), born = new();
        private readonly List<Color> colors = new();
        private readonly List<int> triangles = new();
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
            float distance = points.Count == 0 ? 0f
                : points[^1].Distance + Vector3.Distance(points[^1].Position, at);
            points.Add(new Point { Position = at, Side = side, Born = Time.time, Distance = distance });
            if (points.Count > MaxPointsPerStrip) points.RemoveAt(0);
        }

        private void LateUpdate()
        {
            if (mesh == null) return;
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
                if (expired > 0) { points.RemoveRange(0, expired); dirty = true; }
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
            vertices.Clear(); uvs.Clear(); born.Clear(); colors.Clear(); triangles.Clear();
            foreach (var strip in strips.Concat(stamps))
            {
                var points = strip.Points;
                if (points.Count < 2) continue;
                int start = vertices.Count;
                float half = strip.Width * .5f;
                for (int i = 0; i < points.Count; i++)
                {
                    var p = points[i];
                    for (int s = 0; s < 2; s++)
                    {
                        Vector3 v = p.Position + p.Side * (s == 0 ? -half : half);
                        v.y = terrain.SurfaceHeight(v) + Lift;
                        vertices.Add(v);
                        uvs.Add(new Vector2(p.Distance, s));
                        born.Add(new Vector2(p.Born, 0f));
                        // Ribbon ends taper in so a mark does not start or stop with a hard edge.
                        float ends = strip.Stamp ? (i == 1 ? 1f : .55f)
                            : Mathf.Min(1f, Mathf.Min(i, points.Count - 1 - i) / 3f + .25f);
                        var color = Tint;
                        color.a *= ends;
                        colors.Add(color);
                    }
                    if (i == 0) continue;
                    int k = start + (i - 1) * 2;
                    triangles.Add(k); triangles.Add(k + 1); triangles.Add(k + 3);
                    triangles.Add(k); triangles.Add(k + 3); triangles.Add(k + 2);
                }
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, born);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 16384f);
            view.enabled = vertices.Count > 0;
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

        private void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
            if (material != null) Destroy(material);
        }
    }
}
