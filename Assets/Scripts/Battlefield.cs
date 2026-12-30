using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rts.Ui
{
    /// <summary>
    /// Everything of Cinder Reach that is not a unit: ground material, houses, trees, fences and wrecks (one mesh, drawn on the GPU's
    /// own account of what is in view), grass around the camera, the river, its bridges and the land beyond the border.
    /// The places come from Tools/cinder_reach.py, the models and pictures from blender-assets/peta/cinder-reach.
    /// Nothing here collides: Recoil has its own raster of the same map.
    /// </summary>
    internal sealed class Battlefield : MonoBehaviour
    {
        private const string Folder = "Battlefield/";
        private const int Lods = 3, GrassKinds = 14, GrassMost = 14000;

#pragma warning disable 0649
        [Serializable] private struct Crossing { public float x, z, width, length; public string kind; }
        [Serializable] private struct Impact { public float x, z, r; }
        [Serializable] internal struct Fire { public float x, z, size; }
        [Serializable] private struct Bend { public float x, z, half; }
        [Serializable] private sealed class Plan { public float waterY; public Crossing[] bridges; public Impact[] scars; public Fire[] smokes; public Bend[] river; }
        [Serializable] private struct Card { public string name; public float u, v, s, size, stem; }
        [Serializable] private sealed class Cards { public Card[] cards; }
#pragma warning restore 0649

        [StructLayout(LayoutKind.Sequential)] private struct Item { public Vector3 At; public float Scale; public Quaternion Turn; public uint Model; public float Seed; public Vector2 Spare; }
        [StructLayout(LayoutKind.Sequential)] private struct Model { public Vector3 Centre; public float Radius, Near, Mid, Hide; public uint Lods; }
        [StructLayout(LayoutKind.Sequential)] private struct Vertex { public Vector3 Position; public uint Normal, Tangent, Paint; public Vector2 Uv; public uint Info; }

        private static readonly VertexAttributeDescriptor[] Layout =
        {
            new(VertexAttribute.Position, VertexAttributeFormat.Float32, 3), new(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4),
            new(VertexAttribute.Tangent, VertexAttributeFormat.SNorm8, 4), new(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2), new(VertexAttribute.TexCoord1, VertexAttributeFormat.UNorm8, 4),
        };

        internal static bool Has(string mapKey) => mapKey == MapKit.CinderReachKey;

        // ------------------------------------------------------------------------------------------------ ground
        // Colour of each layer in daylight (linear), contrast of its grain; metres per tile, normals, roughness, how far it wins at borders.
        private static readonly (float R, float G, float B, float Contrast, float Size, float Bump, float Rough, float Wins)[] Layers =
        {
            (.092f, .084f, .041f, 1.00f, 3.6f, .80f, 1.05f, .00f),   // meadow
            (.070f, .078f, .032f, 1.00f, 3.3f, .85f, 1.05f, .04f),   // lush
            (.150f, .122f, .066f, .95f, 3.1f, .85f, 1.10f, .06f),    // dry
            (.072f, .050f, .031f, .68f, 2.5f, .62f, 1.00f, -.05f),   // mud
            (.082f, .057f, .037f, 1.05f, 2.9f, 1.10f, 1.00f, .00f),  // ploughed
            (.126f, .112f, .092f, 1.00f, 3.0f, 1.00f, 1.00f, .06f),  // gravel
            (.128f, .094f, .061f, 1.10f, 4.6f, 1.20f, 1.00f, .00f),  // bank
            (.100f, .068f, .036f, 1.00f, 3.2f, .90f, 1.05f, .05f),   // litter
            (.096f, .090f, .080f, 1.00f, 3.3f, 1.15f, .92f, .10f),   // cobbles
            (.138f, .114f, .092f, 1.00f, 3.4f, 1.10f, 1.00f, .08f),  // rubble
            (.038f, .034f, .030f, .85f, 2.8f, .80f, 1.60f, .00f),    // soot
            (.066f, .051f, .036f, .74f, 3.7f, .70f, 1.00f, .02f),    // earth
        };
        private static Texture2D lanes, rows;
        private static Material ground;

        private static Texture2D Raw(string path, int width, int height, TextureFormat format, FilterMode filter)
        {
            var source = Resources.Load<TextAsset>(path);
            if (source == null) return null;
            var map = new Texture2D(width, height, format, false, true) { name = path, filterMode = filter, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            map.LoadRawTextureData(source.bytes);
            map.Apply(false, true);
            Resources.UnloadAsset(source);
            return map;
        }

        /// <summary>The ground of this map, or null when its pictures are missing.</summary>
        internal static Material Ground(Texture splat1, Texture splat2, string mapKey)
        {
            string path = "PathTest/" + mapKey + "/";
            var shader = Resources.Load<Shader>(Folder + "Ground");
            var colour = Resources.Load<Texture2DArray>(Folder + "Ground_A");
            var normal = Resources.Load<Texture2DArray>(Folder + "Ground_N");
            var splat3 = Resources.Load<Texture2D>(path + "Splat3");
            if (shader == null || !shader.isSupported || colour == null || normal == null || splat3 == null) return null;
            if (lanes == null) lanes = Raw(path + "Lanes", 1536, 1280, TextureFormat.RGBA64, FilterMode.Bilinear);
            if (rows == null) rows = Raw(path + "Rows", 1536, 1280, TextureFormat.RG16, FilterMode.Point);
            ground = new Material(shader) { name = "Battlefield ground" };
            Dress(ground, splat1, splat2, path);
            return ground;
        }

        private static void Dress(Material material, Texture splat1, Texture splat2, string path)
        {
            material.SetTexture("_Splat1", splat1);
            material.SetTexture("_Splat2", splat2);
            material.SetTexture("_Splat3", Resources.Load<Texture2D>(path + "Splat3"));
            material.SetTexture("_Relief", Resources.Load<Texture2D>(path + "Relief"));
            material.SetTexture("_Tint", Resources.Load<Texture2D>(path + "Tint"));
            material.SetTexture("_Lanes", lanes);
            material.SetTexture("_Rows", rows);
            material.SetTexture("_GroundA", Resources.Load<Texture2DArray>(Folder + "Ground_A"));
            material.SetTexture("_GroundN", Resources.Load<Texture2DArray>(Folder + "Ground_N"));
            var tone = new Vector4[16];
            var shape = new Vector4[16];
            for (int i = 0; i < 16; i++)
            {
                var l = Layers[Mathf.Min(i, Layers.Length - 1)];
                tone[i] = new Vector4(l.R, l.G, l.B, l.Contrast);
                shape[i] = new Vector4(1f / l.Size, l.Bump, l.Rough, l.Wins);
            }
            material.SetVectorArray("_Tone", tone);
            material.SetVectorArray("_Shape", shape);
        }

        // ------------------------------------------------------------------------------------------------ the scene
        private Plan plan;
        private string key;
        private Func<float, float, float> height;
        private float halfWidth, halfDepth;
        private readonly List<UnityEngine.Object> owned = new();
        private readonly List<GraphicsBuffer> buffers = new();
        private ComputeShader compute;
        private int begin, cull, finish, grow;

        private Item[] items = Array.Empty<Item>();
        private float[] lifts;
        private bool[] large;
        private Model[] models;
        private string[] names;
        private GraphicsBuffer itemBuffer, modelBuffer, startBuffer, shownBuffer, countBuffer;
        private int commands;

        private sealed class Stream { internal Mesh Mesh; internal GraphicsBuffer Args, Command, Start; internal int Draws; internal RenderParams Params; internal uint Most = uint.MaxValue; }
        private Stream solid, leaves, grass;
        private GraphicsBuffer tuftBuffer, grassCounts;
        private Texture2D heightMap, cleared;
        private int columns, lines;
        private MapTerrainChunks chunks;

        internal static Battlefield Attach(Transform parent, string mapKey, int width, int depth, Func<float, float, float> height, MapTerrainChunks chunks)
        {
            if (!Has(mapKey) || Resources.Load<Texture2DArray>(Folder + "Ground_A") == null) return null;
            var root = new GameObject("Cinder Reach | battlefield");
            root.transform.SetParent(parent, false);
            var scene = root.AddComponent<Battlefield>();
            (scene.key, scene.height, scene.halfWidth, scene.halfDepth) = (mapKey, height, width * .5f, depth * .5f);
            scene.chunks = chunks;
            scene.Build();
            return scene;
        }

        internal void Stamp(ScarMap scars)
        {
            for (int i = 0; i < plan.scars.Length; i++)
                scars.OldCrater(new Vector3(plan.scars[i].x, 0, plan.scars[i].z), plan.scars[i].r, i + 117);
        }

        private T Own<T>(T item) where T : UnityEngine.Object { owned.Add(item); return item; }
        private GraphicsBuffer Buffer(GraphicsBuffer.Target target, int count, int stride)
        {
            var buffer = new GraphicsBuffer(target, Mathf.Max(1, count), stride);
            buffers.Add(buffer);
            return buffer;
        }

        private void Build()
        {
            plan = JsonUtility.FromJson<Plan>(Resources.Load<TextAsset>("PathTest/" + key + "/District").text);
            Shader.SetGlobalVector("_BfMap", new Vector4(halfWidth, halfDepth, .5f / halfWidth, .5f / halfDepth));
            Shader.SetGlobalTexture("_BfNoise", Resources.Load<Texture2D>(Folder + "Noise"));
            compute = Resources.Load<ComputeShader>(Folder + "Scenery");
            (begin, cull, finish, grow) = (compute.FindKernel("Begin"), compute.FindKernel("Cull"), compute.FindKernel("Finish"), compute.FindKernel("Grow"));
            columns = Mathf.RoundToInt(halfWidth) + 1;
            lines = Mathf.RoundToInt(halfDepth) + 1;
            var heights = new float[columns * lines];
            for (int r = 0; r < lines; r++)
            for (int c = 0; c < columns; c++)
                heights[r * columns + c] = height(c * 2f - halfWidth, r * 2f - halfDepth);
            heightMap = Own(new Texture2D(columns, lines, TextureFormat.RFloat, false, true) { name = "Heights", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp });
            heightMap.SetPixelData(heights, 0);
            heightMap.Apply(false);
            cleared = Own(new Texture2D(columns - 1, lines - 1, TextureFormat.R8, false, true) { name = "Built on", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp });
            cleared.SetPixelData(new byte[(columns - 1) * (lines - 1)], 0);
            cleared.Apply(false);
            River(heights);
            Beyond(heights);
            Scenery();
            Wires();
            Smoke();
            Flames();
            Grass();
            RenderPipelineManager.beginCameraRendering += Draw;
        }

        private float Mirrored(float[] heights, float x, float z)
        {
            float u = Mathf.PingPong(x + halfWidth, 2 * halfWidth) * .5f, v = Mathf.PingPong(z + halfDepth, 2 * halfDepth) * .5f;
            int c = Mathf.Min((int)u, columns - 2), r = Mathf.Min((int)v, lines - 2);
            float a = u - c, b = v - r;
            return Mathf.Lerp(Mathf.Lerp(heights[r * columns + c], heights[r * columns + c + 1], a),
                Mathf.Lerp(heights[(r + 1) * columns + c], heights[(r + 1) * columns + c + 1], a), b);
        }

        // ------------------------------------------------------------------------------------------------ river and far land
        private bool Decked(float x, float z, float margin)
        {
            foreach (var b in plan.bridges)
                if (b.kind != "ford" && Mathf.Abs(x - b.x) < b.width * .5f + margin && Mathf.Abs(z - b.z) < b.length * .5f + margin) return true;
            return false;
        }

        // Metres to the middle of the river less half its width, and the direction of the current.
        private float Shore(float x, float z, out Vector2 current)
        {
            float best = float.MaxValue;
            current = Vector2.right;
            for (int i = 0; i < plan.river.Length - 1; i++)
            {
                var (a, b) = (plan.river[i], plan.river[i + 1]);
                if (Mathf.Abs(a.x - x) > 90f) continue;
                var d = new Vector2(b.x - a.x, b.z - a.z);
                float t = Mathf.Clamp01(((x - a.x) * d.x + (z - a.z) * d.y) / d.sqrMagnitude);
                float away = new Vector2(x - a.x - t * d.x, z - a.z - t * d.y).magnitude - Mathf.Lerp(a.half, b.half, t);
                if (away < best) (best, current) = (away, d.normalized);
            }
            return best;
        }

        private void River(float[] heights)
        {
            const float far = 512f;
            var positions = new List<Vector3>();
            var flows = new List<Vector4>();
            var index = new Dictionary<long, int>();
            var triangles = new List<int>();
            var hidden = new List<(int, int)>();
            float water = plan.waterY;
            int Corner(float x, float z, int step)
            {
                long id = ((long)(x + 4096) << 32) | (uint)(z + 4096);
                if (index.TryGetValue(id, out int known)) return known;
                float inX = Mathf.PingPong(x + halfWidth, 2 * halfWidth) - halfWidth, inZ = Mathf.PingPong(z + halfDepth, 2 * halfDepth) - halfDepth;
                float shore = Shore(inX, inZ, out var current), depth = water - Mirrored(heights, x, z);
                // Under a deck the ground carries the units; the river bed there follows from the distance to the bank.
                if (Decked(inX, inZ, 6f)) depth = shore > 0 ? -1f : .12f + 2.6f * Mathf.SmoothStep(0, 1, -shore / 13f);
                if (x != inX) current.y = -current.y;
                index[id] = positions.Count;
                positions.Add(new Vector3(x, water, z));
                flows.Add(new Vector4(depth, current.x, current.y, Mathf.Lerp(.35f, 1.1f, Mathf.Clamp01(-shore / 12f)) * (depth < .7f && shore < -4f ? 1.5f : 1f)));
                return positions.Count - 1;
            }
            void Sheet(float x0, float z0, float x1, float z1, int step)
            {
                for (float z = z0; z < z1; z += step)
                for (float x = x0; x < x1; x += step)
                {
                    float inX = Mathf.PingPong(x + step * .5f + halfWidth, 2 * halfWidth) - halfWidth, inZ = Mathf.PingPong(z + step * .5f + halfDepth, 2 * halfDepth) - halfDepth;
                    float low = Mathf.Min(Mathf.Min(Mirrored(heights, x, z), Mirrored(heights, x + step, z)), Mathf.Min(Mirrored(heights, x, z + step), Mirrored(heights, x + step, z + step)));
                    if (low > water + .05f && !(Decked(inX, inZ, 4f) && Shore(inX, inZ, out _) < 3f)) continue;
                    int a = Corner(x, z, step), b = Corner(x + step, z, step), c = Corner(x, z + step, step), d = Corner(x + step, z + step, step);
                    triangles.AddRange(new[] { a, d, b, a, c, d });
                }
            }
            Sheet(-halfWidth, -halfDepth, halfWidth, halfDepth, 2);
            Sheet(-halfWidth - far, -halfDepth, -halfWidth, halfDepth, 4);
            Sheet(halfWidth, -halfDepth, halfWidth + far, halfDepth, 4);
            var mesh = Own(new Mesh { name = "River", indexFormat = IndexFormat.UInt32 });
            mesh.SetVertices(positions);
            mesh.SetUVs(0, flows);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            Show("River", mesh, Own(new Material(Resources.Load<Shader>(Folder + "Water")) { name = "River" }), false);

            // The decks have the river under them, not a wall of earth. The stone bridge carries the ground itself, the steel one its boards.
            foreach (var b in plan.bridges)
            {
                if (b.kind == "ford") continue;
                for (int r = Mathf.FloorToInt((b.z - b.length * .5f - 8 + halfDepth) / 2); r <= (b.z + b.length * .5f + 8 + halfDepth) / 2; r++)
                for (int c = Mathf.FloorToInt((b.x - b.width * .5f - 5 + halfWidth) / 2); c <= (b.x + b.width * .5f + 5 + halfWidth) / 2; c++)
                {
                    float x = c * 2 - halfWidth + 1, z = r * 2 - halfDepth + 1;
                    if (b.kind == "stone" && Mathf.Abs(x - b.x) < b.width * .5f - 1f && Mathf.Abs(z - b.z) < b.length * .5f) continue;
                    if (Shore(x, z, out _) < -1.5f && !hidden.Contains((c, r))) hidden.Add((c, r));
                }
            }
            chunks?.Open(hidden, true);
        }

        private MeshRenderer Show(string label, Mesh mesh, Material material, bool shadows)
        {
            var go = new GameObject(label);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return renderer;
        }

        // The map goes on beyond its border as its own mirror image, darker and in the haze.
        private void Beyond(float[] heights)
        {
            const int step = 8, ring = 640;
            var material = chunks?.Root.GetComponentInChildren<MeshRenderer>().sharedMaterial;
            if (material == null) return;
            int w = (int)halfWidth, d = (int)halfDepth, nx = (2 * w + 2 * ring) / step + 1, nz = (2 * d + 2 * ring) / step + 1;
            var positions = new Vector3[nx * nz];
            for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                float x = -w - ring + i * step, z = -d - ring + j * step;
                positions[j * nx + i] = new Vector3(x, Mirrored(heights, x, z), z);
            }
            var triangles = new List<int>();
            for (int j = 0; j < nz - 1; j++)
            for (int i = 0; i < nx - 1; i++)
            {
                float x = -w - ring + (i + .5f) * step, z = -d - ring + (j + .5f) * step;
                if (Mathf.Abs(x) < w && Mathf.Abs(z) < d) continue;
                int a = j * nx + i;
                triangles.AddRange(new[] { a, a + nx + 1, a + 1, a, a + nx, a + nx + 1 });
            }
            var mesh = Own(new Mesh { name = "Land beyond the border", indexFormat = IndexFormat.UInt32 });
            mesh.vertices = positions;
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            Show(mesh.name, mesh, material, false);
        }

        // ------------------------------------------------------------------------------------------------ houses, trees, props
        private static string Text(BinaryReader reader) => Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadInt32()));

        private Mesh Packed(string label, byte[] vertices, int count, byte[] indices, int indexCount)
        {
            var mesh = Own(new Mesh { name = label });
            const MeshUpdateFlags quiet = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds;
            mesh.SetVertexBufferParams(count, Layout);
            mesh.SetVertexBufferData(vertices, 0, 0, vertices.Length, 0, quiet);
            mesh.SetIndexBufferParams(indexCount, IndexFormat.UInt32);
            mesh.SetIndexBufferData(indices, 0, 0, indices.Length, quiet);
            mesh.subMeshCount = 1;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, indexCount) { bounds = new Bounds(Vector3.zero, Vector3.one * 4096), vertexCount = count }, quiet);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 4096);
            mesh.UploadMeshData(true);
            return mesh;
        }

        private void Scenery()
        {
            var kit = Resources.Load<TextAsset>(Folder + "Kit");
            var places = Resources.Load<TextAsset>("PathTest/" + key + "/Scenery");
            if (kit == null || places == null) return;
            var ranges = new List<(int Start, int Count, int Base)[]>();     // per model: solid and leaves of each level
            using (var reader = new BinaryReader(new MemoryStream(kit.bytes)))
            {
                if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "KIT1") throw new InvalidDataException("Kit.bytes");
                int count = reader.ReadInt32();
                models = new Model[count];
                names = new string[count];
                for (int m = 0; m < count; m++)
                {
                    names[m] = Text(reader);
                    models[m] = new Model
                    {
                        Centre = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()), Radius = reader.ReadSingle(),
                        Near = reader.ReadSingle(), Mid = reader.ReadSingle(), Hide = reader.ReadSingle(), Lods = (uint)reader.ReadInt32(),
                    };
                    var part = new (int, int, int)[Lods * 2];
                    for (int l = 0; l < models[m].Lods; l++)
                        for (int s = 0; s < 2; s++) part[l * 2 + s] = (reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
                    ranges.Add(part);
                }
                int solidVertices = reader.ReadInt32(), solidIndices = reader.ReadInt32(), leafVertices = reader.ReadInt32(), leafIndices = reader.ReadInt32();
                int stride = Marshal.SizeOf<Vertex>();
                byte[] corners = reader.ReadBytes(solidVertices * stride), order = reader.ReadBytes(solidIndices * 4);
                Measure(ranges, corners, order, stride);
                solid = new Stream { Mesh = Packed("Kit", corners, solidVertices, order, solidIndices) };
                leaves = new Stream { Mesh = Packed("Kit leaves", reader.ReadBytes(leafVertices * stride), leafVertices, reader.ReadBytes(leafIndices * 4), leafIndices) };
            }
            Resources.UnloadAsset(kit);
            Place(places.bytes);
            foreach (var item in items)
                if (plots.TryGetValue(item.Model, out var plot) && Mathf.Abs(item.At.x) < halfWidth && Mathf.Abs(item.At.z) < halfDepth)
                {
                    var middle = item.At + item.Turn * new Vector3(plot.center.x, 0, plot.center.y) * item.Scale;
                    houses.Add(new House { At = new Vector2(middle.x, middle.z), Half = plot.size * (.5f * item.Scale), Yaw = item.Turn.eulerAngles.y * Mathf.Deg2Rad });
                }

            // One list of visible items per model and level of detail.
            commands = models.Length * Lods;
            var perModel = new int[models.Length];
            foreach (var item in items) perModel[item.Model]++;
            var starts = new uint[commands];
            uint next = 0;
            for (int c = 0; c < commands; c++) { starts[c] = next; next += (uint)perModel[c / Lods]; }
            itemBuffer = Buffer(GraphicsBuffer.Target.Structured, items.Length, Marshal.SizeOf<Item>());
            itemBuffer.SetData(items);
            modelBuffer = Buffer(GraphicsBuffer.Target.Structured, models.Length, Marshal.SizeOf<Model>());
            modelBuffer.SetData(models);
            startBuffer = Buffer(GraphicsBuffer.Target.Structured, commands, 4);
            startBuffer.SetData(starts);
            shownBuffer = Buffer(GraphicsBuffer.Target.Structured, (int)next, 4);
            countBuffer = Buffer(GraphicsBuffer.Target.Structured, commands, 4);
            for (int s = 0; s < 2; s++)
            {
                var draws = Enumerable.Range(0, commands).Where(c => perModel[c / Lods] > 0 && ranges[c / Lods][c % Lods * 2 + s].Count > 0)
                    .Select(c => (c, ranges[c / Lods][c % Lods * 2 + s])).ToArray();
                Draws(s == 0 ? solid : leaves, draws, starts);
            }
            var bricks = Own(new Material(Resources.Load<Shader>(Folder + "Scenery")) { name = "Scenery" });
            bricks.SetTexture("_KitA", Resources.Load<Texture2DArray>(Folder + "Kit_A"));
            bricks.SetTexture("_KitN", Resources.Load<Texture2DArray>(Folder + "Kit_N"));
            bricks.SetVectorArray("_KitTone", KitTones);
            bricks.SetVectorArray("_KitPaint", KitPaints);
            Paint(solid, bricks, true);
            Paint(leaves, Foliage(false), true);
        }

        // Houses for the fog of war (FogOfWar.cs): who sees one side of a house sees a house.
        internal struct House { public Vector2 At, Half; public float Yaw; }
        private static readonly HashSet<string> Built = new() { "cottage", "house", "brick", "town", "inn", "hall", "church", "barn", "shed", "factory", "depot", "chimney", "watertower" };
        private readonly Dictionary<uint, Rect> plots = new();      // model: the ground it covers, seen from above
        private readonly List<House> houses = new();
        internal IReadOnlyList<House> Houses => houses;

        private void Measure(List<(int Start, int Count, int Base)[]> ranges, byte[] corners, byte[] order, int stride)
        {
            for (int m = 0; m < names.Length; m++)
            {
                var (start, count, first) = ranges[m][0];
                int cut = names[m].LastIndexOf('_');
                if (count == 0 || !Built.Contains(cut > 0 ? names[m][..cut] : names[m])) continue;
                Vector2 low = Vector2.one * 1e9f, high = -low;
                for (int i = start; i < start + count; i++)
                {
                    int at = (BitConverter.ToInt32(order, i * 4) + first) * stride;
                    var point = new Vector2(BitConverter.ToSingle(corners, at), BitConverter.ToSingle(corners, at + 8));
                    (low, high) = (Vector2.Min(low, point), Vector2.Max(high, point));
                }
                plots[(uint)m] = Rect.MinMaxRect(low.x, low.y, high.x, high.y);
            }
        }

        private Material Foliage(bool isGrass)
        {
            var material = Own(new Material(Resources.Load<Shader>(Folder + "Plants")) { name = isGrass ? "Grass" : "Plants" });
            material.SetTexture("_PlantsA", Resources.Load<Texture2D>(Folder + "Plants_A"));
            material.SetTexture("_PlantsN", Resources.Load<Texture2D>(Folder + "Plants_N"));
            material.SetTexture("_Tint", Resources.Load<Texture2D>("PathTest/" + key + "/Tint"));
            if (isGrass) material.EnableKeyword("_GRASS");
            return material;
        }

        private void Draws(Stream stream, (int Command, (int Start, int Count, int Base) Range)[] draws, uint[] starts)
        {
            stream.Draws = draws.Length;
            stream.Args = Buffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Raw, draws.Length, GraphicsBuffer.IndirectDrawIndexedArgs.size);
            stream.Args.SetData(draws.Select(d => new GraphicsBuffer.IndirectDrawIndexedArgs
                { indexCountPerInstance = (uint)d.Range.Count, startIndex = (uint)d.Range.Start, baseVertexIndex = (uint)d.Range.Base }).ToArray());
            stream.Command = Buffer(GraphicsBuffer.Target.Structured, draws.Length, 4);
            stream.Command.SetData(draws.Select(d => (uint)d.Command).ToArray());
            stream.Start = Buffer(GraphicsBuffer.Target.Structured, draws.Length, 4);
            stream.Start.SetData(draws.Select(d => starts[d.Command]).ToArray());
        }

        private void Paint(Stream stream, Material material, bool shadows)
        {
            var block = new MaterialPropertyBlock();
            block.SetBuffer("_DrawStart", stream.Start);
            if (stream != grass)
            {
                block.SetBuffer("_Items", itemBuffer);
                block.SetBuffer("_Shown", shownBuffer);
            }
            else block.SetBuffer("_Tufts", tuftBuffer);
            stream.Params = new RenderParams(material)
            {
                matProps = block, worldBounds = new Bounds(Vector3.zero, Vector3.one * 4096), receiveShadows = true,
                shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off, lightProbeUsage = LightProbeUsage.Off,
            };
        }

        // The natural colour of each photo layer of the kit (linear) and how much it shines.
        private static readonly Vector4[] KitTones =
        {
            new(.300f, .262f, .200f, .7f), new(.215f, .175f, .125f, .6f), new(.150f, .078f, .052f, .7f), new(.118f, .066f, .046f, .7f),
            new(.150f, .068f, .038f, .9f), new(.072f, .074f, .074f, 1f), new(.165f, .150f, .135f, 1f), new(.118f, .096f, .072f, .8f),
            new(.066f, .054f, .042f, .9f), new(.100f, .078f, .056f, .7f), new(.160f, .142f, .112f, .7f), new(.180f, .170f, .150f, .7f),
            new(.115f, .062f, .036f, .9f), new(.060f, .068f, .052f, 1f), new(.092f, .078f, .060f, .6f), new(.165f, .135f, .092f, .6f),
            new(.150f, .118f, .088f, .6f), new(.150f, .118f, .070f, .5f), new(.185f, .165f, .130f, .7f), new(.030f, .029f, .028f, .9f),
        };

        private static readonly Vector4[] KitPaints = Paints(
            // walls: lime, ochre, grey, sand, old rose, pale green, dirty white, umber
            new[] { (.40f, .37f, .30f), (.33f, .245f, .125f), (.235f, .225f, .20f), (.36f, .305f, .21f), (.295f, .195f, .145f), (.235f, .245f, .18f), (.44f, .42f, .37f), (.225f, .175f, .12f) },
            // painted wood: green, blue-grey, brown, red-brown, white, grey, dark green, ochre
            new[] { (.060f, .085f, .055f), (.095f, .120f, .125f), (.090f, .060f, .038f), (.130f, .050f, .034f), (.300f, .290f, .255f), (.150f, .140f, .120f), (.036f, .052f, .036f), (.200f, .135f, .062f) },
            // roof tiles
            new[] { (.150f, .066f, .037f), (.120f, .058f, .036f), (.170f, .080f, .046f), (.105f, .060f, .042f), (.140f, .056f, .030f), (.095f, .062f, .048f), (.160f, .088f, .056f), (.125f, .050f, .030f) },
            // machines: field grey, olive, rust, green-grey, dark, sand, brown, steel
            new[] { (.070f, .076f, .062f), (.066f, .070f, .038f), (.130f, .066f, .036f), (.054f, .064f, .050f), (.030f, .031f, .030f), (.175f, .145f, .090f), (.080f, .056f, .038f), (.085f, .087f, .086f) },
            // cloth and sacks
            new[] { (.150f, .122f, .080f), (.130f, .108f, .074f), (.170f, .142f, .098f), (.110f, .098f, .066f), (.142f, .120f, .086f), (.120f, .100f, .066f), (.160f, .128f, .082f), (.100f, .088f, .062f) },
            // spare
            new[] { (.2f, .2f, .2f), (.2f, .2f, .2f), (.2f, .2f, .2f), (.2f, .2f, .2f), (.2f, .2f, .2f), (.2f, .2f, .2f), (.2f, .2f, .2f), (.2f, .2f, .2f) });
        private static Vector4[] Paints(params (float, float, float)[][] rows) => rows.SelectMany(r => r).Select(c => new Vector4(c.Item1, c.Item2, c.Item3, 1)).ToArray();

        private void Place(byte[] bytes)
        {
            using var reader = new BinaryReader(new MemoryStream(bytes));
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "SCN1") throw new InvalidDataException("Scenery.bytes");
            var used = Enumerable.Range(0, reader.ReadInt32()).Select(_ => Array.IndexOf(names, Text(reader))).ToArray();
            int count = reader.ReadInt32();
            var all = new List<Item>(count + 4000);
            var up = new List<float>(count + 4000);
            var own = new int[count];
            for (int i = 0; i < count; i++)
            {
                own[i] = all.Count;
                int model = used[reader.ReadUInt16()];
                float seed = reader.ReadUInt16() / 65536f, x = reader.ReadSingle(), z = reader.ReadSingle(), lift = reader.ReadSingle();
                float yaw = reader.ReadSingle(), pitch = reader.ReadSingle(), roll = reader.ReadSingle(), scale = reader.ReadSingle();
                if (model < 0) continue;
                void Add(float px, float pz, float turn, float lean)
                {
                    float ground = height(Mathf.Clamp(px, -halfWidth, halfWidth), Mathf.Clamp(pz, -halfDepth, halfDepth));
                    if (px != x || pz != z) ground = height(x, z);
                    all.Add(new Item { At = new Vector3(px, ground + lift, pz), Scale = scale, Model = (uint)model, Seed = seed,
                        Turn = Quaternion.Euler(pitch * Mathf.Rad2Deg, turn * Mathf.Rad2Deg, lean * Mathf.Rad2Deg) });
                    up.Add(lift);
                }
                Add(x, z, yaw, roll);
                // Woods and villages near the border go on beyond it.
                const float strip = 190f;
                float mx = x > halfWidth - strip ? 2 * halfWidth - x : x < strip - halfWidth ? -2 * halfWidth - x : float.NaN;
                float mz = z > halfDepth - strip ? 2 * halfDepth - z : z < strip - halfDepth ? -2 * halfDepth - z : float.NaN;
                if (models[model].Radius * scale < 1.2f) continue;
                if (!float.IsNaN(mx)) Add(mx, z, -yaw, -roll);
                if (!float.IsNaN(mz)) Add(x, mz, Mathf.PI - yaw, -roll);
                if (!float.IsNaN(mx) && !float.IsNaN(mz)) Add(mx, mz, Mathf.PI + yaw, roll);
            }
            items = all.ToArray();
            lifts = up.ToArray();
            spans = new (int, int)[reader.ReadInt32()];
            for (int i = 0; i < spans.Length; i++) spans[i] = (own[reader.ReadInt32()], own[reader.ReadInt32()]);
        }

        // ------------------------------------------------------------------------------------------------ telegraph wires and smoke
        private (int From, int To)[] spans = Array.Empty<(int, int)>();
        private Mesh wireMesh;

        // Four wires from pole to pole, hanging through; a leaning pole pulls some of them down. Poles that made room for a building take theirs along.
        private void Wires()
        {
            var shader = Resources.Load<Shader>(Folder + "Wire");
            if (shader == null || spans.Length == 0) return;
            const int steps = 9;
            var positions = new List<Vector3>();
            var along = new List<Vector4>();
            var swing = new List<Vector2>();
            var triangles = new List<int>();
            foreach (var (from, to) in spans)
            {
                var (a, b) = (items[from], items[to]);
                if (a.Scale <= 0 || b.Scale <= 0) continue;
                bool leaning = names[a.Model] == "pole_b" || names[b.Model] == "pole_b";
                for (int w = 0; w < 4; w++)
                {
                    if (leaning && Mathf.Repeat(a.Seed * 97 + w * .31f, 1) < .4f) continue;
                    float side = w % 2 == 0 ? -1 : 1, x = w < 2 ? .874f : .69f, y = w < 2 ? 7.2f : 6.6f;
                    // The arms of two poles may point in opposite directions: a wire keeps to its side.
                    float turned = Mathf.Sign(Vector3.Dot(a.Turn * Vector3.right, b.Turn * Vector3.right));
                    Vector3 p = a.At + a.Turn * new Vector3(side * x, y, .12f), q = b.At + b.Turn * new Vector3(side * x * turned, y, .12f);
                    float sag = Vector3.Distance(p, q) * (.022f + .012f * Mathf.Repeat(b.Seed * 53 + w * .4f, 1) + (leaning ? .035f : 0));
                    int first = positions.Count;
                    for (int i = 0; i <= steps; i++)
                    {
                        float t = i / (float)steps;
                        var direction = q - p + Vector3.down * (4 * sag * (1 - 2 * t));
                        for (int s = -1; s <= 1; s += 2)
                        {
                            positions.Add(Vector3.Lerp(p, q, t) + Vector3.down * (4 * sag * t * (1 - t)));
                            along.Add(new Vector4(direction.x, direction.y, direction.z, 0).normalized + new Vector4(0, 0, 0, s));
                            swing.Add(new Vector2(4 * t * (1 - t), Mathf.Repeat(a.Seed + w * .17f, 1)));
                        }
                        if (i == steps) continue;
                        int o = first + i * 2;
                        triangles.AddRange(new[] { o, o + 2, o + 1, o + 1, o + 2, o + 3 });
                    }
                }
            }
            if (wireMesh == null)
            {
                wireMesh = Own(new Mesh { name = "Wires", indexFormat = IndexFormat.UInt32 });
                Show("Wires", wireMesh, Own(new Material(shader) { name = "Wires" }), false);
            }
            wireMesh.Clear();
            wireMesh.SetVertices(positions);
            wireMesh.SetTangents(along);
            wireMesh.SetUVs(0, swing);
            wireMesh.SetTriangles(triangles, 0);
            wireMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 4096);
        }

        // One mesh for the smoke of every fire; the shader moves the puffs.
        private void Smoke()
        {
            var shader = Resources.Load<Shader>(Folder + "Smoke");
            if (shader == null || plan.smokes.Length == 0) return;
            const int puffs = 30;
            var foot = new List<Vector3>();
            var puff = new List<Vector4>();
            var fire = new List<Vector2>();
            var triangles = new List<int>();
            for (int f = 0; f < plan.smokes.Length; f++)
            for (int k = 0; k < puffs; k++)
            {
                var s = plan.smokes[f];
                int o = foot.Count;
                for (int c = 0; c < 4; c++)
                {
                    foot.Add(new Vector3(s.x, height(s.x, s.z) + .8f, s.z));
                    puff.Add(new Vector4((c & 1) * 2 - 1, (c >> 1) * 2 - 1, k, puffs));
                    fire.Add(new Vector2(s.size, Mathf.Repeat(f * .618f + .13f, 1)));
                }
                triangles.AddRange(new[] { o, o + 2, o + 1, o + 1, o + 2, o + 3 });
            }
            var mesh = Own(new Mesh { name = "Smoke of the ruins" });
            mesh.SetVertices(foot);
            mesh.SetUVs(0, puff);
            mesh.SetUVs(1, fire);
            mesh.SetTriangles(triangles, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 4096);
            var material = Own(new Material(shader) { name = "Smoke of the ruins" });
            material.SetTexture("_SmokeA", Resources.Load<Texture2D>(Folder + "Smoke_A"));
            material.SetTexture("_SmokeB", Resources.Load<Texture2D>(Folder + "Smoke_B"));
            Show(mesh.name, mesh, material, false);
        }

        // A few low flames at the foot of each column of smoke.
        private void Flames()
        {
            var shader = Resources.Load<Shader>(Folder + "Flame");
            if (shader == null || plan.smokes.Length == 0) return;
            const int tongues = 7;
            var foot = new List<Vector3>();
            var card = new List<Vector4>();
            var triangles = new List<int>();
            for (int f = 0; f < plan.smokes.Length; f++)
            for (int k = 0; k < tongues; k++)
            {
                var s = plan.smokes[f];
                float seed = Mathf.Repeat(f * .618f + k * .3819f, 1), angle = k * 2.4f + f, away = s.size * (.25f + .42f * k / tongues) * 2.1f;
                float x = s.x + Mathf.Cos(angle) * away, z = s.z + Mathf.Sin(angle) * away;
                int o = foot.Count;
                for (int c = 0; c < 4; c++)
                {
                    foot.Add(new Vector3(x, height(s.x, s.z) + .35f + 1.1f * Mathf.Repeat(seed * 5.3f, 1), z));
                    card.Add(new Vector4((c & 1) * 2 - 1, c >> 1, s.size * (1.1f + 1.3f * Mathf.Repeat(seed * 9.7f, 1)), seed));
                }
                triangles.AddRange(new[] { o, o + 2, o + 1, o + 1, o + 2, o + 3 });
            }
            var mesh = Own(new Mesh { name = "Flames" });
            mesh.SetVertices(foot);
            mesh.SetUVs(0, card);
            mesh.SetUVs(1, new Vector2[foot.Count]);
            mesh.SetTriangles(triangles, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 4096);
            Show(mesh.name, mesh, Own(new Material(shader) { name = "Flames" }), false);
        }

        // ------------------------------------------------------------------------------------------------ grass
        // The mean colour of each card (linear) lets the shader give a tuft the colour of the ground it stands on.
        private static readonly (string Card, float Size, int Blades, float R, float G, float B)[] Tufts =
        {
            ("dry_a", 1.25f, 3, .223f, .176f, .084f), ("dry_b", 1.10f, 3, .208f, .170f, .077f), ("dry_c", 1.05f, 3, .239f, .188f, .087f), ("dry_d", .95f, 3, .257f, .200f, .095f),
            ("green_a", .85f, 3, .098f, .113f, .036f), ("green_b", .80f, 3, .101f, .120f, .037f), ("green_c", .90f, 3, .085f, .098f, .032f), ("green_d", .74f, 3, .112f, .121f, .041f),
            ("nettle", 1.15f, 3, .087f, .094f, .028f), ("stalks", 1.3f, 2, .176f, .109f, .036f), ("fern", 1.05f, 3, .138f, .088f, .028f), ("cabbage", .66f, 0, .102f, .117f, .037f),
            ("scrub", 1.4f, 3, .143f, .158f, .046f), ("dry_c", .52f, 2, .239f, .188f, .087f),
        };

        private static uint Signed(Vector3 v) => (uint)(byte)(sbyte)(v.x * 127) | (uint)(byte)(sbyte)(v.y * 127) << 8 | (uint)(byte)(sbyte)(v.z * 127) << 16;
        private static uint Unsigned(float a, float b, float c, float d) => (uint)(a * 255) | (uint)(b * 255) << 8 | (uint)(c * 255) << 16 | (uint)(d * 255) << 24;

        private void Grass()
        {
            var cards = JsonUtility.FromJson<Cards>(Resources.Load<TextAsset>(Folder + "Plants").text).cards.ToDictionary(c => c.name);
            var vertices = new List<Vertex>();
            var indices = new List<uint>();
            var draws = new (int, (int, int, int))[GrassKinds];
            for (int k = 0; k < GrassKinds; k++)
            {
                var (name, size, blades, red, green, blue) = Tufts[k];
                var card = cards[name];
                int first = indices.Count, origin = vertices.Count;
                void Corner(Vector3 p, Vector3 n, Vector3 t, float u, float v, float dark, float loose) => vertices.Add(new Vertex
                {
                    Position = p, Normal = Signed(n.normalized), Tangent = Signed(t), Paint = Unsigned(dark, red * 2, green * 2, blue * 2),
                    Uv = new Vector2(card.u + u * card.s, card.v + v * card.s), Info = Unsigned(loose, .3f, 1f, 0),
                });
                for (int b = 0; b < blades; b++)
                {
                    float angle = b * Mathf.PI / blades + .3f;
                    var side = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                    var face = new Vector3(-side.z, 0, side.x);
                    uint o = (uint)(vertices.Count - origin);
                    for (int c = 0; c < 4; c++)
                    {
                        float u = c & 1, v = c >> 1;
                        // Cards lean outwards a little: from above they do not vanish into lines.
                        var p = side * ((u - card.stem) * size) + Vector3.up * (v * size * .93f) + face * (v * size * .34f * (b % 2 == 0 ? 1 : -1));
                        Corner(p, Vector3.up * 1.5f + face * (b % 2 == 0 ? .5f : -.5f) + side * (u - .5f), side, u, v, v < .5f ? .42f : 1f, v);
                    }
                    indices.AddRange(new[] { o, o + 2, o + 1, o + 1, o + 2, o + 3 });
                }
                if (blades == 0)      // a head of cabbage, seen from above
                {
                    for (int r = 0; r < 3; r++)
                    for (int c = 0; c < 3; c++)
                    {
                        float u = c * .5f, v = r * .5f, out_ = Mathf.Max(Mathf.Abs(u - .5f), Mathf.Abs(v - .5f)) * 2;
                        Corner(new Vector3((u - .5f) * size, .07f + .16f * out_, (v - .5f) * size), new Vector3(u - .5f, 1.2f, v - .5f), Vector3.right, u, v, 1, 0);
                    }
                    for (uint r = 0; r < 2; r++)
                    for (uint c = 0; c < 2; c++)
                        indices.AddRange(new[] { r * 3 + c, r * 3 + c + 3, r * 3 + c + 1, r * 3 + c + 1, r * 3 + c + 3, r * 3 + c + 4 });
                }
                draws[k] = (k, (first, indices.Count - first, origin));
            }
            var mesh = Own(new Mesh { name = "Tufts" });
            mesh.SetVertexBufferParams(vertices.Count, Layout);
            mesh.SetVertexBufferData(vertices, 0, 0, vertices.Count);
            mesh.SetIndexBufferParams(indices.Count, IndexFormat.UInt32);
            mesh.SetIndexBufferData(indices, 0, 0, indices.Count);
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, indices.Count));
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 4096);
            grass = new Stream { Mesh = mesh, Most = GrassMost };
            tuftBuffer = Buffer(GraphicsBuffer.Target.Structured, GrassKinds * GrassMost, 48);
            grassCounts = Buffer(GraphicsBuffer.Target.Structured, GrassKinds, 4);
            Draws(grass, draws, Enumerable.Range(0, GrassKinds).Select(k => (uint)(k * GrassMost)).ToArray());
            Paint(grass, Foliage(true), false);
            compute.SetTexture(grow, "_Cover", Resources.Load<Texture2D>("PathTest/" + key + "/Cover"));
            compute.SetTexture(grow, "_GrassLanes", lanes);
            compute.SetTexture(grow, "_GrassRows", rows);
            compute.SetTexture(grow, "_BfNoise", Resources.Load<Texture2D>(Folder + "Noise"));
            compute.SetTexture(grow, "_BfHeight", heightMap);
            compute.SetTexture(grow, "_BfCleared", cleared);
            Soil();
        }

        private void Soil()
        {
            foreach (var (from, to) in new[] { ("_Splat1", "_Soil1"), ("_Splat2", "_Soil2"), ("_Splat3", "_Soil3"), ("_Tint", "_SoilTint") })
                compute.SetTexture(grow, to, ground != null && ground.GetTexture(from) is { } map ? map : Texture2D.grayTexture);
            if (ground != null) compute.SetVectorArray("_Tone", ground.GetVectorArray("_Tone"));
        }

        // ------------------------------------------------------------------------------------------------ what players change
        private IEnumerable<int> Inside(Rect area)
        {
            for (int i = 0; i < items.Length; i++)
                if (items[i].Scale > 0 && area.Contains(new Vector2(items[i].At.x, items[i].At.z))) yield return i;
        }

        /// <summary>A building stands on this rectangle: no plant, fence or prop grows through its floor.</summary>
        internal void Clear(Rect area)
        {
            bool pole = false;
            foreach (int i in Inside(area).ToArray())
            {
                items[i].Scale = 0;
                pole |= names[items[i].Model].StartsWith("pole");
                itemBuffer.SetData(items, i, i, 1);
            }
            if (pole) Wires();
            int c0 = Mathf.Clamp(Mathf.FloorToInt((area.xMin + halfWidth) / 2), 0, columns - 2), c1 = Mathf.Clamp(Mathf.CeilToInt((area.xMax + halfWidth) / 2), 0, columns - 2);
            int r0 = Mathf.Clamp(Mathf.FloorToInt((area.yMin + halfDepth) / 2), 0, lines - 2), r1 = Mathf.Clamp(Mathf.CeilToInt((area.yMax + halfDepth) / 2), 0, lines - 2);
            var data = cleared.GetPixelData<byte>(0);
            for (int r = r0; r < r1; r++)
            for (int c = c0; c < c1; c++) data[r * (columns - 1) + c] = 255;
            cleared.Apply(false);
        }

        /// <summary>The ground inside this rectangle moved: what stands there follows.</summary>
        internal void Reseat(Rect area)
        {
            foreach (int i in Inside(area).ToArray())
            {
                items[i].At.y = height(items[i].At.x, items[i].At.z) + lifts[i];
                itemBuffer.SetData(items, i, i, 1);
            }
            int c0 = Mathf.Clamp(Mathf.FloorToInt((area.xMin + halfWidth) / 2), 0, columns - 1), c1 = Mathf.Clamp(Mathf.CeilToInt((area.xMax + halfWidth) / 2), 0, columns - 1);
            int r0 = Mathf.Clamp(Mathf.FloorToInt((area.yMin + halfDepth) / 2), 0, lines - 1), r1 = Mathf.Clamp(Mathf.CeilToInt((area.yMax + halfDepth) / 2), 0, lines - 1);
            var data = heightMap.GetPixelData<float>(0);
            for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++) data[r * columns + c] = height(c * 2f - halfWidth, r * 2f - halfDepth);
            heightMap.Apply(false);
        }

        internal int TestCount(Rect area) => Inside(area).Count();
        internal string TestSummary() => $"{items.Length} items of {models?.Length ?? 0} models, solid {solid?.Mesh.GetIndexCount(0) / 3 ?? 0} and leaves {leaves?.Mesh.GetIndexCount(0) / 3 ?? 0} triangles in the kit";

        // What the last camera drew: items per level of detail, triangles, tufts of grass. Reads back from the GPU, tests only.
        internal string TestDrawn()
        {
            long triangles = 0;
            int instances = 0, tufts = 0;
            foreach (var stream in new[] { solid, leaves, grass })
            {
                if (stream == null) continue;
                var args = new GraphicsBuffer.IndirectDrawIndexedArgs[stream.Draws];
                stream.Args.GetData(args);
                foreach (var a in args)
                {
                    triangles += (long)a.instanceCount * a.indexCountPerInstance / 3;
                    if (stream == solid) instances += (int)a.instanceCount;
                    if (stream == grass) tufts += (int)a.instanceCount;
                }
            }
            return $"{instances} solid items, {tufts} tufts, {triangles / 1000} k triangles";
        }

        // ------------------------------------------------------------------------------------------------ drawing
        private readonly Plane[] planes = new Plane[6];
        private readonly Vector4[] planeVectors = new Vector4[6];
        internal bool Visible { get; set; } = true;
        private static readonly Unity.Profiling.ProfilerMarker Marker = new("RTS.Battlefield");

        private void LateUpdate()
        {
            Color Fill(Color c) => c.linear * Mathf.Max(1, RtsGraphics.Look.LandSky);
            // Units stand in the game's usual daylight; the land takes more of the sun and the sky (Daylight.LandSun, LandSky).
            var look = RtsGraphics.Look;
            Shader.SetGlobalFloat("_BfSun", look.LandSun > 0 ? look.LandSun / look.SunIntensity : 1);
            Shader.SetGlobalVector("_BfSky", Fill(RenderSettings.ambientSkyColor));
            Shader.SetGlobalVector("_BfHorizon", Fill(RenderSettings.ambientEquatorColor));
            Shader.SetGlobalVector("_BfGround", Fill(RenderSettings.ambientGroundColor));
            Shader.SetGlobalVector("_BfHaze", RenderSettings.fogColor.linear);
            Shader.SetGlobalVector("_BfWind", new Vector4(.94f, .34f, 1f, Time.time));
        }

        private void Draw(ScriptableRenderContext context, Camera camera)
        {
            if (!Visible || camera.cameraType != CameraType.Game || (camera.cullingMask & 1) == 0 || solid == null && grass == null) return;
            using var marker = Marker.Auto();
            GeometryUtility.CalculateFrustumPlanes(camera, planes);
            for (int i = 0; i < 6; i++) planeVectors[i] = new Vector4(planes[i].normal.x, planes[i].normal.y, planes[i].normal.z, planes[i].distance);
            var eye = camera.transform.position;
            float pixels = camera.orthographic ? camera.pixelHeight * .5f / camera.orthographicSize * 1000f : camera.pixelHeight * .5f / Mathf.Tan(camera.fieldOfView * .5f * Mathf.Deg2Rad);
            var commandBuffer = CommandBufferPool.Get("Battlefield");
            commandBuffer.SetComputeVectorArrayParam(compute, "_Planes", planeVectors);
            commandBuffer.SetComputeVectorParam(compute, "_Eye", new Vector4(eye.x, eye.y, eye.z, pixels));
            if (solid != null)
            {
                var sun = RenderSettings.sun != null ? RenderSettings.sun.transform.forward : new Vector3(.5f, -.7f, .5f);
                commandBuffer.SetComputeVectorParam(compute, "_Shade", new Vector4(sun.x / Mathf.Max(-sun.y, .2f), sun.z / Mathf.Max(-sun.y, .2f), 0, 0));
                commandBuffer.SetComputeIntParam(compute, "_CommandCount", commands);
                commandBuffer.SetComputeBufferParam(compute, begin, "_Counts", countBuffer);
                commandBuffer.DispatchCompute(compute, begin, (commands + 63) / 64, 1, 1);
                commandBuffer.SetComputeIntParam(compute, "_ItemCount", items.Length);
                commandBuffer.SetComputeBufferParam(compute, cull, "_Items", itemBuffer);
                commandBuffer.SetComputeBufferParam(compute, cull, "_Models", modelBuffer);
                commandBuffer.SetComputeBufferParam(compute, cull, "_Starts", startBuffer);
                commandBuffer.SetComputeBufferParam(compute, cull, "_Shown", shownBuffer);
                commandBuffer.SetComputeBufferParam(compute, cull, "_Counts", countBuffer);
                commandBuffer.DispatchCompute(compute, cull, (items.Length + 63) / 64, 1, 1);
                Finish(commandBuffer, solid, countBuffer);
                Finish(commandBuffer, leaves, countBuffer);
            }
            if (grass != null) Grow(commandBuffer, camera, eye, pixels);
            context.ExecuteCommandBuffer(commandBuffer);
            CommandBufferPool.Release(commandBuffer);
            foreach (var stream in new[] { solid, leaves, grass })
            {
                if (stream == null || stream.Draws == 0) continue;
                stream.Params.camera = camera;
                Graphics.RenderMeshIndirect(stream.Params, stream.Mesh, stream.Args, stream.Draws);
            }
        }

        private void Finish(CommandBuffer commandBuffer, Stream stream, GraphicsBuffer counts)
        {
            if (stream.Draws == 0) return;
            commandBuffer.SetComputeIntParam(compute, "_ArgsCount", stream.Draws);
            commandBuffer.SetComputeIntParam(compute, "_ArgsMost", (int)Math.Min(stream.Most, int.MaxValue));
            commandBuffer.SetComputeBufferParam(compute, finish, "_Counts", counts);
            commandBuffer.SetComputeBufferParam(compute, finish, "_Args", stream.Args);
            commandBuffer.SetComputeBufferParam(compute, finish, "_ArgsCommand", stream.Command);
            commandBuffer.DispatchCompute(compute, finish, (stream.Draws + 63) / 64, 1, 1);
        }

        private void Grow(CommandBuffer commandBuffer, Camera camera, Vector3 eye, float pixels)
        {
            // The patch lies around the middle of the view and grows with the distance, up to where a tuft is only a few pixels.
            var forward = camera.transform.forward;
            float drop = Mathf.Max(eye.y - 24f, 1f), reach = Mathf.Min(drop / Mathf.Max(-forward.y, .25f), 420f);
            var focus = eye + forward * reach;
            float end = Mathf.Min(pixels * .17f, 430f);                 // half a metre is then three pixels high
            commandBuffer.SetComputeIntParam(compute, "_CommandCount", GrassKinds);
            commandBuffer.SetComputeBufferParam(compute, begin, "_Counts", grassCounts);
            commandBuffer.DispatchCompute(compute, begin, 1, 1, 1);
            if (reach < end)
            {
                const int cells = 640;
                const float cell = .5f;
                commandBuffer.SetComputeVectorParam(compute, "_Patch", new Vector4(focus.x - cells * cell * .5f, focus.z - cells * cell * .5f, cell, cells));
                commandBuffer.SetComputeVectorParam(compute, "_GrassFar", new Vector4(end * .72f, end, GrassMost, 0));
                commandBuffer.SetComputeVectorParam(compute, "_HeightMap", new Vector4(columns, lines, 2, plan.waterY));
                commandBuffer.SetComputeVectorParam(compute, "_BfMap", new Vector4(halfWidth, halfDepth, .5f / halfWidth, .5f / halfDepth));
                var scars = Shader.GetGlobalTexture("_ScarMap");
                bool scarred = scars != null && Shader.GetGlobalFloat("_ScarOn") > .5f;
                commandBuffer.SetComputeVectorParam(compute, "_BfSnowAndScar", new Vector4(0, scarred ? 1 : 0, 0, 0));
                commandBuffer.SetComputeTextureParam(compute, grow, "_ScarMap", scarred ? scars : Texture2D.blackTexture);
                commandBuffer.SetComputeBufferParam(compute, grow, "_Counts", grassCounts);
                commandBuffer.SetComputeBufferParam(compute, grow, "_Tufts", tuftBuffer);
                commandBuffer.DispatchCompute(compute, grow, cells / 8, cells / 8, 1);
            }
            Finish(commandBuffer, grass, grassCounts);
        }

        private void Release()
        {
            RenderPipelineManager.beginCameraRendering -= Draw;
            foreach (var buffer in buffers) buffer.Release();
            foreach (var item in owned) Destroy(item);
            buffers.Clear();
            owned.Clear();
            wireMesh = null;
        }

        private void OnDestroy() => Release();

#if UNITY_EDITOR
        /// <summary>Tests only: a number of the look by hand, "tone 3 .08 .06 .04 1" and the like.</summary>
        internal static void TestTune(string what, int i, float[] v)
        {
            if (what == "tone") Layers[i] = (v[0], v[1], v[2], v.Length > 3 ? v[3] : Layers[i].Contrast, Layers[i].Size, Layers[i].Bump, Layers[i].Rough, Layers[i].Wins);
            if (what == "shape") Layers[i] = (Layers[i].R, Layers[i].G, Layers[i].B, Layers[i].Contrast, v[0], v[1], v[2], v[3]);
            if (what == "kit") KitTones[i] = new Vector4(v[0], v[1], v[2], v.Length > 3 ? v[3] : KitTones[i].w);
            if (what == "paint") KitPaints[i] = new Vector4(v[0], v[1], v[2], 1);
        }

        /// <summary>Tests only: everything once more from the files, after a shader, a picture or a list changed.</summary>
        internal void TestRebuild()
        {
            Release();
            foreach (Transform child in transform) Destroy(child.gameObject);
            Dress(ground, ground.GetTexture("_Splat1"), ground.GetTexture("_Splat2"), "PathTest/" + key + "/");
            Build();
        }
#endif
    }
}
