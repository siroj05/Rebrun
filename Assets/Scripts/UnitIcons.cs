using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rts.Ui
{
    /// <summary>
    /// Strategic unit icons for far zoom, like the v3 / Recoil icon view: one team-coloured symbol per unit type
    /// (v3 icontypes, atlas from Tools/build_unit_icons.py), constant size in screen pixels, drawn over the terrain.
    /// They fade in as the camera pulls back; selected units get a lighter icon.
    /// </summary>
    internal sealed class UnitIcons : MonoBehaviour
    {
        internal struct Icon
        {
            internal Vector3 Position;
            internal int Type;
            internal Color Color;
            internal bool Selected;
        }

        // Fade in between these view half-heights (metres at the focus): models are still readable below.
        private const float FadeStart = 75f, FadeEnd = 115f;
        // Icon height in pixels for icontypes size 1.
        private const float BasePixels = 24f;

        [Serializable] private sealed class Atlas { public int grid; public string[] cells; public float[] sizes; }

        private Atlas atlas;
        private Camera view;
        private Mesh mesh;
        private Material material;
        private MeshRenderer view3d;
        private readonly List<Vector3> vertices = new();
        private readonly List<Vector2> uvs = new();
        private readonly List<Color> colors = new();
        private readonly List<int> triangles = new();
        private readonly List<(Vector3 Centre, float Radius, int Index)> hits = new();

        // 0 = hidden (close zoom), 1 = fully shown.
        internal float Shown { get; private set; }

        internal static UnitIcons Attach(Transform parent, Camera camera)
        {
            var host = new GameObject("Unit icons");
            host.transform.SetParent(parent, false);
            var icons = host.AddComponent<UnitIcons>();
            icons.view = camera;
            var json = Resources.Load<TextAsset>("Faction2/UnitIcons");
            var texture = Resources.Load<Texture2D>("Faction2/UnitIcons");
            var shader = Resources.Load<Shader>("Faction2/UnitIcon");
            if (json == null || texture == null || shader == null || !shader.isSupported) return icons;
            icons.atlas = JsonUtility.FromJson<Atlas>(json.text);
            texture.wrapMode = TextureWrapMode.Clamp;
            icons.material = new Material(shader) { name = "Unit icons", mainTexture = texture };
            icons.mesh = new Mesh { name = "Unit icons" };
            icons.mesh.MarkDynamic();
            host.AddComponent<MeshFilter>().sharedMesh = icons.mesh;
            icons.view3d = host.AddComponent<MeshRenderer>();
            icons.view3d.sharedMaterial = icons.material;
            icons.view3d.shadowCastingMode = ShadowCastingMode.Off;
            icons.view3d.receiveShadows = false;
            icons.view3d.enabled = false;
            return icons;
        }

        // Atlas cell of a v3 icon type; unknown types use the generic building square, as in icontypes "default".
        internal int TypeIndex(string iconType)
        {
            if (atlas == null) return 0;
            int index = Array.IndexOf(atlas.cells, iconType);
            return index >= 0 ? index : Math.Max(0, Array.IndexOf(atlas.cells, "bangunan"));
        }

        internal void Draw(List<Icon> icons)
        {
            if (mesh == null || view == null) return;
            float scale = view.orthographicSize;   // half view height at the focus (see GalanganPathTest)
            float t = Mathf.InverseLerp(FadeStart, FadeEnd, scale);
            Shown = t * t * (3f - 2f * t);
            vertices.Clear();
            uvs.Clear();
            colors.Clear();
            triangles.Clear();
            hits.Clear();
            if (Shown > .01f)
            {
                var eye = view.transform;
                Vector3 right = eye.right, up = eye.up, forward = eye.forward, origin = eye.position;
                float perPixel = 2f * Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad) / Mathf.Max(1, view.pixelHeight);
                float cell = 1f / atlas.grid;
                for (int i = 0; i < icons.Count; i++)
                {
                    var icon = icons[i];
                    Vector3 centre = icon.Position + Vector3.up * 2f;
                    float depth = Vector3.Dot(centre - origin, forward);
                    if (depth <= view.nearClipPlane) continue;
                    float size = atlas.sizes[icon.Type] * (icon.Selected ? 1.15f : 1f);
                    // The atlas cell is a little larger than the symbol (52 of 64 px).
                    float half = .5f * BasePixels * size * (64f / 52f) * depth * perPixel;
                    Vector3 r = right * half, u = up * half;
                    int start = vertices.Count;
                    vertices.Add(centre - r - u);
                    vertices.Add(centre - r + u);
                    vertices.Add(centre + r + u);
                    vertices.Add(centre + r - u);
                    float x = icon.Type % atlas.grid * cell, y = 1f - (icon.Type / atlas.grid + 1) * cell;
                    uvs.Add(new Vector2(x, y));
                    uvs.Add(new Vector2(x, y + cell));
                    uvs.Add(new Vector2(x + cell, y + cell));
                    uvs.Add(new Vector2(x + cell, y));
                    // Team colour in sRGB terms; a lift so tonemapping keeps it saturated and bright.
                    Color color = icon.Selected ? Color.Lerp(icon.Color, Color.white, .45f) : icon.Color;
                    color = color.linear * 1.6f;
                    color.a = Shown;
                    for (int k = 0; k < 4; k++) colors.Add(color);
                    triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
                    triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
                    hits.Add((centre, .5f * BasePixels * size, i));
                }
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 16384f);
            view3d.enabled = vertices.Count > 0;
        }

        /// <summary>From the middle of an icon to its edge, in screen pixels.</summary>
        internal float HalfPixels(int type) => atlas == null ? 0f : .5f * BasePixels * atlas.sizes[type];

        // True when icons are fully shown and this unit's icon is at least as large on screen as its model
        // (size = the model's longest side in metres).
        internal bool Covers(Vector3 position, int type, float size)
        {
            if (atlas == null || mesh == null || view == null || view.orthographicSize < FadeEnd) return false;
            var eye = view.transform;
            float depth = Vector3.Dot(position + Vector3.up * 2f - eye.position, eye.forward);
            float perPixel = 2f * Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad) / Mathf.Max(1, view.pixelHeight);
            return depth > view.nearClipPlane && size <= BasePixels * atlas.sizes[type] * depth * perPixel;
        }

        // Index into the last Draw list of the icon under a screen point, or -1 (icons must be mostly shown).
        internal int Hit(Vector2 screen)
        {
            if (Shown < .5f) return -1;
            int best = -1;
            float bestDistance = float.MaxValue;
            foreach (var (centre, radius, index) in hits)
            {
                Vector3 point = view.WorldToScreenPoint(centre);
                if (point.z <= 0f) continue;
                float distance = Vector2.Distance(screen, point);
                if (distance <= radius + 3f && distance < bestDistance) (best, bestDistance) = (index, distance);
            }
            return best;
        }

        private void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
            if (material != null) Destroy(material);
        }
    }
}
