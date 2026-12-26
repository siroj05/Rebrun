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
            // A slab with posts on it gets most of the time, not a fifth of it.
            internal float Slab;
            internal float Cut
            {
                get
                {
                    const float most = .7f;
                    float from = Bounds.min.y - .05f, to = Bounds.max.y + .05f, top = from + Slab;
                    if (Slab <= 0f) return Mathf.Lerp(from, to, Shown);
                    return Shown < most ? Mathf.Lerp(from, top, Shown / most) : Mathf.Lerp(top, to, (Shown - most) / (1f - most));
                }
            }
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
            // Buildings with a laser on each side of the work (Vehicle Factory F2): one fan per laser.
            internal Transform[] Lasers;
            internal Vector3[] Ends, Halves;
            // Of a work in progress: a laser ends where the work is at the height of the weld line, not in the air beside it.
            internal Shape Shape;
        }

        // Where the surface of a model is, in cells of height, width and length: lasers end on it. Read once per unit type from its
        // triangles, on another thread (some tens of milliseconds). Never ready for a squad, which has no mesh of its own.
        private sealed class Shape
        {
            private const int High = 28, Wide = 40, Long = 40;
            private readonly bool[] filled = new bool[High * Wide * Long];
            private Vector3 low, size;
            private volatile bool ready;
            internal bool Ready => ready;

            internal Shape(Transform model)
            {
                var parts = new List<(Matrix4x4, Vector3[], int[])>();
                foreach (var filter in model.GetComponentsInChildren<MeshFilter>())
                    if (filter.TryGetComponent(out MeshRenderer renderer) && renderer.enabled)
                        parts.Add((model.worldToLocalMatrix * filter.transform.localToWorldMatrix, filter.sharedMesh.vertices, filter.sharedMesh.triangles));
                if (parts.Count > 0) System.Threading.Tasks.Task.Run(() => Read(parts));
            }

            private void Read(List<(Matrix4x4, Vector3[], int[])> parts)
            {
                var points = new List<Vector3>();
                var corners = new List<int>();
                foreach (var (place, vertices, triangles) in parts)
                {
                    int first = points.Count;
                    foreach (int corner in triangles) corners.Add(first + corner);
                    foreach (var vertex in vertices) points.Add(place.MultiplyPoint3x4(vertex));
                }
                Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
                foreach (var point in points) (min, max) = (Vector3.Min(min, point), Vector3.Max(max, point));
                min.y = Mathf.Max(min.y, -.5f);   // a shaft in the ground takes no part in this
                (low, size) = (min, Vector3.Max(max - min, Vector3.one * .1f));
                float cell = Mathf.Min(size.y / High, size.x / Wide, size.z / Long);
                for (int i = 0; i < corners.Count; i += 3)
                {
                    Vector3 a = points[corners[i]], b = points[corners[i + 1]] - a, c = points[corners[i + 2]] - a;
                    int steps = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(Mathf.Max(b.sqrMagnitude, c.sqrMagnitude, (b - c).sqrMagnitude)) / cell), 1, 120);
                    for (int j = 0; j <= steps; j++)
                        for (int k = 0; k <= steps - j; k++)
                        {
                            var point = a + b * ((float)j / steps) + c * ((float)k / steps);
                            if (point.y >= low.y) filled[Cell(Row(point.y), Across(point.x), Column(point.z))] = true;
                        }
                }
                // A height without anything takes over the one below it.
                const int Layer = Wide * Long;
                for (int row = 1; row < High; row++)
                    if (System.Array.IndexOf(filled, true, row * Layer, Layer) < 0) System.Array.Copy(filled, (row - 1) * Layer, filled, row * Layer, Layer);
                ready = true;
            }

            private int Row(float y) => Mathf.Clamp((int)((y - low.y) / size.y * High), 0, High - 1);
            private int Across(float x) => Mathf.Clamp((int)((x - low.x) / size.x * Wide), 0, Wide - 1);
            private int Column(float z) => Mathf.Clamp((int)((z - low.z) / size.z * Long), 0, Long - 1);
            private static int Cell(int row, int across, int column) => (row * Wide + across) * Long + column;

            // The line through two places, at the height of the second one: how far behind that (negative: before it) it first meets
            // the model. NaN: it passes beside everything.
            internal float Meets(Vector3 from, Vector3 to)
            {
                Vector3 way = new Vector3(to.x - from.x, 0f, to.z - from.z).normalized;
                float enter = -1e4f, leave = 1e4f;
                for (int axis = 0; axis < 3; axis += 2)
                {
                    if (Mathf.Abs(way[axis]) < 1e-4f)
                    {
                        if (to[axis] < low[axis] || to[axis] > low[axis] + size[axis]) return float.NaN;
                        continue;
                    }
                    float one = (low[axis] - to[axis]) / way[axis], two = one + size[axis] / way[axis];
                    (enter, leave) = (Mathf.Max(enter, Mathf.Min(one, two)), Mathf.Min(leave, Mathf.Max(one, two)));
                }
                if (way == Vector3.zero) return 0f;
                float step = Mathf.Min(size.x / Wide, size.z / Long) * .5f;
                int row = Row(to.y);
                for (float at = enter; at <= leave; at += step)
                    if (filled[Cell(row, Across(to.x + way.x * at), Column(to.z + way.z * at))]) return at;
                return float.NaN;
            }

            // How far out the model reaches to the left (side -1) or to the right (1) in one cell of height and length. NaN: nothing there.
            private float Reach(int row, int column, int side)
            {
                if (column < 0 || column >= Long) return float.NaN;
                for (int i = side < 0 ? 0 : Wide - 1; i >= 0 && i < Wide; i -= side)
                    if (filled[Cell(row, i, column)]) return low.x + (side < 0 ? i : i + 1) * size.x / Wide;
                return float.NaN;
            }

            // The surface straight across from a place to the left or the right of the model, up to `half` to the front and to the back
            // of that place. Where the model does not reach so far, the part of it that is nearest.
            internal (Vector3 Back, Vector3 Front) Line(Vector3 beside, float half)
            {
                int row = Row(beside.y), side = beside.x < 0f ? -1 : 1, column = Column(beside.z), back = column;
                bool There(int at) => !float.IsNaN(Reach(row, at, side));
                for (int away = 1; away < Long && !There(back); away++) back = There(column - away) ? column - away : column + away;
                int front = back;
                while (There(back - 1)) back--;
                while (There(front + 1)) front++;
                float step = size.z / Long, from = low.z + back * step, to = low.z + (front + 1) * step, z = Mathf.Clamp(beside.z, from, to);
                // A little inside, so the depth test ends the fan on the surface.
                Vector3 On(float along) => new(Reach(row, Mathf.Clamp(Column(along), back, front), side) - side * .12f, beside.y, along);
                return (On(Mathf.Max(from, z - half)), On(Mathf.Min(to, z + half)));
            }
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
        private readonly Dictionary<Mesh, Shape> shapes = new();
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
            site.Slab = Slab(model, site.Bounds);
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
            return AboveGround(bounds, site.Model);
        }

        // How high the slab is that everything else of a building stands on (Barracks T2 F2: its click box is only that high), 0 for others.
        private static float Slab(Transform model, Bounds bounds) =>
            model.TryGetComponent(out BoxCollider box) && box.size.y + .1f < bounds.size.y * .5f ? box.size.y + .1f : 0f;

        // Without the shaft of a building that reaches down into the ground (Barracks T2 F2).
        private static Bounds AboveGround(Bounds bounds, Transform model)
        {
            float floor = model.position.y;
            if (bounds.min.y < floor - 1f) bounds.min = new Vector3(bounds.min.x, floor, bounds.min.z);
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

        // Check hook: ends of the lasers of a builder that has more than one, null for the others.
        internal Vector3[] TestLaserEnds(Transform builder)
        {
            foreach (var pair in beams) if (pair.Key.Item1 == builder) return pair.Value.Shape is { Ready: false } ? null : pair.Value.Ends;
            return null;
        }

        internal void AddBeam(Transform builder, Transform target, Work kind)
        {
            if (builder == null || target == null) return;
            if (!beams.TryGetValue((builder, target), out var beam))
            {
                beam = beams[(builder, target)] = new Beam { Origin = NanoPiece(builder), Target = target };
                beam.End = ScanFace(beam, builder.position).Centre;
                if (kind == Work.Build || Slab(target, WorldBounds(target)) > 0f) beam.Shape = ShapeOf(target);
                if (builder.TryGetComponent(out beam.Arms))
                {
                    beam.Ends = new Vector3[beam.Arms.Count];
                    System.Array.Fill(beam.Ends, beam.End);
                }
                else if (SideLasers(builder) is { } lasers)
                {
                    beam.Lasers = lasers;
                    (beam.Ends, beam.Halves) = (new Vector3[lasers.Length], new Vector3[lasers.Length]);
                    beam.Skipped = true;   // the first frame starts on the work instead of sliding there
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

        // Every nano piece of a building that has more than one ("nano", "nano2"), null for the others.
        private static Transform[] SideLasers(Transform builder)
        {
            List<Transform> found = null;
            foreach (var child in builder.GetComponentsInChildren<Transform>(true))
                if (child.name is "nano" or "nano2") (found ??= new()).Add(child);
            return found is { Count: > 1 } ? found.ToArray() : null;
        }

        // Units of one type share their meshes.
        private Shape ShapeOf(Transform model)
        {
            var filter = model.GetComponentInChildren<MeshFilter>();
            if (filter == null) return null;
            if (!shapes.TryGetValue(filter.sharedMesh, out var found)) found = shapes[filter.sharedMesh] = new Shape(model);
            return found;
        }

        private static float Meets(Beam beam, Vector3 from, Vector3 aim) =>
            beam.Shape.Meets(beam.Target.InverseTransformPoint(from), beam.Target.InverseTransformPoint(aim));

        // How far the work goes out from `middle` at that height, seen from the laser: less than `face` when there is only a flat yard
        // beside a block, or nothing beside a barrel.
        private static float Extent(Beam beam, Vector3 from, Vector3 middle, Vector3 outward, float face)
        {
            if (beam.Shape is { Ready: true })
                for (float at = face * .95f; at > 0f; at -= .4f)
                    if (!float.IsNaN(Meets(beam, from, middle + outward * at))) return at / .95f;
            return face;
        }

        // Where a laser with this aim ends: there when the work is there, farther back when it is behind that, and toward the middle
        // and past it when the laser would pass through a gap.
        private static Vector3 OnWork(Beam beam, Vector3 from, Vector3 aim, Vector3 middle, Vector3 along, float face)
        {
            if (beam.Shape is not { Ready: true }) return aim;
            float offset = Vector3.Dot(aim - middle, along);
            for (float moved = 0f; moved < Mathf.Abs(offset) + face; moved += .4f)
            {
                var at = aim - along * (offset < 0f ? -moved : moved);
                float behind = Meets(beam, from, at);
                if (float.IsNaN(behind)) continue;
                return behind <= 0f ? at : at + new Vector3(at.x - from.x, 0f, at.z - from.z).normalized * (behind + .3f);
            }
            return aim;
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
                // On the slab itself, not in the air between the posts on it.
                if (Slab(beam.Target, bounds) is > 0f and var slab) (height, beam.Height) = (bounds.min.y + slab * .75f, slab * .15f);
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
            return AboveGround(bounds, target);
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
                if (beam.Lasers != null) { DrawSideLasers(beam, wasSkipped, deltaTime, eye, perPixel); continue; }
                // Scanner fan (Subnautica-style): a translucent wedge from the nano piece to a short scan line on
                // the work that sweeps back and forth: along the weld line on a site in progress, over the hull
                // for repair and reclaim.
                var (centre, along, spread) = ScanFace(beam, start);
                if (beam.Arms != null) { DrawArms(beam, centre, along, spread, wasSkipped, now, deltaTime, eye, perPixel); continue; }
                float sweep = Mathf.Sin(now * 1.7f + beam.Phase);
                sweep *= Extent(beam, start, centre, sweep < 0f ? -along : along, spread / .6f) * .6f;
                Vector3 aim = centre + along * sweep;
                if (!sites.ContainsKey(beam.Target)) aim.y += Mathf.Sin(now * 1.1f + beam.Phase * 2f) * beam.Height;
                aim = OnWork(beam, start, aim, centre, along, spread / .6f);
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

        // One fan per laser onto the side of the work it faces. The laser itself slides along the work (unit script) and its scan
        // line goes with it on the weld line, but never leaves the hull: not in front of it and not beside a barrel.
        private void DrawSideLasers(Beam beam, bool jump, float deltaTime, Vector3 eye, float perPixel)
        {
            if (beam.Shape is not { Ready: true }) { beam.Skipped = true; return; }
            Color color = beam.Kind == Work.Reclaim ? ReclaimBeam : BuildBeam;
            var (centre, _, spread) = ScanFace(beam, beam.Target.position + beam.Target.right * 50f);
            float glide = jump ? 1f : 1f - Mathf.Exp(-10f * deltaTime);
            for (int i = 0; i < beam.Lasers.Length; i++)
            {
                Vector3 start = beam.Lasers[i].position;
                var (back, front) = beam.Shape.Line(beam.Target.InverseTransformPoint(new Vector3(start.x, centre.y, start.z)), Mathf.Clamp(spread * .3f, .5f, 1.6f));
                (back, front) = (beam.Target.TransformPoint(back), beam.Target.TransformPoint(front));
                Vector3 end = beam.Ends[i] = Vector3.Lerp(beam.Ends[i], (back + front) * .5f, glide);
                Vector3 half = beam.Halves[i] = Vector3.Lerp(beam.Halves[i], (front - back) * .5f, glide);
                Vector3 rise = Vector3.up * Mathf.Max(.1f, half.magnitude) * .35f;
                Fan(start, end - half, end + half, color);
                Fan(start, end - rise, end + rise, color * .45f);
                float glow = Mathf.Max(.3f, 7f * Vector3.Distance(eye, end) * perPixel);
                Sprite(start, glow * 1.4f, color, eye);
                Sprite(end, glow * 1.2f, color * .6f, eye);
            }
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
                float side = beam.Arms.Side(i, along), extent = Extent(beam, beam.Arms.Tip(i), centre, along * side, face);
                float offset = side * extent * (.45f + .3f * Mathf.Sin(now * 1.7f + beam.Phase + i * 1.3f));
                Vector3 aim = centre + along * offset;
                if (site == null) aim.y += Mathf.Sin(now * 1.1f + beam.Phase * 2f + i) * beam.Height;
                offset = Mathf.Clamp(offset + beam.Arms.CabClearance(i, aim, along), -face * .95f, face * .95f);
                aim = OnWork(beam, beam.Arms.Tip(i), new Vector3(centre.x + along.x * offset, aim.y, centre.z + along.z * offset), centre, along, face);
                // Still behind the cab: work higher up on the blueprint, over the roof.
                aim.y = Mathf.Max(aim.y, Mathf.Min(top, aim.y + beam.Arms.RoofClearance(i, aim)));
                Vector3 end = beam.Ends[i] = jump ? aim : Vector3.Lerp(beam.Ends[i], aim, 1f - Mathf.Exp(-10f * deltaTime));
                if (!beam.Arms.Aim(i, end, deltaTime)) continue;
                Vector3 start = beam.Arms.Tip(i);
                float half = Mathf.Clamp(extent * .2f, .35f, 1.5f);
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
