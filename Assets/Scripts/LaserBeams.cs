using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rts.Ui
{
    /// <summary>Sniper Mech F1 laser (2026-12-20): Recoil fires a hitscan BeamLaser; the FX gadget reports the muzzle and
    /// the hit point ("laser" combat event) and this draws the beam like the Blender demo: a blue-white core out of
    /// `moncong`, a glow at both ends and a blue light on the hit, about a third of a second (demo frames 139-148).
    /// Uses the builder laser shader (RTS/Build Beam: mode 0 strip, mode 1 glow sprite).</summary>
    internal sealed class LaserBeams : MonoBehaviour
    {
        private const float Life = .34f, Hold = .1f;
        private static readonly Color Core = new Color(.22f, .62f, 1f) * 3.2f;

        private sealed class Beam
        {
            internal Transform Muzzle;
            internal Vector3 Start, End;
            internal float Born;
            internal Light Light;
        }

        private readonly List<Beam> beams = new();
        private readonly Stack<Light> spareLights = new();
        private readonly List<Vector3> vertices = new();
        private readonly List<Vector2> uvs = new(), modes = new();
        private readonly List<Color> colors = new();
        private readonly List<int> triangles = new();
        private Camera view;
        private Mesh mesh;
        private MeshRenderer beamRenderer;
        internal int Fired { get; private set; }
        internal int Active => beams.Count;

        internal static LaserBeams Attach(Transform parent, Camera camera)
        {
            var host = new GameObject("Laser beams");
            host.transform.SetParent(parent, false);
            var lasers = host.AddComponent<LaserBeams>();
            lasers.view = camera;
            var shader = Resources.Load<Shader>("Faction2/BuildBeam");
            if (shader == null || !shader.isSupported) return lasers;
            lasers.mesh = new Mesh { name = "Laser beams" };
            lasers.mesh.MarkDynamic();
            host.AddComponent<MeshFilter>().sharedMesh = lasers.mesh;
            lasers.beamRenderer = host.AddComponent<MeshRenderer>();
            lasers.beamRenderer.sharedMaterial = new Material(shader) { name = "Laser beams" };
            lasers.beamRenderer.shadowCastingMode = ShadowCastingMode.Off;
            lasers.beamRenderer.receiveShadows = false;
            lasers.beamRenderer.enabled = false;
            return lasers;
        }

        /// <summary>muzzle: the shooter's Unity `moncong` (beam start follows it while it shows), or null.</summary>
        internal void Fire(Transform muzzle, Vector3 start, Vector3 end)
        {
            Fired++;
            var light = spareLights.Count > 0 ? spareLights.Pop() : NewLight();
            light.transform.position = end + Vector3.up * .6f;
            light.enabled = true;
            beams.Add(new Beam { Muzzle = muzzle, Start = muzzle != null ? muzzle.position : start, End = end, Born = Time.time, Light = light });
        }

        private Light NewLight()
        {
            var go = new GameObject("Laser hit light");
            go.transform.SetParent(transform, false);
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(.35f, .65f, 1f);
            light.range = 9f;
            light.shadows = LightShadows.None;
            return light;
        }

        private void LateUpdate()
        {
            vertices.Clear(); uvs.Clear(); modes.Clear(); colors.Clear(); triangles.Clear();
            float now = Time.time;
            for (int i = beams.Count - 1; i >= 0; i--)
            {
                var beam = beams[i];
                float age = now - beam.Born;
                if (age >= Life)
                {
                    beam.Light.enabled = false;
                    spareLights.Push(beam.Light);
                    beams.RemoveAt(i);
                    continue;
                }
                float fade = age < Hold ? 1f : 1f - (age - Hold) / (Life - Hold);
                fade *= fade;
                beam.Light.intensity = 40f * fade;
                if (beam.Muzzle != null && beam.Muzzle.gameObject.activeInHierarchy) beam.Start = beam.Muzzle.position;
                if (beamRenderer == null || view == null) continue;
                Vector3 eye = view.transform.position;
                Color color = Core * fade;
                float width = Pixels(beam.End, eye, 3.5f, .32f) * (age < .05f ? 1.5f : 1f);
                Strip(beam.Start, beam.End, width, color, eye);
                Strip(beam.Start, beam.End, width * 3.2f, color * .35f, eye);
                Sprite(beam.Start, Pixels(beam.Start, eye, 16f, 1.4f), color, eye);
                Sprite(beam.End, Pixels(beam.End, eye, 22f, 2.2f), color * 1.3f, eye);
            }
            if (beamRenderer == null) return;
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, modes);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 16384f);
            beamRenderer.enabled = vertices.Count > 0;
        }

        // At least `pixels` wide on screen (zoomed-out RTS view), never under `metres`.
        private float Pixels(Vector3 at, Vector3 eye, float pixels, float metres)
        {
            float perPixel = view.orthographic
                ? 2f * view.orthographicSize / Mathf.Max(1, view.pixelHeight)
                : 2f * Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad) * Vector3.Distance(eye, at) / Mathf.Max(1, view.pixelHeight);
            return Mathf.Max(metres, pixels * perPixel);
        }

        // Camera-facing strip; uv.x = metres along, uv.y = 0..1 across (mode 0).
        private void Strip(Vector3 a, Vector3 b, float width, Color color, Vector3 eye)
        {
            Vector3 along = b - a;
            float length = along.magnitude;
            if (length < .01f) return;
            Vector3 toEye = view.orthographic ? -view.transform.forward : (eye - (a + b) * .5f).normalized;
            Vector3 side = Vector3.Cross(along / length, toEye);
            if (side.sqrMagnitude < 1e-6f) return;
            side = side.normalized * width * .5f;
            int start = vertices.Count;
            vertices.Add(a - side); vertices.Add(a + side); vertices.Add(b + side); vertices.Add(b - side);
            uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(0, 1)); uvs.Add(new Vector2(length, 1)); uvs.Add(new Vector2(length, 0));
            for (int i = 0; i < 4; i++) { modes.Add(Vector2.zero); colors.Add(color); }
            triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
            triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
        }

        private void Sprite(Vector3 centre, float size, Color color, Vector3 eye)
        {
            var camera = view.transform;
            Vector3 r = camera.right * size * .5f, u = camera.up * size * .5f;
            centre += (eye - centre).normalized * Mathf.Min(.6f, size * .4f);
            int start = vertices.Count;
            vertices.Add(centre - r - u); vertices.Add(centre - r + u); vertices.Add(centre + r + u); vertices.Add(centre + r - u);
            uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(0, 1)); uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(1, 0));
            for (int i = 0; i < 4; i++) { modes.Add(Vector2.right); colors.Add(color); }
            triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
            triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
        }
    }
}
