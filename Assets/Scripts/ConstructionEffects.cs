using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rts.Ui
{
    /// <summary>
    /// Construction look of the Faction II match:
    /// - Anything Recoil reports with build progress below 1 is "printed" from the ground up (RTS/V3 Unit Build):
    ///   built part solid, hot weld line at the cut, the rest a teal hologram; a short flash when it completes.
    /// - Builders (engineers, HQ, factories) cast a scanner fan from their nano piece onto what they work on
    ///   (Subnautica scanner look): on a building in progress its scan line sweeps along the weld line;
    ///   repair sweeps over the hull; reclaim (amber) over the wreck.
    /// </summary>
    internal sealed class ConstructionEffects : MonoBehaviour
    {
        internal enum Work { Build, Repair, Reclaim }

        private const float FlashSeconds = .7f;
        // Green-teal scanner light (reference: Subnautica's scanner beam), same hue as the print glow.
        private static readonly Color BuildBeam = new Color(.32f, 1f, .78f) * 2.2f;
        private static readonly Color ReclaimBeam = new Color(1f, .52f, .16f) * 2.2f;
        private static readonly int BuildId = Shader.PropertyToID("_Build");

        private sealed class Site
        {
            internal Transform Model;
            internal MeshRenderer[] Renderers;
            internal Material[][] Original;
            internal float Target, Shown, Flash = -1f;
            internal Bounds Bounds;
            internal float Cut => Mathf.Lerp(Bounds.min.y - .05f, Bounds.max.y + .05f, Shown);
        }

        private sealed class Beam
        {
            internal Transform Origin, Target;
            internal Work Kind;
            internal Vector3 End;
            // Sweep phase per beam, and the up-down sweep of repair/reclaim scans.
            internal float Phase = Random.Range(0f, 6.28f), Height;
            internal bool Alive, Skipped;
            // Builders with two aimed arms: one laser per arm, each on its own half of the work.
            internal BuilderArms Arms;
            internal Vector3[] Ends;
        }

        private Camera view;
        private Shader buildShader;
        private Material beamMaterial;
        private Mesh mesh;
        private MeshRenderer beamRenderer;
        private readonly Dictionary<Transform, Site> sites = new();
        private readonly Dictionary<(Transform, Transform), Beam> beams = new();
        private readonly Dictionary<Material, Material> buildMaterials = new();
        private readonly Dictionary<Transform, Transform> nanoPieces = new();
        private MaterialPropertyBlock block;   // created in Attach: not allowed in a field initializer
        private readonly List<Vector3> vertices = new();
        private readonly List<Vector2> uvs = new(), modes = new();
        private readonly List<Color> colors = new();
        private readonly List<int> triangles = new();
        private readonly List<Transform> finished = new();
        private readonly List<(Transform, Transform)> gone = new();

        internal static ConstructionEffects Attach(Transform parent, Camera camera)
        {
            var host = new GameObject("Construction effects");
            host.transform.SetParent(parent, false);
            var effects = host.AddComponent<ConstructionEffects>();
            effects.view = camera;
            effects.block = new MaterialPropertyBlock();
            effects.buildShader = Resources.Load<Shader>("Faction2/V3Build");
            var beamShader = Resources.Load<Shader>("Faction2/BuildBeam");
            if (beamShader != null && beamShader.isSupported)
            {
                effects.beamMaterial = new Material(beamShader) { name = "Builder lasers" };
                effects.mesh = new Mesh { name = "Builder lasers" };
                effects.mesh.MarkDynamic();
                host.AddComponent<MeshFilter>().sharedMesh = effects.mesh;
                effects.beamRenderer = host.AddComponent<MeshRenderer>();
                effects.beamRenderer.sharedMaterial = effects.beamMaterial;
                effects.beamRenderer.shadowCastingMode = ShadowCastingMode.Off;
                effects.beamRenderer.receiveShadows = false;
                effects.beamRenderer.enabled = false;
            }
            return effects;
        }

        // ---------------------------------------------------------------- printing

        // Every snapshot, for every visible unit: Recoil build progress 0..1.
        internal void Progress(Transform model, float build)
        {
            if (sites.TryGetValue(model, out var site))
            {
                site.Target = build;
                return;
            }
            if (build >= .999f || buildShader == null || !buildShader.isSupported) return;
            site = new Site { Model = model, Target = build, Shown = build };
            site.Renderers = model.GetComponentsInChildren<MeshRenderer>(true);
            site.Original = new Material[site.Renderers.Length][];
            for (int i = 0; i < site.Renderers.Length; i++)
            {
                var renderer = site.Renderers[i];
                var original = renderer.sharedMaterials;
                site.Original[i] = original;
                var swapped = new Material[original.Length];
                for (int k = 0; k < original.Length; k++) swapped[k] = BuildVersion(original[k]);
                renderer.sharedMaterials = swapped;
                // No shadow of the finished shape while it is still being printed.
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
            site.Bounds = ModelBounds(site);
            sites[model] = site;
        }

        private Material BuildVersion(Material source)
        {
            if (source == null || source.shader == null || source.shader.name != "RTS/V3 Unit") return source;
            if (!buildMaterials.TryGetValue(source, out var copy))
            {
                copy = new Material(buildShader) { name = source.name + " (build)" };
                // After the terrain (queue 2000) so the additive hologram pass is not painted over by ground
                // drawn later in the opaque loop; still in the opaque range for the solid part.
                copy.renderQueue = 2450;
                copy.SetTexture("_BaseMap", source.GetTexture("_BaseMap"));
                copy.SetTexture("_Mask", source.GetTexture("_Mask"));
                copy.SetColor("_Team", source.GetColor("_Team"));
                copy.SetFloat("_Pbr", source.GetFloat("_Pbr"));
                buildMaterials[source] = copy;
            }
            return copy;
        }

        private static Bounds ModelBounds(Site site)
        {
            bool any = false;
            var bounds = new Bounds(site.Model.position, Vector3.zero);
            foreach (var renderer in site.Renderers)
            {
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                if (!any) (bounds, any) = (renderer.bounds, true);
                else bounds.Encapsulate(renderer.bounds);
            }
            return bounds;
        }

        private void UpdateSites(float deltaTime)
        {
            finished.Clear();
            foreach (var site in sites.Values)
            {
                if (site.Model == null) { finished.Add(site.Model); continue; }
                // Recoil progress arrives in steps (per snapshot, or in jumps when assisted): glide to it.
                site.Shown = Mathf.MoveTowards(site.Shown, site.Target, Mathf.Max(.02f, Mathf.Abs(site.Target - site.Shown) * 4f) * deltaTime);
                bool drawn = SquadTroopers.InView(site.Model.position);
                if (drawn) site.Bounds = ModelBounds(site);
                if (site.Target >= .999f && site.Shown >= .999f)
                {
                    if (site.Flash < 0f) site.Flash = 0f;
                    site.Flash += deltaTime / FlashSeconds;
                }
                float flash = site.Flash < 0f ? 0f : 1f - site.Flash;
                if (drawn) foreach (var renderer in site.Renderers)
                {
                    if (renderer == null) continue;
                    renderer.GetPropertyBlock(block);
                    block.SetVector(BuildId, new Vector4(site.Cut, site.Bounds.min.y, site.Bounds.max.y, flash * flash));
                    renderer.SetPropertyBlock(block);
                }
                if (site.Flash >= 1f) finished.Add(site.Model);
            }
            foreach (var model in finished)
            {
                if (model != null && sites.TryGetValue(model, out var site))
                {
                    for (int i = 0; i < site.Renderers.Length; i++)
                    {
                        if (site.Renderers[i] == null) continue;
                        site.Renderers[i].sharedMaterials = site.Original[i];
                        site.Renderers[i].shadowCastingMode = ShadowCastingMode.On;
                        site.Renderers[i].SetPropertyBlock(null);   // back into the SRP Batcher
                    }
                }
                sites.Remove(model);
            }
        }

        // ---------------------------------------------------------------- lasers

        // Called once per snapshot with every builder's current task; beams not listed again fade out.
        internal void BeginBeams()
        {
            foreach (var beam in beams.Values) beam.Alive = false;
        }

        // Check hook: ends of the lasers of a builder with aimed arms, null when it has none.
        internal Vector3[] TestLaserEnds(Transform builder)
        {
            foreach (var pair in beams) if (pair.Key.Item1 == builder) return pair.Value.Ends;
            return null;
        }

        internal void AddBeam(Transform builder, Transform target, Work kind)
        {
            if (builder == null || target == null) return;
            if (!beams.TryGetValue((builder, target), out var beam))
            {
                beam = beams[(builder, target)] = new Beam { Origin = NanoPiece(builder), Target = target };
                beam.End = ScanFace(beam, builder.position).Centre;
                if (builder.TryGetComponent(out beam.Arms))
                {
                    beam.Ends = new Vector3[beam.Arms.Count];
                    System.Array.Fill(beam.Ends, beam.End);
                }
            }
            beam.Kind = kind;
            beam.Alive = true;
        }

        internal void EndBeams()
        {
            gone.Clear();
            foreach (var entry in beams) if (!entry.Value.Alive) gone.Add(entry.Key);
            foreach (var key in gone) beams.Remove(key);
        }

        private Transform NanoPiece(Transform builder)
        {
            if (nanoPieces.TryGetValue(builder, out var piece) && piece != null) return piece;
            piece = builder;
            foreach (var child in builder.GetComponentsInChildren<Transform>(true))
                if (child.name == "nano") { piece = child; break; }
            nanoPieces[builder] = piece;
            return piece;
        }

        // The face of the work turned to the builder: its centre (at the weld line while printing, mid hull
        // otherwise), the horizontal direction across it and how far the scan may sweep.
        private (Vector3 Centre, Vector3 Along, float Spread) ScanFace(Beam beam, Vector3 from)
        {
            Bounds bounds;
            float height;
            if (sites.TryGetValue(beam.Target, out var site))
            {
                bounds = site.Bounds;
                height = Mathf.Clamp(site.Cut, bounds.min.y + .1f, bounds.max.y - .05f);
            }
            else
            {
                bounds = WorldBounds(beam.Target);
                height = bounds.center.y;
                beam.Height = bounds.extents.y * .5f;
            }
            Vector3 toward = new Vector3(from.x - bounds.center.x, 0f, from.z - bounds.center.z);
            toward = toward.sqrMagnitude > .01f ? toward.normalized : Vector3.forward;
            Vector3 along = Vector3.Cross(Vector3.up, toward);
            // Aim a little inside the box face: models are rounded and stepped, so the box face floats in front of
            // them. The part of the fan inside the model is hidden by the depth test, so it stops on the surface.
            float depth = Mathf.Abs(toward.x) * bounds.extents.x + Mathf.Abs(toward.z) * bounds.extents.z;
            var centre = bounds.center + toward * depth * .45f;
            centre.y = height;
            // Half the face width across the line of sight.
            float spread = Mathf.Abs(along.x) * bounds.extents.x + Mathf.Abs(along.z) * bounds.extents.z;
            return (centre, along, spread * .6f);
        }

        private static Bounds WorldBounds(Transform target)
        {
            bool any = false;
            var bounds = new Bounds(target.position + Vector3.up, Vector3.one);
            foreach (var renderer in target.GetComponentsInChildren<MeshRenderer>())
            {
                if (!renderer.enabled) continue;
                if (!any) (bounds, any) = (renderer.bounds, true);
                else bounds.Encapsulate(renderer.bounds);
            }
            return bounds;
        }

        private void DrawBeams(float deltaTime)
        {
            vertices.Clear(); uvs.Clear(); modes.Clear(); colors.Clear(); triangles.Clear();
            if (beamRenderer == null) return;
            var eye = view.transform.position;
            float perPixel = 2f * Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad) / Mathf.Max(1, view.pixelHeight);
            float now = Time.time;
            foreach (var beam in beams.Values)
            {
                if (beam.Origin == null || beam.Target == null || !beam.Origin.gameObject.activeInHierarchy
                    || !beam.Target.gameObject.activeInHierarchy) continue;
                Vector3 start = beam.Origin.position;
                bool wasSkipped = beam.Skipped;
                beam.Skipped = !SquadTroopers.InView(start) && !SquadTroopers.InView(beam.Target.position);
                if (beam.Skipped) continue;
                // Scanner fan (Subnautica-style): a translucent wedge from the nano piece to a short scan line on
                // the work that sweeps back and forth: along the weld line on a site in progress, over the hull
                // for repair and reclaim.
                var (centre, along, spread) = ScanFace(beam, start);
                if (beam.Arms != null) { DrawArms(beam, centre, along, spread, wasSkipped, now, deltaTime, eye, perPixel); continue; }
                float sweep = Mathf.Sin(now * 1.7f + beam.Phase) * spread;
                Vector3 aim = centre + along * sweep;
                if (!sites.ContainsKey(beam.Target)) aim.y += Mathf.Sin(now * 1.1f + beam.Phase * 2f) * beam.Height;
                beam.End = wasSkipped ? aim : Vector3.Lerp(beam.End, aim, 1f - Mathf.Exp(-10f * deltaTime));
                Color color = beam.Kind == Work.Reclaim ? ReclaimBeam : BuildBeam;
                float distance = Vector3.Distance(eye, beam.End);
                float half = Mathf.Clamp(spread * .45f, .7f, 2.6f);
                // Horizontal fan to the scan line, and a thinner upright one so the wedge has volume from any side.
                Fan(start, beam.End - along * half, beam.End + along * half, color);
                Fan(start, beam.End - Vector3.up * half * .35f, beam.End + Vector3.up * half * .35f, color * .45f);
                float glow = Mathf.Max(.3f, 7f * distance * perPixel);
                Sprite(start, glow * 1.6f, color, eye);
                Sprite(beam.End, glow * 1.4f, color * .6f, eye);
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, modes);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 16384f);
            beamRenderer.enabled = vertices.Count > 0;
        }

        // One laser per arm: the arm points its barrel at its own half of the work and the fan starts once it is lined up.
        private void DrawArms(Beam beam, Vector3 centre, Vector3 along, float spread, bool jump, float now, float deltaTime, Vector3 eye, float perPixel)
        {
            // Half the width of the work, measured from its pivot to the nearer side: a barrel or crane sticking out on one
            // side must not pull a laser into the air beside the building.
            float shift = Vector3.Dot(beam.Target.position - centre, along);
            float face = Mathf.Max(.5f, spread / .6f - Mathf.Abs(shift));
            centre += along * shift;
            float top = sites.TryGetValue(beam.Target, out var site) ? site.Bounds.max.y - .3f : centre.y + beam.Height;
            Color color = beam.Kind == Work.Reclaim ? ReclaimBeam : BuildBeam;
            for (int i = 0; i < beam.Ends.Length; i++)
            {
                float offset = beam.Arms.Side(i, along) * face * (.45f + .3f * Mathf.Sin(now * 1.7f + beam.Phase + i * 1.3f));
                Vector3 aim = centre + along * offset;
                if (site == null) aim.y += Mathf.Sin(now * 1.1f + beam.Phase * 2f + i) * beam.Height;
                offset = Mathf.Clamp(offset + beam.Arms.CabClearance(i, aim, along), -face * .95f, face * .95f);
                aim = new Vector3(centre.x + along.x * offset, aim.y, centre.z + along.z * offset);
                // Still behind the cab: work higher up on the blueprint, over the roof.
                aim.y = Mathf.Max(aim.y, Mathf.Min(top, aim.y + beam.Arms.RoofClearance(i, aim)));
                Vector3 end = beam.Ends[i] = jump ? aim : Vector3.Lerp(beam.Ends[i], aim, 1f - Mathf.Exp(-10f * deltaTime));
                if (!beam.Arms.Aim(i, end, deltaTime)) continue;
                Vector3 start = beam.Arms.Tip(i);
                float half = Mathf.Clamp(face * .2f, .35f, 1.5f);
                Fan(start, end - along * half, end + along * half, color);
                Fan(start, end - Vector3.up * half * .35f, end + Vector3.up * half * .35f, color * .45f);
                float glow = Mathf.Max(.3f, 7f * Vector3.Distance(eye, end) * perPixel);
                Sprite(start, glow * 1.2f, color, eye);
                Sprite(end, glow * 1.2f, color * .6f, eye);
            }
        }

        // Wedge from the apex to the segment left-right, in rows so "across" interpolates cleanly to the tip.
        // uv.x = 0 at the apex .. 1 at the scan line, uv.y = 0..1 across; mode 2 in RTS/Build Beam.
        private void Fan(Vector3 apex, Vector3 left, Vector3 right, Color color)
        {
            const int Rows = 8;
            int start = vertices.Count;
            for (int i = 0; i <= Rows; i++)
            {
                float t = i / (float)Rows;
                vertices.Add(Vector3.Lerp(apex, left, t));
                vertices.Add(Vector3.Lerp(apex, right, t));
                uvs.Add(new Vector2(t, 0f));
                uvs.Add(new Vector2(t, 1f));
                modes.Add(new Vector2(2f, 0f)); modes.Add(new Vector2(2f, 0f));
                colors.Add(color); colors.Add(color);
                if (i == 0) continue;
                int k = start + (i - 1) * 2;
                triangles.Add(k); triangles.Add(k + 1); triangles.Add(k + 3);
                triangles.Add(k); triangles.Add(k + 3); triangles.Add(k + 2);
            }
        }

        private void Sprite(Vector3 centre, float size, Color color, Vector3 eye)
        {
            var camera = view.transform;
            Vector3 r = camera.right * size * .5f, u = camera.up * size * .5f;
            // Pull glows a little toward the camera so they are not cut by the surface they sit on.
            centre += (eye - centre).normalized * Mathf.Min(.6f, size * .4f);
            int start = vertices.Count;
            vertices.Add(centre - r - u); vertices.Add(centre - r + u); vertices.Add(centre + r + u); vertices.Add(centre + r - u);
            uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(0, 1)); uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(1, 0));
            for (int i = 0; i < 4; i++) { modes.Add(Vector2.right); colors.Add(color); }
            triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
            triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
        }

        private static readonly Unity.Profiling.ProfilerMarker Mark = new("RTS.Construction");

        private void LateUpdate()
        {
            using var marker = Mark.Auto();
            float deltaTime = Time.deltaTime;
            SquadTroopers.RefreshView();
            UpdateSites(deltaTime);
            DrawBeams(deltaTime);
        }

        internal int ActiveSites => sites.Count;
        internal int ActiveBeams => beams.Count;

        private void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
            if (beamMaterial != null) Destroy(beamMaterial);
            foreach (var material in buildMaterials.Values) Destroy(material);
        }
    }
}
