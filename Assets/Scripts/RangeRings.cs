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
        private static readonly Color32 RangeColor = new(122, 219, 255, 235);
        private static readonly Color32 JammerColor = new(205, 130, 255, 235);
        private static readonly Color32 MinimumColor = new(255, 48, 36, 242);

        private GalanganPathTest terrain;
        private Mesh mesh;
        private Material material;
        private MeshRenderer view;
        private readonly List<Vector3> vertices = new();
        private readonly List<Color32> colors = new();
        private readonly List<int> triangles = new();
        private readonly List<int> neighbours = new();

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
                float width = Mathf.Max(.35f, 3f * metersPerPixel), thin = Mathf.Max(.3f, 2.4f * metersPerPixel);
                for (int i = 0; i < circles.Count; i++)
                {
                    var circle = circles[i];
                    FindNeighbours(circles, i);
                    Ring(circle.Centre, circle.Range, Segments, width, RangeColor, circles, true);
                    if (circle.Minimum > 0f) Ring(circle.Centre, circle.Minimum, MinimumSegments, thin, MinimumColor, circles, false);
                }
                for (int i = 0; i < jammers.Count; i++)
                {
                    FindNeighbours(jammers, i);
                    Ring(jammers[i].Centre, jammers[i].Range, Segments, thin, JammerColor, jammers, true, true);
                }
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 8192f);
            view.enabled = vertices.Count > 0;
        }

        private void FindNeighbours(List<Circle> circles, int i)
        {
            neighbours.Clear();
            for (int j = 0; j < circles.Count; j++)
            {
                if (j == i) continue;
                float reach = circles[i].Range + circles[j].Range;
                if ((Flat(circles[j].Centre) - Flat(circles[i].Centre)).sqrMagnitude < reach * reach) neighbours.Add(j);
            }
        }

        private static Vector2 Flat(Vector3 point) => new(point.x, point.z);

        private bool Covered(Vector3 point, List<Circle> circles)
        {
            foreach (int j in neighbours)
            {
                float inner = circles[j].Range - .5f;
                if ((Flat(point) - Flat(circles[j].Centre)).sqrMagnitude < inner * inner) return true;
            }
            return false;
        }

        private void Ring(Vector3 centre, float radius, int segments, float width, Color32 color, List<Circle> circles,
            bool merge, bool dashed = false)
        {
            Vector3 Point(int k)
            {
                float angle = k * 2f * Mathf.PI / segments;
                var p = new Vector3(centre.x + Mathf.Cos(angle) * radius, 0f, centre.z + Mathf.Sin(angle) * radius);
                p.y = terrain.SurfaceHeight(p) + .4f;
                return p;
            }
            Vector3 a = Point(0);
            bool aShown = !merge || !Covered(a, circles);
            for (int k = 1; k <= segments; k++)
            {
                Vector3 b = Point(k);
                bool bShown = !merge || !Covered(b, circles);
                if (aShown && bShown && (!dashed || k % 4 < 2)) Segment(a, b, width, color);
                (a, aShown) = (b, bShown);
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
