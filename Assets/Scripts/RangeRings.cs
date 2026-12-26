using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rts.Ui
{
    /// <summary>
    /// Weapon ranges of the selected units, drawn like the v3 HUD (LuaUI/hud.lua DrawWeaponRanges): one merged
    /// light-blue outline around all ranges (arcs inside another unit's range are left out) and a separate red
    /// circle for the artillery minimum range. Radar jammers get a dashed violet outline, merged the same way. Lines follow the ground and keep their width in screen pixels.
    /// </summary>
    internal sealed class RangeRings : MonoBehaviour
    {
        internal struct Circle
        {
            internal Vector3 Centre;
            internal float Range, Minimum;
        }

        private const int Segments = 128, MinimumSegments = 96;
        // Soft enough to lie behind the marks of the units (GroundMarks.cs).
        private static readonly Color32 RangeColor = new(122, 219, 255, 150);
        private static readonly Color32 JammerColor = new(205, 130, 255, 175);
        private static readonly Color32 MinimumColor = new(255, 48, 36, 190);

        private GalanganPathTest terrain;
        private Mesh mesh;
        private Material material;
        private MeshRenderer view;
        private readonly List<Vector3> vertices = new();
        private readonly List<Color32> colors = new();
        private readonly List<int> triangles = new();

        internal static RangeRings Attach(GalanganPathTest terrain)
        {
            var host = new GameObject("Weapon ranges");
            host.transform.SetParent(terrain.transform, false);
            var rings = host.AddComponent<RangeRings>();
            rings.terrain = terrain;
            rings.mesh = new Mesh { name = "Weapon ranges" };
            rings.mesh.MarkDynamic();
            rings.material = new Material(Shader.Find("Sprites/Default")) { name = "Weapon ranges" };
            host.AddComponent<MeshFilter>().sharedMesh = rings.mesh;
            rings.view = host.AddComponent<MeshRenderer>();
            rings.view.sharedMaterial = rings.material;
            rings.view.shadowCastingMode = ShadowCastingMode.Off;
            rings.view.receiveShadows = false;
            return rings;
        }

        internal void Draw(List<Circle> circles, List<Circle> jammers)
        {
            vertices.Clear();
            colors.Clear();
            triangles.Clear();
            var camera = terrain.View;
            if (circles.Count + jammers.Count > 0 && camera != null)
            {
                float metersPerPixel = 2f * camera.orthographicSize / Mathf.Max(1, camera.pixelHeight);
                float line = metersPerPixel * Mathf.Max(1f, camera.pixelHeight / 1080f);
                float width = Mathf.Max(.2f, 2f * line), thin = Mathf.Max(.18f, 1.8f * line);
                for (int i = 0; i < circles.Count; i++)
                {
                    var circle = circles[i];
                    Ring(circle.Centre, circle.Range, Segments, width, RangeColor, Hidden(circles, i));
                    if (circle.Minimum > 0f) Ring(circle.Centre, circle.Minimum, MinimumSegments, thin, MinimumColor, default);
                }
                for (int i = 0; i < jammers.Count; i++)
                    Ring(jammers[i].Centre, jammers[i].Range, Segments, thin, JammerColor, Hidden(jammers, i), true);
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 8192f);
            view.enabled = vertices.Count > 0;
        }

        private static Vector2 Flat(Vector3 point) => new(point.x, point.z);

        // Which of the points around circle i lie inside another circle (half a metre in at least), a bit for each. Worked out from
        // the angles: asking every point about every other circle took 17 ms a frame with 160 units selected.
        private static (ulong Low, ulong High) Hidden(List<Circle> circles, int i)
        {
            const float step = 2f * Mathf.PI / Segments;
            Vector2 centre = Flat(circles[i].Centre);
            float radius = circles[i].Range;
            ulong low = 0, high = 0;
            for (int j = 0; j < circles.Count && (low & high) != ulong.MaxValue; j++)
            {
                if (j == i) continue;
                Vector2 to = Flat(circles[j].Centre) - centre;
                float inner = circles[j].Range - .5f, reach = radius + inner, square = to.sqrMagnitude;
                if (inner <= 0f || square >= reach * reach) continue;
                float away = Mathf.Sqrt(square);
                if (away + radius < inner) return (ulong.MaxValue, ulong.MaxValue);
                if (away + inner <= radius) continue;       // it lies in the middle of this one and hides nothing of its edge
                float middle = Mathf.Atan2(to.y, to.x), wide = Mathf.Acos(Mathf.Clamp((radius * radius + square - inner * inner) / (2f * radius * away), -1f, 1f));
                int from = Mathf.CeilToInt((middle - wide) / step), count = Mathf.FloorToInt((middle + wide) / step) - from + 1;
                if (count <= 0) continue;
                from = (from % Segments + Segments) % Segments;
                Cover(from, Mathf.Min(count, Segments - from));
                if (from + count > Segments) Cover(0, from + count - Segments);
            }
            return (low, high);

            void Cover(int from, int count)
            {
                if (from < 64) low |= Bits(from, Mathf.Min(count, 64 - from));
                if (from + count > 64) high |= Bits(Mathf.Max(0, from - 64), from + count - Mathf.Max(64, from));
            }
            static ulong Bits(int from, int count) => (count >= 64 ? ulong.MaxValue : (1UL << count) - 1) << from;
        }

        private void Ring(Vector3 centre, float radius, int segments, float width, Color32 color, (ulong Low, ulong High) hidden, bool dashed = false)
        {
            if ((hidden.Low & hidden.High) == ulong.MaxValue) return;
            bool Shown(int k) => ((k < 64 ? hidden.Low >> k : hidden.High >> (k - 64)) & 1) == 0;
            Vector3 Point(int k)
            {
                float angle = k * 2f * Mathf.PI / segments;
                var p = new Vector3(centre.x + Mathf.Cos(angle) * radius, 0f, centre.z + Mathf.Sin(angle) * radius);
                p.y = terrain.SurfaceHeight(p) + .4f;
                return p;
            }
            Vector3 a = default;
            int ready = -1;                 // the point that a holds
            for (int k = 1; k <= segments; k++)
            {
                if (!Shown(k - 1) || !Shown(k % segments) || dashed && k % 4 >= 2) continue;
                if (ready != k - 1) a = Point(k - 1);
                Vector3 b = Point(k);
                Segment(a, b, width, color);
                (a, ready) = (b, k);
            }
        }

        private void Segment(Vector3 a, Vector3 b, float width, Color32 color)
        {
            Vector3 along = b - a;
            along.y = 0f;
            if (along.sqrMagnitude < 1e-6f) return;
            Vector3 side = Vector3.Cross(Vector3.up, along.normalized) * (width * .5f);
            // Slightly longer than the gap so neighbouring segments overlap at the joints.
            Vector3 extend = along.normalized * (width * .25f);
            int start = vertices.Count;
            vertices.Add(a - extend - side);
            vertices.Add(a - extend + side);
            vertices.Add(b + extend + side);
            vertices.Add(b + extend - side);
            for (int i = 0; i < 4; i++) colors.Add(color);
            triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
            triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
        }

        private void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
            if (material != null) Destroy(material);
        }
    }
}
